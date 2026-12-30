<# 
.SYNOPSIS
    Builds ApogeeMicBridge.exe (and optionally tools\ApogeeMicPoc.exe,
    tools\CableRecord.exe and the RNNoise offline test harness) using the
    built-in Windows .NET Framework 4.x C# compiler (no Visual Studio or
    .NET SDK required).
    The build supports both the original MiC (PID_000B, 48 kHz) and
    the MiC 96k (PID_001B, 96 kHz); rate and subframe width are detected
    at runtime, not compiled in.
    The RNNoise standard model (Rnnoise\rnnoise_standard.bin) is embedded as
    a managed resource so the bridge stays a single self-contained exe.
#>
param(
    [switch]$IncludePoc,
    [switch]$IncludeCableRecord,
    [switch]$IncludeTools,
    [switch]$IncludeTests
)

$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Could not find .NET Framework 4.x x64 compiler at: $csc"
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root "ApogeeMicBridge.cs"
$ico  = Join-Path $root "assets\apogee_mic_round.ico"
$png  = Join-Path $root "assets\apogee_mic_round.png"
$out  = Join-Path $root "ApogeeMicBridge.exe"

$rnnoiseDir = Join-Path $root "Rnnoise"
$rnnoiseModel = Join-Path $rnnoiseDir "rnnoise_standard.bin"
if (-not (Test-Path $rnnoiseModel)) {
    throw "Missing RNNoise model: $rnnoiseModel (run tools\rnnoise_pack.py --all to regenerate)"
}
$rnnoiseSrc = @("Tables.cs", "KissFft.cs", "Pitch.cs", "RnnoiseModel.cs", "Denoise.cs", "DenoiseStage.cs") |
    ForEach-Object { Join-Path $rnnoiseDir $_ }

Write-Host "Building ApogeeMicBridge.exe..."
& $csc /nologo /platform:x64 /optimize /target:winexe `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    "/win32icon:$ico" `
    "/resource:$png,apogee_mic_round.png" `
    "/resource:$rnnoiseModel,rnnoise_standard.bin" `
    "/out:$out" `
    "$src" `
    $rnnoiseSrc

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}
Write-Host "Built successfully: $out"

if ($IncludePoc) {
    $pocSrc = Join-Path $root "tools\ApogeeMicPoc.cs"
    $pocOut = Join-Path $root "tools\ApogeeMicPoc.exe"
    Write-Host "Building tools\ApogeeMicPoc.exe..."
    & $csc /nologo /platform:x64 /optimize /target:exe "/out:$pocOut" "$pocSrc"
    if ($LASTEXITCODE -ne 0) {
        throw "PoC build failed with exit code $LASTEXITCODE"
    }
    Write-Host "Built successfully: $pocOut"
}

if ($IncludeCableRecord) {
    $crSrc = Join-Path $root "tools\CableRecord.cs"
    $crOut = Join-Path $root "tools\CableRecord.exe"
    Write-Host "Building tools\CableRecord.exe..."
    & $csc /nologo /platform:x64 /optimize /target:exe "/out:$crOut" "$crSrc"
    if ($LASTEXITCODE -ne 0) {
        throw "CableRecord build failed with exit code $LASTEXITCODE"
    }
    Write-Host "Built successfully: $crOut"
}

if ($IncludeTools) {
    foreach ($name in @("CableVerify", "MicRawDump")) {
        $tSrc = Join-Path $root "tools\$name.cs"
        $tOut = Join-Path $root "tools\$name.exe"
        Write-Host "Building tools\$name.exe..."
        & $csc /nologo /platform:x64 /optimize /target:exe "/out:$tOut" "$tSrc"
        if ($LASTEXITCODE -ne 0) {
            throw "$name build failed with exit code $LASTEXITCODE"
        }
        Write-Host "Built successfully: $tOut"
    }
}

if ($IncludeTests) {
    $testOut = Join-Path $rnnoiseDir "TestLoader.exe"
    Write-Host "Building Rnnoise\TestLoader.exe (offline test harness)..."
    & $csc /nologo /platform:x64 /optimize /target:exe "/r:System.Core.dll" "/out:$testOut" `
        $rnnoiseSrc (Join-Path $rnnoiseDir "UnitTests.cs") (Join-Path $rnnoiseDir "TestProgram.cs")
    if ($LASTEXITCODE -ne 0) {
        throw "Test harness build failed with exit code $LASTEXITCODE"
    }
    Write-Host "Built successfully: $testOut"

    $policyOut = Join-Path $root "tools\BridgePolicyTest.exe"
    Write-Host "Building tools\BridgePolicyTest.exe (offline M4 policy test)..."
    & $csc /nologo /platform:x64 /optimize /target:exe /main:BridgePolicyTest.Program `
        "/r:System.Windows.Forms.dll" "/r:System.Drawing.dll" `
        "/resource:$rnnoiseModel,rnnoise_standard.bin" `
        "/out:$policyOut" "$src" $rnnoiseSrc (Join-Path $root "tools\BridgePolicyTest.cs")
    if ($LASTEXITCODE -ne 0) {
        throw "Policy test build failed with exit code $LASTEXITCODE"
    }
    Write-Host "Built successfully: $policyOut"
}
