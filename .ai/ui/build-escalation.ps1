<#
.SYNOPSIS
    Builds the smallest possible escalation packet (.ai\escalation.md) for a frontier model after the local UI loop stalls.

.DESCRIPTION
    Contains: instructions (diff-only answer), the slice contract, the latest concise UI diff report, the attempt
    log, the current content of the target files, lessons, and a list of cropped evidence images
    (reference | app | diff) to attach. Optionally compresses a long attempt log locally (phi4-mini:latest via
    Summarize, -Compress) or runs local vision triage on the crop PNGs (gemma4:e4b -> qwen3.5:9b -> gemma3:4b ->
    qwen3.5:4b from models.json CropCheck, -CropCheck) before frontier escalation.

.EXAMPLE
    .\.ai\ui\build-escalation.ps1 -SlicePath .ai\slices\slice-03.md -CropCheck
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SlicePath,
    [string[]]$TargetFiles = @(),
    [string]$OutputPath = '.ai\escalation.md',
    [string]$OllamaUrl = 'http://localhost:11434',
    [switch]$Compress,
    [switch]$CropCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

if ($TargetFiles.Count -eq 0) { $TargetFiles = @(Get-SliceTargetFiles -SlicePath $SlicePath) }
$sliceText = Read-Utf8 -Path $SlicePath
$report = if (Test-Path '.ai\last-ui-diff.txt') { (Read-Utf8 -Path '.ai\last-ui-diff.txt').TrimStart([char]0xFEFF) } else { '(no report found - run verify-ui.ps1)' }
$attempts = ''
$attemptsPath = '.ai\ui\out\attempts.md'
if (Test-Path $attemptsPath) {
    $attempts = Read-Utf8 -Path $attemptsPath
    if ($attempts.Length -gt 2500) { $attempts = '...' + $attempts.Substring($attempts.Length - 2500) }
    if ($Compress -and $attempts.Length -gt 1500 -and (Test-Path '.ai\run-stage.ps1')) {
        $tmp = '.ai\ui\out\attempts-tail.txt'
        Write-Utf8 -Path $tmp -Text $attempts
        $sumOut = '.ai\ui\out\attempts-summary.txt'
        & ".\.ai\run-stage.ps1" -Stage Summarize -InputFile $tmp -OutputPath $sumOut -NoLedger *>&1 | Out-Null
        if (Test-Path $sumOut) { $attempts = Read-Utf8 -Path $sumOut }
    }
}
$lessons = if (Test-Path '.ai\lessons.md') { Read-Utf8 -Path '.ai\lessons.md' } else { '' }

$fileBlocks = foreach ($f in $TargetFiles) {
    if (Test-Path $f -PathType Leaf) {
        $ext = [System.IO.Path]::GetExtension($f).TrimStart('.')
        $lang = switch ($ext) { 'cs' { 'csharp' } 'razor' { 'razor' } 'css' { 'css' } 'html' { 'html' } default { 'text' } }
        "### $f`n``````$lang`n" + (Read-Utf8 -Path $f) + "`n``````"
    } else { "### $f`n(file does not exist yet)" }
}

$crops = @()
if (Test-Path '.ai\ui\out\crops') { $crops = @(Get-ChildItem '.ai\ui\out\crops' -Filter *.png | Sort-Object Name | ForEach-Object { '.ai\ui\out\crops\' + $_.Name }) }

# Optional local vision crop check (models.json CropCheck + ordered fallback chain) before frontier escalation
$cropNotes = @()
if ($CropCheck -and $crops.Count -gt 0) {
    $cropChain = [System.Collections.Generic.List[object]]::new()
    $loadedFromConfig = $false
    if (Test-Path -Path '.ai\models.json' -PathType Leaf) {
        try {
            $mj = (Read-Utf8 -Path '.ai\models.json') | ConvertFrom-Json
            if ($mj.PSObject.Properties['stages'] -and $mj.stages.PSObject.Properties['CropCheck']) {
                $cc = $mj.stages.CropCheck
                $base = [ordered]@{
                    model       = if ($cc.PSObject.Properties['model']) { [string]$cc.model } else { 'gemma4:e4b' }
                    numCtx      = if ($cc.PSObject.Properties['numCtx']) { [int]$cc.numCtx } else { 4096 }
                    numPredict  = if ($cc.PSObject.Properties['numPredict']) { [int]$cc.numPredict } else { 450 }
                    think       = if ($cc.PSObject.Properties['think']) { $(if ($null -eq $cc.think) { $null } else { [bool]$cc.think }) } else { $false }
                    temperature = if ($cc.PSObject.Properties['temperature']) { [double]$cc.temperature } else { 0.1 }
                }
                $cropChain.Add($base)
                if ($cc.PSObject.Properties['fallbacks'] -and $cc.fallbacks) {
                    foreach ($fb in @($cc.fallbacks)) {
                        $fc = [ordered]@{
                            model       = if ($fb.PSObject.Properties['model']) { [string]$fb.model } else { '' }
                            numCtx      = if ($fb.PSObject.Properties['numCtx']) { [int]$fb.numCtx } else { $base.numCtx }
                            numPredict  = if ($fb.PSObject.Properties['numPredict']) { [int]$fb.numPredict } else { $base.numPredict }
                            think       = if ($fb.PSObject.Properties['think']) { $(if ($null -eq $fb.think) { $null } else { [bool]$fb.think }) } else { $base.think }
                            temperature = if ($fb.PSObject.Properties['temperature']) { [double]$fb.temperature } else { $base.temperature }
                        }
                        if ($fc.model) { $cropChain.Add($fc) }
                    }
                }
                $loadedFromConfig = $true
            }
        } catch { }
    }
    if (-not $loadedFromConfig -or $cropChain.Count -eq 0) {
        $cropChain.Add([ordered]@{ model = 'gemma4:e4b'; numCtx = 4096; numPredict = 450; think = $false; temperature = 0.1 })
        $cropChain.Add([ordered]@{ model = 'qwen3.5:9b'; numCtx = 4096; numPredict = 450; think = $false; temperature = 0.1 })
        $cropChain.Add([ordered]@{ model = 'gemma3:4b';  numCtx = 4096; numPredict = 450; think = $null;  temperature = 0.1 })
        $cropChain.Add([ordered]@{ model = 'qwen3.5:4b'; numCtx = 4096; numPredict = 450; think = $false; temperature = 0.1 })
    }
    $primaryCropModel = [string]$cropChain[0].model
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $sliceId = if ($SlicePath -match '(slice-[A-Za-z0-9]+)') { $Matches[1] } else { 'n/a' }
    $ledger = '.ai\ledger.csv'

    foreach ($crop in ($crops | Select-Object -First 3)) {
        $b64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $crop).Path))
        $succeeded = $false
        foreach ($cand in $cropChain) {
            $sendThink = ($null -ne $cand.think)
            for ($try = 1; $try -le 2; $try++) {
                try {
                    $body = [ordered]@{
                        model      = [string]$cand.model
                        stream     = $false
                        keep_alive = '10m'
                        options    = [ordered]@{ num_ctx = [int]$cand.numCtx; num_predict = [int]$cand.numPredict; temperature = [double]$cand.temperature }
                        messages   = @(
                            @{
                                role    = 'user'
                                content = 'This image shows three side-by-side panels: reference (left), app (middle), and pixel diff (right). In 2-3 short factual bullet points, describe the concrete visual differences between reference and app (alignment, size, spacing, color, missing elements). No preamble.'
                                images  = @($b64)
                            }
                        )
                    }
                    if ($sendThink) { $body['think'] = [bool]$cand.think }
                    $payload = $body | ConvertTo-Json -Depth 6
                    $sw = [System.Diagnostics.Stopwatch]::StartNew()
                    $web = Invoke-WebRequest -Uri "$OllamaUrl/api/chat" -Method Post -ContentType 'application/json; charset=utf-8' -Body ($utf8NoBom.GetBytes($payload)) -UseBasicParsing -TimeoutSec 300
                    $sw.Stop()
                    $resp = [System.Text.Encoding]::UTF8.GetString($web.RawContentStream.ToArray()) | ConvertFrom-Json
                    $desc = [regex]::Replace(([string]$resp.message.content), '(?s)<think>.*?</think>', '').Trim()
                    if ([string]::IsNullOrWhiteSpace($desc)) { throw 'empty vision response' }

                    $cropNotes += "### $crop ($($cand.model))`n$desc"
                    $pTok = if ($resp.PSObject.Properties['prompt_eval_count']) { [int]$resp.prompt_eval_count } else { 0 }
                    $oTok = if ($resp.PSObject.Properties['eval_count']) { [int]$resp.eval_count } else { 0 }
                    if (-not (Test-Path -Path $ledger -PathType Leaf)) { [System.IO.File]::WriteAllText((Join-Path (Get-Location).Path $ledger), "timestamp,slice,stage,model,prompt_tokens,output_tokens,seconds,note`r`n", $utf8NoBom) }
                    $note = (Split-Path -Leaf $crop) + $(if ($cand.model -ne $primaryCropModel) { ";fallback-of:$primaryCropModel" } else { '' })
                    $row = '{0},{1},{2},{3},{4},{5},{6},{7}' -f (Get-Date -Format 's'), $sliceId, 'CropCheck', $cand.model, $pTok, $oTok, [math]::Round($sw.Elapsed.TotalSeconds, 1), $note
                    [System.IO.File]::AppendAllText((Join-Path (Get-Location).Path $ledger), $row + "`r`n", $utf8NoBom)
                    $succeeded = $true
                    break
                } catch {
                    $detail = $_.Exception.Message
                    if ($_.ErrorDetails -and $_.ErrorDetails.Message) { $detail = $_.ErrorDetails.Message }
                    if ($sendThink -and $try -eq 1 -and $detail -match 'does not support thinking') { $sendThink = $false; continue }
                    Write-Warning "CropCheck ($($cand.model)) failed for '$crop' ($detail); trying next fallback..."
                    break
                }
            }
            if ($succeeded) { break }
        }
        if (-not $succeeded) { Write-Warning "CropCheck: all models in the CropCheck chain failed for '$crop'." }
    }
}

$lines = @()
$lines += '# Escalation packet'
$lines += ''
$lines += '## Instructions for the model'
$lines += '- A local 7-9B model failed to make the app match the reference site within its attempt budget. You are the second opinion.'
$lines += '- The UI report below compares the **reference site** (`expected`) against the **app** (`actual`). Fix the app, never the expectation.'
$lines += '- Work top-down: the first listed items are root causes; later `y`/`height` deltas are usually cascade.'
$lines += '- **Answer with a single unified diff (git apply format) and nothing else.** Touch only the files listed under "Files". If you need another file, answer exactly `NEED: <path>`.'
$lines += '- After the diff, add ONE line starting with `LESSON:` that states, as a generic rule, what the local model got wrong.'
$lines += ''
$lines += '## Slice contract'
$lines += $sliceText.Trim()
$lines += ''
$lines += '## Latest UI report'
$lines += '```text'
$lines += $report.Trim()
$lines += '```'
$lines += ''
$lines += '## Local attempts so far'
$lines += $(if ($attempts) { $attempts.Trim() } else { '(none)' })
$lines += ''
$lines += '## Files'
$lines += ($fileBlocks -join "`n`n")
$lines += ''
$lines += '## Evidence images (attach only these; each is reference | app | diff)'
$lines += $(if ($crops.Count) { ($crops | ForEach-Object { "- $_" }) -join "`n" } else { '- (none generated)' })
if ($cropNotes.Count -gt 0) {
    $lines += ''
    $lines += '## Local vision crop check (pre-escalation triage)'
    $lines += ($cropNotes -join "`n`n")
}
$lines += ''
$lines += '## Lessons already learned'
$lines += $(if ($lessons) { $lessons.Trim() } else { '(none)' })

Write-Utf8 -Path $OutputPath -Text ($lines -join "`n")
$size = (Get-Item $OutputPath).Length
Write-Host "Wrote $OutputPath (~$([math]::Ceiling($size / 3.5)) tokens) + $($crops.Count) evidence image(s)." -ForegroundColor Green

