---
name: repo-maintain
description: 定期维护编排：跨最近几个 spec 的复盘、架构优化、仓库巡检、issue 分诊与改进队列处理，再开 PR 合并到 main。不带参数。
disable-model-invocation: true
---

# 定期维护

**上级**：消息里有上级标记时，本技能里所有向用户提问、交用户决定的步骤，一律按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。派子代理的模型按[「模型」](../../../docs/agents/matt-workflow.md#模型)。

在新对话中运行。本技能按 [matt-workflow](../../../docs/agents/matt-workflow.md) 的「编排约定」运行；何时到期、改进队列在哪见[「定期维护与改进队列」](../../../docs/agents/matt-workflow.md#定期维护与改进队列)。

**授权**：见 matt-workflow [「入口授权」](../../../docs/agents/matt-workflow.md#入口授权)中 `/repo-maintain` 一条。

## 0. 定位

- 从最新 `main` 建定期维护分支 `maintain/<YYYYMMDD>`；同名分支已存在时切过去续跑。
- 范围：上次定期维护合入以来合入的 spec（把「定期维护与改进队列」第一条计数命令末尾的 `grep -cE` 换成 `grep -E` 即列出；超过 5 个只取最近 5 个，更早的不再复盘），以及改进队列里未勾的项。

定位后问用户本轮跑第 1–4 步中的哪几步，默认全跑。

## 1. 复盘

1. 派全新复盘子代理，按 `.agents/skills/mattpocock/retro/SKILL.md` 原文执行。对象是范围内各 spec 链路上的会话：用各 spec 下交接评论（`交接：`）与换会话评论（`换会话：`）的第一行原文，在本机会话日志里搜（Claude Code 为用户配置目录 `projects` 下本仓库对应目录的 `*.jsonl`，Codex 为 `~/.codex/sessions/`）。命中的会话里只取运行过入口技能的，其余只是读过该 issue；Claude Code 的子代理日志在同名目录 `<会话id>/subagents/agent-*.jsonl`，实现过程在那里，一并读。只产出建议，不动手。每条候选注明落点：自动检查（`workflow.py`）、技能正文、AGENTS.md 导航或工具，并注明在几个 spec 里出现过。另从日志统计两组数字，随候选一并返回：每个会话和子代理的 token 用量（未缓存输入、缓存写入、缓存读取、输出）及各会话派出的子代理数；Unity 编译与测试每个阶段的实际时长、轮询次数和期限到期次数。日志里没有的项写“无数据”。
2. 候选按严重程度、收益与改动成本交给用户挑选。只为多次出现的问题改规则，改时按 matt-workflow「验证原则」第 5 条同时删掉或合并一条旧的；只出现一次的和未选的追加到改进队列。选中项落地（几行的改动由主对话直接做，其余派实现子代理），单独提交，说明以“复盘改进”开头；涉及授权规则、删除或改行为的，先取得用户授权。

完成条件：候选已交给用户，选中项已提交或注明搁置原因，其余已进改进队列。

## 2. 架构优化

1. 派全新子代理执行 `.agents/skills/mattpocock/improve-codebase-architecture/SKILL.md` 中「Explore」和「Present candidates」两段，由它自己遍历代码。范围：范围内各 spec 改动的模块，加 `main` 最近 30 天的热点；改进队列里的架构候选、评审纯风格项与判断题一并交给它作为候选来源。报告写系统临时目录，返回报告路径和候选清单。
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

结果原样转告用户，由用户决定是否在定期维护分支修掉。

完成条件：巡检结果已告诉用户，选中项已提交或注明搁置原因。

## 4. 分诊与改进队列

命令见 [工作项跟踪器](../../../docs/agents/issue-tracker.md)，标签见 [分诊标签](../../../docs/agents/triage-labels.md)。

1. 列出带 `needs-triage` 的开放 issue 和改进队列里未勾的项，每条一行摘要加建议去向（现在修 / 留着 / 不做），交给用户逐条决定；第 1、2 步已决定的不重复问。
2. 按用户的决定落地：
   - **现在修**：改动量不超过一张 ticket，按「架构优化」里“就地做”的口径判断。几行的由主对话直接改，其余派实现子代理；单独提交，说明以“分诊修复”开头加来源（issue 号或队列项）。issue 在 PR 正文写 `Closes #<号>`；队列项勾上并写提交号。
   - **留着**：issue 先加 `needs-spec` 再移除 `needs-triage`，评论一句“已分诊，留待 feature-design”和判断理由；队列项按队列正文记轮空。
   - **不做**：issue 标 `wontfix`，评论原因后关闭；队列项勾上、划掉并写原因。

完成条件：每条待分诊 issue 和每个未勾的队列项都已有用户决定的去向，现在修的已提交。

## 5. 合入

按 [feature-build](../feature-build/SKILL.md) 第 3 步第 1–5 条执行，把“集成分支”换成定期维护分支，另有两点不同：PR 正文不写 `Closes #<spec号>`，改写复盘改进、架构优化（含等价性报告）、巡检的修复与只报告项、分诊修复及其 `Closes` 行；没有 spec issue 要关。

完成条件：PR 已合并到 `main`、定期维护分支已删除；或已停下并报告阻塞原因。最后向用户给出汇总表：复盘、架构优化、巡检、分诊与改进队列、PR 各一行，写结论、提交号和遗留项；未执行的项注明原因。
