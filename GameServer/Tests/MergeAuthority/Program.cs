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
using Hotfix;
using static MergeConfirmation;
using static MergeRpc;

if (args is ["--check-deployment-config"])
    Environment.Exit(DeploymentConfigCheck.SelfTest());
if (args is ["--invite-config", var inviteRoot])
    Environment.Exit(InviteCheck.WriteConfig(inviteRoot));
if (args is ["--invite", .. var invite] && invite.Length == 6)
{
    Client.Run(async () => await InviteCheck.Run(invite));
    return;
}
// 版本协商契约的客户端两端：先编码请求交给 MergeContract，再解码它写回的响应（见 MergeContractFixture）。
if (args is ["--contract-encode", var encodeDir])
{
    MergeContractClient.Encode(encodeDir);
    return;
}
if (args is ["--contract-decode", var decodeDir])
{
    MergeContractClient.Decode(decodeDir);
    return;
}
if (args.Length != 5 || args[4] is not ("exercise" or "reload"))
    throw new ArgumentException("用法：MergeAuthority <auth> <gate> <Headless 程序> <Headless 报告> <exercise|reload>");
bool exercise = args[4] == "exercise";
// 版本协商（spec #291）：同一 PlayVersion 的两个兼容发布号，A 是平常开局报告的，B 验证发布号不同照常续玩。
const string ReleaseA = "kcp-release-a";
const string ReleaseB = "kcp-release-b";
const string MinHostVariable = "DGAME_MIN_HOST_VERSION";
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
var rules = MergeRuleTables.Load(new Tables(ConfigSystem.CreateLoader(ConfigSystem.ResolveConfigRoot())));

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
        using var response = await authentication.Call(Register(userName, password));
        Require(response is A2C_RegisterResponse { ErrorCode: 0 }, "KCP 注册");
    }

    using var loginResponse = await authentication.Call(Login(userName, password));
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
        // 重启阶段绑定了最低宿主：低于它或不报宿主都要求换安装包，不建分支、不下发快照，随后的恢复仍读到原存档。
        string minHost = Environment.GetEnvironmentVariable(MinHostVariable)!;
        foreach (var (host, what) in new[] { ("1.1.9", "宿主低于最低宿主"), ("", "未报宿主") })
        {
            using var tooOld = await MergeRpc.Open(gate, version, "", ReleaseA, host);
            Require(tooOld.Status == MergePlayStatus.VersionMismatch && tooOld.Snapshot == null &&
                string.IsNullOrEmpty(tooOld.Branch) && TargetIs(tooOld.Target, MergeVersionAction.UpgradeHost, version) &&
                tooOld.Target.MinHostVersion == minHost &&
                MergeVersionCheck.Read(version, tooOld.Target, requireRelease: true) == EMergeVersionVerdict.UpgradeHost,
                $"协商-{what}：处置换安装包、带最低宿主 {minHost}，无分支无快照");
        }

        using var reloaded = await Open(gate, version);
        long last = saved.Input.Operations[^1].Sequence;
        Require(reloaded.Status == MergePlayStatus.Success && StateMatches(reloaded.Snapshot, saved.Steps[^1].State, last),
            $"重启 Fantasy 后从 MongoDB 恢复完整状态（含发射器状态、背包、撤销记录、经营日和订单）、摘要和确认序号 {last}");
        Require(TargetIs(reloaded.Target, MergeVersionAction.Continue, version) &&
            reloaded.Target.ReleaseId == Environment.GetEnvironmentVariable("DGAME_TARGET_RELEASE") &&
            reloaded.Target.Generation.ToString() == Environment.GetEnvironmentVariable("DGAME_RELEASE_GENERATION") &&
            reloaded.Target.MinHostVersion == minHost &&
            MergeVersionCheck.Read(version, reloaded.Target, requireRelease: true) == EMergeVersionVerdict.Continue,
            "协商-部署绑定的目标发布号、代次和最低宿主随开局下发，与客户端发布号不同仍继续，整版补丁包也放行");
        Require(saved.Steps[^1].State.RewardDepot.Length > 0,
            "预设场景结束时临时奖励仓有棋子，供 GM 拒绝用例作参数、回执窗口用例领取");
        last = await GmRejected(gate, reloaded, saved, last);
        await ReceiptWindow(gate, reloaded, saved, last);
        await SwitchDrill(gate, account);
        return;
    }

    using (var wrong = await Open(gate, "merge-old"))
        Require(wrong.Status == MergePlayStatus.VersionMismatch && wrong.PlayVersion == version &&
            wrong.Snapshot == null && string.IsNullOrEmpty(wrong.Branch) &&
            TargetIs(wrong.Target, MergeVersionAction.UpdateRelogin, version) &&
            MergeVersionCheck.Read("merge-old", wrong.Target, requireRelease: false) == EMergeVersionVerdict.UpdateRelogin,
            "协商-错版开局：VersionMismatch，无分支无快照，目标为服务器版本、处置更新重登");
    using (var protocol = await MergeRpc.Open(gate, version, "", ReleaseA, "", MergeVersionCheck.ProtocolVersion + 1))
        Require(protocol.Status == MergePlayStatus.VersionMismatch && protocol.Snapshot == null &&
            string.IsNullOrEmpty(protocol.Branch) && TargetIs(protocol.Target, MergeVersionAction.UpdateRelogin, version),
            "协商-协议不合：同 PlayVersion 但客户端协议版本不同，VersionMismatch、无分支无快照、处置更新重登");

    var probe = new Operation(1, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), MergeCommandType.Drag, 0, 1);
    using (var command = await Submit(gate, "merge-old", "", probe))
        Require(command.Status == MergePlayStatus.VersionMismatch && command.PlayVersion == version &&
            command.Snapshot == null && TargetIs(command.Target, MergeVersionAction.UpdateRelogin, version),
            "错误版本的首条指令被拦截，目标处置为更新重登");

    using (var command = await Submit(gate, version, "", probe))
        Require(command.Status == MergePlayStatus.BranchClosed && command.Snapshot == null, "匹配版本仍需完成握手");

    using var opened = await Open(gate, version);
    Require(opened.Status == MergePlayStatus.Success && opened.PlayVersion == version &&
        !string.IsNullOrEmpty(opened.Branch) && opened.Snapshot is { ConfirmedSequence: 0, State.Length: > 0 } &&
        TargetIs(opened.Target, MergeVersionAction.Continue, version) &&
        MergeVersionCheck.Read(version, opened.Target, requireRelease: false) == EMergeVersionVerdict.Continue,
        "匹配版本开局并取得权威初始状态，目标处置为继续");
    // 演练阶段不绑协商目标：目标发布号为空、代次 0。整版补丁包不能把缺省读成放行（#293），按目标未知暂停新开局。
    Require(string.IsNullOrEmpty(opened.Target.ReleaseId) && opened.Target.Generation == 0 &&
        MergeVersionCheck.Read(version, opened.Target, requireRelease: true) == EMergeVersionVerdict.Unknown,
        "协商-未绑定目标发布号与代次：整版补丁包按目标未知暂停");
    Require(Math.Abs(opened.ServerTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) <= 60, "开局响应下发服务器当前 Unix 秒");

    // Headless 从服务器下发的开局存档执行同一预设场景，之后每条确认都和它比较拒绝码、事件和摘要。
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
    using (var compatible = await MergeRpc.Open(gate, version, "", ReleaseB, ""))
        Require(compatible.Status == MergePlayStatus.Success && compatible.Branch == branch &&
            StateMatches(compatible.Snapshot, replay.Initial, 0) && TargetIs(compatible.Target, MergeVersionAction.Continue, version),
            "协商-同 PlayVersion 不同兼容发布号：无断线时继续当前分支，快照不变，处置继续");
    // 错版或协议不合的开局与恢复都不建分支、不写档：之后普通开局仍是原分支、原状态。
    using (var wrongResume = await Open(gate, "merge-old", branch))
        Require(wrongResume.Status == MergePlayStatus.VersionMismatch && string.IsNullOrEmpty(wrongResume.Branch) &&
            wrongResume.Snapshot == null, "协商-错版续接：VersionMismatch，无分支无快照");
    using (await MergeRpc.Open(gate, version, branch, ReleaseA, "", MergeVersionCheck.ProtocolVersion + 1))
    {
    }
    using (var unchanged = await Open(gate, version))
        Require(unchanged.Status == MergePlayStatus.Success && unchanged.Branch == branch &&
            StateMatches(unchanged.Snapshot, replay.Initial, 0), "协商-错版与协议不合的续接没有换分支、没有写档");
    using (var wrongBatch = await Submit(gate, "merge-old", branch, first))
        Require(wrongBatch.Status == MergePlayStatus.VersionMismatch && wrongBatch.Snapshot == null &&
            wrongBatch.Rejections.Count == 0 && wrongBatch.Events.Count == 0 &&
            TargetIs(wrongBatch.Target, MergeVersionAction.UpdateRelogin, version),
            "协商-错版批次：不确认序号、无事件无快照，处置更新重登（序号 1 随后由同版首次确认）");

    using (var gap = await Submit(gate, version, branch, second))
        Require(gap.Status == MergePlayStatus.SequenceGap && gap.ExpectedSequence == 1 &&
            gap.Snapshot == null && gap.Events.Count == 0, "缺号时暂缓执行并返回待补序号");

    // 笔迹放错指令、截断、单条超过 MaxBytes，以及一批两条笔迹（#438，每批至多一条）：Gate 回 UnsupportedCommand，存档不变。
    // Game 的同一准入由 MergeContract 直接核对（Gate 先拒，KCP 到不了 Game）。
    foreach (var (batch, check) in new[]
    {
        (new[] { (MergeCommandType.Sell, ScheduleInk.Flower.Copy()) }, "错误位置"),
        (new[] { (MergeCommandType.RecordSchedulePhoto, new byte[] { 1, 2, 1 }) }, "截断"),
        (new[] { (MergeCommandType.RecordSchedulePhoto, new byte[ScheduleInk.MaxBytes + 1]) }, "单条超过 MaxBytes"),
        (new[] { (MergeCommandType.RecordSchedulePhoto, ScheduleInk.Flower.Copy()), (MergeCommandType.RecordSchedulePhoto, ScheduleInk.Flower.Copy()) },
            "一批两条笔迹")
    })
    {
        var malformed = new List<CSMergeOperation>();
        for (int index = 0; index < batch.Length; index++)
        {
            var (kind, ink) = batch[index];
            var bad = CSMergeOperation.Create();
            bad.Sequence = index + 1;
            bad.LogicalTime = first.LogicalTime;
            bad.Kind = (int)kind;
            bad.Ink = ink;
            malformed.Add(bad);
        }
        using var rejected = await SubmitRaw(gate, version, branch, malformed);
        Require(rejected.Status == MergePlayStatus.UnsupportedCommand && rejected.Snapshot == null &&
            rejected.Rejections.Count == 0 && rejected.Events.Count == 0, $"签名载荷-{check}：Gate 回 UnsupportedCommand，不确认序号");
        using var unchanged = await Open(gate, version);
        Require(unchanged.Status == MergePlayStatus.Success && unchanged.Branch == branch &&
            StateMatches(unchanged.Snapshot, replay.Initial, 0), $"签名载荷-{check}：确认序号仍为 0，存档状态与摘要同开局");
    }

    // 未知的指令类型（99）和多余参数（出售带了第二个参数）都不确认序号、不改存档。
    foreach (var (kind, a, b, check) in new[] { (99, 0, 0, "类型 99"), ((int)MergeCommandType.Sell, 0, 1, "出售多给一个参数") })
    {
        var bad = CSMergeOperation.Create();
        bad.Sequence = 1;
        bad.LogicalTime = first.LogicalTime;
        bad.Kind = kind;
        bad.A = a;
        bad.B = b;
        using var unsupported = await SubmitRaw(gate, version, branch, [bad]);
        Require(unsupported.Status == MergePlayStatus.UnsupportedCommand && unsupported.Snapshot == null &&
            unsupported.Rejections.Count == 0 && unsupported.Events.Count == 0, $"坏指令-{check}：返回 UnsupportedCommand，不确认序号");
        using var unchanged = await Open(gate, version);
        Require(unchanged.Status == MergePlayStatus.Success && unchanged.Branch == branch &&
            StateMatches(unchanged.Snapshot, replay.Initial, 0), $"坏指令-{check}：确认序号仍为 0，存档状态与摘要同开局");
    }

    // 丢弃第一次回包，模拟客户端在处理确认前丢失响应。
    using (await Submit(gate, version, branch, first))
    {
    }
    using (var confirmed = await Submit(gate, version, branch, first))
        Require(ConfirmationMatches(confirmed, replay, 1), "同序号重发取得 Headless 第一条确认，合成与解遮罩事件各一份");

    using (var confirmed = await Submit(gate, version, branch, second))
        Require(ConfirmationMatches(confirmed, replay, 2), "补齐后第二条指令拒绝，状态和零事件与 Headless 一致");

    using (var late = await Submit(gate, version, branch, next with { Sequence = 1 }))
        Require(ConfirmationMatches(late, replay, 1), "迟到重发返回原确认，其他操作参数无法改写该序号");

    using (var batch = await SubmitBatch(gate, version, branch, first, second))
        Require(Confirms(batch, replay.Steps.Take(2).Select(step => (int)step.Rejection),
                replay.Steps[0].Events.Select(FromReplay), replay.Steps[1].State.Digest, 2),
            "重复批次只结算一次：返回每条原确认、同一份事件，状态摘要与首次确认相同");

    using var firstRecovery = await Open(gate, version, branch);
    Require(firstRecovery.Status == MergePlayStatus.Success && firstRecovery.Branch != branch &&
        StateMatches(firstRecovery.Snapshot, replay.Steps[1].State, 2), "恢复换支并下载已确认的完整快照");
    using var secondRecovery = await Open(gate, version, branch);
    Require(secondRecovery.Status == MergePlayStatus.Success && secondRecovery.Branch == firstRecovery.Branch &&
        StateMatches(secondRecovery.Snapshot, replay.Steps[1].State, 2), "丢弃恢复回包后可用同一旧分支重新下载");

    using (var late = await Submit(gate, version, branch, next))
        Require(late.Status == MergePlayStatus.BranchClosed, "旧分支迟到指令无法改写存档");

    var nextCommand = Submit(gate, version, secondRecovery.Branch, next);
    var concurrentRetry = Submit(gate, version, secondRecovery.Branch, next);
    using var nextConfirmation = await nextCommand;
    using var nextRetry = await concurrentRetry;
    foreach (var confirmation in new[] { nextConfirmation, nextRetry })
        Require(ConfirmationMatches(confirmation, replay, 3), "新分支从序号 3 继续，并发重发得到与 Headless 一致的同一份确认");

    var reconnected = await Session.Connect(args[1], NetworkProtocolType.KCP);
    await LoginGate(reconnected, account);
    using (var stolenBranch = await Submit(reconnected, version, secondRecovery.Branch, next with { Sequence = 4 }))
        Require(stolenBranch.Status == MergePlayStatus.BranchClosed, "新认证会话无法沿用原会话的分支");
    using var resumed = await Open(reconnected, version, branch);
    Require(resumed.Status == MergePlayStatus.Success && resumed.Branch != secondRecovery.Branch &&
        StateMatches(resumed.Snapshot, replay.Steps[2].State, 3), "重连后仍可重试快照下载并取得已存进度");

    // 逻辑时间超前：晚于服务器收到时间加容差。照常确认序号，状态不变，客户端据此走快照恢复。
    var ahead = next with { Sequence = 4, LogicalTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600 };
    using (var rejected = await Submit(reconnected, version, resumed.Branch, ahead))
        Require(Confirms(rejected, [(int)MergeRejection.LogicalTimeAhead], [], DigestOf(Convert.FromBase64String(replay.Steps[2].State.Saved), 4), 4),
            "逻辑时间超前的指令被拒绝并确认序号，状态不变");

    // 逻辑时间倒退：早于上一条已生效指令，由共享规则拒绝，结果与 Headless 第 4 步一致。
    using (var rejected = await Submit(reconnected, version, resumed.Branch, regressed with { Sequence = 5 }))
        Require(replay.Steps[3].Rejection == MergeRejection.LogicalTimeRegressed &&
            ConfirmationMatches(rejected, replay, 5, 3), "逻辑时间倒退的指令被拒绝并确认序号，状态和摘要与 Headless 一致");

    using var corrected = await Open(reconnected, version, resumed.Branch);
    Require(corrected.Status == MergePlayStatus.Success && corrected.Branch != resumed.Branch &&
        StateMatches(corrected.Snapshot, replay.Steps[3].State, 5) &&
        Convert.ToBase64String(corrected.Snapshot.State) == replay.Steps[2].State.Saved,
        "时间被拒后按快照恢复：换支并下发未受影响的权威状态");

    // 生产指令：合成出发射器、点击发射器，以及跳过充能、收取、释放、戳破、领取各一条，
    // 再用 GM 指令摆出自动发射器走自动补位（成功一条、无可补位一条），
    // 用 GM 指令生成气泡和临时奖励仓棋子走通戳破、释放、收取、领取，
    // 然后是出售 → 撤销 → 入包 → 出包 → 扩容和删除 → 撤销，
    // 最后交付第 1 天的全部订单并领取日奖励换天，逐条与 Headless 比较。
    var production = replay.Input.Operations.Skip(4).ToArray();
    var produced = replay.Steps.Skip(4).SelectMany(step => step.Events).Select(item => item.Kind).ToHashSet();
    Require(production.Select(item => item.Kind).Distinct().Count() == 22 &&
        produced.IsSupersetOf([MergeEventKind.PieceSpawned, MergeEventKind.BubbleReleased,
            MergeEventKind.BubblePopped, MergeEventKind.PieceCollected, MergeEventKind.RewardStored, MergeEventKind.RewardClaimed,
            MergeEventKind.PieceDisposed, MergeEventKind.PieceRestored, MergeEventKind.PieceStored,
            MergeEventKind.PieceTaken, MergeEventKind.BagExpanded, MergeEventKind.PieceDelivered,
            MergeEventKind.OrderDelivered, MergeEventKind.SchedulePhotoRecorded, MergeEventKind.DayRewardReady, MergeEventKind.DayAdvanced,
            MergeEventKind.ToolUsed, MergeEventKind.ToolProduced, MergeEventKind.ToolMerged]),
        "预设场景含 22 种指令，包括日程拍照、发射器产出、气泡释放与戳破、资源棋子收取、临时奖励仓领取，" +
        "买体力、使用造型机和磁铁、出售、删除、撤销、入包、出包、扩容、交付订单、领取日奖励都成功");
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
        using var confirmed = await Submit(reconnected, version, corrected.Branch, online[index]);
        Require(ConfirmationMatches(confirmed, replay, (int)online[index].Sequence, index + 4),
            $"{online[index].Kind}（序号 {online[index].Sequence}）的拒绝原因、事件、状态和摘要与 Headless 一致");
    }

    // 断网积压补发：重连后先握手换支，再把积压的指令按原序号和原逻辑时间一批补发。
    // 服务器逐条结算后的拒绝原因、事件和最终状态与客户端本地预测一致，客户端不需要快照恢复。
    var backlog = production[^backlogSize..];
    var predicted = replay.Steps[^backlogSize..];
    // 重连时报告另一个兼容发布号（同 PlayVersion）：照常换支续玩，积压只结算一次。
    using var afterOffline = await MergeRpc.Open(reconnected, version, corrected.Branch, ReleaseB, "");
    Require(afterOffline.Status == MergePlayStatus.Success && afterOffline.Branch != corrected.Branch &&
        TargetIs(afterOffline.Target, MergeVersionAction.Continue, version) &&
        StateMatches(afterOffline.Snapshot, replay.Steps[^(backlogSize + 1)].State, online[^1].Sequence),
        "断网重连（兼容发布号 B）后握手换支，处置继续，快照停在断网前最后一条确认");
    using (var resent = await SubmitBatch(reconnected, version, afterOffline.Branch, backlog))
        Require(predicted.Any(step => step.Rejection == MergeRejection.None) &&
            predicted.Any(step => step.Rejection != MergeRejection.None) &&
            Confirms(resent, predicted.Select(step => (int)step.Rejection), predicted.SelectMany(step => step.Events).Select(FromReplay),
                replay.Steps[^1].State.Digest, backlog[^1].Sequence),
            $"断网积压 {backlogSize} 条一批补发：每条的拒绝原因、全部事件和最终状态摘要与客户端本地预测（Headless）一致");

    // 确认丢失后整批重发：交付和领取日奖励不会再结算一次，订单奖励、日奖励和经营日都停在首次确认的结果。
    Require(backlog.Count(item => item.Kind == MergeCommandType.DeliverOrder) >= 2 &&
        backlog.Count(item => item.Kind == MergeCommandType.RecordSchedulePhoto) == 1 &&
        backlog.Count(item => item.Kind == MergeCommandType.ClaimDayReward) == 2 &&
        predicted.Count(step => step.Events.Any(item => item.Kind == MergeEventKind.DayAdvanced)) == 1,
        "积压批次含交付订单和领取日奖励，其中换天恰好一次");
    using (var repeated = await SubmitBatch(reconnected, version, afterOffline.Branch, backlog))
        Require(Confirms(repeated, predicted.Select(step => (int)step.Rejection), predicted.SelectMany(step => step.Events).Select(FromReplay),
                replay.Steps[^1].State.Digest, backlog[^1].Sequence),
            "交付与领取的重复批次只结算一次：返回每条原确认、同一份事件，状态摘要与首次确认相同");

    await ProductionOnlyThreeDays();
    await HandwrittenSignature();
    await ButterflyTool();
    foreach (var (suffix, scene, check) in new (string, string, Func<Session, long, string, MergeRules, FTask>)[]
    {
        ("_r", "窗口重发", SaveCheck.Resend),
        ("_i", "批次中断", SaveCheck.Interrupted),
        ("_f", "写档失败", SaveCheck.WriteRejected),
        ("_u", "已写入但报错", SaveCheck.WriteUnsure)
    })
    {
        var (saveGate, saveRole) = await NewAccount(suffix, scene);
        await check(saveGate, saveRole, version, rules);
    }
});

// 另注册一个账号并进入 Gate，返回 Gate 会话和角色 ID。认证服务登录后会断开会话，所以另连一次。
async FTask<(Session Gate, long Role)> NewAccount(string suffix, string scene)
{
    var authentication = await Session.Connect(args[0], NetworkProtocolType.KCP);
    using (var registered = await authentication.Call(Register(userName + suffix, password)))
        Require(registered is A2C_RegisterResponse { ErrorCode: 0 }, $"{scene}-另注册新账号");
    using var loginResponse = await authentication.Call(Login(userName + suffix, password));
    Require(loginResponse is A2C_LoginResponse { ErrorCode: 0, ServerInfoList.Count: > 0 }, $"{scene}-新账号认证");
    var gate = await Session.Connect(args[1], NetworkProtocolType.KCP);
    return (gate, await LoginGate(gate, (A2C_LoginResponse)loginResponse!));
}

// 有效手写签名（#438）：另注册账号，客户端确认账本按纯生产选步走到签名日，签名换成满额手写笔迹（MaxBytes 字节）。
// 账本逐批经 Gate→Game 提交，每批拒绝码与摘要和本地重放一致才确认；重开后照片的笔迹字节不变。
// 记录签名那次写档的存档字节数，以及领取后回执窗口全是签名后状态时的字节数（存档在 MongoDB 的 BSON 大小）。
async FTask HandwrittenSignature()
{
    var (gate, role) = await NewAccount("_s", "手写签名");
    using var opened = await Open(gate, version);
    Require(opened.Status == MergePlayStatus.Success && opened.Snapshot is { ConfirmedSequence: 0 } && rules.PlayVersion == version,
        "手写签名-新账号开局，本地规则与服务器同版");
    var ledger = new MergeConfirmationLedger(allowGm: false);
    ledger.Adopt(MergeGame.Restore(rules, opened.Snapshot.State), 0, opened.Snapshot.Digest);
    long now = opened.ServerTime;
    var hand = FullInk();
    Require(hand.Copy().Length == ScheduleInk.MaxBytes, $"手写签名-笔迹 {ScheduleInk.MaxStrokes} 笔、{ScheduleInk.MaxPoints} 点，正好 MaxBytes");
    int signDay = 0;
    while (signDay == 0)
    {
        var command = ProductionStepPicker.Next(rules, ledger.Project(now))
            ?? throw new InvalidOperationException($"手写签名-固定时间选步在第 {ledger.State.Day} 天没有可做的事");
        if (command.Kind == MergeCommandType.RecordSchedulePhoto && command.Ink != null)
        {
            signDay = command.A;
            command = MergeCommand.RecordSchedulePhoto(command.A, command.B, hand);
        }
        if (!ledger.Submit(command, now).Accepted)
            throw new InvalidOperationException($"手写签名-本地拒绝 {command.Kind}");
    }

    long commands = ledger.PendingCount;
    int batches = 0;
    var sent = new List<MergePendingCommand>();
    while (ledger.PendingCount > 0)
    {
        var batch = ledger.TakeBatch();
        sent.AddRange(batch);
        batches++;
        using var confirmed = await SubmitPending(gate, opened.Branch, batch);
        if (!(confirmed.Status == MergePlayStatus.Success && confirmed.Rejections.Count == batch.Length &&
              confirmed.Snapshot?.ConfirmedSequence == batch[^1].Sequence &&
              ledger.Confirm(confirmed.Rejections, confirmed.Snapshot.Digest)))
            Require(false, $"手写签名-第 {batches} 批（序号 {batch[0].Sequence}–{batch[^1].Sequence}）拒绝码与摘要和本地账本重放一致");
    }
    Require(ledger.ConfirmedSequence == commands,
        $"手写签名-{commands} 条指令分 {batches} 批经 Gate→Game 确认，最后一条是第 {signDay} 天的满额手写签名，每批回执与本地账本一致");
    int signedBytes = await SaveCheck.SaveBytes(role);

    // 单步确认回包的大小（#531）：最后两条恰好是签名前一条和满额签名那条，各自单独重发取回原确认。
    foreach (var (command, moment) in new[] { (sent[^2], "签名前"), (sent[^1], "满额签名后") })
    {
        using var single = await SubmitPending(gate, opened.Branch, [command]);
        int replyBytes = MergeContractFixture.Encode(single).Length;
        Require(single.Status == MergePlayStatus.Success && single.Sequence == command.Sequence &&
            single.Rejections.SequenceEqual([(int)MergeRejection.None]) &&
            single.Snapshot is { State: null or { Length: 0 }, Digest.Length: > 0 } && replyBytes <= 1024,
            $"手写签名-{moment}单步确认回包字节 {replyBytes}，不超过 1024，不带状态字节（{command.Command.Kind}，事件 {single.Events.Count} 条）");
    }

    using var reopened = await Open(gate, version);
    var photo = MergeGame.Restore(rules, reopened.Snapshot.State).State.Photos.Single(item => item.Day == signDay);
    Require(reopened.Status == MergePlayStatus.Success && reopened.Snapshot.ConfirmedSequence == commands &&
        photo.Ink != null && photo.Ink.Copy().AsSpan().SequenceEqual(hand.Copy()),
        "手写签名-重开后从存档恢复，照片的笔迹字节与提交时相同");

    // 领取并换天，再用被拒的领取填满回执窗口：每条回执都在满额签名之后。
    var local = MergeGame.Restore(rules, reopened.Snapshot.State);
    var fill = Enumerable.Range(1, MergeGame.MaxCommandsPerBatch)
        .Select(offset => new MergePendingCommand(commands + offset, now, MergeCommand.ClaimDayReward())).ToArray();
    var expected = fill.Select(item => (int)local.Submit(item.Command, item.Sequence, item.Time).Rejection).ToArray();
    using (var filled = await SubmitPending(gate, reopened.Branch, fill))
        Require(filled.Status == MergePlayStatus.Success && filled.Rejections.SequenceEqual(expected) &&
            expected[0] == (int)MergeRejection.None && filled.Snapshot?.Digest == local.ComputeStateDigest(fill[^1].Sequence),
            $"手写签名-领取换天后 {fill.Length - 1} 条领取被拒，回执窗口 {MergeGame.MaxCommandsPerBatch} 条都在签名之后，摘要与本地一致");
    int windowBytes = await SaveCheck.SaveBytes(role);
    Console.WriteLine($"写档字节：签名那次 {signedBytes}，回执窗口全在签名后 {windowBytes}，" +
        $"玩法状态 {reopened.Snapshot.State.Length}，笔迹 {ScheduleInk.MaxBytes}");
    // 64 KB 是 #528 V2 的验收阈值。
    Require(windowBytes <= 64 * 1024, "手写签名-回执窗口全在满额签名后时，单次写档不超过 64 KB");
    await SaveCheck.MeasureBatches(gate, role, version, reopened.Branch, fill[^1].Sequence, now);
}

// 蝴蝶发夹（spec #607）：另注册账号，合成腾出空格后用 GM 摆局，在两张在场订单上依次用单蝶、双蝶、蝶加磁铁、蝶加造型机，四种拒绝原因各一次。
// 订单、材料和格子都在运行时按规则配置挑选，正常调订单不影响。
// 每条指令的拒绝原因、事件和状态摘要都与本地重放一致；使用发夹的几条另按订单和摆放的格子写出预期事件。
async FTask ButterflyTool()
{
    var (gate, _) = await NewAccount("_b", "蝴蝶");
    using var opened = await Open(gate, version);
    Require(opened.Status == MergePlayStatus.Success && opened.Snapshot is { ConfirmedSequence: 0 }, "蝴蝶-新账号开局");
    var game = MergeGame.Restore(rules, opened.Snapshot.State);
    long sequence = 0;
    async FTask Play(MergeCommand command, MergeRejection rejection = MergeRejection.None, MergeEvent[]? expected = null)
    {
        var outcome = game.Submit(command, ++sequence, opened.ServerTime, allowGm: true);
        using var confirmed = await Submit(gate, version, opened.Branch, ToOperation(sequence, opened.ServerTime, command));
        if (outcome.Rejection != rejection || expected != null && !outcome.Events.SequenceEqual(expected) ||
            !Confirms(confirmed, [(int)rejection], outcome.Events, game.ComputeStateDigest(sequence), sequence))
            Require(false, $"蝴蝶-第 {sequence} 条 {command.Kind} {command.A} {command.B} {command.C} 预期 {rejection}，" +
                $"本地 {outcome.Rejection}、事件 {string.Join(" ", outcome.Events.Select(item => $"{item.Kind}({item.Source},{item.Target},{item.Piece},{item.Value})"))}，" +
                "服务器的拒绝原因、事件和摘要须与本地一致");
    }

    while (ProductionStepPicker.FirstMerge(rules, game.State, mergeOnlyTarget: true) is var (source, into))
        await Play(MergeCommand.Drag(source, into));
    // 清掉能处置的产品，再合开半遮罩、处置合成结果，腾出 8 格：此后盘上能当材料的只有下面用 GM 放的。
    await ClearProducts();
    while (Empty().Length < 8)
    {
        int free = Empty().DefaultIfEmpty(-1).First();
        int masked = Enumerable.Range(0, game.State.Cells.Count).FirstOrDefault(cell => game.State.States[cell] == CellState.HalfMask &&
            rules.Pieces[game.State.Cells[cell]] is { Kind: PieceKind.Product, MergeResultId: > 0 } piece &&
            rules.Pieces[piece.MergeResultId] is { Disposal: not PieceDisposal.None, AfterMergeDrops.Count: 0 }, -1);
        if (free < 0 || masked < 0)
            throw new InvalidOperationException($"蝴蝶-只腾出 {Empty().Length} 格，没有能合开的半遮罩，摆不出局面");
        await Play(MergeCommand.GmPutPiece(free, game.State.Cells[masked], 0));
        await Play(MergeCommand.Drag(free, masked));
        await ClearProducts();
    }

    // 从在场订单里取两张，各留一件缺着，其余需求补进背包。两件都只有一张订单要；One 所在的订单需求等级高，先补。
    // 材料取跨级上限内、订单都不要的棋子；Two 的材料不能让 One 先用掉（One 取上限内最低的一级）。
    var tools = rules.Tools;
    var orderIds = rules.Days[game.State.Day - 1].OrderIds;
    var needs = MergeOrders.Active(rules, game.State).Select(index => orderIds[index])
        .OrderByDescending(id => MergeOrders.Needs(rules, game.State, id).Max(need => LevelOf(need.PieceId)))
        .SelectMany((id, rank) => MergeOrders.Needs(rules, game.State, id)
            .SelectMany(need => Enumerable.Repeat((Id: id, Rank: rank, Need: need.PieceId), need.Count))).ToArray();
    var wanted = needs.Where(item => rules.Pieces[item.Need].Kind == PieceKind.Product && needs.Count(other => other.Need == item.Need) == 1).ToArray();
    // 蝶加磁铁补的那件（Merged）要有低三级的同款，蝶加造型机补的那件（Blown）要有同级、别的链的棋子可卷。
    var picks = (from one in wanted
                 from two in wanted
                 where one.Rank < two.Rank
                 from first in Materials(one.Need)
                 from second in Materials(two.Need)
                 where !Materials(one.Need).Contains(second) || LevelOf(second) > LevelOf(first)
                 from merged in new[] { one, two }
                 where LowThree(merged.Need) != 0
                 from blown in new[] { one, two }
                 where Fuel(blown.Need) != 0
                 select (One: one, Two: two, First: first, Second: second, Merged: merged, Blown: blown)).Take(1).ToArray();
    if (picks.Length == 0)
        throw new InvalidOperationException($"蝴蝶-第 {game.State.Day} 天在场订单的需求 {string.Join(" ", needs)} 摆不出四种效果");
    var pick = picks[0];
    foreach (var item in needs.Where(item => item != pick.One && item != pick.Two))
    {
        int cell = Empty()[0];
        await Play(MergeCommand.GmPutPiece(cell, item.Need, 0));
        await Play(MergeCommand.StoreToBag(cell));
    }
    Require(MergeOrders.Reserve(rules, game.State).Missing.Select(item => (item.OrderId, item.PieceId)).ToHashSet()
        .SetEquals([(pick.One.Id, pick.One.Need), (pick.Two.Id, pick.Two.Need)]), "蝴蝶-两张在场订单各缺一件，其余在场订单备齐");

    int butterfly = tools.Butterfly.PieceId;
    // 单蝶：补需求等级高的那张。先指定一个空格，被拒绝。
    var cells = Empty();
    var (tool, other, left, right) = (cells[0], cells[1], cells[2], cells[3]);
    await Play(MergeCommand.GmPutPiece(tool, butterfly, 0));
    await Play(MergeCommand.GmPutPiece(left, pick.First, 0));
    await Play(MergeCommand.UseButterfly(tool, right), MergeRejection.ToolNoMaterial, []);
    await Play(MergeCommand.UseButterfly(tool, tool), MergeRejection.None,
    [
        new(MergeEventKind.ToolUsed, tool, tool, butterfly, (int)MergeToolEffect.Butterfly),
        new(MergeEventKind.ButterflyFilled, left, left, pick.One.Need, pick.One.Id)
    ]);
    // 双蝶：处置补上的那件，两张又各缺一件。
    await Discard(left);
    await Play(MergeCommand.GmPutPiece(tool, butterfly, 0));
    await Play(MergeCommand.GmPutPiece(other, butterfly, 0));
    await Play(MergeCommand.GmPutPiece(left, pick.First, 0));
    await Play(MergeCommand.GmPutPiece(right, pick.Second, 0));
    await Play(MergeCommand.UseButterfly(tool, other), MergeRejection.None,
    [
        new(MergeEventKind.ToolUsed, tool, other, butterfly, (int)MergeToolEffect.TwinButterfly),
        new(MergeEventKind.SecondToolUsed, other, other, butterfly, 0),
        new(MergeEventKind.ButterflyFilled, left, left, pick.One.Need, pick.One.Id),
        new(MergeEventKind.ButterflyFilled, right, right, pick.Two.Need, pick.Two.Id)
    ]);
    await Play(MergeCommand.GmPutPiece(tool, butterfly, 0));
    await Play(MergeCommand.UseButterfly(tool, tool), MergeRejection.ToolNoMissing, []);

    // 蝶加磁铁：低三级的同款只有三件时拒绝；放上第四件，都合进离磁铁最近的一格，同距按列、再按行。
    var (magnet, styler, width) = (tools.MagnetPieceId, tools.StylerPieceId, game.State.Width);
    await Discard(Holding(pick.Merged.Need));
    await Play(MergeCommand.GmPutPiece(other, magnet, 0));
    int low = LowThree(pick.Merged.Need), middle = rules.Pieces[low].MergeResultId;
    int[] four = [.. Empty().Take(4)
        .OrderBy(cell => Math.Abs(cell % width - other % width) + Math.Abs(cell / width - other / width))
        .ThenBy(cell => cell % width).ThenBy(cell => cell)];
    foreach (int cell in four[..3])
        await Play(MergeCommand.GmPutPiece(cell, low, 0));
    await Play(MergeCommand.UseButterfly(tool, other), MergeRejection.ToolNoMergeMaterial, []);
    await Play(MergeCommand.GmPutPiece(four[3], low, 0));
    await Play(MergeCommand.UseButterfly(tool, other), MergeRejection.None,
    [
        new(MergeEventKind.ToolUsed, tool, other, butterfly, (int)MergeToolEffect.ButterflyMagnet),
        new(MergeEventKind.SecondToolUsed, other, other, magnet, 0),
        new(MergeEventKind.ToolMerged, four[3], four[0], middle, 1),
        new(MergeEventKind.ToolMerged, four[2], four[1], middle, 1),
        new(MergeEventKind.ToolMerged, four[1], four[0], rules.Pieces[middle].MergeResultId, 2),
        new(MergeEventKind.ButterflyFilled, four[0], four[0], pick.Merged.Need, pick.Merged.Id)
    ]);

    // 蝶加造型机：没有能卷入的棋子时拒绝；在造型机的范围里放上一件，扣掉它正好够补，落在它的格子上。
    // 造型机放在能容下整个范围的格子上，选中的区域就以它为中心。
    await Discard(Holding(pick.Blown.Need));
    int radius = tools.WindRadius;
    var (center, fuel) = (from at in Empty()
                          where at % width >= radius && at % width < width - radius && at / width >= radius && at / width < game.State.Height - radius
                          from near in Empty()
                          where near != at && Math.Abs(near % width - at % width) <= radius && Math.Abs(near / width - at / width) <= radius
                          select (at, near)).First();
    tool = Empty().First(cell => cell != center && cell != fuel);
    await Play(MergeCommand.GmPutPiece(tool, butterfly, 0));
    await Play(MergeCommand.GmPutPiece(center, styler, 0));
    await Play(MergeCommand.UseButterfly(tool, center), MergeRejection.ToolNoWindArea, []);
    await Play(MergeCommand.GmPutPiece(fuel, Fuel(pick.Blown.Need), 0));
    await Play(MergeCommand.UseButterfly(tool, center), MergeRejection.None,
    [
        new(MergeEventKind.ToolUsed, tool, center, butterfly, (int)MergeToolEffect.ButterflyWind),
        new(MergeEventKind.SecondToolUsed, center, center, styler, 0),
        new(MergeEventKind.PieceSwept, fuel, fuel, Fuel(pick.Blown.Need), 1),
        new(MergeEventKind.ButterflyFilled, center, fuel, pick.Blown.Need, pick.Blown.Id)
    ]);
    using var reopened = await Open(gate, version);
    Require(reopened.Status == MergePlayStatus.Success && reopened.Snapshot.ConfirmedSequence == sequence &&
        reopened.Snapshot.State.AsSpan().SequenceEqual(game.SaveState()) && reopened.Snapshot.Digest == game.ComputeStateDigest(sequence),
        $"蝴蝶-GM 摆局后单蝶、双蝶、蝶加磁铁、蝶加造型机各成功一次，四种原因各拒绝一次，{sequence} 条指令的事件和状态摘要与本地一致，重开后状态相同");

    int LevelOf(int piece) => rules.Pieces[piece].Level;
    int[] Empty() => Enumerable.Range(0, game.State.Cells.Count).Where(cell => game.State.States[cell] == CellState.Empty).ToArray();
    int Holding(int piece) => Enumerable.Range(0, game.State.Cells.Count)
        .Single(cell => game.State.States[cell] == CellState.Normal && game.State.Cells[cell] == piece);
    bool Spare(int piece) => piece != 0 && needs.All(item => item.Need != piece);
    int LowThree(int need) => rules.LowerLevelOf(rules.LowerLevelOf(rules.LowerLevelOf(need))) is var piece && Spare(piece) ? piece : 0;
    int Fuel(int need) => LevelOf(need) > tools.SweepMaxLevel ? 0 : rules.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product &&
        piece.Level == LevelOf(need) && piece.ChainId != rules.Pieces[need].ChainId && Spare(piece.Id)).Select(piece => piece.Id).DefaultIfEmpty(0).Min();
    int[] Materials(int need)
    {
        var found = new List<int>();
        int gap = tools.Butterfly.LevelGaps.First(item => LevelOf(need) >= item.MinLevel).MaxGap;
        for (int piece = rules.LowerLevelOf(need); piece != 0 && gap > 0; piece = rules.LowerLevelOf(piece), gap--)
            found.Add(piece);
        return found.Where(Spare).ToArray();
    }
    FTask Discard(int cell) => Play(rules.Pieces[game.State.Cells[cell]].Disposal == PieceDisposal.Sell ? MergeCommand.Sell(cell) : MergeCommand.Delete(cell));
    async FTask ClearProducts()
    {
        foreach (int cell in Enumerable.Range(0, game.State.Cells.Count).Where(cell => game.State.States[cell] == CellState.Normal &&
            rules.Pieces[game.State.Cells[cell]] is { Kind: PieceKind.Product, Disposal: not PieceDisposal.None }).ToArray())
            await Discard(cell);
    }
}

// 满额手写笔迹：MaxStrokes 笔、共 MaxPoints 点，相邻点不重复、坐标不越界。
static ScheduleInk FullInk()
{
    int points = ScheduleInk.MaxPoints / ScheduleInk.MaxStrokes;
    var strokes = Enumerable.Range(0, ScheduleInk.MaxStrokes).Select(index =>
    {
        var stroke = new ScheduleInk.Stroke(index % 2);
        for (int point = 0; point < points; point++)
            stroke.Points.Add(new ScheduleInk.Point(point * ScheduleInk.Width / points, index * ScheduleInk.Height / ScheduleInk.MaxStrokes));
        return stroke;
    }).ToArray();
    return ScheduleInk.Create(strokes);
}

// 按确认账本取出的批次提交，与客户端会话同一份编码。
FTask<G2C_MergeCommandResponse> SubmitPending(Session gate, string branch, MergePendingCommand[] batch)
    => SubmitBatch(gate, version, branch, batch.Select(item => ToOperation(item.Sequence, item.Time, item.Command)).ToArray());

// 纯生产 3 个经营日：另注册一个新账号（现有账号由演练与重启阶段占用），把它的开局存档交给 Headless 跑固定时间脚本试玩，
// 不用 GM，只靠发射器产出、合成、交付和换天。全部指令取开局逻辑时间：服务器拒绝晚于“收到时间 + 容差”的逻辑时间，
// 原脚本每步推进 1 秒，3 天的指令会超出容差。逐条提交，每条的拒绝原因、事件和状态摘要都与 Headless 一致。
// 到第 4 天后脚本再接商城结算、买货架棋子与领取应援礼盒，同样逐条比较；领取礼盒另外重发两次。
async FTask ProductionOnlyThreeDays()
{
    var (gate, _) = await NewAccount("_p", "纯生产");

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
        using var confirmed = await Submit(gate, version, opened.Branch, operation);
        if (!Confirms(confirmed, [(int)step.Rejection], step.Events.Select(FromReplay), step.Digest, operation.Sequence))
            Require(false, $"纯生产-第 {i + 1} 条 {operation.Kind}（序号 {operation.Sequence}）的拒绝原因、事件、状态摘要与 Headless 一致");
        events.AddRange(confirmed.Events.Select(FromWire));
    }

    var claims = play.Operations.Where(item => item.Kind == MergeCommandType.ClaimDayReward).ToArray();
    var advanced = events.Where(item => item.Kind == MergeEventKind.DayAdvanced).ToArray();
    Require(play.Steps.All(step => step.Rejection == MergeRejection.None),
        $"纯生产-{play.Operations.Length} 条指令逐条确认，拒绝原因、事件、状态摘要都与 Headless 一致，没有拒绝");
    Require(claims.Length == 3 && advanced.Length == 3 && advanced[^1].Day == 4,
        "纯生产-服务器确认 3 次领取日奖励并换天，经营日到 4");

    // 最后一条是领取应援礼盒：同一序号并发重发两次，返回原确认、同一份发放事件，存档里只发了一次。
    var box = play.Operations[^1];
    var opening = play.Steps[^1];
    var gifts = opening.Events.Where(item => item.Kind == MergeEventKind.AssistGiftGiven).ToArray();
    Require(box.Kind == MergeCommandType.ClaimAssistBox && opening.Events[0].Kind == MergeEventKind.AssistBoxOpened &&
        gifts.Length == opening.Events.Length - 1 && gifts.Length > 0 &&
        events.Any(item => item.Kind == MergeEventKind.AssistStarAdded),
        $"纯生产-交单攒星后领取应援礼盒，发放 {gifts.Length} 件，服务端确认与 Headless 一致");
    var resending = Submit(gate, version, opened.Branch, box);
    var resendingAgain = Submit(gate, version, opened.Branch, box);
    using (var first = await resending)
    using (var second = await resendingAgain)
    using (var claimed = await Open(gate, version))
    {
        var state = MergeGame.Restore(rules, claimed.Snapshot.State).State;
        Require(new[] { first, second }.All(item => Confirms(item, [(int)opening.Rejection], opening.Events.Select(FromReplay),
                opening.Digest, box.Sequence)) &&
            claimed.Snapshot.ConfirmedSequence == box.Sequence && claimed.Snapshot.Digest == opening.Digest &&
            state.AssistBoxes == 1 && state.AssistBoxesToday == 1 && state.AssistStars == 0,
            "纯生产-重发同一条领取应援礼盒两次，都返回原确认，存档只领了一盒、星数清零");
    }

    var signed = play.Operations.Single(item => item.Kind == MergeCommandType.RecordSchedulePhoto && item.Ink != null);
    // 签名日的领取：签名拍照之后的第一条领取日奖励。
    var paid = play.Operations.Skip(Array.IndexOf(play.Operations, signed)).First(item => item.Kind == MergeCommandType.ClaimDayReward);
    using (var before = await Open(gate, version))
    using (var repeated = await SubmitBatch(gate, version, before.Branch,
        signed with { Sequence = before.Snapshot.ConfirmedSequence + 1 },
        paid with { Sequence = before.Snapshot.ConfirmedSequence + 2 }))
        Require(Confirms(repeated, [(int)MergeRejection.ScheduleNotReady, (int)MergeRejection.DayRewardNotReady], [],
            DigestOf(before.Snapshot.State, before.Snapshot.ConfirmedSequence + 2), before.Snapshot.ConfirmedSequence + 2), "签名载荷-跨天新序号重拍和重领均拒绝，照片奖励不变");

    // 第 4 天货架解锁：Headless 在 3 天之后接了商城结算和买货架棋子，上面逐条比较已覆盖它们的拒绝原因、事件和摘要。
    var settle = play.Steps[^3].Events.Select(FromReplay).ToArray();
    var bought = play.Steps[^2].Events.Select(FromReplay).ToArray();
    Require(play.Operations[^3].Kind == MergeCommandType.SettleShop && play.Operations[^2].Kind == MergeCommandType.BuyShelfPiece &&
        settle.Any(item => item.Kind == MergeEventKind.ShelfRefreshed && !item.PaidRefresh && item.ShelfRevision == 1) &&
        bought.Any(item => item.Kind == MergeEventKind.ResourceChanged && item.ResourceType == RewardType.Diamond && item.Amount < 0) &&
        bought.Any(item => item.Kind == MergeEventKind.RewardStored),
        "纯生产-第 4 天接商城结算（生成第 1 版货架）与买货架棋子（扣钻、棋子入临时奖励仓），服务端确认与 Headless 一致");
    await UpgradeParty(gate);
}

// 升级派对（#596）：接着纯生产打到的第 4 天，用 GM 指令摆两件在场订单不要的 1 级产品和一对比待触发等级低一级的产品，拖动合成一次。
// 待触发等级取触发等级起、这局还没触发过的最低一级，纯生产途中触发过也不影响；正式开放日调到更晚时打印 SKIP，规则仍由 Headless 的受控用例验。
// 预期由共享规则在本地重放；摆的两件都不在订单里，所以一定升级，件数至少为 2。
async FTask UpgradeParty(Session gate)
{
    using var opened = await Open(gate, version);
    Require(opened.Status == MergePlayStatus.Success, "升级派对-续接纯生产的棋盘");
    var game = MergeGame.Restore(rules, opened.Snapshot.State);
    var settings = rules.Settings;
    if (game.State.Day < settings.PartyUnlockDay)
    {
        Console.WriteLine($"SKIP 升级派对-纯生产只打到第 {game.State.Day} 天，正式开放日是第 {settings.PartyUnlockDay} 天");
        return;
    }
    int[] triggered = game.State.PartyLevels.ToArray();
    int level = Enumerable.Range(settings.PartyTriggerLevel, triggered.Length + 1).First(item => !triggered.Contains(item));

    var orderIds = rules.Days[game.State.Day - 1].OrderIds;
    var needed = MergeOrders.Active(rules, game.State)
        .SelectMany(index => MergeOrders.Needs(rules, game.State, orderIds[index])).Select(need => need.PieceId).ToHashSet();
    var products = rules.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0 &&
        !needed.Contains(piece.Id)).OrderBy(piece => piece.Id).ToArray();
    int low = products.First(piece => piece.Level == 1).Id;
    int source = products.First(piece => piece.Level == level - 1).Id;
    int[] cells = Enumerable.Range(0, game.State.Cells.Count).Where(cell => game.State.States[cell] == CellState.Empty).Take(4).ToArray();
    Require(cells.Length == 4, "升级派对-棋盘有 4 个空格摆棋子");

    long sequence = opened.Snapshot.ConfirmedSequence;
    var events = Array.Empty<MergeEvent>();
    foreach (var command in new[]
             {
                 MergeCommand.GmPutPiece(cells[0], low, 0), MergeCommand.GmPutPiece(cells[1], low, 0),
                 MergeCommand.GmPutPiece(cells[2], source, 0), MergeCommand.GmPutPiece(cells[3], source, 0),
                 MergeCommand.Drag(cells[2], cells[3])
             })
    {
        var outcome = game.Submit(command, ++sequence, opened.ServerTime, allowGm: true);
        using var confirmed = await Submit(gate, version, opened.Branch, ToOperation(sequence, opened.ServerTime, command));
        Require(outcome.Accepted && Confirms(confirmed, [0], outcome.Events, game.ComputeStateDigest(sequence), sequence),
            $"升级派对-{command.Kind}（序号 {sequence}）的事件与状态摘要和本地共享规则一致");
        events = confirmed.Events.Select(FromWire).ToArray();
    }

    var party = events.Single(item => item.Kind == MergeEventKind.PartyStarted);
    var upgrades = events.Where(item => item.Kind == MergeEventKind.PartyPieceUpgraded).ToArray();
    Require(party.Source == cells[3] && party.Piece == rules.Pieces[source].MergeResultId && party.UpgradeCount == upgrades.Length &&
        cells.Take(2).All(cell => upgrades.Any(item => item.Target == cell && item.UpgradedFrom == low &&
            rules.Pieces[item.Piece].Level == settings.PartyTargetLevel)),
        $"升级派对-服务器确认派对事件：格 {party.Source} 合出 {party.Piece}，升级 {party.UpgradeCount} 件，含摆上的两件 {low}");
    using var reopened = await Open(gate, version, opened.Branch);
    Require(reopened.Snapshot.State.AsSpan().SequenceEqual(game.SaveState()) &&
        game.State.PartyLevels.SequenceEqual([.. triggered, level]),
        $"升级派对-续接快照与本地逐字节相同，这次触发的等级为 {level}");
}

// 重启阶段以 Release 启动，非开发模式不接受 GM 指令，三种 GM 指令各一条。前两条的参数在开发模式下都能生效，
// 被拒绝只因运行模式：照常确认序号，没有事件，状态不变。返回确认后的序号。
async FTask<long> GmRejected(Session gate, G2C_OpenMergeResponse reloaded, Replay saved, long last)
{
    var end = saved.Steps[^1].State;
    int piece = end.RewardDepot[0];
    using var rejected = await SubmitBatch(gate, version, reloaded.Branch,
        new Operation(last + 1, end.LogicalTime, MergeCommandType.GmPutPiece, MergeCommand.FirstEmptyCell, piece),
        new Operation(last + 2, end.LogicalTime, MergeCommandType.GmStoreReward, piece, 0),
        new Operation(last + 3, end.LogicalTime, MergeCommandType.GmAddAssistStars, 1, 0));
    Require(Confirms(rejected, Enumerable.Repeat((int)MergeRejection.GmNotAllowed, 3), [],
            DigestOf(reloaded.Snapshot.State, last + 3), last + 3),
        $"GM-非开发模式拒绝：Release 下 GmPutPiece、GmStoreReward 与 GmAddAssistStars 一批提交，序号 {last + 3} 确认，" +
        "三条均为 GmNotAllowed、零事件，摘要等于提交前状态在该序号上的摘要");
    return last + 3;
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

    using (var outside = await Submit(gate, version, branch, Filler(last + 1)))
        Require(outside.Status == MergePlayStatus.Success && outside.Rejections.SequenceEqual([(int)MergeRejection.DayRewardNotReady]) &&
            outside.Events.Count == 0, "第 2 天未完成订单时领取日奖励被拒绝、零事件");
    using var claimed = await Submit(gate, version, branch, claim);
    Require(claimed.Status == MergePlayStatus.Success && claimed.Rejections.SequenceEqual([(int)MergeRejection.None]) &&
        claimed.Events.Count > 0 && claimed.Snapshot is { ConfirmedSequence: var claimedAt } && claimedAt == claim.Sequence &&
        claimed.Snapshot.Digest != DigestOf(reloaded.Snapshot.State, claim.Sequence),
        "领取临时奖励仓棋子被接受，有事件并改变状态");
    var fillers = Enumerable.Range(0, window - 1).Select(offset => Filler(last + 3 + offset)).ToArray();
    using var filled = await SubmitBatch(gate, version, branch, fillers);
    long confirmed = last + 1 + window;
    Require(filled.Status == MergePlayStatus.Success && filled.Sequence == confirmed &&
        filled.Rejections.All(item => item == (int)MergeRejection.DayRewardNotReady) && filled.Events.Count == 0,
        $"连续确认 {window + 1} 条指令，超过回执窗口 {window} 条");

    using (var resent = await Submit(gate, version, branch, claim))
        Require(Confirms(resent, claimed.Rejections, claimed.Events.Select(FromWire), claimed.Snapshot.Digest, claim.Sequence),
            $"回执-窗口内重发：最近 {window} 条里最早的序号 {claim.Sequence} 返回首次确认的拒绝码、事件和摘要");
    using (var expired = await Submit(gate, version, branch, Filler(last + 1)))
        Require(expired.Status == MergePlayStatus.BranchClosed && expired.Snapshot == null,
            $"回执-窗口外重发：早一个序号 {last + 1} 返回 BranchClosed，没有快照");

    using var recovered = await Open(gate, version, branch);
    Require(recovered.Status == MergePlayStatus.Success && recovered.Branch != branch &&
        recovered.Snapshot is { } recovery && recovery.ConfirmedSequence == confirmed &&
        recovery.Digest == filled.Snapshot.Digest && DigestOf(recovery.State, confirmed) == filled.Snapshot.Digest,
        $"回执-截断后重启仍可恢复：握手换支，快照为最后确认的状态与序号 {confirmed}");
}

// 切换通知与结清回执（B2 隔离往返，部署绑定 DGAME_MERGE_SWITCH_DRILL）：每次开局成功 Game 经 Gate 推一条同版通知，
// 客户端用同一份 MergeSwitchTracker 去重：同一连接同一代次只消费一次，重连后再消费一次，低代次不回退。
// 回执只得到 NotYet：本版服务端没有结清能力，客户端声明的确认点和“无旧队列”不被采信。
async FTask SwitchDrill(Session gate, A2C_LoginResponse account)
{
    long drill = long.Parse(Environment.GetEnvironmentVariable("DGAME_MERGE_SWITCH_DRILL")!);
    var tracker = new MergeSwitchTracker();
    // 先等之前开局的通知都到齐再清空，之后按会话取第几条。
    await Task.Delay(500);
    SwitchNotifyHandler.Received.Clear();
    using var before = await Open(gate, version);
    var first = await NextNotify(gate, 1);
    Require(first.Session == gate && first.Generation == drill && first.Disposition == MergeSettleDisposition.NotYet &&
        first.Branch == before.Branch && first.Confirmed == before.Snapshot.ConfirmedSequence &&
        first.Digest == before.Snapshot.Digest && !first.CanSettle && first.Action == MergeVersionAction.Continue &&
        first.PlayVersion == version && tracker.Accept(first.Generation, 0),
        "切换-首次连接：开局后经 Gate 收到一条同版通知（代次、分支、确认点与摘要取服务器记录，不支持结清，裁决 NotYet），消费一次");
    using (var again = await Open(gate, version))
    {
        var repeated = await NextNotify(gate, 2);
        Require(again.Branch == before.Branch && repeated.Generation == drill && !tracker.Accept(repeated.Generation, 0),
            "切换-同一连接再次开局收到的同代次通知不再消费");
    }

    using (var receipt = await Settle(gate, before.Branch, before.Snapshot.ConfirmedSequence + 1000))
        Require(receipt.Disposition == MergeSettleDisposition.NotYet && receipt.State is { } state &&
            state.Branch == before.Branch && state.ConfirmedSequence == before.Snapshot.ConfirmedSequence &&
            state.ConfirmedDigest == before.Snapshot.Digest && !state.CanSettle && state.Target?.Generation == drill,
            "切换-回执：客户端声明的确认点与“无旧队列”不被采信，服务器按存档答 NotYet，没有伪造结清");

    var reconnected = await Session.Connect(args[1], NetworkProtocolType.KCP);
    await LoginGate(reconnected, account);
    using var resumed = await Open(reconnected, version, before.Branch);
    var third = await NextNotify(reconnected, 1);
    Require(resumed.Status == MergePlayStatus.Success && resumed.Branch != before.Branch && third.Session == reconnected &&
        third.Branch == resumed.Branch && tracker.Accept(third.Generation, 1),
        "切换-重连：新连接恢复换支后收到同代次通知，再消费一次");
    using (var receipt = await Settle(reconnected, resumed.Branch, resumed.Snapshot.ConfirmedSequence))
        Require(receipt.Disposition == MergeSettleDisposition.NotYet && receipt.State?.Branch == resumed.Branch,
            "切换-重连后的回执仍只得到 NotYet");
    Require(!tracker.Accept(drill - 1, 1) && !tracker.Accept(drill, 1) && tracker.Generation == drill,
        "切换-迟到的低代次与同连接重复通知都不消费，已消费代次不回退");
}

// 某个会话收到的第 count 条切换通知，最多等 10 秒。
static async FTask<SwitchNotice> NextNotify(Session session, int count)
{
    for (int waited = 0; ; waited += 50)
    {
        var received = SwitchNotifyHandler.Received.Where(item => item.Session == session).ToList();
        if (received.Count >= count)
            return received[count - 1];
        if (waited > 10000)
            throw new InvalidOperationException($"10 秒内该会话没有收到第 {count} 条切换通知");
        await Task.Delay(50);
    }
}

static async FTask<G2C_MergeSettleResponse> Settle(Session gate, string branch, long declaredConfirmed)
{
    var request = C2G_MergeSettleRequest.Create();
    var state = CSMergeSwitchState.Create();
    state.Branch = branch;
    state.LoadedReleaseId = ReleaseA;
    state.ReleaseId = ReleaseA;
    state.HasPendingQueue = false;
    state.ConfirmedSequence = declaredConfirmed;
    state.PendingUpperSequence = declaredConfirmed;
    request.State = state;
    var response = (G2C_MergeSettleResponse)await gate.Call(request);
    if (response.ErrorCode == 0)
        return response;
    var code = response.ErrorCode;
    response.Dispose();
    throw new InvalidOperationException($"结清回执 RPC 返回 {code}");
}

static bool TargetIs(CSMergeVersionTarget? target, MergeVersionAction action, string playVersion)
    => target != null && target.Action == action && target.PlayVersion == playVersion;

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

// 返回角色 ID（存档 _id）。
static async FTask<long> LoginGate(Session gate, A2C_LoginResponse account)
{
    using var response = await gate.Call(GateLogin(account.Token, account.ServerInfoList[0].ServerID));
    Require(response is G2C_LoginResponse { ErrorCode: 0, PlayerData: not null }, "KCP 进入 Gate");
    return (long)((G2C_LoginResponse)response).PlayerData.RoleID;
}

// 开局报告的宿主取部署绑定的最低宿主（重启阶段绑定），恰好满足要求；未绑定时为空，服务端不查宿主。
static FTask<G2C_OpenMergeResponse> Open(Session gate, string version, string previousBranch = "")
    => MergeRpc.Open(gate, version, previousBranch, ReleaseA, Environment.GetEnvironmentVariable(MinHostVariable) ?? "");

// step 为 Headless 报告里对应的步骤下标；序号 5 对应第 4 步（序号 4 留给时间超前用例）。
bool ConfirmationMatches(G2C_MergeCommandResponse confirmation, Replay replay, int sequence, int? stepIndex = null)
{
    var step = replay.Steps[stepIndex ?? sequence - 1];
    return confirmation.PlayVersion == replay.Version.PlayVersion &&
        Confirms(confirmation, [(int)step.Rejection], step.Events.Select(FromReplay), step.State.Digest, sequence);
}

// 本地按状态字节算出某个确认序号上的摘要。
string DigestOf(byte[] state, long sequence) => MergeGame.Restore(rules, state).ComputeStateDigest(sequence);

// 开局与续接快照：完整玩法状态逐字节相同，摘要与 Headless 在同一确认序号上算出的一致。
static bool StateMatches(CSMergeSnapshot? snapshot, ReplayState expected, long sequence)
    => snapshot != null && snapshot.ConfirmedSequence == sequence && snapshot.State != null &&
        Convert.ToBase64String(snapshot.State) == expected.Saved && snapshot.Digest == expected.Digest;

static void Require(bool condition, string check)
{
    if (!condition)
        throw new InvalidOperationException(check);
    Console.WriteLine($"PASS {check}");
}

// Replay 与 Operation 记录定义在链接的 GameServer/Tools/InviteDeploy/MergeRpc.cs。

/// <summary>收到的一条切换通知：消息在处理器返回后回收，先拷出要核对的字段。</summary>
public sealed record SwitchNotice(Session Session, long Generation, MergeSettleDisposition Disposition, string Branch, long Confirmed,
    string Digest, bool CanSettle, MergeVersionAction Action, string PlayVersion);

[Message]
public sealed class SwitchNotifyHandler : Message<G2C_MergeSwitchNotify>
{
    public static readonly List<SwitchNotice> Received = new();

    protected override async FTask Run(Session session, G2C_MergeSwitchNotify message)
    {
        var state = message.State;
        Received.Add(new SwitchNotice(session, state.Target.Generation, message.Disposition, state.Branch, state.ConfirmedSequence,
            state.ConfirmedDigest, state.CanSettle, state.Target.Action, state.PlayVersion));
        await FTask.CompletedTask;
    }
}

[Message]
public sealed class RepeatLoginHandler : Message<G2C_RepeatLogin>
{
    protected override async FTask Run(Session session, G2C_RepeatLogin message)
    {
        Console.WriteLine("旧 Gate 会话收到重复登录通知");
        await FTask.CompletedTask;
    }
}
