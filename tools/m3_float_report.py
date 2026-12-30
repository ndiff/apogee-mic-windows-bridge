#!/usr/bin/env python3
"""M3 float-domain report: C# vs two C reference builds.

ref_float.exe        : original reference (hardware _mm_rcp_ps reciprocal approx)
ref_float_exact.exe  : same sources with vec_avx.h rcp replaced by exact division
                       (diagnostic only; golden vectors stay from the original build)
"""
import math
import os
import struct
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
REF = os.path.join(ROOT, "rnnoise-research", "debug")
TD = os.path.join(ROOT, "rnnoise-research", "reference", "testdata")


def floats(path):
    data = open(path, "rb").read()
    return struct.unpack("<%df" % (len(data) // 4), data)


def stats(a, b):
    n = min(len(a), len(b))
    ref_e = err_e = 0.0
    max_err = 0.0
    max_frame = -1
    first_bad = -1
    bad = 0
    for i in range(n):
        d = abs(a[i] - b[i])
        if d > max_err:
            max_err = d
            max_frame = i // 480
        if d > 1e-4:
            bad += 1
            if first_bad < 0:
                first_bad = i
        ref_e += a[i] * a[i]
        err_e += d * d
    snr = float("inf") if err_e == 0 else 10.0 * math.log10(ref_e / err_e)
    return dict(max=max_err, frame=max_frame, snr=snr, first=first_bad, bad=bad,
                n=n, ref_rms=math.sqrt(ref_e / n), err_rms=math.sqrt(err_e / n))


def main():
    out = []
    for name in ("noise", "sweep", "silence"):
        cs = floats(os.path.join(TD, name + ".pcm.cs_out.f32"))
        cs_v = floats(os.path.join(REF, "cs_%s_vad.bin" % name))
        for label, prefix in (("ref (original, rcp approx)", "ref"), ("ref_exact (diagnostic, exact div)", "exact")):
            ro = floats(os.path.join(REF, "%s_%s_out.bin" % (prefix, name)))
            rv = floats(os.path.join(REF, "%s_%s_vad.bin" % (prefix, name)))
            s = stats(ro, cs)
            vmax = max(abs(x - y) for x, y in zip(rv, cs_v))
            out.append("%-8s vs %-34s maxAbsErr=%.6g (frame %d)  SNR=%s dB  errRMS=%.4g refRMS=%.4g  samples>1e-4=%d  first=%d  VADmax=%.6g"
                       % (name, label, s["max"], s["frame"],
                          ("inf" if s["snr"] == float("inf") else "%.2f" % s["snr"]),
                          s["err_rms"], s["ref_rms"], s["bad"], s["first"], vmax))
    text = "\n".join(out)
    print(text)
    open(os.path.join(ROOT, "apogee-mic-windows-bridge", "loop", "evidence", "m3-float-compare.txt"), "w", encoding="utf-8").write(text + "\n")


if __name__ == "__main__":
    main()
