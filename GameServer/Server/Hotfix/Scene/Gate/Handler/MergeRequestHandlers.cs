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
        var inner = G2Game_MergeRequest.Create();
        inner.Open = true;
        inner.PlayVersion = request.PlayVersion;
        inner.Branch = request.PreviousBranch;
        using var result = await MergeGate.Forward(session, inner);
        response.ErrorCode = result.ErrorCode;
        response.Status = (MergePlayStatus)result.Status;
        response.PlayVersion = result.PlayVersion;
        response.Branch = result.Branch;
        response.ServerTime = result.ServerTime;
        if (result.Snapshot != null)
            response.Snapshot = MergeGate.CopySnapshot(result.Snapshot);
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
        using var result = await MergeGate.Forward(session, inner);
        response.ErrorCode = result.ErrorCode;
        response.Status = (MergePlayStatus)result.Status;
        response.PlayVersion = result.PlayVersion;
        response.Sequence = result.Sequence;
        response.ExpectedSequence = result.ExpectedSequence;
        response.Rejections.AddRange(result.Rejections);
        if (result.Snapshot != null)
            response.Snapshot = MergeGate.CopySnapshot(result.Snapshot);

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
}

internal static class MergeGate
{
    public static async FTask<G2Game_MergeResponse> Forward(Session session, G2Game_MergeRequest request)
    {
        var player = session.GetComponent<PlayerDataFlagComponent>()?.playerData.Value;
        if (player == null || player.IsDisposed || player.Session.Value != session)
        {
            request.Dispose();
            var unauthorized = G2Game_MergeResponse.Create();
            unauthorized.Status = (int)MergePlayStatus.NotAuthenticated;
            return unauthorized;
        }

        var game = MergeAuthorityScene.Of(session.Scene.SceneConfig.WorldConfigId);
        if (game == null)
        {
            request.Dispose();
            return Unavailable();
        }

        request.RoleId = player.Id;
        request.SessionPeerId = session.PeerId;

        try
        {
            // 邀请已撤销的账号不再转发；已转发的由 Game 在玩家锁内再查一次。
            if (await AccountAccess.IsRevoked(session.Scene.World.Database, player.AccountID))
            {
                request.Dispose();
                var revoked = G2Game_MergeResponse.Create();
                revoked.Status = (int)MergePlayStatus.NotAuthenticated;
                return revoked;
            }

            var response = await session.Scene.PeerMessenger.Call(game.PeerId, request);
            if (response.ErrorCode == 0 && response is G2Game_MergeResponse merge)
                return merge;

            using (response)
                return Unavailable(response.ErrorCode);
        }
        catch (Exception error) when (error is TimeoutException or PeerDisconnectedException or MongoException)
        {
            return Unavailable();
        }
    }

    private static G2Game_MergeResponse Unavailable(uint errorCode = 0)
    {
        var response = G2Game_MergeResponse.Create();
        response.ErrorCode = errorCode;
        response.Status = (int)MergePlayStatus.SaveUnavailable;
        return response;
    }

    public static CSMergeSnapshot CopySnapshot(InnerMergeSnapshot source)
    {
        var snapshot = CSMergeSnapshot.Create();
        snapshot.ConfirmedSequence = source.ConfirmedSequence;
        snapshot.State = source.State;
        snapshot.Digest = source.Digest;
        return snapshot;
    }
}
