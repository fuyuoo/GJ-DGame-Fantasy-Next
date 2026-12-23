using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;

/// <summary>批次确认的比对，KCP 验收各处共用；开局与批次 RPC 见链接的 MergeRpc。</summary>
static class MergeConfirmation
{
    /// <summary>整份确认：状态、确认点、每条拒绝码、全部事件和摘要都与预期相同，且不带状态字节。</summary>
    /// <param name="last">预期确认到的序号。</param>
    public static bool Confirms(G2C_MergeCommandResponse response, IEnumerable<int> rejections, IEnumerable<MergeEvent> events,
        string digest, long last, MergePlayStatus status = MergePlayStatus.Success)
        => response.ErrorCode == 0 && response.Status == status && response.Sequence == last && response.ExpectedSequence == last + 1 &&
            response.Rejections.SequenceEqual(rejections) && SameEvents(response.Events, events) &&
            ConfirmedAs(response.Snapshot, digest, last);

    /// <summary>
    /// 批次确认只带确认点和摘要，不带状态字节（#531）。摘要覆盖玩法版本、确认序号和全部状态字节，
    /// 与预期状态在同一序号上的摘要相等即状态相同。
    /// </summary>
    public static bool ConfirmedAs(CSMergeSnapshot? snapshot, string digest, long sequence)
        => snapshot is { State: null or { Length: 0 } } && snapshot.ConfirmedSequence == sequence && snapshot.Digest == digest;

    /// <summary>事件统一转换成共享玩法的 MergeEvent（值相等）再按顺序比较，长度不同也判为不等。</summary>
    public static bool SameEvents(IEnumerable<CSMergeEvent> actual, IEnumerable<MergeEvent> expected)
        => actual.Select(FromWire).SequenceEqual(expected);

    public static MergeEvent FromWire(CSMergeEvent item)
        => new((MergeEventKind)item.Kind, item.Source, item.Target, item.Piece, item.Value);

    public static MergeEvent FromReplay(ReplayEvent item)
        => new(item.Kind, item.Source, item.Target, item.Piece, item.Value);

    /// <summary>共享玩法指令 → MergeRpc 提交用的一条。</summary>
    public static Operation ToOperation(long sequence, long time, MergeCommand command)
        => new(sequence, time, command.Kind, command.A, command.B, command.C, command.Ink?.Copy());

    /// <summary>原样提交已编码的指令，供故意构造的坏指令使用：MergeRpc 走客户端编码器，造不出来。</summary>
    public static async FTask<G2C_MergeCommandResponse> SubmitRaw(Session gate, string version, string branch,
        IEnumerable<CSMergeOperation> operations)
    {
        var request = C2G_MergeCommandRequest.Create();
        request.PlayVersion = version;
        request.Branch = branch;
        request.Commands.AddRange(operations);
        var response = (G2C_MergeCommandResponse)await gate.Call(request);
        if (response.ErrorCode == 0)
            return response;
        var code = response.ErrorCode;
        response.Dispose();
        throw new InvalidOperationException($"指令 RPC 返回 {code}");
    }
}
