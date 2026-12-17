---
name: spec-retro
description: 单个 spec 合入后的复盘：读该 spec 链路上的会话日志，候选交用户挑选，选中的规则改进单独开 PR 合并到 main，其余进改进队列。参数为 spec issue 号。
disable-model-invocation: true
---

# 单 spec 复盘

**上级**：消息里有上级标记时，本技能里所有向用户提问、交用户决定的步骤，一律按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。派子代理的模型按[「模型」](../../../docs/agents/matt-workflow.md#模型)。

输入是已合入的 spec issue 号，由 [feature-build](../feature-build/SKILL.md) 合入后交接。在新对话、从 `main` 切出的新 worktree 里运行，不占开发线 checkout，和下一个 spec 的实现并行。本技能按 matt-workflow 的「编排约定」运行。

**授权**：见 matt-workflow [「入口授权」](../../../docs/agents/matt-workflow.md#入口授权)中 `/spec-retro` 一条。

## 1. 定位

- spec issue 已关闭且有 `交接：feature-build` 评论才开始，否则停下报告。spec 下已有 `复盘：` 评论说明做过了，直接结束。
- 从最新 `origin/main` 建复盘分支 `retro/<spec号>`；已存在时切过去续跑。

## 2. 复盘

派全新复盘子代理，按 `.agents/skills/mattpocock/retro/SKILL.md` 原文执行，只看本 spec：用 spec 下交接评论（`交接：`）与换会话评论（`换会话：`）的第一行原文，在本机会话日志里搜（Claude Code 为用户配置目录 `projects` 下本仓库对应目录的 `*.jsonl`，Codex 为 `~/.codex/sessions/`）。命中的会话里只取运行过入口技能的，其余只是读过该 issue；Claude Code 的子代理日志在同名目录 `<会话id>/subagents/agent-*.jsonl`，实现过程在那里，一并读。

只产出建议，不动手。每条候选注明落点（技能正文、AGENTS.md 导航、自动检查 `workflow.py` 或工具）、本 spec 内出现次数，以及[改进队列 #466](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/466) 里有没有同类。另从日志统计两组数字，随候选一并返回：每个会话和子代理的 token 用量（未缓存输入、缓存写入、缓存读取、输出）及各会话派出的子代理数；Unity 编译与测试每个阶段的实际时长、轮询次数和期限到期次数。日志里没有的项写“无数据”。

## 3. 挑选与落地

1. 候选按严重程度、收益与改动成本交给用户挑选。推荐项只给多次出现的问题（本 spec 内两次以上，或队列里已有同类）；只出现一次的默认进队列。
2. 本技能只改 `*.md`。选中项落点是自动检查或工具的，进改进队列，由定期维护或工具链 spec 去做。
3. 选中项落地（几行的改动由主对话直接做，其余派实现子代理），按 matt-workflow「验证原则」第 5 条同时删掉或合并一条旧的，单独提交，说明以“复盘改进 #<spec号>”开头。
4. 未选的追加到改进队列并写来源 spec；同类已在队列里的只在那一行补来源。

完成条件：候选已交给用户，选中项已提交，其余已进改进队列。

## 4. 合入

没有选中项时不开 PR，删除复盘分支。有选中项时先运行 `python -X utf8 .agents/scripts/workflow.py worktree-env --apply` 补齐环境，再按 [feature-build](../feature-build/SKILL.md) 第 3 步第 1–5 条执行，把“集成分支”换成复盘分支；只改 `*.md` 时门槛引用上次的 Unity 步骤（见 matt-workflow「合并门槛」末段）。PR 正文不写 `Closes`，列选中的复盘改进与来源。

完成条件：PR 已合并到 `main`、复盘分支已删除；或没有选中项；或已停下并报告阻塞原因。

## 5. 收尾

在 spec issue 发评论，第一行固定为 `复盘：spec-retro #<spec号> <PR 号或“无改动”>`，其后写选中项、进队列的项、两组统计数字的摘要和报告路径。向用户汇报同样内容。
