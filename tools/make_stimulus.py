#!/usr/bin/env python3
"""Generate a controlled acoustic stimulus WAV for M5 live comparison.

Timeline (16 s, 48 kHz, 16-bit mono):
  0-3 s   : silence (ambient room noise baseline)
  3-12 s  : band-limited broadband noise (stationary noise floor test)
  12-14 s : 440 Hz + 1 kHz tone bursts (tonal/VAD preservation check)
  14-16 s : silence (recovery)
  16-18 s : real-speech segment from upstream RNNoise golden noise.pcm (speech preservation)
  18-20 s : silence (recovery)
"""
import math
import os
import random
import struct
import sys

SR = 48000
DUR = 20
AMP = 0.22
REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPEECH_PCM = os.path.normpath(os.path.join(REPO, "..", "rnnoise-research", "reference", "testdata", "noise.pcm"))


def one_pole_lp(x, alpha):
    y = 0.0
    out = []
    for s in x:
        y += alpha * (s - y)
        out.append(y)
    return out


def main():
    path = sys.argv[1]
    random.seed(20261230)
    n = SR * DUR
    raw = [random.uniform(-1.0, 1.0) for _ in range(n)]
    lp = one_pole_lp(raw, 0.35)
    hp = one_pole_lp(lp, 0.008)
    noise = [v - h for v, h in zip(lp, hp)]
    rms = math.sqrt(sum(v * v for v in noise) / n)
    noise = [v / rms * AMP for v in noise]
    sb = open(SPEECH_PCM, "rb").read()
    speech = struct.unpack("<%dh" % (len(sb) // 2), sb)
    samples = []
    for i in range(n):
        t = i / SR
        if 3.0 <= t < 12.0:
            v = noise[i]
        elif 12.0 <= t < 14.0:
            # 0.5 s on / 0.5 s off bursts
            burst = int((t - 12.0) * 2) % 2 == 0
            v = AMP * 0.7 * (0.6 * math.sin(2 * math.pi * 440 * t) +
                             0.4 * math.sin(2 * math.pi * 1000 * t)) if burst else 0.0
        elif 16.0 <= t < 18.0:
            k = int((t - 16.0) * SR)
            # Scale so speech (~-27 dBFS raw) clearly exceeds the -43 dBFS room
            # floor; VAD must pass it rather than gate it as stationary noise.
            v = speech[k] / 32768.0 * 0.85 if k < len(speech) else 0.0
        else:
            v = 0.0
        samples.append(int(max(-32767, min(32767, v * 32767))))
    with open(path, "wb") as f:
        f.write(b"RIFF" + struct.pack("<I", 36 + n * 2) + b"WAVEfmt " +
                struct.pack("<IHHIIHH", 16, 1, 1, SR, SR * 2, 2, 16) +
                b"data" + struct.pack("<I", n * 2) +
                struct.pack("<%dh" % n, *samples))
    print("wrote", path, os.path.getsize(path), "bytes")


if __name__ == "__main__":
    main()
