<#
.SYNOPSIS
    Runs ApogeeMicBridge.exe --selftest with accurate CPU measurement and writes
    raw log + summary JSON under loop/evidence/.
#>
param(
    [int]$Seconds = 10,
    [string]$LogName = "selftest.log",
    [switch]$NoDenoise,
    [switch]$AnalyzeOnly
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exe = Join-Path $root "ApogeeMicBridge.exe"
$ev = Join-Path $root "loop\evidence"
New-Item -ItemType Directory -Path $ev -Force | Out-Null
$logPath = Join-Path $ev $LogName
$jsonPath = [System.IO.Path]::ChangeExtension($logPath, ".json")
$argsList = New-Object System.Collections.Generic.List[string]
$argsList.Add("--selftest"); $argsList.Add($Seconds.ToString())
if ($NoDenoise) { $argsList.Add("--no-denoise") }

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.Arguments = ($argsList -join " ")
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true

if (-not $AnalyzeOnly) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $p = [System.Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEnd()
    $stderr = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    $p.Refresh()
    $sw.Stop()
    $wallSeconds = $sw.Elapsed.TotalSeconds
    $cpu = $p.TotalProcessorTime.TotalMilliseconds
    $exitCode = $p.ExitCode
    $p.Dispose()
    $out = $stdout + $stderr
    [System.IO.File]::WriteAllText($logPath, $out, (New-Object System.Text.UTF8Encoding($false)))
} else {
    $out = [System.IO.File]::ReadAllText($logPath)
    $prev = Get-Content $jsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $cpu = [double]$prev.cpu_ms_total
    $wallSeconds = [double]$prev.wall_seconds
    $exitCode = [int]$prev.exit_code
}
$lines = @($out -split "`r?`n" | Where-Object { $_ -ne "" })
$errLines = @($lines | Where-Object { $_ -match "(?i)(exception|failed|\berror\b|\berr:)" })
$last = ($lines | Where-Object { $_ -match "State=Streaming" } | Select-Object -Last 1)
$denoise = if ($last -match "Denoise (ON|OFF|N/A[^|]*)") { $Matches[1].Trim() } else { "unknown" }
$good = if ($last -match "GoodPkts=(\d+)") { [long]$Matches[1] } else { 0 }
$bad = if ($last -match "ErrPkts=(\d+)") { [long]$Matches[1] } else { -1 }
$summary = [ordered]@{
    seconds_requested = $Seconds
    wall_seconds = [math]::Round($wallSeconds, 2)
    exit_code = $exitCode
    cpu_ms_total = [math]::Round($cpu, 1)
    cpu_percent_of_one_core = [math]::Round(100.0 * $cpu / ($wallSeconds * 1000.0), 2)
    cpu_percent_of_system = [math]::Round(100.0 * $cpu / ($wallSeconds * 1000.0 * [Environment]::ProcessorCount), 2)
    logical_cpus = [Environment]::ProcessorCount
    denoise_status = $denoise
    good_packets = $good
    error_packets = $bad
    error_like_lines = $errLines.Count
    log = (Split-Path $logPath -Leaf)
}
$json = $summary | ConvertTo-Json -Depth 3
[System.IO.File]::WriteAllText($jsonPath, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Output $json
if ($exitCode -ne 0 -or $errLines.Count -gt 0 -or $bad -ne 0) { exit 1 }
