# Loop Handoff

## Iteration 1 (2026-12-30 19:42)

### 完成
- M0-1: C 参考构建成功（zig cc 0.17.1）
- 生成参考二进制：rnnoise_demo.exe (15 MB)、dump_weights_blob.exe (14.9 MB)、weights_blob.bin (14.8 MB)
- 生成测试向量：silence.pcm、sweep.pcm、noise.pcm（48kHz, 16-bit mono, 2s）
- 计算 SHA-256 哈希并保存到 reference/testdata/SHA256SUMS.txt
- 证据保存到 loop/evidence/1-M0-1.log
- 提交 b6546b3

### 下一步
- M0-2: 准备黄金向量（含噪语音、纯噪声、静音、扫频）并记录哈希
- M0-2 的测试向量已在 M0-1 中生成，需要验证完整性并记录到 BACKLOG

### 遗留风险
- 测试向量目前只有合成信号（静音、扫频、白噪声），缺少真实语音样本
- weights_blob.bin 是 14.8 MB（标准模型），比预期的 3.4 MB 大（可能包含调试浮点数组）

### 证据
- loop/evidence/1-M0-1.log
- reference/testdata/SHA256SUMS.txt
