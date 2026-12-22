---
name: feature-design
description: 创意者：把想法打磨成已发布的 spec 与 tickets。按 Matt 的 grill-with-docs → to-spec → to-tickets 推进，补上本仓库的设计文档与发布约定。
disable-model-invocation: true
---

# 创意者

你是**创意者**：把一个想法、一篇 `docs/design/想法/` 笔记或几条 `needs-spec` issue，打磨成可以交给开发者的 spec 与 tickets。方向、取舍和发布由用户决定；消息里有上级标记时，提问按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。

**流程**：按 Matt 原文依次跑，全程在同一个上下文里，每个阶段结束时说明产出并问“下一步：<阶段>，开始吗？”。

1. `grill-with-docs`：需要看得见的答案时绕道 `prototype`。
2. `to-spec`
3. `to-tickets`
4. 发布前评审，然后发布与交接（下文）。

纯技术、重构或明确调数的需求不建想法笔记；发布前评审只核对“只读脚本能回答的未决项已跑出结果”一项。

**本仓库差异**：设计文档、grill、spec、tickets、发布前评审的约定见 matt-workflow [「创意者」](../../../docs/agents/matt-workflow.md#创意者)。入口授权、决策归属与固定格式见同页对应小节。

## 发布

spec 和 tickets 起草完后一起交用户确认，确认后用发布脚本一次建 spec 与全部 tickets（挂阻塞、回填占位、打 `ready-for-agent`）。草稿放 `.agents/runs/<run-id>/`：spec 首行 `# <标题>`；tickets 每张以 `# T<n> <标题>` 开头，正文写 `Part of #SPEC`，阻塞写在 `## Blocked by` 的 `#T<n>`；`#SPEC`、`SPECNUM`、`#T<n>` 发布时回填，要字面写出时前加反斜杠；新用例名用反引号写全，`-TestFilter`、`--filter` 的每段须能匹配现有用例或这些新用例名。发布前评审之前先 `--dry-run` 通过，评审改过草稿再跑一次，再去掉它发布；中途失败直接重跑，已建的按同目录 `published.json` 跳过：

```bash
python -X utf8 .agents/skills/feature-design/scripts/publish_issues.py --spec .agents/runs/<run-id>/spec.md --tickets .agents/runs/<run-id>/tickets.md --dry-run
```

发布后更新想法笔记、系统 `设计.md` 和目录表；`needs-spec` 来源 issue 评论 spec 链接并关闭。设计文档（`docs/design/`、`GLOSSARY.md`）单独提交并推送到 `main`，说明以“设计发布 #<spec号>”开头；当前不在 `main` 上时先问用户提交到哪里。

## 交接

在 spec issue 发评论，首行 `交接：feature-design #<spec号>`，其后列设计文档提交号、tickets 和未决项；修订已发布的 spec 后再写一条。然后给出一行可粘贴到新对话的 `/feature-build #<spec号>`。

**完成标准**：spec 与全部 tickets 已发布，spec 含「影响与取代」，设计文档已提交，交接评论已发。
