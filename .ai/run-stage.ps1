<#
.SYNOPSIS
    Runs a local Ollama stage for the ZeroCool AI Coding Pipeline (logic track and UI-fidelity track).

.DESCRIPTION
    Stages:
      Tests, Implement, Fix, Review, Review2, Review3 - logic track (Review3 = optional third-family opinion)
      UiImplement, UiFix                               - UI-fidelity track (uses .ai\last-ui-diff.txt from verify-ui.ps1)
      Summarize, CommitMsg                             - cheap helpers (phi4-mini:latest by default)

    Model routing, num_ctx, output cap, temperature and the 'think' flag come from .ai\models.json (built-in defaults
    are used when the file is missing). num_ctx is the TOTAL window; the runner reserves num_predict for the answer,
    trims optional context sections automatically when over budget, and refuses to send prompts that cannot fit. After
    the call it checks Ollama's prompt_eval_count to detect silent truncation.

    v4 routing (all declared in models.json, none hard-coded here):
      * Slice type - the slice file's 'Type: UI | Logic' line selects the stage's optional "ui" override
        (num_ctx 16384 for UI Implement / UiImplement / Review*; Tests always stays 8192).
      * Fallback chain - each stage may list ordered "fallbacks". The runner walks primary -> fallbacks when a
        candidate fails with an Ollama problem (unreachable, model not pulled, HTTP 429/500, timeout, empty or
        inconclusive output). Every failed attempt is logged to .ai\ledger.csv and announced with ONE warning line.
        If every candidate fails it throws a clear 'all models in the chain failed' error.
        A build that is still red after a model answered is NOT a chain trigger (Stage 5 retry cap owns that).
      * Expert retries-exhausted tier - Fix and UiFix declare entries with "when": "retries-exhausted"
        (deepseek-r1:8b / deepseek-coder-v2:16b), tried FIRST when -Attempt exceeds retryCaps (logic 2, ui 3),
        before escalating to a frontier model.
      * Per-candidate temperature - thinking models (qwen3:8b think:true, deepseek-r1:8b) run at 0.6 while
        deterministic code/review/summary stages run at 0.2.
      * Semantic lessons retrieval - when .ai\lessons.md grows beyond 1500 chars and .ai\index.json exists
        (built via .ai\embed-index.ps1 using nomic-embed-text), only the top-K relevant lessons are injected.
      * Memory preflight - before each candidate, .ai\check-memory.ps1 checks live RAM/VRAM when the candidate
        declares needsRamGB/needsVramGB (or is a >8 GB total-footprint model) and offers [C]lose apps / [F]all back /
        [P]roceed anyway.
      * Prompting - interactive (default): before switching to a different model family or a slower model you are
        asked [Y/n] (one line). -NonInteractive (agent loops such as ui-loop.ps1, or redirected input) walks the
        chain silently. An explicit -Model disables the chain (so bake-offs measure exactly that model).

    Context is limited to: constitution, active slice, optional rules/lessons/playbook/tokens, explicit
    -TargetFiles, and (Fix/UiFix/Review) a concise log or staged diff. Never the whole repository.
    UiFix with -VisualDiff (the Stage 5 visual-gate repair path) is LEAN: only the visual diff report, the target
    files, the design-token lines and the previous attempt - nothing else.

    -Apply parses '### FILE: <path>' + fenced code blocks from the response and writes them, but only to paths
    listed in -AllowedPaths / -TargetFiles (originals are backed up to .ai\out\backup\<stamp>\).
    Usage is appended to .ai\ledger.csv (timestamp,slice,stage,model,prompt_tokens,output_tokens,seconds,note).
    A fallback that succeeds still exits 0; the ledger 'model' column names the model that actually ran and the
    note says 'fallback-of:<primary>'.

    Exit codes: 0 ok | 1 review found High findings | 2 nothing applied (with -Apply) | 4 truncated / over budget

.EXAMPLE
    .\.ai\run-stage.ps1 -Stage Tests -SlicePath .ai\slices\slice-01.md -IncludeUiRules

.EXAMPLE
    .\.ai\run-stage.ps1 -Stage UiFix -SlicePath .ai\slices\slice-03.md -TargetFiles src\App.Shared.UI\Hero.razor.css -VisualDiff .ai\last-visual-diff.txt -Attempt 1 -Apply

.EXAMPLE
    .\.ai\run-stage.ps1 -Stage Fix -SlicePath .ai\slices\slice-01.md -TargetFiles src\X.cs -ErrorLog .ai\last-error.txt -Attempt 3 -DryRun
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Tests', 'Implement', 'Fix', 'Review', 'Review2', 'Review3', 'UiImplement', 'UiFix', 'Summarize', 'CommitMsg')]
    [string]$Stage,

    [string]$SlicePath,
    [string[]]$TargetFiles = @(),
    [string[]]$AllowedPaths = @(),
    [string]$ErrorLog,
    [string]$UiDiff,
    [string]$VisualDiff,
    [string]$TokenFile,
    [string]$PreviousAttempt,
    [string]$InputFile,
    [string]$Instruction,
    [switch]$IncludeUiRules,
    [switch]$IncludeWixRules,
    [switch]$IncludeGoldenExample,
    [string]$OllamaUrl = 'http://localhost:11434',
    [string]$OutputPath,
    [string]$Model,
    [int]$NumCtx = 0,
    [int]$Attempt = 1,
    [switch]$NonInteractive,
    [switch]$NoFallback,
    [switch]$FullDiff,
    [switch]$DryRun,
    [switch]$Apply,
    [switch]$ShowOutput,
    [switch]$NoLessons,
    [switch]$NoSemanticRetrieval,
    [switch]$UseSemanticLessons,
    [switch]$NoLedger,
    [switch]$AllowOver,
    [string]$SliceId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$isUiStage = $Stage -in @('UiImplement', 'UiFix')
$isReview = $Stage -in @('Review', 'Review2', 'Review3')
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$leanVisual = ($Stage -eq 'UiFix' -and -not [string]::IsNullOrWhiteSpace($VisualDiff))

function Get-Text {
    param([string]$Path)
    return [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $Path).Path, [System.Text.Encoding]::UTF8)
}

function Get-Prop {
    param($Obj, [string]$Name, $Default = $null)
    if ($null -eq $Obj) { return $Default }
    $p = $Obj.PSObject.Properties[$Name]
    if ($null -eq $p) { return $Default }
    return $p.Value
}
function Test-HasProp { param($Obj, [string]$Name) return ($null -ne $Obj -and $null -ne $Obj.PSObject.Properties[$Name]) }

# ---------- slice type (Stage 2 tags it; later stages read it) ----------
function Get-SliceType {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -Path $Path -PathType Leaf)) { return 'Logic' }
    $t = Get-Text -Path $Path
    $m = [regex]::Match($t, '(?im)^\s*-?\s*\*\*Type\*\*\s*:\s*`?(UI|Logic)`?')
    if ($m.Success) { if ($m.Groups[1].Value -ieq 'UI') { return 'UI' } else { return 'Logic' } }
    # untagged slice: a UI slice is one that touches .razor / .razor.css / app.css
    if ($t -match '`[^`\r\n]+\.(razor|razor\.css)`' -or $t -match '`[^`\r\n]*app\.css`') { return 'UI' }
    return 'Logic'
}
$sliceType = if ($Stage -in @('Summarize', 'CommitMsg')) { 'Logic' } else { Get-SliceType -Path $SlicePath }
$uiSlice = ($sliceType -eq 'UI')

# ---------- routing ----------
function New-Defaults {
    param([string]$Model, [int]$Ctx, [int]$Predict, $Think, [int]$UiCtx = 0, [double]$Temp = 0.2)
    $o = [ordered]@{ model = $Model; numCtx = $Ctx; numPredict = $Predict; think = $Think; temperature = $Temp }
    if ($UiCtx -gt 0) { $o['ui'] = [pscustomobject]@{ numCtx = $UiCtx } }
    return [pscustomobject]$o
}
# Built-in routing: primaries only (used when .ai\models.json is missing). Fallback chains live in models.json.
$defaults = @{
    Tests       = New-Defaults 'qwen2.5-coder:7b' 8192 3072 $null  0     0.2
    Implement   = New-Defaults 'qwen2.5-coder:7b' 8192 3072 $null  16384 0.2
    Fix         = New-Defaults 'qwen3:8b'         8192 3072 $true  0     0.6
    Review      = New-Defaults 'qwen3:8b'         8192 1024 $false 16384 0.2
    Review2     = New-Defaults 'gemma4:e4b'       8192 1024 $false 16384 0.2
    Review3     = New-Defaults 'llama3.1:8b'      8192 1024 $null  16384 0.2
    UiImplement = New-Defaults 'qwen2.5-coder:7b' 8192 3072 $null  16384 0.2
    UiFix       = New-Defaults 'qwen3.5:9b'       8192 2560 $false 0     0.2
    Summarize   = New-Defaults 'phi4-mini:latest' 8192 600  $null  0     0.2
    CommitMsg   = New-Defaults 'phi4-mini:latest' 8192 300  $null  0     0.2
}
$retryCaps = @{ logic = 2; ui = 3 }
$stageSrc = $defaults[$Stage]
$modelsFile = '.ai\models.json'
if (Test-Path -Path $modelsFile -PathType Leaf) {
    try {
        $mj = Get-Text -Path $modelsFile | ConvertFrom-Json
        if ((Test-HasProp $mj 'stages') -and (Test-HasProp $mj.stages $Stage)) { $stageSrc = $mj.stages.$Stage }
        if (Test-HasProp $mj 'retryCaps') {
            foreach ($k in 'logic', 'ui') { if (Test-HasProp $mj.retryCaps $k) { $retryCaps[$k] = [int]$mj.retryCaps.$k } }
        }
    } catch { Write-Warning "Could not parse $modelsFile ($($_.Exception.Message)); using built-in routing." }
}

function ConvertTo-WhenList {
    param($When)
    if ($null -eq $When) { return @('ollama-error') }
    return @(@($When) | ForEach-Object { ([string]$_).Trim().ToLowerInvariant() } | Where-Object { $_ })
}

# Candidate = one concrete model to try with its own ctx/predict/think/temperature. $Src is a JSON object; $Base supplies inherited values.
function New-Candidate {
    param($Src, $Base, [string]$Role)
    $c = [ordered]@{ model = ''; numCtx = 8192; numPredict = 2048; think = $null; temperature = 0.2; needsRamGB = 0.0; needsVramGB = 0.0; when = @('ollama-error'); role = $Role }
    if ($Base) { foreach ($k in 'numCtx', 'numPredict', 'think', 'temperature') { $c[$k] = $Base[$k] } }
    $c['model'] = [string](Get-Prop $Src 'model' '')
    if (Test-HasProp $Src 'numCtx') { $c['numCtx'] = [int]$Src.numCtx }
    if (Test-HasProp $Src 'numPredict') { $c['numPredict'] = [int]$Src.numPredict }
    if (Test-HasProp $Src 'think') { $c['think'] = $(if ($null -eq $Src.think) { $null } else { [bool]$Src.think }) }
    if (Test-HasProp $Src 'temperature') { $c['temperature'] = [double]$Src.temperature }
    if (Test-HasProp $Src 'needsRamGB') { $c['needsRamGB'] = [double]$Src.needsRamGB }
    if (Test-HasProp $Src 'needsVramGB') { $c['needsVramGB'] = [double]$Src.needsVramGB }
    if (Test-HasProp $Src 'when') { $c['when'] = ConvertTo-WhenList $Src.when }
    return $c
}

$primary = New-Candidate -Src $stageSrc -Base $null -Role 'primary'
if ($uiSlice -and (Test-HasProp $stageSrc 'ui')) {
    $uo = $stageSrc.ui
    if (Test-HasProp $uo 'numCtx') { $primary['numCtx'] = [int]$uo.numCtx }
    if (Test-HasProp $uo 'numPredict') { $primary['numPredict'] = [int]$uo.numPredict }
    if (Test-HasProp $uo 'think') { $primary['think'] = $(if ($null -eq $uo.think) { $null } else { [bool]$uo.think }) }
    if (Test-HasProp $uo 'temperature') { $primary['temperature'] = [double]$uo.temperature }
}
if ($Model) { $primary['model'] = $Model; $primary['needsRamGB'] = 0.0; $primary['needsVramGB'] = 0.0 }
if ($NumCtx -gt 0) { $primary['numCtx'] = $NumCtx }

# The 19 GB qwen3-coder:30b Q4_K_M needs ~13 GB FREE RAM; a 16 GB box tops out near 8.5 GB free. Never wire it into a chain.
$forbiddenRx = '(?i)(Qwen3-Coder-30B.*Q4_K_M|^qwen3-coder:30b(-a3b)?(-instruct)?(-q4_k_m)?$)'

$fallbackCands = @()
if (-not $Model -and -not $NoFallback) {
    foreach ($f in @(Get-Prop $stageSrc 'fallbacks' @())) {
        $fc = New-Candidate -Src $f -Base $primary -Role 'fallback'
        if ($fc['model'] -match $forbiddenRx) {
            Write-Warning "models.json: '$($fc['model'])' (Q4_K_M, 19 GB) is not allowed in a fallback chain (needs ~13 GB free RAM). Skipped."
            continue
        }
        if ($NumCtx -gt 0) { $fc['numCtx'] = $NumCtx }
        $fallbackCands += , $fc
    }
}

# UI slices get the larger retry cap (3) only once the Playwright visual gate exists (captured reference + UI tools installed);
# without it a UI slice is repaired like a logic slice (cap 2). Mirrors verify-slice.ps1.
$visualGateExists = (Test-Path -Path '.ai\ui\reference\manifest.json' -PathType Leaf) -and (Test-Path -Path '.ai\ui\node_modules\playwright' -PathType Container)
$capKey = if ($uiSlice -and $visualGateExists) { 'ui' } else { 'logic' }
$retryCap = [int]$retryCaps[$capKey]
$hasExpertEntry = @($fallbackCands | Where-Object { $_['when'] -contains 'retries-exhausted' }).Count -gt 0
$expertMode = ($Stage -in @('Fix', 'UiFix')) -and ($Attempt -gt $retryCap) -and $hasExpertEntry
$chain = [System.Collections.Generic.List[object]]::new()
if ($expertMode) {
    foreach ($e in @($fallbackCands | Where-Object { $_['when'] -contains 'retries-exhausted' })) { $chain.Add($e) }
    $chain.Add($primary)
    foreach ($f in $fallbackCands) { if ($f['when'] -contains 'ollama-error' -and -not $chain.Contains($f)) { $chain.Add($f) } }
} else {
    $chain.Add($primary)
    foreach ($f in $fallbackCands) { if ($f['when'] -contains 'ollama-error') { $chain.Add($f) } }
}
$firstCand = $chain[0]

# ---------- validation ----------
$constitutionPath = '.ai\constitution.md'
if (-not (Test-Path -Path $constitutionPath -PathType Leaf)) { throw "Missing '$constitutionPath'. Run this script from the repository root." }
if ($Stage -eq 'Summarize') {
    if ([string]::IsNullOrWhiteSpace($InputFile) -or -not (Test-Path -Path $InputFile -PathType Leaf)) { throw "Stage 'Summarize' requires -InputFile." }
} elseif ($Stage -eq 'CommitMsg') {
    if (-not [string]::IsNullOrWhiteSpace($SlicePath) -and -not (Test-Path -Path $SlicePath -PathType Leaf)) { throw "Slice file not found: '$SlicePath'." }
} else {
    if ([string]::IsNullOrWhiteSpace($SlicePath) -or -not (Test-Path -Path $SlicePath -PathType Leaf)) { throw "Slice file not found: '$SlicePath'." }
}
if ([string]::IsNullOrWhiteSpace($SliceId)) {
    $SliceId = if ($SlicePath -match '(slice-[A-Za-z0-9]+)') { $Matches[1] } else { 'n/a' }
}

function Get-FenceLang {
    param([string]$Path)
    switch ([System.IO.Path]::GetExtension($Path).ToLowerInvariant()) {
        '.cs'     { 'csharp' }
        '.razor'  { 'razor' }
        '.css'    { 'css' }
        '.html'   { 'html' }
        '.json'   { 'json' }
        '.js'     { 'javascript' }
        '.xml'    { 'xml' }
        '.csproj' { 'xml' }
        '.props'  { 'xml' }
        '.ps1'    { 'powershell' }
        '.md'     { 'markdown' }
        default   { 'text' }
    }
}

function Read-Capped {
    param([string]$Path, [int]$MaxChars)
    $t = Get-Text -Path $Path
    if ($t.Length -gt $MaxChars) { $t = $t.Substring(0, $MaxChars) + "`n...[truncated]" }
    return $t
}

# Design-token lines (--name: value;) from the project's app.css (or -TokenFile). Cheap way to give a local model the token vocabulary.
function Get-TokenLines {
    param([string]$ExplicitPath, [int]$Max = 80)
    $path = $ExplicitPath
    if ([string]::IsNullOrWhiteSpace($path)) {
        $hit = @(Get-ChildItem -Path (Get-Location).Path -Recurse -File -Filter 'app.css' -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch '\\(bin|obj|node_modules|\.git|\.vs|\.ai|\.agents|lib)\\' } |
            Sort-Object { if ($_.FullName -match '\\wwwroot\\css\\') { 0 } else { 1 } }, FullName | Select-Object -First 1)
        if ($hit.Count -eq 1) { $path = $hit[0].FullName }
    }
    if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path -Path $path -PathType Leaf)) { return @() }
    return @((Get-Text -Path $path) -split "`r?`n" | Where-Object { $_ -match '^\s*--[\w-]+\s*:' } | ForEach-Object { $_.Trim() } | Select-Object -First $Max)
}

# ---------- assemble context ----------
# Each section: Name, Text, Drop (0 = required; higher number = dropped first when over budget)
$sections = [System.Collections.Generic.List[object]]::new()
function Add-Section { param([string]$Name, [string]$Text, [int]$Drop = 0) $sections.Add([pscustomobject]@{ Name = $Name; Text = $Text; Drop = $Drop }) }

if ($Stage -eq 'Summarize') {
    Add-Section 'input' ("## Input ($InputFile)`n``````text`n" + (Read-Capped -Path $InputFile -MaxChars 12000) + "`n``````")
} elseif ($Stage -eq 'CommitMsg') {
    $diffStat = (git diff --staged --stat) -join "`n"
    $stagedDiff = (git diff --staged -U1 -- . ':(exclude)*.Designer.cs' ':(exclude)*ModelSnapshot.cs' ':(exclude)*.g.cs' ':(exclude)*.svg' ':(exclude)*.lock' ':(exclude).ai/ui/reference/*') -join "`n"
    if ([string]::IsNullOrWhiteSpace($diffStat) -and [string]::IsNullOrWhiteSpace($stagedDiff)) {
        throw "No staged changes found. Stage your files with 'git add' before running Stage 'CommitMsg'."
    }
    if (-not [string]::IsNullOrWhiteSpace($SlicePath) -and (Test-Path -Path $SlicePath -PathType Leaf)) {
        Add-Section 'slice' ("## Slice Header ($SlicePath)`n" + (Read-Capped -Path $SlicePath -MaxChars 1200)) 2
    }
    Add-Section 'diffstat' ("## Staged Diff Stat`n``````text`n$diffStat`n``````")
    if ($stagedDiff.Length -gt 10000) { $stagedDiff = $stagedDiff.Substring(0, 10000) + "`n...[truncated]" }
    Add-Section 'diff' ("## Staged Diff`n``````diff`n$stagedDiff`n``````") 1
} elseif ($leanVisual) {
    # Lean visual-fix prompt: diff summary + target file(s) + token vocabulary + previous attempt. Nothing else.
    if (-not (Test-Path -Path $VisualDiff -PathType Leaf)) { throw "Stage 'UiFix' -VisualDiff file not found: '$VisualDiff'. Run .\.ai\verify-slice.ps1 first (visual gate)." }
    Add-Section 'visualdiff' ("## Visual Diff Report (reference 'expected' vs app 'actual')`n``````text`n" + (Get-Text -Path $VisualDiff).TrimStart([char]0xFEFF) + "`n``````")
    foreach ($file in $TargetFiles) {
        if (-not (Test-Path -Path $file -PathType Leaf)) { throw "Target file not found: '$file'." }
        $lang = Get-FenceLang -Path $file
        Add-Section "file:$file" ("## File: $file`n``````$lang`n" + (Get-Text -Path $file) + "`n``````")
    }
    $tl = @(Get-TokenLines -ExplicitPath $TokenFile)
    if ($tl.Count) { Add-Section 'tokens' ("## Design tokens (app.css) - use var(--x) instead of literals`n``````css`n" + ($tl -join "`n") + "`n``````") 1 }
    else { Write-Warning 'No design-token file (wwwroot\css\app.css) found; the fixer will not know the token names.' }
    if ($PreviousAttempt -and (Test-Path -Path $PreviousAttempt -PathType Leaf)) {
        Add-Section 'previous' ("## Previous Attempt (REVERTED - do not repeat it)`n``````text`n" + (Read-Capped -Path $PreviousAttempt -MaxChars 1200) + "`n``````") 7
    }
} else {
    Add-Section 'constitution' ("## Project Constitution (.ai/constitution.md)`n" + (Get-Text -Path $constitutionPath))

    if ($IncludeUiRules -or $isUiStage) {
        $p = '.agents\rules\blazor-maui-ui.md'
        if (Test-Path -Path $p -PathType Leaf) { Add-Section 'ui-rules' ("## Blazor & MAUI UI Rules (.agents/rules/blazor-maui-ui.md)`n" + (Get-Text -Path $p)) 2 }
        else { Write-Warning "UI rules file not found at '$p'; continuing without it." }
    }
    if ($IncludeWixRules) {
        $p = '.agents\rules\wix-maui-packaging.md'
        if (Test-Path -Path $p -PathType Leaf) { Add-Section 'wix-rules' ("## WiX v7 + MAUI Packaging Rules`n" + (Get-Text -Path $p)) 3 }
        else { Write-Warning "WiX packaging rules file not found at '$p'; continuing without it." }
    }
    if ($IncludeGoldenExample) {
        $p = '.ai\golden-slice-example.md'
        if (Test-Path -Path $p -PathType Leaf) { Add-Section 'golden' ("## Golden Slice Reference`n" + (Get-Text -Path $p)) 6 }
        else { Write-Warning "Golden slice example not found at '$p'; continuing without it." }
    }
    if (-not $NoLessons -and (Test-Path -Path '.ai\lessons.md' -PathType Leaf)) {
        $rawLessons = Get-Text -Path '.ai\lessons.md'
        $lessonsBody = $null
        $embedScript = Join-Path $PSScriptRoot 'embed-index.ps1'
        if (-not $NoSemanticRetrieval -and -not $DryRun -and ($UseSemanticLessons -or $rawLessons.Length -gt 1500) -and (Test-Path -Path $embedScript -PathType Leaf) -and (Test-Path -Path '.ai\index.json' -PathType Leaf)) {
            try {
                $sliceQuery = Read-Capped -Path $SlicePath -MaxChars 1200
                $hits = @(& $embedScript -Mode Query -Kind lessons -Query $sliceQuery -OllamaUrl $OllamaUrl -Quiet 2>$null)
                if ($hits.Count -gt 0) { $lessonsBody = ($hits -join "`n") }
            } catch { $lessonsBody = $null }
        }
        if ([string]::IsNullOrWhiteSpace($lessonsBody)) { $lessonsBody = Read-Capped -Path '.ai\lessons.md' -MaxChars 1500 }
        Add-Section 'lessons' ("## Lessons Learned (.ai/lessons.md)`n" + $lessonsBody) 4
    }
    if ($isUiStage) {
        $pb = '.agents\skills\css-debug-playbook\SKILL.md'
        if (Test-Path -Path $pb -PathType Leaf) {
            $t = (Get-Text -Path $pb) -replace '(?s)^---.*?---\s*', ''
            Add-Section 'css-playbook' ("## CSS / Blazor Pitfall Playbook`n" + $t) 5
        }
        $tk = '.ai\ui\reference\generated\tokens.css'
        if (Test-Path -Path $tk -PathType Leaf) {
            $lines = @((Get-Text -Path $tk) -split "`r?`n" | Select-Object -First 60)
            Add-Section 'tokens' ("## Design Tokens from the reference site (tokens.css)`n``````css`n" + ($lines -join "`n") + "`n``````") 1
        }
    }

    Add-Section 'slice' ("## Active Vertical Slice ($SlicePath)`n" + (Get-Text -Path $SlicePath))

    foreach ($file in $TargetFiles) {
        if (-not (Test-Path -Path $file -PathType Leaf)) { throw "Target file not found: '$file'." }
        $lang = Get-FenceLang -Path $file
        Add-Section "file:$file" ("## File: $file`n``````$lang`n" + (Get-Text -Path $file) + "`n``````")
    }

    if ($Stage -eq 'Fix') {
        if ([string]::IsNullOrWhiteSpace($ErrorLog) -or -not (Test-Path -Path $ErrorLog -PathType Leaf)) { throw "Stage 'Fix' requires -ErrorLog pointing to a file containing the concise compiler/test errors." }
        Add-Section 'errorlog' ("## Failing Build / Test Output ($ErrorLog)`n``````text`n" + (Get-Text -Path $ErrorLog) + "`n``````")
    }
    if ($Stage -eq 'UiFix') {
        $ud = if ($UiDiff) { $UiDiff } else { '.ai\last-ui-diff.txt' }
        if (-not (Test-Path -Path $ud -PathType Leaf)) { throw "Stage 'UiFix' requires the UI diff report ('$ud'). Run .\.ai\ui\verify-ui.ps1 first." }
        Add-Section 'uidiff' ("## UI Diff Report (reference site vs app; 'expected' = reference)`n``````text`n" + (Get-Text -Path $ud) + "`n``````")
        if ($PreviousAttempt -and (Test-Path -Path $PreviousAttempt -PathType Leaf)) {
            Add-Section 'previous' ("## Previous Attempt (REVERTED - do not repeat it)`n``````text`n" + (Read-Capped -Path $PreviousAttempt -MaxChars 1200) + "`n``````") 7
        }
    }
    if ($Stage -eq 'UiImplement') {
        $ud = if ($UiDiff) { $UiDiff } else { '.ai\last-ui-diff.txt' }
        if (Test-Path -Path $ud -PathType Leaf) {
            Add-Section 'uidiff' ("## UI Diff Report (current state vs reference; 'expected' = reference)`n``````text`n" + (Get-Text -Path $ud) + "`n``````")
        }
    }
    if ($isReview) {
        if ($FullDiff) { $stagedDiff = (git diff --staged) -join "`n" }
        else { $stagedDiff = (git diff --staged -U2 -- . ':(exclude)*.Designer.cs' ':(exclude)*ModelSnapshot.cs' ':(exclude)*.g.cs' ':(exclude)*.svg' ':(exclude)*.lock' ':(exclude).ai/ui/reference/*') -join "`n" }
        if ([string]::IsNullOrWhiteSpace($stagedDiff)) { throw "No staged changes found. Stage your slice files with 'git add' before running Stage '$Stage'." }
        Add-Section 'diff' ("## Staged Git Diff (git diff --staged)`n``````diff`n$stagedDiff`n``````")
    }
}

# ---------- instructions ----------
$systemPrompt = @"
You are a senior .NET 10+ LTS C# / Blazor engineer operating inside the ZeroCool AI Coding Pipeline.
Strictly follow the Project Constitution:
- Explicit public class Program with static void Main(string[] args). NEVER use C# top-level statements.
- Nullable reference types enabled, zero warnings (-warnaserror), file-scoped namespaces.
- Vertical-slice architecture; Razor components inject I*Service only; pure CSS Grid & Flexbox with .razor.css isolation.
- Tests use xUnit + FluentAssertions + NSubstitute (+ bUnit for Razor).
Keep responses focused strictly on the active slice. Be concise: no preamble, no explanations beyond what is requested.
"@
if ($Stage -eq 'Summarize') { $systemPrompt = 'You are a concise technical summarizer. Output only the requested summary.' }
if ($Stage -eq 'CommitMsg') { $systemPrompt = 'You write crisp Conventional Commit messages from staged git diffs. Output ONLY the commit message (subject line <= 72 chars + optional 2-4 concise bullet lines). No markdown code fences, no preamble.' }
if ($leanVisual) {
    $systemPrompt = @"
You are a senior CSS / Blazor engineer in the ZeroCool AI Coding Pipeline. Repair ONLY the divergences listed in the visual diff report.
Rules: pure CSS Grid & Flexbox in the component's .razor.css; use design tokens (var(--x)) instead of hard-coded colors or px spacing; never add inline style="..." attributes; never add Bootstrap or Tailwind class names.
Change as few lines as possible and keep every other line byte-identical. Be concise: no preamble, no explanations.
"@
}

$allowedList = @(@($AllowedPaths) + @($TargetFiles) | Where-Object { $_ } | Select-Object -Unique)
$allowedText = if ($allowedList.Count) { ($allowedList | ForEach-Object { "- $_" }) -join "`n" } else { '- (the files named in the slice)' }
$fileFormat = @"
OUTPUT FORMAT (strict): for every file you create or change, output a line '### FILE: <relative path>' immediately followed by a fenced code block containing the COMPLETE new file content. Do not output diffs or partial files. After the files, add at most 2 short note lines.
You may ONLY write these paths:
$allowedText
"@

$reviewTail = "Output ONLY lines of the form`nFINDING|<High|Medium|Low>|<file>|<rule or area>|<one-sentence problem and fix>`nIf there are no defects output exactly: PASS"
$stageTask = switch ($Stage) {
    'Tests'       { "Stage 3 (Red Phase): Generate complete, compilable xUnit (+ FluentAssertions + NSubstitute, and bUnit for Razor) test file(s) covering EVERY Gherkin Scenario in the active slice.`n$fileFormat" }
    'Implement'   { "Stage 4 (Green Phase): Implement the production code for the target files listed in the active slice so all Gherkin scenarios and tests pass.`n$fileFormat" }
    'Fix'         { "Stage 5 (Local Repair): Analyze the failing build/test output and provide minimal, targeted fixes for the affected file(s) so 'dotnet build -warnaserror' and 'dotnet test' pass cleanly.`n$fileFormat" }
    'UiImplement' { "UI Stage U3 (Implement): Create/complete the component markup and CSS so the UI matches the reference. Use the design tokens (var(--x)) when a token equals the needed value. Use the exact values from the UI Diff Report when present. Add data-testid attributes on landmark elements.`n$fileFormat" }
    'UiFix'       {
        if ($leanVisual) { "UI Stage 5 (Visual-diff repair): The Visual Diff Report lists divergences between the reference ('expected') and the app ('actual'). Fix ONLY the first 1-2 divergences (top-down; later y/height offsets are usually cascade). Apply the expected values literally, expressed as design tokens (var(--x)) when a token has that value. Touch nothing else.`n$fileFormat" }
        else { "UI Stage U4 (Repair): The UI Diff Report lists divergences between the reference site ('expected') and the app ('actual'). Fix ONLY the first 1-2 divergences (top-down; later y/height offsets are usually cascade). Apply the expected values literally. Do not refactor or touch unrelated rules.`n$fileFormat" }
    }
    'Review'      { "Stage 6 Pass-1 (Local Diff Review): Audit the staged git diff against the Project Constitution and the active slice's Gherkin scenarios. $reviewTail" }
    'Review2'     { "Stage 6 Pass-1b (Second-opinion Review): Independently audit the staged git diff against the Project Constitution and the active slice's Gherkin scenarios. $reviewTail" }
    'Review3'     { "Stage 6 Pass-1c (Third-family Review): Independently audit the staged git diff against the Project Constitution and the active slice's Gherkin scenarios. $reviewTail" }
    'Summarize'   { $(if ($Instruction) { $Instruction } else { 'Summarize the input in at most 8 short bullet points, keeping exact error codes, file names, and numbers.' }) }
    'CommitMsg'   { $(if ($Instruction) { $Instruction } else { "Write a Conventional Commit message (e.g., feat($SliceId): <imperative summary>) plus 2-4 brief bullet points describing the concrete changes in the staged diff." }) }
}

# ---------- budget ----------
$ratio = 3.8
if ($isUiStage -or ($TargetFiles | Where-Object { $_ -match '\.(css|razor|html)$' })) { $ratio = 3.2 }
function Get-Estimate {
    param($Secs)
    $chars = $systemPrompt.Length + $stageTask.Length + 40
    foreach ($s in $Secs) { $chars += $s.Text.Length + 12 }
    return [int][math]::Ceiling($chars / $ratio)
}
# Trim optional sections (highest Drop first) until the prompt fits this candidate's window.
function Get-Fit {
    param([int]$Ctx, [int]$Predict)
    $list = [System.Collections.Generic.List[object]]::new($sections)
    $dropped = @()
    $budget = $Ctx - $Predict
    $est = Get-Estimate $list
    while ($est -gt $budget) {
        $cand = $list | Where-Object { $_.Drop -gt 0 } | Sort-Object -Property Drop -Descending | Select-Object -First 1
        if (-not $cand) { break }
        [void]$list.Remove($cand)
        $dropped += $cand.Name
        $est = Get-Estimate $list
    }
    return [pscustomobject]@{ Sections = $list; Dropped = $dropped; Est = $est; Budget = $budget }
}

$nonInt = $NonInteractive -or [Console]::IsInputRedirected -or -not [Environment]::UserInteractive
function Format-Think { param($t) if ($null -eq $t) { return 'default' } else { return [string]$t } }

$firstFit = Get-Fit -Ctx ([int]$firstCand['numCtx']) -Predict ([int]$firstCand['numPredict'])

$fbText = ''
if ($chain.Count -gt 1) {
    $fbText = (@($chain | Select-Object -Skip 1) | ForEach-Object {
        $_['model'] + $(if ($_['needsRamGB'] -gt 0) { ' [needs ~' + $_['needsRamGB'] + ' GB]' } else { '' })
    }) -join '  ->  '
}

Write-Host "ZeroCool Local Ollama Runner" -ForegroundColor Cyan
Write-Host "  Stage            : $Stage   (slice type: $sliceType$(if ($leanVisual) { ', lean visual-fix prompt' }))"
Write-Host "  Model            : $($firstCand['model']) (num_ctx: $($firstCand['numCtx']), num_predict: $($firstCand['numPredict']), think: $(Format-Think $firstCand['think']), temp: $($firstCand['temperature']))"
if ($chain.Count -gt 1) { Write-Host "  Fallback chain   : $fbText" -ForegroundColor DarkCyan }
elseif ($Model -or $NoFallback) { Write-Host "  Fallback chain   : disabled ($(if ($Model) { 'explicit -Model' } else { '-NoFallback' }))" -ForegroundColor DarkGray }
else { Write-Host "  Fallback chain   : (none declared in models.json for this stage)" -ForegroundColor DarkGray }
if ($Stage -in @('Fix', 'UiFix')) {
    $attemptNote = ''
    if ($expertMode) { $attemptNote = " -> EXPERT route first ($($firstCand['model'])), then the normal chain" }
    elseif ($Attempt -gt $retryCap) { $attemptNote = ' -> retry cap exceeded (escalate to frontier)' }
    Write-Host "  Attempt          : $Attempt (retry cap = ${retryCap}: $(if ($capKey -eq 'ui') { 'UI slice with visual gate' } else { 'logic / no visual gate' }))$attemptNote" -ForegroundColor $(if ($expertMode -or $Attempt -gt $retryCap) { 'Yellow' } else { 'Gray' })
    if (($hasExpertEntry -and $Attempt -gt ($retryCap + 1)) -or (-not $hasExpertEntry -and $Attempt -gt $retryCap)) { Write-Warning "Attempt $Attempt is beyond the local retry cap ($retryCap): stop and escalate to a frontier model with the concise error log." }
}
if ($uiSlice -and $Stage -in @('Implement', 'Review', 'Review2', 'Review3', 'UiImplement') -and $firstCand['numCtx'] -ge 16384) { Write-Host "  UI slice         : num_ctx raised to $($firstCand['numCtx']) (models.json 'ui' override)" -ForegroundColor DarkCyan }
if ($uiSlice -and $Stage -eq 'Implement' -and -not $Model) { Write-Host "  Routing note     : on a UI slice the default Stage 4 (Green) route is a frontier model (Claude Sonnet) in chat; this local run is the zero-frontier-token alternative." -ForegroundColor DarkGray }
Write-Host "  Endpoint         : $OllamaUrl"
Write-Host "  Estimated Input  : ~$($firstFit.Est) tokens (budget $($firstFit.Budget) = $($firstCand['numCtx']) ctx - $($firstCand['numPredict']) output)"
if ($firstFit.Dropped.Count) { Write-Host "  Auto-trimmed     : dropped optional sections -> $($firstFit.Dropped -join ', ')" -ForegroundColor Yellow }

if ($firstFit.Est -gt ([int]$firstCand['numCtx'] - 512) -and -not $AllowOver) {
    Write-Host "ERROR: Prompt (~$($firstFit.Est) tokens) cannot fit in num_ctx $($firstCand['numCtx']). Reduce -TargetFiles/the error log, or pass -AllowOver. Aborting before any model call." -ForegroundColor Red
    exit 4
}
if ($firstFit.Est -gt $firstFit.Budget) { Write-Warning "Estimated input (~$($firstFit.Est) tokens) leaves less than the reserved $($firstCand['numPredict']) output tokens; the answer may be cut short." }

# ---------- memory preflight ----------
$memScript = Join-Path $PSScriptRoot 'check-memory.ps1'
function Invoke-MemoryPreflight {
    param($Cand, [string]$Next, [switch]$ReportOnly)
    if (-not (Test-Path -Path $memScript -PathType Leaf)) { return [pscustomobject]@{ Action = 'Proceed'; Reason = 'check-memory.ps1 not deployed' } }
    $p = @{ Model = [string]$Cand['model']; NumCtx = [int]$Cand['numCtx']; OllamaUrl = $OllamaUrl }
    if ($Cand['needsRamGB'] -gt 0) { $p['NeedsRamGB'] = [double]$Cand['needsRamGB'] }
    if ($Cand['needsVramGB'] -gt 0) { $p['NeedsVramGB'] = [double]$Cand['needsVramGB'] }
    if ($Next) { $p['NextFallback'] = $Next }
    if ($nonInt) { $p['NonInteractive'] = $true }
    if ($ReportOnly) { $p['ReportOnly'] = $true }
    $r = @(& $memScript @p) | Where-Object { $null -ne $_ -and $null -ne $_.PSObject.Properties['Action'] } | Select-Object -Last 1
    if ($null -eq $r) { return [pscustomobject]@{ Action = 'Proceed'; Reason = 'no verdict' } }
    return $r
}

if ($DryRun) {
    Write-Host "`nCandidate chain (quality order):" -ForegroundColor Cyan
    $n = 0
    foreach ($c in $chain) {
        $n++
        $fit = Get-Fit -Ctx ([int]$c['numCtx']) -Predict ([int]$c['numPredict'])
        $mem = ''
        if ($c['needsRamGB'] -gt 0 -or $c['needsVramGB'] -gt 0 -or $c['model'] -match 'deepseek-coder-v2:16b|30b') {
            $nextName = if ($n -lt $chain.Count) { [string]$chain[$n]['model'] } else { '' }
            $mr = Invoke-MemoryPreflight -Cand $c -Next $nextName -ReportOnly
            $mem = "  memory: $($mr.Action) ($($mr.Reason))"
        }
        Write-Host ("  {0}. {1}  [ctx {2}, predict {3}, think {4}, temp {5}, ~{6} input tok, when {7}]{8}" -f $n, $c['model'], $c['numCtx'], $c['numPredict'], (Format-Think $c['think']), $c['temperature'], $fit.Est, ($c['when'] -join '+'), $mem)
    }
    Write-Host "`n[DryRun] Request not sent to Ollama." -ForegroundColor Yellow
    exit 0
}

# ---------- ledger ----------
$ledger = '.ai\ledger.csv'
function Write-LedgerRow {
    param([string]$ModelName, [int]$PromptTok, [int]$OutTok, [double]$Seconds, [string[]]$Notes)
    if ($NoLedger) { return }
    if (-not (Test-Path -Path $ledger -PathType Leaf)) { [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $ledger), "timestamp,slice,stage,model,prompt_tokens,output_tokens,seconds,note`r`n", $utf8NoBom) }
    $note = (@($Notes | Where-Object { $_ }) -join ';') -replace '[,\r\n]+', ' '
    if ($note.Length -gt 200) { $note = $note.Substring(0, 200) }
    $row = '{0},{1},{2},{3},{4},{5},{6},{7}' -f (Get-Date -Format 's'), $SliceId, $Stage, $ModelName, $PromptTok, $OutTok, [math]::Round($Seconds, 1), $note
    [System.IO.File]::AppendAllText((Join-Path (Get-Location).Path $ledger), $row + "`r`n", $utf8NoBom)
}

# ---------- Ollama call ----------
function Get-ModelFamily {
    param([string]$Name)
    $n = ($Name.ToLowerInvariant() -replace '^hf\.co/[^/]+/', '')
    if ($n -match '^(qwen|llama|gemma|deepseek|mistral|phi|granite|codestral)') { return $Matches[1] }
    return ($n -split '[:\-\d]')[0]
}
function Get-ParamSizeB {
    param([string]$Name)
    $m = [regex]::Match($Name, '(?i)(?<![\w.])(\d+(?:\.\d+)?)b(?![a-z])')
    if ($m.Success) { return [double]$m.Groups[1].Value }
    return 0.0
}
function Test-NeedsConfirm {
    param($From, $To)
    $diffFamily = (Get-ModelFamily $From['model']) -ne (Get-ModelFamily $To['model'])
    $slower = ($To['needsRamGB'] -gt 8) -or ((Get-ParamSizeB $To['model']) -ge 14)
    $why = 'different model family'
    if ($slower -and $diffFamily) { $why = 'different family, slower/larger model' } elseif ($slower) { $why = 'slower/larger model' }
    return [pscustomobject]@{ Confirm = ($diffFamily -or $slower); Why = $why }
}

function Invoke-OllamaChat {
    param($Cand, [string]$UserPrompt)
    $options = [ordered]@{ num_ctx = [int]$Cand['numCtx']; num_predict = [int]$Cand['numPredict']; temperature = [double]$Cand['temperature']; seed = 42 }
    $sendThink = ($null -ne $Cand['think'])
    for ($try = 1; $try -le 2; $try++) {
        $body = [ordered]@{
            model      = [string]$Cand['model']
            stream     = $false
            keep_alive = '10m'
            options    = $options
            messages   = @(
                @{ role = 'system'; content = $systemPrompt },
                @{ role = 'user';   content = $UserPrompt }
            )
        }
        if ($sendThink) { $body['think'] = [bool]$Cand['think'] }
        $payload = $body | ConvertTo-Json -Depth 8
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $web = Invoke-WebRequest -Uri "$OllamaUrl/api/chat" -Method Post -ContentType 'application/json; charset=utf-8' -Body ($utf8NoBom.GetBytes($payload)) -UseBasicParsing -TimeoutSec 3600
            $sw.Stop()
            $resp = [System.Text.Encoding]::UTF8.GetString($web.RawContentStream.ToArray()) | ConvertFrom-Json
            $text = [string](Get-Prop (Get-Prop $resp 'message') 'content' '')
            $text = [regex]::Replace($text, '(?s)<think>.*?</think>', '').Trim()
            return [pscustomobject]@{
                Ok = $true; Content = $text; Seconds = $sw.Elapsed.TotalSeconds
                PromptTokens = [int](Get-Prop $resp 'prompt_eval_count' 0); OutTokens = [int](Get-Prop $resp 'eval_count' 0)
            }
        } catch {
            $sw.Stop()
            $status = 0
            try { if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode } } catch { }
            $detail = $_.Exception.Message
            if ($_.ErrorDetails -and $_.ErrorDetails.Message) {
                try { $ej = $_.ErrorDetails.Message | ConvertFrom-Json; if (Test-HasProp $ej 'error') { $detail = [string]$ej.error } } catch { $detail = $_.ErrorDetails.Message }
            }
            if ($sendThink -and $try -eq 1 -and $detail -match 'does not support thinking') { $sendThink = $false; continue }   # retry once without 'think'
            if ($status -eq 404 -or $detail -match 'not found|try pulling') { $kind = 'model-not-pulled' }
            elseif ($status -gt 0) { $kind = "http-$status" }
            elseif ($detail -match '(?i)timed out|timeout|canceled') { $kind = 'timeout' }
            else { $kind = 'unreachable' }
            return [pscustomobject]@{ Ok = $false; Kind = $kind; Detail = $detail; Seconds = $sw.Elapsed.TotalSeconds }
        }
    }
}

function Test-ReviewVerdict { param([string]$Text) return (($Text -match '(?m)^\s*FINDING\|') -or ($Text -match '(?m)^\s*PASS\b')) }

# Is Ollama up at all? (If not, the memory prompt and the family prompt are pointless - just walk the chain and report.)
$ollamaUp = $true
try { [void](Invoke-WebRequest -Uri "$OllamaUrl/api/tags" -Method Get -UseBasicParsing -TimeoutSec 4) } catch { $ollamaUp = $false }
if (-not $ollamaUp) { Write-Warning "Ollama is not answering at $OllamaUrl; every model in the chain will be tried and logged." }

$result = $null
$usedCand = $null
$usedFit = $null
$lastInconclusive = $null
$lastInconclusiveCand = $null
$lastInconclusiveFit = $null
$failures = @()
$tried = 0
$lastFailKind = ''
$lastTriedCand = $null

for ($i = 0; $i -lt $chain.Count; $i++) {
    $cand = $chain[$i]
    $nextName = if ($i + 1 -lt $chain.Count) { [string]$chain[$i + 1]['model'] } else { '' }
    $fit = Get-Fit -Ctx ([int]$cand['numCtx']) -Predict ([int]$cand['numPredict'])
    if ($i -gt 0 -and $fit.Est -gt ([int]$cand['numCtx'] - 512) -and -not $AllowOver) {
        Write-Warning "Skipping '$($cand['model'])': prompt (~$($fit.Est) tokens) does not fit its num_ctx $($cand['numCtx'])."
        $failures += "$($cand['model']): prompt too large for its context"
        continue
    }

    # Interactive only: confirm before a different family / slower model (skipped when Ollama is down - nothing to decide).
    if ($tried -gt 0 -and -not $nonInt -and $ollamaUp -and $null -ne $lastTriedCand) {
        $nc = Test-NeedsConfirm -From $lastTriedCand -To $cand
        if ($nc.Confirm) {
            $ans = Read-Host ("'{0}' failed ({1}); switch to '{2}' ({3}, ctx {4})? [Y/n]" -f $lastTriedCand['model'], $lastFailKind, $cand['model'], $nc.Why, $cand['numCtx'])
            if ($ans -match '^\s*[nN]') {
                Write-Warning "Declined: skipping '$($cand['model'])'."
                $failures += "$($cand['model']): declined by user"
                Write-LedgerRow -ModelName $cand['model'] -PromptTok 0 -OutTok 0 -Seconds 0 -Notes @('SKIPPED:declined')
                continue
            }
        }
    }

    # RAM/VRAM preflight (the script returns immediately for small models)
    if ($ollamaUp) {
        $mem = Invoke-MemoryPreflight -Cand $cand -Next $nextName
        if ($mem.Action -eq 'Fallback') {
            Write-Warning "Memory check: '$($cand['model'])' will not load right now -> $(if ($nextName) { "trying '$nextName'" } else { 'no further candidates' })."
            $failures += "$($cand['model']): not enough free RAM/VRAM ($($mem.Reason))"
            Write-LedgerRow -ModelName $cand['model'] -PromptTok 0 -OutTok 0 -Seconds 0 -Notes @("SKIPPED:memory:$($mem.Reason)")
            $lastFailKind = 'memory'
            $lastTriedCand = $cand
            $tried++
            continue
        }
    }

    $tried++
    $lastTriedCand = $cand
    $userPrompt = (($fit.Sections | ForEach-Object { $_.Text }) -join "`n`n---`n`n") + "`n`n---`n`n## Task`n$stageTask"
    Write-Host "`nSending request to Ollama ($($cand['model']))..." -ForegroundColor Yellow
    $r = Invoke-OllamaChat -Cand $cand -UserPrompt $userPrompt

    $failKind = ''; $failDetail = ''
    if (-not $r.Ok) { $failKind = $r.Kind; $failDetail = $r.Detail }
    elseif ([string]::IsNullOrWhiteSpace($r.Content)) { $failKind = 'empty-output'; $failDetail = 'the model returned no usable text (thinking may have used the whole output budget)' }
    elseif ($isReview -and -not (Test-ReviewVerdict $r.Content)) {
        $failKind = 'inconclusive'; $failDetail = 'review output had neither PASS nor FINDING| lines'
        $lastInconclusive = $r; $lastInconclusiveCand = $cand; $lastInconclusiveFit = $fit
    }

    if ($failKind -eq '') { $result = $r; $usedCand = $cand; $usedFit = $fit; break }

    $lastFailKind = $failKind
    $short = ($failDetail -replace '\s+', ' ')
    if ($short.Length -gt 140) { $short = $short.Substring(0, 140) + '...' }
    $failures += "$($cand['model']): $failKind - $short"
    Write-LedgerRow -ModelName $cand['model'] -PromptTok 0 -OutTok 0 -Seconds $r.Seconds -Notes @("FAILED:$failKind", $short)
    Write-Warning ("FAILED {0} ({1}: {2}) -> {3}" -f $cand['model'], $failKind, $short, $(if ($nextName) { "trying '$nextName'" } else { 'no further candidates' }))
}

$inconclusive = $false
if ($null -eq $result -and $null -ne $lastInconclusive) {
    # Every candidate failed, but at least one actually answered a review without a verdict: keep the legacy behaviour (INCONCLUSIVE, exit 2).
    $result = $lastInconclusive; $usedCand = $lastInconclusiveCand; $usedFit = $lastInconclusiveFit; $inconclusive = $true
}
if ($null -eq $result) {
    $names = (@($chain | ForEach-Object { $_['model'] })) -join ' -> '
    throw ("Stage '$Stage': all $($chain.Count) model(s) in the chain failed ($names). Details: " + ($failures -join ' | ') + ". Check that Ollama is running ($OllamaUrl), that the models are pulled ('ollama pull <model>'), and see .ai\ledger.csv.")
}

$model = [string]$usedCand['model']
$maxNumCtx = [int]$usedCand['numCtx']
$dropped = @($usedFit.Dropped)
$content = $result.Content
$promptTokens = [int]$result.PromptTokens
$outTokens = [int]$result.OutTokens
$seconds = [double]$result.Seconds
$truncated = ($promptTokens -ge ($maxNumCtx - 16))

# ---------- ledger (the success row names the model that actually ran) ----------
$notes = @()
if ($truncated) { $notes += 'TRUNCATED' }
elseif ($dropped.Count) { $notes += 'trimmed:' + ($dropped -join '+') }
if ($model -ne $primary['model']) {
    if ($expertMode -and ($usedCand['when'] -contains 'retries-exhausted') -and $model -eq $firstCand['model']) { $notes += "expert-attempt:$Attempt" }
    else { $notes += "fallback-of:$($primary['model'])" }
}
if ($Attempt -gt 1) { $notes += "attempt:$Attempt" }
if ($uiSlice) { $notes += 'slice:UI' }
if ($inconclusive) { $notes += 'INCONCLUSIVE' }
Write-LedgerRow -ModelName $model -PromptTok $promptTokens -OutTok $outTokens -Seconds $seconds -Notes $notes

if ($model -ne $firstCand['model']) { Write-Host "  Ran on fallback  : $model (first choice was $($firstCand['model']))" -ForegroundColor Yellow }

# ---------- apply ----------
function Invoke-ApplyOutput {
    param([string]$Text, [string[]]$Allowed)
    $result = [pscustomobject]@{ Applied = @(); Skipped = @() }
    if (-not $Allowed -or $Allowed.Count -eq 0) { throw "-Apply requires -AllowedPaths and/or -TargetFiles so the runner knows which files it may write." }
    $norm = { param($p) ($p -replace '/', '\').Trim().TrimStart('.', '\').ToLowerInvariant() }
    $allowedNorm = @($Allowed | ForEach-Object { & $norm $_ })
    $rx = [regex]'(?ms)^#{2,4}\s*FILE:\s*`?([^\r\n`]+?)`?\s*\r?\n```[^\r\n]*\r?\n(.*?)\r?\n```[ \t]*$'
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $backupRoot = Join-Path (Get-Location).Path ".ai\out\backup\$stamp"
    foreach ($m in $rx.Matches($Text)) {
        $rel = ($m.Groups[1].Value -replace '/', '\').Trim()
        $code = $m.Groups[2].Value
        if ([System.IO.Path]::IsPathRooted($rel) -or $rel -match '(^|\\)\.\.(\\|$)') { $result.Skipped += "$rel (unsafe path)"; continue }
        if ($allowedNorm -notcontains (& $norm $rel)) { $result.Skipped += "$rel (not in allowed list)"; continue }
        $full = Join-Path (Get-Location).Path $rel
        $bom = $false; $crlf = $true
        if (Test-Path -Path $full -PathType Leaf) {
            $bytes = [System.IO.File]::ReadAllBytes($full)
            $bom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
            $crlf = ([System.Text.Encoding]::UTF8.GetString($bytes) -match "`r`n")
            $bk = Join-Path $backupRoot $rel
            New-Item -ItemType Directory -Force -Path (Split-Path -Path $bk -Parent) | Out-Null
            Copy-Item -Path $full -Destination $bk -Force
        } else {
            New-Item -ItemType Directory -Force -Path (Split-Path -Path $full -Parent) | Out-Null
        }
        $code = $code -replace "`r`n", "`n"
        if ($crlf) { $code = $code -replace "`n", "`r`n" }
        [System.IO.File]::WriteAllText($full, $code + $(if ($crlf) { "`r`n" } else { "`n" }), (New-Object System.Text.UTF8Encoding($bom)))
        $result.Applied += $rel
    }
    return $result
}

if ($OutputPath) {
    $outDir = Split-Path -Path $OutputPath -Parent
    if ($outDir -and -not (Test-Path -Path $outDir -PathType Container)) { New-Item -Path $outDir -ItemType Directory -Force | Out-Null }
    [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $OutputPath), $content, $utf8NoBom)
    Write-Host "Saved output to: $OutputPath" -ForegroundColor Green
}

$exit = 0
if ($truncated) {
    Write-Warning "Ollama reported prompt_eval_count=$promptTokens (>= num_ctx $maxNumCtx - 16): the prompt was probably TRUNCATED and the constitution/slice may have been cut. Reduce the context and retry."
    $exit = 4
}

if ($Apply -and -not $truncated) {
    $r = Invoke-ApplyOutput -Text $content -Allowed $allowedList
    foreach ($a in $r.Applied) { Write-Host "  applied : $a" -ForegroundColor Green }
    foreach ($s in $r.Skipped) { Write-Warning "skipped : $s" }
    if ($r.Applied.Count -eq 0) { Write-Warning 'Nothing was applied (no valid "### FILE:" blocks for allowed paths).'; $exit = 2 }
} elseif ($Apply -and $truncated) {
    Write-Warning 'Not applying a response generated from a truncated prompt.'
}

if ($isReview) {
    $findings = @($content -split "`r?`n" | Where-Object { $_ -match '^\s*FINDING\|' })
    $high = @($findings | Where-Object { $_ -match '^\s*FINDING\|\s*High\s*\|' })
    if ($findings.Count -eq 0) {
        if ($content -match '(?m)^\s*PASS\b') {
            Write-Host "`nREVIEW ($model): PASS" -ForegroundColor Green
        } else {
            Write-Warning "REVIEW ($model): INCONCLUSIVE (response was empty or did not output PASS / FINDING| lines; check -OutputPath or think setting)."
            if ($exit -eq 0) { $exit = 2 }
        }
    } else {
        Write-Host "`nREVIEW ($model): $($findings.Count) finding(s), $($high.Count) High" -ForegroundColor Yellow
        $findings | ForEach-Object { Write-Host "  $_" }
    }
    if ($high.Count -gt 0 -and $exit -eq 0) { $exit = 1 }
} elseif (-not $Apply -and (-not $OutputPath -or $ShowOutput)) {
    Write-Host "`n================ OLLAMA RESPONSE ================`n" -ForegroundColor Green
    Write-Output $content
    Write-Host "`n=================================================" -ForegroundColor Green
}

Write-Host ("Actual Tokens    : prompt={0}, output={1}, total={2} / {3} ({4}s)" -f $promptTokens, $outTokens, ($promptTokens + $outTokens), $maxNumCtx, [math]::Round($seconds, 1)) -ForegroundColor DarkGray
exit $exit
