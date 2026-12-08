# Matt 工作流：本仓库约定

日常入口是 [feature-design](../../.agents/skills/feature-design/SKILL.md)（想法 → 已发布的 spec 与 tickets）、[feature-build](../../.agents/skills/feature-build/SKILL.md)（串行实现 → 设计对齐）和 [repo-maintain](../../.agents/skills/repo-maintain/SKILL.md)（复盘 → 架构优化 → 巡检 → PR 合并到 `main`），本文件是它们共用的仓库约定。Matt 命令读取 `.agents/skills/mattpocock/<命令名>/SKILL.md`。每一步的领域内容仍按 AGENTS.md「技能路由」读取。授权规则见 AGENTS.md「Matt 工作流衔接」。

## 编排约定

三个入口是**编排者**：串起流程模块，向用户提问、汇报和取得决定；不需要和用户对话的模块交给全新上下文的子代理执行。与子代理的沟通用**指针**（spec 号、ticket 号、分支名、前序提交、模块技能路径），不复述指针已能取到的内容。子代理只返回简短摘要，长报告写进 issue 评论或 `.agents/runs/` 下的报告并返回路径。

写代码的子代理一次只派一个，等它提交并经主代理复核后再派下一个；只读子代理可以并行。

## 各步约定

- **设计文档**：结构和状态定义见 [docs/design](../design/README.md)。grill 新功能前，先读[框架设计](../../Books/5-指令同步与客户端表现框架.md)和相关系统的 `设计.md`，判断该放在哪里。从某条 `想法/` 笔记开始 grill 时，结论写回这篇笔记，`status` 改为“打磨中”。spec 的 issue 建好后：回填想法笔记的 `issue`，`status` 改为“已立项”；在 `系统/<系统名>/` 下建立或更新 `设计.md`；在目录表里加一行或修改这一行，状态“规划”。
- **grill**：推荐答案先依据对应技能 reference 给出。首轮核对落位层（共享玩法 / GameLogic 表现 / 服务端 Entity·Hotfix）、Entity 所属 Scene、通信方式（Outer·Inner / Address / Roaming）、是否涉及配置表；已有依据明确且与当前工程一致的直接引用，只追问缺失或冲突。同时问清规则、界面和数值：本仓库没有独立的策划、美术和数值技能，grill 承担它们的提问。收尾前问一次能否拆成可各自上线的两个 spec；一个 spec 以约 5 张票为宜。
- **spec**：按 `/to-spec` 原文起草，固定加一节**影响与取代**：
  - 受影响的系统文档：`docs/design/系统/<系统>/` 列表，包括依赖它的下游系统。
  - 被取代的说法：每行“旧说法 → 新说法”。设计对齐按这张表搜全库。

  Implementation Decisions 注明所属技能和红线；测试接缝选可实际运行的 Headless 固定用例、Unity PlayMode、`dotnet build` 或 `GameServer/Tests`。验收每行写明环境、验证方式与是否必需。
- **spec 评审**：发布前派一个只读子代理，只给 spec 草稿路径和本条清单，不提供创作过程。逐项检查：目标与范围之外是否清楚；规则边界和失败情况是否写全；数值与开关是否走 Luban；依赖的系统、协议与配置是否列出；每条验收是否可观察、可运行；「影响与取代」是否完整。意见交给用户逐条决定，采纳的改回草稿。
- **tickets**：按 `/to-tickets` 原文起草。纵向切片通常是“协议 → 服务端 Handler → 共享玩法 → 客户端表现”；每张 ticket 注明所需技能和验证命令。协议导出或 Luban 导表单独成票并前置。需要用户确认的票（草图、手感取舍）排在最前，只阻塞真正依赖其结论的票。最后一张固定为整局验收票，被其余全部 ticket 阻塞。
- **实现适配**：本段覆盖上游 `/implement-spec` 的 worktree、并行实现、任务模板及 merger 步骤。集成分支 `feat/<spec号>-<短名>` 从最新 `main` 在主 checkout 创建，按 frontier 串行委派全新上下文的实现子代理，票直接提交到集成分支。没有独立分支需要合并，由主代理核对每票的提交范围、工作区和验收证据，不再派合并代理。最后的 Standards / Spec 独立双轴评审保留。

## 短委派

实现子代理正文只写三项，其余引用本页「实现子代理须知」：

```text
票据：#N
前序提交：SHA
本票注意：差异、依赖证据指针；先读 docs/agents/matt-workflow.md#实现子代理须知
```

## 进度与交接

- 按新阶段结果、阻塞和下一步汇报；等待时说明条件。长回执归档，只返回本轮数量、终态和失败摘要。
- 接手时现查分支、工作区和票状态。完成后只留结果与证据指针，历史保留在 issue / PR 或原报告。
- 交接评论第一行固定格式（见各入口），供下一个入口和复盘定位。

## 实现子代理须知

每个实现子代理开始前读本节。

1. **位置**：主 checkout 的当前集成分支，不建 worktree 或新分支。
2. **Editor**：复用已核对的 MCP 或项目 CLI；首次或目标、连接变化时按 [unity-cli](../../.agents/skills/unity-cli/SKILL.md) 核对。Editor 操作串行。
3. **导表**：按 [luban-dev](../../.agents/skills/luban-dev/SKILL.md) 的 preview → approve → apply 执行，不手改生成产物。
4. **协议**：按 [fantasy-add-message](../../.agents/skills/fantasy-add-message/SKILL.md) 改协议源文件并一次导出两端，不手改生成产物。
5. **证据**：按改动内容取证；写测试前读[编码与评审约定](coding-standards.md#测试约束)。
   - 共享玩法、规则、配置：`python .agents/scripts/workflow.py verify --profile pre-merge`（含 Headless 固定用例与 JSON 回放比较）。
   - 服务端：`dotnet build GameServer/Server/Server.sln --nologo` 零错误；涉及合并权威时加跑 `GameServer/Tests/MergeAuthority`。
   - 客户端：Unity 编译通过，`DGame.MergeBoard.PlayModeTests` 零失败、零跳过；界面或表现改动加真实 Play 截图。作为证据的截图放到 `.agents/runs/<run-id>/`，关键图贴到 ticket。
6. **提交**：只暂存本票文件，提交信息用中文，末尾带当前会话要求的署名。
7. **收尾**：在 ticket 下用中文贴证据（命令、结果、偏差、blocked 原因）；按证据勾选 ticket 正文的验收复选框，勾不上的项在评论写明原因。issue 由主代理关闭。

## 整局验收票

- 关闭前在集成分支 HEAD 上跑完「合并门槛」全部检查；同一 HEAD 上已跑过、且之后没有改动的报告直接引用。
- 按 spec 验收逐条列证据（测试名、截图、运行报告），结论只用“已验证 / blocked / 未验证”，写回 spec issue。
- “试玩”类验收没有人玩过就记“未验证”；自动运行和理论推断不能替代。未授权的构建记未验证。

## 合并门槛

仓库暂无 CI，[repo-maintain](../../.agents/skills/repo-maintain/SKILL.md) 合并前在同步 `main` 后的 HEAD 上本地执行，全部通过才合并：

1. `python .agents/scripts/workflow.py verify --profile pre-merge` 结果为 passed。
2. `dotnet build GameServer/Server/Server.sln --nologo` 零错误。
3. Unity 重新编译成功，`DGame.MergeBoard.PlayModeTests` 零失败、零跳过。Editor 无法连接时停下报告 blocked，不合并。
