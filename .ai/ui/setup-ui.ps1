<#
.SYNOPSIS
    One-time setup for the UI-fidelity tooling (zero LLM tokens): npm packages, Playwright browser, optional Ollama tuning and model pulls.

.EXAMPLE
    .\.ai\ui\setup-ui.ps1

.EXAMPLE
    .\.ai\ui\setup-ui.ps1 -OllamaTuning -PullModels
#>
[CmdletBinding()]
param(
    [switch]$SkipBrowser,
    [switch]$OllamaTuning,
    [switch]$PullModels,
    [switch]$PullFallbacks
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Continue'   # native tools (npm/npx/ollama) write to stderr; exit codes are checked explicitly
. "$PSScriptRoot\common.ps1"

if (-not (Get-Command node -ErrorAction SilentlyContinue)) { throw 'Node.js 18+ is required. Install it from https://nodejs.org and re-run.' }
$nodeVer = (node --version).TrimStart('v')
if ([int]($nodeVer.Split('.')[0]) -lt 18) { throw "Node.js 18+ required (found $nodeVer)." }
Write-Host "Node $nodeVer OK" -ForegroundColor Green

$channel = ''
try { $c0 = Get-UiConfig; if ($c0.PSObject.Properties['browserChannel']) { $channel = [string]$c0.browserChannel } } catch { $channel = '' }

Push-Location -Path (Join-Path (Get-Location).Path '.ai\ui')
try {
    Write-Host 'Installing npm packages (playwright, pixelmatch, pngjs, stylelint, axe-core)...' -ForegroundColor Cyan
    & npm install --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'npm install failed.' }

    if (-not $SkipBrowser -and [string]::IsNullOrWhiteSpace($channel)) {
        Write-Host 'Installing Playwright Chromium (one-time, ~150 MB)...' -ForegroundColor Cyan
        & npx playwright install chromium
        if ($LASTEXITCODE -ne 0) { throw 'playwright install failed.' }
    } elseif ($channel) {
        Write-Host "browserChannel='$channel' configured: using the installed browser instead of downloading Chromium." -ForegroundColor Yellow
    }
} finally { Pop-Location }

if ($OllamaTuning) {
    Write-Host 'Setting user-level Ollama environment variables (restart Ollama afterwards)...' -ForegroundColor Cyan
    [Environment]::SetEnvironmentVariable('OLLAMA_FLASH_ATTENTION', '1', 'User')
    [Environment]::SetEnvironmentVariable('OLLAMA_KV_CACHE_TYPE', 'q8_0', 'User')
    [Environment]::SetEnvironmentVariable('OLLAMA_MAX_LOADED_MODELS', '1', 'User')
    Write-Host '  OLLAMA_FLASH_ATTENTION=1, OLLAMA_KV_CACHE_TYPE=q8_0, OLLAMA_MAX_LOADED_MODELS=1' -ForegroundColor Green
    Write-Host '  Quit and restart the Ollama tray app for these to take effect.' -ForegroundColor Yellow
}

if (($PullModels -or $PullFallbacks) -and (Test-Path -Path '.ai\models.json' -PathType Leaf)) {
    if (-not (Get-Command ollama -ErrorAction SilentlyContinue)) { Write-Warning 'ollama CLI not found; skipping model pulls.' }
    else {
        $mj = (Read-Utf8 -Path '.ai\models.json') | ConvertFrom-Json
        $wantedList = [System.Collections.Generic.List[string]]::new()
        foreach ($prop in $mj.stages.PSObject.Properties) {
            if ($prop.Value.PSObject.Properties['model'] -and $prop.Value.model) { $wantedList.Add([string]$prop.Value.model) }
            if ($PullFallbacks -and $prop.Value.PSObject.Properties['fallbacks'] -and $prop.Value.fallbacks) {
                foreach ($fb in @($prop.Value.fallbacks)) {
                    if ($fb.PSObject.Properties['model'] -and $fb.model) { $wantedList.Add([string]$fb.model) }
                }
            }
        }
        if ($mj.PSObject.Properties['embedding'] -and $mj.embedding.PSObject.Properties['model'] -and $mj.embedding.model) {
            $wantedList.Add([string]$mj.embedding.model)
        }
        $wanted = @($wantedList | Select-Object -Unique)
        $have = @(& ollama list 2>$null | Select-Object -Skip 1 | ForEach-Object { ($_ -split '\s+')[0] })
        foreach ($m in $wanted) {
            $bare = $m -replace ':latest$', ''
            $hasIt = ($have -contains $m) -or ($have -contains "$bare:latest") -or ($have -contains $bare)
            if ($hasIt) { Write-Host "  have $m" -ForegroundColor DarkGray }
            else { Write-Host "  pulling $m ..." -ForegroundColor Cyan; & ollama pull $m }
        }
    }
}

Write-Host "`nNext steps:" -ForegroundColor Cyan
Write-Host '  1. Edit .ai\ui\ui.config.json (referenceUrl, app.start, appUrl).'
Write-Host '  2. .\.ai\ui\capture-reference.ps1 -FontsOut src\<App>.Shared.UI\wwwroot\fonts -CssOut src\<App>.Shared.UI\wwwroot\css'
Write-Host '  3. .\.ai\ui\verify-ui.ps1   (or .\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-XX.md)'
