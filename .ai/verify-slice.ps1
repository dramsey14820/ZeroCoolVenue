<#
.SYNOPSIS
    Runs the Stage 5 deterministic gate (build, test, CSS checks, visual gate) and captures concise errors for the local Fix stage.

.DESCRIPTION
    Order (stops at the first red step; every step costs ZERO LLM tokens):
      1. dotnet format --verify-no-changes   (only with -FormatCheck)
      2. dotnet build -warnaserror
      3. dotnet test
      4. Deterministic CSS checks (v3, before any model review) on the slice's .razor / .razor.css files:
           ZC1001  no inline style="..." attributes (escape hatch: a 'zc-allow-inline-style' comment on that line / the line above)
           ZC1002  no hard-coded hex colors in .razor.css (use var(--color-*) tokens)
           ZC1003  no hard-coded px spacing (margin/padding/gap/inset/radius) in .razor.css (use var(--space-*) / var(--radius-*))
           ZC1004  every var(--x) used must be defined in app.css (or in the same .razor.css)
           ZC1005  no Bootstrap / Tailwind class names (classes the project styles itself are fine)
      5. Playwright visual gate (UI slices only, when a reference website is configured and the UI tools are installed):
         renders the slice's routes at the configured viewports (mobile / tablet / desktop) against the Blazor Server
         host, diffs them against the captured reference (computed styles, boxes, pixel bands) and writes a text summary
         to .ai\last-visual-diff.txt. The fixer never needs to see an image - it gets numbers.

    On failure it writes a concise log to .ai\last-error.txt (build/test/CSS checks) or .ai\last-visual-diff.txt (visual gate),
    counts the Stage 5 attempt for the slice (.ai\out\attempts-<slice>.txt, reset on green) and prints the exact next command.
    Retry cap: logic slices 2; UI slices 3 once the visual gate exists (models.json retryCaps); after that escalate to a frontier model.

    Exit codes: 0 green | 1 red (build/test/css/visual; dotnet's own exit code for build/test) | 2 visual gate could not run (tool error)

.EXAMPLE
    .\.ai\verify-slice.ps1

.EXAMPLE
    .\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-03.md -FormatCheck

.EXAMPLE
    .\.ai\verify-slice.ps1 -CssChecksOnly      # just the five CSS checks, no dotnet
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$Target = '',

    [Parameter(Mandatory = $false)]
    [string]$ErrorLogPath = '.ai\last-error.txt',

    [Parameter(Mandatory = $false)]
    [int]$MaxErrorLines = 120,

    [Parameter(Mandatory = $false)]
    [switch]$FormatCheck,

    [Parameter(Mandatory = $false)]
    [string]$SlicePath = '',

    [Parameter(Mandatory = $false)]
    [string]$VisualDiffPath = '.ai\last-visual-diff.txt',

    [switch]$SkipCssChecks,
    [switch]$SkipVisual,
    [switch]$CssChecksOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Continue'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# ---------------------------------------------------------------- helpers
function Get-Utf8Text { param([string]$Path) return [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $Path).Path, [System.Text.Encoding]::UTF8) }

function Get-ModelsCap {
    param([string]$Key, [int]$Default)
    try {
        if (Test-Path -Path '.ai\models.json' -PathType Leaf) {
            $mj = Get-Utf8Text -Path '.ai\models.json' | ConvertFrom-Json
            if ($mj.PSObject.Properties['retryCaps'] -and $mj.retryCaps.PSObject.Properties[$Key]) { return [int]$mj.retryCaps.$Key }
        }
    } catch { }
    return $Default
}

function Get-SliceInfo {
    param([string]$Path)
    # Resolve the active slice: explicit -SlicePath, else the newest numbered slice that is not Done.
    if ([string]::IsNullOrWhiteSpace($Path)) {
        if (Test-Path -Path '.ai\slices' -PathType Container) {
            $cands = @(Get-ChildItem -Path '.ai\slices' -Filter 'slice-*.md' -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -match '^slice-\d+.*\.md$' } | Sort-Object LastWriteTime -Descending)
            foreach ($c in $cands) {
                $txt = Get-Utf8Text -Path $c.FullName
                if ($txt -notmatch '(?im)^\s*-?\s*\*\*Status\*\*\s*:\s*`?Done`?') { $Path = $c.FullName; break }
            }
        }
    }
    $info = [ordered]@{ Path = ''; Id = 'slice-unknown'; Type = 'Logic'; Targets = @(); Routes = @(); Scope = ''; Text = '' }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -Path $Path -PathType Leaf)) { return [pscustomobject]$info }
    $t = Get-Utf8Text -Path $Path
    $info.Path = (Resolve-Path -LiteralPath $Path).Path
    $info.Text = $t
    if ($Path -match '(slice-[A-Za-z0-9]+)') { $info.Id = $Matches[1] }
    $m = [regex]::Match($t, '(?im)^\s*-?\s*\*\*Type\*\*\s*:\s*`?(UI|Logic)`?')
    if ($m.Success) { $info.Type = $(if ($m.Groups[1].Value -ieq 'UI') { 'UI' } else { 'Logic' }) }
    elseif ($t -match '`[^`\r\n]+\.(razor|razor\.css)`' -or $t -match '`[^`\r\n]*app\.css`') { $info.Type = 'UI' }
    $targets = @()
    foreach ($tm in [regex]::Matches($t, '`([^`\r\n]+?\.(?:razor\.css|razor|css))`')) {
        $p = $tm.Groups[1].Value.Trim().TrimStart('.', '/', '\') -replace '/', '\'
        if ($p -match '[<>*?]') { continue }
        if ($targets -notcontains $p) { $targets += $p }
    }
    $info.Targets = $targets
    foreach ($line in ($t -split "`r?`n")) {
        if ($line -match '\*\*Route\(s\)\*\*') {
            $info.Routes = @([regex]::Matches(($line -replace '\([^)]*\)', ''), '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value })
        } elseif ($line -match '\*\*Scope blocks\*\*') {
            $info.Scope = (@([regex]::Matches(($line -replace '\([^)]*\)', ''), '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value }) -join ',')
        }
    }
    return [pscustomobject]$info
}

$excludeRx = '\\(bin|obj|node_modules|\.git|\.vs|\.ai|\.agents|reference)\\|\\wwwroot\\lib\\'
function Get-RepoFiles {
    param([string[]]$Extensions)   # e.g. '.css','.razor'
    $root = (Get-Location).Path
    $files = @()
    $inGit = $false
    try { & git rev-parse --is-inside-work-tree 2>$null | Out-Null; $inGit = ($LASTEXITCODE -eq 0) } catch { $inGit = $false }
    if ($inGit) {
        $globs = @($Extensions | ForEach-Object { "*$_" })
        $files = @(& git ls-files --cached --others --exclude-standard -- @globs 2>$null | ForEach-Object { Join-Path $root ($_ -replace '/', '\') })
    } else {
        $files = @(Get-ChildItem -Path $root -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $Extensions -contains $_.Extension.ToLowerInvariant() } | ForEach-Object { $_.FullName })
    }
    return @($files | Where-Object { (Test-Path -LiteralPath $_ -PathType Leaf) -and ($_ -notmatch $excludeRx) })
}

function Get-RelPath { param([string]$Full) return $Full.Replace((Get-Location).Path + '\', '') }

function Remove-CssComments {
    param([string]$Text)
    return [regex]::Replace($Text, '(?s)/\*.*?\*/', { param($m) ("`n" * ([regex]::Matches($m.Value, "`n").Count)) })
}

# ---------------------------------------------------------------- CSS checks (deterministic, zero tokens)
$bootstrapRx = '^(btn(-[a-z0-9-]+)?|container(-fluid|-sm|-md|-lg|-xl|-xxl)?|row|col(-(xs|sm|md|lg|xl|xxl))?(-(\d{1,2}|auto))?|d-(none|flex|block|inline|inline-block|inline-flex|grid)|justify-content-[a-z]+|align-items-[a-z]+|align-self-[a-z]+|flex-(row|column|wrap|fill)|navbar(-[a-z]+)?|nav-(link|item|tabs|pills)|form-(control|group|select|label|check|check-input|text)|card(-body|-header|-footer|-title|-text)?|alert(-[a-z]+)?|badge(-[a-z]+)?|list-group(-item)?|modal(-[a-z]+)?|dropdown(-[a-z]+)?|[mp][trblxy]?-(auto|[0-5])|g[xy]?-[0-5]|text-(center|start|end|left|right|muted|primary|secondary|success|danger|warning|info|light|dark|white|uppercase|lowercase|capitalize)|bg-(primary|secondary|success|danger|warning|info|light|dark|white)|rounded(-[a-z0-9]+)?|shadow(-sm|-lg|-none)?|w-(25|50|75|100|auto)|h-(25|50|75|100|auto)|fw-[a-z]+|fs-[1-6]|display-[1-6]|visually-hidden|sr-only|position-(relative|absolute|fixed|static|sticky)|float-(start|end|left|right)|clearfix|spinner-(border|grow)|progress(-bar)?|breadcrumb(-item)?|pagination|page-(item|link)|input-group(-text)?)$'
$tailwindRx = '^((sm|md|lg|xl|2xl|hover|focus|active|dark|group-hover|disabled|first|last):[^\s]+|(items|justify|content|self|place)-(start|end|center|between|around|evenly|stretch|baseline)|(gap|space-[xy]|[mp][trblxy]?|w|h|min-w|max-w|min-h|max-h|inset|top|left|right|bottom|z|basis|grow|shrink|order|col-span|row-span|grid-cols|grid-rows|leading|tracking|opacity|ring|divide)-(\d+(\.\d+)?|px|auto|full|screen|min|max|fit|\d+/\d+|\[[^\]]+\])|text-(xs|sm|base|lg|xl|[2-9]xl)|(bg|text|border|from|to|via|fill|stroke|ring|divide|outline|shadow)-[a-z]+-\d{2,3}|(bg|text|border)-(white|black|transparent|current)|font-(thin|light|normal|medium|semibold|bold|extrabold|black|sans|serif|mono)|rounded(-(none|sm|md|lg|xl|2xl|3xl|full|[trbl]{1,2}(-[a-z0-9]+)?))?|shadow-(sm|md|lg|xl|2xl|inner|none)|(flex|inline-flex)-(row|col|wrap|1|auto|none|nowrap)|grid-cols-\d+|truncate|uppercase|lowercase|capitalize|antialiased)$'

function Invoke-CssChecks {
    param([string[]]$Files)
    $findings = [System.Collections.Generic.List[string]]::new()
    $razor = @($Files | Where-Object { $_ -match '\.razor$' })
    $razorCss = @($Files | Where-Object { $_ -match '\.razor\.css$' })

    # token definitions: app.css (+ local @import files, e.g. tokens.css / fonts.css)
    $defined = [System.Collections.Generic.HashSet[string]]::new()
    $appCss = @(Get-RepoFiles -Extensions @('.css') | Where-Object { [System.IO.Path]::GetFileName($_) -ieq 'app.css' })
    $queue = [System.Collections.Generic.Queue[string]]::new()
    foreach ($a in $appCss) { $queue.Enqueue($a) }
    $seen = [System.Collections.Generic.HashSet[string]]::new()
    while ($queue.Count -gt 0) {
        $f = $queue.Dequeue()
        if (-not $seen.Add($f)) { continue }
        $txt = Remove-CssComments (Get-Utf8Text -Path $f)
        foreach ($dm in [regex]::Matches($txt, '(?m)(--[\w-]+)\s*:')) { [void]$defined.Add($dm.Groups[1].Value) }
        foreach ($im in [regex]::Matches($txt, '@import\s+(?:url\()?\s*[''"]([^''"]+)[''"]')) {
            $ref = $im.Groups[1].Value
            if ($ref -match '^(https?:)?//') { continue }
            $cand = Join-Path (Split-Path -Path $f -Parent) ($ref -replace '/', '\')
            if (Test-Path -LiteralPath $cand -PathType Leaf) { $queue.Enqueue((Resolve-Path -LiteralPath $cand).Path) }
        }
    }

    # classes the project styles itself are never flagged as Bootstrap/Tailwind
    $ownClasses = $null
    if ($razor.Count -gt 0) {
        $ownClasses = [System.Collections.Generic.HashSet[string]]::new()
        foreach ($cf in (Get-RepoFiles -Extensions @('.css'))) {
            $ct = Remove-CssComments (Get-Utf8Text -Path $cf)
            foreach ($cm in [regex]::Matches($ct, '\.(-?[_a-zA-Z][\w-]*)')) { [void]$ownClasses.Add($cm.Groups[1].Value) }
        }
    }

    # ZC1001 inline style, ZC1005 bootstrap/tailwind classes  (.razor)
    foreach ($f in $razor) {
        $txt = Get-Utf8Text -Path $f
        $rel = Get-RelPath $f
        $lines = $txt -split "`n"
        foreach ($sm in [regex]::Matches($txt, '(?is)<[A-Za-z][^<>]*?\sstyle\s*=')) {
            $ln = ($txt.Substring(0, $sm.Index + $sm.Length) -split "`n").Count
            $here = $lines[$ln - 1]; $prev = if ($ln -ge 2) { $lines[$ln - 2] } else { '' }
            if ($here -match 'zc-allow-inline-style' -or $prev -match 'zc-allow-inline-style') { continue }
            $findings.Add("error ZC1001: ${rel}($ln): inline style=`"...`" attribute is not allowed. Move the declaration into the component's .razor.css using design tokens.")
        }
        foreach ($cm in [regex]::Matches($txt, '(?i)\bclass\s*=\s*"([^"]*)"')) {
            $val = [regex]::Replace($cm.Groups[1].Value, '@\([^)]*\)|@\{[^}]*\}|@[\w.]+(\([^)]*\))?', ' ')
            $ln = ($txt.Substring(0, $cm.Index) -split "`n").Count
            foreach ($tok in ($val -split '\s+' | Where-Object { $_ })) {
                if ($ownClasses.Contains($tok)) { continue }
                if ($tok -cmatch $bootstrapRx -or $tok -cmatch $tailwindRx) {
                    $findings.Add("error ZC1005: ${rel}($ln): class `"$tok`" looks like a Bootstrap/Tailwind utility. Define your own class in the component's .razor.css (pure CSS Grid/Flexbox + tokens).")
                }
            }
        }
    }

    # ZC1002 hex, ZC1003 px, ZC1004 undefined var  (.razor.css)
    $spacingProp = '^(margin|padding|gap|row-gap|column-gap|inset|top|right|bottom|left|border-radius|margin-[a-z-]+|padding-[a-z-]+|border-[a-z]+-radius)$'
    foreach ($f in $razorCss) {
        $rel = Get-RelPath $f
        $txt = Remove-CssComments (Get-Utf8Text -Path $f)
        $local = [System.Collections.Generic.HashSet[string]]::new()
        foreach ($dm in [regex]::Matches($txt, '(?m)(--[\w-]+)\s*:')) { [void]$local.Add($dm.Groups[1].Value) }
        $lineNo = 0
        foreach ($line in ($txt -split "`n")) {
            $lineNo++
            $work = $line
            if ($work -match '^\s*@') { continue }
            # undefined custom properties (checked on the raw line so fallbacks count too)
            foreach ($vm in [regex]::Matches($work, 'var\(\s*(--[\w-]+)')) {
                $name = $vm.Groups[1].Value
                if (-not $defined.Contains($name) -and -not $local.Contains($name)) {
                    $where = if ($appCss.Count -eq 0) { 'no app.css was found (run the style-extraction skill once per app)' } else { 'it is not defined in app.css' }
                    $findings.Add("error ZC1004: ${rel}($lineNo): var($name) is used but $where. Use an existing token or add it to app.css.")
                }
            }
            if ($work.Contains('{')) { $work = $work.Substring($work.LastIndexOf('{') + 1) }
            foreach ($seg in ($work -split ';')) {
                $dm = [regex]::Match($seg, '^\s*([a-zA-Z-]+)\s*:\s*(.+?)\s*$')
                if (-not $dm.Success) { continue }
                $prop = $dm.Groups[1].Value.ToLowerInvariant()
                $val = $dm.Groups[2].Value -replace '\}\s*$', ''
                $val = [regex]::Replace($val, 'var\([^)]*\)', ' ')           # token references are fine
                $val = [regex]::Replace($val, 'url\([^)]*\)', ' ')
                if ($val -match '#[0-9a-fA-F]{3,8}\b') {
                    $findings.Add("error ZC1002: ${rel}($lineNo): hard-coded color in '${prop}: $($dm.Groups[2].Value.Trim())'. Use a var(--color-*) token from app.css.")
                }
                if ($prop -match $spacingProp -and $val -match '(?<![\w.])(?:[1-9]\d*(?:\.\d+)?|0\.\d+)px\b') {
                    $findings.Add("error ZC1003: ${rel}($lineNo): hard-coded px in '${prop}: $($dm.Groups[2].Value.Trim())'. Use var(--space-*) / var(--radius-*) tokens.")
                }
            }
        }
    }
    return @($findings)
}

# ---------------------------------------------------------------- failure reporting
$slice = Get-SliceInfo -Path $SlicePath
$failFile = Join-Path '.ai\out' ("attempts-" + $slice.Id + '.txt')

function Step-Attempt {
    $n = 0
    if (Test-Path -Path $failFile -PathType Leaf) { [void][int]::TryParse(((Get-Utf8Text -Path $failFile).Trim()), [ref]$n) }
    $n++
    $dir = Split-Path -Path $failFile -Parent
    if ($dir -and -not (Test-Path -Path $dir -PathType Container)) { New-Item -Path $dir -ItemType Directory -Force | Out-Null }
    [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $failFile), "$n", $utf8NoBom)
    return $n
}

function Test-HasExpertFallback {
    param([string]$StageName)
    try {
        if (Test-Path -Path '.ai\models.json' -PathType Leaf) {
            $mj = Get-Utf8Text -Path '.ai\models.json' | ConvertFrom-Json
            if ($mj.PSObject.Properties['stages'] -and $mj.stages.PSObject.Properties[$StageName]) {
                $st = $mj.stages.$StageName
                if ($st.PSObject.Properties['fallbacks'] -and $st.fallbacks) {
                    foreach ($fb in @($st.fallbacks)) {
                        if ($fb.PSObject.Properties['when']) {
                            $w = @($fb.when | ForEach-Object { ([string]$_).Trim().ToLowerInvariant() })
                            if ($w -contains 'retries-exhausted') { return $true }
                        }
                    }
                }
            }
        }
    } catch { }
    return $false
}

function Write-NextStep {
    param([int]$Attempt, [int]$Cap, [string]$Cmd, [string]$StageName = 'Fix')
    $hasExpert = Test-HasExpertFallback -StageName $StageName
    if ($Attempt -le $Cap) {
        Write-Host "Next step (local attempt $Attempt of $Cap):" -ForegroundColor Yellow
        Write-Host "  $Cmd -Attempt $Attempt -Apply" -ForegroundColor Yellow
    } elseif ($hasExpert -and $Attempt -eq ($Cap + 1)) {
        Write-Host "Next step (EXPERT local attempt $Attempt - retries-exhausted fallback before frontier escalation):" -ForegroundColor Yellow
        Write-Host "  $Cmd -Attempt $Attempt -Apply" -ForegroundColor Yellow
    } else {
        $extra = if ($hasExpert) { ' + 1 expert attempt' } else { '' }
        Write-Host "STOP: local retry cap ($Cap$extra) reached. Escalate to a frontier model (fresh chat) with the concise log + git diff." -ForegroundColor Red
    }
}

function Write-ConciseErrorLog {
    param(
        [string]$Phase,
        [string[]]$RawOutput
    )

    $filtered = @($RawOutput | Where-Object {
        $_ -match '(?i)(error\s+[A-Z]+\d+|warning\s+[A-Z]+\d+|Failed\s+|Error Message:|Stack Trace:|Expected\s+|Assert\.|Unhandled exception)'
    })

    if ($filtered.Count -eq 0) {
        $filtered = @($RawOutput | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Last 60)
    }

    $clipped = @($filtered | Select-Object -First $MaxErrorLines)

    $outDir = Split-Path -Path $ErrorLogPath -Parent
    if ($outDir -and -not (Test-Path -Path $outDir -PathType Container)) {
        New-Item -Path $outDir -ItemType Directory -Force | Out-Null
    }

    $header = @(
        "=== Stage 5 Failure ($Phase) ===",
        "Captured: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')",
        ""
    )
    Set-Content -Path $ErrorLogPath -Value ($header + $clipped) -Encoding UTF8

    $attempt = Step-Attempt
    $isUi = ($slice.Type -eq 'UI')
    $cap = Get-ModelsCap -Key 'logic' -Default 2
    if ($isUi -and $script:VisualGateExists) { $cap = Get-ModelsCap -Key 'ui' -Default 3 }
    $sliceArg = if ($slice.Path) { Get-RelPath $slice.Path } else { '.ai\slices\slice-XX.md' }
    $files = if ($Phase -like 'css checks*' -and $slice.Targets.Count) { ($slice.Targets -join ',') } else { '<files>' }

    Write-Host ""
    Write-Host "FAILED ($Phase). Concise error log saved to: $ErrorLogPath ($($clipped.Count) lines)" -ForegroundColor Red
    Write-NextStep -Attempt $attempt -Cap $cap -Cmd ".\.ai\run-stage.ps1 -Stage Fix -SlicePath $sliceArg -TargetFiles $files -ErrorLog $ErrorLogPath" -StageName 'Fix'
}

# Does the visual gate exist for this repo? (reference configured/captured AND UI tools installed)
$script:VisualGateExists = $false
$visualWhy = ''
if ($slice.Type -eq 'UI') {
    if (-not (Test-Path -Path '.ai\ui\common.ps1' -PathType Leaf) -or -not (Test-Path -Path '.ai\ui\verify-ui.ps1' -PathType Leaf)) { $visualWhy = 'UI tooling (.ai\ui) is not deployed' }
    else {
        . '.ai\ui\common.ps1'
        $ref = Get-UiReferenceStatus
        if (-not $ref.Enabled -and -not $ref.HasCapture) { $visualWhy = $ref.Reason }
        elseif (-not (Test-Path -Path '.ai\ui\node_modules\playwright' -PathType Container)) { $visualWhy = 'UI tools are not installed (run .\.ai\ui\setup-ui.ps1)' }
        elseif (-not $ref.HasCapture) { $visualWhy = 'no captured reference yet (run .\.ai\ui\capture-reference.ps1)' }
        else { $script:VisualGateExists = $true }
    }
}

if ($slice.Path) { Write-Host "Slice: $($slice.Id) (type: $($slice.Type))" -ForegroundColor DarkGray }

$targetArgs = if ([string]::IsNullOrWhiteSpace($Target)) { @() } else { @($Target) }

if (-not $CssChecksOnly) {
    # 1. Optional format check
    if ($FormatCheck) {
        Write-Host "[1/3] Running dotnet format --verify-no-changes..." -ForegroundColor Cyan
        $formatOut = & dotnet format @targetArgs --verify-no-changes --no-restore 2>&1 | ForEach-Object { $_.ToString() }
        if ($LASTEXITCODE -ne 0) {
            Write-ConciseErrorLog -Phase 'dotnet format --verify-no-changes' -RawOutput $formatOut
            exit $LASTEXITCODE
        }
    }

    # 2. Deterministic build with warnings as errors
    Write-Host "Running dotnet build -warnaserror..." -ForegroundColor Cyan
    $buildOut = & dotnet build @targetArgs -warnaserror --nologo -v minimal 2>&1 | ForEach-Object { $_.ToString() }
    if ($LASTEXITCODE -ne 0) {
        Write-ConciseErrorLog -Phase 'dotnet build -warnaserror' -RawOutput $buildOut
        exit $LASTEXITCODE
    }

    # 3. Run automated tests
    Write-Host "Running dotnet test..." -ForegroundColor Cyan
    $testOut = & dotnet test @targetArgs --no-build --nologo --verbosity minimal 2>&1 | ForEach-Object { $_.ToString() }
    if ($LASTEXITCODE -ne 0) {
        Write-ConciseErrorLog -Phase 'dotnet test' -RawOutput $testOut
        exit $LASTEXITCODE
    }
}

# 4. Deterministic CSS checks (zero tokens, before any model review)
$cssRan = $false
if (-not $SkipCssChecks) {
    $scope = @()
    foreach ($t in $slice.Targets) { if (Test-Path -LiteralPath $t -PathType Leaf) { $scope += (Resolve-Path -LiteralPath $t).Path } }
    if ($scope.Count -eq 0) {
        # no slice targets: fall back to the razor/css files git sees as changed
        try {
            $changed = @(& git status --porcelain 2>$null | ForEach-Object { if ($_.Length -gt 3) { $_.Substring(3).Trim('"') -replace '/', '\' } })
            foreach ($c in $changed) {
                if ($c -match '\.(razor|razor\.css|css)$' -and (Test-Path -LiteralPath $c -PathType Leaf)) { $scope += (Resolve-Path -LiteralPath $c).Path }
            }
        } catch { }
    }
    $scope = @($scope | Where-Object { $_ -notmatch $excludeRx } | Select-Object -Unique)
    if ($scope.Count -gt 0) {
        Write-Host "Running deterministic CSS checks on $($scope.Count) file(s) (no tokens)..." -ForegroundColor Cyan
        $cssRan = $true
        $cssFindings = @(Invoke-CssChecks -Files $scope)
        if ($cssFindings.Count -gt 0) {
            Write-ConciseErrorLog -Phase "css checks: $($cssFindings.Count) violation(s)" -RawOutput $cssFindings
            exit 1
        }
    } else {
        Write-Host 'CSS checks: no .razor / .razor.css files in scope - skipped.' -ForegroundColor DarkGray
    }
}

# 5. Playwright visual gate (UI slices with a reference site)
$visualRan = $false
if ($CssChecksOnly) {
    # css checks only
} elseif ($SkipVisual) {
    Write-Host 'Visual gate: skipped (-SkipVisual).' -ForegroundColor DarkGray
} elseif ($slice.Type -ne 'UI') {
    # logic slice: nothing to render
} elseif (-not $script:VisualGateExists) {
    Write-Host "Visual gate: skipped ($visualWhy). UI slice falls back to the logic retry cap (2) and bUnit." -ForegroundColor DarkGray
} else {
    Write-Host 'Running Playwright visual gate (mobile/tablet/desktop vs the reference; no tokens)...' -ForegroundColor Cyan
    $vp = @{ SkipBuild = $true }
    if ($slice.Routes.Count) { $vp['Routes'] = $slice.Routes }
    if ($slice.Scope) { $vp['Scope'] = $slice.Scope }
    & '.\.ai\ui\verify-ui.ps1' @vp
    $vcode = $LASTEXITCODE
    $visualRan = $true
    if ($vcode -eq 2) {
        Write-Host 'Visual gate could not run (tool/setup error). See the output above; fix the setup, then re-run. Not counted as a Stage 5 attempt.' -ForegroundColor Red
        exit 2
    }
    if ($vcode -ne 0) {
        $outDir = Split-Path -Path $VisualDiffPath -Parent
        if ($outDir -and -not (Test-Path -Path $outDir -PathType Container)) { New-Item -Path $outDir -ItemType Directory -Force | Out-Null }
        $body = if (Test-Path -Path '.ai\last-ui-diff.txt' -PathType Leaf) { (Get-Utf8Text -Path '.ai\last-ui-diff.txt').TrimStart([char]0xFEFF) } else { '(verify-ui.ps1 wrote no report)' }
        $hdr = "VISUAL GATE FAILED ($($slice.Id); routes: $(if ($slice.Routes.Count) { $slice.Routes -join ', ' } else { 'auto' }); scope: $(if ($slice.Scope) { $slice.Scope } else { 'all' })). expected = reference, actual = app."
        [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $VisualDiffPath), $hdr + "`r`n" + $body, $utf8NoBom)

        $attempt = Step-Attempt
        $cap = Get-ModelsCap -Key 'ui' -Default 3
        $sliceArg = if ($slice.Path) { Get-RelPath $slice.Path } else { '.ai\slices\slice-XX.md' }
        $cssTargets = @($slice.Targets | Where-Object { $_ -match '\.razor\.css$' })
        $files = if ($cssTargets.Count) { $cssTargets -join ',' } else { '<the slice .razor.css>' }
        Write-Host ""
        Write-Host "FAILED (visual gate). Diff summary saved to: $VisualDiffPath" -ForegroundColor Red
        Write-NextStep -Attempt $attempt -Cap $cap -Cmd ".\.ai\run-stage.ps1 -Stage UiFix -SlicePath $sliceArg -TargetFiles $files -VisualDiff $VisualDiffPath" -StageName 'UiFix'
        exit 1
    }
    if (Test-Path -Path $VisualDiffPath -PathType Leaf) { Remove-Item -Path $VisualDiffPath -Force }
}

# Clean up stale logs + attempt counter on green pass
foreach ($stale in @($ErrorLogPath, $failFile)) {
    if (Test-Path -Path $stale -PathType Leaf) { Remove-Item -Path $stale -Force }
}

Write-Host ""
$parts = @()
if (-not $CssChecksOnly) { $parts += 'dotnet build -warnaserror and dotnet test' }
if ($cssRan) { $parts += 'CSS checks' }
if ($visualRan) { $parts += 'visual gate' }
if ($parts.Count -eq 0) { $parts += 'nothing to check' }
Write-Host ("PASSED: " + ($parts -join ', ') + " are 100% green.") -ForegroundColor Green
exit 0
