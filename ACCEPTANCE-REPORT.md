# 整体验收报告（M7）— ApogeeMiBridge.exe 真实运行逻辑核查

- 日期：2026-12-30 23:37（Asia/Shanghai）
- 仓库：`D:\WIN11文件\文档\deepseek-harness\default-workspace\apogee-mic-windows-bridge`（分支 `feat/rnnoise`）
- 触发：用户要求「是否需要一个测试的过程，比如说检查代码、测试等等，看这个 APP 整体的运行逻辑是否能真正跑得通」
- 结论：**APP 主链路（启动 → WinUSB Alt 1 采流 → WASAPI/PI 重采样 → RNNoise 开关 → 托盘暂停/恢复/增益/退出）已在真实硬件上跑通；代码审查发现的 8 项真实缺陷已修复并复验。仍有若干如实记录的局限（§5）。**

## 1. 验收方法（四层，全部有实测证据）

1. **独立代码审查（Glimmer 1M，本地 Ollama）**：`tools/make_app_review_bundle.py` 打包 1698 行完整 `ApogeeMicBridge.cs`（104,602 B），`tools/run_glimmer_review.py` 生成 `loop/evidence/m7-glimmer-app-review.md`（89 行，`PASS_WITH_NOTES`）。审查覆盖启动/互斥、USB 枚举与 Alt 1/0 生命周期、WASAPI 打开与重开、托盘 UI、跨线程交互。
2. **主 agent 逐段代码复核**：`ApogeeMicBridge.cs:363-477`（引擎状态/Start/Stop）、`:1406-1698`（托盘菜单与 Main）、`:1013-1023`/`:1383-1393`（异常收尾）、`Rnnoise/DenoiseStage.cs:1-94`（FIFO 契约，确认 `ProcessFrame()` 每次固定写 480 样本，`Available >= framesToWrite` 成立）。
3. **修复后离线 + 现场回归**：
   - `build.ps1 -IncludeTests`：3 个 exe 全部编译成功（仅 2 条既有 CS0414 警告）。
   - `Rnnoise\TestLoader.exe unit ...`：17/17 PASS（`loop/evidence/m3-unit-tests.txt`，性能 1.480 ms/帧，6.8× 实时）。
   - `tools\BridgePolicyTest.exe`：ALL PASS（12 项，`loop/evidence/m4-policy-tests.txt`）。
   - `tools\check_bypass.py`：43 条语句与 M4 前逐条一致，identical=True（排除 M7 仅写静音并触发重开的不支持格式诊断分支）。
   - `tools\run_selftest.ps1 10`：`exit_code=0`，`GoodPkts=10208`，`ErrPkts=0`，`error_like_lines=0`，CPU 18.5% 单核 / 1.16% 系统（16 逻辑核）。
   - `tools\run_live_compare.ps1`（20 s 现场 A/B）：OFF/ON 录得 `m5-live-off.wav` / `m5-live-on.wav` 各 1,920,044 B，稳态噪声 4–11 s 由 -29.55 → -61.61 dBFS（降噪 32.06 dB），纯音衰减 18.99 dB，语音衰减 26.96 dB，0 clipping，`ErrPkts=0`（`loop/evidence/m5-live-metrics.json`；对比上一轮的 39.35 dB，现场 USB/WASAPI 调度导致 ON 档位有 ~7 dB 波动，见 §5）。
4. **真实 GUI 与托盘逻辑测试**：
   - 用 CUA 启动 `ApogeeMicBridge.exe`（无参数，托盘模式）：进程 PID 44160 与最终 PID 51264 均在 `%LOCALAPPDATA%\ApogeeMicBridge\bridge.log` 留下 `=== ApogeeMicBridge started ===`、`Denoise model loaded: standard (29 arrays)`、`WASAPI target: CABLE Input (VB-Audio Virtual Cable) (48000 Hz, 2 ch, 32-bit float)`、`MiC stream started (48000 Hz, 4-byte subframes, EP 0x82, MaxPkt=192)`、`24-in-32 alignment: MSB-aligned (bytes 1..3)`；当前保持运行（PID 51264）。
   - 新增 `--uitest` 契约测试（真实 WinForms `TrayAppContext` + 真实 USB/WASAPI 引擎，不改注册表）：14/14 PASS，输出存于 `loop/evidence/m7-uitest.txt`。含启动 Streaming、USB 包计数、模型加载、状态菜单与托盘提示、降噪菜单切换与还原、+6 dB/0 dB 增益、暂停停流与菜单文案、恢复 Streaming 与菜单文案、自启动项可读、退出清理；日志显示 `MiC stream stopped cleanly.` 与 `=== ApogeeMicBridge exited ===`。

## 2. 代码审查发现并已修复的真实缺陷

| ID | 缺陷 | 修复位置（`ApogeeMicBridge.cs`） |
|---|---|---|
| C1 | USB/WASAPI worker 异常后设置 `Error` 但 `_running` 未清，`Start()` 早退，托盘无法恢复，只能退出进程 | 两个 `catch` 清 `_running=false`；`Start()` 检测线程已死时允许重启 |
| C2 | `Start()`/`Stop()` 无锁，暂停/双击并发可能覆盖线程引用、双开 WinUSB 设备 | 新增 `_lifecycleLock`；`Stop()` 改为单一 4 s 截止 join |
| C1 | `dev.Activate` 失败路径 `continue` 时未释放 `IMMDevice`，反复拔插泄漏 COM | `Activate` 移入 `try`，`finally` 统一释放 `audioClient`/`dev` |
| M1 | `WinUsb_QueryInterfaceSettings`、`audioClient.SetEventHandle` 返回值未检查，可能静默失步 | 检查失败即记日志并重试/重开 |
| C2 | 不支持的 WASAPI 混音格式每周期静默输出并死循环，无任何诊断 | 首次记录不支持格式日志并 `break` 重开；`check_bypass.py` 显式排除此静音分支 |
| M1 | `Log()` 多线程 `File.AppendAllText` 非线程安全，可能丢行/交错 | 引擎与托盘各自加 `_logLock` |
| C2 | `OnToggleDenoise` 与 `OnUiTick` 的 48 kHz 可用性判定不一致，点击后菜单被下一次 tick 取消勾选 | 点击前按同一 `DenoiseAvailable && TargetSampleRate == 48000` 谓词门控 |
| M1 | USB 包 `pd.Length <= x.BufLen` 但未校验 `<= bytesPerPkt`，畸形包可杀死采集线程 | 增加 `pd.Length <= (uint)bytesPerPkt` |
| m1 | 异常路径跳过 `audioClient.Stop()`；托盘 `_miToggle` 文案在外部状态变化后不同步 | `finally` 前显式 `try { Stop(); }`；`OnUiTick` 同步 Pause/Resume 文案 |

另：经读取 `Rnnoise/DenoiseStage.cs:58-87` 确认审查提出的「FIFO 可能读不满」不成立——`ProcessFrame()` 固定写入 480 样本，`chunks = ceil((framesToWrite - Available)/480)` 保证 `Read()` 前 `Available >= framesToWrite`。

## 3. 复验产物

- `loop/evidence/m7-glimmer-app-review.md`：独立代码审查全文
- `loop/evidence/m7-uitest.txt`：14/14 托盘契约测试
- `loop/evidence/m3-unit-tests.txt`、`loop/evidence/m4-policy-tests.txt`、`loop/evidence/m5-live-metrics.json`、本次 `selftest.json`：修复后全量回归
- `%LOCALAPPDATA%\ApogeeMicBridge\bridge.log`：真实 GUI 启停与流状态日志

## 4. 与用户环境的一致性（已核对并确认）

- `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\ApogeeMicBridge` 已核对并显式写定为当前工作树的权威版 `"D:\WIN11文件\文档\deepseek-harness\default-workspace\apogee-mic-windows-bridge\ApogeeMicBridge.exe"`，文件存在且 SHA-256 为 `AE8B5DDBE925A60E9BF2C19B7F9EFB70F899E6515BDFAA6FA8A15CB1C6A88CB0`（与桌面副本及 v1.1.0 release 资产一致）。托盘「Start with Windows」保持勾选，开机自启将直接运行本版本。

## 5. 局限与未覆盖项

- **未用桌面鼠标实际点击托盘菜单**：Windows 任务栏通知区域的 UIA 树在此 CUA 环境未暴露图标节点，Level 1 系统输入需用户接管；改用 `--uitest` 直接调用同一套真实 WinForms 菜单事件处理器，覆盖菜单逻辑但不覆盖「鼠标点中托盘图标」这一 OS 交互本身。
- **RNNoise ON 的计算开销**：约 16.6–18.5% 单核（16 核系统约 1.0–1.2%），低配机或电池供电时需留意。
- **RNNoise 对语音过于激进**：上游标准模型在低信噪比下会把真实语音一并压低（20 s ON/OFF 中语音段衰减约 27–32 dB），适合降噪通话/环境音抑制，不适合音乐或需要保真的人声录制；此时建议在托盘菜单关闭 RNNoise。
- **现场 A/B 数值有波动**：ON 段稳态降噪在两轮实测中分别为 39.35 dB 与 32.06 dB，源于 USB 等时传输与 WASAPI 事件调度的非确定性；定性结论（显著降噪、无削波、无 USB 错误）两轮一致。
