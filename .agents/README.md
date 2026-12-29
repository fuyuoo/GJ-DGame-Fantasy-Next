# DGame Agent Skills

`.agents/` 是仓库内唯一的 Agent Skills 与验证工具目录。两个工具共用根目录的 `AGENTS.md`，再按任务读取这里的技能：

- `skills/dgame-dev/SKILL.md`：DGame Unity 业务与架构
- `skills/luban-dev/SKILL.md`：Luban 配置、校验与导表
- `skills/unity-cli/SKILL.md`：原生 MCP / Unity CLI 操作、连接与验证
- `skills/fantasy/SKILL.md`：Fantasy 服务端与客户端、实体、协议、Roaming、事件与数据库
- `skills/fantasy-setup/SKILL.md`：.NET 项目接入 Fantasy
- `skills/fantasy-add-message/SKILL.md`：新增协议消息与双端导出
- `skills/fantasy-unity/SKILL.md`：Unity 客户端连接、请求与推送订阅
- `skills/feature-design/SKILL.md`、`skills/feature-build/SKILL.md`：功能链路两段，设计、实现到合入
- `skills/repo-maintain/SKILL.md`：维护收尾，每个 spec 合入后跑一次，改动单独开 PR
- `skills/dispatch/SKILL.md`：多线并行时的调度入口，在主 checkout 的 `main` 上运行；各用户入口共用约定见 [matt-workflow](../docs/agents/matt-workflow.md)
- `skills/line/SKILL.md`：线主控，由调度为每条线开出，按顺序出本线入口会话的卡片并上下转达

技能目录遵循 Agent Skills 结构：入口为 `SKILL.md`，详细资料放在 `references/`，可执行辅助脚本放在 `scripts/`。`agents/openai.yaml` 只提供 Codex 的界面元数据，不影响 Claude Code 读取 `SKILL.md`。

Luban 正式生成器、官方 Agent CLI / MCP 统一固定为 5.1.0，AI 工具通过 `python .agents/skills/luban-dev/scripts/luban_ai.py` 调用。工具缺失恢复、项目级 MCP 配置和生成器升级见 [工具恢复指南](skills/luban-dev/references/tool-recovery.md)；版本来源与部署见 [官方工具接入](skills/luban-dev/references/official-ai.md)，技能加载本身不注册工具。

需要仓库结构检查时，从仓库根目录运行 Workflow。它也跑完整的 Python 回归，机器忙时超过 5 分钟，放[后台](#后台命令的等待)跑；没改脚本、只想查文档和结构用 `verify --profile commit`：

```powershell
python .agents/scripts/workflow.py check
```

## 工作流程

读取[仓库规则](../AGENTS.md)和对应的[Unity 工程规则](../GameUnity/AGENTS.md)或[服务端工程规则](../GameServer/AGENTS.md)，检查已有修改，按任务读取源码与相关技能，再实施、验证和交付证据。API、程序集和实际工具结果优先于参考文档。

Unity 日常查询、对象/资源操作、编译和测试使用已加载的原生 MCP 工具或直接 CLI，按 [unity-cli 技能](skills/unity-cli/SKILL.md) 核对当前工程。Workflow 做结构检查、组合验证（commit / docs / code / pre-merge）、合并门槛（gate）和 Luban 导表审批；只有合并门槛和 `playmode` 经项目 CLI 调 Unity 编译与测试。

小改按影响选择检查。走功能入口的任务以 GitHub issue 和 PR 记录目标、验收与证据；不走入口的跨模块、高风险或多阶段任务使用[任务模板](templates/task.md)。技能路由与授权边界以仓库规则为准。

## 环境与版本

- Unity 工程是 `GameUnity/`，版本以 [ProjectVersion.txt](../GameUnity/ProjectSettings/ProjectVersion.txt) 为准。
- CLI 指定版本以 [tool-versions.json](scripts/tool-versions.json) 为准。直接 CLI 使用 `GameUnity/Tools/unity.exe`；项目 CLI 缺失时按该版本准备项目副本，并检查版本和命令能力。MCP 可执行文件的版本核对用于接入或排障，普通已加载工具调用不重复查询客户端配置。
- Pipeline 版本取 [package.json](../GameUnity/Packages/com.unity.pipeline/package.json)，能力以本工程实时注册命令为准。包里有本地改动（搜 `DGame 本地改动`：外来命令出错只打警告，不让正在跑的用例失败；编译没过时 `test run` 直接报错；PlayMode 测试没跑完 Play 就被停掉时，`test status` 变成 `error` 并写明最后开始的用例，不用重启 Editor 就能再跑），升级包时重做。
- Workflow 需要 Python 3.11+；按需准备 Git、.NET SDK、Unity 生成的 `GameUnity.sln` 和相关领域依赖，见 [Workflow 依赖](scripts/requirements.txt)及 [Luban 依赖](skills/luban-dev/scripts/requirements.txt)。脚本不会自动安装工具。

CLI 优先使用 `GameUnity/Tools/unity.exe`，与 Unity Editor 的同名程序不同。安装与验收见 [unity-cli 操作规程](skills/unity-cli/references/operations.md)的对应章节；动态 beta/latest 渠道不能保证指定版本。

已加载 MCP 的工程身份由 `editor_status.projectPath` 核对，服务名称不作为身份；日常调用不依赖项目 CLI 文件、Python、.NET 或生成解决方案。

## 验证选择

日常 Unity 验证直接调用原生命令：

| 验证 | MCP / CLI 命令与证据 |
|---|---|
| 工程状态和查询 | `editor_status` 核对工程路径与状态，使用对应场景/对象/资源查询工具 |
| Editor 编译 | CLI：`test status` → `script recompile` → `script recompile_status`；MCP：`test_status` → `script_recompile` → `script_recompile_status` |
| 不开 Unity 先查编译错误 | `python -X utf8 .agents/scripts/workflow.py csc <程序集名>…`：用上次 Editor 编译留下的参数和 Unity 自带的 csc 编译，源文件按当前目录增减，只打印错误和计数；从没编译过为 blocked。引用的是上次编译的产物，依赖也改了就写在前面（如 `csc GameProto GameLogic DGame.MergeBoard.PlayModeTests`）。开 Editor 前先跑它，不代替 Unity 编译 |
| 等域重载结束 | `python -X utf8 .agents/scripts/workflow.py editor-wait [--timeout 秒]`：会触发域重载的操作之后先跑它，返回 0 再发下一条 Editor 调用；写在同一条命令里时用 `&&` 接，不用 `;`。触发场景、稳定条件与返回码见 [域重载](skills/unity-cli/references/operations.md#域重载) |
| 测试 | CLI：`test list` → `test status` → `test run`；MCP：`test_list` → `test_status` → `test_run`，Editor 模式同步返回结果。先选真实用例，再核对本次终态和数量 |
| 单跑 PlayMode 用例（不需要服务端的） | `python -X utf8 .agents/scripts/workflow.py playmode --filter "A\|B" [--no-compile] [--shots]`：核对本线 Editor、编译（失败就停）、一次跑完并列出每条结果与失败详情。过滤带进的联机用例没有服务端会跳过：其余用例全部通过、且至少一条时算通过，并列出没跑的联机用例和补跑命令；命中的全是联机用例、或有别的原因的跳过，算未通过。有段零匹配或只匹配到 `[Explicit]` 用例时不跑，后者会打印手动跑的命令。`--shots` 自动建取图目录，里面的旧图先移到本次报告目录的 `old-shots/`。返回 124 时再发同一命令接着等，不会重跑；预计超过 170 秒的一串加 `--timeout 秒`（上限 3600）[放后台跑](#后台命令的等待)，再用 `workflow.py wait` 等。联机用例用 `Run-UnityOnline.ps1 -TestFilter` |
| 玩家文案 | 不开 Unity：`dotnet run --project GameClientTests -- --filter PlayerText`，检查 `GameLogic` 没有新增写给玩家的中文常量（现有项记在 `GameUnity/Assets/Editor/Tests/PlayerTextBaseline.txt`）。改 `GameLogic` 界面文案后运行 |
| 文案扫描规则、资源地址与导入设置 | Editor 测试程序集 `DGame.Tooling.Editor.Tests`：`test_run`（`mode=editor`、`filter=DGame.Tooling.Editor.Tests`、`filter-type=Assembly`）。`PlayerTextTests` 检查扫描规则和详情、气泡文案；`BundleAssetTests` 检查收集范围内文件名唯一、资源按类型导入和 `UIRaw` 图片导入设置，约定见 [asset-import](skills/dgame-dev/references/asset-import.md#检查)。改扫描规则或增改 `BundleAssets` 资源后运行 |
| 场景、Prefab、序列化、视觉 | 使用对应原生工具取得目标状态或截图证据；截图本身不等于视觉验收 |
| 客户端纯逻辑（棋盘页界面逻辑、表现队列、确认账本，及新拆出的规则判断、排期和数值计算） | 不开 Unity：`dotnet run --project GameClientTests [-- --filter <用例名片段>]`，`pre-merge` 也会运行。改这些逻辑后先跑它，再跑受影响的 PlayMode；PlayMode 只验界面、Prefab、动效和端到端联机 |
| 联机脚本（`Run-Isolated.ps1`、`Run-UnityOnline.ps1`、`MergeAuthority.Common.ps1`） | 改后先单跑 `python -X utf8 -m unittest discover -s .agents/tests -p test_unity_online.py`（约 4 分钟，按[后台命令](#后台命令的等待)跑），确认单测替身已跟上，再跑联机 |
| 玩法候选、玩法模块、候选打包脚本 | 整局验收时跑 `GameplayCandidateCheck`，pre-merge 和门槛都不跑它；路径与用法见 [GameHeadless/README.md](../GameHeadless/README.md) |

直接 CLI 的路径、参数和授权示例见 [操作规程](skills/unity-cli/references/operations.md)。直接编译/测试和等待已有测试默认每阶段设 300 秒总体期限，成功查询不重置计时；到期记录结果未知并保留现场，不自动取消或重放。

组合验证从仓库根目录执行 Workflow，下面的命令除 `gate` 外都不依赖 Unity Editor：

```powershell
python .agents/scripts/workflow.py verify --profile commit
python .agents/scripts/workflow.py verify --profile docs
python .agents/scripts/workflow.py verify --profile code
python .agents/scripts/workflow.py verify --profile pre-merge
python .agents/scripts/workflow.py verify --profile gate
python .agents/scripts/workflow.py luban test
```

| Profile | 实际阶段 |
|---|---|
| commit | 只跑结构检查（`workflow-structure`）、红线扫描（`shared-gameplay-redlines`）与 Python 未用名字检查（`python-unused`），约 2 秒，供提交前钩子使用；不跑 Python 回归。`python-unused` 扫 `.agents/**/*.py`（不含 `runs/`）：未用的导入、全部文件里都没被引用的模块级常量、函数、类逐行报出，口径见 [python_unused.py](scripts/workflow_lib/python_unused.py)；确需保留的在定义行末加 `# unused-ok: <原因>` |
| docs | 自动发现的项目技能的结构、引用与元数据检查，Python 回归（`workflow-unit-tests`，见[Python 回归](#python-回归)） |
| code | docs 阶段加完整解决方案构建，检查项目源码是否已纳入生成工程 |
| pre-merge | docs 阶段加红线扫描、Python 未用名字检查、.NET Headless 固定用例和 JSON 回放比较，再脱离 Unity 编译 `MergeAuthority`（它链接客户端的指令编码器源文件）并用编译好的产物跑[部署配置自检](../GameServer/Tests/MergeAuthority/README.md#部署配置预检)（`deployment-config-check`：有场景失败、零条或没有汇总行为 failed，编译未通过为 blocked），最后编译并运行客户端逻辑测试 `GameClientTests`（链接棋盘页界面逻辑与表现任务队列，用假会话、假界面驱动；任一用例失败即 failed）。改这些逻辑文件后可单独运行 `dotnet run --project GameClientTests [-- --filter <用例名片段>]`。红线规则、扫描范围和能否用 `// redline-ok: <原因>` 豁免见 [redlines.py](scripts/workflow_lib/redlines.py) 的规则表 |
| gate | 合并门槛：首步 `worktree-env` 只读检查环境（见[新 worktree 的环境](#新-worktree-的环境)），再跑 pre-merge 全部阶段加 `server-solution-build`、`unity-compile`、`unity-editmode`、`unity-playmode-online`、`unity-workspace`；步骤与判定见[合并门槛的步骤](#合并门槛的步骤) |

`luban test` 是隔离的 standard/lazyload 导表回归：默认客户端与服务端都导，每种模式导出两次并逐端比较产物清单与哈希；`--target client|server` 只测一端。

Unity 编译和测试直接用上表的 MCP/CLI 命令，按任务影响选择模式和筛选器；本工程测试程序集为 `DGame.MergeBoard.PlayModeTests`（PlayMode）和 `DGame.Tooling.Editor.Tests`（Editor）。零用例、全跳过、失败、取消或结果身份与数量不符不能通过。

新增 C# 或 asmdef 后需通过 Unity 导入并更新生成工程，旧解决方案构建成功不能证明新文件已编译。Workflow 没有 DGame 专用资源校验阶段，资源地址与导入设置由上表的 Editor 测试检查；场景、Prefab、序列化与视觉任务需另行取得实际证据。

Editor 操作绑定当前工程的绝对路径，MCP 与 CLI 操作串行；编译、测试和写入前确认唯一目标且 ready，查询与轮询可观察 busy，不得同时启动另一条 Editor 操作。断开、目标不唯一或缺少能力时报告具体 blocked 原因，不使用其他工程代替验证。

### Python 回归

`workflow-unit-tests` 把 `.agents/tests` 按测试类分进程并行跑，实测约 5～6 分半。输入没有未提交的改动、且本仓库任一 worktree 里最近一次输入内容相同的真跑是 passed 时，不再跑，记 passed 并写明引用的 worktree、run-id 与提交；内容按两个提交的文件差异比，被忽略的导表工具和 Python 版本按摘要比。输入范围写在 [checks.py](scripts/workflow_lib/checks.py) 的 `UNIT_TEST_*`：除 `*.md` 和列出的无关目录外都算；测试新读一个无关目录里的文件时，同时把它加进 `UNIT_TEST_INPUTS`。要强制真跑，直接运行：

```powershell
python -X utf8 .agents/scripts/workflow_lib/unittest_parallel.py
```

### 合并前检查与联机验收

`verify --profile pre-merge` 使用 Python 3.11 和 .NET 10 SDK。合并门槛是一条命令 `python -X utf8 .agents/scripts/workflow.py verify --profile gate`，另需 PowerShell 7、本机 MongoDB 和在线的本工程 Editor。Unity 步骤的期限与进程余量读联机脚本旁的规则文件 `GameServer/Tests/MergeAuthority/EditorRules.json`，每次调用的运行目录 `.agents/runs/merge-authority-<guid>/` 留有 `diagnostics.json`，分阶段计数同时并进门槛 `report.json`。每步查什么、何时 blocked 与何时引用已通过的结果见下一节。

### 合并门槛的步骤

步骤写进同一份 Workflow 报告，依次为：

1. `worktree-env`：在 worktree 里只读检查环境文件（主 checkout 直接通过）；缺 `unity.exe` 或 `LubanTools/` 为 blocked，不执行后续步骤；其余缺项只提示。
2. pre-merge 全部阶段。
3. `server-solution-build`：`GameServer/Server/Server.sln` 零错误。
4. `unity-compile`：调 `Run-UnityOnline.ps1 -Mode CompileOnly` 编译并等域重载，取 `codeLoadCount`。退出码 1 为 failed；2（Editor 未连接、不是本工程、活动平台不是 `StandaloneWindows64`、已有测试在跑、有未保存场景、期限用尽）为 blocked。编译 failed 或 blocked 时后两步记 blocked。
5. `unity-editmode`：先 `-Mode PrecheckOnly`，再经项目 CLI 跑全部 EditMode。失败、跳过、零用例或执行数与 `test list` 不符为 failed；`test list` 出错或 `test run` 没有结果为 blocked。
6. `unity-playmode-online`：`-Mode SkipCompile -ExpectCodeLoadCount <第 4 步的值>`，不带过滤，需要本机 MongoDB。代码不是第 4 步那一版为 blocked，所以第 4 步与本步之间不能进 Play；出现 `DGame.MergeBoard.PlayModeTests` 以外的 PlayMode 程序集为 failed；测试没跑完（如 Play 被停掉）为 blocked，原因里写明最后开始的用例。取图目录 `GameUnity/Library/DGame.MergeBoard.Screenshots` 存在时先改名挪开，结束时（含失败和 blocked）挪回，期间又出现同名目录就两份都留；进程被强行终止时来不及挪回，按打印的路径自己改回。
7. `unity-workspace`：比较 Unity 步骤前后的 `git status`，`GameUnity/Assets/` 下已跟踪文件被删为 failed（常见原因见 dgame-dev [asset-import](skills/dgame-dev/references/asset-import.md#导入步骤) 第 0 步的同名图）。

第 4–6 步每次传新的 `-RunDirectory .agents/runs/merge-authority-<guid>`，期限取 `EditorRules.json`（规则文件缺失或损坏时三步都 blocked），结果带每阶段耗时、轮询、查询失败与到期数。除 `worktree-env` 和编译外，一步失败不阻止后续步骤。整体有 failed 为 failed（退出码 1），否则有 blocked 为 blocked（2）。

工作区干净、且与某次通过的门槛（当时工作区也干净，可以在本仓库任一 worktree）相比只改了放行路径时，第 3–7 步记 passed，写明引用的 worktree、run-id 和提交；pre-merge 照跑，其中 Python 回归按[自己的规则](#python-回归)引用。放行路径与例外只写在 [gate.py](scripts/workflow_lib/gate.py) 的 `REUSE_PATHS`、`REUSE_EXCEPTIONS`，没列出的一律真跑；Unity 用例新读放行目录里的文件时，要把它加进例外。

### 后台命令的等待

Bash 前台命令超过约 3 分钟会被转到后台，命令超时设多大都一样；子代理结束回复时它启动的后台命令会被终止、也收不到完成通知。所以预计超过 3 分钟的命令（门槛、全量 `Run-UnityOnline.ps1`）用 `run_in_background` 启动，输出重定向到 `.agents/runs/<run-id>/<名>.log` 并追加 `echo exit=$?`，再前台等待（Bash 默认 120 秒就超时，这条命令显式给 `timeout` 200000），不自建 `sleep` 轮询：

```powershell
python -X utf8 .agents/scripts/workflow.py wait .agents/runs/<run-id>/<名>.log
```

每 5 秒查一次日志里以 `exit=` 开头的行（`exit=0 sec=289`、`EXIT 0` 也认）：出现即打印日志末 20 行和 `已结束 exit=<码>`，以该码返回；到期打印 `未结束；下一条消息只再发一次同一命令（连发会串行）` 并返回 124；`exit=` 后不是整数返回 2。`--timeout` 默认 170 秒，更大的值按 170 算，保证等待本身不被转到后台。日志还不存在时在同一期限内等它出现。不建报告目录、不持锁。

机器忙不忙、谁在跑 Unity 或门槛：`workflow.py host`；等内存用 `workflow.py host --wait [--free 5] [--commit 10]`（单位 GB，到期同样返回 124）。门槛开始与结束的快照在 `report.json` 的 `host`。

### 提交前钩子

仓库没有 CI。本机可以自愿安装 Git 钩子，提交与推送前自动检查；不自动安装，不想要时随时卸载：

```powershell
python -X utf8 .agents/scripts/git_hooks.py install
python -X utf8 .agents/scripts/git_hooks.py uninstall
python -X utf8 .agents/scripts/git_hooks.py status
```

- `pre-commit` 跑 `verify --profile commit`，`pre-push` 跑 `verify --profile pre-merge`（可能超过 3 分钟，Python 回归能引用时明显更短，实测见[开发工具链设计](../docs/design/系统/开发工具链/设计.md)）；都不跑 Unity。非零退出即拦下提交或推送，输出首行是报告目录。
- 钩子写在 `git rev-parse --git-path hooks`（已设 `core.hooksPath` 时用它，脚本不改这项配置），带标记行，记录安装时 Python 解释器的绝对路径；换解释器后重新 `install`。
- 已有不是本脚本写的钩子时 `install` 拒绝覆盖（退出码 2，文件不变）；`uninstall` 只删带标记的钩子。`status` 对两个钩子各报“未安装 / 本脚本安装（解释器路径）/ 其他钩子”。
- 局限：检查的是工作区而非暂存区，未暂存的无关改动也可能让提交被拦。人可以卸载或自行 `--no-verify`；代理不用 `--no-verify` 绕过。

票内只验联机玩法或协议时，在主 checkout 按 [二合联机验收](../GameServer/Tests/MergeAuthority/README.md#unity-离线与联机-playmode) 运行 `Run-UnityOnline.ps1`（可加 `-TestFilter`）：它启动回环 Fantasy 与 MongoDB 夹具，编译 Editor 并执行 `DGame.MergeBoard.PlayModeTests`，要求用例全部通过。缺夹具时联机用例会被跳过，不能算通过。

### 联机夹具数据目录

联机夹具通过时删除本次 MongoDB 数据目录，未通过时保留供排查。历史目录先预览：

```powershell
python -X utf8 .agents/scripts/workflow.py clean-fixture-db [--run <guid> ...] [--keep-latest N]
python -X utf8 .agents/scripts/workflow.py clean-fixture-db [同上参数] --apply
```

预览随时可跑，报告列出候选数、总字节、最早与最新时间、逐个路径与大小和跳过原因。`--run`（可重复）只看 `merge-authority-<guid>` 这几次运行，`<guid>` 为 32 位小写十六进制，找不到的列在 `notFound`；`--keep-latest N` 按目录内文件的最近写入时间保留最新 N 个（列在 `kept`，0 即不保留；apply 时按当时的目录重新计算保留项，预览后又多出的运行会挤掉预览里的保留项）；两者同给时先过滤再保留。预览的“下一步”给出带同样参数的删除命令。范围写死为 `.agents/runs/merge-authority-<32 位小写十六进制>/database`；目录联接、符号链接和运行中 `mongod` 正在用的目录跳过；日志、报告、截图等其他运行记录不动。`--apply` 是删除，每次须用户在对话里确认，`/feature-build` 不授权。查询 `mongod` 进程失败时 blocked、不删除；单个目录删除失败记 failed，其余照删。

### 新 worktree 的环境

```powershell
python -X utf8 .agents/scripts/workflow.py worktree-env
python -X utf8 .agents/scripts/workflow.py worktree-env --apply
python -X utf8 .agents/scripts/workflow.py editor-open
```

环境补齐后由编排者在主会话里用 `editor-open` 打开本线 Editor：先打印全机 Editor 数和空闲内存（只提示），按工程版本启动（已在运行就直接用），打印 PID 和日志路径，再像 `editor-wait` 那样等它稳定；首次导入较久，返回 124 时再发一次。两条命令发现 Editor 停在编译错误上时打印错误并返回 2，改好再重新编译或重开。关 Editor 用 `editor-quit`：等进程真正退出才返回 0；打开的场景或 Prefab 没保存时不退出，打印原因并返回 2；其他资源（ScriptableObject、材质）它不查，先自己存盘。

逐项列出被 gitignore 的环境文件是 present、missing 还是来源缺失，清单写在 [worktree_env.py](scripts/workflow_lib/worktree_env.py)：`unity.exe`、`LubanTools/`、`UserSettings/Layouts/` 从主 checkout（`git worktree list` 第一项）复制，`path_define.{bat,sh}` 由本 checkout 已跟踪的 `path_define_tmp.*` 生成。`--apply` 只补缺、不覆盖已有文件；本线 Editor 运行时（有 `GameUnity/Temp/UnityLockfile`）跳过 Layouts，关闭后再补；来源缺失为 blocked。

项目技能入口按与接入脚本相同的筛选逐个核对 `.claude/skills/<技能名>`：指向本 checkout `.agents/skills/<技能名>` 的链接为 present，不存在为 missing，普通目录为 copy（旧副本），指向别处的链接为 elsewhere。`--apply` 对 missing 建链接（Windows 用 Junction）；elsewhere 只删链接本身再建；copy 先确认是普通目录、不是链接，再删副本目录并建链接。`.claude/skills/` 下不对应任何技能的条目只报告，同名的普通文件、或整个 `.claude/skills` 本身是链接时记为 manual，留给人工处理。

在主 checkout 里运行报告无需补齐。合并门槛在 worktree 里先做同样的只读检查，缺 `unity.exe` 或 `LubanTools/` 时首步 blocked，其余缺项和技能入口问题只提示。

### 代理的 Shell 与文件约定

- **改仓库文件**：先 Read，再用 Write / Edit；相同旧文本用 `replace_all`，各处改法不同就在一条消息里并行发多个 Edit；大批机械替换用脚本的条件见 matt-workflow [「实现子代理须知」](../docs/agents/matt-workflow.md#实现子代理须知)第 4 条。不用 Bash 里的 Python、`sed -i` 或重定向写仓库文件：[Bash 写入守卫](#客户端读取入口)会拦下。Bash 只往 `.agents/runs/` 写临时文件（例外：取图桥与 `compare_shots.py` 输出到 `docs/design/**/基准/`）。被拦就按拒绝原因改用 Edit / Write；误拦合规写法记为守卫缺陷，不换写法绕过。仓库文本统一 LF。
- **改 issue 正文**：`gh issue view N --json body -q .body > .agents/runs/<run-id>/body.md`，用 Edit 改后 `gh issue edit N --body-file <该文件>`。
- **临时文件**写 `.agents/runs/<run-id>/`，用仓库相对路径：Windows Python 打不开 Git Bash 的 `/tmp`。
- **全库搜索**：`rg --hidden --glob '!.git/**' --glob '!.agents/runs/**' -e <模式> <路径>`。不带 `--hidden` 会漏掉 `.agents/`，写在 `--` 之后的 `--glob` 会被当成路径。
- **仓库脚本**用 `python -X utf8` 运行，不加 `-I`（会让 `PYTHONIOENCODING` 失效，中文乱码）。
- **Git Bash**：以 `/` 开头的参数会被改写成 Git 安装路径（如 `--reason "/feature-build …"`），参数值不以 `/` 开头；没有 `bc`，算时长用 `$(( ))`。

## 写入与配置导表

原生 Unity 写入先读取目标，明确工程、命令、输入和影响路径；支持 `dry_run` 时直接预览，无该参数时展示具体变更范围。普通任务内操作使用已有授权，删除、覆盖、设置、依赖、平台和真实构建遵守仓库授权要求。

Luban 生产导表继续使用 preview、approve、apply。审批记录对应一次用户授权：用户在对话中确认，调用 `/feature-build` 时 spec 与 tickets 范围内的导表，或调度代用户确认（`对话 #<issue>`，issue 里注明）；`approve --by` 写触发审批的入口名、`--reason` 写授权来源，可选值见 [Workflow 导表](skills/luban-dev/references/dgame-integration.md#workflow-导表)。范围或输入变化后重新核对授权；所有入口超时后先查询实际状态，不自动重放。

Luban 的 validate/test 使用隔离目录，生产导表见 [luban-dev](skills/luban-dev/SKILL.md)；目标、隔离、审批指纹、逐端失败、退出码与下一步见 [Workflow 导表](skills/luban-dev/references/dgame-integration.md#workflow-导表)。

删除、覆盖、包依赖、ProjectSettings、平台切换、真实构建与发布的授权要求见仓库规则；完成验证不等于获得发布授权。

## 结果与证据

直接 MCP/CLI 交付记录实际入口、目标工程、关键输入、返回结果和未验证项；日常查询无需生成 Workflow 报告。多阶段任务使用任务记录保存证据。Workflow 报告位于 `.agents/runs/<run-id>/`，包含脱敏 `report.json`、`report.md` 和命令证据，目录已忽略提交；命令首行打印报告目录，`report.json` 在每步开始与结束时更新，运行中可读到当前步骤：运行中的步骤与整体 `status` 暂记 `blocked`，以 `finishedAt` 是否为空区分仍在运行，看进度只读 `steps[].name/status`，不整份打印。

| 状态 | 含义 | 整体退出码 |
|---|---|---|
| passed | 本次选定必需阶段均有成功证据 | 0 |
| failed | 命令、业务、测试或结构检查失败 | 1 |
| blocked | 环境、授权、连接或必需阶段缺失 | 2 |
| skipped | 未执行步骤并记录原因 | 必需步骤跳过且无失败时为 2 |

报告不执行缺失阶段，中断报告保持 blocked。CI 保留实际退出码与所需运行报告，不用空测试集使检查通过。交付说明实际检查、未运行项、剩余风险及已有修改是否保留；Pipeline 鉴权信息不能写入报告或分享。

## 客户端读取入口

Codex 与 Claude Code 共同开发，规则、技能和 MCP 各只维护一份内容，两端只是入口不同：

| 内容 | 唯一来源 | Codex | Claude Code |
|---|---|---|---|
| 规则 | 各目录的 `AGENTS.md` | 原生读取 | 同目录 `CLAUDE.md` 只有一行 `@AGENTS.md` |
| 项目技能 | `.agents/skills/<技能名>/` | 原生发现 | `.claude/skills/<技能名>` 目录链接，主 checkout 由接入脚本生成，worktree 由 `worktree-env --apply` 生成 |
| Matt 技能 | 用户级 mattpocock-skills 插件；各入口按路径读仓库内 `.agents/skills/mattpocock/` 副本 | 插件 | 插件 |
| MCP | `unity-cli-mcp`、`luban`、`rider` | `.codex/config.toml` | `.mcp.json`，工具限制写在 `.claude/settings.json` |

- 改 MCP 时两个文件一起改，服务名保持一致；`workflow.py check` 会比对两边的服务名。
- Luban 只开放查询工具：Codex 用 `enabled_tools`，Claude 用 `permissions.deny` 禁用 `generate`、`search_docs`。生产导表走 Workflow 审批。
- `.claude/settings.json` 的 `hooks.PreToolUse` 是 Bash 写入守卫（`.agents/scripts/bash_write_guard.py`），对本仓库 Claude Code 的主对话与子代理生效，Codex 不读、不受影响。规则：Bash 经重定向、`tee`、`sed -i` / `perl -i`、内联 Python 写文件调用往仓库里 `.agents/runs/` 之外写，或起没有输入的交互 Python 时拒绝，原因里给出命中规则（R1–R5）与目标路径；R7（[#376](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/376)）拒绝命令名为 `claude` 且在 `--` 之前带 `-p` / `--print` 的调用（管道、`&&` 链任一段都算），原因指向“全新会话类验收记为用户操作”，`claude` 的其他用法、`--` 之后的参数和参数文本里的 `claude -p` 放行；只判能静态确定的目标，判不准和守卫自身出错都放行。规则细节与样例见 [#156](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/156)「守卫判定」，单测 `.agents/tests/test_bash_write_guard.py`。回退删掉 `hooks` 键。
- 用户级设置与凭据不可读（[#163](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/163)）：`permissions.deny` 的 `Read(~/.claude/settings*.json)`、`Read(~/.claude/.credentials*)` 拦 Read / Grep / Glob（同路径的 Edit / Write 也被拦，改用户级设置由用户自己动手）；守卫 R6 拦 Bash 用 `cat`、`grep`、`rg`、`cp`、输入重定向、`python` / `pwsh` 代码串等读这些文件，或递归搜索 `~/.claude` 及其上级目录。本仓库会话日志与 `memory/` 照常可读；提交说明、`gh` 正文里提到这些路径不拦。
- `rider` 在 Codex 中经 `python -m mcp_proxy` 转接 SSE，需要本机安装 `mcp-proxy`；Claude 直接连 SSE。
- 技能是否自动调用：SKILL.md 的 `disable-model-invocation` 与 `agents/openai.yaml` 的 `allow_implicit_invocation` 保持相反取值。
- Codex 首次打开本仓库时需信任项目，否则不加载 `.codex/config.toml`。

新克隆仓库后在根目录执行一次接入脚本，之后修改技能正文或 `git pull` 都不需要重跑；新增或改名技能目录时再执行：

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/link_claude_skills.ps1
```

脚本是不带 BOM 的 UTF-8，用 PowerShell 7（`pwsh`）运行；Windows PowerShell 5.1（`powershell`）按本机代码页读中文，会报解析错误。脚本为 `.agents/skills/` 下每个含 `SKILL.md` 的目录创建链接（Windows 用无需管理员权限的 Junction），跳过辅助的 skill-creator，遇到已有的非链接目录时拒绝覆盖；worktree 里改用 `worktree-env --apply`，它把旧副本和指向别处的链接换成本 checkout 的链接（见[新 worktree 的环境](#新-worktree-的环境)）。`.claude/skills/` 中的本机链接不提交。
