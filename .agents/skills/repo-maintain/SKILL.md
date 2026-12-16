---
name: repo-maintain
description: 维护收尾编排：复盘、架构优化、仓库巡检、issue 分诊，再开 PR 并合并到 main。带 spec 号和分支收尾一个功能，不带参数做定期维护。
disable-model-invocation: true
---

# 维护收尾

**调度**：消息里有调度标记时，本技能里所有向用户提问、交用户决定的步骤，一律按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给调度。

在新对话中运行。本技能按 [matt-workflow](../../../docs/agents/matt-workflow.md) 的「编排约定」运行。

**授权**：调用本技能即授权推送工作分支、开 PR 到 `main`、在合并门槛满足后合并该 PR，并删除合并后的工作分支。

## 0. 定位工作分支

- **收尾**（`#<spec号> <集成分支>`，由 [feature-build](../feature-build/SKILL.md) 交接）：切到该集成分支；读 spec issue 上以 `交接：feature-build` 开头的评论，取提交范围和遗留项。缺少分支参数时，从这条评论读出分支。
- **定期维护**（不带参数）：从最新 `main` 建 `maintain/<YYYYMMDD>` 分支。

定位后问用户本轮跑第 1–4 步中的哪几步，默认全跑。

## 1. 复盘

收尾时执行；定期维护时只在用户点名某个会话时执行。

1. 派全新复盘子代理，按 `.agents/skills/mattpocock/retro/SKILL.md` 原文执行。对象是 spec 链路上的会话：用各交接评论的第一行原文，在本机会话日志里搜（Claude Code 为用户配置目录 `projects` 下本仓库对应目录的 `*.jsonl`，Codex 为 `~/.codex/sessions/`）。命中的会话里只取运行过三个入口之一的，其余只是读过该 issue；Claude Code 的子代理日志在同名目录 `<会话id>/subagents/agent-*.jsonl`，实现过程在那里，一并读。只产出建议，不动手。每条候选注明落点：自动检查（`workflow.py`）、技能正文、AGENTS.md 导航或工具。另从日志统计两组数字，随候选一并返回：每个会话和子代理的 token 用量（未缓存输入、缓存写入、缓存读取、输出）及各会话派出的子代理数；Unity 编译与测试每个阶段的实际时长、轮询次数和期限到期次数。日志里没有的项写“无数据”。另汇总 spec 下各票证据评论里以「工具摩擦：」开头的条目（来源票、复发次数、代价）。
2. 候选按严重程度、收益与改动成本交给用户挑选。工具类候选与「工具摩擦：」条目合在一起，按 matt-workflow「工具摩擦」分流：几行能修的就地修，已有开放 issue 的评论补数据，其余交用户选，“留待”的本轮合成一条 `needs-triage` 汇总 issue。选中项落地（几行的改动由主对话直接做，其余派实现子代理），单独提交，说明以“复盘改进”开头；涉及授权规则、删除或改行为的，先取得用户授权。

完成条件：候选已交给用户，选中项已提交或注明搁置原因，“留待”的工具摩擦已合进本轮唯一的汇总 issue。

## 2. 架构优化

1. 派全新子代理执行 `.agents/skills/mattpocock/improve-codebase-architecture/SKILL.md` 中「Explore」和「Present candidates」两段，由它自己遍历代码。范围：收尾时取工作分支相对 `main` 改动的模块；定期维护时取 `main` 最近 30 天的热点。报告写系统临时目录，返回报告路径和候选清单。收尾时把 spec 评审评论里的纯风格项和判断题一并交给它作为候选来源。
2. 告诉用户报告路径，问要深入哪几个候选。
3. 每个选中候选在主对话按原文第 3 段进入 grilling，同时维护 `GLOSSARY.md`。得出结论后按大小分流：
   - **就地做**：范围限于本分支涉及的模块，改动量与一张 ticket 相当。派实现子代理按 `tdd` 落地，要求**行为不变**，用等价性证据证明：
     - 重构前后各跑一次 `python .agents/scripts/workflow.py verify --profile pre-merge`，Headless 固定用例与回放比较都为 passed。
     - 碰到客户端或服务端时，重构前后各跑一次 `python -X utf8 .agents/scripts/workflow.py verify --profile gate`（已含 pre-merge），都为 passed。
     - 证据齐全才单独提交，说明以“架构优化”开头，附两次报告路径。任一项不一致即回退，改按“另立项”处理。
   - **另立项**：跨系统、改协议或配置结构，或等价性不成立的，交给 [feature-design](../feature-design/SKILL.md) 按“纯技术或重构”分流，不进本 PR。
   - 用户否决且理由需要长期保留的，按原文提议写 ADR。

完成条件：报告路径和用户的选择已记录；就地做的候选已带等价性证据提交，另立项的已列出。

## 3. 巡检

按下面的清单检查，只报告不修改。清单是几条命令加比对，由主对话直接做；分支或 issue 多到读取量大时再交只读子代理：

- `python .agents/scripts/workflow.py check` 结果。
- 已合入 `main` 却未删除的本地与远端分支。
- 本 spec 之外仍开放、但已无对应工作的 issue。
- `docs/design` 目录表状态与 issue 状态不一致的行。

结果原样转告用户，与本分支相关的由用户决定是否在本分支修掉。

完成条件：巡检结果已告诉用户，选中项已提交或注明搁置原因。

## 4. 分诊

处理带 `needs-triage` 的开放 issue，主要来源是 feature-build 从各票「另行处理」转出的条目和复盘合成的工具摩擦汇总 issue。命令见 [工作项跟踪器](../../../docs/agents/issue-tracker.md)，标签见 [分诊标签](../../../docs/agents/triage-labels.md)。

1. 列出全部待分诊 issue，按来源票分组，每条一行摘要加建议去向（现在修 / 留着 / 不做），交给用户逐条决定。
2. 按用户的决定落地：
   - **现在修**：与本分支改动相关、改动量不超过一张 ticket，按「架构优化」里“就地做”的口径判断。几行的由主对话直接改，其余派实现子代理；单独提交，说明以“分诊修复 #<号>”开头，PR 正文写 `Closes #<号>`。
   - **留着**：现在修不了或不属于本分支的，保持开放，先加 `needs-spec` 再移除 `needs-triage`，评论一句“已分诊，留待 feature-design”和判断理由。以后由用户用 `/feature-design #<号>` 从这条 issue 起步。
   - **不做**：标 `wontfix`，评论原因后关闭。

完成条件：每条待分诊 issue 都已有用户决定的去向，现在修的已提交，留着的列入汇总。

## 5. 开 PR

1. 同步 `main`：`git fetch origin` 后把 `origin/main` 合进工作分支。有冲突时按双方意图解决，目录表两边都保留。
2. 在同步后的 HEAD 上运行合并门槛 `python -X utf8 .agents/scripts/workflow.py verify --profile gate`（步骤与判定见 matt-workflow「合并门槛」）。failed 按 matt-workflow「验证原则」先归因、只重跑失败部分；blocked 或修不了就停下报告，不推送。
3. `git push -u origin <工作分支>`。
4. 按 `.agents/skills/mattpocock/pr/SKILL.md` 写 PR 正文，补充：收尾时首行写 `Closes #<spec号>`，附 tickets 清单、设计对齐提交、合并门槛结果，以及复盘改进、架构优化（含等价性报告）、巡检的修复与只报告项、分诊修复及其 `Closes` 行。
5. `gh pr create -R fuyuoo/GJ-DGame-Fantasy-Next --base main`，把链接告诉用户。

## 6. 合并

1. 仓库暂无 CI，以第 5 步的门槛结论为准（passed，或按「验证原则」归因后判为通过）；PR 推送后又有新提交时重跑同一条命令。只改了 `*.md` 时它引用上次通过的服务端与 Unity 步骤，pre-merge 照跑（超过 3 分钟），仍按后台写法运行。
2. 门槛满足：`gh pr merge <号> -R fuyuoo/GJ-DGame-Fantasy-Next --merge --delete-branch`，保留各票提交并删除工作分支；然后切回 `main` 并拉取，确认 PR 状态为 MERGED、合并提交是本地 `main` 的祖先，且 spec issue 已关闭。
3. 同一失败修两轮仍不过时停下，向用户报告，不合并。

完成条件：PR 已合并到 `main`、工作分支已删除、本地 `main` 已更新、spec issue 已关闭；或已停下并报告阻塞原因。最后向用户给出汇总表：复盘、架构优化、巡检、分诊、PR 各一行，写结论、提交号和遗留项；未执行的项注明原因。
