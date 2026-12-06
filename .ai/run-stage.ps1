<#
.SYNOPSIS
    Runs a local Ollama stage for the ZeroCool AI Coding Pipeline (logic track and UI-fidelity track).

.DESCRIPTION
    Stages:
      Tests, Implement, Fix, Review, Review2  - logic track
      UiImplement, UiFix                      - UI-fidelity track (uses .ai\last-ui-diff.txt from verify-ui.ps1)
      Summarize                               - cheap helper (qwen3.5:4b by default)

    Model routing, num_ctx, output cap and the 'think' flag come from .ai\models.json (built-in defaults
    are used when the file is missing). num_ctx is the TOTAL window; the runner reserves num_predict for the
    answer, trims optional context sections automatically when over budget, and refuses to send prompts that
    cannot fit. After the call it checks Ollama's prompt_eval_count to detect silent truncation.

    Context is limited to: constitution, active slice, optional rules/lessons/playbook/tokens, explicit
    -TargetFiles, and (Fix/UiFix/Review) a concise log or staged diff. Never the whole repository.

    -Apply parses '### FILE: <path>' + fenced code blocks from the response and writes them, but only to
    paths listed in -AllowedPaths / -TargetFiles (originals are backed up to .ai\out\backup\<stamp>\).
    Usage is appended to .ai\ledger.csv.

    Exit codes: 0 ok | 1 review found High findings | 2 nothing applied (with -Apply) | 4 truncated / over budget

.EXAMPLE
    .\.ai\run-stage.ps1 -Stage Tests -SlicePath .ai\slices\slice-01.md -IncludeUiRules

.EXAMPLE
    .\.ai\run-stage.ps1 -Stage UiFix -SlicePath .ai\slices\slice-03.md -TargetFiles src\App.Shared.UI\Hero.razor,src\App.Shared.UI\Hero.razor.css -UiDiff .ai\last-ui-diff.txt -Apply

.EXAMPLE
    .\.ai\run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-01.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Tests', 'Implement', 'Fix', 'Review', 'Review2', 'UiImplement', 'UiFix', 'Summarize')]
    [string]$Stage,

    [string]$SlicePath,
    [string[]]$TargetFiles = @(),
    [string[]]$AllowedPaths = @(),
    [string]$ErrorLog,
    [string]$UiDiff,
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
    [switch]$FullDiff,
    [switch]$DryRun,
    [switch]$Apply,
    [switch]$ShowOutput,
    [switch]$NoLessons,
    [switch]$NoLedger,
    [switch]$AllowOver,
    [string]$SliceId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$isUiStage = $Stage -in @('UiImplement', 'UiFix')
$isReview = $Stage -in @('Review', 'Review2')
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Get-Text {
    param([string]$Path)
    return [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $Path).Path, [System.Text.Encoding]::UTF8)
}

# ---------- routing ----------
$defaults = @{
    Tests       = @{ model = 'qwen2.5-coder:7b'; numCtx = 8192; numPredict = 3072; think = $null }
    Implement   = @{ model = 'qwen2.5-coder:7b'; numCtx = 8192; numPredict = 3072; think = $null }
    Fix         = @{ model = 'qwen3.5:9b';       numCtx = 8192; numPredict = 2048; think = $false }
    Review      = @{ model = 'qwen3.5:9b';       numCtx = 8192; numPredict = 1024; think = $false }
    Review2     = @{ model = 'gemma4:e4b';       numCtx = 8192; numPredict = 1024; think = $false }
    UiImplement = @{ model = 'qwen2.5-coder:7b'; numCtx = 8192; numPredict = 3072; think = $null }
    UiFix       = @{ model = 'qwen3.5:9b';       numCtx = 8192; numPredict = 2560; think = $false }
    Summarize   = @{ model = 'qwen3.5:4b';       numCtx = 8192; numPredict = 600;  think = $false }
}
$route = $defaults[$Stage]
$modelsFile = '.ai\models.json'
if (Test-Path -Path $modelsFile -PathType Leaf) {
    try {
        $mj = Get-Text -Path $modelsFile | ConvertFrom-Json
        if ($mj.stages -and $mj.stages.PSObject.Properties[$Stage]) {
            $s = $mj.stages.$Stage
            $route = @{
                model      = [string]$s.model
                numCtx     = [int]$s.numCtx
                numPredict = [int]$s.numPredict
                think      = $(if ($null -eq $s.think) { $null } else { [bool]$s.think })
            }
        }
    } catch { Write-Warning "Could not parse $modelsFile ($($_.Exception.Message)); using built-in routing." }
}
if ($Model) { $route.model = $Model }
if ($NumCtx -gt 0) { $route.numCtx = $NumCtx }
$maxNumCtx = [int]$route.numCtx
$numPredict = [int]$route.numPredict
$model = [string]$route.model

# ---------- validation ----------
$constitutionPath = '.ai\constitution.md'
if (-not (Test-Path -Path $constitutionPath -PathType Leaf)) { throw "Missing '$constitutionPath'. Run this script from the repository root." }
if ($Stage -ne 'Summarize') {
    if ([string]::IsNullOrWhiteSpace($SlicePath) -or -not (Test-Path -Path $SlicePath -PathType Leaf)) { throw "Slice file not found: '$SlicePath'." }
} else {
    if ([string]::IsNullOrWhiteSpace($InputFile) -or -not (Test-Path -Path $InputFile -PathType Leaf)) { throw "Stage 'Summarize' requires -InputFile." }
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

# ---------- assemble context ----------
# Each section: Name, Text, Drop (0 = required; higher number = dropped first when over budget)
$sections = [System.Collections.Generic.List[object]]::new()
function Add-Section { param([string]$Name, [string]$Text, [int]$Drop = 0) $sections.Add([pscustomobject]@{ Name = $Name; Text = $Text; Drop = $Drop }) }

if ($Stage -eq 'Summarize') {
    Add-Section 'input' ("## Input ($InputFile)`n``````text`n" + (Read-Capped -Path $InputFile -MaxChars 12000) + "`n``````")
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
        Add-Section 'lessons' ("## Lessons Learned (.ai/lessons.md)`n" + (Read-Capped -Path '.ai\lessons.md' -MaxChars 1500)) 4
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

$allowedList = @(@($AllowedPaths) + @($TargetFiles) | Where-Object { $_ } | Select-Object -Unique)
$allowedText = if ($allowedList.Count) { ($allowedList | ForEach-Object { "- $_" }) -join "`n" } else { '- (the files named in the slice)' }
$fileFormat = @"
OUTPUT FORMAT (strict): for every file you create or change, output a line '### FILE: <relative path>' immediately followed by a fenced code block containing the COMPLETE new file content. Do not output diffs or partial files. After the files, add at most 2 short note lines.
You may ONLY write these paths:
$allowedText
"@

$stageTask = switch ($Stage) {
    'Tests'       { "Stage 3 (Red Phase): Generate complete, compilable xUnit (+ FluentAssertions + NSubstitute, and bUnit for Razor) test file(s) covering EVERY Gherkin Scenario in the active slice.`n$fileFormat" }
    'Implement'   { "Stage 4 (Green Phase): Implement the production code for the target files listed in the active slice so all Gherkin scenarios and tests pass.`n$fileFormat" }
    'Fix'         { "Stage 5 (Local Repair): Analyze the failing build/test output and provide minimal, targeted fixes for the affected file(s) so 'dotnet build -warnaserror' and 'dotnet test' pass cleanly.`n$fileFormat" }
    'UiImplement' { "UI Stage U3 (Implement): Create/complete the component markup and CSS so the UI matches the reference. Use the design tokens (var(--x)) when a token equals the needed value. Use the exact values from the UI Diff Report when present. Add data-testid attributes on landmark elements.`n$fileFormat" }
    'UiFix'       { "UI Stage U4 (Repair): The UI Diff Report lists divergences between the reference site ('expected') and the app ('actual'). Fix ONLY the first 1-2 divergences (top-down; later y/height offsets are usually cascade). Apply the expected values literally. Do not refactor or touch unrelated rules.`n$fileFormat" }
    'Review'      { "Stage 6 Pass-1 (Local Diff Review): Audit the staged git diff against the Project Constitution and the active slice's Gherkin scenarios. Output ONLY lines of the form`nFINDING|<High|Medium|Low>|<file>|<rule or area>|<one-sentence problem and fix>`nIf there are no defects output exactly: PASS" }
    'Review2'     { "Stage 6 Pass-1b (Second-opinion Review): Independently audit the staged git diff against the Project Constitution and the active slice's Gherkin scenarios. Output ONLY lines of the form`nFINDING|<High|Medium|Low>|<file>|<rule or area>|<one-sentence problem and fix>`nIf there are no defects output exactly: PASS" }
    'Summarize'   { $(if ($Instruction) { $Instruction } else { 'Summarize the input in at most 8 short bullet points, keeping exact error codes, file names, and numbers.' }) }
}

# ---------- budget ----------
$ratio = 3.8
if ($isUiStage -or ($TargetFiles | Where-Object { $_ -match '\.(css|razor|html)$' })) { $ratio = 3.2 }
function Get-Estimate {
    $chars = $systemPrompt.Length + $stageTask.Length + 40
    foreach ($s in $sections) { $chars += $s.Text.Length + 12 }
    return [int][math]::Ceiling($chars / $ratio)
}
$budget = $maxNumCtx - $numPredict
$est = Get-Estimate
$dropped = @()
while ($est -gt $budget) {
    $cand = $sections | Where-Object { $_.Drop -gt 0 } | Sort-Object -Property Drop -Descending | Select-Object -First 1
    if (-not $cand) { break }
    $sections.Remove($cand) | Out-Null
    $dropped += $cand.Name
    $est = Get-Estimate
}

Write-Host "ZeroCool Local Ollama Runner" -ForegroundColor Cyan
Write-Host "  Stage            : $Stage"
Write-Host "  Model            : $model (num_ctx: $maxNumCtx, num_predict: $numPredict, think: $(if ($null -eq $route.think) { 'default' } else { $route.think }))"
Write-Host "  Endpoint         : $OllamaUrl"
Write-Host "  Estimated Input  : ~$est tokens (budget $budget = $maxNumCtx ctx - $numPredict output)"
if ($dropped.Count) { Write-Host "  Auto-trimmed     : dropped optional sections -> $($dropped -join ', ')" -ForegroundColor Yellow }

if ($est -gt ($maxNumCtx - 512) -and -not $AllowOver) {
    Write-Host "ERROR: Prompt (~$est tokens) cannot fit in num_ctx $maxNumCtx. Reduce -TargetFiles/the error log, or pass -AllowOver. Aborting before any model call." -ForegroundColor Red
    exit 4
}
if ($est -gt $budget) { Write-Warning "Estimated input (~$est tokens) leaves less than the reserved $numPredict output tokens; the answer may be cut short." }

if ($DryRun) {
    Write-Host "`n[DryRun] Request not sent to Ollama." -ForegroundColor Yellow
    exit 0
}

$userPrompt = (($sections | ForEach-Object { $_.Text }) -join "`n`n---`n`n") + "`n`n---`n`n## Task`n$stageTask"

$options = [ordered]@{ num_ctx = $maxNumCtx; num_predict = $numPredict; temperature = 0.2; seed = 42 }
$body = [ordered]@{
    model      = $model
    stream     = $false
    keep_alive = '10m'
    options    = $options
    messages   = @(
        @{ role = 'system'; content = $systemPrompt },
        @{ role = 'user';   content = $userPrompt }
    )
}
if ($null -ne $route.think) { $body['think'] = [bool]$route.think }
$payload = $body | ConvertTo-Json -Depth 8

Write-Host "`nSending request to Ollama..." -ForegroundColor Yellow
$sw = [System.Diagnostics.Stopwatch]::StartNew()
try {
    $web = Invoke-WebRequest -Uri "$OllamaUrl/api/chat" -Method Post -ContentType 'application/json; charset=utf-8' -Body ($utf8NoBom.GetBytes($payload)) -UseBasicParsing -TimeoutSec 3600
} catch {
    throw "Failed to reach Ollama at '$OllamaUrl/api/chat'. Ensure Ollama is running and '$model' is installed ('ollama pull $model'). Details: $($_.Exception.Message)"
}
$sw.Stop()
$response = [System.Text.Encoding]::UTF8.GetString($web.RawContentStream.ToArray()) | ConvertFrom-Json

$content = [string]$response.message.content
$content = [regex]::Replace($content, '(?s)<think>.*?</think>', '').Trim()

$promptTokens = 0; $outTokens = 0
if ($response.PSObject.Properties['prompt_eval_count']) { $promptTokens = [int]$response.prompt_eval_count }
if ($response.PSObject.Properties['eval_count']) { $outTokens = [int]$response.eval_count }
$truncated = ($promptTokens -ge ($maxNumCtx - 16))

# ---------- ledger ----------
if (-not $NoLedger) {
    $ledger = '.ai\ledger.csv'
    if (-not (Test-Path -Path $ledger -PathType Leaf)) { [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $ledger), "timestamp,slice,stage,model,prompt_tokens,output_tokens,seconds,note`r`n", $utf8NoBom) }
    $note = if ($truncated) { 'TRUNCATED' } elseif ($dropped.Count) { 'trimmed:' + ($dropped -join '+') } else { '' }
    $row = '{0},{1},{2},{3},{4},{5},{6},{7}' -f (Get-Date -Format 's'), $SliceId, $Stage, $model, $promptTokens, $outTokens, [math]::Round($sw.Elapsed.TotalSeconds, 1), $note
    [System.IO.File]::AppendAllText((Join-Path (Get-Location).Path $ledger), $row + "`r`n", $utf8NoBom)
}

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

Write-Host ("Actual Tokens    : prompt={0}, output={1}, total={2} / {3} ({4}s)" -f $promptTokens, $outTokens, ($promptTokens + $outTokens), $maxNumCtx, [math]::Round($sw.Elapsed.TotalSeconds, 1)) -ForegroundColor DarkGray
exit $exit
