# Final Report — Apogee MiC Windows Bridge + RNNoise 纯 C# 移植

- 日期：2026-12-30
- 仓库：`D:\WIN11文件\文档\deepseek-harness\default-workspace\apogee-mic-windows-bridge`（分支 `feat/rnnoise`）
- 硬件：初代 Apogee MiC `USB\VID_0C60&PID_000B&REV_0202`（48 kHz，24-in-32 MSB 对齐，EP 0x82，WinUSB + VB-CABLE）
- 参照：上游 [`rnnoise-research/rnnoise`](https://github.com/rnnoise-research/rnnoise)（BSD-3-Clause，许可见 `Rnnoise/LICENSE-rnnoise.txt`）
- 后续：本报告覆盖 M0–M6；**M7 整体验收与运行时缺陷修复见 [`ACCEPTANCE-REPORT.md`](ACCEPTANCE-REPORT.md)**，对应发布版本 v1.1.0。

## 1. 目标与结论

在不引入任何外部运行依赖、保持单个 `ApogeeMicBridge.exe` 与原有旁路路径逐位不变的前提下，把上游 C 版 RNNoise 降噪完整移植为纯 C#，接入实时渲染循环、提供托盘开关，并以黄金向量、旁路策略测试、现场声学 A/B 录音和独立审查验收。

**结论：全部里程碑 M0–M6 完成，交付可用；同时如实记录两项与初版理想目标的偏差（见 §5）。**

## 2. 交付物

| 文件 | 说明 |
|---|---|
| `ApogeeMicBridge.exe` | 单文件，内嵌 `rnnoise_standard.bin`（11,890,048 B，SHA-256 `40DD6423…E9048B2` 加载校验）；托盘新增 **AI Noise Suppression (RNNoise)**，状态显示 `Denoise ON/OFF/N/A`；`--selftest N [--no-denoise]` |
| `Rnnoise/*.cs` | 11 个纯 C# 文件：FFT、Pitch、Vec、Tables、Rnn、Features、Denoiser、DenoiseStage、RnnoiseModel、UnitTests |
| `build.ps1` | `/resource:rnnoise_standard.bin` 内嵌；`-IncludeTests` 构建 `Rnnoise/TestLoader.exe` |
| `README.md` / `docs/TECHNICAL.md` / `docs/RNNOISE-DESIGN.md` / `loop/DECISIONS.md` | 使用说明、DSP 架构、设计与 5 条 ADR（含容差校准、标度错配修复、CPU 测量修正） |
| `tools/` | `make_stimulus.py`、`analyze_live.py`、`run_live_compare.ps1`、`run_selftest.ps1`、`cpu_probe.py`、`BridgePolicyTest.cs`、`make_review_bundle.py`、`run_glimmer_review.py` |
| `loop/evidence/` | 黄金测试、策略测试、旁路逐位证明、10 s/30 s selftest、20 s 现场 OFF/ON WAV 与指标、CPU 探针、Glimmer 审查报告 |

## 3. 验收证据（全部实测）

### M0–M3 离线一致性（17/17 PASS，`loop/evidence/m3-unit-tests.txt`）
- FFT vs 朴素 DFT：`5.560e-9`（阈值 `1e-5`）；FFT round-trip `2.384e-7`。
- int16 域对 C golden：`noise` maxAbsDiff `2 LSB` / SNR `33.16 dB`，`sweep` `2 LSB` / `66.46 dB`，`silence` `0` 差异；`nonFinite=0`。容差校准依据见 ADR-001（上游 `vec_avx.h` 使用 `_mm_rcp_ps` Padé 近似；精确除法诊断变体验证网络/特征一致至 ~100 dB SNR）。
- VAD 对 C golden float32：`noise` `1.269e-3`、`sweep` `1.421e-4`、`silence` `0`（阈值 `2e-3`）。
- 静音捷径 10 帧全零、首帧 10 ms 延迟（VAD=0.820）、`Reset()` 确定性、DenoiseStage FIFO 分片与重置、损坏 blob 拒绝：全部通过。
- 性能：平均 `1.472 ms/帧`（预算 `3.0 ms`，实时倍率 `6.8×`）。

### M4 集成与旁路安全（12/12 PASS，`m4-policy-tests.txt`、`m4-bypass-proof.txt`）
- 模型默认加载/默认开启；48 kHz 激活 ON/OFF 切换；44.1 kHz 与 96 kHz 自动旁路（`Denoise N/A (48 kHz only)`）；模型缺失降级旁路；FIFO 欠载/溢出/重置保护。
- **逐位旁路证明**：M4 之前与当前 OFF 分支语句数均为 45，忽略 `else` 包裹花括号后逐条完全一致。
- 10 s / 30 s 现场 `--selftest`：`ErrPkts=0`，`GoodPkts` 稳定增长；30 s ON 无新增错误类型（`m4-selftest-30-on.json`）。

### M5 现场 A/B 声学对比（`m5-live-report.txt`、`m5-live-metrics.json`）
20 s 受控激励经默认扬声器播放、同时用 `CableRecord.exe` 从 `CABLE Output` 录 48 kHz/16-bit mono WAV，ON/OFF 各一次：
- 稳态宽带噪声段 4–11 s：OFF `-29.55 dBFS` → ON `-68.90 dBFS`，降噪 **39.35 dB**。
- 纯音段 12–14 s：衰减 `23.89 dB`（稳态音，RNNoise 预期行为）。
- 上游 `noise.pcm` 真语音段 16–18 s：衰减 `32.48 dB`（见 §5 限制）。
- 0 clipping，0 dropout，`ErrPkts=0`。
- 降级复验：首次 M5 曾发现实时标度错配导致等效旁路（ADR-004），修复后由 0.33 dB 差异变为 33.50 dB（当时 16 s 激励），再扩展为 20 s 激励得到上述 39.35 dB。

### M5-2 独立审查与 CPU 实测（`m5-glimmer-review-v2.md`、`m6-selftest-10-*.json`、`cpu-probe.txt`）
- Glimmer（本地 Ollama，带真实逐行源码包）审查发现 CPU 测量脚本漏调 `$p.Refresh()` 等 12 项问题；已全部修复并复验。
- 10 s 现场 CPU（修正后 `run_selftest.ps1`）：ON `1703.1 ms / 10.28 s = 16.56%` 单核（16 核系统 1.04%），OFF `156.2 ms / 10.34 s = 1.51%` 单核。
- 独立 `GetProcessTimes` 探针：ON `17.25%` / OFF `1.34%`（另一次 18.32% / 1.78%），互相印证。
- 最终全量回归 10 s ON selftest（`loop/evidence/selftest.json`）：`exit_code=0`、CPU `17.96%` 单核 / `1.12%` 系统（16 逻辑核）、`GoodPkts=10192`、`ErrPkts=0`、`error_like_lines=0`。
- 其他修复：`ClampF`、int16 钳位、非 48 kHz / 缺失模型 / 开关切换旁路保护、`DenoiseStage.Reset()` 清空输入队列、渲染循环异常隔离、`Start()` 帧计数复位。

## 4. 关键决策（详见 `loop/DECISIONS.md`）
- **ADR-001** 容差按上游 `_mm_rcp_ps` 近似校准，记录实测而非静默放宽。
- **ADR-002** 权重以资源内嵌 + SHA-256 校验，失败降级旁路，保持单 exe。
- **ADR-003** `DenoiseStage` 480 样本 FIFO，仅 48 kHz 目标启用。
- **ADR-004** 实时 `_ring` 归一化浮点 → denoiser int16 标度转换（现场 A/B 暴露并修复）。
- **ADR-005** CPU 测量修正与模型激进度说明。

## 5. 已知限制（如实告知）
1. **CPU 占用高于初版 ≤5% 单核的期望**：实测约 16.6–17.3% 单核（1.04% 整机），满足 3 ms/帧实时预算，但不满足 ≤5% 单核；已在 README/ADR-005 更正，不再宣称达标。
2. **上游 RNNoise 模型对语音同样激进**：C 参考自身对 `noise.pcm`（-10.77 dBFS）即整体衰减 58.87 dB、VAD>0.5 仅 3/200 帧；现场真语音段衰减 32.48 dB。这不是 C# 移植误差，而是模型固有行为。**用于录音/音乐或对语音完整度要求高的场景，请关闭托盘中的 AI Noise Suppression**；嘈杂通话场景再开启。
3. **仅 48 kHz 目标启用**；44.1/96 kHz 目标自动走原旁路。
4. **现场强降噪时偶发单窗低能量**：早期 16 s 录音出现 1–2 个 100 ms "dropout" 计数（实际为强噪声门限把静音/极弱段压到 -70 dBFS 以下，非 USB 丢包，`ErrPkts=0`）；20 s 最终录音为 0。

## 6. 复现命令
```powershell
cd D:\WIN11文件\文档\deepseek-harness\default-workspace\apogee-mic-windows-bridge
.\build.ps1 -IncludeTests                       # 编译单 exe + 单元测试
.\Rnnoise\TestLoader.exe unit Rnnoise\rnnoise_standard.bin <path-to-rnnoise-c-reference>\reference\testdata
.\tools\BridgePolicyTest.exe                    # 12 项旁路策略
python tools\check_bypass.py                    # 45 条旁路语句逐位一致
.ApogeeMicBridge.exe --uitest                   # 14 项真实 WinForms 托盘契约测试
powershell -NoProfile -ExecutionPolicy Bypass -File tools\run_selftest.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\run_live_compare.ps1
python tools\cpu_probe.py 10                    # 独立 CPU 探针
```
