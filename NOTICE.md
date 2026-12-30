# NOTICE — Upstream Attribution

This project is a fork / continuation of:

- **Citizenyolo/apogee-mic-96k-windows-bridge**
  <https://github.com/Citizenyolo/apogee-mic-96k-windows-bridge>
  (Apogee MiC 96k `REV_0201`, `VID_0C60&PID_001B`)

released under the **MIT License** (see `LICENSE`, Copyright (c) 2026
CitizenYolo).

The local changes in this repository extend the upstream bridge to the
**original Apogee MiC** (`VID_0C60&PID_000B&REV_0202`, 48 kHz, 4-byte
subframes, 24-in-32): runtime sample-rate/subframe-width detection,
rate-scaled startup muting, FIR gating, lane-statistics-based MSB/LSB
alignment, the `tools/` diagnostics, and M7 runtime hardening
(worker recovery, lifecycle locking, COM cleanup, WASAPI format diagnostics,
thread-safe logging, packet validation, tray menu sync, `--uitest`).

The `Rnnoise/` directory contains a C# port of the standard RNNoise model
and algorithms from **rnnoise-research/rnnoise** (Xiph.Org Foundation /
Jean-Marc Valin / Mozilla / Amazon, BSD-3-Clause; see
[`Rnnoise/LICENSE-rnnoise.txt`](Rnnoise/LICENSE-rnnoise.txt)), with weights
embedded in the single executable. Golden test vectors were produced from
that C reference.

The upstream license terms remain in force for the derived code; this
repository adds no further restrictions.

"Apogee" and "MiC" are trademarks of Apogee Electronics Corp. This
project is independent and is not affiliated with or endorsed by
Apogee Electronics Corp.
