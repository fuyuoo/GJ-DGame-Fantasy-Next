using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Generated;
using Fantasy.Network;
using Fantasy.Tasks;

if (args.Length != 4 || args[3] is not ("exercise" or "reload"))
    throw new ArgumentException("用法：MergeAuthority <auth> <gate> <Headless 报告> <exercise|reload>");
bool exercise = args[3] == "exercise";
var json = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    Converters = { new JsonStringEnumConverter() }
};
var replay = JsonSerializer.Deserialize<Replay>(File.ReadAllText(args[2]), json)
    ?? throw new InvalidOperationException("Headless 报告为空");
var userName = Environment.GetEnvironmentVariable("DGAME_MERGE_TEST_USER")
    ?? throw new InvalidOperationException("缺少隔离测试账号");
var password = Environment.GetEnvironmentVariable("DGAME_MERGE_TEST_PASSWORD")
    ?? throw new InvalidOperationException("缺少隔离测试密码");
var version = replay.Version.PlayVersion;
var configuration = new MergeConfiguration(replay.Version.ConfigurationVersion, replay.MergeResults);
Require(replay.FirstDifference == null, "Headless 固定用例报告无差异");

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
    await LoginGate(gate, account);

    var finalBoard = replay.Steps[2].Board;
    if (!exercise)
    {
        using var reloaded = await Open(gate, version);
        Require(reloaded.Status == MergePlayStatus.Success &&
            BoardMatches(reloaded.Snapshot, replay.Input, finalBoard, 3), "重启 Fantasy 后从 MongoDB 恢复棋盘、摘要和确认序号 3");
        return;
    }

    using (var wrong = await Open(gate, "merge-old"))
        Require(wrong.Status == MergePlayStatus.VersionMismatch && wrong.PlayVersion == version &&
            wrong.Snapshot == null && string.IsNullOrEmpty(wrong.Branch), "错误版本得到更新提示信息");

    var first = replay.Input.Operations[0];
    var second = replay.Input.Operations[1];
    var next = replay.Input.Operations[2];
    using (var command = await Submit(gate, "merge-old", "", 1, first))
        Require(command.Status == MergePlayStatus.VersionMismatch && command.PlayVersion == version &&
            command.Snapshot == null, "错误版本的首条指令被拦截");

    using (var command = await Submit(gate, version, "", 1, first))
        Require(command.Status == MergePlayStatus.BranchClosed && command.Snapshot == null, "匹配版本仍需完成握手");

    using var opened = await Open(gate, version);
    Require(opened.Status == MergePlayStatus.Success && opened.PlayVersion == version &&
        !string.IsNullOrEmpty(opened.Branch) && BoardMatches(opened.Snapshot, replay.Input, replay.Input.InitialBoard, 0),
        "匹配版本开局并取得权威初始棋盘与摘要");
    Require(Math.Abs(opened.ServerTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) <= 60, "开局响应下发服务器当前 Unix 秒");
    string branch = opened.Branch;
    using (var retried = await Open(gate, version))
        Require(retried.Status == MergePlayStatus.Success && retried.Branch == branch, "重复握手保留当前分支");

    using (var gap = await Submit(gate, version, branch, 2, second))
        Require(gap.Status == MergePlayStatus.SequenceGap && gap.ExpectedSequence == 1 &&
            gap.Snapshot == null && gap.Events.Count == 0, "缺号时暂缓执行并返回待补序号");

    var undo = C2G_MergeCommandRequest.Create();
    undo.PlayVersion = version;
    undo.Branch = branch;
    var undoCommand = CSMergeOperation.Create();
    undoCommand.Sequence = 1;
    undoCommand.LogicalTime = first.LogicalTick;
    undoCommand.Kind = MergeCommandKind.Undo;
    undo.Commands.Add(undoCommand);
    using (var unsupported = await CallCommand(gate, undo))
        Require(unsupported.Status == MergePlayStatus.UnsupportedCommand && unsupported.Snapshot == null,
            "规则未实现的指令类型不确认序号");

    // 丢弃第一次回包，模拟客户端在处理确认前丢失响应。
    using (await Submit(gate, version, branch, 1, first))
    {
    }
    using (var confirmed = await Submit(gate, version, branch, 1, first))
        Require(ConfirmationMatches(confirmed, replay, 1), "同序号重发取得 Headless 第一条确认及唯一合成事件");

    using (var confirmed = await Submit(gate, version, branch, 2, second))
        Require(ConfirmationMatches(confirmed, replay, 2), "补齐后第二条指令拒绝，棋盘和零事件与 Headless 一致");

    using (var late = await Submit(gate, version, branch, 1, next))
        Require(ConfirmationMatches(late, replay, 1), "迟到重发返回原确认，其他操作参数无法改写该序号");

    using (var batch = await SubmitBatch(gate, version, branch, first, second))
        Require(batch.Status == MergePlayStatus.Success && batch.Sequence == 2 && batch.ExpectedSequence == 3 &&
            batch.Rejections.SequenceEqual(replay.Steps.Take(2).Select(step => (int)step.Rejection)) &&
            batch.Events.Count == 1 && Matches(batch.Events[0], replay.Steps[0].Events[0]) &&
            BoardMatches(batch.Snapshot, replay.Input, replay.Steps[1].Board, 2),
            "重发整批返回每条原确认、唯一事件和最终快照");

    using var firstRecovery = await Open(gate, version, branch);
    Require(firstRecovery.Status == MergePlayStatus.Success && firstRecovery.Branch != branch &&
        BoardMatches(firstRecovery.Snapshot, replay.Input, replay.Steps[1].Board, 2), "恢复换支并下载已确认的完整快照");
    using var secondRecovery = await Open(gate, version, branch);
    Require(secondRecovery.Status == MergePlayStatus.Success && secondRecovery.Branch == firstRecovery.Branch &&
        BoardMatches(secondRecovery.Snapshot, replay.Input, replay.Steps[1].Board, 2), "丢弃恢复回包后可用同一旧分支重新下载");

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
        BoardMatches(resumed.Snapshot, replay.Input, finalBoard, 3), "重连后仍可重试快照下载并取得已存进度");
});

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
    request.Commands.Add(Drag(sequence, operation));
    return await CallCommand(gate, request);
}

static CSMergeOperation Drag(long sequence, Operation operation)
{
    var command = CSMergeOperation.Create();
    command.Sequence = sequence;
    command.LogicalTime = operation.LogicalTick;
    command.Kind = MergeCommandKind.Drag;
    command.Drag = CSMergeDrag.Create();
    command.Drag.Source = operation.Source;
    command.Drag.Target = operation.Target;
    return command;
}

static async FTask<G2C_MergeCommandResponse> SubmitBatch(Session gate, string version, string branch,
    params Operation[] operations)
{
    var request = C2G_MergeCommandRequest.Create();
    request.PlayVersion = version;
    request.Branch = branch;
    for (int index = 0; index < operations.Length; index++)
        request.Commands.Add(Drag(index + 1, operations[index]));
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

bool ConfirmationMatches(G2C_MergeCommandResponse confirmation, Replay replay, int sequence)
{
    var step = replay.Steps[sequence - 1];
    return confirmation.ErrorCode == 0 && confirmation.Status == MergePlayStatus.Success &&
        confirmation.PlayVersion == replay.Version.PlayVersion && confirmation.Sequence == sequence &&
        confirmation.ExpectedSequence == sequence + 1 && confirmation.Rejection == (int)step.Rejection &&
        confirmation.Events.Count == step.Events.Length &&
        confirmation.Events.Zip(step.Events).All(pair => Matches(pair.First, pair.Second)) &&
        BoardMatches(confirmation.Snapshot, replay.Input, step.Board, sequence);
}

bool BoardMatches(CSMergeSnapshot? snapshot, ReplayInput input, int[] cells, long sequence)
{
    if (snapshot == null || snapshot.Width != input.Width || snapshot.Height != input.Height ||
        snapshot.Seed != input.Seed || snapshot.ConfirmedSequence != sequence ||
        !snapshot.Cells.SequenceEqual(cells))
        return false;

    var game = new MergeGame(configuration, input.Width, input.Height, cells, input.Seed);
    return snapshot.Digest == game.ComputeStateDigest(sequence);
}

static bool Matches(CSMergeEvent actual, ReplayEvent expected)
    => actual.LogicalTick == expected.LogicalTick && actual.Source == expected.Source &&
        actual.Target == expected.Target && actual.Item == expected.Item;

static void Require(bool condition, string check)
{
    if (!condition)
        throw new InvalidOperationException(check);
    Console.WriteLine($"PASS {check}");
}

sealed record Replay(ReplayVersion Version, ReplayInput Input, ReplayStep[] Steps, Dictionary<int, int> MergeResults,
    string? FirstDifference);
sealed record ReplayVersion(string PlayVersion, string ConfigurationVersion);
sealed record ReplayInput(int Width, int Height, int Seed, int[] InitialBoard, Operation[] Operations);
sealed record ReplayStep(MergeRejection Rejection, int[] Board, ReplayEvent[] Events);
sealed record ReplayEvent(long LogicalTick, int Source, int Target, int Item);
readonly record struct Operation(long LogicalTick, int Source, int Target);

[Message]
public sealed class RepeatLoginHandler : Message<G2C_RepeatLogin>
{
    protected override async FTask Run(Session session, G2C_RepeatLogin message)
    {
        Console.WriteLine("旧 Gate 会话收到重复登录通知");
        await FTask.CompletedTask;
    }
}
