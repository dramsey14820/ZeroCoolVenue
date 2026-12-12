<#
.SYNOPSIS
    Installs (or removes) a git pre-commit hook that runs the deterministic gate before every commit.

.DESCRIPTION
    The hook runs .ai\verify-slice.ps1 (dotnet build -warnaserror + dotnet test). With -Ui it also runs
    .ai\ui\verify-ui.ps1 -SkipBuild when CSS/Razor files are staged. The UI loop's checkpoint commits use
    --no-verify, so the hook never recurses. Bypass manually with: git commit --no-verify

.EXAMPLE
    .\.ai\install-hooks.ps1 -Ui

.EXAMPLE
    .\.ai\install-hooks.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [switch]$Ui,
    [switch]$Uninstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$gitDir = (& git rev-parse --git-dir).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Not inside a git repository.' }
$hook = Join-Path $gitDir 'hooks\pre-commit'

if ($Uninstall) {
    if (Test-Path $hook) { Remove-Item $hook -Force; Write-Host "Removed $hook" -ForegroundColor Green } else { Write-Host 'No pre-commit hook installed.' }
    return
}

$ps = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File'
$lines = @(
    '#!/bin/sh',
    '# ZeroCool pipeline pre-commit gate (remove with .ai/install-hooks.ps1 -Uninstall)',
    "$ps .ai/verify-slice.ps1 || { echo 'pre-commit: build/test gate failed (see .ai/last-error.txt). Bypass: git commit --no-verify'; exit 1; }"
)
if ($Ui) {
    $lines += 'if git diff --cached --name-only | grep -E "\.(razor|css)$" > /dev/null; then'
    $lines += "  $ps .ai/ui/verify-ui.ps1 -SkipBuild -SkipIfDisabled || { echo 'pre-commit: UI gate failed (see .ai/last-ui-diff.txt). Bypass: git commit --no-verify'; exit 1; }"
    $lines += 'fi'
}
New-Item -ItemType Directory -Force -Path (Split-Path $hook) | Out-Null
[System.IO.File]::WriteAllText($hook, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Installed $hook$(if ($Ui) { ' (build/test + UI gate)' } else { ' (build/test gate)' })" -ForegroundColor Green

