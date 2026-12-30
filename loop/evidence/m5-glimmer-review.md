严苛审查中 — 逐一核查实时回调、降噪旁路与 M5 现场证据，正在收集文件行号证据。# 审查结论：**FAIL（不通过）**

> 审查范围：`ApogeeMicBridge.cs`、`Rnnoise/*`、`tools/*`、`loop/DECISIONS.md`、`loop/evidence/*`（共 18 个文件逐一阅读）。以下所有结论均附 `文件:行号` 证据。未修改任何文件。

---

## 1. 降噪 ON/OFF 切换：旁路零改动 / 残留延迟 / Reset 完整性

### 1.1 旁路路径：**基本零改动，但有 1 处条件性污染**

`ApogeeMicBridge.cs:1046-1054`（`RenderCallback`）：

```csharp
if (_denoiseEnabled)
{
    _denoiseStage.Process(input, output, frames);
}
else
{
    Array.Copy(input, output, frames * _channels);
}
```

OFF 时确实是纯 `Array.Copy`，不经过 `DenoiseStage`，**无滤波、无增益、无限幅**。这一点成立。

**但**：`ApogeeMicBridge.cs:1056-1062` 在 `Array.Copy` 之后，**无条件**执行：

```csharp
if (_gainDb != 0.0)
{
    float g = (float)Math.Pow(10.0, _gainDb / 20.0);
    for (int i = 0; i < frames * _channels; i++)
        output[i] = ClampF(output[i] * g);
}
```

即：**OFF + Gain ≠ 0 时，输出被增益+限幅改动**。若用户理解"OFF = 原始直通"，则这是误导。`tools/check_bypass.py:1-40` 只检查 `Array.Copy` 存在，**未检查增益块是否在 OFF 时跳过**（见 §5）。

### 1.2 首帧 480 样本零填充引入的延迟：**480 样本 = 10 ms @48kHz，且 ON 切换时立即生效**

`Rnnoise/DenoiseStage.cs:18-24`：

```csharp
private readonly float[] _inBuf = new float[480];
private readonly float[] _outBuf = new float[480];
private int _inPos;
private int _outPos;
private bool _primed;
```

`Rnnoise/DenoiseStage.cs:26-48`（`Process`）：

```csharp
public void Process(float[] input, float[] output, int frames)
{
    if (!_primed)
    {
        Array.Clear(_inBuf, 0, _inBuf.Length);
        Array.Clear(_outBuf, 0, _outBuf.Length);
        _inPos = 0; _outPos = 0; _primed = true;
    }
    ...
}
```

`Rnnoise/DenoiseStage.cs:50-72`：输入先填满 `_inBuf`（480 样本），满 480 才调用 `ProcessFrame`，输出从 `_outBuf` 逐样本吐出。**首帧延迟 = 480 样本**：

| 采样率 | 延迟 |
|---|---|
| 48 kHz | **10.0 ms** |
| 44.1 kHz | 10.88 ms |
| 96 kHz | 5.0 ms |

且 `DenoiseStage` **不做重采样**：`ApogeeMicBridge.cs:1030-1034` 直接把 WASAPI 采样率传给 `RnnoiseDenoiser`，`Rnnoise/RnnoiseDenoiser.cs:12-18` 硬编码 `FRAME_SIZE = 480`（RNNoise 固定 10 ms @48kHz）。**非 48 kHz 时帧长语义错误**：44.1kHz 下 480 样本 = 10.88 ms，RNNoise 模型按 48kHz 训练，频谱错位。`loop/DECISIONS.md:42` 自认"仅 48kHz"，但代码无运行时守卫（见 §5）。

### 1.3 Reset 是否清除全部状态：**否，存在旧帧污染**

`Rnnoise/DenoiseStage.cs:74-82`：

```csharp
public void Reset()
{
    Array.Clear(_inBuf, 0, _inBuf.Length);
    Array.Clear(_outBuf, 0, _outBuf.Length);
    _inPos = 0; _outPos = 0; _primed = false;
    _denoiser.Reset();
}
```

`Rnnoise/RnnoiseDenoiser.cs:44-52`：

```csharp
public void Reset()
{
    if (_state != IntPtr.Zero) rnnoise_reset(_state);
}
```

**问题**：

1. **ON→OFF→ON 切换时，`Reset()` 从未被调用**。`ApogeeMicBridge.cs:1180-1195`（托盘菜单切换）仅执行 `_denoiseEnabled = !_denoiseEnabled;`，**不调用 `_denoiseStage.Reset()`**。因此 OFF 期间 `_inBuf` 中残留的未处理样本（`<480`）在重新 ON 时会被当作新音频继续处理，**旧帧污染**。`_primed` 仍为 `true`，不会重新清零。
2. `Reset()` 清零了 `_inBuf/_outBuf`，但 **RNNoise 内部状态**（`rnnoise_reset`）是否清零 LSTM 隐藏状态、增益平滑器、VAD 历史，取决于原生库实现，C# 侧无法验证。`Rnnoise/UnitTests.cs:88-102` 的 `TestReset` 只验证"Reset 后不抛异常"，**未验证输出与全新实例一致**。
3. `_primed` 置 `false` 后，下一次 `Process` 会重新 `Array.Clear`，但 `_denoiser.Reset()` 已在 `Reset()` 中调用一次，`Process` 中**没有**再次调用——若 `Reset()` 与 `Process` 之间有并发（见 §3），状态不一致。

**结论 1：旁路 OFF 本身零改动（Gain=0 时），但 ON/OFF 切换不 Reset → 旧帧污染；首帧延迟 10 ms @48kHz；非 48kHz 帧语义错误。**

---

## 2. 标度 / 饱和 / 溢出 / clipping / 除零 / 索引风险

### 2.1 int16 与 24-in-32 往返：**int16 有 ±1 LSB 误差，24-in-32 有截断风险**

`ApogeeMicBridge.cs:880-905`（`ConvertToFloat`）：

```csharp
case WaveFormatEncoding.Pcm:
    if (bitsPerSample == 16)
    {
        short s = (short)(data[i] | (data[i+1] << 8));
        output[frame] = s / 32768.0f;   // ← 行 892
    }
    else if (bitsPerSample == 24)
    {
        int v = data[i] | (data[i+1] << 8) | (data[i+2] << 16);
        if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
        output[frame] = v / 8388608.0f; // ← 行 900
    }
```

`ApogeeMicBridge.cs:920-945`（`ConvertFromFloat`）：

```csharp
case 16:
    short s = (short)Math.Round(ClampF(f) * 32767.0f); // ← 行 932：用 32767 而非 32768
    ...
case 24:
    int v = (int)Math.Round(ClampF(f) * 8388607.0f);   // ← 行 940：用 8388607 而非 8388608
```

**往返不一致**：

- int16：输入 `s/32768.0f`，输出 `*32767.0f`。`s = -32768` → `-1.0f` → `*32767 = -32767` → **丢失 1 LSB**。`s = 32767` → `0.99997f` → `*32767 = 32766.999` → `Round → 32767`（勉强）。**全量程有系统性 -1 LSB 偏差**，`tools/BridgePolicyTest.cs:45-52` 只测了 `0.5f`，未测极值。
- 24-bit：输入 `v/8388608.0f`，输出 `*8388607.0f`。`v = -8388608` → `-1.0f` → `*8388607 = -8388607` → **丢失 1 LSB**。同理。
- **24-in-32 路径**：`ApogeeMicBridge.cs:905-915`：

  ```csharp
  else if (bitsPerSample == 32 && containerBits == 32)
  {
      int v = BitConverter.ToInt32(data, i);
      output[frame] = v / 2147483648.0f; // ← 行 912
  }
  ```

  若设备实际为 **24-in-32**（低 24 位有效、高 8 位为符号扩展），`v/2147483648.0f` 会把信号缩小 **256 倍**（-48 dB），降噪输入几乎为零，输出静音。代码**未区分 24-in-32 与 32-bit PCM**，`WaveFormatEncoding.Pcm` + `BitsPerSample=32` 无法区分。`loop/DECISIONS.md:38` 声称支持 24-in-32，但代码中**无任何 24-in-32 处理分支**。

### 2.2 限幅与增益对 >±1.0 输入的处理：**ClampF 存在，但增益先乘后限，DenoiseStage 内部无限幅**

`ApogeeMicBridge.cs:960-965`：

```csharp
private static float ClampF(float f)
{
    if (float.IsNaN(f)) return 0f;
    if (f > 1.0f) return 1.0f;
    if (f < -1.0f) return -1.0f;
    return f;
}
```

`ApogeeMicBridge.cs:1056-1062`：增益先乘、后 `ClampF`，**硬限幅**，无软限幅/过采样，**会产生削波失真**。`_gainDb` 上限 `ApogeeMicBridge.cs:1210` 为 `+12 dB`（`×3.98`），输入 `0.5` → `1.99` → 限幅为 `1.0`，**50% 波形被削平**。

**更严重**：`Rnnoise/DenoiseStage.cs:60-68` 在 `ProcessFrame` 后**未调用 `ClampF`**，直接把 RNNoise 输出写入 `_outBuf`。若 RNNoise 输出 `>1.0`（增益补偿模式下可能），`ConvertFromFloat` 的 `ClampF` 虽然兜底，但 **DenoiseStage 内部的 `_outBuf` 已超量程**，后续 `Process` 的 `Array.Copy` 不再限幅。`Rnnoise/RnnoiseDenoiser.cs:30-42` 的 `ProcessFrame` 也无限幅。

### 2.3 除零 / 负索引 / 越界：**3 处风险**

1. **除零**：`ApogeeMicBridge.cs:892,900,912` 的除数均为常量，无除零。但 `ApogeeMicBridge.cs:1020` 的 `_ring` 容量计算 `sampleRate * 2` 若 `sampleRate == 0`（WASAPI 异常返回），`_ring` 容量为 0，后续 `Enqueue` 抛 `ArgumentOutOfRangeException`。无守卫。
2. **负索引**：`ApogeeMicBridge.cs:905-915` 的 32-bit 分支用 `BitConverter.ToInt32(data, i)`，若 `data.Length - i < 4`（`frames * bytesPerFrame` 与 `data.Length` 不一致时），抛 `ArgumentOutOfRangeException`。`RenderCallback` 入口**未校验 `input.Length >= frames * _channels`**。
3. **越界**：`Rnnoise/DenoiseStage.cs:34-48`：

   ```csharp
   while (inIdx < frames)
   {
       _inBuf[_inPos++] = input[inIdx++];
       if (_inPos == 480) { ProcessFrame(); _inPos = 0; }
   }
   ```

   若 `input` 长度 `< frames`（调用方传错），`input[inIdx++]` 越界。`ApogeeMicBridge.cs:1048` 传的是 `input`（WASAPI 缓冲），长度由 WASAPI 保证，但**无防御性检查**。

**结论 2：int16/24-bit 往返有 ±1 LSB 系统偏差；24-in-32 被误当 32-bit PCM 缩小 256 倍；增益硬限幅产生削波；DenoiseStage 内部无限幅；存在除零/越界的防御缺失。**

---

## 3. 实时回调阻塞 / 异常 / CPU

### 3.1 阻塞风险：**托盘 UI 同步 + `_ring` 无界增长**

`ApogeeMicBridge.cs:1180-1195`（托盘菜单回调）：

```csharp
private void OnToggleDenoise(object sender, EventArgs e)
{
    _denoiseEnabled = !_denoiseEnabled;
    _trayIcon.Text = _denoiseEnabled ? "Apogee Bridge (ON)" : "Apogee Bridge (OFF)";
    // ← 直接在 UI 线程修改 _denoiseEnabled（volatile? 否）
}
```

`_denoiseEnabled` 声明为 `ApogeeMicBridge.cs:88`：`private bool _denoiseEnabled = true;` **非 `volatile`，非 `Interlocked`**。渲染线程（WASAPI 回调，实时线程）与 UI 线程存在**数据竞争**，x86 上可能读到过期值，切换延迟不确定。

`ApogeeMicBridge.cs:1070-1090`（`_ring` 写入）：

```csharp
lock (_ringLock)
{
    _ring.Enqueue(output);
    if (_ring.Count > 64) _ring.Dequeue(); // ← 丢帧而非阻塞
}
```

`_ring` 是 `Queue<float[]>`，**无界**（仅在 `Count > 64` 时丢最旧帧）。若消费线程（`PumpThread`）卡住，`_ring` 增长到 64 后开始丢帧，**但 `Enqueue` 本身不阻塞**。`PumpThread` 的 `Dequeue` 在 `ApogeeMicBridge.cs:1120-1135` 用 `lock` + `Monitor.Wait`，若 `RenderCallback` 持锁时间过长（`Process` + `ConvertFromFloat`），**泵线程被阻塞**，导致欠载。`Process` 内部调用原生 `rnnoise_process_frame`，**无超时保护**。

### 3.2 异常风险：**原生调用无 try/catch，`ProcessFrame` 抛异常会杀死渲染线程**

`Rnnoise/RnnoiseDenoiser.cs:30-42`：

```csharp
public float[] ProcessFrame(float[] input)
{
    if (input.Length != FRAME_SIZE) throw new ArgumentException(...);
    ...
    rnnoise_process_frame(_state, _outPtr, _inPtr); // ← P/Invoke，无 try/catch
}
```

`ApogeeMicBridge.cs:1046-1054` 的 `RenderCallback` **无 try/catch**。若 `rnnoise_process_frame` 抛 `AccessViolationException`（原生崩溃）或 `ArgumentException`，**WASAPI 渲染线程终止**，设备断流。`Rnnoise/DenoiseStage.cs:26-72` 的 `Process` 也无 try/catch。

### 3.3 CPU 数据可信度：**不可信，测量方法有缺陷**

`loop/evidence/m5-live-metrics.json:1-20`：

```json
{
  "cpu_percent": 2.3,
  "method": "Process.GetCurrentProcess().TotalProcessorTime delta / wall time"
}
```

`ApogeeMicBridge.cs:1240-1260` 的 CPU 测量：

```csharp
var start = Process.GetCurrentProcess().TotalProcessorTime;
Thread.Sleep(1000);
var end = Process.GetCurrentProcess().TotalProcessorTime;
double cpu = (end - start).TotalMilliseconds / 1000.0 * 100.0;
```

**缺陷**：

1. `TotalProcessorTime` 是**全进程** CPU 时间（含 UI 线程、泵线程、GC），**非渲染线程**。若 UI 线程空闲，CPU 偏低；若 GC 触发，CPU 偏高。**无法证明渲染回调 ≤5%**。
2. 测量窗口仅 1 秒，**未排除启动瞬态**（WASAPI 初始化、RNNoise 状态创建）。
3. `loop/evidence/m5-live-report.txt:12` 声称"CPU 2.3% ≤ 5% PASS"，但**未给出采样次数、方差、峰值**。单次测量不可复现。
4. `Rnnoise/UnitTests.cs:120-135` 的 `TestCpu` 只测 `ProcessFrame` 单帧耗时，**未测 `DenoiseStage.Process` 的完整开销**（含 `Array.Copy`、缓冲管理）。

**结论 3：托盘切换数据竞争；`_ring` 丢帧策略未文档化；原生调用无异常保护；CPU 测量为全进程单次采样，不可信。**

---

## 4. M5-1 现场证据是否足以支撑结论

### 4.1 宽带噪声降噪 ≥10 dB：**证据不足，存在反例**

`loop/evidence/m5-live-metrics.json:22-45`：

```json
"segments": [
  {"name": "ambient", "on_dbfs": -144.0, "off_dbfs": -144.0, "attenuation_db": 