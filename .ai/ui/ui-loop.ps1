<#
.SYNOPSIS
    Automated UI-fidelity loop (Stage U3/U4): verify -> local model patch -> verify, with safety branch, auto-revert and stall detection.

.DESCRIPTION
    Zero frontier tokens. Each iteration:
      1. snapshot the target files
      2. run .ai\run-stage.ps1 -Stage UiFix (or UiImplement when files are missing) with -Apply
         (the model may only write the slice's target files)
      3. run .ai\ui\verify-ui.ps1 and read the score from .ai\ui\out\ui-report.json
      4. score improved  -> keep + git checkpoint commit
         not improved    -> restore the snapshot, remember why, try again
    Stops when the gate passes, when 3 attempts in a row fail to improve (stalled), or at -MaxIterations.
    On pass: locks the passing elements as a regression baseline. On stall: writes an escalation packet
    (.ai\escalation.md) for a single frontier-model call.

    Everything happens on a safety branch (ui/<slice-id>) unless -NoBranch is given.

.EXAMPLE
    .\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-03.md

.EXAMPLE
    .\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-03.md -Routes / -Scope 2 -MaxIterations 6
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SlicePath,
    [string[]]$Routes = @(),
    [string]$Scope = '',
    [string[]]$TargetFiles = @(),
    [string[]]$AllowedPaths = @(),
    [int]$MaxIterations = 5,
    [int]$StallAfter = 3,
    [string]$Model = '',
    [switch]$NoBranch,
    [switch]$NoCommit,
    [switch]$NoLock,
    [switch]$SkipBuild,
    [switch]$NoEscalationPacket
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"
$refStatus = Get-UiReferenceStatus
if (-not $refStatus.Enabled -and -not $refStatus.HasCapture) {
    throw "UI comparison loop requires an accessible reference website ($($refStatus.Reason)). For greenfield UI without a reference site, use standard feature-slice (Stages 3-5) with -IncludeUiRules."
}
Assert-UiTools
$started = Get-Date

if (-not (Test-Path -Path $SlicePath -PathType Leaf)) { throw "Slice not found: $SlicePath" }
$sliceId = if ($SlicePath -match '(slice-[A-Za-z0-9]+)') { $Matches[1] } else { 'ui' }
$outDir = '.ai\ui\out'
$loopDir = Join-Path $outDir "loop-$sliceId"
New-Item -ItemType Directory -Force -Path $loopDir | Out-Null

# ---- targets ----
if ($TargetFiles.Count -eq 0) { $TargetFiles = @(Get-SliceTargetFiles -SlicePath $SlicePath) }
if ($TargetFiles.Count -eq 0) { throw "No target files found in $SlicePath. Pass -TargetFiles explicitly (razor/css/cs/html paths)." }
$allowed = @(@($TargetFiles) + @($AllowedPaths) | Where-Object { $_ } | Select-Object -Unique)
Write-Host "UI loop for $sliceId" -ForegroundColor Cyan
Write-Host "  Target files : $($TargetFiles -join ', ')"

# ---- safety branch ----
$inGit = (Invoke-Git rev-parse --is-inside-work-tree).ExitCode -eq 0
if (-not $inGit) { Write-Warning 'Not a git repository: running without branch/checkpoints.'; $NoBranch = $true; $NoCommit = $true }
if ($inGit -and -not $NoBranch) {
    $cur = (Invoke-Git branch --show-current).Output.Trim()
    if ($cur -notlike 'ui/*') {
        $name = "ui/$sliceId"
        if ((Invoke-Git rev-parse --verify --quiet $name).ExitCode -eq 0) { [void](Invoke-Git switch $name) } else { [void](Invoke-Git switch -c $name) }
        Write-Host "  Branch       : $name (safety branch; squash or merge when done)" -ForegroundColor Green
    } else { Write-Host "  Branch       : $cur" }
}

function Save-Checkpoint {
    param([string]$Message)
    if ($NoCommit -or -not $inGit) { return }
    $existing = @($allowed | Where-Object { Test-Path -Path $_ -PathType Leaf })
    if ($existing.Count -eq 0) { return }
    [void](Invoke-Git add -- @existing)
    $quiet = Invoke-Git diff --cached --quiet -- @existing
    if ($quiet.ExitCode -ne 0) { [void](Invoke-Git commit --no-verify -q -m $Message -- @existing) }
}

function Save-Snapshot {
    param([string]$Dir)
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    $manifest = @()
    foreach ($f in $allowed) {
        if (Test-Path -Path $f -PathType Leaf) {
            $dest = Join-Path $Dir ($f -replace '[\\/:]', '__')
            Copy-Item -Path $f -Destination $dest -Force
            $manifest += "$f|exists"
        } else { $manifest += "$f|missing" }
    }
    Write-Utf8 -Path (Join-Path $Dir 'manifest.txt') -Text ($manifest -join "`n")
    foreach ($p in @('.ai\last-ui-diff.txt', '.ai\ui\out\ui-report.json')) {
        if (Test-Path -Path $p -PathType Leaf) { Copy-Item -Path $p -Destination (Join-Path $Dir ((Split-Path $p -Leaf) + '.pre')) -Force }
    }
}

function Restore-Snapshot {
    param([string]$Dir)
    foreach ($line in (Read-Utf8 -Path (Join-Path $Dir 'manifest.txt')) -split "`n") {
        if (-not $line) { continue }
        $f, $state = $line -split '\|'
        if ($state -eq 'exists') { Copy-Item -Path (Join-Path $Dir ($f -replace '[\\/:]', '__')) -Destination $f -Force }
        elseif (Test-Path -Path $f -PathType Leaf) { Remove-Item -Path $f -Force }
    }
    if (Test-Path (Join-Path $Dir 'last-ui-diff.txt.pre')) { Copy-Item (Join-Path $Dir 'last-ui-diff.txt.pre') '.ai\last-ui-diff.txt' -Force }
    if (Test-Path (Join-Path $Dir 'ui-report.json.pre')) { Copy-Item (Join-Path $Dir 'ui-report.json.pre') '.ai\ui\out\ui-report.json' -Force }
}

function Invoke-Verify {
    $p = @{}
    if ($Routes.Count) { $p['Routes'] = $Routes }
    if ($Scope) { $p['Scope'] = $Scope }
    if ($SkipBuild) { $p['SkipBuild'] = $true }
    $log = & "$PSScriptRoot\verify-ui.ps1" @p *>&1 | Out-String
    $code = $LASTEXITCODE
    $rep = Get-UiReportJson
    return [pscustomobject]@{ ExitCode = $code; Report = $rep; Log = $log }
}

function Add-AttemptLog {
    param([string]$Text)
    $f = Join-Path $outDir 'attempts.md'
    [System.IO.File]::AppendAllText((Join-Path (Get-Location).Path $f), $Text + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
}

# ---- baseline ----
Save-Checkpoint -Message "chore(ui-loop): baseline $sliceId"
Write-Host "`nBaseline verification..." -ForegroundColor Cyan
$v = Invoke-Verify
if ($v.ExitCode -eq 2 -or $null -eq $v.Report) { Write-Host $v.Log; throw 'Baseline verification could not run (tool/setup error). See output above and .ai\last-ui-diff.txt.' }
$startScore = [double]$v.Report.score
$best = $startScore
Write-Host "  Baseline score: $startScore ($(if ($v.Report.pass) { 'PASS' } else { 'FAIL' }))"
Add-AttemptLog "## $sliceId  $(Get-Date -Format 's')`r`nBaseline score $startScore"

$passed = [bool]$v.Report.pass
$iter = 0
$noImprove = 0
$attemptNote = Join-Path $loopDir 'previous-attempt.txt'
if (Test-Path $attemptNote) { Remove-Item $attemptNote -Force }
$stopReason = ''

while (-not $passed -and $iter -lt $MaxIterations) {
    $iter++
    $iterDir = Join-Path $loopDir "iter-$iter"
    Save-Snapshot -Dir $iterDir
    $existingTargets = @($allowed | Where-Object { Test-Path -Path $_ -PathType Leaf })
    $missingTargets = @($TargetFiles | Where-Object { -not (Test-Path -Path $_ -PathType Leaf) })
    $stage = if ($existingTargets.Count -eq 0) { 'UiImplement' } elseif ($missingTargets.Count -gt 0 -and $iter -eq 1) { 'UiImplement' } else { 'UiFix' }

    Write-Host "`nIteration $iter/$MaxIterations - $stage (best score so far: $best)" -ForegroundColor Cyan
    $rp = @{
        Stage          = $stage
        SlicePath      = $SlicePath
        AllowedPaths   = $allowed
        UiDiff         = '.ai\last-ui-diff.txt'
        Apply          = $true
        NonInteractive = $true
        OutputPath     = (Join-Path $iterDir 'model-output.md')
    }
    if ($existingTargets.Count) { $rp['TargetFiles'] = $existingTargets }
    if ((Test-Path $attemptNote) -and $stage -eq 'UiFix') { $rp['PreviousAttempt'] = $attemptNote }
    if ($Model) { $rp['Model'] = $Model }
    if ($stage -eq 'UiImplement') { $rp.Remove('PreviousAttempt') }

    $stageLog = ''
    $stageExit = 1
    try {
        $stageLog = & "$PSScriptRoot\..\run-stage.ps1" @rp *>&1 | Out-String
        $stageExit = $LASTEXITCODE
    } catch {
        $stageLog = "run-stage failed: $($_.Exception.Message)"
        $stageExit = 1
    }
    Write-Utf8 -Path (Join-Path $iterDir 'run-stage.log') -Text $stageLog
    ($stageLog -split "`r?`n" | Where-Object { $_ -match '(applied|skipped|Actual Tokens|WARNING|Auto-trimmed|Model  )' }) | ForEach-Object { Write-Host "  $_" }

    $improved = $false
    $newScore = $best
    if ($stageExit -ne 0) {
        $why = switch ($stageExit) { 2 { 'the model output contained no valid file blocks for the allowed paths' } 4 { 'the prompt was truncated / over budget' } default { "run-stage exited with $stageExit" } }
        Write-Host "  Attempt $iter produced no usable change: $why" -ForegroundColor Yellow
        Restore-Snapshot -Dir $iterDir
        Write-Utf8 -Path $attemptNote -Text "Attempt $iter produced no usable change: $why. Output files exactly as '### FILE: <path>' + fenced code block."
        Add-AttemptLog "- iter $iter ($stage): no usable change ($why)"
    } else {
        $v = Invoke-Verify
        if ($null -eq $v.Report -or $v.ExitCode -eq 2) {
            Write-Host $v.Log
            Restore-Snapshot -Dir $iterDir
            throw 'Verification crashed after applying a patch (tool error). The patch was reverted.'
        }
        $newScore = [double]$v.Report.score
        $passedNow = [bool]$v.Report.pass
        if ($passedNow -or $newScore -lt $best) {
            $improved = $true
            Write-Host "  Score $best -> $newScore ($(if ($passedNow) { 'PASS' } else { 'improved' }))" -ForegroundColor Green
            Add-AttemptLog "- iter $iter ($stage): score $best -> $newScore KEPT"
            $best = $newScore
            $passed = $passedNow
            if (Test-Path $attemptNote) { Remove-Item $attemptNote -Force }
            Save-Checkpoint -Message "chore(ui-loop): $sliceId iter $iter score $newScore"
        } else {
            Write-Host "  Score $best -> $newScore (not better): reverting this attempt" -ForegroundColor Yellow
            $head = @((Read-Utf8 -Path '.ai\last-ui-diff.txt').TrimStart([char]0xFEFF) -split "`r?`n" | Select-Object -Skip 2 -First 8) -join "`n"
            Restore-Snapshot -Dir $iterDir
            Write-Utf8 -Path $attemptNote -Text "Attempt $iter changed the files but the score went from $best to $newScore (worse or equal), so it was reverted. Resulting report began with:`n$head"
            Add-AttemptLog "- iter $iter ($stage): score $best -> $newScore REVERTED"
        }
    }

    if ($improved) { $noImprove = 0 } else { $noImprove++ }
    if (-not $passed -and $noImprove -ge $StallAfter) { $stopReason = "stalled ($noImprove attempts in a row without improvement)"; break }
}

if (-not $passed -and -not $stopReason) { $stopReason = "reached -MaxIterations ($MaxIterations)" }

# ---- finish ----
$seconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 0)
$tokens = 0
if (Test-Path '.ai\ledger.csv') {
    foreach ($row in (Import-Csv '.ai\ledger.csv')) {
        if ([datetime]$row.timestamp -ge $started -and $row.slice -eq $sliceId) { $tokens += [int]$row.prompt_tokens + [int]$row.output_tokens }
    }
}
$result = [ordered]@{
    slice = $sliceId; passed = $passed; iterations = $iter; startScore = $startScore; bestScore = $best
    model = $(if ($Model) { $Model } else { 'models.json' }); localTokens = $tokens; seconds = $seconds; stopReason = $stopReason
}
Write-Utf8 -Path (Join-Path $outDir 'loop-result.json') -Text ($result | ConvertTo-Json)

if ($passed) {
    if (-not $NoLock) {
        Write-Host "`nLocking passing elements as the regression baseline..." -ForegroundColor Cyan
        $lp = @{ Lock = $true; SkipBuild = $true }
        if ($Routes.Count) { $lp['Routes'] = $Routes }
        if ($Scope) { $lp['Scope'] = $Scope }
        & "$PSScriptRoot\verify-ui.ps1" @lp *>&1 | Out-Null
        Save-Checkpoint -Message "chore(ui-loop): $sliceId locked baseline"
    }
    Write-Host "`nUI LOOP PASSED in $iter iteration(s), $tokens local tokens, ${seconds}s." -ForegroundColor Green
    Write-Host "Next: set slice Status, run Pass-1 review (run-stage.ps1 -Stage Review), commit/squash the ui/$sliceId branch." -ForegroundColor Green
    exit 0
}

Write-Host "`nUI LOOP DID NOT CONVERGE: $stopReason. Best score $best (started at $startScore). $tokens local tokens, ${seconds}s." -ForegroundColor Yellow
if (-not $NoEscalationPacket) {
    & "$PSScriptRoot\build-escalation.ps1" -SlicePath $SlicePath -TargetFiles $TargetFiles
    Write-Host "Escalation packet ready: .ai\escalation.md - start a FRESH frontier-model chat (T2) and give it only that file (+ the listed crop images)." -ForegroundColor Yellow
}
exit 3
