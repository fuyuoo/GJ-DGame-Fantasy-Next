# 工作项跟踪器

规格和工单使用 GitHub 仓库 `fuyuoo/GJ-DGame-Fantasy-Next` 的 Issues。Pull Request 不进入分诊队列。裸编号 `#42` 按 Issue 编号处理，遇到 Pull Request 时按其 URL 识别。

从仓库根目录使用 `gh`，通过 `-R fuyuoo/GJ-DGame-Fantasy-Next` 指定目标仓库，登录用本机 `gh auth login` 的账号。发布规格或工单前，按仓库授权规则确认写入范围。

| 操作 | 命令 |
| --- | --- |
| 列出待分诊 Issue | `gh issue list -R fuyuoo/GJ-DGame-Fantasy-Next --state open --label <标签> --json number,title,labels,assignees` |
| 读取 Issue 和评论 | `gh issue view -R fuyuoo/GJ-DGame-Fantasy-Next <编号> --json number,title,state,labels,body,comments`（非交互终端下 `--comments` 只输出评论，不含正文） |
| 发布规格与全部工单 | `python -X utf8 .agents/skills/feature-design/scripts/publish_issues.py --spec <草稿> --tickets <草稿> [--dry-run]`（草稿格式见 [feature-design](../../.agents/skills/feature-design/SKILL.md) 第 4 步） |
| 单独建一张工单 | `gh issue create -R fuyuoo/GJ-DGame-Fantasy-Next --title <标题> --body-file <Markdown文件> [--blocked-by <编号,…>]` |
| 添加评论 | `gh issue comment -R fuyuoo/GJ-DGame-Fantasy-Next <编号> --body <评论正文>` |
| 添加标签 | `gh issue edit -R fuyuoo/GJ-DGame-Fantasy-Next <编号> --add-label <新标签>` |
| 移除标签 | `gh issue edit -R fuyuoo/GJ-DGame-Fantasy-Next <编号> --remove-label <旧标签>` |
| 关闭 Issue | `gh issue close -R fuyuoo/GJ-DGame-Fantasy-Next <编号>` |

批量查询时用 `--limit` 调整数量（默认 30）。更换分诊标签时，先添加新标签，再移除旧标签。标签及其含义见 [分诊标签](triage-labels.md)。

## 工单关系

把工单关联到来源规格时，在工单正文写 `Part of #<规格编号>`，并在来源规格中列出工单链接。阻塞关系使用 GitHub 的 Issue 依赖（gh ≥ 2.94）：建票时 `gh issue create … --blocked-by <编号,…>`，已有工单用 `gh issue edit -R fuyuoo/GJ-DGame-Fantasy-Next <编号> --add-blocked-by <编号>`，查询用 `gh issue view -R fuyuoo/GJ-DGame-Fantasy-Next <编号> --json blockedBy`。整批发布 spec 与 tickets 用上表的发布脚本，它一并挂好阻塞关系。

## Wayfinding operations

用带 `wayfinder:map` 标签的 Issue 记录地图，在地图中按顺序列出子工单。子工单写 `Part of #<地图编号>`，并使用 `wayfinder:research`、`wayfinder:prototype`、`wayfinder:grilling` 或 `wayfinder:task`。可接手的工单为仍开放、无人认领且所有阻塞项已关闭的第一项。

认领时用 `gh issue edit -R fuyuoo/GJ-DGame-Fantasy-Next <编号> --add-assignee @me` 指派给自己。完成后评论记录答案，关闭工单，再把结论和链接写回地图。
