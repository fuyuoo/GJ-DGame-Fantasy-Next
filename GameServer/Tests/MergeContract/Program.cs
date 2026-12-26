using DGame.SharedGameplay;
using Fantasy;
using GameplayContract;
using GameProto;
using Hotfix;
using MemoryPack;
using static MergeContractFixture;

// 版本协商契约的服务端一侧（#293）：读 MergeAuthority 用客户端生成物编码的请求，经 Gate 的 MergeGate 转成 Inner，
// 内网副本过一次 MemoryPack；模拟 Game 用 Inner 回包，再经 MergeGate 转回 Outer 写给客户端解码。
// 实际 KCP 经 Gate 与 Game 的往返归 #296。
if (args is not [var dir])
    throw new ArgumentException("用法：MergeContract <契约目录>");

EntitySystemCases.Run();
var play = MergePlayLoader.Load(MergePlayLoader.BundledRoot, ConfigSystem.DevelopmentConfigRoot);
GameplayModuleCases.Run(play, Path.Combine(dir, "gameplay-module"));
MergePlayCases.Run(play);
GameplayRouteCases.Run(play, Path.Combine(dir, "gameplay-route"));
MergeVersionCases.Run();
MergeSettlementCases.Run(play);

const long roleId = 9001;
var sessionPeerId = new UInt128(0x1234, 0x5678);

// 开局：请求带已加载版本、发布号、宿主与协议；响应 PlayVersion 是执行版本，目标单独承载。
var open = Decode<C2G_OpenMergeRequest>(Read(MergeContractFiles.OpenRequest));
CheckOpenRequest(open, "服务端解码开局请求");
var openInner = Trusted(MergeGate.ToInner(open));
Fields("Gate → Game 开局内网副本",
    ("RoleId", openInner.RoleId, roleId), ("SessionPeerId", openInner.SessionPeerId, sessionPeerId),
    ("Open", openInner.Open, true), ("PlayVersion", openInner.PlayVersion, LoadedPlay),
    ("Branch", openInner.Branch, PreviousBranch), ("ReleaseId", openInner.ReleaseId, LoadedRelease),
    ("HostVersion", openInner.HostVersion, HostVersion), ("ProtocolVersion", openInner.ProtocolVersion, ProtocolVersion),
    ("Commands", openInner.Commands.Count, 0));
Pass("Gate → Game 开局内网副本：已加载版本、原分支、发布号、宿主、协议和可信角色不串值");

WriteOpen(MergeContractFiles.OpenResponse, InnerTarget(MergeVersionAction.UpdateRelogin), true);
WriteOpen(MergeContractFiles.OpenWithoutTarget, null, false);
Pass("Game → Gate 开局响应：执行版本、分支、确认点、快照与目标分离，缺目标保持为空");

// 批次：序号、逻辑时间、类型参数原样透传；确认序号、拒绝码、事件和快照保持原含义。
var command = Decode<C2G_MergeCommandRequest>(Read(MergeContractFiles.CommandRequest));
CheckCommandRequest(command, "服务端解码批次请求");
var commandInner = Trusted(MergeGate.ToInner(command));
Fields("Gate → Game 批次内网副本",
    ("Open", commandInner.Open, false), ("PlayVersion", commandInner.PlayVersion, LoadedPlay),
    ("Branch", commandInner.Branch, Branch),
    ("Commands", commandInner.Commands.Select(c => (c.Sequence, c.LogicalTime, c.Kind, c.A, c.B, c.C)).SequenceEqual(Commands), true));
Pass("Gate → Game 批次内网副本：分支与指令不串值");

// 笔迹准入（#438）：Gate 原样转发，由 Game 按装载的玩法版本判定；这里把 Gate 转出的内网副本直接交给批次准入。
foreach (var (inks, expected, check) in new (byte[]?[] Inks, MergePlayStatus Expected, string Check)[]
{
    ([null, new byte[ScheduleInk.MaxBytes], []], MergePlayStatus.Success, "一条满额笔迹加普通指令放行"),
    ([ScheduleInk.Flower.Copy(), null, ScheduleInk.Flower.Copy()], MergePlayStatus.UnsupportedCommand, "一批两条笔迹"),
    ([new byte[ScheduleInk.MaxBytes + 1]], MergePlayStatus.UnsupportedCommand, "单条超过 MaxBytes")
})
{
    var inked = C2G_MergeCommandRequest.Create();
    inked.PlayVersion = LoadedPlay;
    inked.Branch = Branch;
    for (int index = 0; index < inks.Length; index++)
    {
        var operation = CSMergeOperation.Create();
        operation.Sequence = index + 1;
        operation.Kind = (int)MergeCommandType.RecordSchedulePhoto;
        operation.Ink = inks[index];
        inked.Commands.Add(operation);
    }
    var status = G2Game_MergeRequestHandler.Admit(play, Trusted(MergeGate.ToInner(inked)));
    Fields($"Game 批次准入：{check}", ("Status", status, expected));
}
Pass("Game 批次准入：一批两条笔迹或单条超过 MaxBytes 回 UnsupportedCommand，一条满额笔迹放行");

var commandResult = G2Game_MergeResponse.Create();
commandResult.PlayVersion = LoadedPlay;
commandResult.Sequence = CommandSequence;
commandResult.ExpectedSequence = ExpectedSequence;
// 与 Game 的批次确认一致：快照只有确认点和摘要，状态留空。
commandResult.Snapshot = InnerSnapshot(CommandSequence);
commandResult.Snapshot.State = null;
commandResult.Rejections.AddRange(Rejections);
foreach (var (kind, source, target, piece, value) in Events)
{
    var item = InnerMergeEvent.Create();
    item.Kind = kind;
    item.Source = source;
    item.Target = target;
    item.Piece = piece;
    item.Value = value;
    commandResult.Events.Add(item);
}
commandResult.Target = InnerTarget(MergeVersionAction.SettleOldBranch);
var commandResponse = G2C_MergeCommandResponse.Create();
MergeGate.Fill(commandResponse, RoundTrip(commandResult));
CheckCommandResponse(commandResponse, "Game → Gate 批次响应");
Write(MergeContractFiles.CommandResponse, Encode(commandResponse));
Pass("Game → Gate 批次响应：确认序号、拒绝码、事件、快照与目标不串值");

// 切换通知：Game 发给 Gate Scene，Gate 按 RoleId 转给会话。
var notify = Game2G_MergeSwitchNotify.Create();
notify.RoleId = roleId;
notify.State = InnerState(MergeSwitchEntry.ColdLogin, RecordedConfirmed, RecordedDigest, RecordedUpper, false);
notify.Disposition = (int)MergeSettleDisposition.NotYet;
var notifyInner = RoundTrip(notify);
Fields("Game → Gate 切换通知", ("RoleId", notifyInner.RoleId, roleId));
var notifyOuter = MergeGate.ToOuter(notifyInner);
CheckNotify(notifyOuter, "Gate → 客户端切换通知");
Write(MergeContractFiles.Notify, Encode(notifyOuter));
Pass("Game → Gate → 客户端切换通知：分支、发布号、目标、代次、结清能力与确认点不串值");

// 结清回执：同一份声明重发多次，每次的裁决和状态都取服务器记录。
for (var attempt = 0; attempt < SettleSequence.Length; attempt++)
{
    var settle = Decode<C2G_MergeSettleRequest>(Read(MergeContractFiles.SettleRequest));
    CheckSettleRequest(settle, $"服务端解码第 {attempt + 1} 次回执");
    var settleInner = MergeGate.ToInner(settle);
    settleInner.RoleId = roleId;
    settleInner.SessionPeerId = sessionPeerId;
    settleInner = RoundTrip(settleInner);
    var claim = settleInner.State ?? throw new InvalidOperationException("回执内网副本缺 State");
    Fields($"Gate → Game 第 {attempt + 1} 次回执内网副本",
        ("RoleId", settleInner.RoleId, roleId), ("SessionPeerId", settleInner.SessionPeerId, sessionPeerId),
        ("Entry", claim.Entry, (int)MergeSwitchEntry.Resume), ("HasPendingQueue", claim.HasPendingQueue, true),
        ("ConfirmedSequence", claim.ConfirmedSequence, ClaimedConfirmed), ("ConfirmedDigest", claim.ConfirmedDigest, ClaimedDigest),
        ("PendingUpperSequence", claim.PendingUpperSequence, ClaimedUpper),
        ("Target.Generation", claim.Target?.Generation, (long?)Generation),
        ("Target.Action", claim.Target?.Action, (int?)MergeVersionAction.SettleOldBranch));

    var settleResult = G2Game_MergeSettleResponse.Create();
    settleResult.Disposition = (int)SettleSequence[attempt];
    settleResult.State = InnerState(MergeSwitchEntry.Resume, RecordedConfirmed, RecordedDigest, RecordedUpper, false);
    var settleResponse = G2C_MergeSettleResponse.Create();
    MergeGate.Fill(settleResponse, RoundTrip(settleResult));
    CheckSettleResponse(settleResponse, SettleSequence[attempt], $"Game → Gate 第 {attempt + 1} 次回执响应");
    Write(MergeContractFiles.SettleResponse(attempt), Encode(settleResponse));
}
Pass($"结清回执往返 {SettleSequence.Length} 次：{string.Join(" → ", SettleSequence)}，客户端声明只到 Game，回包取服务器记录");
return;

void WriteOpen(string name, InnerMergeVersionTarget? target, bool hasTarget)
{
    var result = G2Game_MergeResponse.Create();
    result.PlayVersion = LoadedPlay;
    result.Branch = Branch;
    result.ServerTime = ServerTime;
    result.Snapshot = InnerSnapshot(Confirmed);
    result.Target = target;
    var response = G2C_OpenMergeResponse.Create();
    MergeGate.Fill(response, RoundTrip(result));
    CheckOpenResponse(response, hasTarget, $"Game → Gate 开局响应 {name}");
    Write(name, Encode(response));
}

// Gate 的 Forward 从可信会话填写角色与会话，这里按同样的位置写入后再过一次 MemoryPack。
G2Game_MergeRequest Trusted(G2Game_MergeRequest request)
{
    request.RoleId = roleId;
    request.SessionPeerId = sessionPeerId;
    return RoundTrip(request);
}

byte[] Read(string name) => File.ReadAllBytes(Path.Combine(dir, name));

void Write(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(dir, name), bytes);

static T RoundTrip<T>(T message)
    => MemoryPackSerializer.Deserialize<T>(MemoryPackSerializer.Serialize(message))
        ?? throw new InvalidOperationException($"{typeof(T).Name} MemoryPack 往返为空");

static InnerMergeSnapshot InnerSnapshot(long confirmed)
{
    var snapshot = InnerMergeSnapshot.Create();
    snapshot.ConfirmedSequence = confirmed;
    snapshot.State = State;
    snapshot.Digest = Digest;
    return snapshot;
}

static InnerMergeVersionTarget InnerTarget(MergeVersionAction action)
{
    var target = InnerMergeVersionTarget.Create();
    target.PlayVersion = TargetPlay;
    target.ReleaseId = TargetRelease;
    target.MinHostVersion = MinHost;
    target.Generation = Generation;
    target.Action = (int)action;
    return target;
}

static InnerMergeSwitchState InnerState(MergeSwitchEntry entry, long confirmed, string digest, long upper, bool pending)
{
    var state = InnerMergeSwitchState.Create();
    state.Branch = Branch;
    state.PreviousBranch = PreviousBranch;
    state.LoadedReleaseId = LoadedRelease;
    state.PlayVersion = LoadedPlay;
    state.ReleaseId = CurrentRelease;
    state.Target = InnerTarget(MergeVersionAction.SettleOldBranch);
    state.CanSettle = true;
    state.Entry = (int)entry;
    state.HasPendingQueue = pending;
    state.ConfirmedSequence = confirmed;
    state.ConfirmedDigest = digest;
    state.PendingUpperSequence = upper;
    return state;
}

static void Pass(string check) => Console.WriteLine($"PASS [版本协商契约] {check}");
