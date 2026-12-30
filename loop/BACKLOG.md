# Backlog（RNNoise 自研闭环，状态截至 2026-12-30）

| id | milestone | task | depends_on | status | evidence |
|---|---|---|---|---|---|
| M0-1 | M0 | 获得 C 参考构建与 `weights_blob.bin` | — | done | `../rnnoise-research/reference/bin/rnnoise_demo.exe` |
| M0-2 | M0 | 准备黄金向量（噪声/纯音/静音/扫频 + VAD）并记 SHA256 | M0-1 | done | `../rnnoise-research/reference/testdata/SHA256SUMS.txt` |
| M1-1 | M1 | `tools/rnnoise_pack.py` 生成 `rnnoise_standard.bin` | — | done | 11,890,048 B, 29 arrays |
| M1-2 | M1 | `RnnoiseModel.cs` 加载内嵌 blob 并校验 | M1-1 | done | SHA-256 `40DD6423…E9048B2`；损坏拒绝测试 PASS |
| M2-1 | M2 | 移植 FFT、Pitch、Tables、Vec | — | done | FFT vs DFT `5.560e-9` |
| M2-2 | M2 | 移植 RNN 前向（conv1/conv2/GRU/dense） | M2-1, M1-2 | done | `ADR-001` 容差校准 |
| M2-3 | M2 | 移植 `denoise.c` 状态机与 `DenoiseStage` | M2-2 | done | FIFO / Reset / 静音捷径测试 PASS |
| M3-1 | M3 | 端到端离线对比所有黄金向量 | M0-2, M2-3 | done | `loop/evidence/m3-unit-tests.txt`（17/17 PASS） |
| M3-2 | M3 | 离线性能与稳定性 | M3-1 | done | `1.472 ms/帧`（预算 3.0 ms） |
| M4-1 | M4 | 渲染循环接入、托盘开关、状态输出、build.ps1 | M3-2 | done | 单 exe，模型内嵌 |
| M4-2 | M4 | 旁路逐位一致 + 切换/缺载/96k/48k/非48k 测试 | M4-1 | done | `m4-bypass-proof.txt`、`m4-policy-tests.txt`（12/12 PASS） |
| M4-3 | M4 | `--selftest 30` 稳定性与 CPU 实测 | M4-2 | done | `m4-selftest-30-on.json`（ErrPkts=0） |
| M5-1 | M5 | 现场录制对比（降噪关/开）与指标报告 | M4-3 | done | `m5-live-report.txt`（噪声降低 39.35 dB） |
| M5-2 | M5 | 独立审查（Glimmer）与问题修复 | M5-1 | done | `m5-glimmer-review-v2.md`、`ADR-004/005`、`028784a` |
| M6-1 | M6 | README/TECHNICAL/NOTICE/DECISIONS 文档一致 | M5-2 | done | README、TECHNICAL、NOTICE、DECISIONS 已更新 |
| M6-2 | M6 | 最终全量回归与最终报告 | M6-1 | done | `FINAL-REPORT.md`；全部门禁 PASS |
