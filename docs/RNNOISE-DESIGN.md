# RNNoise 实时降噪接入设计（草案 v0.1）

- 日期：2026-12-30
- 状态：已实现并完成 M0–M7 验收（见 `ACCEPTANCE-REPORT.md`）；本节保留原始设计记录
- 依据：上游 [`rnnoise-research/rnnoise`](https://github.com/rnnoise-research/rnnoise)（源码、模型尺寸、性能实测、现有管线行号）
- 目标：在 `ApogeeMicBridge.exe` 内加入可开关的 RNNoise 实时降噪，保持**单 exe、零新增运行时依赖、仅用系统自带 csc 构建**，不改变 USB 采集与 VB-Cable 路由方式。

---

## 1. 结论摘要

1. **可行，推荐纯 C# 5 移植上游当前版本**（`xiph/rnnoise` @ `70f1d256acd4b34a572f999a05c87bf00b67730d`，BSD-3-Clause），使用标准模型的 int8 权重（推理权重约 3.38 MB），作为资源嵌入 exe。
2. **性能已实测**：标准模型每 10 ms 帧 2,877,312 次乘加。在本机用系统 `csc.exe` 编译的纯 C# 朴素实现，仅网络数学部分耗时 **1.44 ms/帧（单核 14.4%）**；加上 FFT、基频搜索、特征提取，估计整帧 **2–2.5 ms（单核 20–25%）**，在 10 ms 周期内可以完成。
3. **插入点选在 WASAPI 渲染线程**：在重采样到输出采样率（CABLE 为 48 kHz）之后、复制到各声道之前插入 `DenoiseStage`。USB 采集线程**一行不改**，原始 MiC（48 kHz）与 MiC 96k（96 kHz）都经现有重采样进入 48 kHz。
4. **代价**：RNNoise 固定 48 kHz / 480 样本帧，算法延迟 1 帧 = **+10 ms**；渲染线程每 10 ms 增加约 2 ms 计算。对语音通话、Discord/OBS/录音可接受；不适合零延迟直接监听。
5. **不采用原生 DLL**：本机没有 gcc/clang/cl，上游 autotools 也跑不起来；打包 `rnnoise.dll` 会破坏单 exe 特点并引入 DLL 加载/杀软风险。社区现有 C# 库（如 RNNoise.Net）都是原生库包装器。
6. **不采用旧版 v0.1.1**：其 `rnn_data.c` 仅 425 KB、最大 128 神经元、约 0.3 M MAC/帧，但模型和代码都已被上游淘汰，质量明显低于当前模型，仅作为兜底参考。
7. 输出采样率不是 48 kHz（例如用户把 CABLE Input 改成 44.1 kHz）时自动旁路；降噪开关默认开启，旁路路径保持与旧版逐位一致。

---

## 2. 上游结构 → 本项目结构对应

| 上游文件 | 职责 | 本项目落点 | 说明 |
|---|---|---|---|
| `include/rnnoise.h` | 公开 API：`rnnoise_create/init/process_frame/destroy` | `Rnnoise/RnnoiseDenoiser.cs` | C# 接口见 §4.1 |
| `src/denoise.c` | `DenoiseState`、高通、帧分析/特征、增益平滑与插值、帧合成 | `Rnnoise/RnnoiseFeatures.cs`、`Rnnoise/RnnoiseDenoiser.cs` | 最大的一块，逐函数移植 |
| `src/pitch.c` | 基频分析、基频增强滤波 | `Rnnoise/RnnoisePitch.cs` | 与 `pitch_buf[1728]` 配套 |
| `src/kiss_fft.c`、`src/_kiss_fft_guts.h` | 960 样本窗的 FFT/IFFT | `Rnnoise/RnnoiseFft.cs` | 只用到实数 FFT，可裁掉无关分支 |
| `src/rnn.c` | `compute_rnn`：conv1 → conv2 → 3×GRU → dense_out/vad_dense | `Rnnoise/RnnoiseRnn.cs` | 状态数组尺寸固定 |
| `src/nnet.c`、`src/nnet_arch.h`、`src/vec.h` | 通用层：conv1d、GRU、int8 量化矩阵乘、激活函数 | `Rnnoise/RnnoiseVec.cs`、`Rnnoise/RnnoiseRnn.cs` | 只保留标量路径；`vec_sigmoid` 用与 C 默认相同的多项式近似 |
| `src/rnnoise_tables.c` | DCT、窗函数、基频表等常量 | `Rnnoise/RnnoiseTables.cs` | 由脚本从 C 源自动生成 C# 数组 |
| `src/rnnoise_data.c/.h`（下载，不入库） | 默认模型权重（78 MB 文本） | `Rnnoise/rnnoise_standard.bin`（内嵌资源） | 由 `tools/rnnoise_pack.py` 转换 |
| `src/rnnoise_data_little.c/.h`（下载） | 小模型（30 MB 文本） | 可选 `Rnnoise/rnnoise_little.bin` | 第二阶段可选 |
| `src/write_weights.c`、`src/parse_lpcnet_weights.c` | 二进制 blob 写出/解析 | `tools/rnnoise_pack.py`、`Rnnoise/RnnoiseModel.cs` | blob 格式见 §4.2 |
| `src/dump_features.c` | 输出特征用于调试 | 不移植；参考构建时用于逐帧对比 | 仅验证用 |
| `autogen.sh`/`configure.ac`/`Makefile.am` | autotools 构建 | 现有 `build.ps1` | 增加源文件和 `/resource:` |
| v0.1.1 `src/rnn_data.c` | 旧模型 | 不使用 | 仅对比 |

---

## 3. 现有音频管线与插入点

### 3.1 现状（`ApogeeMicBridge.cs`，1536 行）

```
USB 采集线程 (Priority=Highest)                                      ApogeeMicBridge.cs
  WinUSB 等时传输 → 24-in-32 解码 → [仅 96k 源] 7 抽头 FIR
  → ×增益 → 0.9 软限幅 → 峰值表 → _ring.Push(outS)                    :918
  （_ring 保存麦克风原生采样率的单声道 float；FloatRingBuffer 在 :298）

WASAPI 渲染线程 (Priority=Highest)
  WaitForSingleObject(hEvent) → GetCurrentPadding → framesToWrite
  → baseRatio = _micSampleRate / outRate                              :1094
  → TARGET_FILL = 0.025 * _micSampleRate（25 ms）                     :1097
  → 欠载/预充检查 → PI 漂移控制 adjust∈[0.995,1.005]、step=baseRatio*adjust  :1153-1158
  → 逐样本线性插值（_ring.Peek(i0/i0+1)，phase += step，_ring.Consume）:1174-1192
  → 复制到 outCh 个声道 → Marshal.Copy → ReleaseBuffer
  （float32 与 PCM16 两条分支各自重复了一遍插值循环）
```

关键事实：

- CABLE Input 的混音格式由 `GetMixFormat` 决定，本机实测 48 kHz / 2 声道 / float32；`outRate` 可能是其他值，必须运行时判断。
- 重采样出口是**输出采样率**的单声道流；对 CABLE 48 kHz 而言正好是 RNNoise 需要的 48 kHz。
- 采集线程和渲染线程都是 `Highest` 优先级；渲染线程每 10 ms 量级被唤醒一次，单次 `framesToWrite` 通常是 480 或 960，但不保证是 480 的整数倍。

### 3.2 候选插入点对比

| 方案 | 位置 | 优点 | 缺点 | 结论 |
|---|---|---|---|---|
| **A** | 渲染线程：重采样到 outRate 后、声道复制前 | USB 路径零改动；48k/96k 两种 MiC 统一处理；RNNoise 状态只归渲染线程所有；旁路容易保持原路径 | 渲染线程 +约 2 ms/10 ms；需加帧累加器与输出 FIFO；+10 ms | **采用** |
| B | 采集线程：推入 `_ring` 前 | 无需改渲染循环；48k 时直接 480 样本一帧 | 96k 需在采集线程先抽取；把较重计算放进最高优先级 USB 线程，可能挤占等时传输；采样率变化要重建状态 | 不采用 |
| C | 新增 DSP 线程，两级环形缓冲 | 与采集/渲染解耦，可多核 | 第三个线程 + 第二个 ring + 同步，延迟再多一级；2 ms/帧的计算量不值得 | 不采用 |

### 3.3 方案 A 的目标数据流

```
... → 线性插值（48 kHz 单声道）→ 480 样本帧累加 → RNNoise.ProcessFrame
    → 输出 FIFO → 取 framesToWrite 个样本 → 复制声道 / PCM16 转换 → WASAPI
```

仅当 `_denoiseEnabled && outRate == 48000 && _micActive` 时走降噪分支；否则走原有代码路径（保持逐位一致）。

---

## 4. 详细设计

### 4.1 类与接口（C# 5 语法，`Rnnoise/` 目录）

```csharp
// 不可变权重集合；加载时校验 SHA-256，失败抛异常由上层降级为旁路
sealed class RnnoiseModel : IDisposable
{
    public const int FrameSize = 480;
    public const int SampleRate = 48000;
    public static RnnoiseModel LoadFromResource(string resourceName);
    public static RnnoiseModel LoadFromFile(string path);          // 测试/调试用
    public string ModelName { get; }                               // "standard" / "little"
}

// 单个降噪状态机；只在渲染线程使用，非线程安全
sealed class RnnoiseDenoiser : IDisposable
{
    public RnnoiseDenoiser(RnnoiseModel model);
    public void Reset();                                            // 清零全部状态（等价 rnnoise_init）
    // input/output 长度必须为 480；返回 VAD 概率 [0,1]
    public float ProcessFrame(float[] input, float[] output);
}

// 渲染线程内的流式适配器：帧累加 + 输出 FIFO + 旁路切换
sealed class DenoiseStage : IDisposable
{
    public const int FrameSize = 480;
    public int Available { get; }                                   // FIFO 中可读样本数
    public void Reset();                                            // 清 FIFO、输入计数、调用 denoiser.Reset()
    public float[] InputFrame { get; }                              // 预分配 480，供调用方逐样本写入
    public void ProcessFrame();                                     // 调 denoiser，把 480 个输出压入 FIFO
    public void Read(float[] dest, int destOffset, int count);      // 从 FIFO 取样本（调用前保证 Available>=count）
}
```

- `RnnoiseModel` 解析内嵌 blob，把各层权重转成 `sbyte[]`/`int[]`/`float[]`，构造后只读，可被多个状态共享（本项目只有一个）。
- `RnnoiseDenoiser` 持有：`analysisMem[480]`、`synthesisMem[480]`、`pitchBuf[1728]`、`pitchEnhBuf[1728]`、`memHpX[2]`、`lastGain`、`lastPeriod`、`lastG[32]`、`delayedX[481]`、`delayedP[481]`、`delayedEx/Ep/Exp[32]`、GRU 状态 `gru1/2/3State[384]`、conv1/conv2 状态等，与 C 的 `DenoiseState` 一一对应。
- `DenoiseStage` 的 FIFO 容量取 `2048`（> 最大 `bufFrames` + 一帧），全部在进入渲染循环前分配。

### 4.2 权重：压缩、内嵌、加载

- **不用**把 `rnnoise_data.c`（78 MB 文本）编进 C#。开发期用 `tools/rnnoise_pack.py` 解析 `src/rnnoise_data.c` / `rnnoise_data_little.c`，按上游 `write_weights.c` 的 `DNNw` 格式输出二进制：
  - 每个数组一个 64 字节头：`"DNNw"`、`int version=0`、`int type`（0 float / 1 int / 3 int8）、`int size`、`int block_size`、`char name[44]`；随后 `size` 字节数据，再补零到 `block_size` 的整数倍（64 字节对齐）。
  - 只打包默认编译实际用到的数组：标准模型 ≈ **3,541,508 B**；little ≈ **1,550,852 B**。转换脚本同时输出每个数组的 `name/type/size/sha256` 清单，并与 `rnnoise_data.h` 中声明的尺寸交叉校验。
  - 生成的 `.bin` 提交进仓库（约 3.4 MB），普通构建不需要 Python；`rnnoise_pack.py` 只在升级模型时运行。
- **内嵌**：`build.ps1` 增加 `/resource:Rnnoise\rnnoise_standard.bin,rnnoise_standard.bin`；运行时 `Assembly.GetManifestResourceStream` 读出，校验整体 SHA-256 后解析。模型加载失败 → 记录日志、降噪不可用、桥仍以旁路运行，不影响原有功能。
- **默认模型**：standard（质量优先）。little 模型作为第二阶段可选项（可再内嵌 1.5 MB，或同一开关下做"低 CPU 模式"）。M1 先把 standard 跑通。
- **许可证**：`Rnnoise/LICENSE-rnnoise.txt` 放上游 BSD-3-Clause 文本，`NOTICE.md` 增加归属说明，记录固定提交与模型版本哈希。

### 4.3 渲染循环改造（伪代码，保留旁路原样）

```csharp
// 进入循环前（outRate 确定后）：
bool denoiseSupported = (outRate == 48000);
DenoiseStage stage = denoiseSupported && _denoiseModel != null
                   ? new DenoiseStage(_denoiseModel) : null;
float[] mono = new float[bufFrames];           // 预分配，无每帧 GC
bool lastDenoise = false;
...
// 每个 WASAPI 事件内，在 avail/欠载检查之前：
bool denoiseNow = _denoiseEnabled && stage != null && denoiseSupported;
if (denoiseNow != lastDenoise) { stage.Reset(); lastDenoise = denoiseNow; }   // 切换时复位

if (!denoiseNow)
{
    // ── 原有代码路径，逐字保留（float32 与 PCM16 两个分支）──
}
else
{
    int toGenerate = (int)framesToWrite - stage.Available;
    int chunks = toGenerate > 0 ? (toGenerate + 479) / 480 : 0;
    int needed = (int)Math.Ceiling(chunks * 480 * step) + 2;
    if (avail < needed)
    {
        // 与现有欠载处理一致：输出静音、重新预充、复位降噪
        renderClient.ReleaseBuffer(framesToWrite, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);
        primed = false; phase = 0.0; stage.Reset();
        continue;
    }
    for (int c = 0; c < chunks; c++)
    {
        float[] fin = stage.InputFrame;
        for (int n = 0; n < 480; n++)
        {
            int i0 = (int)phase;
            double frac = phase - i0;
            float s0 = _ring.Peek(i0), s1 = _ring.Peek(i0 + 1);
            fin[n] = (float)(s0 + (s1 - s0) * frac);
            phase += step;
            int adv = (int)phase;
            if (adv > 0) { phase -= adv; _ring.Consume(adv); }
        }
        stage.ProcessFrame();                   // → FIFO 增加 480 个降噪样本
    }
    stage.Read(mono, 0, (int)framesToWrite);
    // 把 mono 复制到 outCh 个声道（float32）或量化到 PCM16，Marshal.Copy 写入 pData
}
```

要点：

- **旁路分支不改一行**：当 `_denoiseEnabled == false` 或 `outRate != 48000` 时执行原代码，输出与旧版逐位一致（M4 用录音对比验证）。
- **任意 `framesToWrite`**：FIFO 吸收非 480 整数倍的请求；每次多生成的不足一帧部分留在 FIFO 给下一轮。
- **欠载与预充**：`!primed && avail < TARGET_FILL` 的初始等待发生在生成之前；进入降噪分支后若输入样本不够一个完整 chunk，走静音 + `primed=false` + `stage.Reset()`。降噪开启时首帧输出的是 `delayed_X`（初始为 0），所以启动后前 10 ms 是静音，这是算法延迟而非丢帧。
- **状态复位点**：麦克风未激活、欠载、`avail > 14400` 的 wild-drift 回拉（:1145–1150）、WASAPI 设备重开（外层循环重建）、开关切换、模型重载。复位统一调用 `stage.Reset()`。
- **线程安全**：`_denoiseEnabled` 用 `volatile bool`；菜单线程只写标志，渲染线程检测变化并复位；模型只读；降噪状态只被渲染线程访问，音频路径无锁。
- **零分配**：`mono`、`InputFrame`、FIFO、输出缓冲全部预分配；渲染循环内不 `new`、不用 LINQ、不装箱。

### 4.4 数值一致性

目标不是与 C 参考逐位相同（SIMD/FMA/求和顺序会造成微小差异），而是**在容差内一致**：

- int8 量化严格按上游：`q = floor(0.5 + 127 * x)` 并截断到 int8 范围；每输出行的 `scale` 与 `subias/bias` 按 `nnet_arch.h` 的顺序施加；GRU 门顺序 z、r、h 及 `state = z*state + (1-z)*h` 与 C 一致。
- 激活函数：C 默认（未定义 `HIGH_ACCURACY`）的 `vec_sigmoid` 是多项式近似，`vec_tanh` 也有特定实现；C# 必须移植同一近似，而不是直接换 `Math.Exp`，否则输出会有可测偏差。
- `denoise.c` 中的高通系数、窗函数、`E < 0.04` 静音捷径、`g[i] = max(g[i], 0.6 * lastg[i])`、频带增益插值到 481 点、帧合成 overlap-add 全部逐行对照移植。
- 验收容差（M3 按实测校准后写入测试）：每帧输出最大绝对误差 ≤ 1e-4、整体输出 SNR ≥ 60 dB（相对 C 参考）、VAD 概率差 ≤ 1e-3。若实测表明浮点顺序差异更大，须在 `DECISIONS.md` 记录实际数值与理由，不能静默放宽。

### 4.5 实时性、延迟与资源预算

| 项目 | 数值/预算 |
|---|---|
| 每帧计算（网络，实测） | 1.44 ms（朴素 `sbyte[]`）；`int[]` 1.36 ms；4 路展开 1.25 ms |
| 每帧计算（含 FFT/基频/特征，估计） | 2–2.5 ms；目标 M4 实测 < 3 ms/帧 |
| 单核占用（估计） | 20–25%（1× 实时，100 帧/秒） |
| 算法延迟 | 1 帧 = 480 样本 = 10 ms |
| 现有缓冲 | ring 目标 25 ms + WASAPI 缓冲；加降噪后总延迟约 45–60 ms（以实测为准） |
| 内存 | 标准权重 3.4 MB + 状态/缓冲 < 100 KB；exe 由 110 KB 增至约 3.7 MB |
| GC | 音频路径零分配；模型加载只在启动/切换时发生 |
| CPU 余量不足时 | 切 little 模型（GRU 计算降为 1/3）或关闭降噪开关；后续可考虑 SIMD 化，但不作为首版目标 |

说明：现有采集线程增益（0/+6/+12 dB）与软限幅发生在降噪之前，RNNoise 看到的是限幅后的信号。首版保持该顺序不变；若实测 +12 dB 下失真影响降噪效果，再单独评估"降噪后再施加数字增益"的改动（会改变峰值表含义，不放进首版）。

### 4.6 界面与交互

现有 UI 是托盘菜单（`TrayAppContext`，:1265 起），没有主窗口。新增：

- 菜单项 `AI Noise Suppression (RNNoise)`，可勾选，放在 `Digital Gain` 之后；默认勾选。
- 当 `outRate != 48000` 或模型加载失败时该项置灰/不勾选，状态文字说明原因。
- 状态行（`_miStatus` / 托盘提示）追加 `| Denoise ON` 或 `| Denoise OFF`；`--selftest` 的每行输出也打印降噪状态。
- 切换时写现有日志（`_log`）：`Denoise enabled (standard model)` / `Denoise disabled`。
- 首版不做持久化（每次启动默认开启）；后续可选写入 `HKCU\Software\ApogeeMicBridge\DenoiseEnabled`。
- 可选（第二阶段）：托盘菜单子项切换 `Standard` / `Little (low CPU)`；VAD 指示暂不加入 UI。

### 4.7 目录与构建改动

```
apogee-mic-windows-bridge/
├─ ApogeeMicBridge.cs                 # 少量改动：字段、菜单项、渲染分支、状态输出
├─ Rnnoise/
│  ├─ RnnoiseModel.cs                 # DNNw 解析、资源加载、SHA-256 校验
│  ├─ RnnoiseDenoiser.cs              # DenoiseState 移植（denoise.c）
│  ├─ RnnoiseFeatures.cs              # 特征、增益平滑、帧合成（可与上合并）
│  ├─ RnnoisePitch.cs                 # pitch.c
│  ├─ RnnoiseFft.cs                   # kiss_fft 实数 FFT
│  ├─ RnnoiseRnn.cs                   # conv1/conv2/GRU/dense（rnn.c + nnet.c 标量路径）
│  ├─ RnnoiseVec.cs                   # 量化、点积、激活近似
│  ├─ RnnoiseTables.cs                # 由 rnnoise_tables.c 生成的常量表
│  ├─ DenoiseStage.cs                 # 帧累加 + FIFO 适配
│  ├─ rnnoise_standard.bin            # 生成的权重 blob（提交）
│  └─ LICENSE-rnnoise.txt
├─ tools/
│  ├─ rnnoise_pack.py                 # 开发期转换工具（不参与普通构建）
│  └─ RnnoiseTests.cs                 # 离线测试/基准 exe（csc 编译）
├─ build.ps1                          # 增加 Rnnoise/*.cs、/resource、/IncludeTests
└─ docs/
   ├─ RNNOISE-DESIGN.md               # 本文件
   └─ SELF-DEV-LOOP.md                # 自我开发循环
```

`build.ps1` 仍只调用 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`；新增 `/resource:` 与 `Rnnoise\*.cs`，不引入 NuGet 或新运行时。

---

## 5. 里程碑与验收门

| 里程碑 | 交付物 | 退出标准（可自动验证） |
|---|---|---|
| **M0 工具链与参考输出** | C 参考构建 `rnnoise_demo.exe`、`weights_blob.bin`；黄金测试向量（48 kHz 16-bit 单声道 raw PCM：含噪语音、纯噪声、静音、扫频/纯音，各 2–5 s）及其输出、SHA-256 清单 | 参考 exe 能运行并产出输出；向量与哈希提交到 `tests/` 或 `Rnnoise/testdata/`；若本机无法获得编译器，记录阻塞并尝试 `pip install ziglang` 的 `zig cc` 或 MSYS2（见 §6） |
| **M1 权重转换与加载** | `tools/rnnoise_pack.py`、`Rnnoise/rnnoise_standard.bin`、`RnnoiseModel.cs` | blob 数组数量/尺寸与 `rnnoise_data.h` 全部吻合；C# 加载后各数组 SHA-256 与清单一致；加载耗时 < 200 ms；损坏文件能被拒绝 |
| **M2 DSP 与网络前向** | `RnnoiseFft/Pitch/Vec/Rnn/Features/Denoiser.cs`、`RnnoiseTests.cs` 单元测试 | FFT 与朴素 DFT 对比误差 < 1e-5；逐层输出与 C 调试输出（`dump_features`/临时调试打印）在容差内；无越界、无 NaN |
| **M3 端到端离线一致性** | 测试 exe 跑完所有黄金向量 | 输出对 C 参考满足 §4.4 容差；VAD 一致；静音捷径、首帧延迟、状态复位用例通过；单帧平均耗时 < 3 ms（本机） |
| **M4 桥接集成** | 修改后的 `ApogeeMicBridge.cs`、`DenoiseStage.cs`、菜单项、`build.ps1`、`--selftest` 输出 | 构建成功且 exe 仍为单文件；旁路模式录制的 CABLE 输出与旧版逐位一致；开启降噪时输出确实经过处理（对静音/噪声段可测）；切换开关、欠载复位、96k 与 48k 两条路径、非 48 kHz 输出旁路均通过；`--selftest 30` 无新增错误包；CPU 占用有实测记录 |
| **M5 现场验收** | 录制对比（降噪关/开）与指标报告 | 环境噪声段底噪下降 ≥ 10 dB（以实测为准）；语音段 VAD 正常触发；无爆音/断流；`GoodPkts` 持续增长、`ErrPkts` 不增加；状态行与开关正确；托盘图标/退出正常 |
| **M6 文档与收尾** | README、TECHNICAL、CHANGELOG、NOTICE、版本号、最终审查报告 | 文档与实现一致；许可证与上游归属完整；git 工作区干净；最终审查 PASS |

---

## 6. 风险与应对

| 风险 | 影响 | 应对 |
|---|---|---|
| 逐行移植出现数值偏差 | 降噪无效或音质异常 | M0 先准备 C 参考二进制做黄金对比；M2 分层对比、M3 端到端对比；容差按实测校准并记录 |
| 本机无 C 编译器，无法生成参考 | 缺少独立 oracle | 优先 `python -m pip install ziglang` 用 `zig cc` 编译上游（需代理，校验包哈希）；其次 MSYS2/w64devkit；最坏情况在 CI 或另一台机器生成向量后提交；**不得用自己验证自己代替 oracle** |
| 渲染线程 CPU 偏高 | 低端机掉帧/爆音 | 实测为准；提供 little 模型与开关；热点循环用 `int[]`/4 路展开；避免每帧分配；必要时再做 SIMD |
| 96 kHz 重采样链质量 | 降噪前已有混叠或失真 | 首版沿用现有 7 抽头 FIR + 线性插值；用 96k 变体实测；如不达标单独立项改多相滤波，不混入本改动 |
| WASAPI 缓冲帧数非 480 整数倍 | 卡顿/错位 | FIFO 适配任意 `framesToWrite`；单元测试覆盖 240/480/960 与随机值 |
| 旁路路径回归 | 破坏现有可用功能 | 旁路代码路径不动；M4 录制对比逐位一致；所有测试同时跑旁路用例 |
| 增益/限幅在降噪前 | 高增益时失真影响降噪 | 首版保持顺序；M5 专门测 0/+6/+12 dB；必要时另开变更调整顺序 |
| 模型/代码许可证 | 合规问题 | 保留 BSD-3-Clause 文本与归属；固定上游提交与模型哈希；不引入来源不明的预编译 DLL |

---

## 7. 明确不做（首版范围外）

- 回声消除、自动增益控制、去混响、多声道处理。
- 训练或微调模型；支持除 standard/little 以外的模型。
- 修改 WinUSB 绑定、设备固件/描述符、VB-Cable 安装或系统音频设置。
- 输出采样率非 48 kHz 时的降噪（自动旁路）。
- 主窗口 UI、VAD 可视化、设置持久化（列为可选后续项）。
- 任何需要管理员权限或重启的改动。

---

## 8. 实施入口

按 `docs/SELF-DEV-LOOP.md` 启动自主开发循环：从 **M0** 开始，每个里程碑拆成 1–3 个可独立验证的任务，全部通过门禁后再进入下一里程碑。
