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
    private static MergeRules Rules => ConfiguredRules.Value;
    private static readonly string AuthorityInstance = Guid.NewGuid().ToString("N");
    // GM 指令只在开发环境（启动参数 -m Develop）接受；其余环境按 GmNotAllowed 拒绝并确认序号。
    private static bool AllowGm => Fantasy.Host.CommandLineOptions.RuntimeMode == "Develop";

    protected override async FTask Run(Scene scene, G2Game_MergeRequest request, G2Game_MergeResponse response, Action reply)
    {
        response.PlayVersion = Rules.PlayVersion;
        if (request.PlayVersion != Rules.PlayVersion)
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
            using var persisted = await database.Query<MergeSaveData>(request.RoleId, isDeserialize: true);
            if (request.Open && persisted == null && string.IsNullOrEmpty(request.Branch))
            {
                using var initial = Entity.Create<MergeSaveData>(scene, request.RoleId, isPool: false);
                // 开局时间取服务器当前时间，体力恢复从这里起算。
                var game = MergeGame.Create(Rules, ServerTime());
                initial.PlayVersion = game.PlayVersion;
                initial.State = game.SaveState();
                await Open(database, initial, game, request, response);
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
                await Open(database, persisted, MergeGame.Restore(Rules, persisted.State), request, response);
            }
            else
            {
                await Submit(database, persisted, request, response);
            }
        }
        catch (Exception error) when (error is MongoException or BsonSerializationException or TimeoutException or ArgumentException or InvalidDataException)
        {
            Log.Warning($"二合存档读写失败（角色 {request.RoleId}，{error.GetType().Name}）");
            response.Status = (int)MergePlayStatus.SaveUnavailable;
        }
    }

    private static async FTask Open(IDatabase database, MergeSaveData save, MergeGame game,
        G2Game_MergeRequest request, G2Game_MergeResponse response)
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
            save.Receipts.Clear();
            await database.Save(save);
        }

        response.Branch = save.Branch;
        response.ServerTime = ServerTime();
        response.Snapshot = Snapshot(game, save.ConfirmedSequence);
    }

    private static async FTask Submit(IDatabase database, MergeSaveData save,
        G2Game_MergeRequest request, G2Game_MergeResponse response)
    {
        if (!OwnsBranch(save, request) || request.Branch != save.Branch)
        {
            response.Status = (int)MergePlayStatus.BranchClosed;
            return;
        }

        if (request.Commands.Count == 0 || request.Commands.Count > Rules.Width * Rules.Height)
        {
            response.Status = (int)MergePlayStatus.InvalidSequence;
            return;
        }

        long receivedAt = ServerTime();
        foreach (var item in request.Commands)
        {
            await ApplyCommand(database, save, item, receivedAt, response);
            if (response.Status != (int)MergePlayStatus.Success)
                return;
            response.Rejections.Add(response.Rejection);
        }
    }

    private static async FTask ApplyCommand(IDatabase database, MergeSaveData save,
        InnerMergeOperation operation, long receivedAt, G2Game_MergeResponse response)
    {
        long sequence = operation.Sequence;
        if (sequence <= 0 || sequence > MergeGame.MaxSequence)
        {
            response.Status = (int)MergePlayStatus.InvalidSequence;
            return;
        }

        if (sequence > save.ConfirmedSequence + 1)
        {
            response.Status = (int)MergePlayStatus.SequenceGap;
            response.ExpectedSequence = save.ConfirmedSequence + 1;
            return;
        }

        if (sequence <= save.ConfirmedSequence)
        {
            long index = save.Receipts.Count - (save.ConfirmedSequence - sequence) - 1;
            if (index < 0)
            {
                response.Status = (int)MergePlayStatus.BranchClosed;
                return;
            }

            var receipt = save.Receipts[(int)index];
            Confirm(response, sequence, receipt, MergeGame.Restore(Rules, receipt.State));
            return;
        }

        // 未知的指令类型或缺少参数：不确认序号、不改存档。
        if (ReadCommand(operation) is not { } command)
        {
            response.Status = (int)MergePlayStatus.UnsupportedCommand;
            return;
        }

        // 逻辑时间不得晚于收到时间加容差；早于上一条已生效指令由共享规则拒绝。
        // 两种拒绝都照常确认序号，客户端预测不到这个结果，会按数据不一致走快照恢复。
        var game = MergeGame.Restore(Rules, save.State);
        bool ahead = operation.LogicalTime > receivedAt + Rules.Settings.CommandTimeToleranceSeconds;
        var outcome = ahead
            ? default
            : game.Submit(command, sequence, operation.LogicalTime, AllowGm);
        var confirmation = new MergeCommandReceipt
        {
            State = game.SaveState(),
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

        save.State = confirmation.State;
        save.ConfirmedSequence = sequence;
        save.Receipts.Add(confirmation);
        await database.Save(save);
        Confirm(response, sequence, confirmation, game);
    }

    private static MergeCommand? ReadCommand(InnerMergeOperation operation) => (MergeCommandKind)operation.Kind switch
    {
        MergeCommandKind.Drag when operation.Drag != null => MergeCommand.Drag(operation.Drag.Source, operation.Drag.Target),
        MergeCommandKind.TapEmitter when operation.Cell != null => MergeCommand.TapEmitter(operation.Cell.Cell),
        MergeCommandKind.SkipCharge when operation.Cell != null => MergeCommand.SkipCharge(operation.Cell.Cell),
        MergeCommandKind.ReleaseBubble when operation.Cell != null => MergeCommand.ReleaseBubble(operation.Cell.Cell),
        MergeCommandKind.PopBubble when operation.Cell != null => MergeCommand.PopBubble(operation.Cell.Cell),
        MergeCommandKind.CollectResource when operation.Cell != null => MergeCommand.CollectResource(operation.Cell.Cell),
        MergeCommandKind.Sell when operation.Cell != null => MergeCommand.Sell(operation.Cell.Cell),
        MergeCommandKind.Delete when operation.Cell != null => MergeCommand.Delete(operation.Cell.Cell),
        MergeCommandKind.Undo => MergeCommand.Undo(),
        MergeCommandKind.StoreToBag when operation.Cell != null => MergeCommand.StoreToBag(operation.Cell.Cell),
        MergeCommandKind.TakeFromBag when operation.TakeFromBag != null =>
            MergeCommand.TakeFromBag(operation.TakeFromBag.BagIndex, operation.TakeFromBag.Target),
        MergeCommandKind.ExpandBag => MergeCommand.ExpandBag(),
        MergeCommandKind.ClaimReward when operation.ClaimReward != null => MergeCommand.ClaimReward(operation.ClaimReward.PieceId),
        MergeCommandKind.GmPutPiece when operation.Gm != null => MergeCommand.GmPutPiece(operation.Gm.Cell, operation.Gm.PieceId, operation.Gm.BubbleSeconds),
        MergeCommandKind.GmStoreReward when operation.Gm != null => MergeCommand.GmStoreReward(operation.Gm.PieceId),
        _ => null
    };

    private static bool OwnsBranch(MergeSaveData save, G2Game_MergeRequest request)
        => save.AuthorityInstance == AuthorityInstance && save.SessionPeerId == request.SessionPeerId;

    /// <summary>服务器当前 Unix 秒。</summary>
    private static long ServerTime() => TimeHelper.Now / 1000; // TimeHelper.Now 为毫秒

    private static InnerMergeSnapshot Snapshot(MergeGame game, long sequence)
    {
        var snapshot = InnerMergeSnapshot.Create();
        snapshot.ConfirmedSequence = sequence;
        snapshot.State = game.SaveState();
        snapshot.Digest = game.ComputeStateDigest(sequence);
        return snapshot;
    }

    private static void Confirm(G2Game_MergeResponse response, long sequence, MergeCommandReceipt receipt, MergeGame game)
    {
        response.Sequence = sequence;
        response.ExpectedSequence = sequence + 1;
        response.Rejection = receipt.Rejection;
        response.Snapshot?.Dispose();
        response.Snapshot = Snapshot(game, sequence);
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
