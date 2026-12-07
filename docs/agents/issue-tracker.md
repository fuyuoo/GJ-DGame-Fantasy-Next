# 工作项跟踪器

规格和工单使用 Gitea 仓库 `fuyulin/DGame-Fantasy-Next` 的 Issues。Pull Request 不进入分诊队列。裸编号 `#42` 按 Issue 编号处理，遇到 Pull Request 时按其 URL 识别。

从仓库根目录使用 `tea`，通过 `--repo fuyulin/DGame-Fantasy-Next` 指定目标仓库，`--login cq-gitea` 选择本实例的登录。其他开发者可替换为本机的 `tea` 登录名。发布规格或工单前，按仓库授权规则确认写入范围。

| 操作 | 命令 |
| --- | --- |
| 列出待分诊 Issue | `tea issues list --repo fuyulin/DGame-Fantasy-Next --login cq-gitea --kind issues --state open --labels <标签> --output json` |
| 读取 Issue 和评论 | `tea issues --repo fuyulin/DGame-Fantasy-Next --login cq-gitea --comments <编号>` |
| 发布规格或工单 | `tea issues create --repo fuyulin/DGame-Fantasy-Next --login cq-gitea --title <标题> --description <Markdown正文>` |
| 添加评论 | `tea comment --repo fuyulin/DGame-Fantasy-Next --login cq-gitea <编号> <评论正文>` |
| 添加标签 | `tea issues edit --repo fuyulin/DGame-Fantasy-Next --login cq-gitea --add-labels <新标签> <编号>` |
| 移除标签 | `tea issues edit --repo fuyulin/DGame-Fantasy-Next --login cq-gitea --remove-labels <旧标签> <编号>` |
| 关闭 Issue | `tea issues close --repo fuyulin/DGame-Fantasy-Next --login cq-gitea <编号>` |

批量查询时用 `--page` 翻页。更换分诊标签时，先添加新标签，再移除旧标签。标签及其含义见 [分诊标签](triage-labels.md)。

## 工单关系

把工单关联到来源规格时，在工单正文写 `Part of #<规格编号>`，并在来源规格中列出工单链接。阻塞关系使用 Gitea 的 Issue 依赖。可用 `tea api --repo fuyulin/DGame-Fantasy-Next --login cq-gitea '/repos/{owner}/{repo}/issues/<编号>/dependencies'` 查询，在同一路径用 `POST` 提交阻塞工单的 `owner`、`repo` 和 `index`。若仓库关闭了原生依赖，在正文写 `Blocked by: #<编号>`。

## Wayfinding operations

用带 `wayfinder:map` 标签的 Issue 记录地图，在地图中按顺序列出子工单。子工单写 `Part of #<地图编号>`，并使用 `wayfinder:research`、`wayfinder:prototype`、`wayfinder:grilling` 或 `wayfinder:task`。可接手的工单为仍开放、无人认领且所有阻塞项已关闭的第一项。

认领时用 `tea issues edit --repo fuyulin/DGame-Fantasy-Next --login cq-gitea --add-assignees <用户名> <编号>` 指派给自己。完成后评论记录答案，关闭工单，再把结论和链接写回地图。
