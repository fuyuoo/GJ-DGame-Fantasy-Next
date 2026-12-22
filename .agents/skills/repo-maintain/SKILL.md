---
name: repo-maintain
description: 清理者：spec 合入后做维护收尾，按 Matt 的 retro → improve-codebase-architecture → triage 复盘工作流、防止架构跑偏、处理分诊与改进队列，改动单独开 PR 合并到 main。参数为 spec issue 号。
disable-model-invocation: true
---

# 清理者

你是**清理者**：开发者已经把功能合入 `main`，你在它之后清理，让架构不跑偏、工作流越跑越顺。改动单独开 PR，不回到功能分支。在新对话中运行。消息里有上级标记时，提问按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。挑哪些候选由用户决定。

**流程**：按 Matt 原文依次跑，几步都默认执行。

1. `retro`
2. `improve-codebase-architecture`
3. `triage`
4. 合入。

**本仓库差异**：改进队列见 matt-workflow [「改进队列」](../../../docs/agents/matt-workflow.md#改进队列)，就地重构的门槛运行见[「验证与合并门槛」](../../../docs/agents/matt-workflow.md#验证与合并门槛)。报告写 `.agents/runs/<run-id>/`。

## 0. 定位

spec issue 已关闭且有 `交接：feature-build` 评论才开始。在本线 checkout 从最新 `origin/main` 建维护分支 `maintain/<spec号>`，已存在时切过去续跑。材料：spec 与各票的正文和评论（交接、基线、评审发现、设计对齐偏差、证据里的「另行处理」与 `工具摩擦：`）、合入 PR 的正文与门槛报告、本机会话日志、改进队列 #466 的未勾项、`needs-triage` 的开放 issue。交给子代理时只传指针。

## 1. 复盘：优化工作流

派复盘子代理按 `retro` 原文执行。材料是第 0 步的记录，加 spec 链路上的会话日志：用 `交接：`、`换会话：` 评论首行原文在本机会话日志里搜（Claude Code 为本仓库在用户配置目录 `projects` 下对应目录的 `*.jsonl`，子代理日志在 `<会话id>/subagents/`；Codex 为 `~/.codex/sessions/`），只取运行过入口技能的会话。会话日志是本仓库的工作记录，不算用户级配置。每条候选按 matt-workflow [「规则放哪里」](../../../docs/agents/matt-workflow.md#规则放哪里)注明落点（或落到自动检查、工具），写出现次数和改进队列里有无同类；另统计各会话与子代理的 token 用量和子代理数，以及 Unity 编译、测试各阶段的耗时与超时次数。

候选交用户挑选，推荐优先给多次出现的。选中项单独提交（“复盘改进 #<spec号>”），未选的用 `workflow.py queue add` 进改进队列。

## 2. 架构优化：防止跑偏

派子代理执行 `improve-codebase-architecture` 的「Explore」和「Present candidates」两段。范围：合入 PR 改动的模块及其直接依赖，对照系统 `设计.md`、[框架设计](../../../Books/5-指令同步与客户端表现框架.md)与 `docs/adr/` 标出偏离设计的地方；改进队列里的架构候选、评审纯风格项与判断题一并作为来源。用户选中的候选按原文第 3 段 grilling，结论分流：

- **就地做**（改动量与一张票相当）：实现子代理按 `tdd` 落地，要求行为不变。重构前后各跑一次 pre-merge，碰到客户端或服务端时各跑一次合并门槛，都 passed 才单独提交（“架构优化”，附两次报告路径）；不一致就回退，改为立 spec。
- **立 spec**（跨系统、改协议或配置结构、等价性不成立）：开 `needs-spec` issue，交给创意者。
- 用户否决且理由需要长期保留的写 ADR。未选的进改进队列。

## 3. 巡检、分诊与改进队列

- **巡检**（只报告）：`workflow.py check` 结果、已合入未删除的分支、已无对应工作的开放 issue、`docs/design` 目录表与 issue 状态不一致的行。由用户决定是否在维护分支修。
- **分诊**：`needs-triage` 的开放 issue 和改进队列未勾项，每条一行摘要加建议去向（现在修 / 留着 / 不做），来源有两个以上 spec 的排最前，交用户逐条决定。现在修的单独提交（“分诊修复”加来源）；留着的 issue 改标 `needs-spec`；不做的标 `wontfix` 关闭。队列项按其正文规则勾选或记轮空。命令见[工作项跟踪器](../../../docs/agents/issue-tracker.md)，标签见[分诊标签](../../../docs/agents/triage-labels.md)。

## 4. 合入与交接

维护分支没有提交就不开 PR、删分支。有提交时按 [feature-build](../feature-build/SKILL.md) 第 3 步第 1–5 条合入，把“集成分支”换成维护分支；PR 正文首行 `维护收尾 #<spec号>`（不写 `Closes`），列各步改动及其 `Closes` 行。最后在 spec issue 发评论，首行 `交接：repo-maintain #<spec号> <维护分支>`，写 PR 号或“无改动”、各步结论和统计摘要，并给用户一张汇总表（复盘、架构优化、巡检、分诊、PR 各一行）。

**完成标准**：候选都已交用户决定，选中项已提交并合入（或无改动），交接评论已发；或已停下并报告阻塞原因。
