# Current Task

## M6-2：最终全量回归与最终报告 — 已完成（2026-12-30）

- 全部门禁 PASS：17/17 黄金单元测试、12/12 旁路策略测试、45 条旁路语句逐位一致、10 s/30 s 现场 selftest `ErrPkts=0`、20 s 现场 A/B 降噪 39.35 dB、独立 CPU 探针 ON 17.25%/OFF 1.34%。
- 文档一致：README、docs/TECHNICAL.md、docs/RNNOISE-DESIGN.md、NOTICE.md、loop/DECISIONS.md（ADR-001…005）、loop/BACKLOG.md、FINAL-REPORT.md。
- 已知限制已如实记录：单核 CPU 约 16.6–17.3%（不满足初版 ≤5% 单核期望，满足 3 ms/帧）；上游 RNNoise 模型对语音衰减显著（录音/音乐场景建议关闭托盘 AI 降噪）。
