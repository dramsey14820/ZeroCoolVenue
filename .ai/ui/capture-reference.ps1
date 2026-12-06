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
Assert-UiTools

$nodeArgs = @('.ai\ui\capture-reference.mjs')
if ($Url) { $nodeArgs += @('--url', $Url) }
if ($Routes.Count) { $nodeArgs += @('--routes', ($Routes -join ',')) }
if ($FontsOut) { $nodeArgs += @('--fonts-out', $FontsOut) }
if ($CssOut) { $nodeArgs += @('--css-out', $CssOut) }
if ($NoAssets) { $nodeArgs += '--no-assets' }

& node @nodeArgs
exit $LASTEXITCODE

