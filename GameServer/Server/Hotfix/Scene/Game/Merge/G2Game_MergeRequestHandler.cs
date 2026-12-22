using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Database;
using Fantasy.Entitas;
using Fantasy.Helper;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Hotfix;

[Message("Game")]
public sealed class G2Game_MergeRequestHandler : PeerRPC<Scene, G2Game_MergeRequest, G2Game_MergeResponse>
{
    private static readonly Lazy<MergeRules> ConfiguredRules =
        new(() => MergeRuleTables.Load(ConfigSystem.Instance.Tables));
    internal static MergeRules Rules => ConfiguredRules.Value;
    private static readonly string AuthorityInstance = Guid.NewGuid().ToString("N");
    // GM 指令只在开发环境（-m Develop）的回环服务接受；内测（TbFuncParamConfig.InviteOnly）与其余环境按 GmNotAllowed 拒绝并确认序号。
    private static bool AllowGm => Fantasy.Host.CommandLineOptions.RuntimeMode == DeploymentBinding.DevelopRuntimeMode && !TbFuncParamConfig.InviteOnly;

    protected override async FTask Run(Scene scene, G2Game_MergeRequest request, G2Game_MergeResponse response, Action reply)
    {
        response.PlayVersion = Rules.PlayVersion;
        // 先协商再读档：错版、协议不合或宿主过旧都不建分支、不下发快照、不写档。
        response.Target = MergeVersionPolicy.Target(Rules.PlayVersion, request);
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

        using var playerLock = await scene.CoroutineLockScheduler.Wait(CoroutineLockType.MergeCommandLock, request.RoleId, "MergeAuthority");
        try
        {
            // 撤销生效点：取得玩家锁后再查。锁内的在途批次照常结清，排在后面的批次在这里被拒，不推进序号也不写档。
            if (!await AccountAccess.RoleAllowed(database, request.RoleId))
            {
                Log.Info($"二合拒绝写档：角色 {request.RoleId} 的邀请已撤销");
                response.Status = (int)MergePlayStatus.NotAuthenticated;
                return;
            }

            using var persisted = await database.Query<MergeSaveData>(request.RoleId, isDeserialize: true);
            if (request.Open && persisted == null && string.IsNullOrEmpty(request.Branch))
            {
                using var initial = Entity.Create<MergeSaveData>(scene, request.RoleId, isPool: false);
                // 开局时间取服务器当前时间，体力恢复从这里起算；响应下发同一时刻，避免跨秒不一致。
                long now = ServerTime();
                var game = MergeGame.Create(Rules, now);
                initial.PlayVersion = game.PlayVersion;
                initial.State = game.SaveState();
                await Open(database, initial, game, request, response, now);
            }
            else if (persisted == null)
            {
                response.Status = (int)MergePlayStatus.BranchClosed;
            }
            else if (persisted.PlayVersion != Rules.PlayVersion)
            {
                response.Status = (int)MergePlayStatus.SaveUnavailable;
            }
            else if (request.Open)
            {
                await Open(database, persisted, MergeGame.Restore(Rules, persisted.State), request, response, ServerTime());
            }
            else
            {
                await Submit(database, persisted, request, response);
            }

            if (request.Open && response.Status == (int)MergePlayStatus.Success && MergeVersionPolicy.SwitchDrill > 0)
                MergeSwitchDrill.Announce(scene, request, response);
        }
        catch (Exception error) when (error is MongoException or BsonSerializationException or TimeoutException or ArgumentException or InvalidDataException)
        {
            Log.Warning($"二合存档读写失败（角色 {request.RoleId}，{error.GetType().Name}）");
            response.Status = (int)MergePlayStatus.SaveUnavailable;
        }
    }

    private static async FTask Open(IDatabase database, MergeSaveData save, MergeGame game,
        G2Game_MergeRequest request, G2Game_MergeResponse response, long serverTime)
    {
        bool recovering = !string.IsNullOrEmpty(request.Branch);
        if (recovering && request.Branch != save.Branch && request.Branch != save.PreviousBranch)
        {
            response.Status = (int)MergePlayStatus.BranchClosed;
            return;
        }

        if (!OwnsBranch(save, request) || (recovering && request.Branch == save.Branch))
        {
            save.PreviousBranch = recovering ? request.Branch : save.Branch;
            save.Branch = Guid.NewGuid().ToString("N");
            save.SessionPeerId = request.SessionPeerId;
            save.AuthorityInstance = AuthorityInstance;
            // 清空后旧序号都落在窗口外。
            save.Receipts.Clear();
            await database.Save(save);
        }

        response.Branch = save.Branch;
        response.ServerTime = serverTime;
        response.Snapshot = Snapshot(game, save.ConfirmedSequence);
    }

    /// <summary>批次准入，在读档与分支核对之后、执行指令与写档之前判定：条数在 1 到 MaxCommandsPerBatch 之间，笔迹符合 <see cref="ScheduleInk.FitsBatch"/>。</summary>
    public static MergePlayStatus Admit(G2Game_MergeRequest request)
    {
        if (request.Commands.Count == 0 || request.Commands.Count > MergeGame.MaxCommandsPerBatch)
            return MergePlayStatus.InvalidSequence;
        return ScheduleInk.FitsBatch(request.Commands.Select(item => item.Ink))
            ? MergePlayStatus.Success
            : MergePlayStatus.UnsupportedCommand;
    }

    private static async FTask Submit(IDatabase database, MergeSaveData save,
        G2Game_MergeRequest request, G2Game_MergeResponse response)
    {
        if (!OwnsBranch(save, request) || request.Branch != save.Branch)
        {
            response.Status = (int)MergePlayStatus.BranchClosed;
            return;
        }

        var admitted = Admit(request);
        if (admitted != MergePlayStatus.Success)
        {
            response.Status = (int)admitted;
            return;
        }

        // 先在内存里按序结算，遇到不能确认的指令就停下；已结算的部分整批写一次，写成功后才填回包。
        // 写档抛出时回包仍是未确认，save 随本次请求释放，下次请求重新读档。
        long confirmedBefore = save.ConfirmedSequence;
        long receivedAt = ServerTime();
        var game = MergeGame.Restore(Rules, save.State);
        var confirmations = new List<(long Sequence, MergeCommandReceipt Receipt)>();
        var status = MergePlayStatus.Success;
        foreach (var item in request.Commands)
        {
            status = Settle(save, game, item, receivedAt, out var receipt);
            if (receipt == null)
                break;
            confirmations.Add((item.Sequence, receipt));
        }

        if (save.ConfirmedSequence != confirmedBefore)
        {
            save.State = game.SaveState();
            await database.Save(save);
        }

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
    /// 结算一条指令并记下回执，只改内存；已确认的序号取回原回执。不能确认时返回原因，<paramref name="receipt"/> 为 null，什么都不改。
    /// </summary>
    private static MergePlayStatus Settle(MergeSaveData save, MergeGame game, InnerMergeOperation operation,
        long receivedAt, out MergeCommandReceipt? receipt)
    {
        receipt = null;
        long sequence = operation.Sequence;
        if (sequence <= 0 || sequence > MergeGame.MaxSequence)
            return MergePlayStatus.InvalidSequence;
        if (sequence > save.ConfirmedSequence + 1)
            return MergePlayStatus.SequenceGap;
        if (sequence <= save.ConfirmedSequence)
        {
            receipt = FindReceipt(save, sequence);
            return receipt == null ? MergePlayStatus.BranchClosed : MergePlayStatus.Success;
        }

        // 未知的指令类型或多余参数：不确认序号、不改存档。
        if (ReadCommand(operation) is not { } command)
            return MergePlayStatus.UnsupportedCommand;

        // 逻辑时间不得晚于收到时间加容差；早于上一条已生效指令由共享规则拒绝。
        // 两种拒绝都照常确认序号，客户端预测不到这个结果，会按数据不一致走快照恢复。
        bool ahead = operation.LogicalTime > receivedAt + Rules.Settings.CommandTimeToleranceSeconds;
        var outcome = ahead
            ? default
            : game.Submit(command, sequence, operation.LogicalTime, AllowGm);
        receipt = new MergeCommandReceipt
        {
            Digest = game.ComputeStateDigest(sequence),
            Rejection = (int)(ahead ? MergeRejection.LogicalTimeAhead : outcome.Rejection),
            Events = ahead ? [] : Array.ConvertAll(outcome.Events, item => new MergeCommandEvent
            {
                Kind = (int)item.Kind,
                Source = item.Source,
                Target = item.Target,
                Piece = item.Piece,
                Value = item.Value
            })
        };
        RecordReceipt(save, sequence, receipt);
        return MergePlayStatus.Success;
    }

    // 回执窗口前提：Receipts 按序号连续，末条序号等于 ConfirmedSequence，最多 MaxCommandsPerBatch 条。
    // 下面两个函数是窗口的唯一读写入口。
    private static void RecordReceipt(MergeSaveData save, long sequence, MergeCommandReceipt receipt)
    {
        save.ConfirmedSequence = sequence;
        save.Receipts.Add(receipt);
        if (save.Receipts.Count > MergeGame.MaxCommandsPerBatch)
            save.Receipts.RemoveRange(0, save.Receipts.Count - MergeGame.MaxCommandsPerBatch);
    }

    /// <summary>取已确认序号的回执；已滑出窗口时返回 null。</summary>
    private static MergeCommandReceipt? FindReceipt(MergeSaveData save, long sequence)
    {
        long index = save.Receipts.Count - (save.ConfirmedSequence - sequence) - 1;
        return index < 0 ? null : save.Receipts[(int)index];
    }

    /// <summary>协议的指令类型取值与共享规则相同；类型未知或带了多余参数时返回 null。</summary>
    private static MergeCommand? ReadCommand(InnerMergeOperation operation)
        => MergeCommand.TryCreate((MergeCommandType)operation.Kind, operation.A, operation.B, operation.C, out var command, operation.Ink)
            ? command
            : null;

    private static bool OwnsBranch(MergeSaveData save, G2Game_MergeRequest request)
        => save.AuthorityInstance == AuthorityInstance && save.SessionPeerId == request.SessionPeerId;

    /// <summary>服务器当前 Unix 秒。</summary>
    private static long ServerTime() => TimeHelper.Now / 1000; // TimeHelper.Now 为毫秒

    /// <summary>开局与续接的快照：确认点、摘要和完整状态。</summary>
    private static InnerMergeSnapshot Snapshot(MergeGame game, long sequence)
    {
        var snapshot = ConfirmedPoint(sequence, game.ComputeStateDigest(sequence));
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
