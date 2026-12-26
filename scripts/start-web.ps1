[CmdletBinding()]
param(
    [ValidateSet('http', 'https')]
    [string]$LaunchProfile = 'http',
    [switch]$SkipContainers,
    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK (dotnet) was not found on PATH.'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    if (-not $SkipContainers) {
        & (Join-Path $PSScriptRoot 'start-containers.ps1')
    }

    $dotnetArgs = @(
        'run',
        '--project', 'src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj',
        '--launch-profile', $LaunchProfile
    )
    if ($NoBuild) {
        $dotnetArgs += '--no-build'
    }

    Write-Host ''
    Write-Host "Launching ZeroCoolVenue.Web (profile: $LaunchProfile)..." -ForegroundColor Cyan
    & dotnet @dotnetArgs
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
