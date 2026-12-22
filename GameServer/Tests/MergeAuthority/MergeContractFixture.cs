using Fantasy;
using LightProto;

/// <summary>
/// 版本协商契约的受控往返（#293）。本文件同时编译进 MergeAuthority（客户端 Outer 生成物）和 MergeContract（服务端 Outer 生成物）：
/// 客户端编码请求 → 服务端解码、经 Gate 互转与 Inner 序列化、模拟 Game 回包 → 客户端解码核对。
/// 执行版本与目标版本相异，各字段取互不相同的值，串值即可检出。
/// </summary>
public static class MergeContractFixture
{
    // 客户端实际已加载的版本；服务端按它执行，响应 PlayVersion 与之相同。
    public const string LoadedPlay = "play-loaded-7f3a";
    public const string LoadedRelease = "release-loaded-0105";
    public const string HostVersion = "host-1.4.2";
    public const int ProtocolVersion = 3;
    public const string PreviousBranch = "branch-previous-a1";
    public const string Branch = "branch-current-b2";

    // 云端当前发布与目标，与已加载版本逐项不同。
    public const string CurrentRelease = "release-current-0106";
    public const string TargetPlay = "play-target-9c1e";
    public const string TargetRelease = "release-target-0107";
    public const string MinHost = "host-2.0.0";
    public const long Generation = 12;

    public const long ServerTime = 1765800000;
    public const long Confirmed = 41;
    public const string Digest = "digest-41-e5";
    public static readonly byte[] State = [7, 0, 41, 255, 3];

    // 提交批次：序号、逻辑时间、类型与参数互不相同；拒绝码与事件按顺序核对。
    public static readonly (long Sequence, long Time, int Kind, int A, int B, int C)[] Commands =
        [(42, 1765800042, 1, 11, 12, 13), (43, 1765800043, 2, 21, 22, -1)];
    public static readonly int[] Rejections = [0, 5];
    public static readonly (int Kind, int Source, int Target, int Piece, int Value)[] Events =
        [(1, 2, 3, 4, 5), (6, 7, 8, 9, 10)];
    public const long CommandSequence = 43;
    public const long ExpectedSequence = 44;

    // 结清：客户端声明与服务器记录不同，回包只带服务器记录。
    public const long ClaimedConfirmed = 43;
    public const string ClaimedDigest = "digest-43-claim";
    public const long ClaimedUpper = 47;
    public const long RecordedConfirmed = 45;
    public const string RecordedDigest = "digest-45-server";
    public const long RecordedUpper = 46;

    /// <summary>同一份回执依次得到的裁决：暂不能结清 → 重发后个人结清 → 整批放行，以及批次取消、邀请撤销两种终止。</summary>
    public static readonly MergeSettleDisposition[] SettleSequence =
    [
        MergeSettleDisposition.NotYet, MergeSettleDisposition.SettledAwaitBatch, MergeSettleDisposition.TargetEffective,
        MergeSettleDisposition.BatchCancelled, MergeSettleDisposition.InviteRevoked
    ];

    public static byte[] Encode<T>(T message) where T : IProtoParser<T>
    {
        using var stream = new MemoryStream();
        Serializer.Serialize(stream, message);
        return stream.ToArray();
    }

    public static T Decode<T>(byte[] bytes) where T : IProtoParser<T> => Serializer.Deserialize<T>(bytes.AsSpan());

    public static C2G_OpenMergeRequest OpenRequest()
    {
        var request = C2G_OpenMergeRequest.Create();
        request.PlayVersion = LoadedPlay;
        request.PreviousBranch = PreviousBranch;
        request.ReleaseId = LoadedRelease;
        request.HostVersion = HostVersion;
        request.ProtocolVersion = ProtocolVersion;
        return request;
    }

    public static C2G_MergeCommandRequest CommandRequest()
    {
        var request = C2G_MergeCommandRequest.Create();
        request.PlayVersion = LoadedPlay;
        request.Branch = Branch;
        foreach (var (sequence, time, kind, a, b, c) in Commands)
        {
            var item = CSMergeOperation.Create();
            item.Sequence = sequence;
            item.LogicalTime = time;
            item.Kind = kind;
            item.A = a;
            item.B = b;
            item.C = c;
            request.Commands.Add(item);
        }
        return request;
    }

    public static C2G_MergeSettleRequest SettleRequest()
    {
        var request = C2G_MergeSettleRequest.Create();
        request.State = SwitchState(MergeSwitchEntry.Resume, ClaimedConfirmed, ClaimedDigest, ClaimedUpper, true);
        return request;
    }

    public static CSMergeSwitchState SwitchState(MergeSwitchEntry entry, long confirmed, string digest, long upper, bool pending)
    {
        var state = CSMergeSwitchState.Create();
        state.Branch = Branch;
        state.PreviousBranch = PreviousBranch;
        state.LoadedReleaseId = LoadedRelease;
        state.PlayVersion = LoadedPlay;
        state.ReleaseId = CurrentRelease;
        state.Target = Target(MergeVersionAction.SettleOldBranch);
        state.CanSettle = true;
        state.Entry = entry;
        state.HasPendingQueue = pending;
        state.ConfirmedSequence = confirmed;
        state.ConfirmedDigest = digest;
        state.PendingUpperSequence = upper;
        return state;
    }

    public static CSMergeVersionTarget Target(MergeVersionAction action)
    {
        var target = CSMergeVersionTarget.Create();
        target.PlayVersion = TargetPlay;
        target.ReleaseId = TargetRelease;
        target.MinHostVersion = MinHost;
        target.Generation = Generation;
        target.Action = action;
        return target;
    }

    public static void CheckOpenRequest(C2G_OpenMergeRequest request, string label) => Fields(label,
        ("PlayVersion", request.PlayVersion, LoadedPlay),
        ("PreviousBranch", request.PreviousBranch, PreviousBranch),
        ("ReleaseId", request.ReleaseId, LoadedRelease),
        ("HostVersion", request.HostVersion, HostVersion),
        ("ProtocolVersion", request.ProtocolVersion, ProtocolVersion));

    public static void CheckCommandRequest(C2G_MergeCommandRequest request, string label)
    {
        Fields(label, ("PlayVersion", request.PlayVersion, LoadedPlay), ("Branch", request.Branch, Branch),
            ("Commands", request.Commands.Select(c => (c.Sequence, c.LogicalTime, c.Kind, c.A, c.B, c.C)).SequenceEqual(Commands), true));
    }

    public static void CheckSettleRequest(C2G_MergeSettleRequest request, string label)
        => CheckState(request.State, MergeSwitchEntry.Resume, ClaimedConfirmed, ClaimedDigest, ClaimedUpper, true, label);

    /// <summary>开局响应：PlayVersion 是执行版本，目标单独承载；hasTarget 为 false 时目标为空，读作 Unknown。</summary>
    public static void CheckOpenResponse(G2C_OpenMergeResponse response, bool hasTarget, string label)
    {
        Fields(label,
            ("ErrorCode", response.ErrorCode, 0u),
            ("Status", response.Status, MergePlayStatus.Success),
            ("PlayVersion", response.PlayVersion, LoadedPlay),
            ("Branch", response.Branch, Branch),
            ("ServerTime", response.ServerTime, ServerTime),
            ("Snapshot", SnapshotMatches(response.Snapshot, Confirmed, Digest), true));
        CheckTarget(response.Target, hasTarget ? MergeVersionAction.UpdateRelogin : null, label);
    }

    public static void CheckCommandResponse(G2C_MergeCommandResponse response, string label)
    {
        Fields(label,
            ("ErrorCode", response.ErrorCode, 0u),
            ("Status", response.Status, MergePlayStatus.Success),
            ("PlayVersion", response.PlayVersion, LoadedPlay),
            ("Sequence", response.Sequence, CommandSequence),
            ("ExpectedSequence", response.ExpectedSequence, ExpectedSequence),
            ("Rejections", response.Rejections.SequenceEqual(Rejections), true),
            ("Events", response.Events.Select(e => (e.Kind, e.Source, e.Target, e.Piece, e.Value)).SequenceEqual(Events), true),
            // 批次确认只带确认点和摘要，留空的状态经 MemoryPack 与 Protobuf 往返后仍为空。
            ("Snapshot.ConfirmedSequence", response.Snapshot?.ConfirmedSequence, (long?)CommandSequence),
            ("Snapshot.Digest", response.Snapshot?.Digest, Digest),
            ("Snapshot.State", response.Snapshot?.State is null or { Length: 0 }, true));
        CheckTarget(response.Target, MergeVersionAction.SettleOldBranch, label);
    }

    public static void CheckNotify(G2C_MergeSwitchNotify notify, string label)
    {
        Fields(label, ("Disposition", notify.Disposition, MergeSettleDisposition.NotYet));
        CheckState(notify.State, MergeSwitchEntry.ColdLogin, RecordedConfirmed, RecordedDigest, RecordedUpper, false, label);
    }

    /// <summary>结清回执响应：裁决与服务器记录原样到达，客户端声明的确认点和上界不会回流。</summary>
    public static void CheckSettleResponse(G2C_MergeSettleResponse response, MergeSettleDisposition disposition, string label)
    {
        Fields(label, ("ErrorCode", response.ErrorCode, 0u), ("Disposition", response.Disposition, disposition));
        CheckState(response.State, MergeSwitchEntry.Resume, RecordedConfirmed, RecordedDigest, RecordedUpper, false, label);
    }

    /// <summary>缺省值不会被读成放行：空目标的处置为 Unknown，空回执响应的裁决为 Unknown。</summary>
    public static void CheckDefaults(string label)
    {
        var target = Decode<CSMergeVersionTarget>(Encode(CSMergeVersionTarget.Create()));
        var settle = Decode<G2C_MergeSettleResponse>(Encode(G2C_MergeSettleResponse.Create()));
        var notify = Decode<G2C_MergeSwitchNotify>(Encode(G2C_MergeSwitchNotify.Create()));
        Fields(label,
            ("Target.Action", target.Action, MergeVersionAction.Unknown),
            ("Settle.Disposition", settle.Disposition, MergeSettleDisposition.Unknown),
            ("Notify.Disposition", notify.Disposition, MergeSettleDisposition.Unknown),
            ("Notify.State", notify.State == null, true));
    }

    private static void CheckState(CSMergeSwitchState? state, MergeSwitchEntry entry, long confirmed, string digest,
        long upper, bool pending, string label)
    {
        if (state == null)
            throw new InvalidOperationException($"{label}：State 为空");
        Fields(label,
            ("Branch", state.Branch, Branch),
            ("PreviousBranch", state.PreviousBranch, PreviousBranch),
            ("LoadedReleaseId", state.LoadedReleaseId, LoadedRelease),
            ("PlayVersion", state.PlayVersion, LoadedPlay),
            ("ReleaseId", state.ReleaseId, CurrentRelease),
            ("CanSettle", state.CanSettle, true),
            ("Entry", state.Entry, entry),
            ("HasPendingQueue", state.HasPendingQueue, pending),
            ("ConfirmedSequence", state.ConfirmedSequence, confirmed),
            ("ConfirmedDigest", state.ConfirmedDigest, digest),
            ("PendingUpperSequence", state.PendingUpperSequence, upper));
        CheckTarget(state.Target, MergeVersionAction.SettleOldBranch, label);
    }

    private static void CheckTarget(CSMergeVersionTarget? target, MergeVersionAction? action, string label)
    {
        if (action == null)
        {
            Fields(label, ("Target", target == null, true));
            return;
        }
        if (target == null)
            throw new InvalidOperationException($"{label}：Target 为空");
        Fields(label,
            ("Target.PlayVersion", target.PlayVersion, TargetPlay),
            ("Target.ReleaseId", target.ReleaseId, TargetRelease),
            ("Target.MinHostVersion", target.MinHostVersion, MinHost),
            ("Target.Generation", target.Generation, Generation),
            ("Target.Action", target.Action, action.Value));
    }

    private static bool SnapshotMatches(CSMergeSnapshot? snapshot, long confirmed, string digest)
        => snapshot != null && snapshot.ConfirmedSequence == confirmed && snapshot.Digest == digest &&
            snapshot.State != null && snapshot.State.SequenceEqual(State);

    /// <summary>逐字段比较，第一个不符的字段连同实际值和期望值一起报出。</summary>
    public static void Fields(string label, params (string Name, object? Actual, object? Expected)[] fields)
    {
        foreach (var (name, actual, expected) in fields)
        {
            if (!Equals(actual, expected))
                throw new InvalidOperationException($"{label}：{name} 为 {actual}，应为 {expected}");
        }
    }
}

/// <summary>契约往返交换的文件名，两端共用。</summary>
public static class MergeContractFiles
{
    public const string OpenRequest = "open.req";
    public const string CommandRequest = "command.req";
    public const string SettleRequest = "settle.req";
    public const string OpenResponse = "open.resp";
    public const string OpenWithoutTarget = "open-no-target.resp";
    public const string CommandResponse = "command.resp";
    public const string Notify = "switch.notify";
    public static string SettleResponse(int attempt) => $"settle-{attempt}.resp";
}
