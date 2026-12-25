# GameUnity/AGENTS.md

本文件补充仓库根目录 [AGENTS.md](../AGENTS.md)，只适用于 `GameUnity/` Unity 工程及其子目录。仓库级规则、用户优先级和通用编码准则继续有效。

## 工程事实

- Unity 工程根目录是当前目录 `GameUnity/`。
- 主启动场景是 `Assets/Scenes/GameStart/GameStart.unity`。
- 项目解决方案是 `GameUnity.sln`。
- 项目级 Unity CLI 是工程目录的 `GameUnity/Tools/unity.exe`。
- 配置源文件位于仓库根目录 `../GameConfig/`，不是 `GameUnity/Configs/`。
- 业务配置通过 Luban 配表。二合玩法的初始状态、规则数据和 GM 菜单条目从 Luban 生成配置读取，由宿主转换成共享核心的规则配置。联机棋盘须登录并同步，没确认的操作按账号存在本机、重新登录后接着同步（`MergeBacklogStore`），GM 离线棋盘独立保存和清空。
- Unity 版本取 `ProjectSettings/ProjectVersion.txt`；直接 CLI 路径和版本首次使用时核对。Pipeline 能力以本项目注册命令及包内 `Documentation~` 为准。
- Unity 查询、对象操作、编译和测试使用原生工具；已加载 MCP 通过 `editor_status` 核对当前工程，CLI 使用显式工程路径。调用、版本核对和接入规则统一见 [unity-cli 技能](../.agents/skills/unity-cli/SKILL.md)。

## DGame 任务分级与技能路由

涉及 DGame API 名称、程序集边界、资源地址、UI 节点前缀、事件接口、热更流程或 Luban 表结构时，不按 L1 处理。

| 场景 | 必须读取 |
|------|----------|
| 文件落位、程序集边界、启动流程 | `../.agents/skills/dgame-dev/references/architecture.md` |
| UI 生命周期、窗口、Widget、IUIController | `../.agents/skills/dgame-dev/references/ui-lifecycle.md`、`../.agents/skills/dgame-dev/references/ui-patterns.md` |
| 资源加载、释放、场景切换资源整理 | `../.agents/skills/dgame-dev/references/resource-api.md`、`../.agents/skills/dgame-dev/references/resource-patterns.md` |
| 迁入来源素材、图片导入设置、图集；特效（新做或迁入）、UI 粒子及其测试断言 | `../.agents/skills/dgame-dev/references/asset-import.md` |
| 热更资源包、YooAsset 下载链路 | `../.agents/skills/dgame-dev/references/hotpatch-workflow.md` |
| 整包、AB、Jenkins、ReleaseTools | `../.agents/skills/dgame-dev/references/build-pipeline.md` |
| 热更代码、HybridCLR、AOT 泛型 | `../.agents/skills/dgame-dev/references/hotfix-workflow.md` |
| 模块 API、DataCenterModule、MemoryPool、Audio、Fsm | `../.agents/skills/dgame-dev/references/modules.md` |
| 事件系统和事件反模式 | `../.agents/skills/dgame-dev/references/event-system.md`、`../.agents/skills/dgame-dev/references/event-antipatterns.md` |
| Luban 配置消费 | `../.agents/skills/dgame-dev/references/luban-config.md`；编辑配置时使用 `../.agents/skills/luban-dev/` |
| 红点系统 | `../.agents/skills/dgame-dev/references/reddot-system.md` |
| 命名、UI 节点前缀、代码规范 | `../.agents/skills/dgame-dev/references/naming-rules.md` |
| 排障 | `../.agents/skills/dgame-dev/references/troubleshooting.md` |
| Fantasy Unity 客户端、Session/连接、消息处理器、协议和 Roaming | `../.agents/skills/fantasy-unity/SKILL.md`（客户端接入）和 `../.agents/skills/fantasy/SKILL.md`（框架规则与 reference 索引）；新增协议消息时读取 `../.agents/skills/fantasy-add-message/SKILL.md`；影响服务端协议或 Handler 时同时读取 `../GameServer/AGENTS.md` |
| Unity CLI / MCP | `../.agents/skills/unity-cli/SKILL.md`；组合验证按需使用 `../.agents/scripts/workflow.py` |

处理 DGame 代码时优先使用 `dgame-dev`；内容以当前源码、目录和 API 为准。配置表结构、Excel、导表脚本和 `GameConfig/` 数据优先使用 `luban-dev`，再使用 `dgame-dev` 处理运行时消费。

## 核心约束

1. **分层落位**：框架运行时放 `Assets/DGame/Runtime`；编辑器工具放 `Assets/DGame/Editor`，项目专用 Editor 工具（如 UI 生成器、图集导出）放 `Assets/Editor`（Assembly-CSharp-Editor）；热更业务放 `Assets/Scripts/HotFix/GameLogic`；配置生成代码放 `Assets/Scripts/HotFix/GameProto`。
2. **优先复用 DGame 封装**：新增服务前先确认 `GameModule`、`DGame/Runtime/Module` 和 `GameLogic/Module` 是否已有封装。
3. **模块访问**：业务层通过 `GameLogic.GameModule.XXX` 访问模块，不在业务层散落 `ModuleSystem.GetModule<T>()`。
4. **异步优先**：IO、资源、场景等耗时操作优先使用 `UniTask`，不要新增 Coroutine 工作流。
5. **资源必须释放**：普通资源加载与 `UnloadAsset` 成对；实例化 GameObject 由实例销毁触发资源引用回收。
6. **事件解耦**：UI 内监听用 `AddUIEvent`；跨模块事件用 `GameEvent` 或 `[EventInterface(EEventGroup...)]`。
7. **生成产物不手改**：Luban 的 `GameProto/LubanConfig`、事件和模块 Source Generator 产物应修改源定义后重新生成。
8. **资源文件边界**：不直接编辑 Scene/Prefab YAML、GUID 或 `.meta` 文件来替代 Unity 资源数据库操作；新增源文件的 `.meta` 由 Unity 生成。
9. **工程绑定**：Unity CLI、Editor、Player 和资源验证必须绑定当前 `DGame/GameUnity` 的规范化绝对路径，不使用其他 Unity 工程结果替代。
10. **敏感信息**：Pipeline 实例描述文件和运行时响应中的鉴权信息不得写入日志、报告或提交内容。
11. **界面节点绑定只用生成**：业务界面（`Assets/Scripts/HotFix/GameLogic/UI/`）的节点引用只来自生成的 `UI/Gen/<类名>_Gen.g.cs` + Prefab 上的 `UIBindComponent`；改 Prefab 后用生成器入口 `GenerateBindings` 重新生成（用法见 [ui-patterns.md](../.agents/skills/dgame-dev/references/ui-patterns.md#生成器入口)）。不手写按路径、名字或子节点序号查找节点，pre-merge 红线 `ui node lookup by path` 拦截 `GameLogic/UI/` 与 `Tests/PlayMode/`。要绑定的节点按前缀命名（[naming-rules.md](../.agents/skills/dgame-dev/references/naming-rules.md#ui-节点前缀)），未绑定的保留来源名；从来源迁入的节点改名登记到[节点改名对照](../docs/design/系统/棋盘与生产/基准/节点改名对照.md)。

### 界面素材与动效

- **素材先还原**：所有界面、图标和棋子图都使用来源工程 `D:\Games\Client\GameClient\Assets\GameResource` 的素材（归用户所有，可直接迁入）；spec 指定用策划先行版素材的，按 spec。做界面时第一步按来源工程的布局和素材还原，再按 spec 调整；不画新草图，不用占位图替代已有素材。对照基准用运行中的来源工程截图；节点显隐有一部分由代码控制，以来源代码为准。已取的基准（棋盘页、订单栏、奖励弹窗的运行态截图、层级导出和显隐规则）在 [docs/design/系统/棋盘与生产/基准](../docs/design/系统/棋盘与生产/基准/)，缺的界面从运行中的来源工程补取后放进同一目录，不用其他旧截图代替；基准截图以 JPEG 入库，过程帧只留取图说明点名的几张。素材随功能分批迁入本工程 YooAsset 资源分组。
- **照策划先行版写字号要换算**：工程字体的汉字宽度只占字号的 85%，`Text` 的字号填“策划版字号 ÷ 0.85”取整（如 36 填 42），再看三档屏幕、中英文有没有溢出。日程窗口用 `StarFont` 换算，那里直接写策划版的数字。
- **程序动效用 DOTween**：界面弹窗、按钮反馈、飞行、缩放、渐隐、数值滚动等能用补间表达的效果，优先用工程内 DOTween（`Assets/Plugins/Demigiant/DOTween`）实现，用 UniTask 等待完成。不为这类效果新增动画库或 Animator 状态机。写法：
  - 补间和 Sequence 用 `SetLink(gameObject)` 绑定宿主对象，Sequence 加 `SetTarget`，对象销毁时自动回收。
  - 同一对象重播前先 `DOTween.Kill(target)`；中断或跳到终态时 `DOKill(complete: true)`，窗口关闭时清理本窗口启动的补间。
  - 等待补间的 UniTask 绑定窗口或会话的取消令牌，取消后不再推进表现。
  - 补间只改显示，不调用玩法指令、不改逻辑状态。
- **动效参数可在 Play 中调**：时长、延迟、位移和缩放幅度、`Ease`、`AnimationCurve` 不写死成代码常量，放进该功能的 ScriptableObject（类型定义在 `GameLogic`，资源放 `BundleAssets` 按地址加载），起播时现读字段，不缓存成 `const`、`static` 或初始化时的副本。这样 Play 中在 Inspector 改值下一次播放即生效，退出 Play 后值保留在资源里，调效果不用改代码、不重新编译。策划要改或影响玩法判定的数值进 Luban 表。链接进 `GameClientTests` 的纯逻辑文件不能引用 Unity，其中的时长改成带默认值的参数，由界面层从 ScriptableObject 取值传入。从来源工程还原、按帧换算出的固定值（如 `0.23333334f`）不必主动迁，要调时再迁。写法见 [ui-patterns](../.agents/skills/dgame-dev/references/ui-patterns.md#动效参数)。
- **表现层延迟结算**：玩法逻辑在指令提交时立即结算，界面不直接显示最新逻辑值。每个逻辑结果生成表现任务，任务完成时才更新对应显示；花费立即扣减，收益落地兑现；播放中任务涉及的格子或订单卡锁定，其余操作不等待。关闭界面、切后台、按服务器快照恢复（有分歧）时清空表现任务，按完整状态重建；没有分歧的重连不清空。动画时长和路径只在客户端，不进入共享逻辑。任务清单见对应 spec 和[框架设计](../Books/5-指令同步与客户端表现框架.md)第 3 节。
- **表演向过场**：开场、剧情、换天庆祝等表演向动画，参考来源工程已有的动画、Spine 和特效资源迁入后修改，不从零手写补间。

### Fantasy Unity 项目边界

- Fantasy 客户端框架位于 `Assets/Scripts/HotFix/Fantasy-Next.Unity`，是上游包的热更源码副本。本地适配限于收发日志和客户端推送订阅；升级时按 `GameLogic/DataCenter/ReadMe.md` 合并带 `DGame 本地改动` 标记的代码。
- 业务通过 `GameClient.Instance` 收发消息；在模块 `OnInit` 调用 `RegisterMsgHandler<T>` 即可订阅推送，不写转发 Handler。订阅跨 Session，优先于原生 Handler；无订阅时才走原生处理器。
- `Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol` 是协议导出产物；协议源和导出配置以仓库根目录 `GameServer/Tools/ProtocolExport/NetworkProtocol`、`GameServer/Tools/ProtocolExport/ProtocolExport/Properties/launchSettings.json` 为准，生成文件不得手改。
- 使用 Fantasy 的热更程序集是 `GameProto`（协议）和 `GameLogic`（业务订阅）。它们各自的 `csc.rsp`（内容为 `-define:FANTASY`）用来启用 Fantasy 的源码生成器，新增使用 Fantasy 的热更程序集时同样要加这个文件。
- HybridCLR 热更程序集注册、推送订阅及 RPC 响应回收见 [fantasy-unity](../.agents/skills/fantasy-unity/SKILL.md)。
- Fantasy 客户端异步逻辑使用 `FTask`（命名空间 `Fantasy.Tasks`）。所有 Fantasy 的调用都在 Unity 主线程执行。
- 客户端协议、消息签名、Session/连接流程或消息处理器变更影响服务端时，必须同时读取 [GameServer/AGENTS.md](../GameServer/AGENTS.md)，核对服务端 Outer/Inner 协议、处理器、Scene 和端口配置。

## 验证入口

编译、测试与工程身份核对见 [Unity CLI 操作规程](../.agents/skills/unity-cli/references/operations.md)。离线检查、组合验证及联机回归见 [项目验证矩阵](../.agents/README.md#验证选择)。

**逻辑优先在 `GameClientTests` 验证**：仓库根的 .NET 工程 `GameClientTests` 不开 Unity，几秒出结果（`dotnet run --project GameClientTests [-- --filter <用例名>]`）。棋盘页界面逻辑、表现队列和确认账本的断言写在这里；新写的界面逻辑、规则判断、排期和数值计算也先拆成不引用 Unity、UniTask、Luban 生成类型和文本模块的源文件，在 `GameClientTests.csproj` 里用 `<Compile Include=... Link=...>` 链接后写用例，界面类只做绑定、取值和播放。改这类逻辑后先跑它，再跑受影响的 PlayMode。PlayMode 只验界面、Prefab、动效和端到端联机，不用 PlayMode 断言能在 `GameClientTests` 验的逻辑。

验证须绑定当前检出的 `GameUnity` 绝对路径。Editor 导入、编译、测试与写入串行执行。断开、目标不唯一、零用例或结果不完整时记录 `blocked` / `failed`。

## 冲突与文档维护

满足以下任一条件时，应在本次回答中反馈问题：

- reference 文档与当前源码 API、路径或签名不一致。
- 生成代码失败的根因来自过期文档或错误模式。
- 用户明确指出 DGame skill 或 `AGENTS.md` 描述不准确。

当 reference 与源码 API、路径或签名冲突时：

1. 用 `rg` 搜索实际实现和调用点。
2. 优先信任当前源码。
3. 在回复中记录问题现象、文档位置、正确事实和修正建议；维护 skill 时直接修正 `../.agents/skills/dgame-dev/references/` 对应文档。

只改与任务直接相关的文件；生成或修改 UI、资源、事件和配置消费代码前，先确认当前 DGame API；能验证就验证，不能验证时说明限制。
