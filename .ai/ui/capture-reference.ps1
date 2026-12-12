<#
.SYNOPSIS
    Stage U0: capture the production reference site (screenshots, computed styles, tokens, fonts). Zero LLM tokens.

.EXAMPLE
    .\.ai\ui\capture-reference.ps1

.EXAMPLE
    .\.ai\ui\capture-reference.ps1 -Url https://www.example.com -FontsOut src\MyApp.Shared.UI\wwwroot\fonts -CssOut src\MyApp.Shared.UI\wwwroot\css
#>
[CmdletBinding()]
param(
    [string]$Url,
    [string[]]$Routes = @(),
    [string]$FontsOut,
    [string]$CssOut,
    [switch]$NoAssets
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

$targetUrl = $Url
if ([string]::IsNullOrWhiteSpace($targetUrl)) {
    $st = Get-UiReferenceStatus -CheckReachable
    if (-not $st.Enabled) {
        Write-Host "SKIPPED: $($st.Reason)" -ForegroundColor Yellow
        Write-Host 'Set "enabled": true and "referenceUrl" in .ai\ui\ui.config.json (or pass -Url https://...) when an accessible reference website exists.' -ForegroundColor Yellow
        exit 2
    }
    $targetUrl = $st.Url
} else {
    try {
        $resp = Invoke-WebRequest -Uri $targetUrl -Method Get -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        if ([int]$resp.StatusCode -ge 400) { throw "HTTP $([int]$resp.StatusCode)" }
        # Persist enabled=true + referenceUrl in ui.config.json so verify-ui / ui-loop know a reference site is active
        if (Test-Path '.ai\ui\ui.config.json' -PathType Leaf) {
            $cfgObj = Get-UiConfig
            if ($cfgObj.PSObject.Properties['enabled']) { $cfgObj.enabled = $true } else { $cfgObj | Add-Member -NotePropertyName 'enabled' -NotePropertyValue $true }
            $cfgObj.referenceUrl = $targetUrl
            Write-Utf8 -Path '.ai\ui\ui.config.json' -Text ($cfgObj | ConvertTo-Json -Depth 8)
        }
    } catch {
        Write-Host "SKIPPED: Reference website is not accessible ($targetUrl): $($_.Exception.Message)" -ForegroundColor Red
        exit 2
    }
}

Assert-UiTools

$nodeArgs = @('.ai\ui\capture-reference.mjs')
if ($Url) { $nodeArgs += @('--url', $Url) }
if ($Routes.Count) { $nodeArgs += @('--routes', ($Routes -join ',')) }
if ($FontsOut) { $nodeArgs += @('--fonts-out', $FontsOut) }
if ($CssOut) { $nodeArgs += @('--css-out', $CssOut) }
if ($NoAssets) { $nodeArgs += '--no-assets' }

& node @nodeArgs
exit $LASTEXITCODE

