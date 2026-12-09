using Fantasy;
using Fantasy.ConfigTable;
using Fantasy.Exceptions;
using Fantasy.Network;
using Fantasy.Tasks;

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
        var inner = G2Game_MergeRequest.Create();
        inner.PlayVersion = request.PlayVersion;
        inner.Branch = request.Branch;
        foreach (var command in request.Commands)
        {
            var item = InnerMergeOperation.Create();
            item.Sequence = command.Sequence;
            item.LogicalTime = command.LogicalTime;
            item.Kind = (int)command.Kind;
            if (command.Drag != null)
            {
                item.Drag = InnerMergeDrag.Create();
                item.Drag.Source = command.Drag.Source;
                item.Drag.Target = command.Drag.Target;
            }
            if (command.Cell != null)
            {
                item.Cell = InnerMergeCell.Create();
                item.Cell.Cell = command.Cell.Cell;
            }
            if (command.TakeFromBag != null)
            {
                item.TakeFromBag = InnerMergeTakeFromBag.Create();
                item.TakeFromBag.BagIndex = command.TakeFromBag.BagIndex;
                item.TakeFromBag.Target = command.TakeFromBag.Target;
            }
            if (command.ClaimReward != null)
            {
                item.ClaimReward = InnerMergeClaimReward.Create();
                item.ClaimReward.PieceId = command.ClaimReward.PieceId;
            }
            if (command.Gm != null)
            {
                item.Gm = InnerMergeGm.Create();
                item.Gm.Cell = command.Gm.Cell;
                item.Gm.PieceId = command.Gm.PieceId;
                item.Gm.BubbleSeconds = command.Gm.BubbleSeconds;
            }
            if (command.DeliverOrder != null)
            {
                item.DeliverOrder = InnerMergeDeliverOrder.Create();
                item.DeliverOrder.OrderId = command.DeliverOrder.OrderId;
            }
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

        var game = Config.Server.GetSceneBySceneType(session.Scene.SceneConfig.WorldConfigId, "Game").FirstOrDefault();
        if (game == null)
        {
            request.Dispose();
            return Unavailable();
        }

        request.RoleId = player.Id;
        request.SessionPeerId = session.PeerId;

        try
        {
            var response = await session.Scene.PeerMessenger.Call(game.PeerId, request);
            if (response.ErrorCode == 0 && response is G2Game_MergeResponse merge)
                return merge;

            using (response)
                return Unavailable(response.ErrorCode);
        }
        catch (Exception error) when (error is TimeoutException or PeerDisconnectedException)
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
