<#
.SYNOPSIS
    Local semantic index and retrieval helper using Ollama embeddings (nomic-embed-text:latest, zero frontier tokens).

.DESCRIPTION
    Builds and queries a lightweight incremental vector cache (.ai\index.json) over:
      - .ai\repo-map.md  (C# types/interfaces, Razor components, SQL objects)
      - .ai\lessons.md   (cross-slice lessons learned)

    Modes:
      Index        - Incrementally embeds new/changed entries from repo-map.md and lessons.md into .ai\index.json
                     and warns about near-duplicate lessons (cosine similarity >= dedupeThreshold).
      Query        - Retrieves top-K entries matching -Query (used by run-stage.ps1 when lessons.md grows past 1500 chars).
      SliceContext - Generates a compact .ai\slice-context.md with only the top-K relevant repo-map entries and lessons
                     for Stage 2 frontier planning (saves frontier tokens as a repository grows).
      CheckLesson  - Checks whether a proposed lesson duplicates an existing rule in .ai\lessons.md
                     (exit 0 = unique, exit 1 = near-duplicate detected).

.EXAMPLE
    .\.ai\embed-index.ps1 -Mode Index

.EXAMPLE
    .\.ai\embed-index.ps1 -Mode SliceContext -Query "Add invoice PDF export service and Razor download button"

.EXAMPLE
    .\.ai\embed-index.ps1 -Mode CheckLesson -Lesson "- [css] Use ::deep for child component styling in .razor.css"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [ValidateSet('Index', 'Query', 'SliceContext', 'CheckLesson')]
    [string]$Mode = 'Index',

    [string]$Query = '',
    [string]$SlicePath = '',
    [string]$Lesson = '',

    [ValidateSet('all', 'lessons', 'repomap')]
    [string]$Kind = 'all',

    [int]$TopK = 0,
    [int]$TopKRepo = 0,
    [int]$TopKLessons = 0,
    [double]$DedupeThreshold = 0.0,

    [string]$RepoMapPath = '.ai\repo-map.md',
    [string]$LessonsPath = '.ai\lessons.md',
    [string]$IndexPath = '.ai\index.json',
    [string]$OutputPath = '',
    [string]$Model = '',
    [string]$OllamaUrl = 'http://localhost:11434',

    [switch]$BestEffort,
    [switch]$Quiet
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# ---------- config from .ai\models.json ----------
$cfgModel = 'nomic-embed-text:latest'
$cfgTopKLessons = 8
$cfgTopKRepo = 15
$cfgDedupe = 0.85

if (Test-Path -Path '.ai\models.json' -PathType Leaf) {
    try {
        $mj = [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath '.ai\models.json').Path, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($mj.PSObject.Properties['embedding'] -and $mj.embedding) {
            $ec = $mj.embedding
            if ($ec.PSObject.Properties['model'] -and $ec.model) { $cfgModel = [string]$ec.model }
            if ($ec.PSObject.Properties['topKLessons'] -and [int]$ec.topKLessons -gt 0) { $cfgTopKLessons = [int]$ec.topKLessons }
            if ($ec.PSObject.Properties['topKRepoEntries'] -and [int]$ec.topKRepoEntries -gt 0) { $cfgTopKRepo = [int]$ec.topKRepoEntries }
            if ($ec.PSObject.Properties['dedupeThreshold'] -and [double]$ec.dedupeThreshold -gt 0) { $cfgDedupe = [double]$ec.dedupeThreshold }
        }
    } catch { }
}

if ([string]::IsNullOrWhiteSpace($Model)) { $Model = $cfgModel }
if ($TopKLessons -le 0) { $TopKLessons = $cfgTopKLessons }
if ($TopKRepo -le 0) { $TopKRepo = $cfgTopKRepo }
if ($DedupeThreshold -le 0) { $DedupeThreshold = $cfgDedupe }
if ($TopK -le 0) {
    $TopK = if ($Kind -eq 'lessons') { $TopKLessons } elseif ($Kind -eq 'repomap') { $TopKRepo } else { 10 }
}

function Get-Utf8Text {
    param([string]$Path)
    return [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $Path).Path, [System.Text.Encoding]::UTF8)
}

function Get-TextHash {
    param([string]$Text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Text))
        return ([BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant().Substring(0, 16)
    } finally { $sha.Dispose() }
}

function Get-CosineSimilarity {
    param([double[]]$A, [double[]]$B)
    if ($null -eq $A -or $null -eq $B -or $A.Length -eq 0 -or $A.Length -ne $B.Length) { return 0.0 }
    $dot = 0.0; $na = 0.0; $nb = 0.0
    for ($i = 0; $i -lt $A.Length; $i++) {
        $va = $A[$i]; $vb = $B[$i]
        $dot += $va * $vb
        $na += $va * $va
        $nb += $vb * $vb
    }
    if ($na -le 0.0 -or $nb -le 0.0) { return 0.0 }
    return $dot / ([math]::Sqrt($na) * [math]::Sqrt($nb))
}

function Get-Embeddings {
    param([string[]]$Texts, [string]$Prefix = 'search_document: ')
    $vecs = [System.Collections.Generic.List[double[]]]::new()
    if ($Texts.Count -eq 0) { return [pscustomobject]@{ Vectors = $vecs } }
    $prefixed = @($Texts | ForEach-Object {
        $t = $_
        if ($Model -match '(?i)nomic-embed' -and -not [string]::IsNullOrEmpty($Prefix)) { $Prefix + $t } else { $t }
    })

    # Try modern Ollama /api/embed (batch) first
    $body = [ordered]@{ model = $Model; input = $prefixed; keep_alive = '2m' } | ConvertTo-Json -Depth 5
    try {
        $web = Invoke-WebRequest -Uri "$OllamaUrl/api/embed" -Method Post -ContentType 'application/json; charset=utf-8' -Body ($utf8NoBom.GetBytes($body)) -UseBasicParsing -TimeoutSec 120
        $resp = [System.Text.Encoding]::UTF8.GetString($web.RawContentStream.ToArray()) | ConvertFrom-Json
        if ($resp.PSObject.Properties['embeddings'] -and $resp.embeddings) {
            foreach ($e in @($resp.embeddings)) {
                $vecs.Add([double[]]@($e | ForEach-Object { [double]$_ }))
            }
            return [pscustomobject]@{ Vectors = $vecs }
        }
    } catch {
        $status = 0
        try { if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode } } catch { }
        if ($status -ne 404) { throw }
    }

    # Fallback for older Ollama (/api/embeddings, one item per call)
    foreach ($item in $prefixed) {
        $b1 = [ordered]@{ model = $Model; prompt = $item; keep_alive = '2m' } | ConvertTo-Json -Depth 4
        $web = Invoke-WebRequest -Uri "$OllamaUrl/api/embeddings" -Method Post -ContentType 'application/json; charset=utf-8' -Body ($utf8NoBom.GetBytes($b1)) -UseBasicParsing -TimeoutSec 60
        $resp = [System.Text.Encoding]::UTF8.GetString($web.RawContentStream.ToArray()) | ConvertFrom-Json
        $vecs.Add([double[]]@($resp.embedding | ForEach-Object { [double]$_ }))
    }
    return [pscustomobject]@{ Vectors = $vecs }
}

function Read-SourceItems {
    $items = [System.Collections.Generic.List[object]]::new()

    if (Test-Path -Path $RepoMapPath -PathType Leaf) {
        $section = 'General'
        foreach ($line in ((Get-Utf8Text -Path $RepoMapPath) -split "`r?`n")) {
            $t = $line.Trim()
            if ($t -match '^##\s+(.+)$') { $section = $Matches[1].Trim(); continue }
            if ($t -match '^-\s+`[^`]+`' -and $t -notmatch '^\-\s+\*\(none yet\)\*') {
                $hash = Get-TextHash "$Model|repomap|$section|$t"
                $items.Add([pscustomobject]@{ kind = 'repomap'; section = $section; text = $t; hash = $hash })
            }
        }
    }

    if (Test-Path -Path $LessonsPath -PathType Leaf) {
        foreach ($line in ((Get-Utf8Text -Path $LessonsPath) -split "`r?`n")) {
            $t = $line.Trim()
            if ($t -match '^-\s+\S+' -and $t -notmatch '^\-\s+\*\(none') {
                $hash = Get-TextHash "$Model|lessons|Lessons|$t"
                $items.Add([pscustomobject]@{ kind = 'lessons'; section = 'Lessons'; text = $t; hash = $hash })
            }
        }
    }

    return $items
}

function Load-Index {
    if (-not (Test-Path -Path $IndexPath -PathType Leaf)) { return $null }
    try { return (Get-Utf8Text -Path $IndexPath | ConvertFrom-Json) } catch { return $null }
}

function Build-Index {
    $items = @(Read-SourceItems)
    $existing = Load-Index
    $cache = @{}
    if ($null -ne $existing -and $existing.PSObject.Properties['model'] -and ([string]$existing.model -eq $Model) -and $existing.PSObject.Properties['items']) {
        foreach ($it in @($existing.items)) {
            if ($it.PSObject.Properties['hash'] -and $it.PSObject.Properties['vec'] -and $it.vec) {
                $cache[[string]$it.hash] = [double[]]@($it.vec | ForEach-Object { [double]$_ })
            }
        }
    }

    $toEmbed = [System.Collections.Generic.List[object]]::new()
    foreach ($it in $items) {
        if (-not $cache.ContainsKey($it.hash)) { $toEmbed.Add($it) }
    }

    $embeddedCount = 0
    if ($toEmbed.Count -gt 0) {
        # Batch in chunks of 32 for low memory & fast throughput
        for ($offset = 0; $offset -lt $toEmbed.Count; $offset += 32) {
            $end = [math]::Min($offset + 31, $toEmbed.Count - 1)
            $chunk = @($toEmbed[$offset..$end])
            $texts = @($chunk | ForEach-Object { if ($_.kind -eq 'repomap') { "$($_.section): $($_.text)" } else { $_.text } })
            $vecs = (Get-Embeddings -Texts $texts -Prefix 'search_document: ').Vectors
            for ($j = 0; $j -lt $chunk.Count; $j++) {
                $cache[$chunk[$j].hash] = $vecs[$j]
                $embeddedCount++
            }
        }
    }

    $records = [System.Collections.Generic.List[object]]::new()
    foreach ($it in $items) {
        $records.Add([ordered]@{
            kind    = $it.kind
            section = $it.section
            text    = $it.text
            hash    = $it.hash
            vec     = @($cache[$it.hash] | ForEach-Object { [math]::Round($_, 6) })
        })
    }

    $doc = [ordered]@{
        version = 1
        model   = $Model
        updated = (Get-Date -Format 's')
        items   = $records
    }
    $outDir = Split-Path -Path $IndexPath -Parent
    if ($outDir -and -not (Test-Path -Path $outDir -PathType Container)) { New-Item -Path $outDir -ItemType Directory -Force | Out-Null }
    $fullOut = Join-Path (Get-Location).Path $IndexPath
    [System.IO.File]::WriteAllText($fullOut, ($doc | ConvertTo-Json -Depth 6 -Compress), $utf8NoBom)

    # Deduplication check across lessons
    $lessonRecs = @($records | Where-Object { $_['kind'] -eq 'lessons' })
    $dupes = [System.Collections.Generic.List[string]]::new()
    for ($a = 0; $a -lt $lessonRecs.Count; $a++) {
        $va = [double[]]$lessonRecs[$a]['vec']
        for ($b = $a + 1; $b -lt $lessonRecs.Count; $b++) {
            $sim = Get-CosineSimilarity -A $va -B ([double[]]$lessonRecs[$b]['vec'])
            if ($sim -ge $DedupeThreshold) {
                $dupes.Add(("({0:N2}) {1}  <->  {2}" -f $sim, $lessonRecs[$a]['text'], $lessonRecs[$b]['text']))
            }
        }
    }

    if (-not $Quiet) {
        $repoCount = @($records | Where-Object { $_['kind'] -eq 'repomap' }).Count
        Write-Host "Updated $IndexPath via $Model ($repoCount repo-map, $($lessonRecs.Count) lessons; $embeddedCount newly embedded, $($records.Count - $embeddedCount) cached)." -ForegroundColor Green
        if ($dupes.Count -gt 0) {
            Write-Warning "Potential duplicate lessons in $LessonsPath (similarity >= $DedupeThreshold):"
            foreach ($d in $dupes) { Write-Host "  $d" -ForegroundColor Yellow }
        }
    }
    return $doc
}

function Invoke-RankItems {
    param($IndexDoc, [string]$QueryText, [string]$FilterKind, [int]$Limit)
    if ($null -eq $IndexDoc -or -not $IndexDoc.PSObject.Properties['items']) { return @() }
    $pool = @($IndexDoc.items | Where-Object { $FilterKind -eq 'all' -or $_.kind -eq $FilterKind })
    if ($pool.Count -eq 0) { return @() }
    $qVec = (Get-Embeddings -Texts @($QueryText) -Prefix 'search_query: ').Vectors[0]
    $scored = foreach ($it in $pool) {
        $v = [double[]]@($it.vec | ForEach-Object { [double]$_ })
        $s = Get-CosineSimilarity -A $qVec -B $v
        [pscustomobject]@{ Score = $s; Kind = [string]$it.kind; Section = [string]$it.section; Text = [string]$it.text }
    }
    return @($scored | Sort-Object -Property Score -Descending | Select-Object -First $Limit)
}

try {
    switch ($Mode) {
        'Index' {
            [void](Build-Index)
            exit 0
        }

        'Query' {
            if ([string]::IsNullOrWhiteSpace($Query)) { throw "Mode 'Query' requires -Query." }
            $idx = Load-Index
            if ($null -eq $idx) { [void](Build-Index); $idx = Load-Index }
            $hits = @(Invoke-RankItems -IndexDoc $idx -QueryText $Query -FilterKind $Kind -Limit $TopK)
            if ($OutputPath) {
                $lines = @($hits | ForEach-Object { $_.Text })
                $outDir = Split-Path -Path $OutputPath -Parent
                if ($outDir -and -not (Test-Path -Path $outDir -PathType Container)) { New-Item -Path $outDir -ItemType Directory -Force | Out-Null }
                [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $OutputPath), ($lines -join "`r`n") + "`r`n", $utf8NoBom)
                if (-not $Quiet) { Write-Host "Wrote $($hits.Count) hit(s) to $OutputPath." -ForegroundColor Green }
            } elseif ($Quiet) {
                foreach ($h in $hits) { Write-Output $h.Text }
            } else {
                foreach ($h in $hits) { Write-Output ("[{0:N3} | {1}/{2}] {3}" -f $h.Score, $h.Kind, $h.Section, $h.Text) }
            }
            exit 0
        }

        'SliceContext' {
            $q = $Query
            if ([string]::IsNullOrWhiteSpace($q) -and -not [string]::IsNullOrWhiteSpace($SlicePath) -and (Test-Path -Path $SlicePath -PathType Leaf)) {
                $t = Get-Utf8Text -Path $SlicePath
                $q = if ($t.Length -gt 1500) { $t.Substring(0, 1500) } else { $t }
            }
            if ([string]::IsNullOrWhiteSpace($q)) { throw "Mode 'SliceContext' requires -Query or -SlicePath." }
            $idx = Load-Index
            if ($null -eq $idx) { [void](Build-Index); $idx = Load-Index }

            $repoHits = @(Invoke-RankItems -IndexDoc $idx -QueryText $q -FilterKind 'repomap' -Limit $TopKRepo)
            $lessonHits = @(Invoke-RankItems -IndexDoc $idx -QueryText $q -FilterKind 'lessons' -Limit $TopKLessons)

            $out = [System.Collections.Generic.List[string]]::new()
            $out.Add('# Focused Slice Context (Local Semantic Retrieval)')
            $out.Add('')
            $out.Add("> Generated via ``$Model`` (0 frontier tokens). Feed this to Stage 2 instead of full ``.ai/repo-map.md`` on large repos.")
            $out.Add('')
            $out.Add("## Relevant Repository Signatures (Top $($repoHits.Count))")
            if ($repoHits.Count -eq 0) {
                $out.Add('- *(none indexed yet; run `.\.ai\update-repo-map.ps1`)*')
            } else {
                foreach ($grp in ($repoHits | Group-Object -Property Section)) {
                    $out.Add("### $($grp.Name)")
                    foreach ($h in $grp.Group) { $out.Add($h.Text) }
                }
            }
            $out.Add('')
            $out.Add("## Relevant Lessons Learned (Top $($lessonHits.Count))")
            if ($lessonHits.Count -eq 0) {
                $out.Add('- *(none)*')
            } else {
                foreach ($h in $lessonHits) { $out.Add($h.Text) }
            }

            $dest = if ([string]::IsNullOrWhiteSpace($OutputPath)) { '.ai\slice-context.md' } else { $OutputPath }
            $outDir = Split-Path -Path $dest -Parent
            if ($outDir -and -not (Test-Path -Path $outDir -PathType Container)) { New-Item -Path $outDir -ItemType Directory -Force | Out-Null }
            $text = ($out -join "`r`n") + "`r`n"
            [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $dest), $text, $utf8NoBom)
            if (-not $Quiet) {
                $est = [math]::Ceiling($text.Length / 3.8)
                Write-Host "Wrote $dest (~$est tokens; $($repoHits.Count) repo signatures, $($lessonHits.Count) lessons)." -ForegroundColor Green
            }
            exit 0
        }

        'CheckLesson' {
            if ([string]::IsNullOrWhiteSpace($Lesson)) { throw "Mode 'CheckLesson' requires -Lesson." }
            $idx = Load-Index
            if ($null -eq $idx) { [void](Build-Index); $idx = Load-Index }
            $hits = @(Invoke-RankItems -IndexDoc $idx -QueryText $Lesson -FilterKind 'lessons' -Limit 3)
            $dupes = @($hits | Where-Object { $_.Score -ge $DedupeThreshold })
            if ($dupes.Count -gt 0) {
                if (-not $Quiet) {
                    Write-Host "NEAR-DUPLICATE lesson detected (threshold $DedupeThreshold):" -ForegroundColor Yellow
                    foreach ($d in $dupes) { Write-Host ("  ({0:N3}) {1}" -f $d.Score, $d.Text) -ForegroundColor Yellow }
                }
                exit 1
            } else {
                if (-not $Quiet) {
                    $topScore = if ($hits.Count -gt 0) { ('{0:N3}' -f $hits[0].Score) } else { 'n/a' }
                    Write-Host "UNIQUE lesson (highest similarity: $topScore < $DedupeThreshold)." -ForegroundColor Green
                }
                exit 0
            }
        }
    }
} catch {
    if ($BestEffort) {
        if (-not $Quiet) { Write-Host "Semantic index skipped ($Model / $OllamaUrl unavailable: $($_.Exception.Message))." -ForegroundColor DarkGray }
        exit 0
    }
    throw
}
