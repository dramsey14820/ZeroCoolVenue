<#
.SYNOPSIS
    Stage U3 visual gate: build -> CSS lint -> visual/computed-style diff against the captured reference.

.DESCRIPTION
    1. dotnet build -warnaserror (unless -SkipBuild or build.enabled=false in ui.config.json)
    2. stylelint on *.css / *.razor.css (unless -SkipLint)
    3. Starts the app (ui.config.json app.start), renders every captured route at every viewport, and diffs
       computed styles, element boxes and screenshots against .ai\ui\reference.

    Writes a concise report to .ai\last-ui-diff.txt (and machine-readable .ai\ui\out\ui-report.json).
    Exit codes: 0 pass | 1 differences / build / lint failure | 2 tool or setup error

.EXAMPLE
    .\.ai\ui\verify-ui.ps1

.EXAMPLE
    .\.ai\ui\verify-ui.ps1 -Routes / -Scope 2,3 -Lock
#>
[CmdletBinding()]
param(
    [string[]]$Routes = @(),
    [string]$Scope = '',
    [switch]$Lock,
    [switch]$SkipBuild,
    [switch]$SkipLint,
    [switch]$NoAxe,
    [switch]$NoStart,
    [switch]$SkipIfDisabled,
    [string]$Target = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Continue'
. "$PSScriptRoot\common.ps1"

$refStatus = Get-UiReferenceStatus
if (-not $refStatus.Enabled -and -not $refStatus.HasCapture) {
    if ($SkipIfDisabled) {
        Write-Host 'UI reference comparison is disabled (no reference website configured) - skipping visual diff.' -ForegroundColor DarkGray
        exit 0
    }
    Write-Host "UI VERIFY SKIPPED: $($refStatus.Reason)" -ForegroundColor Yellow
    Write-Host 'Use standard feature-slice + verify-slice.ps1 when there is no reference website, or configure ui.config.json and run capture-reference.ps1.' -ForegroundColor Yellow
    exit 2
}

Assert-UiTools
$cfg = Get-UiConfig
$reportPath = '.ai\last-ui-diff.txt'
$utf8Bom = New-Object System.Text.UTF8Encoding($true)

function Write-GateFailure {
    param([string]$Phase, [string[]]$Lines)
    $filtered = @($Lines | Where-Object { $_ -match '(?i)(error\s+[A-Z]+\d+|warning\s+[A-Z]+\d+|Failed\s+|\berror\b)' })
    if ($filtered.Count -eq 0) { $filtered = @($Lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Last 40) }
    $filtered = @($filtered | Select-Object -First 60)
    $text = @("=== UI GATE FAILED: $Phase ===", "RESULT: FAIL  score=1000000", "Fix these first; the visual diff has not run yet.", '') + $filtered
    [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $reportPath), ($text -join "`r`n") + "`r`n", $utf8Bom)
    $json = '{"pass":false,"score":1000000,"gateFailed":"' + $Phase + '"}'
    Write-Utf8 -Path '.ai\ui\out\ui-report.json' -Text $json
    Write-Host "FAILED ($Phase). Report: $reportPath ($($filtered.Count) lines)" -ForegroundColor Red
}

# ---- 1. build ----
$buildEnabled = $true
if ($cfg.PSObject.Properties['build'] -and $cfg.build.PSObject.Properties['enabled']) { $buildEnabled = [bool]$cfg.build.enabled }
if ($buildEnabled -and -not $SkipBuild) {
    $t = if ($Target) { $Target } elseif ($cfg.PSObject.Properties['build'] -and $cfg.build.PSObject.Properties['target']) { [string]$cfg.build.target } else { '' }
    $targetArgs = if ([string]::IsNullOrWhiteSpace($t)) { @() } else { @($t) }
    Write-Host 'Running dotnet build -warnaserror...' -ForegroundColor Cyan
    $buildOut = & dotnet build @targetArgs -warnaserror --nologo -v minimal 2>&1 | ForEach-Object { $_.ToString() }
    if ($LASTEXITCODE -ne 0) { Write-GateFailure -Phase 'dotnet build -warnaserror' -Lines $buildOut; exit 1 }
}

# ---- 2. css lint ----
$lintLines = @()
$stylelint = '.ai\ui\node_modules\.bin\stylelint.cmd'
if (-not $SkipLint -and (Test-Path -Path $stylelint -PathType Leaf)) {
    $exclude = '\\(bin|obj|node_modules|\.git|\.vs|\.ai|\.agents|lib|reference)\\'
    $cssFiles = @(Get-ChildItem -Path (Get-Location).Path -Recurse -File -Include *.css -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch $exclude -and $_.Name -notmatch '\.min\.css$' } |
        ForEach-Object { $_.FullName })
    if ($cssFiles.Count -gt 0) {
        Write-Host "Running stylelint on $($cssFiles.Count) CSS file(s)..." -ForegroundColor Cyan
        $lintOut = & $stylelint --config '.ai\ui\.stylelintrc.json' --formatter unix --allow-empty-input @cssFiles 2>&1 | ForEach-Object { $_.ToString() }
        if ($LASTEXITCODE -ne 0) {
            $root = (Get-Location).Path + '\'
            $lintLines = @($lintOut | Where-Object { $_ -match ':\d+:\d+:' } | ForEach-Object { $_.Replace($root, '').Replace('/', '\') } | Select-Object -First 25)
            if ($lintLines.Count -eq 0) { $lintLines = @($lintOut | Select-Object -First 10) }
        }
    }
}

# ---- 3. visual diff ----
$nodeArgs = @('.ai\ui\verify-ui.mjs')
foreach ($r in $Routes) { $nodeArgs += @('--route', $r) }
if ($Scope) { $nodeArgs += @('--scope', $Scope) }
if ($Lock -and $lintLines.Count -eq 0) { $nodeArgs += '--lock' }
if ($NoAxe) { $nodeArgs += '--no-axe' }
if ($NoStart) { $nodeArgs += '--no-start' }
Write-Host 'Running visual diff (this renders every route/viewport; no LLM tokens)...' -ForegroundColor Cyan
& node @nodeArgs
$nodeExit = $LASTEXITCODE

if ($nodeExit -eq 2) { exit 2 }

if ($lintLines.Count -gt 0 -and (Test-Path -Path $reportPath -PathType Leaf)) {
    $report = (Read-Utf8 -Path $reportPath).TrimStart([char]0xFEFF) -split "`r?`n"
    $head = @($report | Select-Object -First 1)
    $rest = @($report | Select-Object -Skip 1)
    $rest = @($rest | ForEach-Object { $_ -replace '^RESULT: PASS', 'RESULT: FAIL (css lint)' })
    $lintBlock = @("CSS LINT (stylelint): $($lintLines.Count) issue(s) - fix with the first priority:") + @($lintLines | ForEach-Object { "    $_" })
    $merged = $head + $rest[0..2] + $lintBlock + @($rest | Select-Object -Skip 3)
    [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $reportPath), ($merged -join "`r`n"), $utf8Bom)
    Write-Host "CSS lint: $($lintLines.Count) issue(s) added to $reportPath" -ForegroundColor Yellow
    $rj = Get-UiReportJson
    if ($rj) {
        $rj.pass = $false
        $rj.score = [math]::Round([double]$rj.score + $lintLines.Count, 1)
        Write-Utf8 -Path '.ai\ui\out\ui-report.json' -Text ($rj | ConvertTo-Json -Depth 5)
    }
    if ($nodeExit -eq 0) { $nodeExit = 1 }
}

exit $nodeExit
