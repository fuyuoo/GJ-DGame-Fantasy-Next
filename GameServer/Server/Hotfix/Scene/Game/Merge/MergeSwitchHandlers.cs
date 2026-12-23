using Fantasy;
using Fantasy.Network;
using Fantasy.ConfigTable;
using Fantasy.Helper;
using Fantasy.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Hotfix;

/// <summary>
/// 结清回执：在玩家锁内按存档的连续确认点裁决，声明只用来冻结上界和说明队列还在不在（<see cref="MergeSettlement.Declare"/>）。
/// 会话、分支、装载版本或目标对不上的一律答 <see cref="MergeSettleDisposition.NotYet"/>，不改存档；重复回执取回同一份持久结果。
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
        var gameplay = scene.GetComponent<GameplayRouteComponent>();
        // 整批放行中只读：不取版本、不接受声明，已结清的照样取回记录里的结果。
        using var lease = gameplay.Frozen ? null : gameplay.Route.Take();
        try
        {
            if (!await AccountAccess.RoleAllowed(database, request.RoleId))
            {
                response.Disposition = (int)MergeSettleDisposition.InviteRevoked;
                return;
            }

            using var stored = await MergeSaveAccess.Read(database, request.RoleId);
            if (stored.Data is not { } save)
                return;
            // 声明指的是哪一批：没结束的那一批，或已结束（取消、生效）的旧批次。
            var claim = request.State;
            long generation = claim?.Target?.Generation ?? 0;
            var batch = gameplay.Batch;
            if (generation > 0 && generation != batch?.Id &&
                await database.QueryObject<MergeSwitchBatch>(generation) is { State: MergeBatchState.Cancelled or MergeBatchState.Effective } ended)
                batch = ended;
            // 当前规则执行不了的存档（放行中，或还停在旧规则）只能按记录答复已结束的批次，摘要取最后一条回执。
            var play = lease?.Version.Play;
            bool runnable = play != null && stored.RunnableBy(play);
            if (!runnable && !gameplay.Frozen && batch?.State != MergeBatchState.Effective)
                return;
            var digest = runnable ? play!.Restore(save.State).Digest(save.ConfirmedSequence)
                : G2Game_MergeRequestHandler.FindReceipt(save, save.ConfirmedSequence)?.Digest ?? string.Empty;
            if (batch == null)
            {
                response.State = MergeSwitchDrill.State(save.PlayVersion, save.Branch, save.PreviousBranch, save.ConfirmedSequence, digest, string.Empty);
                return;
            }

            if (runnable && batch.Id == gameplay.Batch?.Id && claim != null && Matches(batch, save, request.SessionPeerId, claim) &&
                MergeSettlement.Declare(save.Switch!, save, claim, DigestAt, play!.MaxSequence, TimeHelper.Now))
            {
                await database.Save(save);
                gameplay.RequestCheck();
                Log.Info($"规则切换：角色 {request.RoleId} 在代次 {batch.Id} 中 {save.Switch!.Stage}，上界 {save.Switch.UpperSequence}，" +
                    $"确认点 {save.ConfirmedSequence}，{save.Switch.Reason}");
            }

            response.Disposition = (int)MergeSettlement.Disposition(batch, MergeSettlement.Of(batch, save));
            response.State = MergeSettlement.State(batch, save, lease?.Version ?? gameplay.Route.Current, digest);
            // 没有参加那一批的角色手里若还有旧队列，目标已生效，那部分不会再结算。
            if (batch.State == MergeBatchState.Effective && MergeSettlement.Of(batch, save) == null)
                response.State.HasPendingQueue = claim?.HasPendingQueue ?? false;

            string? DigestAt(long sequence) => sequence == save.ConfirmedSequence
                ? digest
                : G2Game_MergeRequestHandler.FindReceipt(save, sequence)?.Digest;
        }
        // 捕获范围比 G2Game_MergeRequestHandler 少 ArgumentException：抛出时请求按服务器出错返回，不当作 NotYet。
        catch (Exception error) when (error is MongoException or BsonSerializationException or TimeoutException or InvalidDataException)
        {
            // 写档抛出时可能已写入：不带状态，客户端重发时按库里的结果答复。
            Log.Warning($"二合结清回执读写存档失败（角色 {request.RoleId}，{error.GetType().Name}）");
        }
    }

    // 声明属于本批、来自拥有当前分支的会话，并且写的就是实际装载的版本。
    private static bool Matches(MergeSwitchBatch batch, MergeSaveData save, UInt128 sessionPeerId, InnerMergeSwitchState claim)
        => MergeSettlement.Announced(batch, save) && save.Branch.Length > 0 &&
            G2Game_MergeRequestHandler.OwnsBranch(save, sessionPeerId) && claim.Branch == save.Branch &&
            (string.IsNullOrEmpty(claim.PreviousBranch) || claim.PreviousBranch == save.PreviousBranch || claim.PreviousBranch == save.Switch!.Branch) &&
            claim.PlayVersion == save.PlayVersion && claim.LoadedReleaseId == save.LoadedRelease &&
            claim.Target is { } target && target.Generation == batch.Id && target.PlayVersion == batch.TargetPlayVersion && target.ReleaseId == batch.TargetRelease;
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

    internal static async FTask Send(Scene scene, UInt128 gatePeerId, Game2G_MergeSwitchNotify notify)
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
