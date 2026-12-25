---
name: unity-cli
description: 使用本项目 Unity CLI 查询和验证 Editor/Development Player，操作场景、Prefab、组件和资源数据库，执行编译、测试和构建预检。涉及实际 Unity 状态、CLI 安装或连接排查时使用；纯源码或文档任务不连接 Editor。
---

# DGame Unity CLI

## 执行入口

Unity CLI 原生命令通过客户端已加载的 MCP 工具或 `unity command <name>` 调用。MCP 工具已暴露时直接使用其描述与参数，不改用 Bash 调 CLI；客户端按需加载工具时，一次批量加载本次要用的 Unity 工具；等待用状态查询，不用 `sleep`；编译是否成功只看 `script_recompile` / `script_recompile_status` 的 `errors`，`compilationFailed: true` 而 `errors` 为空表示调用前由导入触发的那次编译失败了，带 `since` 游标读 console 的 error 修完再编译，直到 `errors` 为空且 `compilationFailed` 为 false；要看某次操作产生的日志，操作前先取一次 console 游标，之后带 `since`、`level` 和 `tail` 读。先以 `editor_status.projectPath` 核对当前工程。任务需要 CLI 且项目副本缺失时，先按 [unity-cli 操作规程](references/operations.md#安装与验收) 准备 `GameUnity/Tools/unity.exe`，再继续调用。worktree 里 MCP 工具可能连着主 checkout 的 Editor：`projectPath` 不是本线 `GameUnity`，或未暴露对应工具时，改用下面的直接 CLI；Player 使用明确的 `--runtime-path`。

直接 CLI 固定写成 `GameUnity/Tools/unity.exe command --project-path <本线 GameUnity 绝对路径> <分组> <命令>`，例如末尾接 `editor status`；`--project-path` 放在 `command` 之后。`unity.exe` 缺失时按 [版本配置](../../scripts/tool-versions.json) 准备项目副本；完整能力目录用 `pipeline list_commands --detail full`。CLI 不是 Unity Editor 的同名程序。

MCP 工具由客户端配置的 `unity mcp` 服务提供，Pipeline 为原生命令提供描述和参数 Schema；技能不注册工具；Workflow 只有合并门槛 `verify --profile gate` 和单跑 PlayMode 的 `playmode` 经项目 CLI 调编译与测试，其余 Unity 操作不经 Workflow。`agents/openai.yaml` 的自动调用策略用于技能选择，不设置工具优先级。

查询、验证、安装、MCP 接入与 [MuMu 设备](references/operations.md#mumu-设备)统一见 [操作规程](references/operations.md)，按任务读取对应章节。组合验证、CI 和报告按需使用 [项目 Workflow](../../README.md)，Luban 生产导表使用 [luban-dev](../luban-dev/SKILL.md)。

| 操作 | CLI 命令 | MCP 工具 |
|---|---|---|
| 工程与场景查询 | `editor status`、`scene list_open` | `editor_status`、`scene_list_open` |
| 脚本编译、导表或外部写入后刷新（先执行 `AssetDatabase.Refresh`） | `test status` → `script recompile` → `script recompile_status` | `test_status` → `script_recompile` → `script_recompile_status` |
| 等域重载结束：Refresh、`asset_import`、`script_recompile`、进出 Play、切平台、HybridCLR 生成、导表后的刷新之后，先跑它再发下一条 Editor 调用，见[域重载](references/operations.md#域重载) | `python -X utf8 .agents/scripts/workflow.py editor-wait` | 同左（Bash） |
| 测试（`test run` / `test_run` 不触发编译，改代码后先重新编译） | `test list` → `test status` → `test run`。Editor 同步读取本次结果，PlayMode 异步轮询 `test status`；失败详情用 `test status --detail failures --format json` | `test_list` → `test_status` → `test_run`。PlayMode 也阻塞到结束。失败详情直接用左列 CLI 读，MCP `test_status` 取不到。失败只返回 400 和用例名时，按[操作规程](references/operations.md#编译与测试)区分同步与异步取证。上轮失败后 `test_status` 的 400 表示该轮已结束 |
| 界面绑定生成与一致性检查（改界面 Prefab 后必做） | `script eval` 调 `DGame.UIScriptGenerator.GenerateBindings` / `CheckAllBindings` → `script recompile` | `script_eval` 同左 → `script_recompile`；签名与用法见 dgame-dev [ui-patterns.md](../dgame-dev/references/ui-patterns.md#生成器入口) |
| 执行耗时超过 60 秒的菜单（如 `HybridCLR/Generate/All` 约 215 秒） | `editor invoke_menu --path <菜单> --timeout 600` | `editor_invoke_menu` 固定 60 秒超时、没有 timeout 参数，超时返回 504 而菜单仍在执行：不重放，按产物时间戳或 console 游标确认结束；这类菜单是“MCP 已暴露就不改用 CLI”的例外 |
| 读某次运行的日志 | 运行前取 console 游标，之后 `console get --since <游标> --level error` | 同左，`console_get` 带 `since`、`level`；`tail` 限条数不限字符，每条（含 `level=log`）都带堆栈，只确认有无问题时用 `level=warn`，不用大 `tail` 翻全量；按文本取（含测试打的标记）用 `grep -a '<标记>' <日志> \| tail -n 40`，`<日志>` 是本线 Editor 进程命令行的 `-logFile`（PowerShell `Get-CimInstance Win32_Process -Filter "Name='Unity.exe'"` 查），没有 `-logFile` 才是 `$LOCALAPPDATA/Unity/Editor/Editor.log`，多个 Editor 并存时那是别的线的；测试的诊断输出直接写到 `.agents/runs/<run-id>/` |

## 不变量

- 只绑定当前 DGame 工程；导入、编译、测试与写入串行。新操作前核对唯一目标及状态，查询和轮询允许观察忙操作。
- 源码用代码编辑工具修改，对象、序列化与资产用已注册命令；不通过文本写入、任意 eval、菜单或 Scene/Prefab YAML 绕过编辑和授权规则。
- 普通操作按用户任务及已有授权执行；先明确目标和影响范围，支持 `dry_run` 时直接预览，不支持时读取目标并说明变更。删除、覆盖、依赖、设置、平台和真实构建按仓库授权边界处理，`confirm` 不代替用户授权。
- 按命令真实实现核对副作用、`dry_run`/`confirm` 与 Undo 能力，执行后回读目标。超时先检查状态，禁止换入口自动重放写入。
- 编译或测试启动前查询 `test_status`；已有测试运行时等待，不依赖 `editor_status=ready` 判断测试空闲，不取消或覆盖已有测试。
- 异步命令检查触发响应，在调用方设定的总体期限内轮询终态；编译/测试默认每阶段 300 秒，超期报告 blocked/结果未知并保留现场，不自动取消或重放。测试先发现用例，按任务选择模式和筛选器，核对执行数与结果。零用例、全跳过、失败、取消或旧结果不能通过。
- 棋盘页界面逻辑、表现队列和确认账本的断言不连 Editor，用 .NET 工程 `GameClientTests` 验证（`dotnet run --project GameClientTests`），见[验证选择](../../README.md#验证选择)；Unity 测试只补界面与联机部分。
- 连接、命令或必需依赖缺失时报告具体 blocked 原因；任务需要项目 CLI 且副本缺失时先按安装验收流程准备，准备失败后再 blocked。本线 Editor 用 `python -X utf8 .agents/scripts/workflow.py editor-open` 打开，由编排者执行。不自动升级全局 CLI、修改用户配置或借用其他工程。Pipeline 鉴权信息不得输出。

## 权威资料

按任务读取 `GameUnity/Packages/com.unity.pipeline/Documentation~/`：

| 场景 | 包内文档 |
|---|---|
| 连接、鉴权、Player | `connectivity.md`、`runtime-setup.md` |
| 路径、预览、Undo | `safety-and-mutations.md`、`authoring-commands.md` |
| 编译、测试、构建 | `commands/build-and-compilation.md` |
| 资源、对象、Prefab | `commands/assets-and-files.md`、`commands/gameobjects-and-components.md`、`commands/prefabs.md` |
| 截图、场景、设置 | `commands/capture.md`、`commands/scenes.md`、`commands/project-settings.md` |
| 新增项目命令 | `creating-commands.md` |

实时工具描述、CLI 帮助和源码优先于示例。截图需核对真实视图及输出路径，不等于视觉验收；业务框架 API 使用 [dgame-dev](../dgame-dev/SKILL.md)。
