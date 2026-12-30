# Current Task

## M0-1: 获得 C 参考构建与 weights_blob.bin

### 目标
编译上游 xiph/rnnoise 的 C 代码，生成参考二进制（rnnoise_demo.exe）和权重 blob（weights_blob.bin），作为后续纯 C# 移植的独立 oracle。

### 验收标准
- 参考 exe 能运行并产出输出（对 48 kHz 16-bit mono PCM 输入）
- weights_blob.bin 生成成功
- 记录编译器版本、构建命令、输出哈希

### 预计改动文件
- 无产品代码改动
- 新增：rnnoise-research/reference/ 目录（C 参考构建产物）

### 风险
- 本机无 gcc/clang/cl，需尝试 zig cc（pip install ziglang）或 MSYS2
- 若全部失败，记录阻塞并继续做不依赖 C 参考的任务（M1-1 权重转换）

### 验收命令
```powershell
# 尝试 zig cc
python -m pip install ziglang
python -m ziglang cc --version
# 若成功，编译上游
cd rnnoise-research/rnnoise
python -m ziglang cc -O2 -o reference/rnnoise_demo.exe src/*.c examples/rnnoise_demo.c -lm
# 若失败，尝试 MSYS2 或其他方案
```
