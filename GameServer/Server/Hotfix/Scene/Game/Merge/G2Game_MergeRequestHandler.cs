using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Database;
using Fantasy.Entitas;
using Fantasy.Network;
using Fantasy.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Hotfix;

[Message("Game")]
public sealed class G2Game_MergeRequestHandler : PeerRPC<Scene, G2Game_MergeRequest, G2Game_MergeResponse>
{
    private static readonly string PlayVersion = MergeSample.CreateGame().PlayVersion;
    private static readonly string AuthorityInstance = Guid.NewGuid().ToString("N");

    protected override async FTask Run(Scene scene, G2Game_MergeRequest request, G2Game_MergeResponse response, Action reply)
    {
        response.PlayVersion = PlayVersion;
        if (request.PlayVersion != PlayVersion)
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
                var game = MergeSample.CreateGame();
                initial.PlayVersion = game.PlayVersion;
                initial.Width = game.Board.Width;
                initial.Height = game.Board.Height;
                initial.Seed = game.Seed;
                initial.Cells = ReadCells(game);
                await Open(database, initial, game, request, response);
            }
            else if (persisted == null)
            {
                response.Status = (int)MergePlayStatus.BranchClosed;
            }
            else if (persisted.PlayVersion != PlayVersion)
            {
                response.Status = (int)MergePlayStatus.SaveUnavailable;
            }
            else if (request.Open)
            {
                await Open(database, persisted, ReadGame(persisted, persisted.Cells), request, response);
            }
            else
            {
                await Submit(database, persisted, request, response);
            }
        }
        catch (Exception error) when (error is MongoException or BsonSerializationException or TimeoutException or ArgumentException)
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

        long sequence = request.Sequence;
        if (sequence <= 0 || sequence > long.MaxValue - (MergeSample.FirstLogicalTick - 1))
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
            Confirm(response, sequence, receipt, ReadGame(save, receipt.Cells));
            return;
        }

        var game = ReadGame(save, save.Cells);
        var events = new List<MergeCommandEvent>();
        game.ItemMerged += item => events.Add(new MergeCommandEvent
        {
            LogicalTick = item.LogicalTick,
            Source = item.Command.Source,
            Target = item.Command.Target,
            Item = (int)item.Item
        });
        var rejection = game.Submit(new MergeCommand(request.Source, request.Target), MergeSample.LogicalTickForSequence(sequence));
        var confirmation = new MergeCommandReceipt
        {
            Cells = ReadCells(game),
            Rejection = (int)rejection,
            Events = events.ToArray()
        };

        save.Cells = confirmation.Cells;
        save.ConfirmedSequence = sequence;
        save.Receipts.Add(confirmation);
        await database.Save(save);
        Confirm(response, sequence, confirmation, game);
    }

    private static bool OwnsBranch(MergeSaveData save, G2Game_MergeRequest request)
        => save.AuthorityInstance == AuthorityInstance && save.SessionPeerId == request.SessionPeerId;

    private static MergeGame ReadGame(MergeSaveData save, int[] cells)
        => new(MergeSample.Configuration, save.Width, save.Height, Array.ConvertAll(cells, item => (MergeItem)item), save.Seed);

    private static int[] ReadCells(MergeGame game) => game.Board.Cells.Select(item => (int)item).ToArray();

    private static InnerMergeSnapshot Snapshot(MergeGame game, long sequence)
    {
        var snapshot = InnerMergeSnapshot.Create();
        snapshot.ConfirmedSequence = sequence;
        snapshot.Width = game.Board.Width;
        snapshot.Height = game.Board.Height;
        snapshot.Seed = game.Seed;
        snapshot.Cells.AddRange(ReadCells(game));
        snapshot.Digest = game.ComputeStateDigest(sequence);
        return snapshot;
    }

    private static void Confirm(G2Game_MergeResponse response, long sequence, MergeCommandReceipt receipt, MergeGame game)
    {
        response.Sequence = sequence;
        response.ExpectedSequence = sequence + 1;
        response.Rejection = receipt.Rejection;
        response.Snapshot = Snapshot(game, sequence);
        foreach (var recorded in receipt.Events)
        {
            var item = InnerMergeEvent.Create();
            item.LogicalTick = recorded.LogicalTick;
            item.Source = recorded.Source;
            item.Target = recorded.Target;
            item.Item = recorded.Item;
            response.Events.Add(item);
        }
    }
}
