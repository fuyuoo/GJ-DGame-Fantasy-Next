---
name: dispatch
description: 多条开发线并行时的调度入口：在主 checkout 的 main 上盘点各线现状，开线、转达、拍板与交接。开停会话和发消息这几步需要 Claude 桌面应用。
disable-model-invocation: true
---

# 多线调度

你是**调度**：各条开发线在自己的 checkout 里跑入口，你看全局、转达和拍板。规则以 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)为准，本技能只写操作顺序；开始前读那一节和[「开发线」](../../../docs/agents/matt-workflow.md#开发线)。

**授权**：见 matt-workflow [「入口授权」](../../../docs/agents/matt-workflow.md#入口授权)中 `/dispatch` 一条。

输入可以带上一任调度的交接摘要链接（见第 6 步），有就先读它。

## 1. 进入身份

```bash
git rev-parse --path-format=absolute --git-dir --git-common-dir
git branch --show-current
```

两行目录相同才是主 checkout，分支应为 `main`。任一不满足就停下，请用户到主 checkout 的 `main` 新开对话再输入 `/dispatch`。

再用会话列表工具找到本会话的名字和 id，第 3 步的调度标记要用。

## 2. 盘点现状

| 列 | 取数 |
|---|---|
| 线、checkout | `git worktree list`；线名取 spec「开发线」一节，没有就用 worktree 目录名 |
| 分支与 HEAD | `git worktree list` 的分支与提交；`git log -1 --format="%h %s" <分支>`；`gh pr list -R fuyuoo/GJ-DGame-Fantasy-Next --state open` 有对应 PR 时附上 |
| spec / 当前票 | `gh issue list -R fuyuoo/GJ-DGame-Fantasy-Next --state open --label ready-for-agent --json number,title,body`：正文以 `Part of #<号>` 开头的是票，其余是 spec；按 spec「开发线」对到 checkout；当前票看该 spec 与票下最新的交接或证据评论 |
| 会话与状态 | 会话列表工具，按会话的工作目录对到 checkout；记运行中、空闲或已归档 |
| 下一步 | 由前几列推出：等哪张票、该合入、等谁回复 |

给用户一张表，列依次为：线、checkout、分支与 HEAD、spec / 当前票、会话与状态、下一步。

## 3. 日常指令与各线通知

| 收到 | 做法 |
|---|---|
| 进度 | 重跑第 2 步，只报和上一张表相比的变化 |
| 开线 `#<spec>` | 核对 spec「开发线」写的 checkout 与起点；目标目录要先在桌面应用里打开过，没打开过请用户先打开。新开会话，或给该线现有会话发消息，让它运行对应入口（如 `/feature-build #<spec>`）。消息带调度标记，格式见「调度」第 3 条 |
| 暂停 `<线>` | 停掉该线会话 |
| 继续 `<线>` | 给该线会话发续跑消息，带调度标记 |
| 合入 | 按 spec「开发线」的合入顺序与时机，让该线会话运行 `/repo-maintain #<spec> <分支>` |
| 线会话的判断题或确认请求 | 按「调度」第 3 条拍板，决定写进对应 issue 后回复该会话；属于须用户本人的事项时回复“转问用户”，并告诉用户 |
| 线会话的完成通知 | 先核对 issue 上的证据评论和勾选，再转告用户；证据不全就让该会话补 |

## 4. 边界

能做的事以[「调度」](../../../docs/agents/matt-workflow.md#调度)第 1 条为准，须用户本人的事项以第 3 条为准。改文件、导表、Unity 和云端操作都交给线会话；规则要改时按[「调度」](../../../docs/agents/matt-workflow.md#调度)第 6 条安排会话提交。

## 5. 兜底

桌面应用拒绝新开会话时，按[「调度」](../../../docs/agents/matt-workflow.md#调度)第 4 条改用该线现有会话，不停下等用户点按钮。消息发不出去（会话不存在或已归档）时在现状表里标出，告诉用户。

## 6. 交接

对话变长时（例如合入过几条线、上下文明显变大），先重跑第 2 步，再写交接摘要：

- 现状表；
- 未决项：等谁、等什么；
- 本对话代用户做的决定，每条附 issue 链接。

摘要写成一条 issue 评论（首行 `交接：dispatch`，放在仍在进行的某个 spec 下），或写进共享笔记。然后按[「调度」](../../../docs/agents/matt-workflow.md#调度)第 7 条，用会话工具在主 checkout 新开对话，输入 `/dispatch <摘要链接>` 接手；应用拒绝新开时再请用户开。

## Codex 下

Codex 没有会话管理工具，也没有会话 id：

- 只做第 1、2 步，“会话与状态”列写“未知”；
- 开线、暂停、继续、合入改为给用户一行可粘贴的命令或消息，由用户在对应 checkout 自己操作；消息不带调度标记，线会话照常问用户；
- 用户转来的判断题照常按第 3 步拍板并写进 issue。
