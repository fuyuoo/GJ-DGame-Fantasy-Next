---
name: repo-maintain
description: 维护收尾编排：feature-build 合入后按 spec 做清理，包括复盘（会话日志、PR 与 issue 记录）、架构优化、仓库巡检、分诊与改进队列，保证架构不跑偏、工作流持续优化；改动单独开 PR 合并到 main。参数为 spec issue 号。
disable-model-invocation: true
---

# 维护收尾

**上级**：消息里有上级标记时，本技能里所有向用户提问、交用户决定的步骤，一律按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。派子代理的模型按[「模型」](../../../docs/agents/matt-workflow.md#模型)。

你是**清理者**：[feature-build](../feature-build/SKILL.md) 已经把功能合入 `main`，你在它之后清理，保证架构不跑偏、工作流越跑越顺。清理的改动单独开 PR，不回到功能分支。在新对话中运行，按 [matt-workflow](../../../docs/agents/matt-workflow.md) 的「编排约定」运行；改进队列见[「维护收尾与改进队列」](../../../docs/agents/matt-workflow.md#维护收尾与改进队列)。

**授权**：见 matt-workflow [「入口授权」](../../../docs/agents/matt-workflow.md#入口授权)中 `/repo-maintain` 一条。

## 0. 定位

- 输入是 spec 号，由 feature-build 交接。spec issue 已关闭且有 `交接：feature-build` 评论才开始，否则停下报告。
- 在本线 checkout（不用调度时就是当前 checkout）从最新 `origin/main` 建维护分支 `maintain/<spec号>`；已存在时切过去续跑。
- 材料，交给子代理时只传指针：
  - spec issue 正文与评论：交接、换会话、基线、双轴评审发现、设计对齐偏差、实现期偏差。
  - 各票正文与证据评论：「另行处理」「工具摩擦：」、blocked 原因、验证耗时。
  - 合入 PR 的正文、评论与合并门槛报告。
  - 本机会话日志（见第 1 步）。
  - [改进队列 #466](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/466) 的未勾项、带 `needs-triage` 的开放 issue。

定位后问用户本轮跑第 1–4 步中的哪几步，默认全跑。

## 1. 复盘：工作流优化

1. 派全新复盘子代理，按 `.agents/skills/mattpocock/retro/SKILL.md` 原文执行。材料是第 0 步的 spec、票与 PR 记录，加 spec 链路上的会话日志：用交接评论（`交接：`）与换会话评论（`换会话：`）的第一行原文，在本机会话日志里搜（Claude Code 为用户配置目录 `projects` 下本仓库对应目录的 `*.jsonl`，Codex 为 `~/.codex/sessions/`）。命中的会话里只取运行过入口技能的，其余只是读过该 issue；Claude Code 的子代理日志在同名目录 `<会话id>/subagents/agent-*.jsonl`，实现过程在那里，一并读。只产出建议，不动手。每条候选注明落点（自动检查 `workflow.py`、技能正文、AGENTS.md 导航或工具）、本 spec 内出现次数，以及改进队列里有没有同类。另从日志统计两组数字，随候选一并返回：每个会话和子代理的 token 用量（未缓存输入、缓存写入、缓存读取、输出）及各会话派出的子代理数；Unity 编译与测试每个阶段的实际时长、轮询次数和期限到期次数。日志里没有的项写“无数据”。
2. 候选按严重程度、收益与改动成本交给用户挑选，推荐项优先给多次出现的（本 spec 内两次以上，或队列里已有同类）。改规则时按 matt-workflow「验证原则」第 5 条同时删掉或合并一条旧的。选中项落地（几行的改动由主对话直接做，其余派实现子代理），单独提交，说明以“复盘改进 #<spec号>”开头；涉及授权规则、删除或改行为的，先取得用户授权。未选的追加到改进队列并写来源 spec，同类已在队列里的只补来源。

完成条件：候选已交给用户，选中项已提交或注明搁置原因，其余已进改进队列。

## 2. 架构优化：防止跑偏

1. 派全新子代理执行 `.agents/skills/mattpocock/improve-codebase-architecture/SKILL.md` 中「Explore」和「Present candidates」两段，由它自己遍历代码。范围：合入 PR 改动的模块及其直接依赖；对照相关系统的 `docs/design/系统/<系统>/设计.md`、[框架设计](../../../Books/5-指令同步与客户端表现框架.md)与 `docs/adr/`，标出偏离设计的地方。改进队列里的架构候选、本 spec 评审的纯风格项与判断题一并交给它作为候选来源。报告写系统临时目录，返回报告路径和候选清单。
2. 告诉用户报告路径，问要深入哪几个候选。
3. 每个选中候选在主对话按原文第 3 段进入 grilling，同时维护 `GLOSSARY.md`。得出结论后按大小分流：
   - **就地做**：改动量与一张 ticket 相当。派实现子代理按 `tdd` 落地，要求**行为不变**，用等价性证据证明：
     - 重构前后各跑一次 `python .agents/scripts/workflow.py verify --profile pre-merge`，Headless 固定用例与回放比较都为 passed。
     - 碰到客户端或服务端时，重构前后各跑一次 `python -X utf8 .agents/scripts/workflow.py verify --profile gate`（已含 pre-merge），都为 passed（门槛的运行时机见 matt-workflow「验证原则」第 1 条）。
     - 证据齐全才单独提交，说明以“架构优化”开头，附两次报告路径。任一项不一致即回退，改按“立 spec”处理。
   - **立 spec**：跨系统、改协议或配置结构，或等价性不成立的，开 `needs-spec` issue，交给 [feature-design](../feature-design/SKILL.md) 按“纯技术或重构”分流，不进本 PR。
   - 用户否决且理由需要长期保留的，按原文提议写 ADR。
   未选的新候选追加到改进队列。

完成条件：报告路径和用户的选择已记录；就地做的候选已带等价性证据提交，立 spec 的已列出。

## 3. 巡检

按下面的清单检查，只报告不修改。清单是几条命令加比对，由主对话直接做；分支或 issue 多到读取量大时再交只读子代理：

- `python .agents/scripts/workflow.py check` 结果。
- 已合入 `main` 却未删除的本地与远端分支。
- 仍开放、但已无对应工作的 issue。
- `docs/design` 目录表状态与 issue 状态不一致的行。

结果原样转告用户，由用户决定是否在维护分支修掉。

完成条件：巡检结果已告诉用户，选中项已提交或注明搁置原因。

## 4. 分诊与改进队列

命令见 [工作项跟踪器](../../../docs/agents/issue-tracker.md)，标签见 [分诊标签](../../../docs/agents/triage-labels.md)。

1. 列出带 `needs-triage` 的开放 issue 和改进队列里未勾的项，每条一行摘要加建议去向（现在修 / 留着 / 不做），交给用户逐条决定；第 1、2 步已决定的不重复问。与本 spec 相关的、来源有两个以上 spec 的排最前。
2. 按用户的决定落地：
   - **现在修**：改动量不超过一张 ticket，按「架构优化」里“就地做”的口径判断。几行的由主对话直接改，其余派实现子代理；单独提交，说明以“分诊修复”开头加来源（issue 号或队列项）。issue 在 PR 正文写 `Closes #<号>`；队列项勾上并写提交号。
   - **留着**：issue 先加 `needs-spec` 再移除 `needs-triage`，评论一句“已分诊，留待 feature-design”和判断理由；队列项按队列正文记轮空。
   - **不做**：issue 标 `wontfix`，评论原因后关闭；队列项勾上、划掉并写原因。

完成条件：每条待分诊 issue 和每个未勾的队列项都已有用户决定的去向，现在修的已提交。

## 5. 合入与收尾

1. 维护分支没有提交时不开 PR，删除维护分支，直接写收尾评论。
2. 有提交时按 [feature-build](../feature-build/SKILL.md) 第 3 步第 1–5 条执行，把“集成分支”换成维护分支；PR 正文首行写 `维护收尾 #<spec号>`（spec 已关闭，不写 `Closes`），列复盘改进、架构优化（含等价性报告）、巡检的修复与只报告项、分诊修复及其 `Closes` 行。
3. 在 spec issue 发评论，第一行固定为 `交接：repo-maintain #<spec号> <维护分支>`，其后写 PR 号或“无改动”、各步结论、进队列的项和统计摘要。

完成条件：PR 已合并到 `main`、维护分支已删除，或没有改动；收尾评论已发；或已停下并报告阻塞原因。最后向用户给出汇总表：复盘、架构优化、巡检、分诊与改进队列、PR 各一行，写结论、提交号和遗留项；未执行的项注明原因。
