# Independent Code Review — ApogeeMicBridge.exe

Scope: inlined `ApogeeMicBridge.cs:1-1698` only. `DenoiseStage` / `RnnoiseModel` implementations are **not inlined**; behaviour depending on them is flagged as unverifiable, not assumed correct. Evidence files (`README.md`, `loop/evidence/*`) are treated as claims, not proof.

## 1. Startup path: `Program.Main → Mutex → TrayAppContext → AudioBridgeEngine → Start() → UI timer`

**Trace (works on the happy path):**

- `Program.Main` is `[STAThread]` (`ApogeeMicBridge.cs:1658`), self-test branch first (`:1662-1680`), then `Global\ApogeeMicBridge_SingleInstance_v1` mutex (`:1683`), `Application.Run(new TrayAppContext())` (`:1693`).
- `TrayAppContext()` sets `_logPath` before any logging (`:1430-1433`), creates icons (`:1435-1437`), constructs `AudioBridgeEngine(Log)` (`:1439`), builds menu/tray (`:1441-1479`), calls `_engine.Start()` (`:1482`), then creates/starts the 250 ms `_uiTimer` (`:1484-1486`). Log delegate is safe to call from worker threads at that point.
- `AudioBridgeEngine.Start()` (`:442-460`) sets `_running`, clears ring/counters, sets `WaitingForMic`, starts USB thread (Highest, default STA) and render thread (Highest, `SetApartmentState(MTA)` at `:456` before `Start()` at `:459` — correct order).

**Findings:**

- **C1 — Fatal-error state is unrecoverable from the tray.** Both worker loops set `_state = Error` in their `catch` blocks (`:1013-1018`, `:1383-1388`) but never clear `_running`. `Start()` early-returns `if (_running) return;` (`:444`). Repro: any unhandled exception in `UsbCaptureLoop`/`WasapiRenderLoop` (e.g. a `Marshal` fault) → threads exit, UI shows `Error`, but Pause/Resume (`OnToggleClick`, `:1516-1528`) calls `Start()`, which no-ops. Only Exit recovers. Fix: clear `_running` in the `catch`/`finally`, or make `Start()` restart when threads are dead.
- **C2 — `Start()`/`Stop()` are not synchronised.** `OnToggleClick` decides Resume vs Pause from `State == Stopped` (`:1518`), but `Stop()` only sets `Stopped` *after* two `Join(2000)` calls (`:467-469`). A double-click / double menu activation during the join window calls `Stop()` twice (harmless) or `Start()` while old threads are still alive, overwriting `_usbThread`/`_renderThread` (`:454-455`) and leaking the old threads, which then both open the same WinUSB device. Fix: guard with a lock / `Interlocked` state transition, and only return from `Start()` after confirming old threads are dead.
- **M1 — `Start()` can leave `_running=true` with no threads.** If `new Thread(...)`/`Start()` throws, the exception propagates out of the `TrayAppContext` constructor and the app dies; if it throws after `_usbThread.Start()` but before `_renderThread.Start()`, `_running` stays true and the guard blocks retry. Wrap thread creation in try/catch and roll back `_running`.
- **m1 — Mutex `using` scope is fine** (`:1683-1695`): the mutex is held for the whole `Application.Run`, released on exit. Second instance shows a `MessageBox` and returns 0 (`:1685-1689`). No bug.

## 2. `UsbCaptureLoop`: detection, Alt 1, isochronous lifecycle, reconnect, Alt 0

**Trace (mostly sound):**

- Polls `FindApogeePath()` (`:650`), sleeps interruptibly 1200 ms when absent (`:656`), sets `WaitingForMic` (`:654`). `FindApogeePath` enumerates WinUSB GUIDs from the registry (`FindWinUsbGuids`, `:517-576`) plus a fallback GUID (`:573`), uses `SetupDiGetClassDevs`/`EnumDeviceInterfaces`/`GetDeviceInterfaceDetail` (`:583-612`), and correctly reads the path at offset 4 after writing `cbSize` (`:599-602` — `SP_DEVICE_INTERFACE_DETAIL_DATA` is `cbSize` + path, no `dwFlags` field).
- Opens with `FILE_FLAG_OVERLAPPED` (`:660-662`), `WinUsb_Initialize` (`:679`), resolves interface 1 via `QueryInterfaceSettings`/`GetAssociatedInterface` (`:688-703`), `SetCurrentAlternateSetting(1)` (`:705`), `QueryPipeEx` (`:713`), pre-allocates 6×8-packet transfers (`:721-746`), detects rate/width (`:760`), issues UAC `SET_CUR` (`:769-778`), primes all 6 (`:785-797`), then round-robins `WaitForSingleObject(500)` → `GetOverlappedResult` → decode → re-submit (`:825-973`).
- Cleanup in `finally` (`:976-1001`): `_micActive=false`, `AbortPipe`, drain pending transfers (250 ms each), unregister/free/close all handles, `SetCurrentAlternateSetting(0)` (`:999`). Outer `finally` frees interfaces and closes `hFile` (`:1003-1008`). This is the correct Alt-0 restoration path.

**Findings:**

- **C2 — Early `continue` paths skip the Alt-0 / stream teardown only by accident of nesting, and one path leaks a pending-transfer wait.** Continues at `:685, :700, :709, :717` run the outer `finally` (`:1003`) but not the inner one (`:976`) — correct, since no stream was started. The `allocOk==false` continue at `:753` *does* run the inner `finally`, which calls `AbortPipe` and `SetCurrentAlternateSetting(0)` on a stream that was never primed — harmless but noisy. No leak found here; noted for clarity.
- **C2 — Cleanup can exceed `Stop()`'s join budget.** Six pending transfers × `WaitForSingleObject(...,250)` (`:987`) = up to 1500 ms, plus `AbortPipe` and handle teardown, against `Join(2000)` in `Stop()` (`:467`). On a slow/unresponsive device the USB thread can still be alive when `Start()` is re-invoked (see C2 above). Reduce the per-transfer wait or join with a longer, single deadline.
- **M1 — `WinUsb_QueryInterfaceSettings` result unchecked** (`:689`). If it fails, `if0` is zero-initialised, `bInterfaceNumber==0`, so the code falls through to `GetAssociatedInterface` — usually the right thing, but a failed query on a device whose interface 0 *is* interface 1 would take the wrong branch. Check the return.
- **M2 — `DetectMicFormat` ambiguity for 2-byte widths** (`:498-513`). Widths are tried 4→3→2, so 192 B/ms correctly resolves to 48 kHz/4 B (comment at `:492-497`), but 96 B/ms resolves to 48 kHz/2 B before 96 kHz/2 B is considered. A hypothetical 96 kHz/2 B device would be mis-decoded. Acceptable given the documented hardware (48 kHz/4 B and 96 kHz/4 B), but the comment overstates the guarantee.
- **m1 — `pktBytes` is sized `bytesPerPkt` (`:802`) and `Marshal.Copy(..., len)` (`:869`) trusts `pd.Length <= x.BufLen` (`:865`) but not `len <= bytesPerPkt`.** A malformed packet with `Length > bytesPerPkt` (but `<= BufLen`) would throw `ArgumentException` and kill the loop via the outer `catch` (compounding the C1 above). Add `len <= bytesPerPkt` to the guard.

## 3. `WasapiRenderLoop`: open, mix-format, PI resampler, ring, denoise, reopen

**Trace (happy path works):**

- `FindCableInputDevice` (`:254-295`) enumerates `eRender`/`ACTIVE` endpoints (`:259`), reads friendly name via `PKEY_Device_FriendlyName` (pid 14, `vt==31`/`VT_LPWSTR`, ptr at offset 8 — correct for 64-bit `PROPVARIANT` at `:194-199`), prefers exact `CABLE Input`, falls back to non-16ch VB-Audio devices (`:280-289`).
- `Activate` → `GetMixFormat` → float/PCM detection incl. `WAVEFORMATEXTENSIBLE` (`:1076-1082`) → `Initialize` with `max(default*2, 20 ms)` (`:1090-1094`) → event handle → `GetService(RenderClient)` → pre-fill silence → `Start()` (`:1102-1130`).
- Inner loop: `WaitForSingleObject(hEvent, 200)` (`:1149`), `GetCurrentPadding` failure → break/reopen (`:1154-1159`), underrun/prime gate (`:1172-1184`), drift snap at `avail > 14400` (`:1191-1198`), PI controller (`:1201-1205`), denoise toggle reset (`:1207-1215`), denoise branch (`:1217-1296`) vs bypass branch (`:1297-1365`), `ReleaseBuffer(framesToWrite, 0)` (`:1367`).
- Outer `finally` (`:1372-1378`) closes the event, frees the mix format with `FreeCoTaskMem`, releases COM objects. Reopen loop sleeps 1000 ms (`:1380`).

**Findings:**

- **C1 — `dev` COM object leaks on `Activate` failure.** `Activate` is called *outside* the `try` (`:1054`), and the failure path `continue`s at `:1059` without `ReleaseComObject(dev)`. Repeated cable-unplug/replug cycles leak one `IMMDevice` per attempt. Move `Activate` inside the `try` or release on the failure path. (The enumerator `en` in `FindCableInputDevice` is also never released — M2.)
- **C2 — Unsupported output format spins silently.** If the mix format is neither 32-bit float nor 16-bit PCM, both branches `ReleaseBuffer(..., SILENT)` and `continue` (`:1281-1282`, `:1362-1363`) without resetting `primed`/`phase` or logging. The event-driven loop will retry every period forever, producing silence with no diagnostic. Log once and break to reopen, or at least set `primed=false`.
- **C2 — Denoise branch trusts `DenoiseStage.Read` to fill `framesToWrite`.** `chunks` is computed from `toGenerate = framesToWrite - stage.Available` (`:1222-1223`), but whether `ProcessFrame()` always emits exactly `FrameSize` samples into the FIFO is unverifiable from the inlined code. If it emits fewer, `stage.Read(mono, 0, framesToWrite)` (`:1258`) reads stale/zero data and the output is corrupted without any error. Verify `DenoiseStage`'s contract, or assert `stage.Available >= framesToWrite` before `Read`.
- **M1 — `SetEventHandle` return unchecked** (`:1103`). If it fails, the loop waits 200 ms, times out, and retries forever (`:1149-1151`) — a silent hang that looks like "waiting". Check the HRESULT and break.
- **M1 — `audioClient.Stop()` is skipped on exception.** `Stop()` at `:1370` runs only on normal inner-loop exit; an exception jumps to `finally` (`:1372`) which releases the client without stopping the stream. Usually harmless (release stops it), but explicit `Stop()` in `finally` is safer.
- **M2 — `PROPVARIANT` string is never freed** (`:275-277`). `Marshal.PtrToStringUni` copies the string but the `PROPVARIANT` allocation is left for the property store to reclaim on release — acceptable, but the `IPropertyStore`/`IMMDeviceCollection` are also never released in `FindCableInputDevice`. Minor COM leak per poll cycle (only on the not-found path, since the found path returns early).
- **m1 — `TARGET_FILL` uses `_micSampleRate` (`:1135`) while `avail` is in mic-rate samples — consistent, but the `14400` snap threshold (`:1191`) is a hard-coded 48 kHz value (300 ms). At 96 kHz it snaps at 150 ms. Harmless (it's a safety net), but should scale with `_micSampleRate`.**

## 4. Tray UI: pause/resume, gain, denoise, autostart, exit

**Trace:**

- Pause/Resume via menu and double-click (`:1443`, `:1480`, `:1516-1528`); gain submenu sets `_engine.GainDb` and checkmarks (`:1499-1506`); denoise toggle flips the volatile flag (`:1508-1514`); autostart reads/writes `HKCU\...\Run` (`:1530-1567`); exit stops timer, disposes engine, hides/disposes tray and icons, `Application.Exit()` (`:1594-1605`); `_uiTimer` refreshes icon/status/tooltip every 250 ms (`:1569-1592`).

**Findings:**

- **C2 — Denoise menu state can disagree with the engine after a rate change.** `OnToggleDenoise` sets `_miDenoise.Checked = enable && DenoiseAvailable` (`:1512`), but `OnUiTick` recomputes `Checked = denoiseSupported && DenoiseEnabled` where `denoiseSupported` also requires `TargetSampleRate == 48000` (`:1583-1585`). If the user toggles denoise while the cable is at 44.1 kHz, the click is accepted (menu was enabled from a stale tick) but the next tick unchecks it — confusing, not fatal. Gate the click handler on the same `denoiseSupported` predicate.
- **M1 — `OnToggleClick` trusts `State` instead of `_running`.** After the C1 fatal-error case, `State == Error` → calls `Stop()` (which sets `Stopped`) → next click calls `Start()` → still blocked by `_running`. The UI appears to work while doing nothing. Fix the engine state machine (C1) rather than the UI.
- **M1 — `Log()` is not thread-safe.** `File.AppendAllText` (`:1494`) is called concurrently from the UI thread, USB thread, and render thread. Concurrent opens can throw `IOException` (caught, `:1496`) — log lines are lost, not fatal — but interleaved writes are possible. Guard with a `lock`.
- **m1 — `_uiTimer` is stopped but never disposed** (`:1596`), and the `ContextMenuStrip` is never disposed. Process exits immediately after, so impact is nil.
- **m1 — `CreateMicIcon` uses `Icon.FromHandle(...).Clone()` then `DestroyIcon`** (`:1648-1650`) — correct pattern. Resource stream name is case-sensitive (`apogee_mic_round.png`, `:1622`); if the embedded resource name differs in case, the fallback red circle is drawn silently. Acceptable.

## 5. Cross-thread interaction

- **Volatile fields:** `_running`, `_micActive`, `_gainLinear`, `_peakLevel`, `_targetSampleRate`, `_cableName`, `_state`, `_statusDetail`, `_denoiseEnabled`, `_micSampleRate` are all `volatile` (`:368-387`) — good. Counters use `Interlocked` (`:405-409`, `:867-868`). `_denoiseFrames`/`_goodPackets`/`_errPackets` are only touched via `Interlocked` — good.
- **C2 — `_targetSampleRate` is written by the render thread (`:1087`) and read by the USB thread (`:859`) and UI (`:1583`).** Before the first successful render open it defaults to 48000, so a 96 kHz mic with no cable yet skips anti-aliasing — correct by accident. After a cable rate change, the USB thread may apply the new rate mid-stream; the PI controller in the render thread recomputes `baseRatio` only on reopen (`:1132`), so a rate change without reopen leaves `baseRatio` stale. In practice a rate change implies a device reopen, so this is low-risk.
- **M1 — `FloatRingBuffer` overflow handling is racy.** `Push` advances `_readPos` when full (`:332-336`) while the render thread may be in `Peek`/`Consume` (`:341-351`). The SPSC assumption breaks under overflow: the render thread can read a slot that was just overwritten, or `Consume` can move `_readPos` past a sample the producer just dropped. The `avail > 14400` snap (`:1191`) mitigates wild drift, but a burst overflow still risks a click/glitch. Acceptable for a bridge, but the "lock-free SPSC" comment (`:298`) overstates the guarantee.
- **M2 — `_peakLevel` is written by the USB thread every ~4800 samples (`:941-946`) and read by the UI thread (`:1579`).** `volatile float` is fine on x86/x64; no tearing concern.
- **COM lifetime:** render thread is MTA (`:456`), USB thread is STA by default but uses only WinUSB P/Invokes — fine. `MMDeviceEnumerator` creation (`:257`) happens on the render (MTA) thread — correct for WASAPI.

## Verdict: **PASS_WITH_NOTES**

The end-to-end happy path — startup, WinUSB Alt-1 streaming, WASAPI render with PI resampling, denoise ON/OFF, pause/resume, autostart, exit — is coherent and, per the inlined code, should run in normal tray-GUI usage. The USB teardown (Alt 0) and WASAPI reopen paths are properly structured. However, one correctness bug makes fatal errors unrecoverable from the tray, and several COM/race issues will bite under replug and double-click conditions.

### Top prioritised actions

1. **C1** — Clear `_running` (or reset thread handles) in both worker `catch` blocks (`:1013-1018`, `:1383-1388`) so `Start()` can restart after a fatal error.
2. **C2** — Serialise `Start()`/`Stop()` with a lock and verify old threads are dead before spawning new ones (`:442-472`); lengthen the USB join or use a single deadline.
3. **C1** — Release `dev` on the `Activate`-failure path (`:1054-1060`) and move `Activate` inside the `try`.
4. **C2** — Verify `DenoiseStage.Read` always fills the requested count, or assert `stage.Available >= framesToWrite` before `:1258`.
5. **C2** — Log and break (reopen) on unsupported mix formats instead of silent infinite silence (`:1281-1282`, `:1362-1363`).
6. **M1** — Check `SetEventHandle` (`:1103`) and `QueryInterfaceSettings` (`:689`) HRESULTs; synchronise `Log()` (`:1489-1497`).
7. **M1** — Gate `OnToggleDenoise` on the same `denoiseSupported` predicate used by `OnUiTick` (`:1508-1514` vs `:1583-1585`).