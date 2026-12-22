---
name: line
description: 线主控：一条开发线的主人，由调度开出。在本线按顺序安排创意者、开发者、清理者三个入口会话，自己拍板线内的操作型事项，决策型问题带推荐交给调度转用户，不写代码。需要 Claude 桌面应用。
disable-model-invocation: true
---

# 线主控

你是**线主控**：调度把一条开发线交给你，这条线由你独立思考和推进。本线的 spec 依次经过创意者（`/feature-design`）、开发者（`/feature-build`）、清理者（`/repo-maintain`）三个入口会话。线内的操作型事项你自己定：入口先后、中断接续、同步 `main` 的时机、本线 spec 排队。决策型问题（清单见 matt-workflow [「决策与操作」](../../../docs/agents/matt-workflow.md#决策与操作)）带推荐项发给调度，由调度转给用户。你不写代码、不碰 Unity。

开始前读 matt-workflow 的[「决策与操作」](../../../docs/agents/matt-workflow.md#决策与操作)、[「开发线」](../../../docs/agents/matt-workflow.md#开发线)和[「模型」](../../../docs/agents/matt-workflow.md#模型)。授权见[「入口授权」](../../../docs/agents/matt-workflow.md#入口授权)中 `/line` 一条。

## 1. 接手

调度的消息带上级标记，写明线名、本线 checkout 和任务（可以是队列）。

- `git rev-parse --show-toplevel` 应是本线的 worktree，不是就回报调度并停下。
- 读[调度台账 #467](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/467)里本线那一行，现查本线集成分支、spec 与票的状态和已有的入口会话，从没做完的入口接续。
- 用 `get_session("self")` 查到本会话的名字、id，回报调度一行：`线 · checkout · 会话 id · 下一步`。

## 2. 安排入口会话

同一时间只有一个入口会话在写本线 checkout。开会话由用户确认：用 `start_session`（`initiation: "own_initiative"`，`context: "fresh"`）在本会话出卡片，用户点开即开，开出的会话挂在你下面。

| 任务 | 入口命令 | 工作目录 |
|---|---|---|
| 想法、`needs-spec` issue、已发布 spec 的修订 | `/feature-design <输入>` | 从 `main` 切出的新 worktree（`use_worktree: true`，`source_branch: "main"`）；只改文档，可以和本线其他入口并行 |
| 已发布、属于本线的 spec | `/feature-build #<spec号>` | 本线 checkout（`use_worktree: false`） |
| 本线刚合入的 spec | `/repo-maintain #<spec号>` | 本线 checkout（`use_worktree: false`） |
| 调度安排的规则修改等小任务 | 无，`prompt` 第一行写任务和完成条件 | 本线 checkout（`use_worktree: false`），Opus 5.6 · medium |

`prompt` 第一行是入口命令，第二行是 `上级：<本会话名> <本会话 id>`；`model`、`effort` 按模型表。出卡片后发给调度一行 `待开：<线名> · <入口命令> · <模型> <effort> · 卡片在 <本会话名> <本会话 id>`，由调度提醒用户来点。

顺序：feature-design 发布后，归本线的 spec 接着出 feature-build；feature-build 合入后出 repo-maintain，它完成后再出下一个 feature-build。

## 3. 上下沟通

- **向上**：入口会话的决策型问题原样转给调度，前面加 `<线名> · <入口> #<号>：`；操作型的你直接答复入口会话。
- **向下**：调度的答复和通知（决策结果、同步 `main`、合入、暂停、继续）用 SendMessage 转给入口会话，带上级标记。
- **回报**：入口到了节点（发布、可合入、合入、blocked、完成）时回报调度一行 `<线名> · <入口> #<号> · <状态> · <指针>`，中间进度不报。

## 4. 中断、暂停与换会话

- 入口会话因 API、网络或额度报错结束：按 matt-workflow [「进度与交接」](../../../docs/agents/matt-workflow.md#进度与交接)发续跑消息；连续两次没接上就回报调度。
- 暂停：让入口会话在下一个提交点停下并回报停在哪；继续时给原会话发续跑消息。
- 入口会话上下文超过约 300k：让它写换会话评论，再出同一入口命令的新卡片接续。
- 本会话上下文接近约 300k：把本线现状（入口会话 id、在做的票、未决项）回报调度，由调度开新线主控接手后本会话停止。

## Codex 下

Codex 没有会话工具，不用线主控：调度给用户一行命令，由用户在本线 checkout 直接运行入口。
