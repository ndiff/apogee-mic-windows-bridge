#!/usr/bin/env python3
"""Analyze M5 live recordings (16-bit mono/stereo WAV) from CABLE Output.

Usage: analyze_live.py <off.wav> <on.wav> <out.json> [out.txt]
Reports per-second RMS dBFS, band RMS (ambient 0-3s, noise 4-11s,
tone 12-14s, speech 16-18s, tail 18-20s), noise reduction, clipping and
dropout counts. -144.0 is a sentinel for exact digital silence (zero energy),
not a measured RMS floor.
"""
import json
import math
import struct
import sys


def read_wav(path):
    b = open(path, "rb").read()
    assert b[:4] == b"RIFF" and b[8:12] == b"WAVE"
    pos = 12
    sr = ch = bits = None
    data = None
    while pos + 8 <= len(b):
        cid = b[pos:pos + 4]
        sz = struct.unpack_from("<I", b, pos + 4)[0]
        body = b[pos + 8:pos + 8 + sz]
        if cid == b"fmt ":
            _, ch, sr, _, _, bits = struct.unpack_from("<HHIIHH", body, 0)
        elif cid == b"data":
            data = body
        pos += 8 + sz + (sz % 2)
    assert bits == 16
    vals = struct.unpack("<%dh" % (len(data) // 2), data)
    if ch > 1:
        vals = vals[::ch]
    return sr, [v / 32768.0 for v in vals]


def rms_db(xs):
    if not xs:
        return -144.0
    e = sum(x * x for x in xs) / len(xs)
    return 20.0 * math.log10(math.sqrt(e)) if e > 0 else -144.0


def analyze(path):
    sr, s = read_wav(path)
    per_sec = [round(rms_db(s[i * sr:(i + 1) * sr]), 2) for i in range(int(math.ceil(len(s) / sr)))]
    peak = max(abs(v) for v in s) if s else 0.0
    clip = sum(1 for v in s if abs(v) >= 32767 / 32768.0)
    # dropout: any 100 ms window with RMS < -90 dBFS inside active region 4..11 s
    win = int(0.1 * sr)
    active = s[4 * sr:11 * sr]
    dropouts = sum(1 for i in range(0, len(active) - win, win)
                   if rms_db(active[i:i + win]) < -90.0)
    return dict(path=path, sr=sr, duration_s=round(len(s) / sr, 2),
                overall_dbfs=round(rms_db(s), 2),
                peak_dbfs=round(20 * math.log10(peak), 2) if peak > 0 else -144.0,
                clipped_samples=clip, dropouts_100ms=dropouts,
                ambient_0_3=round(rms_db(s[0:3 * sr]), 2),
                noise_4_11=round(rms_db(s[4 * sr:11 * sr]), 2),
                tone_12_14=round(rms_db(s[12 * sr:14 * sr]), 2),
                speech_16_18=round(rms_db(s[16 * sr:18 * sr]), 2),
                tail_18_20=round(rms_db(s[18 * sr:20 * sr]), 2),
                per_second_dbfs=per_sec)


def main():
    off = analyze(sys.argv[1])
    on = analyze(sys.argv[2])
    delta = round(off["noise_4_11"] - on["noise_4_11"], 2)
    result = dict(off=off, on=on,
                  noise_reduction_db=delta,
                  tone_delta_db=round(off["tone_12_14"] - on["tone_12_14"], 2),
                  speech_delta_db=round(off["speech_16_18"] - on["speech_16_18"], 2),
                  ambient_delta_db=round(off["ambient_0_3"] - on["ambient_0_3"], 2))
    text = json.dumps(result, ensure_ascii=False, indent=2)
    print(text)
    open(sys.argv[3], "w", encoding="utf-8").write(text + "\n")
    if len(sys.argv) > 4:
        lines = [
            "M5-1 live comparison (CABLE Output, 48 kHz / 16-bit mono)",
            "off: " + ", ".join("%s=%s" % (k, v) for k, v in off.items() if k != "per_second_dbfs"),
            "on : " + ", ".join("%s=%s" % (k, v) for k, v in on.items() if k != "per_second_dbfs"),
            "noise_reduction_db (4-11 s) = %.2f dB" % delta,
            "tone_delta_db (12-14 s) = %.2f dB (positive = ON attenuated tone)" % result["tone_delta_db"],
            "speech_delta_db (16-18 s, upstream golden speech) = %.2f dB (positive = ON attenuated speech)" % result["speech_delta_db"],
            "NOTE: -144.0 dBFS is a digital-silence sentinel (zero energy), not a measured noise floor.",
            "OFF per-second dBFS: " + " ".join(str(x) for x in off["per_second_dbfs"]),
            "ON  per-second dBFS: " + " ".join(str(x) for x in on["per_second_dbfs"]),
        ]
        open(sys.argv[4], "w", encoding="utf-8").write("\n".join(lines) + "\n")


if __name__ == "__main__":
    main()
