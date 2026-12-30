param([string]$Path = "tools\build_out\mic_test.wav")
$b = [System.IO.File]::ReadAllBytes($Path)
$sr = [BitConverter]::ToUInt32($b, 24); $bits = [BitConverter]::ToUInt16($b, 34)
$ch = [BitConverter]::ToUInt16($b, 22); $dataLen = $b.Length - 44
"file=$Path rate=$sr bits=$bits channels=$ch dataLen=$dataLen"
$sz = $bits / 8
$n = [int]($dataLen / $sz)
$loNz = 0; $hiNz = 0; $hi00 = 0; $hiFF = 0; $hiMid = 0
$sumSq = 0.0; $peak = 0.0; $clip = 0; $maxV = -2147483648; $minV = 2147483647
for ($i = 0; $i -lt $n; $i++) {
    $o = 44 + $i * $sz
    if ($bits -eq 16) {
        $v = [BitConverter]::ToInt16($b, $o)
        if ($b[$o] -ne 0) { $loNz++ }
        if ($b[$o + 1] -ne 0) { $hiNz++ }
        if ($b[$o + 1] -eq 0) { $hi00++ } elseif ($b[$o + 1] -eq 255) { $hiFF++ } else { $hiMid++ }
        $norm = $v / 32768.0
        if ($v -eq 32767 -or $v -eq -32768) { $clip++ }
    } else {
        $v = $b[$o] -bor ($b[$o + 1] -shl 8) -bor ($b[$o + 2] -shl 16)
        if ($v -band 0x800000) { $v = $v - 16777216 }
        $norm = $v / 8388608.0
        if ($v -eq 8388607 -or $v -eq -8388608) { $clip++ }
    }
    $sumSq += $norm * $norm
    if ([Math]::Abs($norm) -gt $peak) { $peak = [Math]::Abs($norm) }
    if ($v -gt $maxV) { $maxV = $v }
    if ($v -lt $minV) { $minV = $v }
}
$rms = [Math]::Sqrt($sumSq / [Math]::Max(1, $n))
" samples=$n  duration=$([Math]::Round($n / $sr, 2))s  range=[$minV .. $maxV]  peak=$([Math]::Round(20 * [Math]::Log10([Math]::Max($peak, 1e-9)), 1)) dBFS  RMS=$([Math]::Round(20 * [Math]::Log10([Math]::Max($rms, 1e-9)), 1)) dBFS  clipped=$clip"
if ($bits -eq 16) { " 16-bit byte lanes: lo-nonzero=$loNz hi-nonzero=$hiNz  hi: 0x00=$hi00 0xFF=$hiFF mid=$hiMid" }
