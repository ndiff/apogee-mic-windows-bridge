# Current Task

## M1-1: 写 tools/rnnoise_pack.py，生成 standard（及可选 little）blob

### 目标
创建 Python 工具，将上游 C 源文件中的权重数组（78 MB 文本）转换为紧凑的二进制 blob，用于内嵌到 C# exe。

### 验收标准
- 工具能解析 src/rnnoise_data.c 和 src/rnnoise_data_little.c
- 生成 rnnoise_standard.bin 和 rnnoise_little.bin
- 数组尺寸/哈希与头文件一致
- 标准模型约 3.4 MB，little 模型约 1.5 MB

### 预计改动文件
- 新增：tools/rnnoise_pack.py
- 新增：Rnnoise/rnnoise_standard.bin（生成产物）
- 新增：Rnnoise/rnnoise_little.bin（可选）

### 风险
- 上游权重文件格式是文本 C 数组，需要解析
- 需要理解 DNNw blob 格式（write_weights.c）

### 验收命令
```powershell
# 运行转换工具
python tools/rnnoise_pack.py
# 验证输出
Test-Path Rnnoise/rnnoise_standard.bin
(Get-Item Rnnoise/rnnoise_standard.bin).Length
# 验证哈希
Get-FileHash Rnnoise/rnnoise_standard.bin -Algorithm SHA256
```
