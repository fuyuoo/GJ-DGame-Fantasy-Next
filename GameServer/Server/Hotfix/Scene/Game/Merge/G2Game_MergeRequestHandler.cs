using Fantasy;
using Fantasy.Database;
using Fantasy.Entitas;
using Fantasy.Helper;
using Fantasy.Network;
using Fantasy.Tasks;
using GameplayCandidate;
using GameplayContract;
using GameProto;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Hotfix;

[Message("Game")]
public sealed class G2Game_MergeRequestHandler : PeerRPC<Scene, G2Game_MergeRequest, G2Game_MergeResponse>
{
    /// <summary>本进程的权威实例标识，写进存档；重启后变化，换玩法版本不变。</summary>
    public static readonly string AuthorityInstance = Guid.NewGuid().ToString("N");
    // GM 指令只在开发环境（-m Develop）的回环服务接受；内测（TbFuncParamConfig.InviteOnly）与其余环境按 GmNotAllowed 拒绝并确认序号。
    private static bool AllowGm => Fantasy.Host.CommandLineOptions.RuntimeMode == DeploymentBinding.DevelopRuntimeMode && !TbFuncParamConfig.InviteOnly;

    protected override async FTask Run(Scene scene, G2Game_MergeRequest request, G2Game_MergeResponse response, Action reply)
    {
        // 取得玩家锁后才选定玩法版本，协商、执行到回包都用这一个：同一玩家不会有两版同时写档，
        // 等锁期间换了版本，这一批就由新版本执行。
        using var playerLock = await MergeSaveAccess.Lock(scene, request.RoleId, "MergeAuthority");
        var gameplay = scene.GetComponent<GameplayRouteComponent>();
        // 整批放行中：不取版本、不读写存档，稍后重连。放行等的是这之前取走的版本全部还回来。
        if (gameplay is { Frozen: true, Batch: { } releasing })
        {
            response.PlayVersion = gameplay.Route.Current.PlayVersion;
            response.Status = (int)MergePlayStatus.VersionMismatch;
            response.Target = MergeSettlement.Target(releasing, MergeVersionAction.Reconnect);
            return;
        }
        using var lease = gameplay.Route.Take();
        // 批次取消后仍按取锁时的这一份做完：角色记录只对它自己那一批有效，之后的请求自然不再理会。
        var batch = gameplay.Batch;
        var play = lease.Version.Play;
        response.PlayVersion = play.PlayVersion;
        // 先协商再读档：错版、协议不合或宿主过旧都不建分支、不下发快照、不写档。
        response.Target = MergeVersionPolicy.Target(lease.Version, request);
        if (response.Target.Action != (int)MergeVersionAction.Continue)
        {
            response.Status = (int)MergePlayStatus.VersionMismatch;
            return;
        }

        var database = scene.World?.Database;
        if (database == null)
        {
            response.Status = (int)MergePlayStatus.SaveUnavailable;
            return;
        }

        try
        {
            // 撤销生效点：取得玩家锁后再查。锁内的在途批次照常结清，排在后面的批次在这里被拒，不推进序号也不写档。
            if (!await AccountAccess.RoleAllowed(database, request.RoleId))
            {
                Log.Info($"二合拒绝写档：角色 {request.RoleId} 的邀请已撤销");
                response.Status = (int)MergePlayStatus.NotAuthenticated;
                return;
            }

            using var stored = await MergeSaveAccess.Read(database, request.RoleId);
            if (request.Open && stored.Data == null && string.IsNullOrEmpty(request.Branch))
            {
                // 结清期间不开新局，等这一批放行或取消后再来。
                if (batch is { State: not MergeBatchState.Paused })
                {
                    response.Status = (int)MergePlayStatus.VersionMismatch;
                    response.Target = MergeSettlement.Target(batch, MergeVersionAction.Reconnect);
                    return;
                }
                using var initial = Entity.Create<MergeSaveData>(scene, request.RoleId, isPool: false);
                // 开局时间取服务器当前时间，体力恢复从这里起算；响应下发同一时刻，避免跨秒不一致。
                long now = ServerTime();
                var game = play.Create(now);
                initial.PlayVersion = play.PlayVersion;
                initial.State = game.SaveState();
                await Open(gameplay, batch, lease.Version, database, initial, game, request, response, now);
            }
            else if (stored.Data == null)
            {
                response.Status = (int)MergePlayStatus.BranchClosed;
            }
            // 别的规则写下的存档：开局时按放行同样的检查切到当前规则，和这次开局同一次写入；切不过来就停在这里，原档不动。
            else if (!stored.RunnableBy(play) && !(request.Open && await gameplay.Adopt(database, stored.Data, lease.Version)))
            {
                response.Status = (int)MergePlayStatus.SaveUnavailable;
            }
            else if (request.Open)
            {
                await Open(gameplay, batch, lease.Version, database, stored.Data, play.Restore(stored.Data.State), request, response, ServerTime());
            }
            else
            {
                await Submit(gameplay, batch, database, stored.Data, play, request, response);
            }

            if (request.Open && response.Status == (int)MergePlayStatus.Success && batch == null && MergeVersionPolicy.Deployed.SwitchDrill > 0)
                MergeSwitchDrill.Announce(scene, request, response);
        }
        catch (Exception error) when (error is MongoException or BsonSerializationException or TimeoutException or ArgumentException or InvalidDataException)
        {
            Log.Warning($"二合存档读写失败（角色 {request.RoleId}，{error.GetType().Name}）");
            response.Status = (int)MergePlayStatus.SaveUnavailable;
        }
    }

    private static async FTask Open(GameplayRouteComponent gameplay, MergeSwitchBatch? batch, GameplayVersion executing, IDatabase database,
        MergeSaveData save, IMergeGame game, G2Game_MergeRequest request, G2Game_MergeResponse response, long serverTime)
    {
        // 本人已结清：整批放行或取消之前不给可写分支，通知里带裁决和最终确认点。
        if (MergeSettlement.Of(batch, save)?.IsClosed() == true)
        {
            response.Status = (int)MergePlayStatus.VersionMismatch;
            response.Target = MergeSettlement.Target(batch!);
            gameplay.Push(batch!, save, executing, game.Digest(save.ConfirmedSequence));
            return;
        }

        bool recovering = !string.IsNullOrEmpty(request.Branch);
        if (recovering && request.Branch != save.Branch && request.Branch != save.PreviousBranch)
        {
            response.Status = (int)MergePlayStatus.BranchClosed;
            return;
        }

        var loadedRelease = request.ReleaseId ?? string.Empty;
        bool changed = save.LoadedRelease != loadedRelease;
        save.LoadedRelease = loadedRelease;
        if (batch != null && MergeSettlement.Enter(batch, save, executing))
            changed = true;
        if (save.Branch.Length == 0 || !OwnsBranch(save, request) || (recovering && request.Branch == save.Branch))
        {
            changed = true;
            save.PreviousBranch = recovering ? request.Branch : save.Branch;
            save.Branch = Guid.NewGuid().ToString("N");
            save.SessionPeerId = request.SessionPeerId;
            save.AuthorityInstance = AuthorityInstance;
            // 清空后旧序号都落在窗口外。
            save.Receipts.Clear();
        }
        if (changed)
        {
            await database.Save(save);
            gameplay.RequestCheck();
        }

        response.Branch = save.Branch;
        response.ServerTime = serverTime;
        response.Snapshot = Snapshot(game, save.ConfirmedSequence);
        if (MergeSettlement.Announced(batch, save))
        {
            response.Target = MergeSettlement.Target(batch!);
            gameplay.Push(batch!, save, executing, response.Snapshot.Digest);
        }
    }

    /// <summary>批次准入，在读档与分支核对之后、执行指令与写档之前判定：条数在 1 到 MaxCommandsPerBatch 之间，笔迹符合 <see cref="IMergePlay.FitsBatch"/>。</summary>
    public static MergePlayStatus Admit(IMergePlay play, G2Game_MergeRequest request)
    {
        if (request.Commands.Count == 0 || request.Commands.Count > play.MaxCommandsPerBatch)
            return MergePlayStatus.InvalidSequence;
        return play.FitsBatch(request.Commands.Select(item => item.Ink))
            ? MergePlayStatus.Success
            : MergePlayStatus.UnsupportedCommand;
    }

    private static async FTask Submit(GameplayRouteComponent gameplay, MergeSwitchBatch? batch, IDatabase database, MergeSaveData save,
        IMergePlay play, G2Game_MergeRequest request, G2Game_MergeResponse response)
    {
        // 分支因结清关闭之后，原会话重发关闭前那一批仍取回原结果，再往后的操作一律不收。
        bool closed = save.Branch.Length == 0;
        if (!OwnsBranch(save, request) || string.IsNullOrEmpty(request.Branch) ||
            request.Branch != (closed ? save.Switch?.ClosedBranch : save.Branch))
        {
            response.Status = (int)MergePlayStatus.BranchClosed;
            return;
        }

        var admitted = Admit(play, request);
        if (admitted != MergePlayStatus.Success)
        {
            response.Status = (int)admitted;
            return;
        }

        // 先在内存里按序结算，遇到不能确认的指令就停下；已结算的部分整批写一次，写成功后才填回包。
        // 写档抛出时回包仍是未确认，save 随本次请求释放，下次请求重新读档。
        long confirmedBefore = save.ConfirmedSequence;
        long receivedAt = ServerTime();
        var game = play.Restore(save.State);
        var confirmations = new List<(long Sequence, MergeCommandReceipt Receipt)>();
        var status = MergePlayStatus.Success;
        var record = MergeSettlement.Of(batch, save);
        long upper = record is { Stage: MergeSwitchStage.Frozen, UpperSequence: { } frozen } ? frozen : play.MaxSequence;
        foreach (var item in request.Commands)
        {
            status = closed && item.Sequence > save.ConfirmedSequence
                ? MergePlayStatus.BranchClosed
                : Settle(save, play, game, item, upper, receivedAt, confirmations);
            if (status != MergePlayStatus.Success)
                break;
        }

        if (save.ConfirmedSequence != confirmedBefore)
        {
            save.State = game.SaveState();
            // 补到冻结上界的这一次写入同时关闭旧分支：中断后要么都没写，要么已结清。
            bool settled = MergeSettlement.Complete(record, save, confirmations[^1].Receipt.Digest, TimeHelper.Now);
            await database.Save(save);
            if (settled)
                gameplay.RequestCheck();
        }
        if (MergeSettlement.Announced(batch, save))
            response.Target = MergeSettlement.Target(batch!);

        foreach (var (_, receipt) in confirmations)
            AppendResult(response, receipt);
        if (confirmations.Count > 0)
        {
            var (sequence, receipt) = confirmations[^1];
            response.Sequence = sequence;
            response.ExpectedSequence = sequence + 1;
            response.Snapshot = ConfirmedPoint(sequence, receipt.Digest);
        }
        response.Status = (int)status;
        if (status == MergePlayStatus.SequenceGap)
            response.ExpectedSequence = save.ConfirmedSequence + 1;
    }

    /// <summary>
    /// 结算一条指令并记下回执，只改内存；已确认的序号取回原回执。确认了返回 Success 并把回执加进 <paramref name="confirmations"/>，
    /// 不能确认时返回原因，什么都不改。
    /// </summary>
    /// <param name="upper">可接受的最大序号：平时是玩法上限，规则切换中冻结后是声明的上界。</param>
    private static MergePlayStatus Settle(MergeSaveData save, IMergePlay play, IMergeGame game, InnerMergeOperation item, long upper,
        long receivedAt, List<(long Sequence, MergeCommandReceipt Receipt)> confirmations)
    {
        long sequence = item.Sequence;
        if (sequence <= 0 || sequence > upper)
            return MergePlayStatus.InvalidSequence;
        if (sequence > save.ConfirmedSequence + 1)
            return MergePlayStatus.SequenceGap;
        if (sequence <= save.ConfirmedSequence)
        {
            if (FindReceipt(save, sequence) is not { } recorded)
                return MergePlayStatus.BranchClosed;
            confirmations.Add((sequence, recorded));
            return MergePlayStatus.Success;
        }

        // 未知的指令类型或多余参数：不确认序号、不改存档。
        var operation = new MergeOperation(sequence, item.LogicalTime, item.Kind, item.A, item.B, item.C, item.Ink);
        if (game.Execute(operation, receivedAt, AllowGm) is not { } receipt)
            return MergePlayStatus.UnsupportedCommand;

        RecordReceipt(save, sequence, receipt, play.MaxCommandsPerBatch);
        confirmations.Add((sequence, receipt));
        return MergePlayStatus.Success;
    }

    // 回执窗口前提：Receipts 按序号连续，末条序号等于 ConfirmedSequence，最多 MaxCommandsPerBatch 条。
    // 下面两个函数是窗口的唯一读写入口。
    private static void RecordReceipt(MergeSaveData save, long sequence, MergeCommandReceipt receipt, int window)
    {
        save.ConfirmedSequence = sequence;
        save.Receipts.Add(receipt);
        if (save.Receipts.Count > window)
            save.Receipts.RemoveRange(0, save.Receipts.Count - window);
    }

    /// <summary>取已确认序号的回执；已滑出窗口时返回 null。</summary>
    internal static MergeCommandReceipt? FindReceipt(MergeSaveData save, long sequence)
    {
        long index = save.Receipts.Count - (save.ConfirmedSequence - sequence) - 1;
        return index < 0 ? null : save.Receipts[(int)index];
    }

    private static bool OwnsBranch(MergeSaveData save, G2Game_MergeRequest request) => OwnsBranch(save, request.SessionPeerId);

    internal static bool OwnsBranch(MergeSaveData save, UInt128 sessionPeerId)
        => save.AuthorityInstance == AuthorityInstance && save.SessionPeerId == sessionPeerId;

    /// <summary>服务器当前 Unix 秒。</summary>
    private static long ServerTime() => TimeHelper.Now / 1000; // TimeHelper.Now 为毫秒

    /// <summary>开局与续接的快照：确认点、摘要和完整状态。</summary>
    private static InnerMergeSnapshot Snapshot(IMergeGame game, long sequence)
    {
        var snapshot = ConfirmedPoint(sequence, game.Digest(sequence));
        snapshot.State = game.SaveState();
        return snapshot;
    }

    /// <summary>批次确认的快照：只有确认点和摘要，State 留空。客户端按摘要核对本地重放，不读状态。</summary>
    private static InnerMergeSnapshot ConfirmedPoint(long sequence, string digest)
    {
        var snapshot = InnerMergeSnapshot.Create();
        snapshot.ConfirmedSequence = sequence;
        snapshot.Digest = digest;
        return snapshot;
    }

    private static void AppendResult(G2Game_MergeResponse response, MergeCommandReceipt receipt)
    {
        response.Rejections.Add(receipt.Rejection);
        foreach (var recorded in receipt.Events)
        {
            var item = InnerMergeEvent.Create();
            item.Kind = recorded.Kind;
            item.Source = recorded.Source;
            item.Target = recorded.Target;
            item.Piece = recorded.Piece;
            item.Value = recorded.Value;
            response.Events.Add(item);
        }
    }
}
