[CmdletBinding()]
param(
    [switch]$RemoveVolumes
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-Native {
    param(
        [Parameter(Mandatory)][string]$Command,
        [string[]]$Arguments = @(),
        [switch]$Quiet
    )

    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        if ($Quiet) {
            & $Command @Arguments 2>&1 | Out-Null
        }
        else {
            & $Command @Arguments
        }
        return $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prev
    }
}

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    throw 'Docker CLI was not found on PATH.'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    if ((Invoke-Native -Command 'docker' -Arguments @('info') -Quiet) -ne 0) {
        throw 'Docker is not running. Start Docker Desktop and try again.'
    }

    $composeArgs = @('compose', 'down')
    if ($RemoveVolumes) {
        Write-Host 'Stopping containers and removing volumes (PostgreSQL data will be wiped)...' -ForegroundColor Yellow
        $composeArgs += '-v'
    }
    else {
        Write-Host 'Stopping PostgreSQL and MailDev containers (keeping database volume)...' -ForegroundColor Cyan
    }

    if ((Invoke-Native -Command 'docker' -Arguments $composeArgs) -ne 0) {
        throw 'docker compose down failed.'
    }

    Write-Host 'Containers stopped.' -ForegroundColor Green
}
finally {
    Pop-Location
}
