using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Generated;
using Fantasy.Network;
using Fantasy.Tasks;
using GameLogic;
using GameProto;

if (args is ["--check-deployment-config"])
    Environment.Exit(DeploymentConfigCheck.SelfTest());
if (args is ["--invite-config", var inviteRoot])
    Environment.Exit(InviteCheck.WriteConfig(inviteRoot));
if (args is ["--invite", .. var invite] && invite.Length == 6)
{
    Client.Run(async () => await InviteCheck.Run(invite));
    return;
}
if (args.Length != 5 || args[4] is not ("exercise" or "reload"))
    throw new ArgumentException("用法：MergeAuthority <auth> <gate> <Headless 程序> <Headless 报告> <exercise|reload>");
bool exercise = args[4] == "exercise";
string headlessPath = args[2];
string reportPath = args[3];
var json = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    Converters = { new JsonStringEnumConverter() }
};
Replay ReadReport() => JsonSerializer.Deserialize<Replay>(File.ReadAllText(reportPath), json)
    ?? throw new InvalidOperationException("Headless 报告为空");
var userName = Environment.GetEnvironmentVariable("DGAME_MERGE_TEST_USER")
    ?? throw new InvalidOperationException("缺少隔离测试账号");
var password = Environment.GetEnvironmentVariable("DGAME_MERGE_TEST_PASSWORD")
    ?? throw new InvalidOperationException("缺少隔离测试密码");
// 版本取自 Headless 基线：它和服务端读同一份 bin 产物。
var version = Headless([]).Version.PlayVersion;

Client.Run(async () =>
{
    await new MergeAuthority_AssemblyInitializer().Initialize();
    var gate = await Session.Connect(args[1], NetworkProtocolType.KCP);
    if (exercise)
    {
        using var anonymous = await Open(gate, version);
        Require(anonymous.Status == MergePlayStatus.NotAuthenticated, "未登录的会话无法开局");
    }

    var authentication = await Session.Connect(args[0], NetworkProtocolType.KCP);
    if (exercise)
    {
        var register = C2A_RegisterRequest.Create();
        register.UserName = userName;
        register.Password = password;
        using var response = await authentication.Call(register);
        Require(response is A2C_RegisterResponse { ErrorCode: 0 }, "KCP 注册");
    }

    var login = C2A_LoginRequest.Create();
    login.UserName = userName;
    login.Password = password;
    using var loginResponse = await authentication.Call(login);
    Require(loginResponse is A2C_LoginResponse { ErrorCode: 0, ServerInfoList.Count: > 0 }, "KCP 认证");
    var account = (A2C_LoginResponse)loginResponse!;
    // 不改写响应里的地址：认证下发的区服与 Gate 必须是服务端所读配置目录（部署绑定或开发约定）里的区服表。
    var configRoot = ConfigSystem.ResolveConfigRoot();
    var zones = new TbServerConfig(ConfigSystem.CreateLoader(configRoot)("tbserverconfig")).dataList
        .Select(server => (server.ID, server.Address, server.Port)).ToList();
    var delivered = account.ServerInfoList.Select(server => (server.ServerID, server.Address, server.Port)).ToList();
    Require(delivered.SequenceEqual(zones), $"认证响应下发 {configRoot} 的区服与 Gate 入口（{string.Join(",", delivered)}）");
    await LoginGate(gate, account);

    if (!exercise)
    {
        var saved = ReadReport();
        using var reloaded = await Open(gate, version);
        long last = saved.Input.Operations[^1].Sequence;
        Require(reloaded.Status == MergePlayStatus.Success && StateMatches(reloaded.Snapshot, saved.Steps[^1].State, last),
            $"重启 Fantasy 后从 MongoDB 恢复完整状态（含发射器状态、背包、撤销记录、经营日和订单）、摘要和确认序号 {last}");
        Require(saved.Steps[^1].State.RewardDepot.Length > 0,
            "预设场景结束时临时奖励仓有棋子，供 GM 拒绝用例作参数、回执窗口用例领取");
        last = await GmRejected(gate, reloaded, saved, last);
        await ReceiptWindow(gate, reloaded, saved, last);
        return;
    }

    using (var wrong = await Open(gate, "merge-old"))
        Require(wrong.Status == MergePlayStatus.VersionMismatch && wrong.PlayVersion == version &&
            wrong.Snapshot == null && string.IsNullOrEmpty(wrong.Branch), "错误版本得到更新提示信息");

    var probe = new Operation(1, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), MergeCommandType.Drag, 0, 1);
    using (var command = await Submit(gate, "merge-old", "", 1, probe))
        Require(command.Status == MergePlayStatus.VersionMismatch && command.PlayVersion == version &&
            command.Snapshot == null, "错误版本的首条指令被拦截");

    using (var command = await Submit(gate, version, "", 1, probe))
        Require(command.Status == MergePlayStatus.BranchClosed && command.Snapshot == null, "匹配版本仍需完成握手");

    using var opened = await Open(gate, version);
    Require(opened.Status == MergePlayStatus.Success && opened.PlayVersion == version &&
        !string.IsNullOrEmpty(opened.Branch) && opened.Snapshot is { ConfirmedSequence: 0, State.Length: > 0 },
        "匹配版本开局并取得权威初始状态");
    Require(Math.Abs(opened.ServerTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) <= 60, "开局响应下发服务器当前 Unix 秒");

    // Headless 从服务器下发的开局存档执行同一预设场景，之后每条确认都和它逐字节比较。
    string openingPath = Path.ChangeExtension(reportPath, ".opening.txt");
    File.WriteAllText(openingPath, Convert.ToBase64String(opened.Snapshot.State));
    var replay = Headless(["--from-state", openingPath]);
    File.WriteAllText(reportPath, JsonSerializer.Serialize(replay, json));
    Require(replay.FirstDifference == null && replay.Version.PlayVersion == version, "Headless 用服务器开局存档跑通预设场景");
    Require(StateMatches(opened.Snapshot, replay.Initial, 0), "开局快照的状态和摘要与 Headless 一致");
    Require(replay.Initial.LogicalTime == opened.ServerTime && replay.Initial.Stamina > 0,
        "开局逻辑时间是服务器时间，资源按配置初始化");
    var first = replay.Input.Operations[0];
    var second = replay.Input.Operations[1];
    var next = replay.Input.Operations[2];
    var regressed = replay.Input.Operations[3];
    Require(replay.Steps[0].Events.Any(item => item.Kind == MergeEventKind.CellStateChanged),
        "预设场景的第一次合成解开了相邻遮罩");
    string branch = opened.Branch;
    using (var retried = await Open(gate, version))
        Require(retried.Status == MergePlayStatus.Success && retried.Branch == branch, "重复握手保留当前分支");

    using (var gap = await Submit(gate, version, branch, 2, second))
        Require(gap.Status == MergePlayStatus.SequenceGap && gap.ExpectedSequence == 1 &&
            gap.Snapshot == null && gap.Events.Count == 0, "缺号时暂缓执行并返回待补序号");

    foreach (var (kind, data) in new[]
    {
        (MergeCommandType.Sell, ScheduleInk.Flower.Copy()),
        (MergeCommandType.RecordSchedulePhoto, new byte[] { 1, 2, 1 }),
        (MergeCommandType.RecordSchedulePhoto, new byte[ScheduleInk.MaxBytes + 1])
    })
    {
        var malformed = C2G_MergeCommandRequest.Create();
        malformed.PlayVersion = version;
        malformed.Branch = branch;
        var bad = CSMergeOperation.Create();
        bad.Sequence = 1;
        bad.LogicalTime = first.LogicalTime;
        bad.Kind = (int)kind;
        bad.Ink = data;
        malformed.Commands.Add(bad);
        using var rejected = await CallCommand(gate, malformed);
        Require(rejected.Status == MergePlayStatus.UnsupportedCommand && rejected.Snapshot == null &&
            rejected.Rejections.Count == 0 && rejected.Events.Count == 0, "签名载荷-错误位置、截断或超长不确认序号");
    }

    // 未知的指令类型（99）和多余参数（出售带了第二个参数）都不确认序号、不改存档。
    foreach (var (kind, a, b, check) in new[] { (99, 0, 0, "类型 99"), ((int)MergeCommandType.Sell, 0, 1, "出售多给一个参数") })
    {
        var malformed = C2G_MergeCommandRequest.Create();
        malformed.PlayVersion = version;
        malformed.Branch = branch;
        var bad = CSMergeOperation.Create();
        bad.Sequence = 1;
        bad.LogicalTime = first.LogicalTime;
        bad.Kind = kind;
        bad.A = a;
        bad.B = b;
        malformed.Commands.Add(bad);
        using var unsupported = await CallCommand(gate, malformed);
        Require(unsupported.Status == MergePlayStatus.UnsupportedCommand && unsupported.Snapshot == null &&
            unsupported.Rejections.Count == 0 && unsupported.Events.Count == 0, $"坏指令-{check}：返回 UnsupportedCommand，不确认序号");
        using var unchanged = await Open(gate, version);
        Require(unchanged.Status == MergePlayStatus.Success && unchanged.Branch == branch &&
            StateMatches(unchanged.Snapshot, replay.Initial, 0), $"坏指令-{check}：确认序号仍为 0，存档状态与摘要同开局");
    }

    // 丢弃第一次回包，模拟客户端在处理确认前丢失响应。
    using (await Submit(gate, version, branch, 1, first))
    {
    }
    using (var confirmed = await Submit(gate, version, branch, 1, first))
        Require(ConfirmationMatches(confirmed, replay, 1), "同序号重发取得 Headless 第一条确认，合成与解遮罩事件各一份");

    using (var confirmed = await Submit(gate, version, branch, 2, second))
        Require(ConfirmationMatches(confirmed, replay, 2), "补齐后第二条指令拒绝，状态和零事件与 Headless 一致");

    using (var late = await Submit(gate, version, branch, 1, next))
        Require(ConfirmationMatches(late, replay, 1), "迟到重发返回原确认，其他操作参数无法改写该序号");

    using (var batch = await SubmitBatch(gate, version, branch, first, second))
        Require(batch.Status == MergePlayStatus.Success && batch.Sequence == 2 && batch.ExpectedSequence == 3 &&
            batch.Rejections.SequenceEqual(replay.Steps.Take(2).Select(step => (int)step.Rejection)) &&
            SameEvents(batch.Events, replay.Steps[0].Events.Select(FromReplay)) &&
            StateMatches(batch.Snapshot, replay.Steps[1].State, 2),
            "重复批次只结算一次：返回每条原确认、同一份事件，状态与首次确认相同");

    using var firstRecovery = await Open(gate, version, branch);
    Require(firstRecovery.Status == MergePlayStatus.Success && firstRecovery.Branch != branch &&
        StateMatches(firstRecovery.Snapshot, replay.Steps[1].State, 2), "恢复换支并下载已确认的完整快照");
    using var secondRecovery = await Open(gate, version, branch);
    Require(secondRecovery.Status == MergePlayStatus.Success && secondRecovery.Branch == firstRecovery.Branch &&
        StateMatches(secondRecovery.Snapshot, replay.Steps[1].State, 2), "丢弃恢复回包后可用同一旧分支重新下载");

    using (var late = await Submit(gate, version, branch, 3, next))
        Require(late.Status == MergePlayStatus.BranchClosed, "旧分支迟到指令无法改写存档");

    var nextCommand = Submit(gate, version, secondRecovery.Branch, 3, next);
    var concurrentRetry = Submit(gate, version, secondRecovery.Branch, 3, next);
    using var nextConfirmation = await nextCommand;
    using var nextRetry = await concurrentRetry;
    foreach (var confirmation in new[] { nextConfirmation, nextRetry })
        Require(ConfirmationMatches(confirmation, replay, 3), "新分支从序号 3 继续，并发重发得到与 Headless 一致的同一份确认");

    var reconnected = await Session.Connect(args[1], NetworkProtocolType.KCP);
    await LoginGate(reconnected, account);
    using (var stolenBranch = await Submit(reconnected, version, secondRecovery.Branch, 4, next))
        Require(stolenBranch.Status == MergePlayStatus.BranchClosed, "新认证会话无法沿用原会话的分支");
    using var resumed = await Open(reconnected, version, branch);
    Require(resumed.Status == MergePlayStatus.Success && resumed.Branch != secondRecovery.Branch &&
        StateMatches(resumed.Snapshot, replay.Steps[2].State, 3), "重连后仍可重试快照下载并取得已存进度");

    // 逻辑时间超前：晚于服务器收到时间加容差。照常确认序号，状态不变，客户端据此走快照恢复。
    var ahead = next with { Sequence = 4, LogicalTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600 };
    using (var rejected = await Submit(reconnected, version, resumed.Branch, 4, ahead))
        Require(rejected.Status == MergePlayStatus.Success && rejected.Sequence == 4 &&
            rejected.Rejections.SequenceEqual([(int)MergeRejection.LogicalTimeAhead]) && rejected.Events.Count == 0 &&
            rejected.Snapshot is { ConfirmedSequence: 4 } &&
            Convert.ToBase64String(rejected.Snapshot.State) == replay.Steps[2].State.Saved,
            "逻辑时间超前的指令被拒绝并确认序号，状态不变");

    // 逻辑时间倒退：早于上一条已生效指令，由共享规则拒绝，结果与 Headless 第 4 步一致。
    using (var rejected = await Submit(reconnected, version, resumed.Branch, 5, regressed))
        Require(replay.Steps[3].Rejection == MergeRejection.LogicalTimeRegressed &&
            ConfirmationMatches(rejected, replay, 5, 3), "逻辑时间倒退的指令被拒绝并确认序号，状态和摘要与 Headless 一致");

    using var corrected = await Open(reconnected, version, resumed.Branch);
    Require(corrected.Status == MergePlayStatus.Success && corrected.Branch != resumed.Branch &&
        StateMatches(corrected.Snapshot, replay.Steps[3].State, 5) &&
        Convert.ToBase64String(corrected.Snapshot.State) == replay.Steps[2].State.Saved,
        "时间被拒后按快照恢复：换支并下发未受影响的权威状态");

    // 生产指令：合成出发射器、点击发射器，以及跳过充能、收取、释放、戳破、领取各一条，
    // 再用 GM 指令摆出自动发射器走自动补位（成功一条、无可补位一条），
    // 用 GM 指令生成气泡和临时奖励仓棋子走通释放、收取、领取，
    // 然后是出售 → 撤销 → 入包 → 出包 → 扩容和删除 → 撤销，
    // 最后交付第 1 天的全部订单并领取日奖励换天，逐条与 Headless 比较。
    var production = replay.Input.Operations.Skip(4).ToArray();
    var produced = replay.Steps.Skip(4).SelectMany(step => step.Events).Select(item => item.Kind).ToHashSet();
    Require(production.Select(item => item.Kind).Distinct().Count() == 21 &&
        produced.IsSupersetOf([MergeEventKind.PieceSpawned, MergeEventKind.BubbleReleased,
            MergeEventKind.PieceCollected, MergeEventKind.RewardStored, MergeEventKind.RewardClaimed,
            MergeEventKind.PieceDisposed, MergeEventKind.PieceRestored, MergeEventKind.PieceStored,
            MergeEventKind.PieceTaken, MergeEventKind.BagExpanded, MergeEventKind.PieceDelivered,
            MergeEventKind.OrderDelivered, MergeEventKind.SchedulePhotoRecorded, MergeEventKind.DayRewardReady, MergeEventKind.DayAdvanced]),
        "预设场景含 21 种指令，包括日程拍照和领取、发射器产出、气泡释放、资源棋子收取、临时奖励仓领取，" +
        "买体力、出售、删除、撤销、入包、出包、扩容、交付订单、领取日奖励都成功");
    // 最后 8 条留作断网积压：Headless 的逐条结果就是客户端断网期间的本地预测。
    // 这 8 条里有交付订单和领取日奖励（换天），以及换天后被拒绝的交付和领取各一条。
    const int backlogSize = 8;
    var online = production[..^backlogSize];

    // 自动补位两条都在断网积压之前逐条确认：紧跟在 GM 摆放之后的第一条成功、产物来自摆放的那一格，第二条无可补位。
    int firstAuto = Array.FindIndex(online, item => item.Kind == MergeCommandType.AutoEmit);
    var put = online.ElementAtOrDefault(firstAuto - 1);
    var autoSteps = replay.Steps.Skip(4).Where((_, index) => production[index].Kind == MergeCommandType.AutoEmit).ToArray();
    Require(put.Kind == MergeCommandType.GmPutPiece && autoSteps.Length == 2 &&
        online.Count(item => item.Kind == MergeCommandType.AutoEmit) == 2 &&
        autoSteps[0].Rejection == MergeRejection.None &&
        autoSteps[0].Events.Any(item => item.Kind == MergeEventKind.PieceSpawned && item.Source == put.A) &&
        autoSteps[1].Rejection == MergeRejection.NothingToEmit && autoSteps[1].Events.Length == 0,
        $"预设场景含自动补位两条：GM 在格 {put.A} 放 {put.B} 后补位成功、产物来源为该格，再补位拒绝 NothingToEmit，都在断网积压之前");
    // 买体力两条在断网积压之前逐条确认：第一条免费（只有体力事件），第二条扣钻。
    var buySteps = replay.Steps.Skip(4).Where((_, index) => production[index].Kind == MergeCommandType.BuyStamina).ToArray();
    Require(online.Count(item => item.Kind == MergeCommandType.BuyStamina) == 2 && buySteps.Length == 2 &&
        buySteps.All(step => step.Rejection == MergeRejection.None) &&
        buySteps[0].Events.All(item => item.Kind == MergeEventKind.ResourceChanged && item.Piece == (int)RewardType.Stamina) &&
        buySteps[1].Events.Any(item => item.Kind == MergeEventKind.ResourceChanged && item.Piece == (int)RewardType.Diamond &&
                                       item.Value < 0),
        "预设场景含买体力两条：免费一次只加体力、付费一次扣钻，都在断网积压之前");
    for (int index = 0; index < online.Length; index++)
    {
        using var confirmed = await Submit(reconnected, version, corrected.Branch, online[index].Sequence, online[index]);
        Require(ConfirmationMatches(confirmed, replay, (int)online[index].Sequence, index + 4),
            $"{online[index].Kind}（序号 {online[index].Sequence}）的拒绝原因、事件、状态和摘要与 Headless 一致");
    }

    // 断网积压补发：重连后先握手换支，再把积压的指令按原序号和原逻辑时间一批补发。
    // 服务器逐条结算后的拒绝原因、事件和最终状态与客户端本地预测一致，客户端不需要快照恢复。
    var backlog = production[^backlogSize..];
    var predicted = replay.Steps[^backlogSize..];
    using var afterOffline = await Open(reconnected, version, corrected.Branch);
    Require(afterOffline.Status == MergePlayStatus.Success && afterOffline.Branch != corrected.Branch &&
        StateMatches(afterOffline.Snapshot, replay.Steps[^(backlogSize + 1)].State, online[^1].Sequence),
        "断网重连后握手换支，快照停在断网前最后一条确认");
    using (var resent = await SubmitBatch(reconnected, version, afterOffline.Branch, backlog))
        Require(resent.Status == MergePlayStatus.Success && resent.Sequence == backlog[^1].Sequence &&
            resent.ExpectedSequence == backlog[^1].Sequence + 1 &&
            predicted.Any(step => step.Rejection == MergeRejection.None) &&
            predicted.Any(step => step.Rejection != MergeRejection.None) &&
            resent.Rejections.SequenceEqual(predicted.Select(step => (int)step.Rejection)) &&
            SameEvents(resent.Events, predicted.SelectMany(step => step.Events).Select(FromReplay)) &&
            StateMatches(resent.Snapshot, replay.Steps[^1].State, backlog[^1].Sequence),
            $"断网积压 {backlogSize} 条一批补发：每条的拒绝原因、全部事件和最终状态、摘要与客户端本地预测（Headless）一致");

    // 确认丢失后整批重发：交付和领取日奖励不会再结算一次，订单奖励、日奖励和经营日都停在首次确认的结果。
    Require(backlog.Count(item => item.Kind == MergeCommandType.DeliverOrder) >= 2 &&
        backlog.Count(item => item.Kind == MergeCommandType.RecordSchedulePhoto) == 1 &&
        backlog.Count(item => item.Kind == MergeCommandType.ClaimScheduleReward) == 1 &&
        backlog.Count(item => item.Kind == MergeCommandType.ClaimDayReward) == 1 &&
        predicted.Count(step => step.Events.Any(item => item.Kind == MergeEventKind.DayAdvanced)) == 1,
        "积压批次含交付订单和领取日奖励，其中换天恰好一次");
    using (var repeated = await SubmitBatch(reconnected, version, afterOffline.Branch, backlog))
        Require(repeated.Status == MergePlayStatus.Success && repeated.Sequence == backlog[^1].Sequence &&
            repeated.Rejections.SequenceEqual(predicted.Select(step => (int)step.Rejection)) &&
            SameEvents(repeated.Events, predicted.SelectMany(step => step.Events).Select(FromReplay)) &&
            StateMatches(repeated.Snapshot, replay.Steps[^1].State, backlog[^1].Sequence),
            "交付与领取的重复批次只结算一次：返回每条原确认、同一份事件，状态和摘要与首次确认相同");

    await ProductionOnlyThreeDays();
});

// 纯生产 3 个经营日：另注册一个新账号（现有账号由演练与重启阶段占用），把它的开局存档交给 Headless 跑固定时间脚本试玩，
// 不用 GM，只靠发射器产出、合成、交付和换天。全部指令取开局逻辑时间：服务器拒绝晚于“收到时间 + 容差”的逻辑时间，
// 原脚本每步推进 1 秒，3 天的指令会超出容差。逐条提交，每条的拒绝原因、事件和状态摘要都与 Headless 一致。
// 到第 4 天后脚本再接商城结算与买货架棋子，同样逐条比较。
async FTask ProductionOnlyThreeDays()
{
    // 认证服务登录后会断开会话，新账号另连一次。
    var authentication = await Session.Connect(args[0], NetworkProtocolType.KCP);
    string producer = userName + "_p";
    var register = C2A_RegisterRequest.Create();
    register.UserName = producer;
    register.Password = password;
    using (var registered = await authentication.Call(register))
        Require(registered is A2C_RegisterResponse { ErrorCode: 0 }, "纯生产-另注册新账号");
    var login = C2A_LoginRequest.Create();
    login.UserName = producer;
    login.Password = password;
    using var loginResponse = await authentication.Call(login);
    Require(loginResponse is A2C_LoginResponse { ErrorCode: 0, ServerInfoList.Count: > 0 }, "纯生产-新账号认证");
    var gate = await Session.Connect(args[1], NetworkProtocolType.KCP);
    await LoginGate(gate, (A2C_LoginResponse)loginResponse!);

    using var opened = await Open(gate, version);
    Require(opened.Status == MergePlayStatus.Success && opened.Snapshot is { ConfirmedSequence: 0, State.Length: > 0 },
        "纯生产-新账号开局，确认序号为 0");
    string openingPath = Path.ChangeExtension(reportPath, ".production.opening.txt");
    File.WriteAllText(openingPath, Convert.ToBase64String(opened.Snapshot.State));
    var report = Headless(["--from-state", openingPath]);
    File.WriteAllText(Path.ChangeExtension(reportPath, ".production.json"), JsonSerializer.Serialize(report, json));
    var play = report.Playthrough;
    Require(report.FirstDifference == null && play.Scenario == "orders-3days-fixed" &&
        play.InitialState == Convert.ToBase64String(opened.Snapshot.State) &&
        play.Operations.All(item => item.LogicalTime == opened.ServerTime) && play.End.Day == 4,
        $"纯生产-Headless 从新账号开局存档以固定时间（{opened.ServerTime}）跑完 3 天，共 {play.Operations.Length} 条指令");
    Require(!play.Operations.Any(item => MergeCommand.Create(item.Kind, item.A, item.B, item.C, item.Ink).IsGm),
        "纯生产-指令里没有 GM 类型");

    var events = new List<MergeEvent>();
    for (int i = 0; i < play.Operations.Length; i++)
    {
        var operation = play.Operations[i];
        var step = play.Steps[i];
        using var confirmed = await Submit(gate, version, opened.Branch, operation.Sequence, operation);
        var received = confirmed.Events.Select(FromWire).ToArray();
        if (!(confirmed.Status == MergePlayStatus.Success && confirmed.Sequence == operation.Sequence &&
              confirmed.Rejections.SequenceEqual([(int)step.Rejection]) &&
              received.SequenceEqual(step.Events.Select(FromReplay)) &&
              confirmed.Snapshot is { } snapshot && snapshot.ConfirmedSequence == operation.Sequence &&
              snapshot.Digest == step.Digest))
            Require(false, $"纯生产-第 {i + 1} 条 {operation.Kind}（序号 {operation.Sequence}）的拒绝原因、事件、状态摘要与 Headless 一致");
        events.AddRange(received);
    }

    var claims = play.Operations.Where(item => item.Kind is MergeCommandType.ClaimDayReward or MergeCommandType.ClaimScheduleReward).ToArray();
    var advanced = events.Where(item => item.Kind == MergeEventKind.DayAdvanced).ToArray();
    Require(play.Steps.All(step => step.Rejection == MergeRejection.None),
        $"纯生产-{play.Operations.Length} 条指令逐条确认，拒绝原因、事件、状态摘要都与 Headless 一致，没有拒绝");
    Require(claims.Length == 3 && advanced.Length == 3 && advanced[^1].Day == 4,
        "纯生产-服务器确认 3 次领取日奖励并换天，经营日到 4");

    var signed = play.Operations.Single(item => item.Kind == MergeCommandType.RecordSchedulePhoto && item.Ink != null);
    var paid = claims.Single(item => item.Kind == MergeCommandType.ClaimScheduleReward && item.A == signed.A);
    using (var before = await Open(gate, version))
    using (var repeated = await SubmitBatch(gate, version, before.Branch,
        signed with { Sequence = before.Snapshot.ConfirmedSequence + 1 },
        paid with { Sequence = before.Snapshot.ConfirmedSequence + 2 }))
        Require(repeated.Status == MergePlayStatus.Success && repeated.Events.Count == 0 &&
            repeated.Rejections.SequenceEqual([(int)MergeRejection.ScheduleNotReady, (int)MergeRejection.DayRewardNotReady]) &&
            repeated.Snapshot.State.SequenceEqual(before.Snapshot.State), "签名载荷-跨天新序号重拍和重领均拒绝，照片奖励不变");

    // 第 4 天货架解锁：Headless 在 3 天之后接了商城结算和买货架棋子，上面逐条比较已覆盖它们的拒绝原因、事件和摘要。
    var settle = play.Steps[^2].Events.Select(FromReplay).ToArray();
    var bought = play.Steps[^1].Events.Select(FromReplay).ToArray();
    Require(play.Operations[^2].Kind == MergeCommandType.SettleShop && play.Operations[^1].Kind == MergeCommandType.BuyShelfPiece &&
        settle.Any(item => item.Kind == MergeEventKind.ShelfRefreshed && !item.PaidRefresh && item.ShelfRevision == 1) &&
        bought.Any(item => item.Kind == MergeEventKind.ResourceChanged && item.ResourceType == RewardType.Diamond && item.Amount < 0) &&
        bought.Any(item => item.Kind == MergeEventKind.RewardStored),
        "纯生产-第 4 天接商城结算（生成第 1 版货架）与买货架棋子（扣钻、棋子入临时奖励仓），服务端确认与 Headless 一致");
}

// 重启阶段以 Release 启动，非开发模式不接受 GM 指令。两条 GM 指令的参数在开发模式下都能生效，
// 被拒绝只因运行模式：照常确认序号，没有事件，状态字节不变。返回确认后的序号。
async FTask<long> GmRejected(Session gate, G2C_OpenMergeResponse reloaded, Replay saved, long last)
{
    var end = saved.Steps[^1].State;
    int piece = end.RewardDepot[0];
    using var rejected = await SubmitBatch(gate, version, reloaded.Branch,
        new Operation(last + 1, end.LogicalTime, MergeCommandType.GmPutPiece, MergeCommand.FirstEmptyCell, piece),
        new Operation(last + 2, end.LogicalTime, MergeCommandType.GmStoreReward, piece, 0));
    Require(rejected.Status == MergePlayStatus.Success && rejected.Sequence == last + 2 &&
        rejected.ExpectedSequence == last + 3 &&
        rejected.Rejections.SequenceEqual([(int)MergeRejection.GmNotAllowed, (int)MergeRejection.GmNotAllowed]) &&
        rejected.Events.Count == 0 && rejected.Snapshot is { } snapshot && snapshot.ConfirmedSequence == last + 2 &&
        snapshot.State.AsSpan().SequenceEqual(reloaded.Snapshot.State),
        $"GM-非开发模式拒绝：Release 下 GmPutPiece 与 GmStoreReward 一批提交，序号 {last + 2} 确认，" +
        "两条均为 GmNotAllowed、零事件，快照字节与提交前相同");
    return last + 2;
}

// 回执窗口：服务端只保留最近 MaxCommandsPerBatch 条确认。连续确认窗口加一条指令，
// 窗口最早的序号是领取临时奖励仓棋子（被接受、有事件、改变状态），其余是被拒绝、零事件的领取日奖励，
// 取错回执下标时拒绝码或事件对不上。再重发恰好早一个序号，应已滑出窗口。
async FTask ReceiptWindow(Session gate, G2C_OpenMergeResponse reloaded, Replay saved, long last)
{
    const int window = MergeGame.MaxCommandsPerBatch;
    var end = saved.Steps[^1].State;
    string branch = reloaded.Branch;
    Operation Filler(long sequence) => new(sequence, end.LogicalTime, MergeCommandType.ClaimDayReward, 0, 0);
    var claim = new Operation(last + 2, end.LogicalTime, MergeCommandType.ClaimReward, end.RewardDepot[0], 0);

    using (var outside = await Submit(gate, version, branch, last + 1, Filler(last + 1)))
        Require(outside.Status == MergePlayStatus.Success && outside.Rejections.SequenceEqual([(int)MergeRejection.DayRewardNotReady]) &&
            outside.Events.Count == 0, "第 2 天未完成订单时领取日奖励被拒绝、零事件");
    using var claimed = await Submit(gate, version, branch, claim.Sequence, claim);
    Require(claimed.Status == MergePlayStatus.Success && claimed.Rejections.SequenceEqual([(int)MergeRejection.None]) &&
        claimed.Events.Count > 0 && claimed.Snapshot is { State: not null } &&
        !claimed.Snapshot.State.AsSpan().SequenceEqual(reloaded.Snapshot.State),
        "领取临时奖励仓棋子被接受，有事件并改变状态");
    var fillers = Enumerable.Range(0, window - 1).Select(offset => Filler(last + 3 + offset)).ToArray();
    using var filled = await SubmitBatch(gate, version, branch, fillers);
    long confirmed = last + 1 + window;
    Require(filled.Status == MergePlayStatus.Success && filled.Sequence == confirmed &&
        filled.Rejections.All(item => item == (int)MergeRejection.DayRewardNotReady) && filled.Events.Count == 0,
        $"连续确认 {window + 1} 条指令，超过回执窗口 {window} 条");

    using (var resent = await Submit(gate, version, branch, claim.Sequence, claim))
        Require(resent.Status == MergePlayStatus.Success && resent.Sequence == claim.Sequence &&
            resent.Rejections.SequenceEqual(claimed.Rejections) && SameEvents(resent.Events, claimed.Events.Select(FromWire)) &&
            resent.Snapshot is { } snapshot && snapshot.ConfirmedSequence == claim.Sequence &&
            snapshot.State.AsSpan().SequenceEqual(claimed.Snapshot.State) && snapshot.Digest == claimed.Snapshot.Digest,
            $"回执-窗口内重发：最近 {window} 条里最早的序号 {claim.Sequence} 返回首次确认的拒绝码、事件、快照字节和摘要");
    using (var expired = await Submit(gate, version, branch, last + 1, Filler(last + 1)))
        Require(expired.Status == MergePlayStatus.BranchClosed && expired.Snapshot == null,
            $"回执-窗口外重发：早一个序号 {last + 1} 返回 BranchClosed，没有快照");

    using var recovered = await Open(gate, version, branch);
    Require(recovered.Status == MergePlayStatus.Success && recovered.Branch != branch &&
        recovered.Snapshot is { } recovery && recovery.ConfirmedSequence == confirmed &&
        recovery.State.AsSpan().SequenceEqual(filled.Snapshot.State) && recovery.Digest == filled.Snapshot.Digest,
        $"回执-截断后重启仍可恢复：握手换支，快照为最后确认的状态与序号 {confirmed}");
}

// 运行 Headless，返回它写到标准输出的报告；摘要在标准错误流，直接透传。
Replay Headless(string[] arguments)
{
    var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
    start.ArgumentList.Add(headlessPath);
    foreach (string argument in arguments)
        start.ArgumentList.Add(argument);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 Headless");
    string output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
        throw new InvalidOperationException($"Headless 退出码 {process.ExitCode}");
    return JsonSerializer.Deserialize<Replay>(output, json) ?? throw new InvalidOperationException("Headless 报告为空");
}

static async FTask LoginGate(Session gate, A2C_LoginResponse account)
{
    var gateLogin = C2G_LoginRequest.Create();
    gateLogin.Token = account.Token;
    gateLogin.ServerID = account.ServerInfoList[0].ServerID;
    using var response = await gate.Call(gateLogin);
    Require(response is G2C_LoginResponse { ErrorCode: 0, PlayerData: not null }, "KCP 进入 Gate");
}

static async FTask<G2C_OpenMergeResponse> Open(Session gate, string version, string previousBranch = "")
{
    var request = C2G_OpenMergeRequest.Create();
    request.PlayVersion = version;
    request.PreviousBranch = previousBranch;
    var response = (G2C_OpenMergeResponse)await gate.Call(request);
    if (response.ErrorCode == 0)
        return response;

    var code = response.ErrorCode;
    response.Dispose();
    throw new InvalidOperationException($"开局 RPC 返回 {code}");
}

static async FTask<G2C_MergeCommandResponse> Submit(Session gate, string version, string branch, long sequence, Operation operation)
{
    var request = C2G_MergeCommandRequest.Create();
    request.PlayVersion = version;
    request.Branch = branch;
    request.Commands.Add(Command(sequence, operation));
    return await CallCommand(gate, request);
}

// 与客户端发出的编码同源：项目文件链接客户端的 MergeCommandEncoder。
static CSMergeOperation Command(long sequence, Operation operation)
    => MergeCommandEncoder.Encode(sequence, operation.LogicalTime,
        MergeCommand.Create(operation.Kind, operation.A, operation.B, operation.C, operation.Ink));

static async FTask<G2C_MergeCommandResponse> SubmitBatch(Session gate, string version, string branch,
    params Operation[] operations)
{
    var request = C2G_MergeCommandRequest.Create();
    request.PlayVersion = version;
    request.Branch = branch;
    foreach (var operation in operations)
        request.Commands.Add(Command(operation.Sequence, operation));
    return await CallCommand(gate, request);
}

static async FTask<G2C_MergeCommandResponse> CallCommand(Session gate, C2G_MergeCommandRequest request)
{
    var response = (G2C_MergeCommandResponse)await gate.Call(request);
    if (response.ErrorCode == 0)
        return response;

    var code = response.ErrorCode;
    response.Dispose();
    throw new InvalidOperationException($"指令 RPC 返回 {code}");
}

// step 为 Headless 报告里对应的步骤下标；序号 5 对应第 4 步（序号 4 留给时间超前用例）。
bool ConfirmationMatches(G2C_MergeCommandResponse confirmation, Replay replay, int sequence, int? stepIndex = null)
{
    var step = replay.Steps[stepIndex ?? sequence - 1];
    return confirmation.ErrorCode == 0 && confirmation.Status == MergePlayStatus.Success &&
        confirmation.PlayVersion == replay.Version.PlayVersion && confirmation.Sequence == sequence &&
        confirmation.ExpectedSequence == sequence + 1 &&
        confirmation.Rejections.SequenceEqual([(int)step.Rejection]) &&
        SameEvents(confirmation.Events, step.Events.Select(FromReplay)) &&
        StateMatches(confirmation.Snapshot, step.State, sequence);
}

// 完整玩法状态逐字节相同，摘要与 Headless 在同一确认序号上算出的一致。
static bool StateMatches(CSMergeSnapshot? snapshot, ReplayState expected, long sequence)
    => snapshot != null && snapshot.ConfirmedSequence == sequence && snapshot.State != null &&
        Convert.ToBase64String(snapshot.State) == expected.Saved && snapshot.Digest == expected.Digest;

// 事件统一转换成共享玩法的 MergeEvent（值相等）再按顺序比较，长度不同也判为不等。
static bool SameEvents(IEnumerable<CSMergeEvent> actual, IEnumerable<MergeEvent> expected)
    => actual.Select(FromWire).SequenceEqual(expected);

static MergeEvent FromWire(CSMergeEvent item)
    => new((MergeEventKind)item.Kind, item.Source, item.Target, item.Piece, item.Value);

static MergeEvent FromReplay(ReplayEvent item)
    => new(item.Kind, item.Source, item.Target, item.Piece, item.Value);

static void Require(bool condition, string check)
{
    if (!condition)
        throw new InvalidOperationException(check);
    Console.WriteLine($"PASS {check}");
}

// Replay 与 Operation 记录定义在链接的 GameServer/Tools/InviteDeploy/MergeRpc.cs。

[Message]
public sealed class RepeatLoginHandler : Message<G2C_RepeatLogin>
{
    protected override async FTask Run(Session session, G2C_RepeatLogin message)
    {
        Console.WriteLine("旧 Gate 会话收到重复登录通知");
        await FTask.CompletedTask;
    }
}
