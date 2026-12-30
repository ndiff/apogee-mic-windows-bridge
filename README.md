<p align="center">
  <img src="assets/apogee_mic_round.png" alt="Apogee MiC Windows Bridge" width="128" />
</p>

# Apogee MiC Windows Bridge (original MiC adaptation)

A lightweight, zero-dependency, **user-mode Windows audio bridge** that brings the
legacy "Mac/iOS-only" **original Apogee MiC** (`VID_0C60&PID_000B`, firmware
`REV_0202`, native **48 kHz**) back to life on **Windows 10 and Windows 11** —
**without** disabling Secure Boot, **without** Test Signing Mode, and **without**
any custom kernel drivers. It also keeps the upstream support for the
**MiC 96k** (`PID_001B`, `REV_0201`, 96 kHz).

> This project is an adaptation of
> [`Citizenyolo/apogee-mic-96k-windows-bridge`](https://github.com/Citizenyolo/apogee-mic-96k-windows-bridge)
> (MIT, v1.0.0) for the original MiC. It adds runtime sample-rate /
> subframe-width detection so one binary serves both devices, a pure C# port of
> RNNoise noise suppression, and end-to-end runtime hardening. See
> [`docs/TECHNICAL.md`](docs/TECHNICAL.md) for the hardware evidence and DSP
> architecture, and [`NOTICE.md`](NOTICE.md) for upstream attribution.

## Verified on this machine (2026-12-30)

- Hardware: original Apogee MiC, `USB\VID_0C60&PID_000B&REV_0202`,
  friendly name `MiC` (instance `USB\VID_0C60&PID_000B\7&2AE9978&0&2`, Status OK).
- Bridge detected the stream as **48,000 Hz, 4-byte subframes, EP 0x82,
  MaxPkt=192, 24-in-32 MSB-aligned** (bytes 1..3).
- Speech acceptance: 10 s capture from `CABLE Output` gave per-second RMS
  -16.3…-27.6 dBFS against a -48.7 dBFS silence baseline, peak -0.6 dBFS;
  the recording was played back and confirmed by the user as clear, complete,
  and identical to what was said.
- Stability: 60 s continuous capture, 2,880,000 frames (48 kHz × 60 s) with
  **zero dropped frames**, peak -4.4 dBFS; bridge process ran from 08:47 to
  13:36 with no error entries in `%LocalAppData%\ApogeeMicBridge\bridge.log`.
- **End-to-end acceptance (M7, 2026-12-30 23:37)**: independent line-by-line
  review of the 1,698-line `ApogeeMicBridge.cs` (`PASS_WITH_NOTES`), 9 classes
  of real runtime defects fixed and retested, 17/17 golden unit tests, 12/12
  policy tests, 14/14 real WinForms tray-contract tests (`--uitest`), 10 s
  `--selftest` (`GoodPkts=10208`, `ErrPkts=0`), 20 s live A/B (32.06 dB noise
  reduction, 0 clipping), and real tray-GUI launch confirmed in
  `bridge.log`. Full report: [`ACCEPTANCE-REPORT.md`](ACCEPTANCE-REPORT.md).

---

## Why This Exists

According to Apogee's official documentation, only later hardware revisions of
the **MiC 96k** (`REV_0302` and `REV_0303`) support Windows; the original
MiC/JAM are Mac/iOS-only, and other firmware versions cannot be updated to be
Windows-compatible.

When you plug an original MiC into Windows 10/11:
- Device Manager reports **"This device is working properly"** under Microsoft's
  generic `usbaudio.sys`.
- Sound Control Panel shows `Microphone (MiC)` **without a level meter bar**.
- Recording apps fail with *"No audio input source available"*
  (`IAudioClient::GetMixFormat` returns `E_NOTIMPL` / `AUDCLNT_E_NO_MIXFORMAT`).

### The Root Cause (Hardware USB Descriptor Inspection)
The original MiC is a pure **USB Audio Class 1.0 (UAC 1.0)** PCM microphone
(`EP 0x82`, 1 channel, 24-bit / 48 kHz in 4-byte slots). Windows' `usbaudio.sys`
rejects its format descriptor for strict UAC 1.0 validation reasons that macOS
Core Audio ignores:
1. **`bSubframeSize = 4`, `bBitResolution = 24`**: 24-bit PCM packed
   MSB-aligned inside a 4-byte (32-bit) container. Windows UAC 1.0
   `usbaudio.sys` expects 3-byte subframes for 24-bit audio.
2. **`bNrChannels = 1`, `wChannelConfig = 0x0003`**: Two channel mask bits
   (Left + Right) declared on a 1-channel mono Input Terminal.

### How `ApogeeMicBridge` Solves It
Instead of writing an unsigned kernel driver (`.sys`), `ApogeeMicBridge` uses
**100% Microsoft-signed drivers**:

```
Apogee MiC (PID_000B, REV_0202)          Apogee MiC 96k (PID_001B, REV_0201)
   │  UAC 1.0 Isochronous IN (EP 0x82)       │  UAC 1.0 Isochronous IN (EP 0x82)
   │  24-bit / 48 kHz in 4-byte slots        │  24-bit / 96 kHz in 4-byte slots
   ▼                                         ▼
WinUSB.sys (built-in Microsoft-signed driver, bound via Zadig)
   │  WinUsb_ReadIsochPipeAsap (6 × 8 ms overlapped queue, MMCSS "Pro Audio")
   ▼
ApogeeMicBridge.exe (User-Mode Tray App)
   │  • Runtime format detection (rate × subframe width, lane-statistics
   │    MSB/LSB alignment decision for 24-in-32)
   │  • Unpacks 24-bit MSB-aligned samples → float32
   │  • Suppresses 15 ms startup 0xFF burst (click-free start)
   │  • 7-tap linear-phase anti-aliasing FIR LPF (only for 96 kHz → <80 kHz)
   │  • PI-controlled adaptive resampler (eliminates clock drift)
   │  • Optional +6 / +12 dB digital boost + soft tanh limiter
   ▼
VB-CABLE Input (WASAPI Event-Driven Render, ~20 ms latency)
   │
   ▼
VB-CABLE Output  ──►  Standard Windows Microphone (Sound Recorder, Discord, OBS, Zoom, DAWs)
```

For full low-level USB descriptor bytes and DSP details, see
[docs/TECHNICAL.md](docs/TECHNICAL.md).

---

## Features

- **No kernel driver / no Test Signing**: Secure Boot, HVCI, and game
  anti-cheats remain completely untouched.
- **Dual-device support**: Detects native **48 kHz (original MiC)** or
  **96 kHz (MiC 96k)** at runtime and decodes 2/3/4-byte subframes
  (4-byte preferred, since 192 bytes/ms is ambiguous between 48 kHz/4B
  and 96 kHz/2B; the original MiC ignores a 96 kHz `SET_CUR` and keeps
  emitting 48 kHz).
- **Click-free & reliable**: Suppresses the hardware's startup `0xFF` burst
  and cleanly restores Alt Setting 0 on pause/exit (turning the MiC LED back
  from green to blue).
- **Auto-reconnect**: Unplugging/replugging the USB cable (or swapping
  between devices) automatically resumes streaming.
- **System Tray UI**:
  - Circular Apogee icon with live status indicator dot (**green** = live
    streaming, **orange** = waiting/reconnecting, **gray** = paused)
  - Live peak level readout (`dBFS`) in tray tooltip & menu
  - **Pause / Resume** (double-click tray icon or right-click menu)
   - **Digital Gain** (`0 dB`, `+6 dB`, `+12 dB` with soft limiter)
   - **AI Noise Suppression (RNNoise)** toggle — ON by default when the target
     output is 48 kHz; OFF / bypass automatically at other rates. Tray tooltip
     shows `Denoise ON` / `Denoise OFF` / `Denoise N/A (48 kHz only)`.
   - **Start with Windows** one-click toggle (`HKCU\...\Run`)
  - Single-instance protection & diagnostic log
    (`%LocalAppData%\ApogeeMicBridge\bridge.log`)
- **Zero external dependencies**: Single self-contained `ApogeeMicBridge.exe`,
  compiles with the `.NET Framework 4.x` compiler already built into Windows.

---

## System Requirements & Prerequisites

### Required Software

1. **VB-CABLE Virtual Audio Device** (required)
   - Download from https://vb-audio.com/Cable/
   - This creates a virtual audio loopback: `CABLE Input` → `CABLE Output`
   - The bridge writes to `CABLE Input`; recording apps read from `CABLE Output`
   - **Why required**: Windows audio subsystem doesn't allow direct capture from
     WinUSB isochronous endpoints without a proper audio endpoint device

2. **Zadig** (required for driver binding)
   - Download from https://zadig.akeo.ie/
   - Binds the built-in `WinUSB.sys` driver to your MiC's USB interface
   - **Why required**: Windows' default `usbaudio.sys` driver rejects the MiC's
     UAC 1.0 descriptor (see "Root Cause" below)

### System Requirements

- **Windows 10/11 x64** (Windows 7/8 may work but untested)
- **No kernel driver / no Test Signing mode**: Secure Boot, HVCI, and game
  anti-cheats remain completely untouched
- **USB port**: Direct motherboard connection recommended (avoid heavily loaded
  Single-TT USB 2.0 hubs to prevent isochronous dropouts)

### Physical Setup

1. **Plug in your Apogee MiC** via USB
2. **Check Device Manager**: Should show under "Sound, video and game controllers"
   or "Universal Serial Bus devices" as `USB\VID_0C60&PID_000B` (original MiC) or
   `USB\VID_0C60&PID_001B` (MiC 96k)
3. **Physical gain wheel**: Located on the side of the MiC. Turn to suit your
   input level (keep LED green, avoid red clipping)

### Audio Routing Architecture

```
Apogee MiC (hardware)
   ↓ USB isochronous IN (EP 0x82)
WinUSB.sys (Microsoft-signed, bound via Zadig)
   ↓ WinUsb_ReadIsochPipeAsap
ApogeeMicBridge.exe (user-mode)
   ↓ WASAPI event-driven render
VB-CABLE Input (virtual audio device)
   ↓ virtual loopback
VB-CABLE Output → appears as "Microphone" in all apps
```

---

## Setup Guide (5 Minutes)

### Step 1: Verify Your MiC
1. Plug in your Apogee MiC.
2. Open **Device Manager** → **Sound, video and game controllers** → right-click
   the MiC → **Properties** → **Details** tab → select **Hardware Ids**.
3. Original MiC: `USB\VID_0C60&PID_000B&REV_0202`. MiC 96k:
   `USB\VID_0C60&PID_001B&REV_0201`. Either is supported by this build.

### Step 2: Bind `WinUSB` to the MiC with Zadig
1. Download and run **[Zadig](https://zadig.akeo.ie/)**.
2. In **Options**:
   - Check **List All Devices**
   - Uncheck **Ignore Hubs or Composite Parents**
3. Select the **MiC (Composite Parent)** entry.
   - Verify **USB ID** is **`0C60`** / **`000B`** (original MiC) or **`001B`**
     (MiC 96k), current driver: `usbccgp`.
   - *Warning: Do NOT select `0C60` / `002A` if you also own an Apogee Symphony
     Desktop.*
4. Ensure the target driver on the right is **`WinUSB`** and click
   **Replace Driver**.

### Step 3: Install VB-CABLE Virtual Audio Device
1. Download **[VB-CABLE](https://vb-audio.com/Cable/)** and extract the ZIP
   archive.
2. Right-click **`VBCABLE_Setup_x64.exe`** → **Run as administrator** →
   click **Install Driver**.
3. Reboot Windows if prompted.
4. *(Important)* After rebooting, confirm your Windows default **Output
   (Playback)** device is still your real speakers/interface (not `CABLE
   Input`).

### Step 4: Run `ApogeeMicBridge.exe`
1. Use the prebuilt **`ApogeeMicBridge.exe`** in this folder (or build it
   yourself using `build.ps1`).
2. Double-click **`ApogeeMicBridge.exe`**.
   - The Apogee icon appears in the system tray with a **green** status dot.
   - The physical LED on your Apogee MiC turns **green**.
3. In **Sound Recorder**, **Discord**, **OBS**, **Zoom**, or **Windows Sound
   Settings**, select **`CABLE Output (VB-Audio Virtual Cable)`** as your
   microphone.
4. *(Optional)* Right-click the tray icon and enable **Start with Windows**.

### Step 5 (Optional): Customize the Windows Microphone Name & Icon
Want `CABLE Output` to look like a native Apogee microphone everywhere in
Windows?
1. Press `Win + R`, type `mmsys.cpl`, and press **Enter**.
2. Go to the **Recording** tab, right-click **`CABLE Output`** →
   **Set as Default Device**.
3. Double-click **`CABLE Output`** → **General** tab:
   - Rename it to **`Apogee MiC`**.
   - Click **Change Icon** → **Browse** → select
     **`assets/apogee_mic_round.ico`** (circular transparent Apogee logo)
     or **`assets/apogee_mic.ico`** (squircle version).

---

## Building from Source

No Visual Studio or .NET SDK installation is required — Windows includes the
`.NET Framework 4.x` C# compiler (`csc.exe`).

```powershell
# Build ApogeeMicBridge.exe
.\build.ps1

# Also build the standalone WAV diagnostic capture tool (tools\ApogeeMicPoc.exe)
.\build.ps1 -IncludePoc

# Also build the RNNoise golden-vector unit tests (Rnnoise\TestLoader.exe)
.\build.ps1 -IncludeTests
```

### CLI Self-Test Mode
`ApogeeMicBridge` supports a console self-test mode (`/target:winexe`
still accepts command-line arguments, so the prebuilt exe can be used
directly):
```powershell
.\ApogeeMicBridge.exe --selftest 4

# Denoise OFF comparison run (bypass path)
.\ApogeeMicBridge.exe --selftest 22 --no-denoise

# End-to-end tray menu / lifecycle contract test (14 checks, real USB/WASAPI)
.\ApogeeMicBridge.exe --uitest
```

---

## AI Noise Suppression (RNNoise, optional)

The single `ApogeeMicBridge.exe` embeds a faithful C# port of upstream
[`rnnoise-research/rnnoise`](https://github.com/rnnoise-research/rnnoise)
(Xiph RNNoise, standard
weights `rnnoise_standard.bin`, 11,890,048 B, SHA-256 verified on load):
FFT / pitch / band features → sparse GRU + dense DNN → spectral gain →
overlap-add synthesis, 480 samples (10 ms) per frame.

- **Enable/disable**: right-click the tray icon → **AI Noise Suppression (RNNoise)**.
  Default ON; `--no-denoise` disables it in `--selftest` mode. Model load failure
  degrades gracefully to the unchanged bypass path.
- **48 kHz only**: RNNoise is frame-fixed at 48 kHz, so only the 48 kHz WASAPI
  render target uses it; at 44.1/96 kHz the original bypass path runs untouched.
- **Verified fidelity** (against C reference, int16-domain float32):
  17/17 golden unit tests pass, e.g. `VAD noise` maxAbsDiff `1.269e-3`,
  `VAD sweep` `1.421e-4`, `VAD silence` `0`, first-frame latency 10 ms.
- **Measured live effect** (CABLE Output, controlled 20 s acoustic stimulus,
  10 s of stationary band-limited noise at ~-29.6 dBFS):
  denoise ON lowered the noise band by **39.35 dB** (`-29.55` → `-68.90 dBFS`),
  0 clipped samples, 0 dropouts, `ErrPkts=0`.
- **CPU cost**: ~1.53–1.58 ms/frame offline; 10 s live `--selftest` measured
  **16.56 % of one logical core** (1.04 % of a 16-CPU system) with ON vs
  **1.51 % of one core** with OFF (independent `GetProcessTimes` probe:
  ON 17.25 % / OFF 1.34 %). Within the 3 ms/frame design budget, but
  *not* ≤ 5 % of a single core.
- **Honest caveat**: this RNNoise model is aggressive. On the upstream golden
  `noise.pcm` (speech + noise at -10.77 dBFS), the C reference itself attenuates
  overall RMS by **58.87 dB** and its VAD exceeds 0.5 on only 3/200 frames.
  In the live speaker test, a real-speech segment was attenuated ~32 dB as well.
  For uncompromising studio vocal quality, keep **AI Noise Suppression OFF**;
  use ON for noisy environments / calls where suppression matters more than
  preserving every quiet syllable.

For the full design, ADRs and evidence, see
[`docs/RNNOISE-DESIGN.md`](docs/RNNOISE-DESIGN.md),
[`loop/DECISIONS.md`](loop/DECISIONS.md) and
[`FINAL-REPORT.md`](FINAL-REPORT.md), plus the final app-level
[`ACCEPTANCE-REPORT.md`](ACCEPTANCE-REPORT.md).

---

## Releases & Version History

- **v1.1.0** (2026-12-30): RNNoise C# port (standard 48 kHz model embedded in
  the single exe, tray toggle, bypass unchanged bit-for-bit at non-48 kHz),
  M5-2/M7 runtime hardening (worker recovery, lifecycle locking, COM cleanup,
  WASAPI format diagnostics, thread-safe logging, packet validation, tray
  menu sync), `--uitest` contract mode, and complete acceptance evidence.
  Download `ApogeeMicBridge.exe` from the
  [v1.1.0 release](https://github.com/ndiff/apogee-mic-windows-bridge/releases/tag/v1.1.0).
- **v1.0.0** (2026-12-30): initial original-MiC (`PID_000B`) WinUSB → VB-CABLE
  bridge, dual-device 48/96 kHz support.

---

## Project Structure

```
.
├── ApogeeMicBridge.cs          # Complete WinUSB + DSP + WASAPI + System Tray application
├── Rnnoise/                    # Faithful C# RNNoise port + embedded weights blob
├── build.ps1                   # Zero-dependency Windows build script (csc.exe)
├── assets/
│   ├── apogee_mic_round.ico    # Multi-size (16–256px) circular transparent Apogee icon
│   ├── apogee_mic_round.png    # 512×512 circular master asset (embedded into .exe)
│   └── apogee_mic.ico          # Multi-size (16–256px) rounded-square Apogee icon
├── docs/
│   ├── TECHNICAL.md            # USB descriptor hex dump, bug analysis & DSP architecture
│   ├── RNNOISE-DESIGN.md       # RNNoise C→C# port design, milestones & test plan
│   └── SELF-DEV-LOOP.md        # Self-development loop protocol
├── loop/                       # Milestone state, ADRs, backlog & raw evidence
├── ACCEPTANCE-REPORT.md        # M7 whole-app code review + runtime acceptance
├── FINAL-REPORT.md             # M0–M6 RNNoise port report & evidence
├── NOTICE.md                   # Upstream attribution (CitizenYolo, RNNoise)
├── LICENSE                     # MIT License
├── tools/
│   ├── ApogeeMicPoc.cs         # Minimal WinUSB → WAV capture PoC tool
│   ├── CableRecord.cs          # WASAPI capture tool (RMS report + WAV) for acceptance tests
│   ├── CableVerify.cs          # CABLE Output mix-format / RMS probe
│   ├── MicRawDump.cs           # One-shot WinUSB diagnostic (packet dump + lane stats)
│   ├── run-poc.bat             # Build + run ApogeeMicPoc, save log to poc-result.txt
│   ├── analyze-wav.ps1         # RMS/peak/lane analysis for a 16/24-bit WAV
│   ├── make_stimulus.py        # Controlled acoustic stimulus (silence/noise/tone/speech)
│   ├── analyze_live.py         # Live OFF/ON WAV comparison metrics
│   ├── run_live_compare.ps1    # Full live A/B capture + analysis driver
│   ├── run_selftest.ps1        # 10 s / N s selftest with accurate CPU measurement
│   └── cpu_probe.py            # Independent GetProcessTimes CPU cross-check
└── README.md
```

---

## Rolling Back / Uninstalling

Everything is 100% reversible:
1. Right-click the tray icon → uncheck **Start with Windows** → **Exit**.
2. Open **Device Manager** → **Universal Serial Bus devices** → right-click
   the MiC → **Uninstall device** (check *"Attempt to remove the driver for
   this device"*).
3. Unplug and replug the MiC to restore default Windows enumeration.
4. Optionally uninstall VB-CABLE by running `VBCABLE_Setup_x64.exe` as
   administrator → **Remove Driver**.

---

## Troubleshooting

- **Tray icon stays orange (`busy / needs replug`):** Unplug and replug the
  MiC USB cable for 2 seconds; `ApogeeMicBridge` will reconnect automatically.
- **No sound in recording apps:** Check that your app is recording from
  **`CABLE Output (VB-Audio Virtual Cable)`** (not `CABLE Input`, and not the
  old broken `MiC` entry if any).
- **Input level too quiet:** Turn up the physical gain wheel on the side of
  the MiC (keep the LED green, avoid red clipping), or right-click the tray
  icon → **Digital Gain** → `+6 dB` / `+12 dB`.
- **Audio dropouts on a crowded USB hub:** Plug the MiC directly into a
  motherboard USB port rather than a heavily loaded Single-TT USB 2.0 hub.

---

## Disclaimer & License

This is an independent, community-built open-source project and is not
affiliated with or endorsed by Apogee Electronics Corp. "Apogee" and "MiC"
are trademarks of Apogee Electronics Corp.

Source code is released under the [MIT License](LICENSE). The original
upstream project is
[`Citizenyolo/apogee-mic-96k-windows-bridge`](https://github.com/Citizenyolo/apogee-mic-96k-windows-bridge)
(MIT).
