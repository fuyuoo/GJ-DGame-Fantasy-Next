---
name: feature-build
description: 功能实现段编排：按已发布的 spec 串行实现全部 tickets，做设计对齐，再开 PR 合并到 main。参数为 spec issue 号。
disable-model-invocation: true
---

# 功能实现段

**上级**：消息里有上级标记时，本技能里所有向用户提问、交用户决定的步骤，一律按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。派子代理的模型按[「模型」](../../../docs/agents/matt-workflow.md#模型)。

输入是 spec issue 号，由 [feature-design](../feature-design/SKILL.md) 交接，在新对话中运行，只依赖 spec、tickets 和仓库文档。

开始前读 [matt-workflow](../../../docs/agents/matt-workflow.md)：本技能按其中的「编排约定」运行，实现和验收的仓库约定也以它为准。

**授权**：见 matt-workflow [「入口授权」](../../../docs/agents/matt-workflow.md#入口授权)中 `/feature-build` 一条。

## 1. 实现

按 `.agents/skills/mattpocock/implement-spec/SKILL.md` 原文执行，并按 matt-workflow 的「实现适配」覆盖其中的 worktree、并行、merger 步骤和委派范围：

- 先读[调度台账 #467](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/467)「授权与测试入口」节（有无调度都读），已登记的不再问用户。核对工作区干净，`git fetch origin` 后本地 `main` 与 `origin/main` 一致，再从 spec 写明的起点（默认 `main`）在本线 checkout 建集成分支 `feat/<spec号>-<短名>`，不另建 worktree（开发线见 matt-workflow「开发线」）。集成分支已存在时切过去续跑，跳过下一条。
- **基线**：派第一张票前确认分支起点的门槛结果。从起点往回找最近一次经入口（feature-build 或定期维护）合入的 PR，其后到起点没有入口外合入时，引用该 PR 记录的合并门槛结果（报告路径与提交号，见 matt-workflow「验证原则」），不重跑。入口外合入指不经入口的 PR，或改了 `*.md` 以外文件的直接推送；设计发布、调度安排的规则提交这类只改 `*.md` 的直接推送不算。有入口外合入，或引用不到通过的结果时，才在起点运行合并门槛 `python -X utf8 .agents/scripts/workflow.py verify --profile gate`（见 matt-workflow「合并门槛」与「验证原则」第 1 条）。结果写成 spec 评论，第一行 `基线：<SHA> passed|failed|blocked`，引用时其后写 `引用 <PR 号或 run-id>`。failed 或 blocked 就停下，由用户决定先修 `main`、补环境还是带着已知失败开工。
- 票据调度留在编排者自己手里，不交给实现子代理。编排者只读 spec 的 Tickets、验收与未决项几节，票的正文交给实现子代理读。每张票交给一个全新的实现子代理，正文按 matt-workflow「短委派」；上一个子代理提交并经复核后再派下一个。
- 派发需要生成 UI 绑定的工单时，在“本票注意”中写清已有授权覆盖的 Prefab 和生成文件。通过[本线 Unity CLI](../unity-cli/SKILL.md) 调用 [`GenerateBindings`](../dgame-dev/references/ui-patterns.md#生成器入口) 更新绑定，用 `CheckBindings` 复核，禁止手改生成文件。
- 主代理复核每票的提交范围、前序提交、工作区边界和证据后关闭 ticket，证据评论缺「工具摩擦：」行（没有时写「无」）就让子代理补上；回报或证据里有与 spec 冲突的已知缺口时不关票，让子代理修完再复核（编排者在主会话时用 SendMessage 续跑同一子代理；编排者自己是被派出的子代理时收不到续跑的完成信号，改为新派一个前台子代理，正文给出前一个的回报要点和工作区状态）；证据评论里的「另行处理」（含「工具摩擦：」条目，「无」除外）逐条按 matt-workflow「定期维护与改进队列」分流；不值得做的在证据评论下注明原因。
- 实现需要偏离 spec（范围、行为、验收）时停下交用户决定，不自行拍板，也不由调度代答；用户的决定写进 spec。中途新增的票涉及授权、删除或导表规则时，正文原样引用 `AGENTS.md` 的对应条文，不自拟口径；`AGENTS.md` 没写到的先回问用户，再写进票。
- 其余票全部关闭后、派整局验收票前，在主对话做 Standards / Spec 双轴评审（`.agents/skills/mattpocock/code-review/SKILL.md`，固定点 `main`；只做一次，修复的验证并进整局验收，见 matt-workflow「双轴评审」），问题要么修复要么记录在 spec：几行就能改完的由主对话直接改，改动更大的交一个实现子代理。

子代理因额度用尽等原因中断时，先用 `git status` 和票下评论确认进度，额度恢复后按 matt-workflow「进度与交接」接续：编排者在主会话时续派同一个子代理，不另派新的；编排者自己是子代理时新派前台子代理在半成品上接续。续派消息只转述现查到的事实（HEAD、工作区状态、已有提交），已做多少由子代理自己查，不替它断言“改动已丢失、需重做”（#398 这样写，子代理把没发生的返工记进了工具摩擦）。

有票 blocked 时停下，向用户报告原因和已完成范围，不进入后续步骤。

完成条件：双轴评审已完成，问题已修复或记录在 spec；spec 下全部 tickets（含整局验收票）已按证据关闭，spec 全部必需验收已通过（注明“合并前门槛”的由合入时的门槛报告给证据）。

## 2. 设计对齐

派一个全新的只读子代理，只给 spec 号和集成分支名，让它读 spec 的「影响与取代」，按“旧说法 → 新说法”逐行 `rg` 搜全库（`docs/`、`Books/`、`GLOSSARY.md`、技能文档、代码注释），列出命中位置。Spec 轴评审已按「影响与取代」搜过全库时，直接复用它的命中，只对评审之后的提交补搜；评审后没有新提交就不派这个子代理。

偏差取自第 1 步双轴评审中 Spec 轴记录在 spec 的条目，不另查一遍。逐条交给用户，放在消息开头，每条写现在的行为、保持的后果和改实现的代价：选择改实现的，改动小由主对话直接修复，否则派实现子代理；选择保留的，回写 spec 和 `docs/design/系统/<系统>/设计.md`。搜到的旧说法统一改掉（命中少由主对话直接改，命中多交一个实现子代理），目录表状态改为“已验收”，单独提交，说明以“设计对齐”开头。

完成条件：旧说法已无残留或已注明保留原因，偏差已由用户决定并落地，设计对齐提交已在集成分支上。

## 3. 合入

1. **同步 `main`**：`git fetch origin` 后把 `origin/main` 合进集成分支。有冲突时按双方意图解决，目录表两边都保留。
2. **门槛**：在同步后的 HEAD 上运行合并门槛 `python -X utf8 .agents/scripts/workflow.py verify --profile gate`（超过 3 分钟，按后台写法运行；步骤与判定见 matt-workflow「合并门槛」）。failed 按 matt-workflow「验证原则」先归因、只重跑失败部分；blocked 或修不了就停下报告，不推送。
3. **PR**：`git push -u origin <集成分支>`；按 `.agents/skills/mattpocock/pr/SKILL.md` 写 PR 正文，首行 `Closes #<spec号>`，附 tickets 清单、设计对齐提交和门槛结果；`gh pr create -R fuyuoo/GJ-DGame-Fantasy-Next --base main`。
4. **等合入通知**：消息里有上级标记时，到这里停下，把“可合入”（PR 链接、门槛结论）发给上级，收到合入通知再做下一条；那时 `origin/main` 已变化就回到第 1 条。没有上级时直接下一条。
5. **合并**：PR 推送后又有新提交时重跑门槛。门槛满足（passed，或按「验证原则」归因后判为通过）后 `gh pr merge <号> -R fuyuoo/GJ-DGame-Fantasy-Next --merge --delete-branch`，保留各票提交并删除集成分支；确认 PR 状态为 MERGED、合并提交已在 `origin/main` 上，且 spec issue 已关闭。同一失败修两轮仍不过时停下报告，不合并。
6. **收尾评论**：在 spec issue 发评论，第一行固定为 `交接：feature-build #<spec号> <集成分支>`（复盘靠这一行定位会话），其后写 PR 号、合并提交、未验证项和验证报告指针。
7. **汇报**：向用户汇报 PR 链接、合并结果和设计对齐摘要；没有上级时给出一行可粘贴到新对话（从 `main` 切出的新 worktree）的 `/spec-retro #<spec号>`，有上级时由线主控出卡片。固定加一行 `距上次定期维护已合入 N 个 spec，改进队列未处理 M 项`（计数命令见 matt-workflow「定期维护与改进队列」），未到期放末尾；到期时放汇报首行，在其下给出一行可粘贴到新对话的 `/repo-maintain`；到期不阻止新 spec 开工。

完成条件：PR 已合并到 `main`、集成分支已删除、spec issue 已关闭、收尾评论已发；或已停下并报告阻塞原因。
