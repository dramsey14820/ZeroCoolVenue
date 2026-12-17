# Shared helpers for the ZeroCool UI scripts (dot-source: . "$PSScriptRoot\common.ps1")

function Read-Utf8 {
    param([Parameter(Mandatory = $true)][string]$Path)
    $full = if ([System.IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path (Get-Location).Path $Path }
    return [System.IO.File]::ReadAllText($full, [System.Text.Encoding]::UTF8)
}

function Write-Utf8 {
    param([Parameter(Mandatory = $true)][string]$Path, [Parameter(Mandatory = $true)][AllowEmptyString()][string]$Text)
    $full = if ([System.IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path (Get-Location).Path $Path }
    $dir = Split-Path -Path $full -Parent
    if ($dir -and -not (Test-Path -Path $dir -PathType Container)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [System.IO.File]::WriteAllText($full, $Text, (New-Object System.Text.UTF8Encoding($false)))
}

function Get-UiConfig {
    $p = '.ai\ui\ui.config.json'
    if (-not (Test-Path -Path $p -PathType Leaf)) { throw "Missing $p. Run from the repository root after deploy-pipeline.ps1." }
    return (Read-Utf8 -Path $p) | ConvertFrom-Json
}

function Assert-UiTools {
    if (-not (Test-Path -Path '.ai\ui\node_modules\playwright' -PathType Container)) {
        throw "UI tools are not installed. Run: .\.ai\ui\setup-ui.ps1"
    }
    if (-not (Get-Command node -ErrorAction SilentlyContinue)) { throw 'Node.js is required (https://nodejs.org).' }
}

# Extract target files from a slice: backticked paths ending in a UI source extension (tests excluded).
function Get-SliceTargetFiles {
    param([Parameter(Mandatory = $true)][string]$SlicePath)
    $text = Read-Utf8 -Path $SlicePath
    $found = [System.Collections.Generic.List[string]]::new()
    foreach ($m in [regex]::Matches($text, '`([^`\r\n]+?\.(?:razor\.css|razor\.cs|razor|css|cs|html|js))`')) {
        $p = $m.Groups[1].Value.Trim().TrimStart('.', '/', '\') -replace '/', '\'
        if ($p -match '(^|\\)(tests?|[^\\]*\.Tests)(\\|$)') { continue }
        if ($p -match '[<>*?]') { continue }
        if (-not $found.Contains($p)) { $found.Add($p) }
    }
    return @($found)
}

function Get-UiReportJson {
    $p = '.ai\ui\out\ui-report.json'
    if (-not (Test-Path -Path $p -PathType Leaf)) { return $null }
    return (Read-Utf8 -Path $p) | ConvertFrom-Json
}

function Invoke-Git {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$GitArgs)
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'   # git writes progress/info to stderr; never treat that as a terminating error
    try {
        $out = & git @GitArgs 2>&1
        $code = $LASTEXITCODE
    } finally { $ErrorActionPreference = $prev }
    return [pscustomobject]@{ ExitCode = $code; Output = (($out | ForEach-Object { $_.ToString() }) -join "`n") }
}

# Returns [pscustomobject]@{ Enabled; Url; HasCapture; Reason }
function Get-UiReferenceStatus {
    param([switch]$CheckReachable)
    $p = '.ai\ui\ui.config.json'
    if (-not (Test-Path -Path $p -PathType Leaf)) {
        return [pscustomobject]@{ Enabled = $false; Url = ''; HasCapture = $false; Reason = 'No .ai\ui\ui.config.json found.' }
    }
    $cfg = (Read-Utf8 -Path $p) | ConvertFrom-Json
    $url = if ($cfg.PSObject.Properties['referenceUrl']) { ([string]$cfg.referenceUrl).Trim() } else { '' }
    $flag = if ($cfg.PSObject.Properties['enabled']) { [bool]$cfg.enabled } else { (-not [string]::IsNullOrWhiteSpace($url) -and $url -notmatch 'YOUR-PRODUCTION-SITE') }
    $hasCap = Test-Path -Path '.ai\ui\reference\manifest.json' -PathType Leaf

    if (-not $flag -or [string]::IsNullOrWhiteSpace($url) -or $url -match 'YOUR-PRODUCTION-SITE' -or $url -notmatch '^https?://') {
        return [pscustomobject]@{ Enabled = $false; Url = $url; HasCapture = $hasCap; Reason = 'No reference website configured (ui.config.json enabled=false or referenceUrl empty).' }
    }
    if ($CheckReachable) {
        try {
            $resp = Invoke-WebRequest -Uri $url -Method Get -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
            if ([int]$resp.StatusCode -ge 400) {
                return [pscustomobject]@{ Enabled = $false; Url = $url; HasCapture = $hasCap; Reason = "Reference website returned HTTP $([int]$resp.StatusCode): $url" }
            }
        } catch {
            return [pscustomobject]@{ Enabled = $false; Url = $url; HasCapture = $hasCap; Reason = "Reference website is not accessible ($url): $($_.Exception.Message)" }
        }
    }
    return [pscustomobject]@{ Enabled = $true; Url = $url; HasCapture = $hasCap; Reason = 'OK' }
}
