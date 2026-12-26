[CmdletBinding()]
param(
    [switch]$ResetData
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
    throw 'Docker CLI was not found on PATH. Install Docker Desktop and try again.'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    if ((Invoke-Native -Command 'docker' -Arguments @('info') -Quiet) -ne 0) {
        throw 'Docker is not running. Start Docker Desktop and try again.'
    }

    if ($ResetData) {
        Write-Host 'Stopping containers and wiping PostgreSQL volume...' -ForegroundColor Yellow
        if ((Invoke-Native -Command 'docker' -Arguments @('compose', 'down', '-v')) -ne 0) {
            throw 'docker compose down -v failed.'
        }
    }

    Write-Host 'Starting PostgreSQL and MailDev containers...' -ForegroundColor Cyan
    if ((Invoke-Native -Command 'docker' -Arguments @('compose', 'up', '-d', '--wait')) -ne 0) {
        throw 'docker compose up -d --wait failed.'
    }

    $null = Invoke-Native -Command 'docker' -Arguments @('compose', 'ps')
    Write-Host ''
    Write-Host 'Containers ready:' -ForegroundColor Green
    Write-Host '  PostgreSQL : localhost:5432 (db: zerocoolvenue)'
    Write-Host '  MailDev UI : http://localhost:1080 (SMTP: localhost:1025)'
}
finally {
    Pop-Location
}
