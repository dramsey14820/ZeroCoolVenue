<#
.SYNOPSIS
    RAM / VRAM preflight for local Ollama models: "can this model load right now, and if not, what should I do?"

.DESCRIPTION
    Called by .ai\run-stage.ps1 before every Ollama call (it returns immediately for small models). Measures live
    values (nothing to install on Windows):
      - free system RAM          Get-CimInstance Win32_OperatingSystem
      - free / total VRAM        nvidia-smi (ships with the NVIDIA driver)
      - what Ollama has loaded   GET /api/ps  (a model that is already loaded needs nothing more)
    Because Ollama evicts the previous model when OLLAMA_MAX_LOADED_MODELS=1, only the INCOMING model is counted:
    when that variable is 1, the memory held by the currently loaded model is added back to the "free" numbers.
    "Pulled" does not mean "loaded".

    Memory budget table (weights + KV cache at the stage's num_ctx + ~1 GB headroom) is kept below in
    $MemoryProfiles (this file is always overwritten on re-deploy, so the table stays current). A stage entry in
    models.json may override it with needsRamGB (TOTAL memory = VRAM + RAM) and needsVramGB.

    When memory is short it prints what is needed, what is free and the biggest RAM users, then offers:
      [C]lose apps and retry   [F]all back to the next candidate   [P]roceed anyway (will be very slow)
    -NonInteractive: [F] is automatic (no prompt). [P] is refused when free RAM is under 2 GB.

    Output: one object { Action = Proceed | Fallback | Short(-ReportOnly) ; Reason ; ... }.
    Exit code: 0 = Proceed (or report only), 10 = Fallback requested.

.EXAMPLE
    .\.ai\check-memory.ps1 -Model hf.co/unsloth/Qwen3-Coder-30B-A3B-Instruct-GGUF:Q2_K -NextFallback qwen3:8b

.EXAMPLE
    .\.ai\check-memory.ps1 -Model qwen3-coder:30b -ReportOnly      # Q4_K_M: reports "DO NOT WIRE"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Model,
    [int]$NumCtx = 8192,
    [double]$NeedsRamGB = 0,        # TOTAL memory (VRAM + RAM) the model needs; 0 = use the built-in table
    [double]$NeedsVramGB = 0,       # VRAM share; 0 = use the built-in table
    [string]$NextFallback = '',     # shown in the prompt; [F] is only offered when this is set
    [string]$OllamaUrl = 'http://localhost:11434',
    [switch]$NonInteractive,
    [switch]$ReportOnly,            # print the verdict, never prompt, never block
    [double]$SimulateFreeRamGB = -1,   # test hooks (override the live measurement)
    [double]$SimulateFreeVramGB = -1,
    [string[]]$SimulateRamUsers = @()  # e.g. 'msedge=2.4','devenv=1.8'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------- memory budget table (GB) ----------
# Weights + KV cache at 8K ctx + ~1 GB headroom. VramGB = wanted on the GPU, RamGB = wanted in system RAM when offloaded.
# Order matters: first matching pattern wins (Q2_K must be tested before the Q4 patterns).
$MemoryProfiles = @(
    @{ Key = 'qwen3-coder:30b Q2_K';   Pattern = '(?i)(Qwen3-Coder-30B.*Q2_K|qwen3-coder:30b.*q2_k)';                             WeightsGB = 11.3; KvGB = 1.0; VramGB = 8.0; RamGB = 3.5;  DoNotWire = $false }
    @{ Key = 'qwen3-coder:30b Q4_K_M'; Pattern = '(?i)(Qwen3-Coder-30B.*Q4_K_M|^qwen3-coder:30b(-a3b)?(-instruct)?(-q4_k_m)?$)'; WeightsGB = 19.0; KvGB = 1.0; VramGB = 8.0; RamGB = 11.5; DoNotWire = $true }
    @{ Key = 'deepseek-coder-v2:16b';  Pattern = '(?i)^deepseek-coder-v2:16b';  WeightsGB = 8.9; KvGB = 1.0; VramGB = 8.0; RamGB = 1.0; DoNotWire = $false }
    @{ Key = 'qwen3.5:9b';             Pattern = '(?i)^qwen3\.5:9b';            WeightsGB = 6.6; KvGB = 1.0; VramGB = 7.5; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'gemma4:e4b';             Pattern = '(?i)^gemma4:e4b';             WeightsGB = 6.6; KvGB = 1.0; VramGB = 7.5; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'qwen3:8b';               Pattern = '(?i)^qwen3:8b';               WeightsGB = 5.2; KvGB = 1.0; VramGB = 6.5; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'deepseek-r1:8b';         Pattern = '(?i)^deepseek-r1:8b';         WeightsGB = 5.2; KvGB = 1.0; VramGB = 6.5; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'llama3.1:8b';            Pattern = '(?i)^llama3\.1:8b';           WeightsGB = 4.9; KvGB = 1.0; VramGB = 6.0; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'qwen2.5-coder:7b';       Pattern = '(?i)^qwen2\.5-coder:7b';      WeightsGB = 4.7; KvGB = 1.0; VramGB = 6.0; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'mistral:7b';             Pattern = '(?i)^mistral:7b';             WeightsGB = 4.4; KvGB = 1.0; VramGB = 5.5; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'gemma3:4b / qwen3.5:4b'; Pattern = '(?i)^(gemma3:4b|qwen3\.5:4b)'; WeightsGB = 3.4; KvGB = 0.5; VramGB = 4.0; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'phi4-mini';              Pattern = '(?i)^phi4-mini(:|$)';         WeightsGB = 2.5; KvGB = 0.5; VramGB = 3.2; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'qwen2.5-coder:3b';       Pattern = '(?i)^qwen2\.5-coder:3b';      WeightsGB = 1.9; KvGB = 0.5; VramGB = 2.5; RamGB = 0.0; DoNotWire = $false }
    @{ Key = 'nomic-embed-text';       Pattern = '(?i)^nomic-embed-text(:|$)';  WeightsGB = 0.3; KvGB = 0.1; VramGB = 0.5; RamGB = 0.0; DoNotWire = $false }
)

function Get-MemoryProfile {
    param([string]$Name)
    foreach ($p in $MemoryProfiles) { if ($Name -match $p.Pattern) { return [pscustomobject]$p } }
    return $null
}

function Format-GB { param([double]$Value) return ('{0:N1} GB' -f $Value) }

function Get-RamUsers {
    param([int]$Top = 4)
    if ($SimulateRamUsers.Count -gt 0) {
        return @($SimulateRamUsers | ForEach-Object {
            $n, $g = $_ -split '=', 2
            [pscustomobject]@{ Name = $n; GB = [double]$g }
        } | Sort-Object GB -Descending | Select-Object -First $Top)
    }
    try {
        return @(Get-Process -ErrorAction SilentlyContinue |
            Group-Object -Property ProcessName |
            ForEach-Object { [pscustomobject]@{ Name = $_.Name; GB = [math]::Round((($_.Group | Measure-Object -Property WorkingSet64 -Sum).Sum) / 1GB, 1) } } |
            Sort-Object -Property GB -Descending | Select-Object -First $Top)
    } catch { return @() }
}

function Get-Snapshot {
    # live values; all in GB
    $snap = [ordered]@{ FreeRam = 0.0; FreeVram = 0.0; TotalVram = 0.0; HasGpu = $false; Loaded = @(); AlreadyLoaded = $false; MaxLoaded = 0 }

    try {
        $os = Get-CimInstance Win32_OperatingSystem
        $snap.FreeRam = [math]::Round($os.FreePhysicalMemory / 1MB, 1)   # KB -> GB
    } catch { $snap.FreeRam = 0.0 }

    $smi = Get-Command nvidia-smi -ErrorAction SilentlyContinue
    if ($smi) {
        try {
            $line = @(& nvidia-smi --query-gpu=memory.free,memory.total --format=csv,noheader,nounits 2>$null | Where-Object { $_ -match '\d' } | Select-Object -First 1)
            if ($line.Count -eq 1) {
                $f, $t = ($line[0] -split ',') | ForEach-Object { [double]($_.Trim()) }
                $snap.FreeVram = [math]::Round($f / 1024, 1)      # MiB -> GB
                $snap.TotalVram = [math]::Round($t / 1024, 1)
                $snap.HasGpu = $true
            }
        } catch { }
    }

    $max = 0
    foreach ($scope in 'Process', 'User', 'Machine') {
        $v = [Environment]::GetEnvironmentVariable('OLLAMA_MAX_LOADED_MODELS', $scope)
        if ($v -and [int]::TryParse($v, [ref]$max) -and $max -gt 0) { break }
    }
    $snap.MaxLoaded = $max

    try {
        $ps = Invoke-RestMethod -Uri "$OllamaUrl/api/ps" -Method Get -TimeoutSec 5
        $loaded = @()
        if ($ps.PSObject.Properties['models'] -and $ps.models) { $loaded = @($ps.models) }
        $snap.Loaded = $loaded
        $bare = ($Model -replace ':latest$', '')
        foreach ($m in $loaded) {
            $nm = ([string]$m.name -replace ':latest$', '')
            if ($nm -eq $bare) { $snap.AlreadyLoaded = $true }
        }
        # OLLAMA_MAX_LOADED_MODELS=1 -> the loaded model is evicted for the incoming one: its memory becomes available.
        if ($max -eq 1 -and -not $snap.AlreadyLoaded) {
            foreach ($m in $loaded) {
                $vramBytes = [double]$m.size_vram
                $totalBytes = [double]$m.size
                $snap.FreeVram = [math]::Round($snap.FreeVram + $vramBytes / 1GB, 1)
                $snap.FreeRam = [math]::Round($snap.FreeRam + [math]::Max(0, $totalBytes - $vramBytes) / 1GB, 1)
            }
        }
    } catch { }   # Ollama not reachable: run-stage will report that; the memory verdict still works

    if ($SimulateFreeRamGB -ge 0) { $snap.FreeRam = $SimulateFreeRamGB }
    if ($SimulateFreeVramGB -ge 0) { $snap.FreeVram = $SimulateFreeVramGB; $snap.HasGpu = $true; if ($snap.TotalVram -le 0) { $snap.TotalVram = 8.0 } }
    return [pscustomobject]$snap
}

function Complete {
    param([string]$Action, [string]$Reason, [hashtable]$Extra = @{})
    $o = [ordered]@{ Action = $Action; Model = $Model; Reason = $Reason }
    foreach ($k in $Extra.Keys) { $o[$k] = $Extra[$k] }
    Write-Output ([pscustomobject]$o)
    if ($Action -eq 'Fallback') { exit 10 }
    exit 0
}

# ---------- requirement for this model ----------
$profile = Get-MemoryProfile -Name $Model

if ($null -ne $profile -and $profile.DoNotWire) {
    Write-Host "CHECK: $Model ($($profile.Key)) is NOT WIRED IN: it needs ~$((Format-GB ($profile.VramGB + $profile.RamGB))) with ~13 GB of FREE RAM and this 16 GB box tops out near 8.5 GB free (about 11.5 GB with the IDE closed)." -ForegroundColor Red
    Write-Host '       Kept in the table only so nobody re-adds it by mistake. Revisit after a RAM upgrade to 32 GB.' -ForegroundColor Red
    Complete -Action 'Fallback' -Reason 'q4-not-wired'
}

$kvExtra = 0.0
if ($null -ne $profile -and $NumCtx -gt 8192) { $kvExtra = [math]::Round($profile.KvGB * (($NumCtx / 8192.0) - 1.0), 1) }

$declared = ($NeedsRamGB -gt 0 -or $NeedsVramGB -gt 0)
$estFootprint = if ($null -ne $profile) { $profile.VramGB + $profile.RamGB + $kvExtra } else { 0.0 }
if (-not $declared -and -not $ReportOnly -and ($null -eq $profile -or ($profile.WeightsGB -le 8.0 -and $estFootprint -le 8.0))) {
    Complete -Action 'Proceed' -Reason 'small or unprofiled model: no preflight needed'
}
if (-not $declared -and $null -eq $profile) {
    Complete -Action 'Proceed' -Reason 'unprofiled model: no preflight table entry'
}

if ($declared) {
    $vramWant = if ($NeedsVramGB -gt 0) { $NeedsVramGB } elseif ($null -ne $profile) { $profile.VramGB } else { [math]::Min($NeedsRamGB, 8.0) }
    $totalWant = if ($NeedsRamGB -gt 0) { $NeedsRamGB } elseif ($null -ne $profile) { $vramWant + $profile.RamGB } else { $vramWant }
    $totalWant = [math]::Max($totalWant, $vramWant)
    $ramWant = [math]::Round($totalWant - $vramWant, 1)
} else {
    $vramWant = $profile.VramGB + $(if ($profile.RamGB -le 0) { $kvExtra } else { 0 })
    $ramWant = $profile.RamGB + $(if ($profile.RamGB -gt 0) { $kvExtra } else { 0 })
    $totalWant = $vramWant + $ramWant
}
$vramWant = [math]::Round($vramWant, 1); $ramWant = [math]::Round($ramWant, 1); $totalWant = [math]::Round($totalWant, 1)

# ---------- check loop ----------
while ($true) {
    $s = Get-Snapshot

    if ($s.AlreadyLoaded) {
        Write-Host "CHECK: $Model is already loaded in Ollama - nothing more is needed." -ForegroundColor DarkGray
        Complete -Action 'Proceed' -Reason 'already-loaded'
    }

    # Fill the GPU first, spill the rest to RAM (this is what Ollama's partial offload does).
    $vramUsable = [math]::Min($s.FreeVram, $vramWant)
    $spill = [math]::Max(0.0, $totalWant - $vramUsable)
    $fits = ($s.FreeRam -ge $spill)
    $extra = @{ NeedGB = $totalWant; NeedVramGB = $vramWant; NeedRamGB = $ramWant; FreeRamGB = $s.FreeRam; FreeVramGB = $s.FreeVram; SpillGB = [math]::Round($spill, 1) }

    if ($fits) {
        Write-Host ("CHECK: {0} needs ~{1} ({2} VRAM + ~{3} RAM). Free: {4} VRAM, {5} RAM -> fits." -f $Model, (Format-GB $totalWant), (Format-GB $vramWant), (Format-GB $ramWant), (Format-GB $s.FreeVram), (Format-GB $s.FreeRam)) -ForegroundColor Green
        Complete -Action 'Proceed' -Reason 'fits' -Extra $extra
    }

    $users = Get-RamUsers
    $userText = if ($users.Count) { ($users | ForEach-Object { ('{0}.exe ({1})' -f $_.Name, (Format-GB $_.GB)) }) -join ', ' } else { '(could not read the process list)' }
    $gpuNote = if ($s.HasGpu) { '' } else { ' [no NVIDIA GPU / nvidia-smi found: counting everything as system RAM]' }
    Write-Host ("CHECK: {0} needs ~{1} ({2} VRAM + ~{3} RAM)." -f $Model, (Format-GB $totalWant), (Format-GB $vramWant), (Format-GB $ramWant)) -ForegroundColor Yellow
    Write-Host ("  Free right now: {0} VRAM, {1} RAM.{2}" -f (Format-GB $s.FreeVram), (Format-GB $s.FreeRam), $gpuNote) -ForegroundColor Yellow
    Write-Host ("  Short by ~{0} of system RAM (the part that spills out of the GPU)." -f (Format-GB ($spill - $s.FreeRam))) -ForegroundColor Yellow
    Write-Host "  Biggest RAM users: $userText" -ForegroundColor Yellow

    if ($ReportOnly) { Complete -Action 'Short' -Reason 'insufficient-memory' -Extra $extra }

    if ($NonInteractive) {
        Write-Host $(if ($NextFallback) { "  -NonInteractive: falling back automatically to $NextFallback." } else { '  -NonInteractive: falling back (no further candidate listed).' }) -ForegroundColor Yellow
        Complete -Action 'Fallback' -Reason 'insufficient-memory-auto' -Extra $extra
    }

    $canFallback = -not [string]::IsNullOrWhiteSpace($NextFallback)
    $canProceed = ($s.FreeRam -ge 2.0)
    $menu = @('[C]lose apps and retry')
    if ($canFallback) { $menu += "[F]all back to $NextFallback" }
    if ($canProceed) { $menu += '[P]roceed anyway (will be very slow)' }
    Write-Host ('  ' + ($menu -join '  ')) -ForegroundColor Cyan
    if ($canProceed) {
        Write-Host '  Note: [P] still loads the model - Ollama will offload part of it to system RAM/disk. Expect minutes per answer and a sluggish PC.' -ForegroundColor DarkYellow
    } else {
        Write-Host '  [P]roceed is refused: under 2 GB of free RAM would make Windows thrash. Close apps or fall back.' -ForegroundColor Red
    }

    $valid = @('C'); if ($canFallback) { $valid += 'F' }; if ($canProceed) { $valid += 'P' }
    $choice = ''
    while ($valid -notcontains $choice) {
        $choice = ([string](Read-Host ("Choose " + ($valid -join '/')))).Trim().ToUpperInvariant()
        if ($choice.Length -gt 1) { $choice = $choice.Substring(0, 1) }
    }
    switch ($choice) {
        'C' { Write-Host '  Close the big apps above, then press Enter to re-check.' -ForegroundColor Cyan; [void](Read-Host 'Enter'); continue }
        'F' { Complete -Action 'Fallback' -Reason 'user-fallback' -Extra $extra }
        'P' { Write-Host '  Proceeding anyway - this will be slow.' -ForegroundColor Yellow; Complete -Action 'Proceed' -Reason 'user-proceed-anyway' -Extra $extra }
    }
}

