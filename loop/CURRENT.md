# Current Task

## M1-2: RnnoiseModel.cs 加载内嵌 blob 并校验

### 目标
创建 C# 类加载 DNNw 格式的权重 blob，验证完整性，暴露给后续 DSP 层使用。

### 验收标准
- 能加载 rnnoise_standard.bin
- 能检测损坏文件并抛出异常
- 暴露各层权重数组给 RnnoiseDenoiser
- 加载测试通过

### 预计改动文件
- 新增：Rnnoise/RnnoiseModel.cs
- 新增：Rnnoise/RnnoiseDenoiser.cs（骨架）
- 新增：Rnnoise/RnnoiseRnn.cs（骨架）

### 风险
- DNNw 格式解析需要二进制读取
- 需要处理 int8/float/int 混合类型

### 验收命令
```powershell
# 编译测试
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /out:Rnnoise/TestLoader.exe Rnnoise/RnnoiseModel.cs Rnnoise/RnnoiseDenoiser.cs
# 运行测试
.\Rnnoise\TestLoader.exe
```
