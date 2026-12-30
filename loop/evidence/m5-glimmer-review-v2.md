# 审查结论：**FAIL**

不是“代码完全不可用”，而是任务书中的四项强声明均未被现有证据/代码证明：

1. 切换旁路“零改动、无残留延迟/旧帧污染”——**不成立**；
2. 标度/饱和/溢出安全——**不成立**；
3. 实时回调不阻塞/不抛异常、CPU ≤5%——**不成立**；
4. M5-1 证据足以支撑“≥10 dB、无爆音/断流、语音 VAD 正常”——**不成立**。

以下每条均引用所给原文行号。

---

## 1. 降噪 ON/OFF 切换、首帧延迟、Reset 完整性

### 1.1 切换时确实清 FIFO 与 denoiser 状态，但不等于“无延迟、无污染”

渲染线程在开关变化时：

```csharp
// ApogeeMicBridge.cs:1198-1204
bool denoiseNow = _denoiseEnabled && stage != null;
if (denoiseNow != lastDenoise)
{
    stage.Reset();
    lastDenoise = denoiseNow;
}
```

`DenoiseStage.Reset()`：

```csharp
// Rnnoise/DenoiseStage.cs:47-53
_head = 0;
_count = 0;
_denoiser.Reset();
LastVad = 0f;
```

`RnnoiseDenoiser.Reset()` 清了 `_analysisMem/_synthesisMem/_pitchBuf/_memHpX/_delayed* /_lastg/_rnn`：

```csharp
// Rnnoise/Denoise.cs:71-86
Array.Clear(_analysisMem, 0, _analysisMem.Length);
Array.Clear(_synthesisMem, 0, _synthesisMem.Length);
...
_rnn.Reset();
```

**问题：**

- **首帧 480 样本零填充 = 10 ms 强制静音。** `Denoise.cs:9-10` 明确写明 `output lags input by one frame`；单元测试证据也确认：

  ```text
  // loop/evidence/m3-unit-tests.txt:11
  first-frame latency | frame 0 output all zero=True (VAD=0.820)
  ```

  480 / 48000 = **10 ms**。每次 OFF→ON、欠载、重 prime、ring 漂移都会触发 `stage.Reset()`（`ApogeeMicBridge.cs:1167,1188,1218,1202`），因此每次都会重新吃一帧零输出。不是“无残留延迟”。
- **ON→OFF 时 `phase/integral` 不复位。** 切换分支 `1199-1204` 只 `stage.Reset()`，未像欠载分支那样 `phase=0.0; integral=0.0`（对比 `1216-1218`、`1279-1280`）。旁路继续从旧相位读 `_ring`，存在最多 1 样本相位残留与 PI 积分残留；严格说不是“零改动”。
- **OFF→ON 时 `_ring` 中已积压的旧样本会被当作新帧输入。** 切换不 `Consume`/`Clear` `_ring`，只清 denoiser。`neededD` 检查（`1211-1212`）只保证数量，不保证时效性。现场若切换时 ring 已有数百 ms 积压，降噪输出会先吐旧音频。
- **`DenoiseStage.Reset()` 未清 `_inputFrame`。** `DenoiseStage.cs:47-53` 未 `Array.Clear(_inputFrame)`。当前渲染循环在 `1224-1240` 每次 `ProcessFrame()` 前确实写满 480 点，所以**当前路径**不污染；但这是隐含契约，`BridgePolicyTest.cs:63-64` 直接连调两次 `ProcessFrame()` 未写 `InputFrame`，测试本身依赖未清零的旧输入。任何未来调用者复用 `Reset()` 后直接 `ProcessFrame()` 都会读脏帧。
- **`RnnoiseDenoiser.Reset()` 未清工作缓冲。** `Denoise.cs:46` 注释称“contents are always overwritten per frame”，但所给原文未展示 `ProcessFrame` 全貌，无法独立证明所有 `_X/_P/_fftIn/_pitchLocal` 等在首帧前全部覆写。审查上只能记为**未证**，不能记为“清除全部状态”。

### 1.2 “旁路零改动”证明只是字符串相等，不是行为证明

```python
# tools/check_bypass.py:15-26
lines = [line.strip() for line in text[a:b].splitlines()]
return [line for line in lines if line and line not in ("{", "}")]
...
same = old == new
```

证据：

```text
# loop/evidence/m4-bypass-proof.txt:1
pre-M4 bypass statements=45 current bypass statements=45 identical=True (ignoring else-wrapper braces)
```

**缺陷：** 它只比较 `ApogeeMicBridge.cs:1274` 到 `1341` 之间的文本，忽略空白/大括号；不验证：

- `phase/integral` 在进入旁路前是否被降噪分支污染（见 1.1）；
- `_ring` 消费位置是否与纯旁路相同；
- `denoiseNow` 判定是否在非 48 kHz 时误入降噪分支（见第 5 节）；
- 运行时 `float`/`int16` 输出是否逐样本相同。

因此只能说“文本未改”，不能说“旁路零改动”。

---

## 2. 标度 / 饱和 / 溢出 / 除零 / 索引风险

### 2.1 int16 往返不对称：`-32768` 被钳成 `-32767`

输入：

```csharp
// ApogeeMicBridge.cs:895-897
int v = pktBytes[o] | (pktBytes[o + 1] << 8);
if ((v & 0x8000) != 0) v |= unchecked((int)0xFFFF0000);
sample = v * (1.0f / 32768.0f);
```

`-32768 * 1/32768 = -1.0f`，`+32767 * 1/32768 ≈ 0.99997`。降噪输出：

```csharp
// ApogeeMicBridge.cs:1260
short s16 = (short)Math.Max(-32767, Math.Min(32767, (int)Math.Round(mono[f])));
```

`-32768` 被钳到 `-32767`，**1 LSB 不对称丢失**。旁路 int16 路径用 `32767.0f`（`1319`），降噪路径用 `32768.0f` 往返（`1232` + `1260`），两条路径标度不一致。float32 路径 `1250` 用 `1.0f/32768.0f`，与输入 `897` 对称，但与 int16 输出不一致。

### 2.2 24-in-32 两条路径标度正确，但边界仍不对称

LSB 对齐：

```csharp
// ApogeeMicBridge.cs:907-909
sample = v * (1.0f / 8388608.0f); // 2^23
```

MSB 对齐：

```csharp
// ApogeeMicBridge.cs:917-918
int v = (pktBytes[o + 1] << 8) | (pktBytes[o + 2] << 16) | (pktBytes[o + 3] << 24);
sample = v * (1.0f / 2147483648.0f); // 2^31
```

注释 `914-916` 解释正确：左移 8 位后除以 `2^31` 等价于未移位除以 `2^23`。`-8388608 → -1.0f`，`+8388607 → <1.0f`。**但同样存在 `-1.0` 边界**，经降噪 `*32768.0f`（`1232`）后为 `-32768.0f`，再经 `1260` 钳成 `-32767`。

### 2.3 增益 + 限幅后仍可把降噪输入推到 `>32767`

USB 侧：

```csharp
// ApogeeMicBridge.cs:933-936
outS *= gain;
if (outS > 0.90f) outS = 0.90f + 0.10f * (float)Math.Tanh((outS - 0.90f) * 10.0f);
else if (outS < -0.90f) outS = -0.90f + 0.10f * (float)Math.Tanh((outS + 0.90f) * 10.0f);
```

`tanh` 渐近线使 `outS` 严格 `<1.0`，所以 `_ring` 理论上 `[-1,1)`。但：

- `GainDb` setter 无钳位：

  ```csharp
  // ApogeeMicBridge.cs:421-425
  set { _gainLinear = (float)Math.Pow(10.0, value / 20.0); }
  ```

  托盘只提供 0/+6/+12 dB（`1420-1422`），但 API 可被任意调用；`+12 dB` 时 `gain≈3.98`，限幅器把一切压到 `≈1.0`，**动态范围被 tanh 严重压缩**，降噪器看到的是已失真的信号。
- 降噪输入 `fin[n] = ... * 32768.0f`（`1232`）**无钳位**。若 `_ring` 出现 `>1.0`（例如未来改动、NaN 传播、anti-alias LPF `925-926` 系数和未在原文中给出），RNNoise 会收到超出 int16 标度的输入，行为未定义。
- float32 输出 `1250` **无钳位**：`mono[f] * (1.0f/32768.0f)` 若 `mono[f] > 32768` 则输出 `>1.0f`，WASAPI float 通道会削顶。int16 路径有钳位（`1260`），float 路径没有——**不对称**。

### 2.4 索引 / 越界风险

- `1228-1229` 与 `1292-1293,1316-1317` 均读 `_ring.Peek(i0)` 与 `_ring.Peek(i0+1)`。降噪分支用 `neededD = Ceiling(chunks*480*step)+2`（`1211`）留了 `+2`，旁路用 `+2`（`1274`）。**但 `FloatRingBuffer.Peek/Consume/Push` 的实现未在所给原文中出现**，无法证明 `Peek(available)`（即 `i0+1 == Available` 时）是返回 0 还是抛异常/读脏数据。审查结论：**未证**。
- `stage.Read(mono, 0, (int)framesToWrite)`（`1244`）依赖 `chunks` 计算保证 `Available >= framesToWrite`。若 `step` 漂移或 `toGenerate` 计算有 off-by-one，`Read` 会抛 `ArgumentOutOfRangeException`（`DenoiseStage.cs:74`），且**无 try/catch**（见第 3 节）。
- `ProcessFrame()` 在 `_count + 480 > _fifo.Length` 时抛 `InvalidOperationException`（`DenoiseStage.cs:58-59`）。`DefaultCapacity=4096`（`15`），若 `framesToWrite > 4096`（大 WASAPI buffer），单轮 `chunks` 循环可能在 `Read` 前就溢出。原文未给出 `bufFrames` 上限，**无法排除**。

---

## 3. 实时回调阻塞 / 异常 / CPU

### 3.1 渲染线程可抛未捕获异常而死

`WasapiRenderLoop` 所给片段 `1138-1342` **没有任何 try/catch**。以下调用均可抛：

- `DenoiseStage.ProcessFrame()` → `InvalidOperationException`（`DenoiseStage.cs:58-59`）；
- `DenoiseStage.Read()` → `ArgumentOutOfRangeException`（`DenoiseStage.cs:74`）；
- `_ring.Peek/Consume`（实现未给）；
- `Marshal.Copy`（`1253,1263,1307,1332`）若 `outFloats/outPcm16` 长度不足 `framesToWrite*outCh`。

线程一死，WASAPI buffer 不再填充，表现为断流。`_log` 在渲染线程被调用（`1148,1159`），而 `Log()` 是同步 `File.AppendAllText`（`1463-1471`），**磁盘 I/O 在实时线程上**，可阻塞回调。

### 3.2 托盘 UI 同步 I/O

```csharp
// ApogeeMicBridge.cs:1463-1471
private void Log(string msg)
{
    try
    {
        string line = DateTime.Now.ToString(...) + "  " + msg;
        File.AppendAllText(_logPath, line + Environment.NewLine);
    }
    catch { }
}
```

`OnToggleDenoise`（`1482-1488`）、`SetGain`（`1473-1480`）在 UI 线程同步写文件；`_uiTimer` 每 250 ms 触发（`1458-1460`），若 `OnUiTick` 也调用 `Log`（原文未给），UI 线程会被磁盘阻塞。`Process.Start("notepad.exe", ...)`（`1431`）虽有 try/catch，但仍在 UI 线程。

### 3.3 `_ring` 溢出/欠载行为未证

`FloatRingBuffer` 实现未在所给原文中出现。`_ring.Push(outS)`（`947`）在 USB 线程、`_ring.Available/Peek/Consume` 在渲染线程并发访问，**线程安全、满时丢弃还是覆盖、空时 Peek 返回值均未证**。`Start()` 只 `_ring.Clear()`（`447`），未复位 `_denoiseFrames`（`387`）。

### 3.4 CPU：实测 15%，不是 ≤5%

```text
# loop/evidence/m3-unit-tests.txt:37
performance | avg 1.521 ms/frame over 200 frames (budget 3.0 ms, realtime factor 6.6x)
```

一帧 480 样本 @48 kHz = **10 ms**。`1.521 / 10 = 15.2%` 单核占用。`DECISIONS.md:19` 也写 `1.499 ms（预算 3.0 ms，实时倍率 6.7x）`。**6.7x 实时倍率 ≠ ≤5% CPU**；≤5% 需要 ≤0.5 ms/帧。现有证据直接反驳 ≤5% 声明。且该数字是离线单线程平均，未含 WASAPI/USB 线程、GC、PI 控制开销。

---

## 4. M5-1 现场证据不足

### 4.1 宽带噪声 ≥10 dB：数值上成立，但样本不可复现

```text
# loop/evidence/m5-live-report.txt:4
noise_reduction_db (4-11 s) = 33.50 dB
# loop/evidence/m5-live-metrics.json:64
"noise_reduction_db": 33.5
```

`DECISIONS.md:52` 称 `-28.08 → -61.58 dBFS`。**但**：

- `run_live_compare.ps1:39-56` 用 `Wait-And-Log` 先 `ReadToEnd()` 再 `WaitForExit()`（`27-36`），若子进程输出管道满会死锁；且 bridge `--selftest 22`（`44`）与录音时长未对齐，`rec` 先于 `player` 启动仅 250 ms（`48-51`），**对齐误差未量化**。
- `analyze_live.py:48-52` 的 dropout 定义只看 4–11 s 内 100 ms 窗 RMS `< -90 dBFS`，**不看 0–4 s 与 11–16 s**，且阈值 `-90` 极低，掩盖了 ON 段 1–3 s 的 `-144.0`（见 4.2）。

### 4.2 “无断流”被证据直接反驳

```text
# loop/evidence/m5-live-metrics.json:40
"dropouts_100ms": 2   // ON
# loop/evidence/m5-live-metrics.json:9
"dropouts_100ms": 0   // OFF
```

ON 有 **2 个 100 ms 断流**，OFF 有 0。`DECISIONS.md:52` 只写 `0 clipping, ErrPkts=0`，**未提 dropouts=2**。`clipped_samples=0`（`39`）只能证明无削顶，不能证明无断流。

### 4.3 “ambient 段”实为静音门控，不是降噪

```text
# loop/evidence/m5-live-metrics.json:47-48
-144.0, -144.0   // ON 第 2、3 秒
# loop/evidence/m5-live-metrics.json:41
"ambient_0_3": -81.38  // ON vs OFF -37.94
```

`-144.0` 是 `analyze_live.py:38,40` 的**空/零能量哨兵值**，不是真实 RMS。ON 在 1–3 s 输出全零，说明 RNNoise 静音捷径把环境声完全掐断，而非“降噪 43.44 dB”。`DECISIONS.md:52` 未披露此点。

### 4.4 tone 衰减 18.59 dB 是反例，不是“预期行为”

```text
# loop/evidence/m5-live-report.txt:5
tone_delta_db (12-14 s) = 18.59 dB (positive = ON attenuated tone)
```

`DECISIONS.md:52` 称“纯稳态单音被 attenuate 18.59 dB 属 RNNoise 对稳态音的预期行为（非语音）”。**但 M5-1 激励中没有语音段**（`run_live_compare.ps1` 只生成 `m5-stimulus.wav`，原文未给其内容；`analyze_live.py:5-6` 只分 ambient/noise/tone/tail）。因此：

- 无语音输入 → **无法证明语音不被误杀**；
- VAD 证据仅来自离线 golden：`DECISIONS.md:52` 引 `noise 0.820/0.942、静音 0.000`，但 `m3-unit-tests.txt:27-31` 的 VAD 测试只对比 C 参考差值，**未验证绝对阈值**（如语音 VAD >0.5 的比例）；
- tone 被压 18.59 dB 与 noise 被压 33.5 dB 的差距，恰恰说明 RNNoise 在区分“噪声 vs 稳态音”时不可靠，**不能外推到语音**。

---

## 5. 测试漏测 / 自欺

### Critical

1. **CPU ≤5% 无测试。** `m3-unit-tests.txt:37` 实测 15.2%，测试阈值是 3.0 ms（`37`），不是 0.5 ms。测试通过 ≠ 满足 ≤5%。
2. **实时标度往返无测试。** `BridgePolicyTest.cs` 只测属性与 FIFO 守卫（`32-74`），未测 `*32768.0f` / `*1/32768.0f` / `32767` 钳位往返，未测 `-32768` 边界。
3. **非 48 kHz `_ring` 行为无测试。** `BridgePolicyTest.cs:45-50` 只验证 `DenoiseActive` 属性为 false，未验证渲染循环在 44.1/96 kHz 时 `denoiseNow`（`1198`）确实为 false。`denoiseNow = _denoiseEnabled && stage != null` **不检查 `_targetSampleRate`**；若 `stage` 在非 48 kHz 时被创建，降噪会误入。`stage` 的创建条件未在所给原文中出现，**无法证伪**。
4. **切换污染无测试。** 无测试验证 ON→OFF 后 `phase/integral` 复位、OFF→ON 后首帧零填充、或 `_ring` 积压处理。

### Major

5. **`check_bypass.py` 是字符串自欺。** 见 1.2。应改为运行时 A/B 逐样本对比。
6. **`BridgePolicyTest.cs:53` 用反射把 `_denoiseModel` 置 null 后未恢复**，后续 `RnnoiseModel.LoadFromResource`（`58`）重新加载，但 `eng` 状态已污染；测试顺序依赖脆弱。
7. **`BridgePolicyTest.cs:63-64` 连调 `ProcessFrame()` 未写 `InputFrame`**，掩盖了 `Reset()` 未清 `_inputFrame` 的问题（见 1.1）。
8. **`analyze_live.py` 的 `-144.0` 哨兵未在报告中标注**，`m5-live-report.txt:6-7` 直接打印 `-144.0`，读者误以为是真实测量。
9. **`run_live_compare.ps1:27-36` 的 `ReadToEnd` + `WaitForExit` 顺序** 在子进程输出 > 管道缓冲时死锁；且 `bridgeCode` 等退出码只打印不校验（`55`），bridge 崩溃也不会让脚本失败。

### Minor

10. `DenoiseStage.cs:15` 注释 `DefaultCapacity = 4096; // > any realistic WASAPI bufFrames + one frame` 未给出 `bufFrames` 上限证明。
11. `ApogeeMicBridge.cs:410` `DenoiseActive` 检查 `_targetSampleRate == 48000`，但渲染循环 `1198` 不检查——**两处判定不一致**。
12. `m3-unit-tests.txt` 为 UTF-16 编码（行首乱码），`DECISIONS.md:19` 的 `1.499 ms` 与 `m3-unit-tests.txt:37` 的 `1.521 ms` 不一致，未说明哪次为准。

---

## 问题清单（按严重性）

### Critical

| # | 问题 | 证据 | 最小修复 |
|---|------|------|----------|
| C1 | CPU 15.2% ≠ ≤5% | `m3-unit-tests.txt:37` | 改声明为 ≤20%，或优化到 ≤0.5 ms/帧并加 CI 门禁 |
| C2 | 渲染线程无 try/catch，`ProcessFrame/Read` 抛异常即死 | `ApogeeMicBridge.cs:1138-1342` vs `DenoiseStage.cs:58-59,74` | 包裹降噪分支，异常时 `ReleaseBuffer(SILENT)` + `stage.Reset()` + 继续循环 |
| C3 | `denoiseNow` 不检查采样率，与 `DenoiseActive` 不一致 | `ApogeeMicBridge.cs:1198` vs `410` | 改为 `denoiseNow = _denoiseEnabled && stage != null && _targetSampleRate == 48000`，并补测试 |
| C4 | M5-1 ON 有 2 个断流，`DECISIONS.md` 未披露 | `m5-live-metrics.json:40` vs `DECISIONS.md:52` | 报告中如实标注 dropouts=2，重新采集或修复欠载策略 |
| C5 | 无语音激励，VAD 结论无现场支撑 | `analyze_live.py:5-6`、`run_live_compare.ps1:13` | 增加真实语音段，统计 ON 段语音 RMS 衰减与 VAD 分布 |

### Major

| # | 问题 | 证据 | 最小修复 |
|---|------|------|----------|
| M1 | 切换不复位 `phase/integral`，不处理 `_ring` 积压 | `ApogeeMicBridge.cs:1199-1204` | 切换时 `phase=0; integral=0;` 并记录/丢弃积压 |
| M2 | 首帧 480 零填充（10 ms）未在声明中披露 | `Denoise.cs:9-10`、`m3-unit-tests.txt:11` | 文档中明确“每次 Reset 后 10 ms 静音” |
| M3 | float32 输出无钳位，int16 有钳位，不对称 | `ApogeeMicBridge.cs:1250` vs `1260` | float 路径加 `Math.Max(-1f, Math.Min(1f, val))` |
| M4 | 降噪输入 `*32768.0f` 无钳位 | `ApogeeMicBridge.cs:1232` | 钳到 `[-32768f, 32767f]` |
| M5 | `Reset()` 未清 `_inputFrame` | `DenoiseStage.cs:47-53` | 加 `Array.Clear(_inputFrame, 0, FrameSize)` |
| M6 | `_ring` 线程安全/满/空行为未证 | `ApogeeMicBridge.cs:947,1163,1228` | 给出 `FloatRingBuffer` 实现与并发测试，或加锁/无锁证明 |
| M7 | `check_bypass.py` 仅字符串相等 | `tools/check_bypass.py:15-26` | 改为运行时 A/B 逐样本对比测试 |
| M8 | `analyze_live.py` `-144.0` 哨兵未标注 | `tools/analyze_live.py:38,40` | 报告中标记 `SILENCE` 而非数值 |

### Minor

| # | 问题 | 证据 | 最小修复 |
|---|------|------|----------|
| m1 | `GainDb` setter 无钳位 | `ApogeeMicBridge.cs:424` | 钳到 `[-60, +24]` dB |
| m2 | `Start()` 未复位 `_denoiseFrames` | `ApogeeMicBridge.cs:442-449` | 加 `Interlocked.Exchange(ref _denoiseFrames, 0)` |
| m3 | `Log()` 同步写文件在 UI/实时线程 | `ApogeeMicBridge.cs:1463-1471` | 改为后台队列异步写 |
| m4 | `run_live_compare.ps1` 不校验退出码 | `run_live_compare.ps1:55` | 任一非零即 `throw` |

---

## 最终判定

**FAIL。** 降噪核心算法与离线 golden 一致性（`DECISIONS.md:19`、`m3-unit-tests.txt:21-31`）与宽带噪声 33.5 dB 衰减（`m5-live-metrics.json:64`）是真实的，但“旁路零改动”“无残留延迟”“CPU ≤5%”“无断流”“语音 VAD 正常”五项声明均被所给原文反驳或未证。修复 C1–C5 后可重新评审为 CONDITIONAL。