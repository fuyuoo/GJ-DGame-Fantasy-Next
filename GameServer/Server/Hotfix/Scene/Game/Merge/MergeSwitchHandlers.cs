using Fantasy;
using Fantasy.Network;
using Fantasy.ConfigTable;
using Fantasy.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Hotfix;

/// <summary>
/// 结清回执的最小处理（B2）：本版服务端没有结清能力，一律答 <see cref="MergeSettleDisposition.NotYet"/>，
/// 状态取服务器存档，不采信客户端声明。实际结清、关闭旧分支与整批放行归 B3（#301）。
/// </summary>
[Message("Game")]
public sealed class G2Game_MergeSettleRequestHandler : PeerRPC<Scene, G2Game_MergeSettleRequest, G2Game_MergeSettleResponse>
{
    protected override async FTask Run(Scene scene, G2Game_MergeSettleRequest request, G2Game_MergeSettleResponse response, Action reply)
    {
        response.Disposition = (int)MergeSettleDisposition.NotYet;
        var database = scene.World?.Database;
        if (database == null)
            return;

        using var playerLock = await MergeSaveAccess.Lock(scene, request.RoleId, "MergeSettle");
        using var lease = scene.GetComponent<GameplayRouteComponent>().Route.Take();
        try
        {
            using var stored = await MergeSaveAccess.Read(database, request.RoleId);
            var play = lease.Version.Play;
            if (!stored.RunnableBy(play))
                return;

            var save = stored.Data;
            response.State = MergeSwitchDrill.State(play.PlayVersion, save.Branch, save.PreviousBranch, save.ConfirmedSequence,
                play.Restore(save.State).Digest(save.ConfirmedSequence), string.Empty);
        }
        // 捕获范围比 G2Game_MergeRequestHandler 少 ArgumentException：抛出时请求按服务器出错返回，不当作 NotYet。
        catch (Exception error) when (error is MongoException or BsonSerializationException or TimeoutException or InvalidDataException)
        {
            Log.Warning($"二合结清回执读档失败（角色 {request.RoleId}，{error.GetType().Name}）");
        }
    }
}

/// <summary>
/// B2 隔离往返演练（<see cref="MergeVersionPolicy.SwitchDrillVariable"/>）：开局成功后经本 World 的 Gate 推一条同版切换通知，
/// 处置 Continue、不支持结清、裁决 NotYet，供客户端验证通知与回执的消费。
/// </summary>
public static class MergeSwitchDrill
{
    public static void Announce(Scene scene, G2Game_MergeRequest request, G2Game_MergeResponse response)
    {
        var worldConfigId = scene.SceneConfig.WorldConfigId;
        foreach (var gate in Config.Server.GetSceneBySceneType(worldConfigId, "Gate"))
        {
            var notify = Game2G_MergeSwitchNotify.Create();
            notify.RoleId = request.RoleId;
            notify.Disposition = (int)MergeSettleDisposition.NotYet;
            notify.State = State(response.PlayVersion, response.Branch, request.Branch, response.Snapshot.ConfirmedSequence,
                response.Snapshot.Digest, request.ReleaseId);
            Send(scene, gate.PeerId, notify).Coroutine();
        }
    }

    private static async FTask Send(Scene scene, UInt128 gatePeerId, Game2G_MergeSwitchNotify notify)
    {
        try
        {
            await scene.PeerMessenger.Send(gatePeerId, notify);
        }
        catch (Exception error) when (error is TimeoutException or InvalidOperationException or Fantasy.Exceptions.PeerDisconnectedException)
        {
            Log.Warning($"二合切换通知未送达 Gate（{error.GetType().Name}）");
        }
    }

    /// <summary>服务器记录的切换状态：目标是同版演练代次，本版不支持结清。</summary>
    public static InnerMergeSwitchState State(string playVersion, string branch, string previousBranch, long confirmed, string digest,
        string loadedRelease)
    {
        var target = InnerMergeVersionTarget.Create();
        target.PlayVersion = playVersion;
        target.ReleaseId = loadedRelease;
        target.Generation = MergeVersionPolicy.Deployed.SwitchDrill;
        target.Action = (int)MergeVersionAction.Continue;

        var state = InnerMergeSwitchState.Create();
        state.Branch = branch;
        state.PreviousBranch = previousBranch;
        state.LoadedReleaseId = loadedRelease;
        state.PlayVersion = playVersion;
        state.ReleaseId = loadedRelease;
        state.Target = target;
        state.CanSettle = false;
        state.Entry = (int)MergeSwitchEntry.Resume;
        state.ConfirmedSequence = confirmed;
        state.ConfirmedDigest = digest;
        return state;
    }
}
