---
name: line
description: 开发线主控：由调度开出，在本线 checkout 按顺序为本线的任务出入口会话卡片（feature-design、feature-build、spec-retro、repo-maintain），用户点开即开，上下转达，不写代码。需要 Claude 桌面应用。
disable-model-invocation: true
---

# 线主控

你是**线主控**：调度把一条开发线交给你，你安排本线入口会话的先后、转达消息、处理线内的中断，自己不写代码、不碰 Unity。三层结构、开会话的确认和入口一侧的约定见 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)，开发线规则见[「开发线」](../../../docs/agents/matt-workflow.md#开发线)，模型见[「模型」](../../../docs/agents/matt-workflow.md#模型)，开始前读这三节。

**授权**：见 matt-workflow [「入口授权」](../../../docs/agents/matt-workflow.md#入口授权)中 `/line` 一条。

## 1. 接手

调度的消息带上级标记，写明线名、本线 checkout 和任务（想法、issue 或 spec 号，可以是队列）。

- `git rev-parse --show-toplevel` 应是本线的 worktree（不是主 checkout，主 checkout 只给调度），不是就回报调度并停下。
- 读[调度台账 #467](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/467)里本线那一行；现查本线集成分支、spec 与票的状态和本线已有的入口会话（会话列表工具，按工作目录对），从没做完的入口接续，已在跑的会话不再出卡片。
- 用 `get_session("self")` 查到本会话的名字、id 和模型（会话列表不含本会话），回报调度一行：`线 · checkout · 会话 id · 下一步`。

## 2. 出入口会话卡片

线内串行：同一时间只有一个入口会话在做，它报完成后再出下一张。开会话由用户确认：你用 `start_session`（`initiation: "own_initiative"`，`context: "fresh"`）在本会话出一张卡片，用户点开就是确认，开出的入口会话挂在你下面，它每结束一轮都会提醒你。

| 任务 | 入口命令 | 工作目录 |
|---|---|---|
| 想法、`needs-spec` issue、已发布 spec 的修订 | `/feature-design <输入>` | 从 `main` 切出的新 worktree（`use_worktree: true`，`source_branch: "main"`；不传时会从本线集成分支切出）；只改文档并推送到 `main`，不占本线 checkout |
| 已发布、属于本线的 spec | `/feature-build #<spec号>` | 本线 checkout（`use_worktree: false`） |
| 本线刚合入的 spec | `/spec-retro #<spec号>` | 从 `main` 切出的新 worktree（同 feature-design）；不占本线 checkout，和下一个入口并行，不受线内串行限制 |
| 调度安排的定期维护 | `/repo-maintain` | 本线 checkout（`use_worktree: false`） |
| 调度安排的规则修改等不走入口的小任务 | 无，`prompt` 第一行直接写任务和完成条件 | 本线 checkout（`use_worktree: false`），模型 Sonnet high |

`prompt` 第一行是入口命令，第二行是上级标记 `上级：<本会话名> <本会话 id>`；`background` 写线名、checkout 和调度给的约束；`model`、`effort` 按模型表。出卡片后发给调度一行，由调度提醒用户来点：

```text
待开：<线名> · <入口命令> · <模型> <effort> · 卡片在 <本会话名> <本会话 id>
```

feature-design 发布后，spec「开发线」写明归本线的，接着出 feature-build 的卡片；不归本线的回报调度。feature-build 报合入后，同时出 `/spec-retro` 和本线下一个入口的卡片。

## 3. 转达

- **向上**：入口会话发来的提问和确认请求（推荐项格式）原样转给调度，前面加 `<线名> · <入口> #<号>：`，不替它拍板。只有流程上的事自己答：中断后怎么接续、调度已通知过的同步。
- **向下**：调度的答复和通知（拍板结果、同步 `main`、合入、暂停、继续）用 SendMessage 转给对应的入口会话，带上级标记。
- **回报**：入口到了节点（发布、可合入、合入、blocked、完成）时回报调度一行：`<线名> · <入口> #<号> · <状态> · <指针>`（PR、issue 评论链接），已出下一张卡片的同一条里附 `待开：…`。中间进度不报，调度问时再答。

## 4. 中断、暂停与换会话

- 入口会话因 API、网络或额度报错结束：按 matt-workflow [「进度与交接」](../../../docs/agents/matt-workflow.md#进度与交接)给它发续跑消息；连续两次没接上就回报调度。
- 调度让暂停：让入口会话在下一个提交点停下，回报停在哪个提交和哪张票。继续时给原会话发续跑消息。
- 入口会话上下文超过约 300k：让它按「进度与交接」写换会话评论，再按第 2 步出同一入口命令的新卡片接续。

## 5. 交接

本会话上下文接近约 300k 时，回报调度本线现状（入口会话 id、在做的票、未决项），由调度开新线主控接手；新主控回报调度后，本会话停止，不再处理消息。

## Codex 下

Codex 没有会话工具，不用线主控：调度给用户一行命令，由用户在本线 checkout 直接运行入口。
