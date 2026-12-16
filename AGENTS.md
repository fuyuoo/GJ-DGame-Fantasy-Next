# AGENTS.md

请使用中文写提案、回答和所有面向用户的文字（包括过程中的进度短句、收尾摘要和提问）。

本文件是仓库级规则。处理 `GameUnity/**` 时还必须读取并遵守 [GameUnity/AGENTS.md](GameUnity/AGENTS.md)，处理 `GameServer/**` 时还必须读取并遵守 [GameServer/AGENTS.md](GameServer/AGENTS.md)，处理 `GameConfig/**` 或设计配置时还必须读取并遵守 [GameConfig/AGENTS.md](GameConfig/AGENTS.md)。子目录规则补充工程细节，和本文件冲突时以距离目标文件更近的规则为准。

## 适用范围与规范源

- 仓库级配置和工具位于 `GameConfig/` 和 `Tools/`。
- Agent Skills 正文位于 `.agents/skills/`，Claude Code 和 Codex 共用，只维护一份；Claude 的接入方式见 [.agents/README.md](.agents/README.md#客户端读取入口)。
- 二合玩法的目标架构见[二合游戏框架设计](Books/5-指令同步与客户端表现框架.md)，实现前先核对当前工程已有入口与测试。
- 不回滚用户已有改动，不删除与当前任务无关的文件。

## 工作方式

1. 先阅读相关实现和 `git status`，确认已有改动边界及项目开发阶段。
2. 按任务影响范围选择验证方式；跨模块、高风险或多阶段任务先明确目标和验收条件。
3. 按「技能路由」读取对应 skill 的 `SKILL.md` 及必要的 reference。
4. 源码用代码编辑工具修改；Unity 操作使用 Unity CLI 原生 MCP 工具或 `unity command`，入口选择和工程核对见 `unity-cli` 技能。Workflow 按需用于组合验证和配置导表。完成后执行与变更匹配的检查，并报告实际结果、限制和剩余风险。
5. 当 reference 与源码冲突时，使用 `rg` 核对实际签名和调用点，优先信任当前源码，并记录冲突位置。

### 开发线

开发按**开发线**组织：一条线是一个 checkout（主 checkout 或一个 worktree）加它自己的 Unity Editor，线内串行，线与线可以并行。新 worktree 要完整导入和编译 Unity，只在用户确认按线拆分后才建，不为单张票建。

- 线内：同一时间只有一个会话或子代理写代码；只读子代理（调研、评审、巡检）可以并行。Matt 的 `/implement-spec`、`/implement` 等上游流程中的 worktree、并行实现和 merger 步骤一律按 [matt-workflow 实现适配](docs/agents/matt-workflow.md#各步约定) 覆盖。
- 线间：每条线只写自己 spec 范围内的文件；棋盘页 Prefab、Luban 文本与音效行这类多线共用的写入点，按 [matt-workflow 开发线](docs/agents/matt-workflow.md#开发线) 的归属与合入规则处理。
- Unity Editor 的导入、编译、测试和写入在本线 Editor 内串行执行；Unity 操作先以 `editor status` 的 `projectPath` 核对是本线的 `GameUnity`，不连别的线的 Editor。

## 授权边界

- 普通源码、文档和只读检查可按用户任务直接执行。
- 删除文件、覆盖已有配置或资源、修改包依赖、修改 ProjectSettings、切换平台、真实构建、导表写入生产目录、发布、提交或推送前，必须明确目标和范围；已有计划或预览不等于已授权执行。各入口的授权见「Matt 工作流衔接」。
- Unity 写入先明确本工程内的目标、输入和影响范围；支持 `dry_run` 时使用原生命令预览。普通对象、组件及资源操作按用户任务和已有授权直接通过 MCP 或 CLI 执行；删除、覆盖、设置、依赖、平台和真实构建遵守上一条授权要求。使用 Workflow 时才执行其 preview、approve、apply 流程；命令超时后先查询真实状态，不自动重放。
- Luban 生产导表使用 `python .agents/scripts/workflow.py luban preview`、`approve`、`apply`；`validate` 和隔离回归不会写入生产目录。
- 无法连接当前 DGame Editor、缺少工具或测试没有可运行用例时，记录 blocked 和原因，不使用其他工程或旧结果替代。
- Workflow 不自动安装或升级工具，不修改用户级技能、Codex 配置或其他用户级设置。
- 核对读取拦截（Read deny、Bash 守卫）只用被规则覆盖但不存在的探针路径（如 `~/.claude/settings.dgame-probe.json`），不对真实的用户级设置和凭据路径执行读取。
- CLI 的 `confirm` 参数和本地审批记录不能替代用户授权。
- 不读取、不打印用户级配置和任何令牌、密钥，也不写进文件、issue、提交或报告；Claude Code 由项目级 deny 规则与 Bash 守卫兜底（见[客户端读取入口](.agents/README.md#客户端读取入口)）。

同一会话中已经核对过的主题可以复用摘要；只有涉及新主题或发现文档与源码冲突时才重新查询。

工作流、环境版本和验证矩阵见 [.agents/README.md](.agents/README.md)，Unity 命令以当前 MCP 工具描述、CLI 帮助和注册命令为准，Workflow 命令以 `.agents/scripts/workflow.py --help` 为准。任务记录只保留一处：走功能入口的任务以 GitHub issue（spec / ticket）记录目标、验收和决策，验证证据与剩余风险写在对应 issue 或 PR；不走入口的 L4、跨模块、配置导表、Unity 写入、构建和发布类任务使用 [.agents/templates/task.md](.agents/templates/task.md)。L1/L2 小改不记录。

### 技能路由

Claude Code 命中已注册技能时先用 Skill 工具加载，未注册时按共享路径读取。一个任务命中多行时全部读取。技能内相对引用和脚本统一以 `.agents/skills/<技能名>/` 为基准。

| 任务涉及 | 读取 |
|---|---|
| `GameUnity/` 业务代码、UI、场景表现、资源、断网续玩、GM 离线游玩、Unity 热更新 | [dgame-dev](.agents/skills/dgame-dev/SKILL.md)，细分入口见 [GameUnity/AGENTS.md](GameUnity/AGENTS.md) |
| `GameServer/` 认证、会话、Game Scene、持久化、服务端热更新 | [fantasy](.agents/skills/fantasy/SKILL.md)，细分入口见 [GameServer/AGENTS.md](GameServer/AGENTS.md) |
| Fantasy 实体、ECS、协议、消息处理器、服务器间通信、Roaming、HTTP、数据库、分布式运行时；适用于 `GameServer/`、`GameUnity/Assets/Scripts/HotFix/Fantasy-Next.Unity/`、`GameUnity/Assets/Scripts/HotFix/GameLogic/` 和协议工具链 | [fantasy](.agents/skills/fantasy/SKILL.md) 及对应 reference |
| 把 Fantasy 接入新的 .NET 项目或解决方案 | [fantasy-setup](.agents/skills/fantasy-setup/SKILL.md) |
| 新增一条协议消息（定义、导出、两端处理器） | [fantasy-add-message](.agents/skills/fantasy-add-message/SKILL.md) |
| Unity 客户端的连接、推送处理、程序集登记 | [fantasy-unity](.agents/skills/fantasy-unity/SKILL.md) |
| 共享玩法与 Headless：`GameUnity/Packages/com.dgame.shared-gameplay`（Unity 内嵌包，服务端与 Headless 经 `GameShared/` 编译同一组文件）、`GameHeadless/` | 框架设计第 2 节与下方「共享玩法红线」：同一套 C# 指令处理器和只读查询，Headless 用固定输入验证状态与事件；接入某一端时叠加该端技能 |
| 双端联动：登录同步、断线补发、指令确认、快照恢复、跨端热更新 | dgame-dev 与 fantasy 同时读取，加框架设计第 6 节；改协议再读 fantasy-add-message |
| 配置表、Excel、导表脚本、`GameConfig/` 数据、ConfigSystem 排查 | [luban-dev](.agents/skills/luban-dev/SKILL.md)；运行时消费再读 dgame-dev |
| 需要连接 Unity Editor / Player：场景、Prefab、组件、资源、编译、测试、构建预检 | [unity-cli](.agents/skills/unity-cli/SKILL.md)；纯源码或文档任务不连 Editor |
| 新功能或功能变更从想法推进到 spec 与 tickets（用户入口） | [feature-design](.agents/skills/feature-design/SKILL.md) |
| 按已发布 spec 实现、做设计对齐并开 PR 合并到 main（用户入口，新对话） | [feature-build](.agents/skills/feature-build/SKILL.md) |
| 定期维护：跨最近几个 spec 复盘、架构优化、巡检、分诊、处理改进队列后开 PR 合并到 main（用户入口，新对话） | [repo-maintain](.agents/skills/repo-maintain/SKILL.md) |
| 多线并行调度（用户入口，新对话） | [dispatch](.agents/skills/dispatch/SKILL.md) |

### 游戏数据驱动

玩法数值、初始状态、规则参数、业务开关和 GM 快捷项必须通过 Luban 配表，禁止在业务源码中硬编码这些配置及其兜底值。改表或接入消费前读 luban-dev 和 [GameConfig/AGENTS.md](GameConfig/AGENTS.md)，从 `GameConfig/` 的源表入手。

### 共享玩法红线

共享玩法核心由 Unity、Fantasy、Headless 三端执行同一份源码，任何一端结果不同都会触发快照恢复。修改共享核心时：

- 不用 `float`、`double`、`decimal`，不引入定点数库。比例、概率用整数万分比（`10000` = 100%），中间值用 `long`，默认向下取整；需要向上取整时在 spec 写明。多个加成先相加再乘一次。
- 时间只取指令携带的逻辑时间，随机只用存档种子与指令序号派生的整数 PRNG；不读系统时间、`Guid`、`System.Random` 或任何 Unity API（程序集 `noEngineReferences`）。
- 遍历字典和集合先按确定键排序；事件按发生顺序发出；状态摘要覆盖全部玩法状态。
- 规则配置使用共享核心自有的只读类型，由宿主从 Luban 生成表转换；共享核心不引用 Luban、Fantasy 或 UnityEngine。
- 每条规则至少有一组成功和一组拒绝的 Headless 固定用例，进入 `verify --profile pre-merge` 回放比较。

### 任务等级

| 等级 | 判断标准 | 默认动作 |
|------|----------|----------|
| **L1 简单** | typo、注释、日志文案、单行变量改名，且不涉及框架 API、资源路径、事件、配置或工具链 | 可跳过 skill，直接处理 |
| **L2 调用** | 调用已知 API、单模块局部修改 | 读取对应 skill 主题 |
| **L3 功能** | 新功能、跨文件修改、新增资源、事件或模块逻辑 | 读取完整相关 skill；涉及配置先读 `luban-dev` |
| **L4 架构** | 模块设计、系统重构、多模块协作或架构决策 | 读取完整相关 skill 和 reference，并明确验收条件 |

不确定时上调一级。用户明确要求优先于本文件；安全、权限和不可逆操作仍需按项目规则取得相应确认。

## 设计与实现原则

1. **精简界面**（适用于界面和交互任务）：删除多余的标语、说明文字和次要标签。删除后若界面难以理解，应先重新设计布局或信息结构，不用文字堆叠弥补结构问题。迁移来源工程的界面时先按[界面素材与动效](GameUnity/AGENTS.md#界面素材与动效)完整还原，精简改动交用户确认后再做。
2. **兼顾三类体验**：每次修改都要检查以下三项，并在提案、任务记录或评审说明中用 1/2/3 编号呈现；按任务规模决定说明深度。除非任务明确要求，不得破坏当前需求和已有功能：
   1. 用户体验：信息清楚、操作顺畅、反馈及时。
   2. 开发体验：结构清晰、改动易维护、验证路径明确。
   3. AI Agent 使用体验：规则和接口易发现、描述无歧义、执行步骤可验证。
3. **精简技能文档**：技能描述使用简洁、易懂的文字，删除重复和次要内容。删减后若无法理解，应重写信息结构和说明，而不是继续堆叠文字。
4. **保持代码简洁**：优先用清晰、简单、可维护的实现完成需求。先确认底层是否已有容错处理，再决定是否补充；避免无意义的 `try/catch`、`if/return` 和其他冗余代码。
5. **开发阶段不留兼容**：项目处于开发阶段、尚未上线。按新方案直接移除旧代码、历史数据和兼容分支，用新数据验证；当前需求功能仍需通过验收。上线后改为先评估兼容性，再决定迁移或保留策略。

## 通用编码准则

- **先理解再编码**：明确假设、边界和成功标准；存在多种解释时说明取舍。先搜索当前调用点和实现，不把文档或记忆当成 API 保证。
- **保持简单**：只实现请求范围内的最小改动，不为单次使用增加抽象或配置项；不为不可能发生的情况添加复杂错误处理。
- **手术式修改**：只修改与任务直接相关的文件和行，保持现有代码风格。由本次修改产生的未使用导入、变量或函数一并清理；不删除预先存在的无关代码。
- **以目标验证**：修复问题时先确定可复现条件，再用针对性检查确认修复。多阶段任务为每一步指定验证方式；无法验证时明确说明限制。

## Review 重点

- 优先检查可复现的源码 API、路径、签名和文档冲突。
- 重点检查资源与事件生命周期、Luban 模板与生成产物漂移、序列化兼容性以及程序集边界。
- 构建、导表和测试必须报告实际命令、结果、阻塞原因和剩余风险；命令返回成功不等于业务验证通过。
- 写测试和做 Standards 评审前读[编码与评审约定](docs/agents/coding-standards.md)。

## Agent skills

Matt Pocock 的 27 个技能位于 [.agents/skills/mattpocock](.agents/skills/mattpocock)，版本为 `1.3.2`。流程中引用的 Matt 命令一律读取这里的副本，工程操作仍遵循本仓库的规则。

### Issue tracker

GitHub Issues on `fuyuoo/GJ-DGame-Fantasy-Next`（始终传 `-R fuyuoo/GJ-DGame-Fantasy-Next`）。见 [工作项跟踪器](docs/agents/issue-tracker.md)。

### Triage labels

分诊使用五个默认标签。见 [分诊标签](docs/agents/triage-labels.md)。

### Domain docs

单一上下文：根目录 `GLOSSARY.md` 加 `docs/adr/`，设计文档在 [docs/design](docs/design/README.md)。见 [领域文档](docs/agents/domain.md)。

### Matt 工作流衔接

日常用四个入口，各在新对话运行：每个 spec 只走两段，`/feature-design` 从想法推进到已发布的 spec 与 tickets，`/feature-build #<spec>` 串行实现、做设计对齐并开 PR 合并到 `main`；`/repo-maintain` 隔几个 spec 做一次定期维护（复盘、架构优化、巡检、分诊、改进队列，时机见 [matt-workflow「定期维护与改进队列」](docs/agents/matt-workflow.md#定期维护与改进队列)）；多线并行时另加 `/dispatch`，在主 checkout 的 `main` 上调度各条开发线（规则见 [dispatch](.agents/skills/dispatch/SKILL.md)，线会话一侧见 [matt-workflow「调度」](docs/agents/matt-workflow.md#调度)）。入口负责编排和与用户对话。自成一体、读取量大的模块（单张票的实现、复盘、架构探查、发布前评审、全库检索）交给全新上下文的子代理，只传指针、只收摘要；几行就能完成的修正或单条命令由主对话直接做，因为每个子代理都要从头读一遍上下文。内部按原文执行 Matt 的 `/grill-with-docs` → `/to-spec` → `/to-tickets` → `/implement-spec`，定期维护执行 `/retro` 与 `/improve-codebase-architecture`，均读取 `.agents/skills/mattpocock/<命令名>/SKILL.md`。开始 grill、写 spec、拆 ticket、实现或合并功能前，先读 [docs/agents/matt-workflow.md](docs/agents/matt-workflow.md)。

- **授权**：在 `/feature-design` 中确认发布，即授权把设计文档提交并推送到 `main`，只限文档；调用 `/feature-build` 即授权在集成分支上自动提交、spec 与 tickets 范围内的 Luban 生产导表（`luban preview`、`approve`、`apply`），以及推送集成分支、开 PR 到 `main`、在合并门槛满足后合并，并删除合并后的集成分支；调用 `/repo-maintain` 即授权推送定期维护分支、开 PR 到 `main`、在合并门槛满足后合并，并删除合并后的定期维护分支。调用 `/dispatch` 即授权调度代用户：回答各线的判断题和确认请求，包括 feature-design 的发布确认与 feature-build、repo-maintain 的合入时机；代确认包依赖修改、ProjectSettings 修改、切平台、真实构建、内测范围内的补丁投放，以及 feature-build 范围外的生产导表，每次记进 issue（谁、何时、范围），导表审批写 `--by "对话 #<issue>"`，issue 里注明“调度代用户确认”；安排会话把规则改动提交并推送到 `main`。对外公开发布和 [dispatch「职责与边界」](.agents/skills/dispatch/SKILL.md#职责与边界)所列须用户本人的事项除外；调度自己不提交、不推送、不改仓库文件。其他情况不自动提交或推送。
