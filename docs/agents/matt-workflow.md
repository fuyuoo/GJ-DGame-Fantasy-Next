# Matt 工作流：本仓库约定

每个 spec 走两段：[feature-design](../../.agents/skills/feature-design/SKILL.md)（想法 → 已发布的 spec 与 tickets）和 [feature-build](../../.agents/skills/feature-build/SKILL.md)（串行实现 → 设计对齐 → PR 合并到 `main`）；合入后由 [spec-retro](../../.agents/skills/spec-retro/SKILL.md) 在另一个 worktree 复盘，不挡下一个 spec。架构优化、巡检、分诊和改进队列由 [repo-maintain](../../.agents/skills/repo-maintain/SKILL.md) 隔几个 spec 集中做一次（见[「定期维护与改进队列」](#定期维护与改进队列)），多线并行时另有 [dispatch](../../.agents/skills/dispatch/SKILL.md)（调度）和 [line](../../.agents/skills/line/SKILL.md)（线主控，见[「调度」](#调度)），本文件是它们共用的仓库约定。Matt 命令读取 `.agents/skills/mattpocock/<命令名>/SKILL.md`。每一步的领域内容仍按 AGENTS.md「技能路由」读取。授权规则见[「入口授权」](#入口授权)。

## 入口授权

调用某个入口即授权下列动作，其他情况不自动提交或推送。

- `/feature-design`：确认发布，即授权把设计文档提交并推送到 `main`，只限文档。
- `/feature-build`：授权在集成分支上自动提交、spec 与 tickets 范围内的 Luban 生产导表（`luban preview`、`approve`、`apply`），以及推送集成分支、开 PR 到 `main`、在合并门槛满足后合并，并删除合并后的集成分支。
- `/repo-maintain`：授权推送定期维护分支、开 PR 到 `main`、在合并门槛满足后合并，并删除合并后的定期维护分支。
- `/spec-retro`：授权把只改 `*.md` 的复盘改进提交到复盘分支、推送、开 PR 到 `main`、在合并门槛满足后合并，并删除合并后的复盘分支。
- `/dispatch`：授权调度代用户确认操作型事项：feature-build、spec-retro、repo-maintain 的合入时机，包依赖修改、ProjectSettings 修改、切平台、真实构建、内测范围内的补丁投放，以及 feature-build 范围外的生产导表，每次记进 issue（谁、何时、范围），导表审批写 `--by "对话 #<issue>"`，issue 里注明“调度代用户确认”；安排会话把规则改动提交并推送到 `main`。决策型事项（设计、偏离 spec、评审判断题、挑选候选等）和须用户本人的事项不代答，清单见 [dispatch「职责与边界」](../../.agents/skills/dispatch/SKILL.md#职责与边界)；调度自己不提交、不推送、不改仓库文件。
- `/line`：由调度开出，授权出本线入口会话的卡片（用户点开才开）、转达提问与通知、给入口会话发续跑消息；判断题与确认请求一律上交调度，线主控自己不提交、不推送、不改仓库文件。

## 编排约定

各入口是**编排者**：串起流程模块，向用户提问、汇报和取得决定；有调度时见[「调度」](#调度)第 3 条。自成一体、读取量大的模块（单张票的实现、复盘、架构探查、发布前评审、全库检索）交给全新上下文的子代理；几行就能完成的修正或单条命令由主对话直接做，因为每个子代理都要从头读一遍上下文。与子代理的沟通用**指针**（spec 号、ticket 号、分支名、前序提交、模块技能路径），不复述指针已能取到的内容。子代理只返回简短摘要，长报告写进 issue 评论或 `.agents/runs/` 下的报告并返回路径。主代理复核时读 `git show --stat`、证据评论和报告路径，不整段读 diff。

Bash 前台命令超过约 3 分钟会被转到后台，命令超时设多大都一样；前台派出的子代理和用户直接启动的会话也不例外（#216 链路实测 17 次，都在约 180 秒）。子代理结束回复时，它启动的后台命令会被终止、也收不到完成通知，所以预计超过 3 分钟的命令统一这样等：输出重定向到 `.agents/runs/<run-id>/<名>.log` 并在末尾追加 `echo exit=$?`，用 `run_in_background` 启动；再前台发 `python -X utf8 .agents/scripts/workflow.py wait <log>` 阻塞等待（每次最多 170 秒），退出码 124 且末行是 `未结束，再发一次同一命令` 就照做，直到末行出现 `已结束 exit=<码>`（用法见 [.agents/README.md](../../.agents/README.md#后台命令的等待)）。除此之外不自建 `sleep` / `ping` 轮询。全量 `Run-UnityOnline.ps1` 和合并门槛 `verify --profile gate` 都远超 3 分钟，属于这类（实测耗时只记在[开发工具链设计](../design/系统/开发工具链/设计.md)）。

编排者在主会话时，合并门槛由编排者在主会话后台跑、靠完成通知，属于上面“单条命令由主对话直接做”；子代理只修改、提交并回报，门槛结果由编排者贴证据（#291 评审修复子代理自己等门槛，`wait` 12 次、约 31 分钟）。

一条开发线内，写代码的子代理一次只派一个，等它提交并经主代理复核后再派下一个；只读子代理可以并行。线与线之间的并行见「开发线」。只有写入配置源目录（`GameConfig/`）或生成产物目录的子代理才与导表冲突：Luban 审批指纹只覆盖导表输入与生产输出，取图、文档、运行报告等其他路径的写入不影响 approve / apply。

### 模型

开会话和派子代理都按下表传模型与 effort：`start_session` 传 `model`（模型选择器里当前版本的完整 id，如 `claude-opus-5-5`）和 `effort`，Agent 传 `model`（`fable`、`opus`、`sonnet`、`haiku`）和 `effort`，比本会话高档也照表传。用户手动开的会话以选择器为准：入口开头用会话工具查本会话的模型，与表不符时提醒用户切换，不阻止开工。中断续跑沿用原子代理的模型。Codex 没有这两个参数，不适用。

| 会话或环节 | 模型 · effort |
|---|---|
| 调度 | Fable · high |
| 线主控；feature-design、repo-maintain 编排者 | Opus · high |
| 发布前评审、双轴评审、架构探查子代理 | Opus · high |
| feature-build、spec-retro 编排者；实现票、评审修复、复盘、就地重构子代理 | Sonnet · high |
| 上一行的子代理改到共享玩法核心、`GameServer/`、协议或热更打包（HybridCLR、YooAsset、底包冻结） | Opus · high |
| 前提核对子代理（跑只读脚本回答引用和范围问题） | Sonnet · medium |
| 只读取数子代理：调度盘点、设计对齐搜旧说法、巡检 | Haiku · medium |

## 各步约定

- **设计文档**：结构和状态定义见 [docs/design](../design/README.md)。grill 新功能前，先读[框架设计](../../Books/5-指令同步与客户端表现框架.md)和相关系统的 `设计.md`，判断该放在哪里。从某条 `想法/` 笔记开始 grill 时，结论写回这篇笔记，`status` 改为“打磨中”。spec 的 issue 建好后：回填想法笔记的 `issue`，`status` 改为“已立项”；在 `系统/<系统名>/` 下建立或更新 `设计.md`；在目录表里加一行或修改这一行，状态“规划”。
- **grill**：推荐答案先依据对应技能 reference 给出。首轮核对落位层（共享玩法 / GameLogic 表现 / 服务端 Entity·Hotfix）、Entity 所属 Scene、通信方式（Outer·Inner / Address / Roaming）、是否涉及配置表；已有依据明确且与当前工程一致的直接引用，只追问缺失或冲突。“核对到的事实”每条附依据（`文件:行` 或命令）；“不支持 / 没有选项 / 不需要某模块”这类否定结论，先在 `.agents/runs/` 隔离目录跑最小实测再写。迁入来源表现时，循环、显隐、数量这类事实按 dgame-dev [asset-import.md](../../.agents/skills/dgame-dev/references/asset-import.md) 「特效迁入」读来源实例的覆盖项后再写进核对到的事实。同时问清规则、界面和数值：本仓库没有独立的策划、美术和数值技能，grill 承担它们的提问。收尾前问一次能否拆成可各自上线的两个 spec；一个 spec 以约 5 张票为宜，但张数服从单票规模：单票验收超过约 8 条或发布前评审建议拆时默认拆开，不以张数为由不拆。
- **spec**：按 `/to-spec` 原文起草，固定加一节**影响与取代**：
  - 受影响的系统文档：`docs/design/系统/<系统>/` 列表，包括依赖它的下游系统。
  - 被取代的说法：每行“旧说法 → 新说法”。设计对齐按这张表搜全库。
  - 被取代的入口：新入口取代旧入口时，用 `rg` 列出旧入口的全部调用点（含编辑器菜单、Inspector 按钮），每处归到某张票。新增红线时，搜旧说法直接用红线正则扫 `docs .agents/skills Books`，不另写同义正则。

  Implementation Decisions 注明所属技能和红线；测试接缝选可实际运行的 Headless 固定用例、Unity PlayMode、`dotnet build` 或 `GameServer/Tests`。验收每行写明环境、验证方式与是否必需。
- **tickets**：按 `/to-tickets` 原文起草。纵向切片通常是“协议 → 服务端 Handler → 共享玩法 → 客户端表现”；每张 ticket 注明所需技能和验证命令，验收把 spec Testing Decisions 里属于本票的场景名和断言点逐条列出。一张票同时含“共享规则加服务端”和“客户端界面还原”时拆成两张：规则票以 Headless 固定用例和 MergeAuthority 验收，表现票以 PlayMode 和截图验收。协议导出或 Luban 导表单独成票并前置。需要用户确认或操作的票（草图、手感取舍、安装工具或模块、授权修改 ProjectSettings 或依赖）排在最前，只阻塞真正依赖其结论的票；起草时逐条核对验收所需的工具、模块和授权在本机是否现成；界面还原票还要核对来源工程能否运行取图。改界面脚本或 Prefab 的票固定带一条验收：“SCAN（`verify --profile pre-merge` 的红线规则 `ui node lookup by path`）对本票改动的文件无结果，`CheckBindings` 对本票改动的 Prefab 为空”（`verify --profile commit` 的红线步骤会全库扫这条规则，passed 即无结果，不另写扫描脚本；入口用法见 dgame-dev [ui-patterns.md](../../.agents/skills/dgame-dev/references/ui-patterns.md#生成器入口)）。验收里写“某命令无结果”的，起草时在当前 HEAD 先跑一次，把范围收到只剩本票要改的命中；引用基准图编号前先打开该图，确认画面与验收描述一致。最后一张固定为整局验收票，被其余全部 ticket 阻塞；只能在合并门槛里实跑的验收（门槛全量、只改文档复用这类）写在 spec 验收里并注明“合并前门槛”，由合入时的门槛报告给证据，各票只验本票改到的部分（见[「验证原则」](#验证原则)）。
- **发布前评审**：spec 和 tickets 都起草完后，派一个只读子代理，只给两份草稿的路径和本条清单，不提供创作过程。逐项检查：目标与范围之外是否清楚；规则边界和失败情况是否写全；数值与开关是否走 Luban；依赖的系统、协议与配置是否列出；spec 与各票的每条验收是否可观察、可运行；验收中写死的检查命令是否已在当前 HEAD 跑过、命中都属于本票，引用的基准图是否与描述的画面一致（抽看）；来源表现的事实（循环、显隐、数量）是否核对过来源实例的覆盖项（抽看）；验收所需的工具、模块和授权在本机是否现成（可只读探测），不现成的是否已拆成需用户操作的前置票；核对读取拦截的验收与命令是否只用不存在的探针路径、不读真实用户级设置与凭据路径；是否有单票同时跨“共享规则加服务端”和“客户端界面还原”；是否有票挂了只能在合并门槛里实跑的验收；未决项里只读脚本就能回答的引用和范围问题是否已跑出结果并写进 spec；「影响与取代」是否完整，被取代入口的调用点是否列全。意见交给用户逐条决定，采纳的改回草稿。
- **实现适配**：本段覆盖上游 `/implement-spec` 的 worktree、并行实现、任务模板及 merger 步骤，也覆盖其中“动手工作（含调试）一律交给子代理”和“评审问题统一交一个子代理修”两句，委派范围按上面的「编排约定」。集成分支 `feat/<spec号>-<短名>` 从 spec 写明的起点（默认最新 `main`）在本线 checkout 创建，按 frontier 串行委派全新上下文的实现子代理，票直接提交到集成分支。没有独立分支需要合并，由主代理核对每票的提交范围、工作区和验收证据，不再派合并代理。Standards / Spec 独立双轴评审保留，排在整局验收票之前；`code-review` 与 Claude Code 内置技能同名，只按 `.agents/skills/mattpocock/code-review/SKILL.md` 路径读取，不经 Skill 工具。
- **双轴评审**：每个 spec 只做一次，在整局验收票之前；评审修复逐项提交，不单独跑 pre-merge 或全量，由整局验收票一起验证。按 `code-review` 原文执行，覆盖四点。① 两个评审子代理不受原文 400 词上限限制：完整发现写进 spec 评论或 `.agents/runs/` 下的报告，只返回路径和按严重程度排序的摘要（每条一句）。② 标准来源固定为[编码与评审约定](coding-standards.md)、[共享玩法红线](shared-gameplay.md)、根 AGENTS 的「设计与实现原则」「通用编码准则」和改动涉及目录的 AGENTS，不再搜全库；`pre-merge` 已扫描的红线不重复检查。③ Spec 来源直接用本次的 spec issue 号。④ 本分支刚引入或改到的模块里的小问题在评审修复阶段直接修，“模块”按本分支 diff 触及的文件算，同文件里的既有缺口也算；判断题只收改与不改都说得通的取舍。纯风格项和判断题不开 issue，追加到[改进队列](#定期维护与改进队列)。评审子代理先看 `git diff --stat`，再按文件分段读 diff，单段控制在 25 KB 以内。

## 开发线

每条线都是一个 worktree；主 checkout 固定在 `main` 给调度用，不作为线。用户确认把几个 spec 按线并行后才建新 worktree；每条线在对应 spec 正文的「开发线」一节写明：所在 worktree、集成分支起点、延后的票或入口、合入顺序、Luban ID 区段。

- **起点**：集成分支从 spec 写明的提交切出（可以是另一条线的集成分支），首次打开本线 Editor 完成导入和编译后再派第一张票。基线按 [feature-build](../../.agents/skills/feature-build/SKILL.md) 第 1 步引用或补跑。
- **新 worktree 的环境**：被 gitignore 的环境文件新 worktree 里没有，打开本线 Editor 前运行 `python -X utf8 .agents/scripts/workflow.py worktree-env --apply` 补齐，清单在命令里；它也逐个核对 `.claude/skills/` 下的项目技能入口，把旧副本和指向别的 checkout 的链接换成本 checkout 的链接，改完后新开的会话才读到本线的技能（用法见 [.agents/README.md](../../.agents/README.md#新-worktree-的环境)）。首次导入时 Editor 会改写部分 `.spriteatlasv2` 和 `Editor/SpineSettings.asset`，这些改动不属于本线，还原，不提交。
- **延后**：依赖另一条线产出的票或入口，在 spec 里标为延后，等那条线合入 `main` 并把 `origin/main` 合进本线后再做。
- **共用写入点**：
  - Luban 界面文本、音效等多线都加行的表，各线只用 spec 分到的 ID 区段。源表是 xlsx，合不了：后合入的线以 `main` 的表为准。各票证据按表列出本票加的登记行与数据行，统一写“主键 + JSON”，多文件或多 Sheet 的表（如 TbTextConfig）还要写 `--target`，否则重放会落进缺省位置；变基后在 `main` 的表上用 `table register` / `row add` 原样重跑（同内容跳过，冲突会列差异，见 luban-dev [operating-guide](../../.agents/skills/luban-dev/references/operating-guide.md#row-add---添加数据行)）；生成产物也不手工合并，重跑后重新走 preview → approve → apply。
  - `*.prefab`、`*.unity` 由 Unity Smart Merge 合并（`.gitattributes` 的 `merge=unityyamlmerge`，驱动是 [unity_yaml_merge.sh](../../.agents/scripts/unity_yaml_merge.sh)）。本机配置一次，所有 worktree 共用：`git config merge.unityyamlmerge.driver "bash .agents/scripts/unity_yaml_merge.sh %O %A %B %P"`。两边改的是不同对象或字段时自动合好，git 输出里应有 `unity_yaml_merge:` 行；只有 `Auto-merging` 说明按文本合并了，用 `git check-attr merge -- <路径>` 查规则是否生效。合并后在本线 Editor 打开 Prefab 核对，重新生成 UI 绑定（`_Gen.g.cs`）并跑 `CheckBindings`；`*_Gen.g.cs` 冲突时取任一边，再在本线 Editor 重新生成。同一字段两边都改时 git 报冲突，文件保留我方版本、没有冲突标记，不能直接 `git add`：以对方版本为准（`git checkout --theirs`，变基时是 `--ours`），在本线 Editor 里重做自己的改动。代码文件正常合并。
  - 来源素材：几条线可能迁入同一来源文件或同名文件，迁入前按 dgame-dev [asset-import.md](../../.agents/skills/dgame-dev/references/asset-import.md#导入步骤) 第 0 步查别的线：同路径同内容复用它的 `.meta`，同名不同内容的图本线改名。新 worktree 首次导入和变基后的导入里，`SpritePostprocessor` 按无扩展名文件名去重，会直接删掉 `UIRaw/Atlas` 下正在导入的同名图（只打一条 LogError）；`git status` 出现 `GameUnity/Assets/` 下的 ` D` 行多半是它：恢复被删的图，把本线那张改名。合并门槛的 `unity-workspace` 步骤会把这类删除判为 failed。
  - `GLOSSARY.md`、设计文档按文本合并，两边都保留。
  - 共用工具文件（`.agents/scripts/**`、`GameServer/Tests/MergeAuthority/Run-*.ps1`、本页等流程文档）只由工具链线、定期维护、复盘（spec-retro，只改流程文档）和调度安排的规则变更修改，功能线不改其默认值和时限；不够用时用命令参数（如 `-TimeoutSeconds`）临时放宽，并在证据里记「工具摩擦：」（#279 在功能线改了三处期限，变基时与工具链线冲突，全部作废）。
- **合入**：按 spec 写明的顺序，各线由 feature-build 第 3 步合入。后一条线合入前先按其第 1 条把最新 `origin/main` 合进集成分支，在同步后的 HEAD 上跑合并门槛。
- **联机测试**：`Run-Isolated.ps1` 与 `Run-UnityOnline.ps1` 每次用随机端口和临时 MongoDB，多条线可以同时跑，但会互相抢 CPU，单次时长会变长。

### 调度

两条以上开发线并行时分三层会话：**调度**（[dispatch](../../.agents/skills/dispatch/SKILL.md)，同一时间只有一个）→ 每条线一个**线主控**（[line](../../.agents/skills/line/SKILL.md)）→ 线主控按顺序安排的**入口会话**（feature-design、feature-build、spec-retro、repo-maintain），入口会话内部按「编排约定」交子代理。用户只和调度对话：派任务、问进度、做决定都找它。开会话是用户控制的大节点（应用也只在用户的回合里允许开会话）：线主控由调度在用户确认后开；入口会话由线主控在自己的会话里出卡片，调度提醒用户去点，点开即确认，开出的入口会话挂在线主控下面。调度与线主控的职责以各自技能为准，本节只写入口会话一侧：

1. **台账**：置顶 issue [#467「调度台账」](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/467)，首行是当前调度。线主控和入口会话开工先读它，已登记的事不再问用户；只有调度改它。
2. **上级标记**：开会话或转达时，消息里带一行 `上级：<会话名> <会话 id>`：线主控的上级是调度，入口会话的上级是本线线主控。调度与台账首行不一致时以台账为准。
3. **提问转发**：带标记的会话，把技能里“向用户提问、由用户决定”的步骤改为用 SendMessage 发给标记里的上级，写成 `推荐：<做法>（<一句理由>）；其他：<选项>…`，发完结束本回合等回复。发送失败（会话不存在、已归档）时问用户。
4. **同步与合入**：上级通知同步 `main` 时，在当前票提交后、派下一张票前把 `origin/main` 合进集成分支；合入等上级通知（feature-build 第 3 步第 4 条）。

## 短委派

实现子代理正文只写三项，其余引用本页「实现子代理须知」：

```text
票据：#N
前序提交：SHA
本票注意：差异、依赖证据指针；先读 docs/agents/matt-workflow.md#实现子代理须知
```

前台子代理的返回就是完成信号，不另设完成标记文件。编排者自己是被派出的子代理时，经 SendMessage 续跑的子代理没有完成信号，要续做就新派前台子代理。

## 进度与交接

- **一个入口一个会话**：每个入口在新会话里运行，做完不在同一会话接着跑下一个入口。会话上下文超过约 300k 时，先在 spec 下写换会话评论（第一行 `换会话：<入口> #<spec号> <分支>`），再开新会话用同一入口命令接续，入口按分支、票状态和这条评论判断走到哪一步。新会话开不了、只能由已有会话接着跑时，转达方请用户先在该会话输入 `/compact`（代理自己执行不了）；不等压缩就开工的，读取量大的步骤一律交子代理，主对话只留编排与复核。
- 按新阶段结果、阻塞和下一步汇报；等待时说明条件。长回执归档，只返回本轮数量、终态和失败摘要。
- 任何阶段（实现、评审修复，以及主对话做的设计对齐、定期维护）都小步提交，做法见「实现子代理须知」第 8 条。接手或中断后现查分支、工作区和票状态，从最近一次提交接着做，未提交的部分按工作区现状接续，不回滚。完成后只留结果与证据指针，历史保留在 issue / PR 或原报告。
- 子代理因网络、API 错误或额度用尽中断时不回滚：先现查编译、`CheckAllBindings`、脏场景与 Prefab Stage。自洽后，编排者在主会话里用 SendMessage 续跑原子代理（#266 链路 5 次都接续成功）。续跑只用于中断接续：换底包、换版本号等新一轮工作派新子代理，正文给上一轮证据评论与场景表的指针（#291 续跑原子代理重做一轮，上下文 150k → 418k）；编排者自己是子代理时，新派一个子代理在半成品上接续，正文列出半成品文件。中断前启动的后台命令（全量、门槛）通常照常跑完：接续时先读其日志末尾的 `exit=` 行和报告，已结束就用结果，不重跑（#382 两次）。
- computer-use 只在主会话用：子代理里 `request_access` 会超时，鼠标动作第一步就被判为 user interrupt（#267 两次）。授权按 exe 完整路径申请，例如 `C:\Program Files\Unity 2022.3.62f3\Editor\Unity.exe`；写 “Unity” 会解析成别的已装版本。多线 Editor 同版本时，只操作标题含目标工程名的窗口。
- 用户给出 SSH 或服务别名这类访问入口时当场只读核对（如 `ssh -o BatchMode=yes <别名> true`），不通就当场告诉用户，不带着未核对的入口派票（#283 因别名未配置 blocked 重跑 1 次）。
- 入口收尾的交接评论（`交接：…`，见各入口）和换会话评论的第一行都是固定格式，供下一个入口和复盘定位。

## 实现子代理须知

每个实现子代理开始前读本节。

1. **位置**：本线 worktree 的当前集成分支，不建 worktree 或新分支。读写一律以委派正文给出的 worktree 绝对路径为根，不 `cd` 到主 checkout；拼绝对路径时核对含 `.claude\worktrees\<线名>` 一段（#388 漏这一段误写主 checkout 3 次）。
2. **Editor**：复用已核对的 MCP 或项目 CLI；首次或目标、连接变化时按 [unity-cli](../../.agents/skills/unity-cli/SKILL.md) 核对，`projectPath` 必须是本线的 `GameUnity`。`GameUnity/Tools/unity.exe` 被 gitignore，新 worktree 里没有，项目 MCP 也就起不来：先运行 `workflow.py worktree-env --apply` 补齐（见「开发线 · 新 worktree 的环境」），再用 CLI 带 `--project-path <本线 GameUnity 绝对路径>`。Editor 操作串行。编译是否成功只看 `script_recompile` 的 `errors`（`compilationFailed: true` 而 `errors` 为空的含义见 unity-cli）；要看某次操作的日志，先取 console 游标，之后 `console_get` 带 `since`，不用 `tail` 翻旧日志。用 `script_eval`、读 console、取测试失败详情或清理场景前，先读 unity-cli 的对应 reference：非 Play 时访问运行时单例留下脏场景、console 回包过大、`test_status` 失败只回 400 等坑已写在那里（#326 链路复发 5 次）。
3. **导表**：按 [luban-dev](../../.agents/skills/luban-dev/SKILL.md) 的 preview → approve → apply 执行，不手改生成产物。
4. **协议**：按 [fantasy-add-message](../../.agents/skills/fantasy-add-message/SKILL.md) 改协议源文件并一次导出两端，不手改生成产物。
5. **证据**：按改动内容取证；写测试前读[编码与评审约定](coding-standards.md#测试约束)，其中最常违反的一条：规则测试用受控配置，期限、次数等可调值用测试自建的规则文件或 `edit_rules`，预期从受控值推导，不读 `EditorRules.json` 等生产配置推字面值（#398 评审 H1、H2）。`Run-Isolated.ps1` 和 `Run-UnityOnline.ps1` 用 `pwsh.exe` 运行，命令行见[二合联机验收](../../GameServer/Tests/MergeAuthority/README.md#unity-离线与联机-playmode)；`Run-Isolated.ps1` 和带 `-TestFilter` 的 `Run-UnityOnline.ps1` 前台运行，命令超时设到上限（Claude Code 为 600000 毫秒），预计超过 3 分钟时按「编排约定」后台运行并用 `workflow.py wait` 等待。
   - 共享玩法、规则、配置：`python .agents/scripts/workflow.py verify --profile pre-merge`（含红线扫描、Headless 固定用例与 JSON 回放比较、MergeAuthority 编译、客户端逻辑测试 `GameClientTests`）。
   - 工具链（`.agents/`）：票内只跑受影响的测试模块（`python -X utf8 -m unittest discover -s .agents/tests -p "test_<模块>.py"`，在仓库根运行；迭代时加 `-k <类名或用例名片段>` 只跑相关用例）加 `verify --profile commit`；全部单测由 pre-merge 与「合并门槛」跑。核对读取拦截（Read deny、守卫 R6）只用被规则覆盖但不存在的探针路径（如 `~/.claude/settings.dgame-probe.json`），不对真实设置或凭据路径执行读取：守卫判不准或自身出错时放行，内容会进会话日志。
   - 服务端：`dotnet build GameServer/Server/Server.sln --nologo` 零错误；涉及合并权威时加跑 `GameServer/Tests/MergeAuthority`。
   - 客户端：棋盘页界面逻辑、表现队列或确认账本的改动先跑 `dotnet run --project GameClientTests [-- --filter <用例名>]`（不开 Unity）；Unity 编译成功后跑测试；界面或表现改动加真实 Play 截图。票内迭代和每票收尾都只跑受影响的用例（PlayMode 用 `Run-UnityOnline.ps1 -TestFilter "A|B"`，片段覆盖验收列出的全部用例名；EditMode 用 `test run --filter`）；改 `GameLogic/UI/MergeBoard/` 下的代码或棋盘页 Prefab 的票（`OnlineMergeBoardTests` 也打开同一窗口），再加上受影响测试类里的相关用例，改到共用测试辅助时用 `rg` 查它的全部调用方，过滤片段覆盖每条调用用例（#410 改 `TrackFlightsWhileShooting` 漏跑 5 条，到评审才补）。哪张票都不跑不带过滤的全量；全量与失败后的重跑见[「验证原则」](#验证原则)。作为证据的截图放到 `.agents/runs/<run-id>/`，在 ticket 写明关键图的路径（`gh` 不能上传图片）；取图用 PlayMode 的 `CaptureSettled` / `CaptureSequence`，收集、并排、放大、拼图和像素差用 `.agents/scripts/compare_shots.py`，不临时写脚本（用法见 dgame-dev [asset-import.md](../../.agents/skills/dgame-dev/references/asset-import.md#导入步骤) 导入步骤 5）。
6. **等待与界面**：任何预计超过 3 分钟的命令或等待（构建、部署、Editor 状态）都按「编排约定」第 2 段的写法：日志末尾 `exit=`、`run_in_background` 启动、前台 `workflow.py wait <log>` 等待；不开 Monitor，不写裸 `until` / `sleep` 循环（#288 未按此写，15 次被转后台，纯等待约 14M 缓存读取）。computer-use 只在主会话可用（见「进度与交接」），需要点界面或关模态框时停下回报主代理。
7. **改文件**：源码和文档（包括本票刚 Write 出来的文件）先用 Read 读，再用 Write / Edit 改。一处改动牵动多处时：相同的旧文本用 Edit 的 `replace_all` 一次改完；各处改法不同就在一条消息里并行发多个 Edit；本票新建、全文还在上下文里的文件，改动散布全文时整份重新 Write。仓库文件一律用 Write / Edit 写（末尾追加时以最后一段原文作 `old_string` 并原样保留），多处改动不用 Bash 里的 Python、`sed -i` 或重定向批量改：守卫会拦下，白费一轮（#369 被 R4 拦 5 次）。Bash 只往 `.agents/runs/` 写临时文件；例外是取图桥与 `compare_shots.py` 直接输出到 `docs/design/**/基准/` 的图与 dump。被拦就按拒绝原因改用 Edit / Write，误拦合规写法时记为守卫缺陷，不换写法绕过（规则见[客户端读取入口](../../.agents/README.md#客户端读取入口)）。仓库文本统一 LF（`.gitattributes`），不需要处理 CRLF。改 issue 正文：`gh issue view N --json body -q .body > .agents/runs/<run-id>/body.md`，用 Edit 改后 `gh issue edit N --body-file <该文件>`。临时文件写 `.agents/runs/<run-id>/` 并用仓库相对路径（目录不存在时先 `mkdir -p`），Windows Python 打不开 Git Bash 的 `/tmp`。全库搜索用 `rg --hidden --glob '!.git/**' --glob '!.agents/runs/**' -e <模式> <路径>`：不带 `--hidden` 会漏掉 `.agents/`，写在 `--` 之后的 `--glob` 会被当成路径。仓库自有脚本用 `python -X utf8` 运行，不加 `-I`（`-I` 会让 `PYTHONIOENCODING` 失效，中文输出乱码）。Git Bash 没有 `bc`，算时长用 `$(( ))`；`TZ=Asia/Shanghai date` 不生效，记本地时间用不带 `TZ` 的 `date`；以 `/` 开头的参数会被改写成 Git 安装路径（如 `--reason "/feature-build …"`），参数值不以 `/` 开头。
8. **提交**：只暂存本票文件，提交信息用中文，末尾带当前会话要求的署名。不用 `--no-verify` 绕过提交前钩子（[提交前钩子](../../.agents/README.md#提交前钩子)）；被拦就按报告修好再提交。小步提交：每做完一个能单独通过提交检查的部分就提交，多项修复逐项提交，不攒到最后；适用阶段与中断接续见「进度与交接」。
9. **收尾**：在 ticket 下用中文贴证据（命令、结果、偏差、blocked 原因）；勾选 ticket 正文里已有证据的验收复选框，每个勾选项对应证据评论里的一项；验收里列出的测试场景逐条给出对应的测试名，勾不上的项不勾，在评论写明原因。spec 前提与参考文档或源码冲突时先跑最小实测，被推翻就停下回报主代理，不记进「另行处理」后照旧实现。本分支刚引入或改到的模块里的小问题（几行到一张票内）在本票直接修，不算「另行处理」；本票改动相对旧实现或 spec 的退化（如出错路径不再兜底）修好再提交，修不了就停下回报，不写成“已知缺口”交出去，最终回报里的偏差与证据评论一致；其余值得处理的问题写进证据评论的「另行处理」小节。脚本、CLI、技能文档的不便也写在这里，以「工具摩擦：」开头，附本链路内的复发次数与代价（时间或调用次数），去向见「定期维护与改进队列」；这一行必写，没有就写「工具摩擦：无」（#392–#394 漏写，复盘从日志里才找到）。issue 由主代理关闭；关闭前正文未勾的 `- [ ]` 应为 0，留有未勾项时在评论写明转到哪张票。

## 定期维护与改进队列

- **改进队列**：置顶 issue [#466](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/466)，正文是清单，格式与轮空规则写在它的正文里。不属于当前票的改进候选都追加到这里，不各开 issue：证据评论里的「工具摩擦：」与「另行处理」（feature-build 关票时追加）、双轴评审的纯风格项与判断题、架构候选、复盘候选、验证中的偶发失败。同一问题已在清单里的只在那一行补来源；已有开放 issue 的评论到那条 issue 并写来源票。
- **复盘**：每个 spec 合入后由 `/spec-retro #<spec号>` 单独做，在 spec 下留 `复盘：` 评论；只改 `*.md` 的规则改进当场开 PR 合入，其余候选进改进队列。
- **定期维护**：由 `/repo-maintain` 在定期维护分支 `maintain/<YYYYMMDD>` 上做，处理改进队列、架构优化、巡检、分诊。自 `main` 上最近一次定期维护合入起已合入 3 个 spec，或改进队列未处理项达到 10 项，先到者到期。到期不阻止新 spec 开工；没有调度时由 feature-build 合入后的汇报提醒（见其第 3 步）。计数现查，不另记：

  ```bash
  # 最近一次定期维护（maintain/ 分支）合入以来已合入的 spec 数（按 spec 号去重，一个 spec 分几次合入只算一个）
  git fetch origin && git log origin/main --merges --first-parent --format=%s | sed -n '/\/maintain\//q;p' | grep -oE 'from fuyuoo/(feat|codex)/[0-9]+' | grep -oE '[0-9]+$' | sort -un | wc -l
  # 改进队列未处理项
  gh issue view 466 -R fuyuoo/GJ-DGame-Fantasy-Next --json body -q .body | grep -c '^- \[ \]'
  ```

## 验证原则

票内、整局验收和合并前各验一层，同一结果不重复跑。用例写法（含前置状态直接构造）见[编码与评审约定](coding-standards.md#测试约束)。

1. **分层**：票内只验本票改到的部分（写法见「实现子代理须知」第 5 条）；整局验收票跑 `verify --profile pre-merge` 加本 spec 受影响的用例；全量（全部 EditMode 加不带过滤的 `Run-UnityOnline.ps1`）只由「合并门槛」跑（[ADR 0001](../adr/0001-full-tests-only-before-merge.md)），门槛只在三处运行：合并前；feature-build 基线引用不到结果时；定期维护就地架构优化的等价性核对。代价：过滤测不到的跨类回归到合并前才发现，返工落在合并前。
2. **复用**：同一份代码已通过的验证结果，任何线、任何阶段都直接引用，证据写报告路径与提交号，不重跑。只改 `*.md` 时门槛引用上次的服务端与 Unity 步骤（第 3–7 步，见「合并门槛」末段）。
3. **先归因再重跑**：失败后先归因，只重跑失败部分（PlayMode 用 `-TestFilter` 单跑失败用例），不整轮重跑。单跑通过且与本次改动无关的记为偶发，追加到[改进队列](#定期维护与改进队列)，结论写“通过（偶发 N 条已记录）”；单跑仍失败或与本次改动有关的，修好后单跑失败用例与修复影响到的用例。
4. **耗时可见**：证据写每条验证命令的耗时；全量与门槛里超过 20 秒的用例在证据里列出（逐例耗时在运行目录的 `results-<段号>.json`）；一张票的验证合计超过 30 分钟时写明原因。
5. **规则不膨胀**：在流程与规范文档（本页、技能、AGENTS.md、coding-standards 等）加一条规则时，同时删掉或合并一条被取代或重复的旧条文；事故编号、次数和代价写在 issue，规则只写做法。

## 整局验收票

- 排在双轴评审及其修复之后。验收项只有两类：本 spec 的验证通过、spec 验收逐条有证据；替换旧说法归 feature-build 的设计对齐。
- 关闭前在集成分支 HEAD 上跑 `verify --profile pre-merge`（超过 3 分钟，按后台写法运行），加本 spec 各票验收列出的用例及其受影响测试类里的相关用例（PlayMode 合成一次 `-TestFilter`）；不跑合并门槛，也不跑不带过滤的全量（见「验证原则」）。同一 HEAD 上已通过的结果直接引用。
- 按 spec 验收逐条列证据（测试名、截图、运行报告），结论只用“已验证 / blocked / 未验证”，写回 spec issue。
- “试玩”类验收没有人玩过就记“未验证”；自动运行和理论推断不能替代。未授权的构建记未验证。
- “全新会话”类验收（如新会话首次加载设置）记为用户操作，写进给用户的操作清单；代理不启动 `claude -p` 等嵌套会话。

## 合并门槛

仓库暂无 CI，[feature-build](../../.agents/skills/feature-build/SKILL.md) 第 3 步（定期维护与复盘时为 [repo-maintain](../../.agents/skills/repo-maintain/SKILL.md)、[spec-retro](../../.agents/skills/spec-retro/SKILL.md)）合并前在同步 `main` 后的 HEAD 上本地执行一条命令，结果 passed（退出码 0），或失败项按[「验证原则」](#验证原则)第 3 条归因后判为通过，才合并：

```powershell
python -X utf8 .agents/scripts/workflow.py verify --profile gate
```

步骤写进同一份 Workflow 报告，依次为：

1. `worktree-env`：在 worktree 里只读检查环境文件（主 checkout 直接通过）；缺 `unity.exe` 或 `LubanTools/` 为 blocked，不执行后续步骤，消息给出 `worktree-env --apply`；缺 `path_define.*`、Layouts，或 `.claude/skills/` 下的技能入口缺失、是旧副本、指向别的 checkout，只在报告里提示。
2. pre-merge 全部阶段（`workflow-structure` 至 `client-logic-tests`）。
3. `server-solution-build`：`GameServer/Server/Server.sln` 零错误。
4. `unity-compile`：调 `Run-UnityOnline.ps1 -Mode CompileOnly`，由脚本预检、编译并等编译后的域重载，从它的诊断文件取 `codeLoadCount`。脚本退出码 1（编译有错，含 `compilationFailed` 重查后仍为 true）为 failed；2（Editor 未连接、不是本工程、已有测试在跑、有未保存场景、期限用尽）为 blocked，消息取脚本首个 `blocked:` 行。编译 failed 或 blocked 时后两步记 blocked、不执行。
5. `unity-editmode`：先调 `-Mode PrecheckOnly`，blocked 时不跑测试；再经项目 CLI 跑全部 EditMode，不加筛选。失败、跳过、零用例或执行数与 `test list` 不符为 failed，`test list` 出错或 `test run` 没有返回结果为 blocked。
6. `unity-playmode-online`：调 `-Mode SkipCompile -ExpectCodeLoadCount <第 4 步的值>`，不带过滤（联机用例缺夹具会被跳过，所以只走这个入口；需要本机 MongoDB，`mongod.exe` 查找顺序见[二合联机验收](../../GameServer/Tests/MergeAuthority/README.md)）。脚本不再编译，只读核对代码仍是第 4 步那一版，不符为 blocked；第 4 步与本步之间不能有 PlayMode 运行（进一次 Play 会让 `codeLoadCount` 加 1）。`test list` 出现 `DGame.MergeBoard.PlayModeTests` 以外的 PlayMode 程序集为 failed；脚本退出码 2 为 blocked，1 为 failed，失败用例逐行 `FAIL <全名>: <首行消息>` 写进该步。
7. `unity-workspace`：比较 Unity 步骤前后的 `git status`，`GameUnity/Assets/` 下新出现已跟踪文件被删为 failed，列出路径（常见原因是 `SpritePostprocessor` 删了 `UIRaw/Atlas` 下的同名图，见「开发线」的来源素材一条）；只看删除，不看导入改写的 `.spriteatlasv2` 等修改。`git status` 失败为 blocked。

第 4–6 步每次调脚本都传新的 `-RunDirectory .agents/runs/merge-authority-<guid>` 和期限：编译与预检取规则文件 `EditorRules.json` 的 `compileDeadlineSeconds`，联机取 `onlineDeadlineSeconds`，EditMode 的 `test run --timeout` 取 `editModeDeadlineSeconds`；进程上限是期限加 `processMarginSeconds`。规则文件缺失或损坏时三步都 blocked。三步的 `result` 都带 `mode`、`scriptRecompileCalls`（联机步骤为 0）和 `stages`（每阶段耗时、轮询、查询失败、到期四个数，取自脚本的 `diagnostics.json`；EditMode 一步只有“预检”和门槛自己计时的“EditMode 运行”），failed、blocked 的步骤也带；读不到诊断文件时 `stages`、`scriptRecompileCalls` 写“无数据”，`noDataReason` 写原因。

除 `worktree-env` 和编译外，一步失败不阻止后续步骤，一次拿到完整清单。整体有 failed 为 failed（退出码 1），否则有 blocked 为 blocked（2）。首行打印报告目录，每步开始与结束都更新 `report.json`。工作区干净、且与最近一次 passed 门槛的提交相比只改了 `*.md` 时，第 3–7 步记 passed 并写明“引用 <run-id>（<提交>）”，不复制那次的计数，pre-merge 照跑。blocked 时停下报告原因，不合并。
