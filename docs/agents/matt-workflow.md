# Matt 工作流：本仓库差异

主流程以 Matt 为准（[ask-matt](../../.agents/skills/mattpocock/ask-matt/SKILL.md)「The main flow」），Matt 命令读 `.agents/skills/mattpocock/<命令名>/SKILL.md`。本仓库把主流程分给三个角色，多线并行时加调度。本页只写与 Matt 不同的地方；各角色技能链接到用得着的小节，不需要通读。领域内容按 AGENTS.md「技能路由」读对应技能。

| 角色 | 入口 | 跑的 Matt 命令 | 产出 |
|---|---|---|---|
| 创意者 | [`/feature-design`](../../.agents/skills/feature-design/SKILL.md) | grill-with-docs →（prototype）→ to-spec → to-tickets | 已发布的 spec 与 tickets |
| 开发者 | [`/feature-build #<spec>`](../../.agents/skills/feature-build/SKILL.md) | implement-spec（每票 tdd，收尾 code-review）→ pr | 功能合入 `main` |
| 清理者 | [`/repo-maintain #<spec>`](../../.agents/skills/repo-maintain/SKILL.md) | retro → improve-codebase-architecture → triage | 清理改动单独 PR 合入 |
| 调度、线主控 | [`/dispatch`](../../.agents/skills/dispatch/SKILL.md)、[`/line`](../../.agents/skills/line/SKILL.md) | 无，本仓库自有 | 多线协调 |

## 入口授权

调用某个入口即授权下列动作，其他情况不自动提交或推送。

- `/feature-design`：用户确认发布，即授权建 spec 与 tickets，并把设计文档提交、推送到 `main`，只限文档。
- `/feature-build`：授权在集成分支上自动提交、spec 与 tickets 范围内的 Luban 生产导表（`luban preview`、`approve`、`apply`），以及推送集成分支、开 PR 到 `main`、合并门槛满足后合并，并删除合并后的集成分支。
- `/repo-maintain`：授权在维护分支上自动提交、推送、开 PR 到 `main`、合并门槛满足后合并，并删除合并后的维护分支。
- `/dispatch`：授权调度代用户确认操作型事项：合入时机，包依赖修改、ProjectSettings 修改、切平台、真实构建、内测范围内的补丁投放，以及 feature-build 范围外的生产导表；每次记进 issue（谁、何时、范围），导表审批写 `--by "对话 #<issue>"`，注明“调度代用户确认”。安排会话把规则改动提交并推送到 `main`。调度自己不提交、不推送、不改仓库文件。
- `/line`：由调度开出，授权出本线入口会话的卡片（用户点开才开）、拍板本线的操作型事项、给入口会话发续跑与同步消息；线主控自己不提交、不推送、不改仓库文件。

## 决策与操作

- **决策型归用户**：grill 提问、spec 与 tickets 的发布确认、发布前评审意见、设计对齐偏差、实现中偏离 spec（范围、行为、验收）、评审判断题、来源取舍、清理者挑哪些候选、新开一条线。AI 带推荐项提问，不自行拍板，也不由调度或线主控代答；用户的决定写进对应 issue。
- **操作型由 AI 定**：怎么做、先后顺序、合入时机、同步、中断接续、选模型，以及「入口授权」里已授权的动作。决定和理由写进对应 issue。
- **须用户本人**：永久删除数据；删除仓库外的用户数据；关闭安全保护；用户账号下的控制台操作；应用访问弹窗；往非测试主机输入密码；真人试玩与真人确认；对外公开发布（正式上架、公开渠道发布、把包或补丁发给受邀测试者以外的人）。

## 固定格式

会话之间和复盘靠这些格式定位，原样使用：

| 格式 | 写在哪 |
|---|---|
| `交接：<入口> #<spec号> [分支]` | 每个入口收尾时在 spec issue 发的评论首行 |
| `基线：<SHA> passed\|failed\|blocked [引用 <PR 或 run-id>]` | feature-build 起点门槛结果的 spec 评论首行 |
| 「另行处理」小节、`工具摩擦：` 行（有才写） | 每张票的证据评论 |
| `上级：<会话名> <会话 id>` | 开会话或转达的消息里，标出上级 |
| `推荐：<做法>（<一句理由>）；其他：<选项>…` | 交给用户或上级的提问 |

## 编排

- 入口是**编排者**：串起流程、向用户提问和汇报。读取量大、自成一体的模块（单票实现、复盘、架构探查、评审、全库检索）交给全新上下文的子代理；几行的修正和单条命令主对话直接做。和子代理只传指针（spec 号、票号、分支、前序提交、技能路径），子代理只回简短摘要，长报告写进 issue 评论或 `.agents/runs/` 并返回路径。
- 一条开发线内，写代码的子代理一次只派一个，提交并经复核后再派下一个；只读子代理可以并行。
- 预计超过 3 分钟的命令（合并门槛、全量联机测试）按 [后台命令的等待](../../.agents/README.md#后台命令的等待) 运行；合并门槛由编排者在主会话后台跑，子代理只修改、提交并回报。

### 模型

开会话和派子代理按下表传模型与 effort：`start_session` 传 `model`（选择器里的完整 id，如 `claude-opus-5-6`）和 `effort`，Agent 传 `model`（`fable`、`opus`、`sonnet`、`haiku`）和 `effort`。用户手动开的会话以选择器为准，与表不符时提醒，不阻止开工。中断续跑沿用原模型。Codex 不适用。

| 会话或环节 | 模型 · effort |
|---|---|
| 调度、线主控 | Opus 5.6 · medium |
| feature-design、repo-maintain 编排者；发布前评审、双轴评审、架构探查子代理 | Opus 5.6 · medium |
| feature-build 编排者；实现票、评审修复、复盘、就地重构子代理 | Opus 5.6 · medium |
| 上一行的子代理改到共享玩法核心、`GameServer/`、协议或热更打包（HybridCLR、YooAsset、底包冻结） | Opus 5.6 · medium |
| 前提核对子代理（跑只读脚本回答引用和范围问题） | Opus 5.6 · medium |
| 只读取数子代理：调度盘点、设计对齐搜旧说法、巡检 | Opus 5.6 · medium |

## 创意者

- **设计文档**：结构和状态见 [docs/design](../design/README.md)。新玩法先在 `docs/design/想法/<名>.md` 建笔记（`status: 草稿`、空 `issue`），grill 结论写回笔记并改为“打磨中”；spec 建好后回填 `issue`、改为“已立项”，建立或更新 `docs/design/系统/<系统>/设计.md`，目录表对应行为“规划”。
- **grill**：先读[框架设计](../../Books/5-指令同步与客户端表现框架.md)和相关系统的 `设计.md`。首轮核对落位层（共享玩法 / GameLogic 表现 / 服务端 Entity·Hotfix）、所属 Scene、通信方式、是否涉及配置表。“核对到的事实”附依据（`文件:行` 或命令）；“不支持 / 不需要”这类否定结论先在 `.agents/runs/` 跑最小实测。本仓库没有独立的策划、美术和数值技能，grill 同时问清规则、界面和数值。收尾前问能否拆成可各自上线的两个 spec：单票验收超过约 8 条或发布前评审建议拆时默认拆开。
- **spec**：在 `/to-spec` 模板外固定加一节**影响与取代**：受影响的系统文档（含下游）；被取代的说法，每行“旧说法 → 新说法”；被取代的入口及其全部调用点（含编辑器菜单、Inspector 按钮），每处归到某张票。Implementation Decisions 注明所属技能和红线；验收每行写环境、验证方式与是否必需。
- **tickets**：切片通常是“协议 → 服务端 Handler → 共享玩法 → 客户端表现”。共享规则加服务端的票与客户端界面还原的票分开：前者用 Headless 固定用例和 MergeAuthority 验收，后者用 PlayMode 和截图。协议导出或 Luban 导表单独成票并前置。需要用户确认或操作的票（草图、手感取舍、装工具、授权改 ProjectSettings 或依赖）排最前，只阻塞依赖其结论的票。改界面脚本或 Prefab 的票带固定验收：`verify --profile commit` 的红线步骤 passed、`CheckBindings` 对本票改动的 Prefab 为空。验收写“某命令无结果”的，起草时先在 HEAD 跑一次。最后一张是**整局验收票**，被其余全部票阻塞；只能在合并门槛里实跑的验收写进 spec 并注明“合并前门槛”。
- **发布前评审**：派只读子代理，只给两份草稿的路径和这份清单：范围边界、失败情况、数值与开关走 Luban、依赖列全、每条验收可观察可运行、发布脚本 `--dry-run` 已通过（它核对测试过滤片段）、其余写死的检查命令已在 HEAD 跑过、所需工具与授权在本机现成（不现成的已拆成前置票）、没有单票同时跨“共享规则加服务端”和“客户端界面还原”、只读脚本能回答的未决项已跑出结果、「影响与取代」完整。意见交用户逐条决定。

## 开发者

- **覆盖 implement-spec**：不为每票建 worktree、不并行、不派 merger。集成分支 `feat/<spec号>-<短名>` 在本线 checkout 从 spec 写明的起点（默认最新 `main`）创建，按 frontier 串行委派全新的实现子代理，票直接提交到集成分支，编排者核对每票的提交范围和证据。`code-review` 与 Claude Code 内置技能同名，只按 `.agents/skills/mattpocock/code-review/SKILL.md` 路径读取。
- **委派正文**只写三行，其余由子代理读下一条：

  ```text
  票据：#N
  前序提交：SHA
  本票注意：差异、依赖证据指针；先读 docs/agents/matt-workflow.md#实现子代理须知
  ```

- **等用户的事**：开工时把本 spec 要用户本人做的事（真机、授权登录、看图）一次列清交给上级，每件写明最晚何时需要、等不到时怎么办；到时按写好的办法继续，不停整条线。清单点名列出要改的规则文件（`AGENTS.md` 等），请用户在本会话直接答复。
- **双轴评审**：每个 spec 只做一次，排在整局验收票之前，按 `code-review` 原文并覆盖四点：评审子代理不受 400 词上限，完整发现写进 spec 评论或 `.agents/runs/` 报告；标准来源固定为[编码与评审约定](coding-standards.md)、[共享玩法红线](shared-gameplay.md)、根 AGENTS「设计与实现原则」「通用编码准则」和改动目录的 AGENTS；Spec 来源用本次 spec issue；本分支改到的文件里的小问题在评审修复阶段直接修，纯风格项和判断题进[改进队列](#改进队列)。评审修复逐项提交，验证并入整局验收。
- **整局验收票**：在集成分支 HEAD 跑 `verify --profile pre-merge` 加本 spec 各票验收列出的用例（PlayMode 合成一次 `-TestFilter`），不跑合并门槛和不带过滤的全量；按 spec 验收逐条列证据，结论只用“已验证 / blocked / 未验证”。没人玩过的“试玩”类、未授权的构建记“未验证”；“全新会话”类记为用户操作，代理不启动 `claude -p` 等嵌套会话。

### 实现子代理须知

1. **位置**：委派给出的 checkout 绝对路径和集成分支，不建分支或 worktree，不 `cd` 到别的 checkout。
2. **领域**：按 AGENTS.md「技能路由」读领域技能。Unity 操作按 [unity-cli](../../.agents/skills/unity-cli/SKILL.md)，只连本线 Editor（`projectPath` 核对），新 worktree 先跑 `workflow.py worktree-env --apply`；导表按 [luban-dev](../../.agents/skills/luban-dev/SKILL.md) 的 preview → approve → apply；协议按 [fantasy-add-message](../../.agents/skills/fantasy-add-message/SKILL.md) 一次导出两端；取图与截图对比按 dgame-dev [asset-import](../../.agents/skills/dgame-dev/references/asset-import.md#导入步骤)。生成产物不手改。
3. **测试**：写测试前读[编码与评审约定](coding-standards.md#测试约束)。只跑本票受影响的用例，命令见 [验证选择](../../.agents/README.md#验证选择) 和[二合联机验收](../../GameServer/Tests/MergeAuthority/README.md#unity-离线与联机-playmode)；不跑不带过滤的全量。票内 `verify` 只用 `--profile commit`，导表后“下一步”提示的 `--profile code` 也不在票内跑，编译以本线 Editor 为准。
4. **改文件与提交**：仓库文件只用 Edit / Write 改，Bash 只往 `.agents/runs/` 写。唯一例外（用户 2026-12-27 确认）：同一改法涉及 5 个以上文件或 20 处以上时，可用放在 `.agents/runs/` 的脚本替换，每处核对匹配次数，跑完看全部差异，把脚本、次数和差异结论写进证据；读取拦截和其他授权照旧。等后台命令用 `workflow.py wait`，不写 `sleep` 循环；其余见 [代理的 Shell 与文件约定](../../.agents/README.md#代理的-shell-与文件约定)。只暂存本票文件，中文提交信息带会话要求的署名，不用 `--no-verify`，做完一个能单独通过提交检查的部分就提交。
5. **收尾**：在票下贴证据评论（命令、结果、耗时、偏差、blocked 原因），勾选有证据的验收项。spec 前提被最小实测推翻时停下回报，不照旧实现；本票造成的退化修好再交，修不了就停下回报。本分支改到的模块里的小问题直接修；其余值得处理的问题写进「另行处理」，脚本、CLI、文档的不便写成 `工具摩擦：` 行（附复发次数与代价）。issue 由编排者关闭。

## 清理者

### 改进队列

置顶 issue [#466](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/466)，正文是清单，格式与轮空规则写在它的正文里。不属于当前票的改进候选都追加到这里，不各开 issue：证据评论里的「另行处理」与 `工具摩擦：`（feature-build 关票时追加）、双轴评审的纯风格项与判断题、清理者未选的复盘与架构候选、验证中的偶发失败。已有开放 issue 的评论到那条 issue。每次维护收尾逐项给出去向。

每条用命令追加，不手改正文（描述用单引号，里面的反引号才不会被 Shell 执行）：

```bash
python -X utf8 .agents/scripts/workflow.py queue add --source "#497" --text '<一句描述，含复发次数与代价>'
```

清单里有疑似同类时它列出候选、不写入、退出码 2：同一问题加 `--same <行号或关键词>`（只给那行补来源，可省略 `--text`），不同问题加 `--new`。`--dry-run` 只预览。命令打印了“新增”或“补来源”，才能在评论里写“已记录”。

维护收尾处理清单：`queue done --row <行号或关键词>… --note '<去向>'` 勾选，其余用 `queue age` 统一轮空加 1，到 3 次自动划掉；留给别的线处理的行加 `--keep`。

## 验证与合并门槛

1. **分层**：票内只验本票改到的部分；整局验收票跑 pre-merge 加本 spec 受影响的用例；全量只由合并门槛跑（[ADR 0001](../adr/0001-full-tests-only-before-merge.md)），门槛只在三处运行：合并前、feature-build 基线引用不到结果时、维护收尾就地重构的等价性核对。
2. **复用**：同一份代码已通过的结果，任何线、任何阶段都直接引用（写报告路径与提交号），不重跑。门槛通过后只改了测试用例、没有碰共用夹具（判定见[失败后的补跑](#失败后的补跑)）时，只重跑改到的用例，其余引用那次门槛。门槛中途被停、代码没变时，引用已通过的步骤，只补跑没出结果的；`gate.py` 只自动引用 passed 的报告，其他状态的在 PR 里手动写明报告路径与提交号。
3. **先归因再重跑**：失败后只重跑失败部分；门槛失败后改了代码的，按[失败后的补跑](#失败后的补跑)。单跑通过且与本次改动无关的记为偶发、追加到改进队列，结论写“通过（偶发 N 条已记录）”。
4. **证据写耗时**：每条验证命令写耗时。

### 合并门槛

仓库暂无 CI。合并前在同步 `main` 后的 HEAD 上运行 `python -X utf8 .agents/scripts/workflow.py verify --profile gate`，结果 passed，或失败项按上面第 3 条归因、或按下一节补跑后判为通过，才合并；blocked 时停下报告。只改文档和工具脚本等 `gate.py` 清单里的路径时，它引用任一 worktree 里通过的服务端与 Unity 步骤；Python 回归的输入没改时引用本 worktree 上次通过的那一次。各步骤与判定见 [合并门槛的步骤](../../.agents/README.md#合并门槛的步骤)。

### 失败后的补跑

门槛失败、修好后，以下条件全部满足时只补跑用例；有一条不满足或拿不准，就跑整轮：

- 失败的那轮所有步骤都跑完，失败项只有 EditMode 或 PlayMode 用例。
- 修复只改了测试用例（`GameUnity/Assets/Tests/`、`GameUnity/Assets/Editor/Tests/`）和 `*.md`。
- 没碰共用夹具：改动处的辅助方法、类没有被别的测试文件用到。

补跑的内容是那轮**全部**失败用例，加改到的测试文件里的全部用例，pre-merge 照跑；PlayMode 用 `Run-UnityOnline.ps1 -TestFilter`，EditMode 用 Unity CLI `test run --mode editor --filter <类名或用例名> --filter-type testname`，输出存进 `.agents/runs/`。还有失败就继续修、再补跑。PR 写失败那轮和补跑的两份报告、两个提交号。

## 开发线

多线并行时，每条线是一个 worktree 加它自己的 Unity Editor；主 checkout 固定在 `main` 给调度用。用户确认按线并行后才建 worktree；spec 正文的「开发线」一节写明所在 worktree、集成分支起点、延后的票或入口、合入顺序、Luban ID 区段。

- **起点**：集成分支从 spec 写明的提交切出（可以是另一条线的集成分支）；新 worktree 先按 [新 worktree 的环境](../../.agents/README.md#新-worktree-的环境) 补齐，打开本线 Editor 完成导入和编译后再派第一张票。首次导入改写的 `Editor/SpineSettings.asset` 不属于本线，还原不提交。
- **延后**：依赖另一条线产出的票或入口在 spec 里标为延后，等那条线合入 `main` 并同步过来后再做。
- **共用写入点**：Luban 多线共用表见 luban-dev [多线共用表](../../.agents/skills/luban-dev/references/operating-guide.md#多线共用表)；`*.prefab`、`*.unity` 的合并见 unity-cli [Prefab 与场景合并](../../.agents/skills/unity-cli/references/operations.md#prefab-与场景合并)；来源素材查重见 dgame-dev [asset-import](../../.agents/skills/dgame-dev/references/asset-import.md#导入步骤) 第 0 步；`GLOSSARY.md` 和设计文档按文本合并、两边都保留。共用工具文件（`.agents/scripts/**`、`GameServer/Tests/MergeAuthority/Run-*.ps1`、流程文档）只由工具链线、维护收尾和调度安排的规则变更修改，功能线不够用时用命令参数临时放宽并记 `工具摩擦：`。
- **合入**：按 spec 写明的顺序；单独合入的线先把最新 `origin/main` 合进集成分支，在同步后的 HEAD 上跑合并门槛。几条线差不多同时可合入时由调度安排**合跑**：最后合入的线把 `origin/main` 和其余各线都合进来，只跑一次门槛；通过后按顺序连续合入，各 PR 写同一份报告。

### 调度

三层会话：调度（同一时间只有一个）→ 每条线一个线主控 → 线主控安排的入口会话，入口会话内部交子代理。用户只和调度对话。开会话由用户确认：线主控由调度在用户确认后开；入口会话由线主控出卡片，用户点开即开。调度与线主控的职责见各自技能，入口会话一侧只有四条：

1. **台账**：置顶 issue [#467「调度台账」](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/467)，首行是当前调度；入口会话开工先读，已登记的事不再问；只有调度改它。
2. **上级标记**：线主控的上级是调度，入口会话的上级是本线线主控；与台账首行不一致时以台账为准。
3. **提问转发**：带上级标记的会话，把“向用户提问、由用户决定”的步骤改为用 SendMessage 按推荐项格式发给上级，发完结束本回合等回复；发送失败时问用户。
4. **同步与合入**：上级通知同步 `main` 时，在当前票提交后、派下一张票前同步；合入等上级通知。

## 进度与交接

- **一个入口一个会话**：做完不在同一会话接着跑下一个入口。上下文过长时由自动压缩接续，压缩后按下一条现查状态。
- **接续**：任何阶段都小步提交；接手或中断后现查分支、工作区和票状态，从最近一次提交接着做，不回滚。子代理因网络、API 或额度中断时，编排者在主会话用 SendMessage 续跑原子代理（编排者自己是子代理时新派一个，正文列出半成品）；中断前启动的后台命令先读日志末尾的 `exit=` 行，已结束就用结果。续跑只用于中断接续，新一轮工作派新子代理。
- **computer-use 只在主会话用**，用法见 unity-cli [computer-use](../../.agents/skills/unity-cli/references/operations.md#computer-use)。
- 用户给出 SSH 或服务别名时当场只读核对，不通就当场说，不带着未核对的入口派票。

## 规则放哪里

任何角色新增或修改规则、经验之前，先查 Matt 原文是否已经覆盖，覆盖了就不写；然后按下表放：

| 新内容 | 放哪里 |
|---|---|
| 所有角色都必须遵守、出错代价大的：授权、决策归属、共享玩法红线、数值走 Luban、合并门槛、固定格式 | `AGENTS.md`，或本页对应小节 |
| 某个角色和 Matt 流程不同的地方 | 本页该角色的小节；角色技能只放指针 |
| 只在某个领域用得到的（Unity、导表、界面、协议、服务端） | 对应领域技能的 reference，例如“内容放 Prefab”在 dgame-dev `ui-patterns.md` |
| 环境、Shell、Workflow 命令 | `.agents/README.md` |
| 多种做法都行的、AI 本来就会的、某次事故的经过 | 不写；事故编号和代价记在 issue |

经验只记固定做法：本项目特有、AI 推不出来、做错会白干一轮。加一条规则时，同时删掉或合并一条被取代或重复的旧条文；规则只写做法。
