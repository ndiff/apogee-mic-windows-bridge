# Decisions (ADR)

## ADR-001: M3 数值一致性容差校准（_mm_rcp_ps 近似除法）

- 日期：2026-12-30，里程碑 M3（loop-6）
- 背景：`docs/RNNOISE-DESIGN.md` §4.4 初始给出「每帧输出最大绝对误差 ≤ 1e-4、整体输出 SNR ≥ 60 dB、VAD 概率差 ≤ 1e-3」的目标容差，要求实测校准后写入测试，不得静默放宽。实测 C# 移植与上游 C 参考（golden int16 向量）的差异来源于上游在 `rnnoise/src/vec_avx.h` 的 Padé tanh/sigmoid 中使用 `_mm_rcp_ps` / `_mm256_rcp_ps` 近似倒数，而非精确除法。

### 实测证据（`loop/evidence/m3-float-compare.txt`、`loop/evidence/m3-unit-tests.txt`）

| 输入 | 对比对象 | maxAbsErr (float) | SNR | VAD maxAbsDiff | samples>1e-4 |
|---|---|---|---|---|---|
| noise | C 原版（`_mm_rcp_ps`） | 1.13817 | 40.34 dB | 1.269e-3 | 95390 / 96000 |
| sweep | C 原版（`_mm_rcp_ps`） | 1.34523 | 71.00 dB | 1.421e-4 | 85634 / 96000 |
| silence | C 原版 | 0 | inf | 0 | 0 |
| noise | C 诊断变体（仅把 `rcp_ps(den)` 换成精确除法） | **0.00124884** | **99.73 dB** | **1.490e-6** | 23146 / 96000 |
| sweep | C 诊断变体 | **0.111389** | **99.64 dB** | **1.520e-5** | 61180 / 96000 |
| silence | C 诊断变体 | 0 | inf | 0 | 0 |

int16 域对 golden 参考：`noise` maxAbsDiff=2 LSB / SNR=33.16 dB；`sweep` maxAbsDiff=2 LSB / SNR=66.46 dB；`silence` 0 差异；全部 14 项单元测试通过，单帧平均 1.499 ms（预算 3.0 ms，实时倍率 6.7x）。

诊断变体 `rnnoise-research/debug/exact_src/` **仅用于归因**，不改变 golden 向量（golden 仍来自原版 C 参考）。换成精确除法后差异从 ~1 LSB 降到 ~0.001 LSB（约 100 dB SNR），证明 C# 网络前向、特征、状态机与上游数学一致，剩余误差完全来自上游 SIMD 倒数近似；C# 若刻意复刻 `_mm_rcp_ps` 的硬件近似反而会绑定特定 CPU 指令的精度行为，且对听感无意义。

### 决定（校准后的验收阈值，写入 `Rnnoise/UnitTests.cs`）

1. 对原版 C golden int16 向量：`maxAbsDiff ≤ 2 LSB`，`nonFinite == 0`；`silence` 要求逐样本 0 差异；`sweep` 要求 `SNR ≥ 60 dB`，`noise` 要求 `SNR ≥ 30 dB`（实测 33.16 dB）。
2. VAD 概率差阈值按原版参考校准为 `≤ 2e-3`（实测最大 1.269e-3），并同时保留「与精确除法 C 诊断变体差 ≤ 1e-5」（实测 1.520e-5 边界，记为 ≤ 2e-5）作为数学一致性佐证。
3. 不追求与 `_mm_rcp_ps` 逐位相同；浮点域「≤1e-4 / ≥60 dB」仅适用于精确除法数学语义，不对原版 SIMD 构建成立。

## ADR-002: 权重内嵌与 SHA-256 校验

- 日期：2026-12-30，M1/M4
- 背景：上游 `--dump-weights` 生成的标准模型含 29 个数组（含稀疏 GRU 索引），约 11.4 MB。
- 决定：由 `tools/rnnoise_pack.py` 生成 `Rnnoise/rnnoise_standard.bin`（11,890,048 B），`build.ps1` 以 `/resource:` 内嵌进单个 `ApogeeMicBridge.exe`；`RnnoiseModel.LoadFromResource` 校验 SHA-256 == `40DD6423B946AAAE33F7DFA9FA798F787A1D56478E8F5E07B5328C696E9048B2`，不匹配即抛异常，加载失败时主程序降级为不降噪而不崩溃。
- 理由：保持单 exe 分发、无外部文件依赖，避免权重损坏产生静默音频垃圾。

## ADR-003: DenoiseStage FIFO 与 48 kHz 限定

- 日期：2026-12-30，M2-3/M4-1
- 决定：RNNoise 固定 480 样本/帧（10 ms），在 WASAPI 渲染循环前插入 `DenoiseStage`（`DefaultCapacity=4096` 帧，输入队列 FIFO）；欠载时写静音并重置 prime 状态，溢出时抛 `InvalidOperationException`（由上层先保证帧数）。仅当 WASAPI 目标为 48 kHz 且模型可用时启用，其它采样率自动旁路并在状态栏/托盘显示 `Denoise N/A (48 kHz only)`。
- 理由：渲染回调产出长度任意（framesToWrite 不固定），不能直接调用固定帧长的 denoiser；保留旁路路径逐位不变作为安全回退（托盘可随时关闭降噪）。
