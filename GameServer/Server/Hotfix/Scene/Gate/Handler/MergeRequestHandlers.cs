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
        inner.Sequence = request.Sequence;
        inner.Source = request.Source;
        inner.Target = request.Target;
        foreach (var command in request.Commands)
        {
            var item = InnerMergeOperation.Create();
            item.Sequence = command.Sequence;
            item.Source = command.Source;
            item.Target = command.Target;
            inner.Commands.Add(item);
        }
        using var result = await MergeGate.Forward(session, inner);
        response.ErrorCode = result.ErrorCode;
        response.Status = (MergePlayStatus)result.Status;
        response.PlayVersion = result.PlayVersion;
        response.Sequence = result.Sequence;
        response.ExpectedSequence = result.ExpectedSequence;
        response.Rejection = result.Rejection;
        response.Rejections.AddRange(result.Rejections);
        if (result.Snapshot != null)
            response.Snapshot = MergeGate.CopySnapshot(result.Snapshot);

        foreach (var innerEvent in result.Events)
        {
            var item = CSMergeEvent.Create();
            item.LogicalTick = innerEvent.LogicalTick;
            item.Source = innerEvent.Source;
            item.Target = innerEvent.Target;
            item.Item = innerEvent.Item;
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
        snapshot.Width = source.Width;
        snapshot.Height = source.Height;
        snapshot.Seed = source.Seed;
        snapshot.Cells.AddRange(source.Cells);
        snapshot.Digest = source.Digest;
        return snapshot;
    }
}
