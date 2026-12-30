# 自我开发循环（SELF-DEV-LOOP v1）

- 日期：2026-12-30
- 适用项目：`apogee-mic-windows-bridge`
- 目标：让本地大模型代理按 `docs/RNNOISE-DESIGN.md` 自主完成 RNNoise 实时降噪的移植、集成、验证与文档，**中途不需要用户干预**，并且每一轮都有可检查的证据、可回滚的提交和明确的停止条件。
- 配套：`docs/RNNOISE-DESIGN.md`（做什么）、`../rnnoise-research/FINDINGS.md`（事实依据）、`../rnnoise-research/benchmark.cs`（性能实测）。

---

## 1. 为什么这样设计

自主开发最容易失败的四个原因，以及本循环的对应机制：

| 失败模式 | 机制 |
|---|---|
| 上下文变长后忘记目标/约束 | 目标和约束写进设计文档；每轮只依赖磁盘上的 `loop/STATE.md`、`loop/HANDOFF.md`、`loop/BACKLOG.md`，不依赖聊天历史 |
| 模型"自我感觉良好"但代码跑不通 | 每轮必须运行真实命令并把原始输出存到 `loop/evidence/`；门禁以命令退出码和数值指标为准，不以模型口头结论为准 |
| 大任务做一半、改坏现有功能 | 一次只做一个可独立验证的小任务；旁路路径不动；每轮通过即 commit，随时可回滚 |
| 卡死后无限重试/反复问用户 | 失败两次换假设，三次标记 blocked 并转做其他任务；只有外部阻塞才写报告停下；预算与停止条件写死 |

---

## 2. 角色与本地模型编排

按本机 AGENTS.md 的显存铁律：**同一时刻只加载一个大模型**（RTX 5090 32 GB；`ollama ps` 与 NEXUS 7860 至少一侧为空才加载另一侧）。

| 角色 | 模型 | 用途 | 切换规则 |
|---|---|---|---|
| 主实现者 | `qwen4-A2-256K`（Ollama 内 `qwen4-work-256k`，或 NEXUS/llama.cpp 的 qwen4 256K 档） | 写代码、跑测试、改文档、提交 | 循环的默认模型，长会话保持加载 |
| 独立审查者 | `muse-glimmer-1.5:1m`（Glimmer 1M） | 每个里程碑结束时用**全新上下文**审查 diff、设计一致性与证据；只读不改代码 | 审查前先卸载 qwen4，审查完再切回；审查报告写入 `loop/reviews/` |
| 轻量工具（可选） | `qwen3:1.7b` | 摘要、格式检查等琐碎任务 | 不与大模型同时加载 |

说明：

- 实现和审查由不同模型/不同上下文完成，减少"自己审自己"的盲区；但**最终裁判是自动化测试**，审查只是补充。
- 如果某个模型不可用（Ollama 未启动、端口未开），记录到 `loop/DECISIONS.md` 并用另一个可用模型继续，不要因此停下等待用户。
- 每轮发给模型的上下文尽量小：只放 `STATE.md`、`HANDOFF.md`、当前任务相关文件与设计文档对应章节；工具长输出先写文件再摘录关键行。

---

## 3. 持久化状态文件（循环的记忆）

在项目根目录创建 `loop/`（首次运行时由代理初始化）：

| 文件 | 内容 | 更新时机 |
|---|---|---|
| `loop/STATE.md` | 机器可读的状态：run_id、status、iteration、current_task、last_commit、各门禁状态、当前模型、下一步动作 | 每轮开始与结束 |
| `loop/BACKLOG.md` | 任务表：id、里程碑、标题、依赖、状态（pending/ready/in_progress/done/blocked）、验收命令、证据链接 | 选任务、完成任务、拆分任务时 |
| `loop/CURRENT.md` | 本轮计划（3–7 行）、验收标准、预期改动文件 | 每轮 PLAN 阶段重写 |
| `loop/HANDOFF.md` | 给下一轮/下一个模型的交接摘要，**最多 30 行**：本轮做了什么、证据、遗留风险、下一步 | 每轮 RECORD 阶段 |
| `loop/DECISIONS.md` | 决策记录（ADR 风格）：背景、选项、决定、理由、日期/轮次 | 遇到设计选择或偏差时追加 |
| `loop/evidence/` | 每轮命令原始输出：`<轮次>-<任务id>.log`；指标 JSON/CSV | 每轮 VERIFY 阶段 |
| `loop/reviews/` | 独立审查报告：结论 PASS/FAIL、问题清单、对应证据 | 里程碑审查时 |

`loop/STATE.md` 初始模板：

```markdown
# Loop State
run_id: rnnoise-001
status: RUNNING            # RUNNING | BLOCKED | DONE | STOPPED
iteration: 0
current_task: M0
last_commit: none
baseline_build: UNKNOWN    # PASS | FAIL | UNKNOWN
gates: { G0: pending, G1: pending, G2: pending, G3: pending, G4: pending, G5: pending }
model: qwen4-work-256k
budget: { max_iterations: 30, max_hours: 8, started_at: "2026-12-30T20:00:00+08:00" }
next_action: "初始化 BACKLOG，从 M0 开始"
```

`loop/BACKLOG.md` 初始任务（由设计文档 §5 拆分，首次运行时写入）：

| id | 里程碑 | 任务 | 依赖 | 验收 |
|---|---|---|---|---|
| M0-1 | M0 | 获得 C 参考构建与 `weights_blob.bin`（zig cc / MSYS2 / 其他） | — | 参考 exe 可运行并产出输出 |
| M0-2 | M0 | 准备黄金向量（含噪语音、纯噪声、静音、扫频）并记录哈希 | M0-1 | `Rnnoise/testdata/` 有文件与 `SHA256SUMS` |
| M1-1 | M1 | 写 `tools/rnnoise_pack.py`，生成 standard（及可选 little）blob | — | 数组尺寸/哈希与头文件一致 |
| M1-2 | M1 | `RnnoiseModel.cs` 加载内嵌 blob 并校验 | M1-1 | 加载测试通过、损坏文件被拒 |
| M2-1 | M2 | 移植 FFT、Pitch、Tables、Vec | — | FFT 对 DFT 误差 < 1e-5 |
| M2-2 | M2 | 移植 RNN 前向（conv1/conv2/GRU/dense） | M2-1, M1-2 | 分层输出对 C 参考在容差内 |
| M2-3 | M2 | 移植 `denoise.c` 状态机与 `DenoiseStage` | M2-2 | 单元测试通过、无越界/NaN |
| M3-1 | M3 | 端到端离线对比所有黄金向量 | M0-2, M2-3 | 满足设计 §4.4 容差 |
| M3-2 | M3 | 离线性能与稳定性（耗时、复位、首帧延迟、静音捷径） | M3-1 | 平均 < 3 ms/帧，全部用例通过 |
| M4-1 | M4 | 渲染循环接入、菜单开关、状态输出、`build.ps1` | M3-2 | 构建成功，单 exe |
| M4-2 | M4 | 旁路逐位一致 + 切换/欠载/96k/48k/非 48k 测试 | M4-1 | 录制对比与用例全部通过 |
| M4-3 | M4 | `--selftest 30` 稳定性与 CPU 实测 | M4-2 | 无新增错误包，CPU 有记录 |
| M5-1 | M5 | 现场录制对比（降噪关/开）与指标报告 | M4-3 | 底噪下降、语音正常、无断流 |
| M5-2 | M5 | 独立审查（Glimmer）与问题修复 | M5-1 | 审查 PASS 或问题已修复复验 |
| M6-1 | M6 | README/TECHNICAL/CHANGELOG/NOTICE/版本号 | M5-2 | 文档与实现一致 |
| M6-2 | M6 | 最终全量回归与最终报告 | M6-1 | 全部门禁 PASS，工作区干净 |

（任务可再拆分；实际顺序以依赖为准。M0-1 是最大外部风险，应最先尝试。）

---

## 4. 循环状态机

```
        ┌────────┐    ┌────────┐    ┌──────┐    ┌───────────┐    ┌────────┐    ┌────────┐    ┌────────┐    ┌────────┐
        │ ORIENT │ →  │ SELECT │ →  │ PLAN │ →  │ IMPLEMENT │ →  │ VERIFY │ →  │ REVIEW │ →  │ RECORD │ →  │ DECIDE │
        └────────┘    └────────┘    └──────┘    └───────────┘    └────────┘    └────────┘    └────────┘    └───┬────┘
             ↑                                                                                                │
             └──────────── 继续下一轮（status=RUNNING，iteration+1） ←──────────────────────────────────────────┘
                                                                           │
                                                         DONE / BLOCKED / BUDGET / STOPPED → 写报告并停止
```

每轮只做一个任务（WIP=1）。一轮的定义是"一个任务从选中到提交（或判定失败）"，不是固定时长；建议单轮不超过约 30 分钟，超时就拆任务。

### 4.1 ORIENT（定位）

1. 读 `loop/STATE.md`、`loop/HANDOFF.md`、`loop/BACKLOG.md`；若 `STATE` 不存在则按 §7 初始化。
2. 读设计文档中与当前任务相关的章节（不要每轮重读全文）。
3. 运行 `git status --short`、`git log --oneline -5`；确认工作区干净（有未提交改动先判断是上一轮遗留还是需要提交）。
4. 若 `baseline_build` 不是 PASS，先跑一次 `build.ps1` 记录基线。

### 4.2 SELECT（选任务）

1. 从 `BACKLOG.md` 选第一个状态为 `ready` 且依赖全部 `done` 的任务（按里程碑顺序，M0 → M6）。
2. 在 `STATE.md` 写入 `current_task`，在 `BACKLOG.md` 标为 `in_progress`。
3. 若没有 `ready` 任务且未全部 `done`：进入 DECIDE 的 BLOCKED 流程。

### 4.3 PLAN（计划）

1. 在 `loop/CURRENT.md` 写：目标、验收命令、预计改动的文件、风险。
2. 若发现任务超过一轮能完成，立刻拆成子任务写回 `BACKLOG.md`，选第一个子任务。
3. 计划必须包含**至少一条可执行命令**作为完成判据（构建、测试 exe、录制对比等）。

### 4.4 IMPLEMENT（实现）

1. 最小改动；只改当前任务需要的文件。
2. 遵守设计文档 §4 的约束：C# 5、仅 csc、无新依赖、音频线程零分配/无锁、旁路路径不动、48k 以外旁路。
3. 同步补测试；不写"以后再测"。
4. 不做无关重构；不格式化未改动的文件。

### 4.5 VERIFY（验证）

1. 按 `CURRENT.md` 运行命令，把完整 stdout/stderr 和退出码保存到 `loop/evidence/<iteration>-<task>.log`（用 `Tee-Object` 或重定向）。
2. 有数值指标的任务，把指标写入 `loop/evidence/<iteration>-<task>.json`（例如：`{"avg_ms_per_frame": 2.1, "snr_db": 72.3, "max_abs_err": 3e-5}`）。
3. 失败时先读日志定位原因，修复后重跑；每次失败与修复写入 `HANDOFF.md` 的本轮记录。
4. 只有命令真实通过才算 PASS；没有运行就如实写 `NOT_RUN`，不能写成通过。

### 4.6 REVIEW（审查）

1. **自审**（每轮）：`git diff` 逐行对照验收标准与约束清单（§5）。
2. **独立审查**（每个里程碑结束时）：切换到 Glimmer（或全新上下文的 qwen4），只读不改，输出 `loop/reviews/<milestone>.md`：结论 PASS/FAIL、问题列表（严重/一般）、对应文件行号、证据是否充分。FAIL 则把问题转成 BACKLOG 新任务或重开当前任务，修完复审。

### 4.7 RECORD（记录与提交）

1. 通过后提交：`git add <本轮明确文件>` → `git commit -m "feat(rnnoise): <task> [loop-<iteration>]"`（修复用 `fix(...)`，文档用 `docs(...)`）。
2. 更新 `STATE.md`：`last_commit`、`iteration+1`、门禁状态、`next_action`。
3. 更新 `BACKLOG.md` 任务状态与证据链接。
4. 重写 `HANDOFF.md`（≤30 行）：本轮结果、证据路径、遗留风险、下一步。
5. 重要决策/偏差追加到 `DECISIONS.md`。

### 4.8 DECIDE（决定下一步）

- 当前任务 `done` → 回到 ORIENT，选下一个 ready 任务。
- 当前任务失败 → 见 §6 失败策略（retry / split / blocked）。
- 全部门禁 PASS → 写 `loop/FINAL-REPORT.md`，`status=DONE`，停止。
- 触发停止条件（§8）→ 写报告，`status=BLOCKED/STOPPED`，停止。

---

## 5. 质量门（Gates）

| 门禁 | 名称 | 通过标准 | 对应里程碑 |
|---|---|---|---|
| G0 | 构建 | `build.ps1` 退出码 0；exe 仍为单文件（除系统程序集外无额外 DLL 依赖） | 每轮基线 + M4 |
| G1 | 单元测试 | `RnnoiseTests.exe` 单元用例全部 PASS（FFT、量化、GRU、静音捷径、复位、FIFO 任意帧数） | M2 |
| G2 | 离线一致性 | 全部黄金向量对 C 参考满足设计 §4.4 容差；VAD 一致 | M3 |
| G3 | 集成回归 | 旁路录制与旧版逐位一致；开启降噪输出已处理；切换/欠载/96k/48k/非 48k 用例通过；`--selftest 30` 无新增错误包 | M4 |
| G4 | 现场验收 | 环境噪声底噪下降（目标 ≥10 dB，实测为准）；语音段 VAD 正常；无爆音/断流；CPU、内存有记录 | M5 |
| G5 | 文档与审查 | 文档一致、许可证完整、独立审查 PASS、工作区干净 | M6 |

每轮的 `VERIFY` 至少覆盖当前任务相关的门禁项；完整回归在里程碑结束时跑一次并记录。

---

## 6. 失败处理策略

| 情况 | 处理 |
|---|---|
| 构建失败、测试失败 | 同一轮内立即诊断修复并重跑；同一任务最多 **2 次有实质新假设的修复**（每次写入 `HANDOFF.md`） |
| 连续 2 次修复仍失败 | 停止硬修：在 `DECISIONS.md` 记录失败现象、已排除假设；把任务拆小或换实现路线；拆出的子任务重新进入 BACKLOG |
| 连续 3 轮没有任何提交/证据改进 | 判定为卡死：写 `loop/BLOCKED-REPORT.md`（现象、证据、已尝试方案、需要的具体外部条件），`status=BLOCKED`，停止等待用户 |
| 环境问题（MiC 未插入、CABLE 设备被占用、模型服务未启动） | 先检查并尝试恢复（结束自己启动的残留进程、重新加载模型）；无法恢复则标记该任务 `blocked(env)`，**继续做不依赖它的 ready 任务**；全部被环境阻塞才停止 |
| 设计文档没写到的选择 | 选保守、可逆、改动小的方案；写入 `DECISIONS.md`；不因此询问用户 |
| 需要新依赖/新工具 | 只允许白名单来源并校验哈希（见 §7）；若安装失败，记录并走替代方案（如无 zig 时用 MSYS2；无参考构建时先在 CI/其他机器生成向量） |
| 发现设计本身有误 | 记录 ADR 并更新设计文档（标注修订），再按新设计继续；不静默偏离 |

**禁止行为**（任何情况下都不得为了"通过"而做）：

- 删除或跳过失败的测试、把断言改成恒真、放宽容差而不记录实测理由。
- 用 TODO/注释/桩函数代替门禁要求的实现。
- 伪造命令输出、把没运行的测试写成 PASS、修改证据日志。
- 修改与本项目无关的工作区文件、驱动绑定、VB-Cable、系统音频设置。
- `git push`、发布、修改远端；卸载/重装设备或要求管理员权限的操作。
- 把 78 MB 的 `rnnoise_data.c` 原样编进项目或提交进仓库（用压缩 blob）。
- 让循环等待用户输入而不停（除非命中 §8 的外部阻塞条件并写报告）。

---

## 7. 首次运行引导（Bootstrap）

1. `cd apogee-mic-windows-bridge`；确认在 git 仓库中。创建分支 `feat/rnnoise`（保留 `master/main` 不动，失败可随时丢弃）。
2. 创建 `loop/` 目录及 §3 的五个文件；把 BACKLOG 初始任务写入。
3. 先做 **M0-1**：获取 C 参考构建。推荐顺序：
   - `python -m pip install ziglang`（走代理，记录版本与 wheel 哈希）→ 用 `python -m ziglang cc` 编译上游（需先准备 `config.h` 或按源码默认宏；编译 `src/*.c` 与 `examples/rnnoise_demo.c`）。成功则同时得到 `rnnoise_demo.exe`，并可用 `write_weights.c` 的逻辑或 `rnnoise_pack.py` 产出 `weights_blob.bin`。
   - 失败则尝试 MSYS2 / w64devkit / 其他已安装工具链；仍失败则在 `DECISIONS.md` 记录，并先用纯 C# 的数学性质测试推进 M1/M2，M0 保持 blocked 但不要停掉整个循环。
4. 运行一次 `build.ps1`，把基线结果写入 `STATE.md` 的 `baseline_build`。
5. 按 §9 的提示词启动循环。

---

## 8. 预算与停止条件

- **每轮**：一个任务；建议 ≤30 分钟；超过则拆分。
- **每次运行**：默认 `max_iterations: 30`、`max_hours: 8`（可在 `STATE.md` 调整）。
- **停止条件**（满足任一即停）：
  1. 全部 BACKLOG 任务 `done` 且 G0–G5 全部 PASS → `DONE`。
  2. 命中 §6 的卡死判定（连续 3 轮无进展）或连续 3 轮被同一外部条件阻塞 → `BLOCKED`。
  3. 达到迭代/时间预算 → `STOPPED (budget)`。
  4. 用户明确要求停止。
- 停止时写 `loop/FINAL-REPORT.md` 或 `loop/BLOCKED-REPORT.md`：完成/未完成任务、全部门禁实测结果、提交列表、遗留问题、复现命令、下一步建议。**不得把未验证项写成通过。**

---

## 9. 可直接使用的 Loop 提示词

把下面整段作为系统/用户提示交给执行代理（首次运行前先完成 §7 的 1–4 步；若未完成，提示词会让它自己初始化）：

```text
你是 Apogee MiC Windows Bridge 项目的自主开发代理，执行 SELF-DEV-LOOP v1。

工作目录：D:\WIN11文件\文档\deepseek-harness\default-workspace\apogee-mic-windows-bridge（git 仓库）
上游调研目录：D:\WIN11文件\文档\deepseek-harness\default-workspace\rnnoise-research

目标：按 docs/RNNOISE-DESIGN.md 完成 RNNoise 实时降噪的纯 C# 移植、集成、验证与文档，直到全部门禁通过或触发停止条件。

开始前：
1. 阅读 docs/RNNOISE-DESIGN.md、docs/SELF-DEV-LOOP.md、../rnnoise-research/FINDINGS.md。
2. 若 loop/STATE.md 不存在：创建 feat/rnnoise 分支（若当前不在），创建 loop/ 下的 STATE.md、BACKLOG.md、CURRENT.md、HANDOFF.md、DECISIONS.md、evidence/、reviews/，把设计文档 §5 的 M0–M6 拆成 BACKLOG 初始任务（参考 SELF-DEV-LOOP.md §3），status=RUNNING，iteration=0。
3. 若 STATE.md 已存在：读 STATE、HANDOFF、BACKLOG，从上次中断处继续（status 为 RUNNING 时把 iteration+1）。

每一轮严格按以下顺序执行，一次只做一个任务：
ORIENT → SELECT → PLAN → IMPLEMENT → VERIFY → REVIEW → RECORD → DECIDE
- ORIENT：读状态文件与当前任务相关文档；git status/log；必要时跑基线构建。
- SELECT：选第一个 ready 且依赖已完成的任务，标 in_progress。
- PLAN：在 loop/CURRENT.md 写目标、验收命令、预计改动文件；过大则拆分。
- IMPLEMENT：最小改动，遵守设计约束，同步补测试。
- VERIFY：真实运行验收命令，原始输出存 loop/evidence/<iteration>-<task>.log，指标存同名 .json；没运行就写 NOT_RUN。
- REVIEW：git diff 自审；里程碑结束时请独立审查者（全新上下文或 Glimmer）只读审查并写 loop/reviews/。
- RECORD：通过后 git add 明确文件并 commit（feat/fix/docs(rnnoise): ... [loop-N]）；更新 STATE/BACKLOG/HANDOFF（≤30 行）；重要决策写 DECISIONS。
- DECIDE：继续下一任务，或按失败策略处理，或按停止条件写报告停止。

硬约束：
- 只允许修改 apogee-mic-windows-bridge 内的源码/测试/文档/构建脚本，以及 rnnoise-research 下的调研文件；不碰工作区其他项目；不改 WinUSB 绑定、VB-Cable、系统音频设置；不卸载/重装设备；不 git push；不发布。
- 只用系统自带 C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe（C# 5 / .NET Framework 4.x），不引入 NuGet、外部运行时或原生 DLL；权重用压缩 blob 内嵌，不把 78MB 的 rnnoise_data.c 编进项目。
- 音频渲染线程内零分配、无锁；旁路路径（降噪关闭或输出非 48kHz）与旧版逐位一致；模型加载失败自动降级旁路。
- 禁止：删除/弱化失败测试、无理由放宽容差、用 TODO 或桩代码跳过门禁、伪造证据、未验证声称通过。
- 网络下载仅限白名单（GitHub xiph/rnnoise、media.xiph.org、pip ziglang/MSYS2 等工具链）并校验哈希；不确定的文件先找官方源。
- 不向用户提问，除非命中停止条件中的外部阻塞；其余自行决策并写入 DECISIONS.md。
- 上下文管理：每轮只读 STATE/HANDOFF/当前任务相关文件；长输出先落盘再摘录；不依赖聊天历史。
- 本地模型：实现用 qwen4-A2-256K，里程碑审查用 muse-glimmer-1.5:1m（全新上下文，只读）；同一时刻只加载一个大模型；模型不可用则记录并换可用模型继续。

现在开始第 1 轮。
```

---

## 10. 让循环更稳的几条实践

1. **先造 oracle，再写实现**：M0 的 C 参考二进制/黄金向量是整条链路的裁判；没有它，纯 C# 移植只能"看起来像"，无法证明一致。这是最先投入、最值得的步骤。
2. **先纵切，再横切**：先把 `DenoiseStage` + 端到端离线测试骨架搭起来（哪怕内部还是直通），再逐层替换为真实 FFT/RNN/DSP；每替换一层都能跑同一个端到端测试。
3. **每轮都保持可构建**：宁可提交一个带失败测试标记的中间态？不——宁可把任务拆到"完成即绿"再提交；主干永远可运行。
4. **证据文件化**：日志、指标、审查意见都在 `loop/` 里，下一个模型/下一轮只读这些文件就能接上，不靠长对话。
5. **独立审查只读**：审查者不改代码，只写报告；修复由实现者按报告完成并复验，避免审查者"顺手改完"导致角色混淆。
6. **现场验收自动化**：`--selftest 30` 与 `tools/CableRecord.exe` 录制环境噪声（降噪关/开）可以无人值守完成底噪、断流、错误包检查；语音听感作为最终人工可选确认，不阻塞循环。若需自动语音指标，可用扬声器回放测试语音 + MiC 拾音，或增加离线回放模式，但不要为此拖住 M0–M4。
7. **预算硬约束**：达到 30 轮或 8 小时强制停下写报告，避免"无限自主"变成"无限烧时间"；用户看完报告可随时续跑。
8. **保留退路**：旁路代码路径不改、降噪可一键关闭、模型加载失败自动降级，任何阶段都能退回今天已验证可用的桥接器。
