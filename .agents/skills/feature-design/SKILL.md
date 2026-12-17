---
name: feature-design
description: 功能设计段导航：从想法到已发布的 spec 与 tickets，按现有流程逐步推进并主动提示下一步。
disable-model-invocation: true
---

# 功能设计段导航

**上级**：消息里有上级标记时，本技能里所有向用户提问、交用户决定的步骤，一律按 matt-workflow [「调度」](../../../docs/agents/matt-workflow.md#调度)第 3 条发给上级。派子代理的模型按[「模型」](../../../docs/agents/matt-workflow.md#模型)。

你是**导航**：判断当前走到哪一步，按现有流程执行这一步，完成后提示下一步。每个阶段照常向用户提问，方向、取舍和发布都由用户决定。全部阶段在同一个对话里连续推进；终点是一行交给 [feature-build](../feature-build/SKILL.md) 的命令，由用户开新对话执行。

开始前读 [matt-workflow](../../../docs/agents/matt-workflow.md)，各阶段的仓库约定以它为准。

**授权**：用户在第 4 步确认发布，即授权建 spec 与 tickets，并把设计文档提交、推送到 `main`；只限文档。

## 1. 定位

输入可能是一句新想法、一篇 `docs/design/想法/` 笔记、已有 spec 号，或分诊时留下的 issue 号（可以一次给几条相关的）。从仓库已有标记判断进度，不另建状态文件：

| 标记 | 说明走到了 |
|---|---|
| 只有想法或草稿笔记 | 起点 |
| 带 `needs-spec` 的 issue | 起点；issue 正文和评论就是想法的输入，spec 发布后在这些 issue 评论 spec 链接并关闭 |
| 笔记 status 为“打磨中” | grill 已开始，读笔记里的结论继续 |
| 笔记 status 为“已立项”且有 `issue` | spec 已发布；查 tickets 是否已发布 |

## 2. 分流

用一句话告诉用户分流结果和理由，用户可以纠正：

| 类型 | 阶段 |
|---|---|
| 新玩法、规则变化、界面或表现变化 | 想法笔记 → grill → spec → tickets → 发布前评审 |
| 纯技术、重构或明确调数 | grill → spec → tickets → 前提核对（发布前评审里“只读脚本能回答的问题已跑出结果”一项） |

新玩法先在 `docs/design/想法/<名>.md` 建想法笔记（frontmatter 含 `status: 草稿` 与空的 `issue`），记下目标、玩家体验和已知约束，再开始 grill。

## 3. 逐阶段推进

每个阶段结束时说明产出了什么、写在哪里，然后问：“下一步：<阶段>，开始吗？”用户确认后在同一对话里继续。

- **grill**：按 `.agents/skills/mattpocock/grill-with-docs/SKILL.md` 原文执行，并遵守 matt-workflow 的 grill 约定。结论写回想法笔记，status 改为“打磨中”。
- **spec**：按 `.agents/skills/mattpocock/to-spec/SKILL.md` 原文起草，加上 matt-workflow 的 spec 约定（含「影响与取代」）。
- **tickets**：按 `.agents/skills/mattpocock/to-tickets/SKILL.md` 原文起草，遵守 matt-workflow 的 tickets 约定，最后一张为整局验收票。
- **发布前评审**：按 matt-workflow 的发布前评审约定交给只读子代理。

## 4. 发布

spec 和 tickets 起草完成后，一起交给用户确认，确认后用发布脚本一次建 spec 与全部 tickets（挂阻塞、回填占位、打 `ready-for-agent`）。草稿放 `.agents/runs/<run-id>/`：spec 首行 `# <标题>`；tickets 每张以 `# T<n> <标题>` 开头，正文写 `Part of #SPEC`，阻塞写在 `## Blocked by` 的 `#T<n>`；`#SPEC`、`SPECNUM`、`#T<n>` 发布时回填，要字面写出时前加反斜杠。先 `--dry-run` 核对标题、阻塞图与占位统计，再去掉它发布；中途失败直接重跑，已建的按同目录 `published.json` 跳过：

```bash
python -X utf8 .agents/skills/feature-design/scripts/publish_issues.py --spec .agents/runs/<run-id>/spec.md --tickets .agents/runs/<run-id>/tickets.md --dry-run
```

发布后按 matt-workflow 的设计文档约定：回填想法笔记的 `issue`、status 改为“已立项”，建立或更新 `docs/design/系统/<系统名>/设计.md`，目录表对应行状态为“规划”。

然后把这些设计文档（`docs/design/` 与 `GLOSSARY.md`）单独提交并推送到 `main`，说明以“设计发布 #<spec号>”开头；当前不在 `main` 上时先问用户提交到哪里。

完成条件：spec 与全部 tickets 已发布，spec 含「影响与取代」，想法笔记、系统文档和目录表已按规则更新并提交。

## 5. 交接

在 spec issue 写交接评论，第一行固定为 `交接：feature-design #<spec号>`，其后列设计文档提交号、tickets 和未决项。然后输出一行可直接粘贴到新对话的命令：

```text
/feature-build #<spec号>
```

并说明：实现在新对话里进行，只依赖 spec、tickets 和仓库文档。

完成条件：每个已发布的 spec 都有一条首行为 `交接：feature-design #<spec号>` 的评论，一次发布多个 spec 时逐个写，修订已发布的 spec 后也再写一条（正文注明修订内容）；复盘靠这一行定位设计会话。
