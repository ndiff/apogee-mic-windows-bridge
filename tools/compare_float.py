#!/usr/bin/env python3
"""Float-domain comparison of the C# denoiser against the C reference.

Usage: compare_float.py <ref_out.bin> <ref_vad.bin> <cs_out.bin> <cs_vad.bin>
Both output dumps are float32 little-endian, 480 samples per frame.
Reports overall SNR, max absolute sample error (float domain), VAD max abs
difference, and the first frame/sample where any error exceeds 1e-4.
"""
import struct
import sys


def floats(path):
    data = open(path, "rb").read()
    return struct.unpack("<%df" % (len(data) // 4), data)


def main():
    ro, rv, co, cv = (floats(p) for p in sys.argv[1:5])
    n = min(len(ro), len(co))
    ref_e = err_e = 0.0
    max_err = 0.0
    max_frame = -1
    first_bad = -1
    for i in range(n):
        d = abs(co[i] - ro[i])
        if d > max_err:
            max_err = d
            max_frame = i // 480
        if d > 1e-4 and first_bad < 0:
            first_bad = i
        ref_e += ro[i] * ro[i]
        err_e += d * d
    snr = float("inf") if err_e == 0 else 10.0 * __import__("math").log10(ref_e / err_e)
    vmax = max(abs(a - b) for a, b in zip(rv, cv))
    print("samples=%d frames=%d maxAbsErr(float)=%.6g at frame %d SNR=%.2f dB first>1e-4=%d"
          % (n, n // 480, max_err, max_frame, snr, first_bad))
    print("vad frames ref=%d cs=%d maxAbsDiff=%.6g" % (len(rv), len(cv), vmax))
    # per-frame max error of the first frames for diagnosis
    for f in range(min(3, n // 480)):
        seg = [abs(co[f * 480 + i] - ro[f * 480 + i]) for i in range(480)]
        print("  frame %d: maxErr=%.6g" % (f, max(seg)))


if __name__ == "__main__":
    main()
