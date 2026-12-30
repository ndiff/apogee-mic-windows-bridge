# Technical Notes: Apogee MiC on Windows

## 0. Local adaptation: original MiC (`VID_0C60&PID_000B&REV_0202`)

This document has two layers. **Sections 1–4 are the upstream
`Citizenyolo/apogee-mic-96k-windows-bridge` (v1.0.0) notes for the MiC 96k
(`PID_001B`, `REV_0201`, 96 kHz)**, preserved verbatim except for corrections
explicitly marked *CORRECTED* below. The pristine upstream copy is kept in
`../../_upstream/`. The local build additionally supports the **original
MiC** (`PID_000B`, `REV_0202`, friendly name `MiC`), verified on this
machine on 2026-12-30. Facts established by local measurement (see
`../../FINDINGS.md`, Rounds 12–20):

- Native stream: **48,000 Hz, 4-byte subframes, EP 0x82, MaxPkt = 192
  bytes/ms** (`48 samples/ms × 1 channel × 4 bytes`). 192 bytes/ms is
  ambiguous with 96 kHz / 2-byte, so `DetectMicFormat` prefers the 4-byte
  reading (48 kHz first, then 44.1 kHz, then 96 kHz) when no 2/3-byte rate
  fits.
- Sample format: **24-bit MSB-aligned in a 4-byte container** (byte 0 ==
  `0x00`, valid audio in bytes 1..3), decided at runtime by lane statistics,
  not assumed. Lane stats in the first packets: `nonZeroLane0 > 0` and
  `nonSignLane3 == 0` for MSB, the inverse for LSB.
- `SET_CUR` to 96 kHz is accepted by the device but it **still emits
  48 kHz / 4-byte** frames — so the bridge never trusts a requested rate;
  it infers rate and width from the actual `MaxPkt` bytes, and issues
  `SET_CUR` with the detected rate.
- Startup mute is scaled to the detected rate (`0.015 s × _micSampleRate`,
  i.e. 720 samples at 48 kHz), and the 96 kHz → <80 kHz FIR runs only when
  `_micSampleRate >= 96000 && target < 80000` — i.e. it is a no-op on the
  original MiC at 48 kHz.
- The 96 kHz `SET_CUR` / babble findings in Section 3.3 were **not**
  reproduced on the original MiC: no babble was observed at 48 kHz or
  after a 96 kHz `SET_CUR` (the device kept emitting 48 kHz frames).
- Acceptance (2026-12-30): 10 s speech capture, per-second RMS
  -16.3…-27.6 dBFS vs -48.7 dBFS silence, peak -0.6 dBFS, confirmed by the
  user as clear and identical to what was said; 60 s continuous capture,
  2,880,000 frames, zero drops, peak -4.4 dBFS.

---

## 1. Raw USB Descriptors (`VID_0C60&PID_001B&REV_0201`) — upstream capture

Captured directly from the USB hub via `IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION`:

### Device Descriptor (18 bytes)
```text
12 01 00 02 00 00 00 08 60 0C 1B 00 01 02 02 01 00 01
```
- `bcdUSB = 0x0200` (Full-Speed, `bMaxPacketSize0 = 8`)
- `idVendor = 0x0C60` (Apogee Electronics Corp.)
- `idProduct = 0x001B` (MiC 96k)
- `bcdDevice = 0x0201` (`REV_0201`)
- `iSerialNumber = 0` (no USB serial number)

### Configuration Descriptor (109 bytes)
```text
[ 9 t=0x02] 09 02 6D 00 02 01 01 80 05
[ 9 t=0x04] 09 04 00 00 00 01 01 00 01   # Interface 0: Audio Control (UAC 1.0)
[ 9 t=0x24] 09 24 01 00 01 1E 00 01 01   # CS_INTERFACE HEADER (bcdADC 1.00, 1 streaming IF)
[12 t=0x24] 0C 24 02 04 01 02 05 01 03 00 00 09
            # INPUT_TERMINAL ID=4, Type=0x0201 (Microphone), Assoc=5,
            # bNrChannels=1, wChannelConfig=0x0003 (L+R bits on a mono channel!)
[ 9 t=0x24] 09 24 03 05 01 01 04 04 0B   # OUTPUT_TERMINAL ID=5, USB Streaming, Source=4
[ 9 t=0x04] 09 04 01 00 00 01 02 00 01   # Interface 1 Alt 0: Zero-bandwidth idle
[ 9 t=0x04] 09 04 01 01 01 01 02 00 01   # Interface 1 Alt 1: Active Audio Streaming
[ 7 t=0x24] 07 24 01 05 01 01 00         # AS_GENERAL: TerminalLink=5, Delay=1, Format=PCM (0x0001)
[20 t=0x24] 14 24 02 01 01 04 18 04 44 AC 00 80 BB 00 88 58 01 00 77 01
            # FORMAT_TYPE_I:
            #   bNrChannels    = 1 (mono)
            #   bSubframeSize  = 4 (32-bit container!)
            #   bBitResolution = 24 (24-bit valid audio!)
            #   bSamFreqType   = 4 discrete rates: 44100, 48000, 88200, 96000 Hz
[ 9 t=0x05] 09 05 82 0D 80 01 01 00 00   # EP 0x82 IN: Isochronous, Synchronous, wMaxPacketSize=384, bInterval=1ms
[ 7 t=0x25] 07 25 01 01 01 01 00         # CS_ENDPOINT: Sampling Frequency control supported (SET_CUR/GET_CUR)
```

> The original MiC (`PID_000B`, `REV_0202`) shares the same descriptor
> structure (UAC 1.0, EP 0x82, 4-byte subframe, 24-bit), but its native
> rate is 48 kHz and its `wMaxPacketSize` is 192, not 384. No raw
> descriptor hex dump for the 000B has been independently captured yet —
> do not treat the hex above as the 000B's.

## 2. Why Windows `usbaudio.sys` Fails

When Windows binds `wdma_usb.inf` (`usbaudio.sys`) to `MI_00`:
- Windows creates an audio capture endpoint in `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\...` with `DeviceState = 1`, **but fails to populate `PKEY_AudioEngine_DeviceFormat` (`{f19f064d-...},0`) or mix format**.
- Calling `IAudioClient::GetMixFormat()` returns `0x80004001` (`E_NOTIMPL`).
- This occurs because Windows' legacy UAC 1.0 driver (`usbaudio.sys`) rejects `bSubframeSize = 4` paired with `bBitResolution = 24` (and strict channel mask validation rejects `bNrChannels = 1` with `wChannelConfig = 0x0003`).

## 3. Wire-Level Streaming Findings

During WinUSB bring-up (`tools/ApogeeMicPoc.cs`), we observed several critical hardware behaviors:

1. **Sample Format (MSB-Aligned 24-in-32):**
   - Each 4-byte subframe carries `[0x00, B0, B1, B2]` (little-endian signed 24-bit audio shifted left by 8 bits into a 32-bit word).
   - Valid audio is decoded cleanly as:
     ```csharp
     int v = (pktBytes[o + 1] << 8) | (pktBytes[o + 2] << 16) | (pktBytes[o + 3] << 24);
     float sample = v * (1.0f / 2147483648.0f);  // v already shifted left 8;
                                                 // equivalent to val / 2^23
     ```
2. **Startup `0xFF` Frames:**
   - Immediately after activating `Alt Setting 1`, the first ~4 ms contain `0xFFFFFFFF` fill words before the ADC/I2S stream stabilizes.
   - *CORRECTED (upstream said ~415 samples at 96 kHz, i.e. 4.3 ms):* the
     fill is ~4 ms ≈ 384 samples at 96 kHz (≈192 at 48 kHz).
   - *CORRECTED (upstream hard-coded 1440 samples):* the current bridge
     mutes `0.015 s × _micSampleRate` (720 samples at 48 kHz, 1440 at 96 kHz)
     on stream start for a completely click-free startup.
3. **Native 96 kHz Streaming Stability (`384` bytes/ms) — MiC 96k only:**
   - `wMaxPacketSize = 384` matches `96 samples/ms × 1 channel × 4 bytes = 384 bytes/ms`.
   - Sending `SET_CUR = 96000 Hz` (`bmRequestType=0x22, bRequest=0x01, wValue=0x0100, wIndex=0x0082`, payload `00 77 01`) immediately after `SetCurrentAlternateSetting(1)` and immediately priming the `WinUsb_ReadIsochPipeAsap` queue yields **0 dropped packets and 0 USB errors** (even behind a Single-TT `FE1.1s` USB 2.0 hub!).
   - By contrast, delaying reads after activating `Alt 1` or issuing `WinUsb_ResetPipe` (`CLEAR_FEATURE(HALT)`, illegal on isochronous endpoints) or requesting 48 kHz while the device outputs 384-byte frames triggers `USBD_STATUS_BABBLE_DETECTED` (`0xC0000012`), causing the hub to disable the port until replugged.
   - Running the hardware natively at **96 kHz** and downsampling cleanly in software avoids all babble conditions and works universally regardless of VB-CABLE's configured Windows sample rate (44.1 / 48 / 96 kHz).
   - *Local note:* these babble observations are upstream MiC 96k results.
     On the original MiC (192 bytes/ms) the bridge issues `SET_CUR` with
     the detected 48 kHz rate and no babble was observed; a 96 kHz
     `SET_CUR` was accepted but the device kept emitting 48 kHz frames.

## 4. DSP & Clock-Drift Architecture

Because the MiC's internal crystal oscillator and Windows' VB-CABLE render clock are asynchronous, they will drift by ~10–100 ppm relative to each other.

`ApogeeMicBridge` handles this with:
- **Lock-free SPSC ring buffer** (`65,536` floats) between the MMCSS `Pro Audio` USB capture thread and the WASAPI event-driven render thread.
- **7-tap linear-phase FIR low-pass filter** (`[-0.0294, 0, 0.2794, 0.5, 0.2794, 0, -0.0294]`) applied at 96 kHz whenever the target output rate is `< 80 kHz`, preventing high-frequency aliasing during 96 → 48 kHz decimation. (Applies only when the detected source rate is ≥ 96 kHz; it is bypassed at 48 kHz.)
- **PI-controlled fractional linear resampler** targeting a nominal ring-buffer fill of `0.025 × _micSampleRate` samples (~25 ms at the mic rate: 1200 at 48 kHz, 2400 at 96 kHz), smoothly adjusting step size within `±0.5%` (typically `< ±0.01%` in steady state — completely inaudible) so latency stays constant indefinitely without underruns or overflows.
- **Optional RNNoise stage (`DenoiseStage`, 48 kHz target only)**: a lock-free FIFO queue of 480-sample (10 ms) frames preceding the WASAPI render callback. The resampler output is accumulated into 480-sample frames in the **int16 float domain** (`[-32768,32767]`, matching the upstream C API), processed by `RnnoiseDenoiser.ProcessFrame`, and drained back to normalized `[-1,1]` float32 for WASAPI. On toggle / underrun / overflow, both the denoiser state and FIFO are reset to avoid stale spectral state; exceptions silence the current frame and reset instead of terminating the render thread. Full port design and golden-vector results are in [`RNNOISE-DESIGN.md`](RNNOISE-DESIGN.md).
