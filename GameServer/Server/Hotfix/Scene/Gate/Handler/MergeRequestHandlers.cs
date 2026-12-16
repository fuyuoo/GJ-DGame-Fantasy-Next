using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Exceptions;
using Fantasy.Network;
using Fantasy.Tasks;
using MongoDB.Driver;

namespace Hotfix;

[Message("Gate")]
public sealed class C2G_OpenMergeRequestHandler : MessageRPC<C2G_OpenMergeRequest, G2C_OpenMergeResponse>
{
    protected override async FTask Run(Session session, C2G_OpenMergeRequest request, G2C_OpenMergeResponse response, Action reply)
    {
        using var result = await MergeGate.Forward(session, MergeGate.ToInner(request));
        MergeGate.Fill(response, result);
    }
}

[Message("Gate")]
public sealed class C2G_MergeCommandRequestHandler : MessageRPC<C2G_MergeCommandRequest, G2C_MergeCommandResponse>
{
    protected override async FTask Run(Session session, C2G_MergeCommandRequest request, G2C_MergeCommandResponse response, Action reply)
    {
        long bytes = 0;
        foreach (var op in request.Commands)
        {
            int size = op.Ink?.Length ?? 0;
            bytes += size;
            if (size > ScheduleInk.MaxBytes || bytes > ScheduleInk.MaxBatchBytes)
            {
                response.Status = MergePlayStatus.UnsupportedCommand;
                return;
            }
        }
        using var result = await MergeGate.Forward(session, MergeGate.ToInner(request));
        MergeGate.Fill(response, result);
    }
}

/// <summary>结清回执：只转给 Game 裁决，Gate 不判断结清结果。</summary>
[Message("Gate")]
public sealed class C2G_MergeSettleRequestHandler : MessageRPC<C2G_MergeSettleRequest, G2C_MergeSettleResponse>
{
    protected override async FTask Run(Session session, C2G_MergeSettleRequest request, G2C_MergeSettleResponse response, Action reply)
    {
        using var result = await MergeGate.Forward(session, MergeGate.ToInner(request));
        MergeGate.Fill(response, result);
    }
}

/// <summary>Game 的切换通知：按 RoleId 转给该角色当前在线的会话，不在线就丢弃（重连开局时 Game 会再发）。</summary>
[Message("Gate")]
public sealed class Game2G_MergeSwitchNotifyHandler : Peer<Scene, Game2G_MergeSwitchNotify>
{
    protected override async FTask Run(Scene scene, Game2G_MergeSwitchNotify notify)
    {
        var players = scene.GetComponent<PlayerManagerComponent>();
        foreach (var player in players.PlayerDataDict.Values)
        {
            if (player.Id != notify.RoleId)
                continue;
            var session = player.Session.Value;
            if (session is { IsDisposed: false } && session.GetComponent<PlayerDataFlagComponent>()?.playerData.Value == player)
                session.Send(MergeGate.ToOuter(notify));
        }
        await FTask.CompletedTask;
    }
}

/// <summary>
/// Gate 的二合转发：可信会话校验、Outer 与 Inner 副本互转。互转逐字段复制，由 MergeContract 隔离用例核对不串值。
/// </summary>
public static class MergeGate
{
    public static FTask<G2Game_MergeResponse> Forward(Session session, G2Game_MergeRequest request)
        => Forward(session, request, (role, peer) => (request.RoleId, request.SessionPeerId) = (role, peer), status =>
        {
            var failed = G2Game_MergeResponse.Create();
            failed.Status = (int)status;
            return failed;
        });

    /// <summary>结清回执转发失败时裁决保持 Unknown：既不是结清，也不是放行。</summary>
    public static FTask<G2Game_MergeSettleResponse> Forward(Session session, G2Game_MergeSettleRequest request)
        => Forward(session, request, (role, peer) => (request.RoleId, request.SessionPeerId) = (role, peer),
            _ => G2Game_MergeSettleResponse.Create());

    // 请求类型必须保持具体类型：PeerMessenger 按泛型参数序列化，传接口会找不到格式器。
    private static async FTask<TResponse> Forward<TRequest, TResponse>(Session session, TRequest request,
        Action<long, UInt128> identify, Func<MergePlayStatus, TResponse> failed)
        where TRequest : IPeerRequest where TResponse : IResponse
    {
        var player = session.GetComponent<PlayerDataFlagComponent>()?.playerData.Value;
        if (player == null || player.IsDisposed || player.Session.Value != session)
        {
            request.Dispose();
            return failed(MergePlayStatus.NotAuthenticated);
        }

        var game = MergeAuthorityScene.Of(session.Scene.SceneConfig.WorldConfigId);
        if (game == null)
        {
            request.Dispose();
            return failed(MergePlayStatus.SaveUnavailable);
        }

        identify(player.Id, session.PeerId);

        try
        {
            // 邀请已撤销的账号不再转发；已转发的由 Game 在玩家锁内再查一次。
            if (await AccountAccess.IsRevoked(session.Scene.World.Database, player.AccountID))
            {
                request.Dispose();
                return failed(MergePlayStatus.NotAuthenticated);
            }

            var response = await session.Scene.PeerMessenger.Call(game.PeerId, request);
            if (response.ErrorCode == 0 && response is TResponse merge)
                return merge;

            using (response)
            {
                var unavailable = failed(MergePlayStatus.SaveUnavailable);
                unavailable.ErrorCode = response.ErrorCode;
                return unavailable;
            }
        }
        catch (Exception error) when (error is TimeoutException or PeerDisconnectedException or MongoException)
        {
            return failed(MergePlayStatus.SaveUnavailable);
        }
    }

    /// <summary>开局与恢复：RoleId、SessionPeerId 由 Forward 从可信会话填写，不取客户端值。</summary>
    public static G2Game_MergeRequest ToInner(C2G_OpenMergeRequest request)
    {
        var inner = G2Game_MergeRequest.Create();
        inner.Open = true;
        inner.PlayVersion = request.PlayVersion;
        inner.Branch = request.PreviousBranch;
        inner.ReleaseId = request.ReleaseId;
        inner.HostVersion = request.HostVersion;
        inner.ProtocolVersion = request.ProtocolVersion;
        return inner;
    }

    public static G2Game_MergeRequest ToInner(C2G_MergeCommandRequest request)
    {
        var inner = G2Game_MergeRequest.Create();
        inner.PlayVersion = request.PlayVersion;
        inner.Branch = request.Branch;
        foreach (var command in request.Commands)
        {
            var item = InnerMergeOperation.Create();
            item.Sequence = command.Sequence;
            item.LogicalTime = command.LogicalTime;
            // 原样透传，类型和参数由 Game 按共享核心校验。
            item.Kind = command.Kind;
            item.A = command.A;
            item.B = command.B;
            item.C = command.C;
            item.Ink = command.Ink;
            inner.Commands.Add(item);
        }
        return inner;
    }

    public static void Fill(G2C_OpenMergeResponse response, G2Game_MergeResponse result)
    {
        response.ErrorCode = result.ErrorCode;
        response.Status = (MergePlayStatus)result.Status;
        response.PlayVersion = result.PlayVersion;
        response.Branch = result.Branch;
        response.ServerTime = result.ServerTime;
        if (result.Snapshot != null)
            response.Snapshot = CopySnapshot(result.Snapshot);
        response.Target = CopyTarget(result.Target);
    }

    public static void Fill(G2C_MergeCommandResponse response, G2Game_MergeResponse result)
    {
        response.ErrorCode = result.ErrorCode;
        response.Status = (MergePlayStatus)result.Status;
        response.PlayVersion = result.PlayVersion;
        response.Sequence = result.Sequence;
        response.ExpectedSequence = result.ExpectedSequence;
        response.Rejections.AddRange(result.Rejections);
        if (result.Snapshot != null)
            response.Snapshot = CopySnapshot(result.Snapshot);
        response.Target = CopyTarget(result.Target);

        foreach (var innerEvent in result.Events)
        {
            var item = CSMergeEvent.Create();
            item.Kind = innerEvent.Kind;
            item.Source = innerEvent.Source;
            item.Target = innerEvent.Target;
            item.Piece = innerEvent.Piece;
            item.Value = innerEvent.Value;
            response.Events.Add(item);
        }
    }

    /// <summary>结清回执：客户端的状态只作声明转给 Game，RoleId、SessionPeerId 由转发方从可信会话填写。</summary>
    public static G2Game_MergeSettleRequest ToInner(C2G_MergeSettleRequest request)
    {
        var inner = G2Game_MergeSettleRequest.Create();
        inner.State = CopyState(request.State);
        return inner;
    }

    public static void Fill(G2C_MergeSettleResponse response, G2Game_MergeSettleResponse result)
    {
        response.ErrorCode = result.ErrorCode;
        response.Disposition = (MergeSettleDisposition)result.Disposition;
        response.State = CopyState(result.State);
    }

    public static G2C_MergeSwitchNotify ToOuter(Game2G_MergeSwitchNotify notify)
    {
        var outer = G2C_MergeSwitchNotify.Create();
        outer.State = CopyState(notify.State);
        outer.Disposition = (MergeSettleDisposition)notify.Disposition;
        return outer;
    }

    public static CSMergeSnapshot CopySnapshot(InnerMergeSnapshot source)
    {
        var snapshot = CSMergeSnapshot.Create();
        snapshot.ConfirmedSequence = source.ConfirmedSequence;
        snapshot.State = source.State;
        snapshot.Digest = source.Digest;
        return snapshot;
    }

    // 目标为空时保持为空，客户端按 Unknown 处理，不补默认值。
    private static CSMergeVersionTarget? CopyTarget(InnerMergeVersionTarget? source)
    {
        if (source == null)
            return null;
        var target = CSMergeVersionTarget.Create();
        target.PlayVersion = source.PlayVersion;
        target.ReleaseId = source.ReleaseId;
        target.MinHostVersion = source.MinHostVersion;
        target.Generation = source.Generation;
        target.Action = (MergeVersionAction)source.Action;
        return target;
    }

    private static InnerMergeVersionTarget? CopyTarget(CSMergeVersionTarget? source)
    {
        if (source == null)
            return null;
        var target = InnerMergeVersionTarget.Create();
        target.PlayVersion = source.PlayVersion;
        target.ReleaseId = source.ReleaseId;
        target.MinHostVersion = source.MinHostVersion;
        target.Generation = source.Generation;
        target.Action = (int)source.Action;
        return target;
    }

    private static CSMergeSwitchState? CopyState(InnerMergeSwitchState? source)
    {
        if (source == null)
            return null;
        var state = CSMergeSwitchState.Create();
        state.Branch = source.Branch;
        state.PreviousBranch = source.PreviousBranch;
        state.LoadedReleaseId = source.LoadedReleaseId;
        state.PlayVersion = source.PlayVersion;
        state.ReleaseId = source.ReleaseId;
        state.Target = CopyTarget(source.Target);
        state.CanSettle = source.CanSettle;
        state.Entry = (MergeSwitchEntry)source.Entry;
        state.HasPendingQueue = source.HasPendingQueue;
        state.ConfirmedSequence = source.ConfirmedSequence;
        state.ConfirmedDigest = source.ConfirmedDigest;
        state.PendingUpperSequence = source.PendingUpperSequence;
        return state;
    }

    private static InnerMergeSwitchState? CopyState(CSMergeSwitchState? source)
    {
        if (source == null)
            return null;
        var state = InnerMergeSwitchState.Create();
        state.Branch = source.Branch;
        state.PreviousBranch = source.PreviousBranch;
        state.LoadedReleaseId = source.LoadedReleaseId;
        state.PlayVersion = source.PlayVersion;
        state.ReleaseId = source.ReleaseId;
        state.Target = CopyTarget(source.Target);
        state.CanSettle = source.CanSettle;
        state.Entry = (int)source.Entry;
        state.HasPendingQueue = source.HasPendingQueue;
        state.ConfirmedSequence = source.ConfirmedSequence;
        state.ConfirmedDigest = source.ConfirmedDigest;
        state.PendingUpperSequence = source.PendingUpperSequence;
        return state;
    }
}
