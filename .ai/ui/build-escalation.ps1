<#
.SYNOPSIS
    Builds the smallest possible escalation packet (.ai\escalation.md) for a frontier model after the local UI loop stalls.

.DESCRIPTION
    Contains: instructions (diff-only answer), the slice contract, the latest concise UI diff report, the attempt
    log, the current content of the target files, lessons, and a list of cropped evidence images
    (reference | app | diff) to attach. Optionally compresses a long attempt log with the local qwen3.5:4b model.

.EXAMPLE
    .\.ai\ui\build-escalation.ps1 -SlicePath .ai\slices\slice-03.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SlicePath,
    [string[]]$TargetFiles = @(),
    [string]$OutputPath = '.ai\escalation.md',
    [switch]$Compress
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

if ($TargetFiles.Count -eq 0) { $TargetFiles = @(Get-SliceTargetFiles -SlicePath $SlicePath) }
$sliceText = Read-Utf8 -Path $SlicePath
$report = if (Test-Path '.ai\last-ui-diff.txt') { (Read-Utf8 -Path '.ai\last-ui-diff.txt').TrimStart([char]0xFEFF) } else { '(no report found - run verify-ui.ps1)' }
$attempts = ''
$attemptsPath = '.ai\ui\out\attempts.md'
if (Test-Path $attemptsPath) {
    $attempts = Read-Utf8 -Path $attemptsPath
    if ($attempts.Length -gt 2500) { $attempts = '...' + $attempts.Substring($attempts.Length - 2500) }
    if ($Compress -and $attempts.Length -gt 1500 -and (Test-Path '.ai\run-stage.ps1')) {
        $tmp = '.ai\ui\out\attempts-tail.txt'
        Write-Utf8 -Path $tmp -Text $attempts
        $sumOut = '.ai\ui\out\attempts-summary.txt'
        & ".\.ai\run-stage.ps1" -Stage Summarize -InputFile $tmp -OutputPath $sumOut -NoLedger *>&1 | Out-Null
        if (Test-Path $sumOut) { $attempts = Read-Utf8 -Path $sumOut }
    }
}
$lessons = if (Test-Path '.ai\lessons.md') { Read-Utf8 -Path '.ai\lessons.md' } else { '' }

$fileBlocks = foreach ($f in $TargetFiles) {
    if (Test-Path $f -PathType Leaf) {
        $ext = [System.IO.Path]::GetExtension($f).TrimStart('.')
        $lang = switch ($ext) { 'cs' { 'csharp' } 'razor' { 'razor' } 'css' { 'css' } 'html' { 'html' } default { 'text' } }
        "### $f`n``````$lang`n" + (Read-Utf8 -Path $f) + "`n``````"
    } else { "### $f`n(file does not exist yet)" }
}

$crops = @()
if (Test-Path '.ai\ui\out\crops') { $crops = @(Get-ChildItem '.ai\ui\out\crops' -Filter *.png | Sort-Object Name | ForEach-Object { '.ai\ui\out\crops\' + $_.Name }) }

$lines = @()
$lines += '# Escalation packet'
$lines += ''
$lines += '## Instructions for the model'
$lines += '- A local 7-9B model failed to make the app match the reference site within its attempt budget. You are the second opinion.'
$lines += '- The UI report below compares the **reference site** (`expected`) against the **app** (`actual`). Fix the app, never the expectation.'
$lines += '- Work top-down: the first listed items are root causes; later `y`/`height` deltas are usually cascade.'
$lines += '- **Answer with a single unified diff (git apply format) and nothing else.** Touch only the files listed under "Files". If you need another file, answer exactly `NEED: <path>`.'
$lines += '- After the diff, add ONE line starting with `LESSON:` that states, as a generic rule, what the local model got wrong.'
$lines += ''
$lines += '## Slice contract'
$lines += $sliceText.Trim()
$lines += ''
$lines += '## Latest UI report'
$lines += '```text'
$lines += $report.Trim()
$lines += '```'
$lines += ''
$lines += '## Local attempts so far'
$lines += $(if ($attempts) { $attempts.Trim() } else { '(none)' })
$lines += ''
$lines += '## Files'
$lines += ($fileBlocks -join "`n`n")
$lines += ''
$lines += '## Evidence images (attach only these; each is reference | app | diff)'
$lines += $(if ($crops.Count) { ($crops | ForEach-Object { "- $_" }) -join "`n" } else { '- (none generated)' })
$lines += ''
$lines += '## Lessons already learned'
$lines += $(if ($lessons) { $lessons.Trim() } else { '(none)' })

Write-Utf8 -Path $OutputPath -Text ($lines -join "`n")
$size = (Get-Item $OutputPath).Length
Write-Host "Wrote $OutputPath (~$([math]::Ceiling($size / 3.5)) tokens) + $($crops.Count) evidence image(s)." -ForegroundColor Green

