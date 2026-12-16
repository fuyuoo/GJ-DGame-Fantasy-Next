<p align="center"><img src="Books/src/dgame-banner.png" alt="DGame" width="100%"></p>

<h1 align="center">DGame · Fantasy-Next</h1>
<p align="center">Unity 热更客户端与 .NET 10 游戏服务端 · 从登录首屏到联机棋盘</p>

<p align="center">
  <a href="GameUnity/ProjectSettings/ProjectVersion.txt"><img alt="Unity 2022.3.62f3" src="https://img.shields.io/badge/Unity-2022.3.62f3-24384c"></a>
  <a href="GameUnity/Packages/manifest.json"><img alt="HybridCLR" src="https://img.shields.io/badge/HybridCLR-代码热更-284860"></a>
  <a href="GameUnity/Assets/YooAsset"><img alt="YooAsset" src="https://img.shields.io/badge/YooAsset-资源包-284860"></a>
  <a href="GameUnity/Assets/Plugins/UniTask"><img alt="UniTask" src="https://img.shields.io/badge/UniTask-异步-284860"></a>
  <a href="GameConfig/luban.conf"><img alt="Luban" src="https://img.shields.io/badge/Luban-配置-284860"></a>
  <a href="GameServer/Server/Main/Main.csproj"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-5845ac"></a>
  <a href="GameServer/Server/Entity/Entity.csproj"><img alt="Fantasy-Next" src="https://img.shields.io/badge/Fantasy--Next-KCP-146e81"></a>
  <a href="GameUnity/Assets/Obfuz"><img alt="Obfuz" src="https://img.shields.io/badge/Obfuz-代码混淆-284860"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/License-MIT-308176"></a>
</p>

<p align="center"><a href="#quick-start">5 分钟快速开始</a> · <a href="#books">全栈手册</a> · <a href="#modules">模块入口</a></p>

## 📖 简介与定位

**DGame · Fantasy-Next** 包含 Unity 客户端、Fantasy-Next 的 .NET 10 服务端、双端共享的配置源和协议。Unity 可以独立显示登录页。要验证账号认证、选服和棋盘同步，服务端需启动并连接到可用的 MongoDB。

- **开发客户端：** 从 [GameStart](GameUnity/Assets/Scripts/HotFix/GameLogic/GameStart.cs) 跟到 MainLoginUI；登录后的 UI、网络和角色数据都有独立入口。
- **开发服务端：** 从 [启动入口](GameServer/Server/Main/Program.cs) 看三个初始化器，再沿 Gate 的外网处理器跟到 Game 的棋盘同步逻辑。

## 🏗️ 双端架构与编译边界

![Unity 客户端四层、内外网协议和五类服务端 Scene](Books/src/dgame-architecture.png)

| 程序集 / 项目 | 输出层 | 业务职责 |
| --- | --- | --- |
| [DGame.Runtime](GameUnity/Assets/DGame/Runtime) | 首包 | 根组件、模块生命周期、资源与基础服务。 |
| [DGame.FixedPoint](GameUnity/Assets/DGame/FixedPoint) | 首包 | 定点数学、随机、3D 碰撞与物理上下文。 |
| [DGame.Obfuz](GameUnity/Assets/Obfuz) | 首包 | 混淆代码所需的生成虚拟机。 |
| [DGame.AOT](GameUnity/Assets/DGame.AOT) | 首包 | 资源初始化、清单下载、元数据与程序集装载。 |
| [DGame.Editor](GameUnity/Assets/DGame/Editor) | 仅 Editor | Inspector、工具栏、生成与构建入口。 |
| [Fantasy-Next.Unity](GameUnity/Assets/Scripts/HotFix/Fantasy-Next.Unity) | 热更 | 客户端 Scene、Session、KCP 与协议分发。 |
| [GameProto](GameUnity/Assets/Scripts/HotFix/GameProto) | 热更 | 外网协议生成物、Luban 类型及配置读取。 |
| [GameBattle](GameUnity/Assets/Scripts/HotFix/GameBattle) | 热更 | 纯逻辑 ECS；引用定点库，与 Unity 表现分离。 |
| [GameLogic](GameUnity/Assets/Scripts/HotFix/GameLogic) | 热更主入口 | 网络、数据、窗口、事件及表现。 |
| [Main](GameServer/Server/Main) | .NET 10 | 初始化生成的注册表，按配置启动各进程。 |
| [Entity](GameServer/Server/Entity) | .NET 10 | Fantasy-Next.Server、协议、配置与实体组件。 |
| [Hotfix](GameServer/Server/Hotfix) | .NET 10 | Scene 系统、消息处理器及业务辅助类。 |

这里按项目维护职责统计 **Unity 九个程序集 + 服务端三个项目**。测试、插件和 Fantasy-Next 的 Editor 配套不在九项内，DGame.Editor 也不进入 Player。[程序集关系图](Books/2-框架架构与启动流程.md)另画出直接引用与反射边界。

## 三条全栈管线

1. **协议与拓扑。** [Outer / Inner](GameServer/Tools/ProtocolExport/NetworkProtocol) 分别定义外网 ProtoBuf 和内网 MemoryPack。一次导出生成两端类型；客户端只经 KCP 连 Authentication 或 Gate，棋盘开局请求由 Gate 转交给 Game。[沿登录与同步流程看协议](Books/3-8-Fantasy-Next服务端与双端协议.md#login)
2. **定点物理与 ECS。** 确定性逻辑依赖固定步长和种子，Unity 只消费表现。
3. **双端配置与客户端保护。** 策划从 [配置表导航](GameConfig/配置表导航.xlsx) 查表；Luban 按 client/server 分别产出代码与字节。客户端再按目标平台处理 HybridCLR、Obfuz 与 AB，服务端直接读自己的配置。[双端表消费](Books/3-6-配置表与数据存档.md) · [热更与混淆](Books/3-1-资源管理与热更新.md#build)

## ✨ 工程工具链

| 一条真实工作流 | DGame 把哪些步骤接在一起 | 从这里验证 |
| --- | --- | --- |
| 本地化 | `TextDefineEditorWindow` 分别处理代码里的 `G.R("…")` 与 Prefab 静态文本；`UITextIDBinder` 可在编辑器预览七种语言，运行时监听切语；动态文字走 `G.R` 与 `ILocalizationModule`。 | [做一次文本提取与绑定](Books/3-4-多语言与本地化工具链.md#extract) |
| UI 生产 | `PSD2UGUIWindow` 生成/更新层级 → `UIComponentReplacer` 与美术交换原生动画组件 → `UIScriptGenerator` 与 `UIBindComponent` 绑定索引。按钮、图片、文本用 `UIButton/UIImage/UIText`；富文本、页签与安全区用 `RichTextItem / SwitchPageMgr / SetUISafeFitHelper`。 | [从 PSD 到可复用窗口](Books/3-3-UI框架与工业化工作流.md#authoring) |
| 可视化配置与分析 | `RedDotTreeEditorWindow` 生成路径常量；序列帧导入配置、`SpineModelHelper` 提供动效资产，`AtlasConfigWindow / AtlasRefWindow / ReferenceFinder` 查合图与引用；在 Play 中观察实例池。 | [红点树](Books/3-5-红点系统与可视化编辑器.md#tree) · [美术与性能工具](Books/3-7-实用模块与美术资产管线.md#art) |
| 编译期生成与诊断 | `DEventInterfaceGenerator` 配 `GameEventAnalyzer` 检查事件签名；`UIControllerGenerator`、`DataCenterModuleGenerator`、`GameInputDefineGenerator`、`FrameSpritePoolGenerator` 分别生成注册、映射或帧池成员；GameBattle 另有 ECS 生成器和程序集边界分析器。 | [六个生成器与两个分析器](Books/3-2-事件系统与源生成.md#roslyn) |
| 构建与 AI 协作 | `BuildPipelineWindow` 对齐 Luban、HybridCLR/Obfuz、AB 和 Player；`Tools/BuildTools` 提供批处理。仓库、Unity、服务端三级 AGENTS、共享 skills 与 Unity CLI 将操作绑定到本工程。 | [构建顺序](Books/3-1-资源管理与热更新.md#build) · [AI 验证入口](Books/4-AI协作开发工作流.md) |

<a id="modules"></a>

### 核心模块访问表

| 模块 | 业务入口 | 实现层 | 用途 / 手册 |
| --- | --- | --- | --- |
| 框架根 | `GameModule.RootModule` | Runtime 组件 | [运行参数与模块驱动](Books/2-框架架构与启动流程.md) |
| 资源 | `GameModule.ResourceModule` | Runtime | [包、地址、资源所有权](Books/3-1-资源管理与热更新.md#ownership) |
| 状态机 | `GameModule.FsmModule` | Runtime | [状态创建、切换与回收](Books/3-7-实用模块与美术资产管线.md#fsm) |
| 动画 | `GameModule.AnimModule` | Runtime | [管理 Playable 动画图](Books/3-7-实用模块与美术资产管线.md#fsm) |
| 音频 | `GameModule.AudioModule` | Runtime | [音乐、音效与淡出](Books/3-7-实用模块与美术资产管线.md#services) |
| 场景 | `GameModule.SceneModule` | Runtime | [Single / Additive 加载](Books/3-7-实用模块与美术资产管线.md#services) |
| 计时器 | `GameModule.GameTimerModule` | Runtime | [限次循环与显式销毁](Books/3-7-实用模块与美术资产管线.md#pools) |
| 实例池 | `GameModule.GameObjectPool` | Runtime | [预热、借出、归还与丢弃](Books/3-7-实用模块与美术资产管线.md#pools) |
| 敏感词 | `GameModule.SensitiveWordModule` | Runtime | [词库检查与替换](Books/3-7-实用模块与美术资产管线.md) |
| 输入 | `GameModule.Input` | GameLogic | [输入组件、上下文与改键](Books/3-7-实用模块与美术资产管线.md#services)；需 `ENABLE_INPUT_SYSTEM` |
| 本地化 | `GameModule.LocalizationModule` | GameLogic | [语言选择和通知](Books/3-4-多语言与本地化工具链.md#language) |
| UI | `GameModule.UIModule` | GameLogic | [窗口栈、Widget 与控制器](Books/3-3-UI框架与工业化工作流.md#windows) |
| 红点 | `GameModule.RedDotModule` | GameLogic | [叶子更新、父节点聚合与绑定](Books/3-5-红点系统与可视化编辑器.md#runtime) |

**不经过 GameModule 的常用入口：** [GameEvent](Books/3-2-事件系统与源生成.md) 派发事件；
[ModelConfigMgr / ClientSaveDataMgr](Books/3-6-配置表与数据存档.md) 管表与存档；
[MemoryPool](Books/3-7-实用模块与美术资产管线.md) 复用普通 C# 对象。路径和类型以 [GameModule.cs](GameUnity/Assets/Scripts/HotFix/GameLogic/GameModule.cs) 为准。

## 💡 30 秒代码风格一览

以下是历史建房示例，当前工程不含这组房间协议。建房回包和成员变化推送都能更新房间人数，业务模块复制人数后，即使消息已归池，UI 也能读取人数。

```csharp
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    public sealed class PartyCountExample : DataCenterModule<PartyCountExample>
    {
        public int Count { get; private set; }
        public override void OnInit() =>
            GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(
                notice => Count = notice.PlayerCount);

        public async FTask<bool> CreateRoom(int capacity)
        {
            var request = C2G_CreateRoomRequest.Create();
            request.PlayerCount = capacity;
            using var response = await GameClient.Instance.Call(request);
            if (response is not G2C_CreateRoomResponse room || room.ErrorCode != 0)
                return false;

            Count = room.PlayerCount;
            return true;
        }

        public override void OnRoleLogout() => Count = 0;
    }
}
```

旧版 `RoomNetMgr` 把完整房间快照交给 `RoomDataMgr`。更多成员字段怎样复制、内网错误怎样返回，见[服务端与协议手册](Books/3-8-Fantasy-Next服务端与双端协议.md)。

## 🔄 从 GameStart 到联机棋盘

```mermaid
sequenceDiagram
    participant S as GameStart.unity
    participant L as AOT 流程
    participant H as GameLogic 热更入口
    participant U as 客户端
    participant A as Authentication
    participant G as Gate
    participant R as Game
    S->>L: LaunchProcedure 准备 DefaultPackage
    L->>L: 收集或加载五个热更程序集
    L->>H: GameStart.Entrance
    H->>H: 装配本地规则（失败报启动失败，不开登录页）
    H->>H: GameClient.InitAsync
    H->>H: DataCenterSys.Active 订阅推送
    H->>U: 显示 MainLoginUI
    H->>L: BootGuard.Commit 本次版本记为当前可用
    U->>A: 提交登录表单，发起 KCP 账号认证
    A-->>U: JWT 与区服列表
    U->>G: 确认区服并同意协议，点击进入游戏后持 JWT 登录
    G-->>U: 玩家数据
    U->>G: C2G_OpenMergeRequest
    G->>R: 转发玩法版本与分支
    R-->>G: 开局快照
    G-->>U: G2C_OpenMergeResponse
    Note over U: 快照校验通过后直达 MergeBoardUI
    opt 历史建房示例，独立于登录流程
        U->>G: 请求建房与战斗
        G->>R: 内网房间调用与加载确认
        R-->>G: 房间快照和进入参数
        G-->>U: 推送战斗进入
        Note over U,R: 逐帧输入与广播协议已定义，玩法收发待接入
    end
```

五个热更 DLL 是 `Fantasy-Next.Unity / DGame.SharedGameplay / GameProto / GameBattle / GameLogic`；[UpdateSettings](GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset) 另外列出 AOT 补充元数据，主入口是 GameLogic.dll。编辑器内不论资源模式都从当前域收集热更程序集，DLL 下载与字节加载只能在 Player 验证。

## 🖼️ 工程实景预览

![01 编辑态：GameStart 层级、RootModule 与资源驱动](Books/src/unity-editor-overview.png)

下图保留旧版登录界面，供核对启动日志与资源模式。当前首屏点击登录后才显示账号表单。

![02 运行态 · 旧版 MainLoginUI](Books/src/unity-playmode-runtime.png)

| 其余四张实拍 | 用它核对什么 |
| --- | --- |
| [03 · 热更配置](Books/src/unity-module-inspector.png) | 查入口、热更 DLL 与 AOT 元数据清单。 |
| [04 · 本地化](Books/src/unity-localization-tools.png) | 将工具、隔离预览实例的 TextID 与实际译文对在一起。 |
| [05 · UI 与红点](Books/src/unity-ui-reddot-tools.png) | 从 PSD 窗口读到 Prefab 的绑定索引，再查红点树的五项统计。 |
| [06 · 构建与启动](Books/src/unity-pipeline-tools.png) | 区分编辑期预处理与 Player 启动时注册的 11 个流程。 |

<a id="quick-start"></a>

## 🚀 快速开始：先看首屏，再进服务端

**1. 克隆本项目。**

```bash
git clone https://github.com/fuyuoo/GJ-DGame-Fantasy-Next.git
cd GJ-DGame-Fantasy-Next
```

**2. 五分钟跑到登录页。** 用 Unity Hub 和 [2022.3.62f3](GameUnity/ProjectSettings/ProjectVersion.txt) 打开 `GameUnity`，等待导入与编译。打开 [GameStart.unity](GameUnity/Assets/Scenes/GameStart/GameStart.unity)，在 `GameEntry/ResourceModuleDriver` 确认 `EditorSimulateMode`，再点 Play。

Console 先出现 `Entrance GameStart`，随后 Fantasy-Next 初始化完成，`MainLoginUI` 显示夜景、五人立绘、Logo 和登录按钮。显示首屏无需服务端。没有入口日志时先看 [AOT 资源与程序集流程](Books/2-框架架构与启动流程.md)。退出 Play 再修改资源。

**3. 启动本地服务端。** 安装 .NET 10 SDK，准备可用的开发 MongoDB，核对 [本地拓扑](GameServer/Server/Main/Fantasy.jsonc) 中的 World、地址和端口。以下从仓库根目录执行：

```powershell
dotnet build GameServer/Server/Server.sln --nologo
Push-Location GameServer/Server/Main
try { dotnet bin/Debug/net10.0/Main.dll -m Develop } finally { Pop-Location }
```

**4. 验收登录与同步。** 看到各进程 `Startup Complete` 后，在首屏点击登录，用测试账号提交表单（新账号先注册再登录），确认区服并同意协议。点击进入游戏，确认同步成功后直接显示棋盘、棋子和顶栏资源。同步失败时留在登录页，可再次点击进入。结束后 Ctrl+C 停掉自己启动的服务。

**5. 需要验证真热更时再打包。** `DGame Tools/Build/打包工具窗口` 串联客户端导表、HybridCLR/Obfuz、AB 与整包。[快速开始与编辑器工具](Books/1-快速开始与编辑器工具.md)列出检查顺序。

<a id="books"></a>

## 📚 文档导航

| 分组 | 手册 | 读完能做什么 |
| --- | --- | --- |
| 基础与架构 | [1 · 快速开始与编辑器工具](Books/1-快速开始与编辑器工具.md) | 五分钟跑通首屏，十分钟验证一次热更侧改动；从真实菜单找到工具。 |
| 基础与架构 | [2 · 框架架构与启动流程](Books/2-框架架构与启动流程.md) | 给新功能选程序集，跟踪 11 个状态与热更交接。 |
| 核心与热更 | [3-1 · 资源管理与热更新](Books/3-1-资源管理与热更新.md) | 配对持有与释放，准备同平台的 DLL、AB 和 Player。 |
| 核心与热更 | [3-2 · 事件系统与源生成](Books/3-2-事件系统与源生成.md) | 对照事件签名、清理监听，识别六个生成器与两个分析器。 |
| 商业化管线与专题 | [3-3 · UI 框架与工业化工作流](Books/3-3-UI框架与工业化工作流.md) | 从 PSD 层级、动画协作到索引绑定、窗口与 Widget。 |
| 商业化管线与专题 | [3-4 · 多语言与本地化工具链](Books/3-4-多语言与本地化工具链.md) | 分段提取代码和静态文本，预览并验证运行时切语。 |
| 商业化管线与专题 | [3-5 · 红点系统与可视化编辑器](Books/3-5-红点系统与可视化编辑器.md) | 配置树、产出路径、让父节点聚合叶子的未读数。 |
| 商业化管线与专题 | [3-6 · 配置表与数据存档](Books/3-6-配置表与数据存档.md) | 追踪懒加载、角色 ID 回落与本地数据迁移。 |
| 商业化管线与专题 | [3-7 · 实用模块与美术资产管线](Books/3-7-实用模块与美术资产管线.md) | 管理 FSM、计时器、池和输入；制作序列帧并查图集引用。 |
| 双端专题 | [3-8 · Fantasy-Next 服务端与双端协议](Books/3-8-Fantasy-Next服务端与双端协议.md) | 追踪登录、选服、协议导出与建房。 |
| AI 协作 | [4 · AI 协作开发工作流](Books/4-AI协作开发工作流.md) | 选技能、绑定 Editor、填写可复核的任务记录。 |

## 📁 项目目录结构

```text
DGame-Fantasy-Next/
├── AGENTS.md                    仓库规则与授权范围
├── .agents/                     共享技能、任务模板与验证脚本
├── Books/                       开发专题；src/ 存放文档图片
├── GameConfig/                  Luban 数据源、模板与导表脚本
├── Tools/                       构建工具、源生成器与 Luban 工具
├── GameServer/
│   ├── Server/                  Main、Entity、Hotfix 与本地拓扑
│   ├── Configs/                 服务端 Luban Binary
│   └── Tools/                   ProtocolEditor 与 ProtocolExport
└── GameUnity/
    ├── AGENTS.md                Unity 工程规则
    ├── Packages/                工程依赖与内嵌 Pipeline
    ├── ProjectSettings/         工程版本、平台与 Player 设置
    └── Assets/
        ├── DGame/               Runtime 框架及 Editor 工具
        ├── DGame.AOT/           GameEntry、Launcher、Procedure
        ├── Scripts/HotFix/      Fantasy-Next.Unity、GameProto、GameBattle、GameLogic
        ├── Scenes/GameStart/    启动场景
        ├── BundleAssets/        YooAsset 收集的业务资源与配置
        ├── Resources/           Unity Resources 资源
        ├── Plugins/             第三方组件
        └── YooAsset/            资源收集与构建设置
```

## 🤖 AI 协作与验证入口

先读 [AGENTS.md](AGENTS.md)；客户端看 [GameUnity/AGENTS.md](GameUnity/AGENTS.md)，服务端看 [GameServer/AGENTS.md](GameServer/AGENTS.md)。源码、配置与 Editor 分别走对应的共享技能。
[AI 协作手册](Books/4-AI协作开发工作流.md) 说明 Codex 与 Claude Code 的接入方式，涵盖 MCP、CLI、授权及 CI；[验证矩阵](.agents/README.md) 定义每种 profile 的证据。
项目内已接入 [Matt Pocock 技能](.agents/skills/mattpocock) 和 [GitHub 工单流程](docs/agents/issue-tracker.md)。

```powershell
python .agents/scripts/workflow.py check
python .agents/scripts/workflow.py verify --profile docs
```

## 🤝 开源协议

DGame 采用 [MIT License](LICENSE) 开源协议发布。
