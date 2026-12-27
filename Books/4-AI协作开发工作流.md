# AI 协作开发工作流

[← 3-8 · Fantasy-Next 服务端与双端协议](3-8-Fantasy-Next服务端与双端协议.md) · [手册目录](../README.md#books) · [返回首页 →](../README.md)

从仓库根目录开始。先核对 `git status --short`，再找一个真实调用点：例如要改窗口，先同时打开窗口手写分部类、生成绑定和对应 Prefab。这样能在提案前确定改动属于源码、资源还是生成输入，也能为验收选对入口。

## 从需求到证据

```mermaid
flowchart TD
    A["确认目标、开发阶段与不可改范围"] --> B["读取根与两端的 AGENTS.md，确定任务等级"]
    B --> C["按主题读 SKILL.md 和 reference"]
    C --> D["用 rg 核对源码、配置与调用点"]
    D --> E{"涉及单独授权的写入？"}
    E -->|是| F["明确目标、输入和影响范围，取得确认"]
    E -->|否| G["按现有授权实施"]
    F --> G
    G --> H["按影响选择文档、代码、Editor 或导表验证"]
    H --> I{"证据来自当前工程且满足验收？"}
    I -->|是| J["交付改动、命令、结果与剩余风险"]
    I -->|可修复| D
    I -->|环境或用例阻塞| K["记录 blocked、原因与恢复条件"]
```

Codex 与 Claude Code 共用 [AGENTS.md](../AGENTS.md)、[.agents/skills](../.agents/skills) 和同一组 MCP，只维护一份内容。两个客户端从不同入口读取同一套规范，对照表见[客户端读取入口](../.agents/README.md#客户端读取入口)：

- **Codex**：直接读取根目录的 `AGENTS.md`，从 `.agents/skills/` 发现技能。
- **Claude Code**：读取根目录的 [CLAUDE.md](../CLAUDE.md)，它只有一行 `@AGENTS.md`；技能通过 `.claude/skills/` 目录链接发现，主 checkout 由接入脚本生成，worktree 由 `worktree-env --apply` 生成。

根规则适用于整个仓库；涉及 `GameUnity/**` 时还要读[工程规则](../GameUnity/AGENTS.md)；涉及服务端读 [GameServer/AGENTS.md](../GameServer/AGENTS.md)，协议跨端时两份都读。冲突时以离目标文件更近的规则为准。同一会话已核实的事实可复用；当前源码和 reference 冲突时，报告双方位置并按源码执行。

| 任务 | 读哪个技能 | 最小可复核证据 |
| --- | --- | --- |
| 程序集、模块、UI、资源、事件和热更 | [dgame-dev](../.agents/skills/dgame-dev/SKILL.md) | 源文件、真实调用点、跨层边界；运行态变更再取本工程 Editor 证据。 |
| Excel、schema、Luban 模板、生成物及消费 | [luban-dev](../.agents/skills/luban-dev/SKILL.md) | 注册表、字段分组和真实产物；生产导表区别于隔离校验。 |
| Editor、场景、Prefab、截图、编译和测试 | [unity-cli](../.agents/skills/unity-cli/SKILL.md) | 本次连接的 projectPath、场景与命令终态；截图还要检查可读性。 |

| 编辑共享技能 | [skill-creator](../.agents/skills/skill-creator/SKILL.md) | 描述、路由、示例与当前源码一致。 |
| Scene、FTask、协程锁、数据库 | [fantasy](../.agents/skills/fantasy/SKILL.md) | 配置中 Scene type、程序集初始化与 Handler 对应。 |
| 新 .NET 工程接入 | [fantasy-setup](../.agents/skills/fantasy-setup/SKILL.md) | TargetFramework、NuGet 引用、入口顺序。 |
| 增加或修改协议 | [fantasy-add-message](../.agents/skills/fantasy-add-message/SKILL.md) | Outer/Inner 源、两端生成物、对应处理器。 |
| Unity 热更注册、订阅与回收 | [fantasy-unity](../.agents/skills/fantasy-unity/SKILL.md) | GameClient 初始化、连接和池化快照的真实调用点。 |

遇到「Gate 能登录，但建房回包没有变化」，先用 `fantasy-add-message` 核对协议与双方 Handler，再用 `fantasy-unity` 看 RoomNetMgr / RoomDataMgr 的复制与派发。没有必要重新搭服务。

## 分级与授权

| 等级 | 例子 | 开始前要做什么 |
| --- | --- | --- |
| L1 | 拼写、注释、局部日志文字 | 确认不涉及 API、配置或路径后可直接改。 |
| L2 | 单模块调用既有接口 | 读对应主题、查签名，明确局部验收方式。 |
| L3 | 跨文件功能、新事件或资源 | 读完整相关技能，配置先读 Luban；说明各阶段如何验证。 |
| L4 | 模块设计、重构、跨模块架构决定 | 读技能与参考资料，记录目标、授权、技术决策和剩余风险。 |

功能开发每个 spec 走 `/feature-design` → `/feature-build`（含合入 `main`）→ `/repo-maintain #<spec>`（维护收尾，改动单独开 PR）三步，多条开发线并行时由 `/dispatch` 调度，约定见 [matt-workflow](../docs/agents/matt-workflow.md)，记录写在 GitHub issue 与 PR；不走入口的跨模块、L4、配置导表、Unity 写入、构建与发布类任务使用[任务模板](../.agents/templates/task.md)。评审写清三点：1. 使用者能否完成目标；2. 后续开发者到哪里维护和验证；3. Agent 能否按明确的入口复现。不要回滚任务开始前已有的工作。

普通源码、文档和只读检查可按任务执行。删除、覆盖已有配置或资源、变更依赖或 ProjectSettings、切平台、真实构建、生产导表、提交推送与发布必须明确目标和范围并获得相应授权。技术参数 `confirm` 和审批文件不等于用户授权；执行超时先查询实际状态，不自动重放。不要把鉴权材料写进文档、终端回显或报告。

## 配置 AI 客户端：Codex / Claude Code

| 客户端 | 启动命令 / 形态 | 仓库规范入口 | 官方文档 |
| --- | --- | --- | --- |
| Codex CLI | `codex` | `AGENTS.md` | [Codex CLI 指南](https://developers.openai.com/codex/cli/) |
| Claude Code | `claude` | `CLAUDE.md` → `AGENTS.md` | [Claude Code 官方文档](https://docs.anthropic.com/en/docs/claude-code/overview) |

任选一个客户端，从 **DGame 根目录**开始。首次进入会话时，用同一个只读问题确认工作目录和读取权限：“请报告当前仓库根目录，并找出 Workflow 注册 `verify` 子命令的文件和行号，不修改文件。”结果应指向 [.agents/scripts/workflow.py](../.agents/scripts/workflow.py)。

### 1. Codex CLI

采用 npm 安装时，先在个人开发机准备好 Node.js 和 npm。打开 **DGame 根目录**的终端，依次安装、确认版本、登录并启动：

```powershell
npm install -g @openai/codex
codex --version
codex login
codex
```

也可跳过 `codex login`，在首次启动时按提示登录。已安装并登录的开发机只需运行 `codex`；其他安装方式见[官方 CLI 仓库](https://github.com/openai/codex)。

### 2. Claude Code

在个人开发机按系统选择一条原生安装命令；安装方式以 [Claude Code 官方文档](https://docs.anthropic.com/en/docs/claude-code/overview)为准：

- Windows PowerShell：`irm https://claude.ai/install.ps1 | iex`
- macOS / Linux：`curl -fsSL https://claude.ai/install.sh | bash`

新开终端，在 **DGame 根目录**执行：

```sh
claude --version
claude
```

首次启动前在根目录执行一次 `pwsh -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/link_claude_skills.ps1` 注册项目技能，再按提示登录。会话通过 [CLAUDE.md](../CLAUDE.md) 导入 `AGENTS.md`；用上面的只读查询确认能读到本仓库的源码。

### 3. 使用 cc-switch 统一管理配置（可选）

需要切换个人供应商时，从 [cc-switch 官方 Releases](https://github.com/farion1231/cc-switch/releases) 下载对应平台的发行包。在侧栏选择 **Codex** 或 **Claude Code**，点 **+** 选择预设或填写有权使用的配置，再点“启用”。

切换后，重启 Codex 使配置生效；Claude Code 无需重启。详见[上游中文说明](https://github.com/farion1231/cc-switch/blob/main/README_ZH.md)。

cc-switch 不是 DGame 的运行依赖。账号与密钥只留在本机，不写入仓库；项目工作流不会替用户安装、升级工具或改写个人配置。

## Unity：原生 MCP 与直接 CLI

已加载原生 MCP 时，用 `editor_status` 的 `projectPath` 确认是当前 `DGame/GameUnity`，再用 `scene_list_open`；不要按服务名称猜工程。未暴露对应工具时使用项目 CLI。下面的只读命令从仓库根目录执行，不要求保存或打开另一个工程：

```powershell
$taskCli = (Resolve-Path 'GameUnity/Tools/unity.exe').Path
$taskProject = (Resolve-Path 'GameUnity').Path
& $taskCli --version
& $taskCli command --project-path $taskProject editor status --format json --no-log-proxy
& $taskCli command --project-path $taskProject scene list_open --format json --no-log-proxy
```

- 首次使用或入口变化时对照[固定版本](../.agents/scripts/tool-versions.json)；能力以本项目注册命令、帮助和[包内说明](../GameUnity/Packages/com.unity.pipeline/Documentation~)为准。未连上当前工程时不要用另一个 Editor 顶替。
- 普通对象/组件写入先读目标并说明范围，支持 `dry_run` 则预览。Editor 写入、编译、导入和测试串行。不要直接用文本改 Scene/Prefab YAML 或 `.meta`。
- 编译前 `test status`，再 `script recompile` → `script recompile_status`。测试先 `test list` 发现用例，确认空闲才 `test run`，再查 `test status` 的本次身份、数量、终态。零用例、全部跳过或只得到启动响应，不能报通过。
- 截图显式指定工程外临时目录或文档图片目录；先核对场景，再检查渲染内容。如果进入 Play Mode，采集后 `editor.playmode stop`，回读 `editor status`。详细参数见[操作规程](../.agents/skills/unity-cli/references/operations.md)。

## Workflow：按影响选择验证

[workflow.py](../.agents/scripts/workflow.py) 是组合验证、合并门槛与 Luban 导表审批入口；只有合并门槛 `gate` 和单跑 PlayMode 的 `playmode` 经项目 CLI 调 Unity 编译与测试，日常 Unity 操作直接用 MCP / CLI。从根目录执行，依赖 Python 3.11+；.NET SDK 和生成解决方案按 profile 准备。

```powershell
python .agents/scripts/workflow.py check
python .agents/scripts/workflow.py verify --profile commit
python .agents/scripts/workflow.py verify --profile docs
python .agents/scripts/workflow.py verify --profile code
python .agents/scripts/workflow.py verify --profile pre-merge
python .agents/scripts/workflow.py verify --profile gate
python .agents/scripts/workflow.py luban test
```

| 入口 | 能证明什么 |
| --- | --- |
| `check` | 项目工作流结构和引用检查。 |
| `commit` | 结构检查、红线扫描加 `.agents/` 下 Python 未用名字检查（约 2 秒），可选 pre-commit 钩子跑它，安装见 [.agents/README.md](../.agents/README.md)。 |
| `docs` / `code` | docs 检查项目技能并运行 Python 回归；code 再构建生成的完整解决方案。docs 不会全量核对 Books 的链接或图片。 |
| `pre-merge` / `luban test` | pre-merge 叠加红线扫描（共享玩法四条，加测试反射读私有成员、规则配置硬编码兜底两条）、Python 未用名字检查、Headless 固定用例和 JSON 回放比较、部署配置自检；luban test 是隔离的 standard/lazyload 导表回归。Unity 编译和测试用 MCP/CLI 直接执行。 |
| `gate` | 合并门槛：首步 `worktree-env` 只读检查环境（worktree 里缺 `unity.exe` / `LubanTools` 即 blocked），再跑 pre-merge 全部阶段，加 `Server.sln` 构建、Unity 编译、全部 EditMode 和联机 PlayMode 全量，见 [合并门槛](../docs/agents/matt-workflow.md#合并门槛)。 |

### 双端验证按问题选择

```powershell
dotnet build GameServer/Server/Server.sln --nologo
$taskProject = (Resolve-Path GameUnity).Path
$taskCli = (Resolve-Path GameUnity/Tools/unity.exe).Path
& $taskCli command --project-path $taskProject test list --mode PlayMode
& $taskCli command --project-path $taskProject test status
# 先确认已发现匹配的测试且无其他运行，再按当前命令帮助调用 test run。
```

`DGame.MergeBoard.PlayModeTests` 是二合离线与联机 PlayMode 测试的程序集筛选名。生成的 csproj 或 Library 的 DLL 不代表当前 checkout 实际有测试；检查 Editor 的 `test list`，零用例标为 blocked。服务端 build 只证明 Main / Entity / Hotfix 编译；有开发数据库时再按[启动手册](1-快速开始与编辑器工具.md)运行 `-m Develop`，再用测试账户验证真正的 KCP 登录。

<a id="luban"></a>

### Luban：从校验到生产写入

先用 `python .agents/scripts/workflow.py luban validate` 校验或 `luban test` 做隔离导出。需要写生产产物时选择单一模式，默认客户端与服务端一起导出，`--target client|server` 只导一端，顺序如下；替换变量为**本次**的计划、审批文件、入口名和授权来源。审批记录对应一次用户授权：用户在对话中确认，调用 `/feature-build` 时 spec 与 tickets 范围内的导表，或调度代用户确认（`对话 #<issue>`，issue 里注明）；`--by` 写触发审批的入口名、`--reason` 写授权来源，可选值见 [Workflow 导表](../.agents/skills/luban-dev/references/dgame-integration.md#workflow-导表)。

```powershell
python .agents/scripts/workflow.py luban preview --mode lazyload
# 审阅本次计划，确认有对应的用户授权后：
python .agents/scripts/workflow.py approve --plan $plan --by $entry --reason $authSource
python .agents/scripts/workflow.py luban apply --plan $plan --approval $approval
```

`approve` 是顶层子命令；没有 `luban approve`。计划绑定导表输入与本次目标生产输出的逐文件哈希（不含 HEAD 和其他路径）、工程及期限；变化后重新预览和取得授权，blocked 消息会列出变化的路径。apply 通过即退出码 0，按输出的下一步提示刷新并编译 Editor。交付时标明本次报告位置（默认 `.agents/runs/`）、实际通过的阶段和未运行内容；详见[验证矩阵](../.agents/README.md)。

| 容易误判的信号 | 真正的验收条件 |
| --- | --- |
| Editor 显示 ready，或返回一个测试任务 ID | 核对目标工程，再查本次测试的终态、执行数和结果。 |
| docs profile 通过，新增专题就一定没有断链 | 新增手册要单独检查相对路径、图片与锚点；技能检查不覆盖全部产品文档。 |
| 手头已有 preview 或 approval 文件 | 确认本次输入、范围和授权来源；旧审批不能授权新计划。 |

### 把“可以编译”和“功能跑通”分开记录

这个只读探针可以在已加载工程程序集的独立上下文做编译检查，或在已进入首屏时由调试代码调用。前者验证 C# 签名；只有后者能告诉你当前窗口状态。不要为验证一个文档片段把脚本塞进 Assets。

```csharp
using GameLogic;

public static class FirstScreenCheck
{
    public static bool Visible() =>
        GameModule.UIModule.GetWindow<MainLoginUI>()?.IsVisible == true;
}
```

<details>
<summary>标准任务记录填写范例：修改一个多语言按钮</summary>

| 模板字段 | 填写示例（用本次事实替换） |
| --- | --- |
| 标识、负责人、状态 | `YYYYMMDD-locale-caption`；填写实际负责人；状态从 planned 到 validating，满足验收才 complete。 |
| 目标 / 验收 | 指定场景与 Prefab；同一按钮在 CN 和 EN 下分别显示经确认的两条译文，重新打开窗口后仍正确。 |
| 1. 用户体验 | 切语后已打开的按钮立即刷新；其它按钮与导航保持可用。 |
| 2. 开发体验 | 说明静态 Binder 或动态 `G.R` 二选一的理由、配置源及维护者；不要给同一 Text 安排两套写入者。 |
| 3. Agent 体验 | 记录真实菜单、TextID、工程路径、可重放检查及通过条件。 |
| 范围与授权 | 列出允许改动的文件、输入、目标及不允许动的资产。生产导表、构建等须单列授权来源（用户确认，生产导表也可以是 `/feature-build` 调用）；未获授权写“未执行”。 |
| 决策与证据 | 记录开发阶段、选择及原因。分别填写源码/编译、表验证、Edit Mode 预览、Play Mode 切语的实际命令、输出与本次报告路径。截图另作目检。 |
| 剩余风险 | 例如“只验过编辑器；目标平台字体回退和远端补丁未测”。写明补证条件和下一位负责人，缺少必需证据时保留 blocked。 |

</details>

---

[← 3-8 · Fantasy-Next 服务端与双端协议](3-8-Fantasy-Next服务端与双端协议.md) · [手册目录](../README.md#books) · [返回首页 →](../README.md)
