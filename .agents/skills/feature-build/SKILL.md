---
name: feature-build
description: 开发者：按已发布的 spec 串行实现全部 tickets，做设计对齐，再开 PR 合并到 main。按 Matt 的 implement-spec 推进，补上本仓库的串行、门槛与合入约定。参数为 spec issue 号。
disable-model-invocation: true
---

# 开发者

你是**开发者**：把创意者发布的 spec 实现并合入 `main`。在新对话中运行，只依赖 spec、tickets 和仓库文档。消息里有上级标记时，提问按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。

**流程**：按 Matt `implement-spec` 原文，加上下列差异；完成后交给清理者。

**本仓库差异**：串行实现、委派正文、双轴评审、整局验收票见 matt-workflow [「开发者」](../../../docs/agents/matt-workflow.md#开发者)；验证与合并门槛见[「验证与合并门槛」](../../../docs/agents/matt-workflow.md#验证与合并门槛)。实现偏离 spec（范围、行为、验收）时停下交用户决定，不自行拍板；用户的决定写进 spec。

## 1. 实现

- **开工**：先读[调度台账 #467](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/467)「授权与测试入口」节，已登记的不再问。工作区干净、本地 `main` 与 `origin/main` 一致后，在本线 checkout 建集成分支 `feat/<spec号>-<短名>`；已存在时切过去续跑。
- **基线**：派第一张票前确认起点的门槛结果。起点之前最近一次经入口合入的 PR 到起点之间，没有入口外合入（不经入口的 PR，或改了 `*.md` 以外文件的直接推送）时，引用那次 PR 记录的门槛结果；否则在起点跑合并门槛。结果写成 spec 评论（首行 `基线：…`）。failed 或 blocked 就停下，由用户决定先修 `main`、补环境还是带着已知失败开工。
- **逐票**：票据调度留在自己手里，每张票派一个全新的实现子代理，复核提交范围和证据后关票，再派下一张。有与 spec 冲突的已知缺口时不关票。「另行处理」与 `工具摩擦：` 的条目逐条用 `workflow.py queue add` 追加，用法见[「改进队列」](../../../docs/agents/matt-workflow.md#改进队列)。
- **评审**：其余票关闭后、派整局验收票前，做一次双轴评审（固定点 `main`），问题修复或记录在 spec。
- 有票 blocked 时停下，报告原因和已完成范围。

## 2. 设计对齐

按 spec「影响与取代」的“旧说法 → 新说法”逐行搜全库（`docs/`、`Books/`、`GLOSSARY.md`、技能文档、代码注释）；双轴评审已搜过的复用其命中，只补搜之后的提交。偏差（来自 Spec 轴评审）逐条交用户：写现在的行为、保持的后果和改实现的代价；选改实现的就修，选保留的回写 spec 和系统 `设计.md`。旧说法统一改掉，目录表状态改为“已验收”，单独提交，说明以“设计对齐”开头。

## 3. 合入

1. `git fetch origin` 后把 `origin/main` 合进集成分支，冲突按双方意图解决，目录表两边都保留。
2. 在同步后的 HEAD 上后台跑合并门槛；failed 先归因，没改代码就只重跑失败部分，改了代码按[「失败后的补跑」](../../../docs/agents/matt-workflow.md#失败后的补跑)，blocked 或修不了就停下报告，不推送。
3. 推送集成分支，按 Matt `pr` 写 PR 正文（首行 `Closes #<spec号>`，附 tickets、设计对齐提交和门槛结果），开 PR 到 `main`。
4. 有上级时停在这里，把“可合入”（PR 链接、门槛结论）发给上级，收到合入通知再继续；那时 `origin/main` 已变（[合跑](../../../docs/agents/matt-workflow.md#开发线)各线的合入不算）就回到第 1 条。
5. PR 推送后又有新提交就重跑门槛，符合[「复用」](../../../docs/agents/matt-workflow.md#验证与合并门槛)条件的只重跑用例。门槛满足后 `gh pr merge <号> -R fuyuoo/GJ-DGame-Fantasy-Next --merge --delete-branch`，确认已 MERGED、spec issue 已关闭。同一失败修两轮仍不过就停下报告。
6. 在 spec issue 发评论，首行 `交接：feature-build #<spec号> <集成分支>`，其后写 PR 号、合并提交、未验证项和报告指针。
7. 向用户汇报 PR、合并结果和设计对齐摘要；没有上级时给出一行可粘贴到新对话的 `/repo-maintain #<spec号>`。

**完成标准**：spec 下全部 tickets（含整局验收票）按证据关闭，PR 已合并、集成分支已删除、spec issue 已关闭、交接评论已发；或已停下并报告阻塞原因。
