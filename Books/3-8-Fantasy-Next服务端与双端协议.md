# Fantasy-Next 服务端与双端协议

[← 3-7 · 实用模块与美术资产管线](3-7-实用模块与美术资产管线.md) · [手册目录](../README.md#books) · [4 · AI 协作开发工作流 →](4-AI协作开发工作流.md)

首屏点击登录只展开表单。提交填好账号和密码的注册或登录表单（内测包只有登录，账号由邀请工具预置）时，客户端才通过 KCP 连接 Authentication。认证成功后确认区服、同意协议并点击进入游戏，客户端用认证凭据连接 Gate。首次快照通过校验后，玩家直接进入联机棋盘。建房是独立的历史示例，展示 Gate 如何将请求转发到持有房间的 Game Scene。

<a id="server"></a>

## 启服：三个项目，三个初始化器

| 项目 / 源码 | 编译时装入什么 | 启动时核对什么 |
| --- | --- | --- |
| [Entity](../GameServer/Server/Entity/Entity.csproj) | `Fantasy-Next.Server`、实体组件、Luban 类型及协议生成物 | 协议能否按 opcode 还原为正确类型。 |
| [Hotfix](../GameServer/Server/Hotfix/Hotfix.csproj) | 引用 Entity，按 Scene 放系统、处理器和业务辅助类 | `[Message("Gate")]` 或 `[Message("Game")]` 与实际部署一致。 |
| [Main](../GameServer/Server/Main/Program.cs) | 引用 Hotfix；承载入口与运行配置 | 按 Entity、Hotfix、Main 顺序显式 `new ..._AssemblyInitializer().Initialize()` 并 await，最后 `Fantasy.Host.Run(args)`。 |

二合玩法不在这三个项目里：[Gameplay](../GameServer/Server/Gameplay/Gameplay.csproj) 随 Main 输出到 `gameplay/`，启动就绪检查时装进可回收上下文，两边只共用 [GameplayContract](../GameServer/Server/GameplayContract/IMergePlay.cs)。换版用的候选目录由 [GameplayCandidate](../GameServer/Server/GameplayCandidate/Candidate.cs) 校验和装载，打包、快测命令与失败码见 [Headless 说明](../GameHeadless/README.md#候选快测)。

项目的目标都是 `net10.0`。服务端调用的是**编译期生成的初始化器**，没有运行时反射扫描程序集的步骤。Unity 有不同的装载约束：[GameClient](../GameUnity/Assets/Scripts/HotFix/GameLogic/DataCenter/GameClient.cs) 在加载器交来的热更程序集中查找初始化器；Editor 内不论资源模式，这份列表都由 LoadAssemblyProcedure 从当前域按清单收集。两端不应照抄对方的入口。

从仓库根目录执行；本地 MongoDB 必须可用，账号库与角色库的索引迁移需要建索引权限：

```powershell
dotnet build GameServer/Server/Server.sln --nologo
Push-Location GameServer/Server/Main
dotnet bin/Debug/net10.0/Main.dll -m Develop
Pop-Location
```

`dotnet build` 只能证明代码和引用可编译。启动后看各进程的 `Startup Complete`，再用客户端实际登录、确认区服、同意协议并验证首次同步和棋盘显示。退出本地服务用 Ctrl+C。认证失败时不要在 Console、截图或工单中记录密码、Token 或连接串。

## 部署地图：Scene 是业务边界，World 决定默认数据库

以 [Fantasy.jsonc](../GameServer/Server/Main/Fantasy.jsonc) 为准。以下是本地配置的实例范围；不是要求移动端逐个连接这些端口。

| Scene 类型 | 所在 World | 在这条链路负责什么 |
| --- | --- | --- |
| Operations · 1000 | AuthWorld | 运维初始化；[DbMigration_V1](../GameServer/Server/Hotfix/Scene/Operations/Database/DbMigration/DbMigration_V1.cs) 为 Account.Username 建唯一索引。 |
| Authentication · 1001–1004 | AuthWorld | KCP 20001–20004；校验账号，返回 JWT、区服及最近角色摘要。 |
| Address · 1050 | GameWorld | 地址服务；V1 在这个 Scene 分支为 PlayerData.RoleName 建唯一索引。 |
| Gate · 1051–1058 | GameWorld | KCP 20051–20058；验证选服登录，维护玩家会话，转发棋盘请求。 |
| Game · 1101–1104 | GameWorld | 处理棋盘开局和指令同步：开局返回权威快照，指令同步返回确认点与摘要。 |

第三个 World 是 **LogWorld**。配置定义了 `fantasy_auth / fantasy_game / fantasy_log` 三个 MongoDB 库，但没有给 LogWorld 分配上述五类 Scene 中的独立实例。配置了日志库不等于每条框架日志已经写进它。V1 也没有第三个建索引分支。

<a id="login"></a>

## 从账号登录到联机棋盘

```mermaid
sequenceDiagram
    actor P as 玩家
    participant U as MainLoginUI 与 LoginNetMgr
    participant A as Authentication
    participant G as Gate
    participant R as Game
    P->>U: 展开表单，提交账号登录请求
    U->>A: KCP 连接并调用 C2A_LoginRequest
    A-->>U: Token 与区服列表
    P->>U: 确认区服并同意协议，点击进入游戏
    U->>G: 连接选中端点并调用 C2G_LoginRequest
    G-->>U: 玩家数据
    U->>G: C2G_OpenMergeRequest（报告实际装载的版本）
    G->>R: G2Game_MergeRequest（开局）
    alt MergeVersionPolicy 协商通过
        R-->>G: 权威快照
    else 错版、协议不合、宿主过旧，或换规则途中暂不能开局
        R-->>G: 只回 Target 与处置，不回快照
    end
    G-->>U: G2C_OpenMergeResponse
    U-->>P: 校验成功后直达 MergeBoardUI；失败按处置提示，停在登录页
    opt 历史建房示例，独立于登录流程
        U->>G: C2G_CreateRoomRequest
        G->>R: G2Game_CreateRoomRequest
        R-->>G: 房间号与成员快照
        G-->>U: G2C_CreateRoomResponse
    end
```

[LoginNetMgr](../GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/LoginNetMgr.cs) 从配置取认证地址，从已选服务器取 Gate 地址。Gate 返回玩家数据后，客户端先调用 `OpenForLoginAsync`。首次快照校验成功才调用 `SetCurPlayerData` 激活角色并派发 `OnLoginGateSuccess`，棋盘页沿用已同步的会话。失败会断开 Gate，保留认证和选服供重试。`LoginNetMgr` 订阅 `G2C_MergeSwitchNotify`，转给本次登录的联机会话。

登录失败的提示只在两个入口弹，每次失败一条：提交账号（`SubmitAccountAsync`，注册和登录共用）和进入游戏（`LoginGateRequest`）。底层只返回原因：没连上看 `GameClient.ConnectFailure`，连上后被动断开看 `GameClient.DropReason`。原因到文本的判断在 [SessionFailure](../GameUnity/Assets/Scripts/HotFix/GameLogic/Module/MergeBoard/SessionFailure.cs)，版本处置的文字也在这里，登录页和棋盘页共用；服务器回的错误码由 [LoginFailure](../GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/LoginFailure.cs) 换成文本。

等回包途中断开时：

| 在等什么 | 断网（心跳超时、网络错误） | 服务器主动断开 |
| --- | --- | --- |
| 认证 | 登录超时 | 进入服务器失败 |
| 进入 Gate | 登录超时 | 重新认证并再进一次，仍断开为进入服务器失败 |
| 打开棋盘 | 登录超时 | 进入服务器失败 |

- 登录认证第一次断开时不分原因，在期限内自动重来一次，表中是再断开的结果；注册不重来。
- 每一步等满 8 秒都是登录超时。
- 服务进程被强行结束、来不及发断开通知时，客户端只能等到心跳超时，提示登录超时。
- 局内重连不弹这些提示，由联机会话处理。

玩家断线满 `TbFuncParamConfig.DelayOfflineTime` 毫秒仍没有重新登录时，Gate 把内存里的玩家数据整份写库，再移出内存。所以运维直接改库里的玩家数据前，先确认该玩家已经下线，否则改动会被这次写库盖掉。

下文的房间协议和处理器均为历史示例。旧版 `C2G_CreateRoomRequestHandler` 检查会话玩家和当前房间，从可信玩家状态组装内网请求。客户端不能决定自己的身份或目标 Game。

## 协议先定边界，再一次导出

```mermaid
flowchart LR
    O["Outer 协议：客户端可见"] --> P["ProtocolExport"]
    I["Inner 协议：服务器间"] --> P
    C["保留两份 opcode Cache"] --> P
    P --> E["Entity：Outer 与 Inner"]
    P --> U["GameProto：仅 Outer"]
    E --> H["Hotfix：MessageRPC 或 PeerRPC"]
    U --> N["GameLogic：订阅、Call、快照"]
```

- [Outer](../GameServer/Tools/ProtocolExport/NetworkProtocol/Outer) 使用 ProtoBuf。文件头 `option (NetworkProtocol)` 声明目标 Scene；`// IRequest,响应名` 与 `// IResponse` 成对，`// IMessage` 是单向消息。已有字段保留编号，切勿复用删除字段的编号。
- [Inner](../GameServer/Tools/ProtocolExport/NetworkProtocol/Inner) 使用 MemoryPack。例：`MergeToGame.proto` 的范围是 `"Gate,Game"`，棋盘同步使用 `IPeerRequest / IPeerResponse`。Inner 不引用 Outer 的 DTO：在边界显式复制成员，避免穿透两种序列化布局。
- Windows 桌面入口实际叫 [Fantasy-Next.ProtocolEditor.exe](../GameServer/Tools/ProtocolEditor/Fantasy-Next.ProtocolEditor.exe)。它与命令行导出共用协议工具逻辑。以 [launchSettings.json](../GameServer/Tools/ProtocolExport/ProtocolExport/Properties/launchSettings.json) 同一份源同时产生 `s:cs` 与 `c:cs` 输出；保留 `Outer.Cache`、`Inner.Cache` 维护稳定的协议号。

需要**实际更新两端生成物**时，在下列目录运行。仅阅读手册或检查连接无需导出：

```powershell
Push-Location GameServer/Tools/ProtocolExport/ProtocolExport
dotnet run --launch-profile ProtocolExport
Pop-Location
```

检查 [Entity 输出](../GameServer/Server/Entity/Generate/NetworkProtocol) 与 [GameProto 输出](../GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol) 来自同一批输入；不要手补单侧生成类。导出后分别编译服务端与当前 Unity 工程，最后跑一次真实的请求和响应。

## 在哪个线程运行，错误由谁解释

Scene 内业务在所属调度上下文中串行执行。`await` 让出执行权：同一用户名的第二个注册请求可以在第一次查库期间进入。项目的 [AccountManagerComponentSystem](../GameServer/Server/Hotfix/Scene/Authentication/System/AccountManagerComponentSystem.cs) 使用 `scene.CoroutineLockScheduler.Wait`，按账号键在临界区重新检查状态；跨进程还要依靠数据库唯一索引。不要把数据库 I/O 塞进 `lock`，也不要从线程池直接改 Scene 实体。

历史示例中，Game 侧的 `G2Game_CreateRoomRequestHandler` 接收的是 `PeerRPC<Scene,...>`；Gate 面对客户端的是 `MessageRPC<请求,响应>`，其 `Run` 接收 `Session`。处理器写回框架提供的 response 并结束 `FTask`。判断业务结果时先区分无响应、非预期响应类型、非零错误码和成功。超时并不能说明 Game 没创建房间，先核对会话与房间状态再决定是否重试。

排查失败时先确定错误出现在哪一跳：

| 观察到的结果 | 能得出的结论 |
| --- | --- |
| 外网返回 `ROOM_PLAYER_COUNT_INVALID` 或 `ROOM_ALREADY_JOINED` | Gate 在发内网请求前拒绝了参数或会话状态。类型正确且错误码非零，不要更新成功快照。 |
| 内网返回 `ErrNotFoundPeer`，或处理器异常返回 `ErrRpcFail` | 区分目标实体查找失败与处理器异常；上游应保留可解释的错误码。它们不等同于玩家输入错误。 |
| `PeerMessenger.Call` 超时或对端断开 | 可能以异常结束，而不是返回一个非零业务码。恢复房间状态后再考虑重试；[内网调用边界](../.agents/skills/fantasy/references/inner-messaging.md)列出异常与回包的区别。 |

下面是**服务端独立示例**：调用者需要先选定 Game 并校验玩家，再传入内网请求。保留实际返回的业务码，类型不符时才映射为建房失败。

```csharp
using System;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;

public static class RoomPeerExample
{
    public static async FTask<uint> Forward(Session session, UInt128 gamePeerId,
        G2Game_CreateRoomRequest request)
    {
        var result = await session.Scene.PeerMessenger.Call(gamePeerId, request);
        if (result is G2Game_CreateRoomResponse room) return room.ErrorCode;
        return result != null && result.ErrorCode != 0
            ? result.ErrorCode : ErrorCode.ROOM_CREATE_FAILED;
    }
}
```

## Unity：NetMgr 只持有消息到回调结束，DataMgr 持有业务值

下面两个类型属于同一个**客户端历史示例**。推送和建房回包进入同一个快照更新点。旧版 `RoomNetMgr` 负责订阅，接入已有玩法时应避免重复订阅。

```csharp
using System.Collections.Generic;
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    public sealed class RosterNetMgr : DataCenterModule<RosterNetMgr>
    {
        public override void OnInit() =>
            GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(
                n => RosterDataMgr.Instance.Copy(n.RoomInfo, n.PlayerInfos));

        public async FTask<bool> CreateRoom(int capacity)
        {
            var request = C2G_CreateRoomRequest.Create();
            request.PlayerCount = capacity;
            using var response = await GameClient.Instance.Call(request);
            if (response is not G2C_CreateRoomResponse room || room.ErrorCode != 0)
                return false;
            RosterDataMgr.Instance.Copy(room.RoomInfo, room.PlayerInfos);
            return true;
        }
    }

    public sealed class RosterDataMgr : DataCenterModule<RosterDataMgr>
    {
        private readonly List<ulong> ids = new List<ulong>();
        public IReadOnlyList<ulong> Members => ids;
        public int RoomId { get; private set; }

        public void Copy(CSRoomInfo room, List<CSRoomPlayerInfo> members)
        {
            RoomId = room?.RoomId ?? 0;
            ids.Clear();
            if (room == null || members == null) return;
            foreach (var member in members)
                if (member != null) ids.Add(member.RoleId);
        }

        public override void OnRoleLogout() => Copy(null, null);
    }
}
```

`using var response` 同时覆盖成功、异常和提前返回。不要把 `room`、`PlayerInfos` 或其中的协议对象保存到窗口里；下一次复用对象池后，看到的成员可能已经属于别的消息。网络模块的订阅跨 Session，换 Gate 后无需重挂。

| 容易从 Fantasy2.0 带进来的写法 | Fantasy-Next 分支的检查位置与做法 |
| --- | --- |
| 复制旧启动入口，依赖扫描 DLL 注册类型 | 打开 Main/Program.cs，逐一初始化三个生成类，再启动 Host。 |
| 用旧地址路由 API 或子场景描述房间 | 以 `Scene.PeerMessenger.Call` 路由到 Game 的 PeerId；从目标 Scene 取房间组件。 |
| Unity 为每条推送写一个转发 Handler | 在已激活模块的 `OnInit` 注册一次；本项目的业务订阅优先，无订阅才走原生处理器。 |
| 连接成功就显示登录成功，或看到 Req 就用 Call | 等对应 RPC 类型与错误码；单向 `IMessage` 用 `Send`。 |
| 修改生成代码、清空 Cache 再试 | 回到协议源和导出配置，看两端 opcode、Scene 名称与初始化器，再复现。 |

---

[← 3-7 · 实用模块与美术资产管线](3-7-实用模块与美术资产管线.md) · [手册目录](../README.md#books) · [4 · AI 协作开发工作流 →](4-AI协作开发工作流.md)

