<#
.SYNOPSIS
    Local model bake-off for the UI loop: runs ui-loop.ps1 with each candidate model from the same starting commit and compares results.

.DESCRIPTION
    Creates a throw-away branch ui/bakeoff-<timestamp> from HEAD, then for each model: hard-resets that branch to the
    starting commit, runs the loop (no lock, no escalation packet), and records iterations, final score, local tokens
    and seconds in .ai\ui\out\bakeoff.csv. Your original branch is restored at the end. Zero frontier tokens.
    Requires a clean working tree (the reset only ever happens on the bake-off branch).

.EXAMPLE
    .\.ai\ui\ui-bakeoff.ps1 -SlicePath .ai\slices\slice-03.md
    # Default comparison list includes qwen2.5-coder:7b, qwen3:8b, qwen3.5:9b, deepseek-r1:8b, gemma4:e4b, and deepseek-coder-v2:16b

.EXAMPLE
    .\.ai\ui\ui-bakeoff.ps1 -SlicePath .ai\slices\slice-03.md -Models qwen2.5-coder:7b,deepseek-coder-v2:16b,deepseek-r1:8b,qwen3:8b
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SlicePath,
    [string[]]$Models = @('qwen2.5-coder:7b', 'qwen3:8b', 'qwen3.5:9b', 'deepseek-r1:8b', 'gemma4:e4b', 'deepseek-coder-v2:16b'),
    [string[]]$Routes = @(),
    [string]$Scope = '',
    [string[]]$TargetFiles = @(),
    [int]$MaxIterations = 5,
    [switch]$SkipBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

if ((Invoke-Git status --porcelain).Output.Trim()) { throw 'Working tree is not clean. Commit or stash first so the bake-off can reset safely.' }
$origin = (Invoke-Git branch --show-current).Output.Trim()
$startSha = (Invoke-Git rev-parse HEAD).Output.Trim()
$branch = "ui/bakeoff-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
[void](Invoke-Git switch -c $branch)
$csv = '.ai\ui\out\bakeoff.csv'
New-Item -ItemType Directory -Force -Path (Split-Path $csv) | Out-Null
$rows = @()
$sliceId = if ($SlicePath -match '(slice-[A-Za-z0-9]+)') { $Matches[1] } else { 'ui' }

try {
    foreach ($m in $Models) {
        Write-Host "`n===== Bake-off: $m =====" -ForegroundColor Cyan
        if ((Invoke-Git branch --show-current).Output.Trim() -notlike 'ui/bakeoff-*') { throw 'Safety check failed: not on a bake-off branch.' }
        [void](Invoke-Git reset --hard $startSha)
        $p = @{ SlicePath = $SlicePath; Model = $m; MaxIterations = $MaxIterations; NoBranch = $true; NoLock = $true; NoEscalationPacket = $true }
        if ($Routes.Count) { $p['Routes'] = $Routes }
        if ($Scope) { $p['Scope'] = $Scope }
        if ($TargetFiles.Count) { $p['TargetFiles'] = $TargetFiles }
        if ($SkipBuild) { $p['SkipBuild'] = $true }
        & "$PSScriptRoot\ui-loop.ps1" @p *>&1 | ForEach-Object { Write-Host $_ }
        $res = $null
        $rf = '.ai\ui\out\loop-result.json'
        if (Test-Path $rf) { $res = (Read-Utf8 -Path $rf) | ConvertFrom-Json }
        if ($res) {
            $rows += [pscustomobject]@{ model = $m; passed = $res.passed; iterations = $res.iterations; startScore = $res.startScore; finalScore = $res.bestScore; localTokens = $res.localTokens; seconds = $res.seconds }
        } else {
            $rows += [pscustomobject]@{ model = $m; passed = $false; iterations = 0; startScore = ''; finalScore = ''; localTokens = 0; seconds = 0 }
        }
        [void](Invoke-Git reset --hard $startSha)
    }
} finally {
    if ($origin) { [void](Invoke-Git switch $origin) }
}

$rows | Export-Csv -Path $csv -NoTypeInformation -Encoding UTF8
Write-Host "`nBake-off results (lower finalScore / fewer iterations / fewer tokens is better):" -ForegroundColor Cyan
$rows | Format-Table -AutoSize | Out-String | Write-Host
Write-Host "Saved: $csv   (throw-away branch left in place: $branch - delete with: git branch -D $branch)" -ForegroundColor Green

