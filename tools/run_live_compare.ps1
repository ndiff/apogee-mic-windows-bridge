<#
.SYNOPSIS
    M5-1 live recording comparison: plays a controlled acoustic stimulus through
    the default speaker while recording CABLE Output with denoise OFF then ON.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Push-Location $root
$ev = Join-Path $root "loop\evidence"
New-Item -ItemType Directory -Path $ev -Force | Out-Null
$stim = Join-Path $ev "m5-stimulus.wav"
$env:PYTHONIOENCODING = "utf-8"
python tools\make_stimulus.py $stim
if ($LASTEXITCODE -ne 0) { throw "stimulus generation failed" }

function Start-Proc([string]$file, [string]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.Arguments = $arguments
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    return [System.Diagnostics.Process]::Start($psi)
}

function Wait-And-Log($p, [string]$logPath) {
    $out = $p.StandardOutput.ReadToEnd()
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    $code = $p.ExitCode
    $p.Dispose()
    [System.IO.File]::WriteAllText($logPath, $out + $err,
        (New-Object System.Text.UTF8Encoding($false)))
    return $code
}

try {
    foreach ($mode in @("off", "on")) {
        $wav = Join-Path $ev ("m5-live-" + $mode + ".wav")
        $bridgeLog = Join-Path $ev ("m5-bridge-" + $mode + ".txt")
        $recLog = Join-Path $ev ("m5-record-" + $mode + ".txt")
        $playerLog = Join-Path $ev ("m5-player-" + $mode + ".txt")
        $bridgeArgs = "--selftest 26"
        if ($mode -eq "off") { $bridgeArgs += " --no-denoise" }
        Write-Host "=== mode=$mode ==="
        $bridge = Start-Proc (Join-Path $root "ApogeeMicBridge.exe") $bridgeArgs
        Start-Sleep -Seconds 1
        $rec = Start-Proc (Join-Path $root "tools\CableRecord.exe") ("20 `"CABLE Output`" `"$wav`"")
        Start-Sleep -Milliseconds 250
        $player = Start-Proc "powershell" ("-NoProfile -Command `"(New-Object System.Media.SoundPlayer '$stim').PlaySync()`"")
        $recCode = Wait-And-Log $rec $recLog
        $playerCode = Wait-And-Log $player $playerLog
        $bridgeCode = Wait-And-Log $bridge $bridgeLog
        Write-Host "mode=$mode recExit=$recCode playerExit=$playerCode bridgeExit=$bridgeCode wavBytes=$((Get-Item $wav).Length)"
        if ($recCode -ne 0 -or $playerCode -ne 0 -or $bridgeCode -ne 0) {
            throw "mode=$mode failed: rec=$recCode player=$playerCode bridge=$bridgeCode"
        }
    }

    python tools\analyze_live.py (Join-Path $ev "m5-live-off.wav") (Join-Path $ev "m5-live-on.wav") `
        (Join-Path $ev "m5-live-metrics.json") (Join-Path $ev "m5-live-report.txt")
    if ($LASTEXITCODE -ne 0) { throw "analysis failed" }
} catch {
    Write-Error ("LIVE-COMPARE FAILED: " + $_.Exception.ToString())
    exit 1
}
