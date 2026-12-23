using System.Diagnostics;
using System.IO.Compression;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameLogic;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

/// <summary>
/// 回执与写档验收（#535）：整批只写一次、窗口内重发、批次中断、写档失败、已写入但报错、坏档和旧存档读取。
/// 预期由共享规则在本地重放得到，写入次数与存档内容直接读隔离 MongoDB。
/// </summary>
static class SaveCheck
{
    public const int Batch = MergeGame.MaxCommandsPerBatch;
    private const int UnknownKind = 99;
    /// <summary>改动前的服务端（提交 b1690c5f）实际写下的满窗口存档，每张回执带完整状态；来历见 README。</summary>
    private const string OldSaveFixture = "Fixtures/merge-save-b1690c5f.bson.gz";

    /// <summary>一条指令和它的预期确认。</summary>
    public sealed record Step(Operation Operation, int Rejection, MergeEvent[] Events, string Digest);

    /// <summary>客户端本地预测：从服务器快照起按纯生产选步，每 5 条夹一条领取日奖励（没到领取时被拒），没有可做的事时也用它填。</summary>
    public sealed class Prediction(MergeRules rules, G2C_OpenMergeResponse opened)
    {
        private readonly MergeGame m_game = MergeGame.Restore(rules, opened.Snapshot.State);

        // 开局响应用完即回收，这里先取出时间。
        private readonly long m_time = opened.ServerTime;

        public long Sequence { get; private set; } = opened.Snapshot.ConfirmedSequence;

        /// <summary>预测到的完整玩法状态。</summary>
        public byte[] State => m_game.SaveState();

        public bool Matches(CSMergeSnapshot snapshot) => snapshot.ConfirmedSequence == Sequence &&
            snapshot.State.AsSpan().SequenceEqual(m_game.SaveState()) && snapshot.Digest == m_game.ComputeStateDigest(Sequence);

        public Step[] Take(int count) => Enumerable.Range(0, count).Select(_ => Next()).ToArray();

        private Step Next() => Do(((Sequence + 1) % 5 == 0 ? null : ProductionStepPicker.Next(rules, m_game.Project(m_time))) ?? MergeCommand.ClaimDayReward());

        /// <summary>指定下一条操作。</summary>
        public Step Do(MergeCommand command)
        {
            Sequence++;
            var outcome = m_game.Submit(command, Sequence, m_time);
            return new Step(MergeConfirmation.ToOperation(Sequence, m_time, command),
                (int)outcome.Rejection, outcome.Events.ToArray(), m_game.ComputeStateDigest(Sequence));
        }
    }

    /// <summary>一个新账号的开局：本地预测、存档集合和批次提交。每条用例各用一个。</summary>
    public sealed record Play(Session Gate, long Role, string Version, string Branch, Prediction Prediction, IMongoCollection<BsonDocument> Saves)
    {
        public static async FTask<Play> Open(Session gate, long role, string version, MergeRules rules)
        {
            using var opened = await MergeRpc.Open(gate, version);
            return new Play(gate, role, version, opened.Branch, new Prediction(rules, opened), await Collection("MergeSaveData", role));
        }

        public FTask<G2C_MergeCommandResponse> Send(IEnumerable<Step> steps)
            => MergeRpc.SubmitBatch(Gate, Version, Branch, steps.Select(step => step.Operation).ToArray());

        /// <summary>用例的前置进度：取接下来的若干条整批确认。</summary>
        public async FTask<Step[]> Advance(int count)
        {
            var steps = Prediction.Take(count);
            using var confirmed = await Send(steps);
            if (!Confirms(confirmed, steps))
                throw new InvalidOperationException($"回执与写档-前置的 {count} 条没有全部确认");
            return steps;
        }

        /// <summary>用例收尾：续接快照与本地预测逐字节相同。</summary>
        public async FTask RequireSettledOnce(string check)
        {
            using var reopened = await MergeRpc.Open(Gate, Version, Branch);
            Require(reopened.Status == MergePlayStatus.Success && Prediction.Matches(reopened.Snapshot),
                $"{check}之后续接快照停在序号 {Prediction.Sequence}，完整状态与本地预测逐字节相同，每条只结算一次");
        }
    }

    /// <summary>整批只写一次；窗口内重发取回原确认，窗口外拒绝，重发都不写档。</summary>
    public static async FTask Resend(Session gate, long role, string version, MergeRules rules)
    {
        var play = await Play.Open(gate, role, version, rules);
        var saves = play.Saves;

        // 一批只写一次；窗口随后滑动 10 条。
        var full = play.Prediction.Take(Batch);
        long writes = await Writes(saves);
        using (var confirmed = await play.Send(full))
            Require(Confirms(confirmed, full) && await Writes(saves) - writes == 1,
                $"{Batch} 条一批全部确认，存档集合只写入 1 次");
        var slide = play.Prediction.Take(10);
        using (var confirmed = await play.Send(slide))
            Require(Confirms(confirmed, slide), $"再确认 {slide.Length} 条，窗口向后滑动");

        var window = full.Concat(slide).TakeLast(Batch).ToArray();
        writes = await Writes(saves);
        int matched = 0;
        foreach (var step in window)
        {
            using var resent = await play.Send([step]);
            if (Confirms(resent, [step]))
                matched++;
        }
        Require(matched == Batch && window.Any(step => step.Rejection != 0) && window.Any(step => step.Events.Length > 0),
            $"窗口内 {Batch} 个序号逐个重发，都返回原拒绝码、原事件和原摘要");
        using (var resent = await play.Send(window))
            Require(Confirms(resent, window), $"窗口内 {Batch} 条整批重发，返回同一份确认");
        using (var expired = await play.Send([full[slide.Length - 1]]))
            Require(IsBlank(expired, MergePlayStatus.BranchClosed), "窗口外早一个序号返回分支已关闭，不带确认");
        Require(await Writes(saves) == writes, "重发都不写档");
        await play.RequireSettledOnce("窗口重发");
    }

    /// <summary>批次中途停下：前面已结算的部分已存下，补交后每条只结算一次。</summary>
    public static async FTask Interrupted(Session gate, long role, string version, MergeRules rules)
    {
        var play = await Play.Open(gate, role, version, rules);
        var saves = play.Saves;
        // 确认满一个窗口，后面每次中断又先确认 2 条，序号 1 一定已滑出窗口。
        await play.Advance(Batch);

        foreach (var (stop, status, check) in new (Action<CSMergeOperation>, MergePlayStatus, string)[]
        {
            (item => item.Sequence++, MergePlayStatus.SequenceGap, "缺号"),
            (item => item.Kind = UnknownKind, MergePlayStatus.UnsupportedCommand, "不支持的指令"),
            (item => item.Sequence = 0, MergePlayStatus.InvalidSequence, "非法序号"),
            (item => item.Sequence = 1, MergePlayStatus.BranchClosed, "已滑出窗口的序号")
        })
        {
            var steps = play.Prediction.Take(3);
            var settled = steps[..2];
            var operations = steps.Select(step => Encode(step.Operation)).ToArray();
            stop(operations[^1]);
            long writes = await Writes(saves);
            using (var stopped = await MergeConfirmation.SubmitRaw(gate, version, play.Branch, operations))
                Require(Confirms(stopped, settled, status) &&
                        (await Save(saves, role))["ConfirmedSequence"].ToInt64() == settled[^1].Operation.Sequence,
                    $"批次中途遇到{check}：返回 {status} 和前 2 条的确认，确认点已存下");
            using (var completed = await play.Send(steps))
                Require(Confirms(completed, steps), $"{check}之后整批补交：前 2 条返回原确认，只结算第 3 条");
            Require(await Writes(saves) - writes == 2, $"{check}与补交各写 1 次");
        }
        await play.RequireSettledOnce("批次中断");
    }

    /// <summary>写档失败：批次带一条已确认的重发，回包仍须整体回到未确认；恢复后原序号重发成功。</summary>
    public static async FTask WriteRejected(Session gate, long role, string version, MergeRules rules)
    {
        var play = await Play.Open(gate, role, version, rules);
        var saves = play.Saves;
        var confirmed = await play.Advance(2);
        var retry = confirmed[^1..].Concat(play.Prediction.Take(4)).ToArray();
        var before = (await Save(saves, role)).ToBson();
        await Reject(saves, new BsonDocument("_id", new BsonDocument("$ne", role)));
        try
        {
            foreach (var attempt in new[] { "首次", "原样重试" })
            {
                using var failed = await play.Send(retry);
                Require(IsBlank(failed, MergePlayStatus.SaveUnavailable) &&
                        (await Save(saves, role)).ToBson().AsSpan().SequenceEqual(before),
                    $"写档失败-{attempt}：返回存档不可用，不带序号、拒绝码、事件和快照，存档逐字节不变");
            }
        }
        finally
        {
            await Reject(saves, []);
        }
        using (var recovered = await play.Send(retry))
            Require(Confirms(recovered, retry), "写档恢复后用原序号重发：全部确认，结果与首次预测一致");
        await play.RequireSettledOnce("写档失败");
    }

    /// <summary>已写入但报错：MongoDB 执行了写入，服务端收到的却是写关注错误；原序号重发取回原结果，不再写档。</summary>
    public static async FTask WriteUnsure(Session gate, long role, string version, MergeRules rules)
    {
        var play = await Play.Open(gate, role, version, rules);
        var saves = play.Saves;
        var unsure = play.Prediction.Take(4);
        long writes = await Writes(saves);
        await FailNextWriteAfterApply(saves);
        using (var failed = await play.Send(unsure))
            Require(IsBlank(failed, MergePlayStatus.SaveUnavailable) && await Writes(saves) - writes == 1 &&
                    (await Save(saves, role))["ConfirmedSequence"].ToInt64() == unsure[^1].Operation.Sequence,
                "已写入但报错：返回存档不可用，不带序号、拒绝码、事件和快照，存档里确认点已前进");
        using (var resent = await play.Send(unsure))
            Require(Confirms(resent, unsure) && unsure.Any(step => step.Rejection == 0) && await Writes(saves) - writes == 1,
                "已写入但报错之后用原序号重发：取回原拒绝码、原事件和原摘要，不再写档");
        await play.RequireSettledOnce("已写入但报错");
    }

    /// <summary>坏档和别的玩法版本写下的存档：开局、续接和提交都返回存档不可用，原档一个字节都不改；换回好档后原序号照常结算。</summary>
    public static async FTask Damaged(Session gate, long role, string version, MergeRules rules)
    {
        var play = await Play.Open(gate, role, version, rules);
        var saves = play.Saves;
        await play.Advance(3);
        var pending = play.Prediction.Take(2);
        var good = await Save(saves, role);
        var state = good["State"].AsBsonBinaryData.Bytes;
        foreach (var (field, value, check) in new (string, BsonValue, string)[]
        {
            ("State", state[..(state.Length / 2)], "状态被截断"),
            ("State", Array.ConvertAll(state, _ => (byte)0xFF), "状态写坏"),
            ("PlayVersion", version + "-other", "别的玩法版本")
        })
        {
            var damaged = new BsonDocument(good) { [field] = value };
            await saves.ReplaceOneAsync(new BsonDocument("_id", role), damaged);
            long writes = await Writes(saves);
            using (var opened = await MergeRpc.Open(gate, version))
            using (var resumed = await MergeRpc.Open(gate, version, play.Branch))
                Require(new[] { opened, resumed }.All(item => item.Status == MergePlayStatus.SaveUnavailable &&
                        item.Snapshot == null && string.IsNullOrEmpty(item.Branch)),
                    $"坏档-{check}：开局与续接返回存档不可用，没有分支和快照");
            using (var submitted = await play.Send(pending))
                Require(IsBlank(submitted, MergePlayStatus.SaveUnavailable), $"坏档-{check}：提交返回存档不可用，不确认序号");
            Require(await Writes(saves) == writes && (await Save(saves, role)).ToBson().AsSpan().SequenceEqual(damaged.ToBson()),
                $"坏档-{check}：没有写档，原档逐字节不变");
        }

        await saves.ReplaceOneAsync(new BsonDocument("_id", role), good);
        using (var recovered = await play.Send(pending))
            Require(Confirms(recovered, pending), "坏档-换回好档后用原序号提交：照常确认，结果与预测一致");
        await play.RequireSettledOnce("坏档");
    }

    /// <summary>改动前写下的满窗口存档：续接、登录、继续操作，进度与确认点不变。</summary>
    public static async FTask OldSave(Session gate, long role, string version, MergeRules rules)
    {
        using var packed = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, OldSaveFixture)), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        packed.CopyTo(raw);
        var old = BsonSerializer.Deserialize<BsonDocument>(raw.ToArray());
        // 换了玩法版本就失败，不跳过：跳过会让旧档读取悄悄失去验证。
        if (old["PlayVersion"].AsString != version)
            throw new InvalidOperationException($"旧存档-夹具的玩法版本 {old["PlayVersion"].AsString} 不是当前版本 {version}，服务端不再读取它：" +
                $"用当前版本重新导出 {OldSaveFixture}，或不再需要旧档读取时连同夹具删掉本用例");

        var receipts = old["Receipts"].AsBsonArray;
        Require(receipts.Count == Batch && receipts.All(item => item["State"].AsBsonBinaryData.Bytes.Length > 0),
            $"旧存档-夹具有 {Batch} 张回执，每张带完整状态，存档 {raw.Length} 字节");
        long sequence = old["ConfirmedSequence"].ToInt64();
        var state = old["State"].AsBsonBinaryData.Bytes;
        string digest = MergeGame.Restore(rules, state).ComputeStateDigest(sequence);
        old["_id"] = role;
        var players = await Collection("PlayerData", role);
        await players.Database.GetCollection<BsonDocument>("MergeSaveData").InsertOneAsync(old);

        using var resumed = await MergeRpc.Open(gate, version, old["Branch"].AsString);
        Require(resumed.Status == MergePlayStatus.Success && resumed.Snapshot.ConfirmedSequence == sequence &&
                resumed.Snapshot.Digest == digest && resumed.Snapshot.State.AsSpan().SequenceEqual(state),
            $"旧存档-按旧分支续接：确认序号 {sequence}、完整状态和摘要不变");
        using var opened = await MergeRpc.Open(gate, version);
        Require(opened.Status == MergePlayStatus.Success && opened.Branch == resumed.Branch &&
                opened.Snapshot.ConfirmedSequence == sequence && opened.Snapshot.State.AsSpan().SequenceEqual(state),
            "旧存档-普通开局进入同一进度");

        var prediction = new Prediction(rules, opened);
        var steps = prediction.Take(Batch);
        using (var confirmed = await MergeRpc.SubmitBatch(gate, version, opened.Branch, steps.Select(step => step.Operation).ToArray()))
            Require(Confirms(confirmed, steps) && steps.Any(step => step.Rejection == 0),
                $"旧存档-继续操作 {Batch} 条（接受 {steps.Count(step => step.Rejection == 0)} 条），确认与本地预测一致");
        using var reopened = await MergeRpc.Open(gate, version, opened.Branch);
        Require(reopened.Status == MergePlayStatus.Success && prediction.Matches(reopened.Snapshot), "旧存档-操作后重登，状态与本地预测逐字节相同");
    }

    /// <summary>满额签名后的存档上连发 20 批、每批 64 条被拒的领取，记录每批从发送到确认的耗时和写入次数。</summary>
    public static async FTask MeasureBatches(Session gate, long role, string version, string branch, long confirmed, long time)
    {
        const int rounds = 20;
        var saves = await Collection("MergeSaveData", role);
        var elapsed = new List<double>();
        long writes = await Writes(saves);
        for (int round = 0; round < rounds; round++)
        {
            var operations = Enumerable.Range(1, Batch).Select(offset =>
                new Operation(confirmed + round * Batch + offset, time, MergeCommandType.ClaimDayReward, 0, 0)).ToArray();
            var watch = Stopwatch.StartNew();
            using var response = await MergeRpc.SubmitBatch(gate, version, branch, operations);
            elapsed.Add(watch.Elapsed.TotalMilliseconds);
            if (response.Status != MergePlayStatus.Success || response.Sequence != operations[^1].Sequence)
                Require(false, $"整批耗时-第 {round + 1} 批确认");
        }
        writes = await Writes(saves) - writes;
        elapsed.Sort();
        Console.WriteLine($"整批耗时：满额签名后 {Batch} 条一批共 {rounds} 批，从发送到确认中位数 " +
            $"{(elapsed[rounds / 2 - 1] + elapsed[rounds / 2]) / 2:F1} ms，最大 {elapsed[^1]:F1} ms，存档集合写入 {writes} 次");
        Require(writes == rounds, $"满额签名后 {rounds} 批只写档 {rounds} 次");
    }

    /// <summary>角色存档在 MongoDB 里的 BSON 字节数，即 Game 最近一次写档的大小。</summary>
    public static async FTask<int> SaveBytes(long role)
        => (await Save(await Collection("MergeSaveData", role), role)).ToBson().Length;

    // 库名不写死，在隔离库里找含有这个角色 ID 的集合。
    public static async FTask<IMongoCollection<BsonDocument>> Collection(string name, long role)
    {
        var client = new MongoClient(Environment.GetEnvironmentVariable("DGAME_MERGE_TEST_MONGO"));
        foreach (var database in await (await client.ListDatabaseNamesAsync()).ToListAsync())
        {
            var collection = client.GetDatabase(database).GetCollection<BsonDocument>(name);
            if (await collection.Find(new BsonDocument("_id", role)).AnyAsync())
                return collection;
        }
        throw new InvalidOperationException($"隔离库的 {name} 里没有角色 {role}");
    }

    public static async FTask<BsonDocument> Save(IMongoCollection<BsonDocument> saves, long role)
        => await saves.Find(new BsonDocument("_id", role)).FirstAsync();

    // 服务器对这个集合累计执行的写操作数。
    private static async FTask<long> Writes(IMongoCollection<BsonDocument> saves)
    {
        var stats = await saves.Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$collStats", new BsonDocument("latencyStats", new BsonDocument())),
            // 原始结果里 ns 重名，驱动解不开，只取要读的计数。
            new BsonDocument("$project", new BsonDocument("writes", "$latencyStats.writes.ops"))
        }).FirstAsync();
        return stats["writes"].ToInt64();
    }

    // 给集合加校验规则，让不满足的写入由 MongoDB 拒绝；空规则恢复原样。
    private static async FTask Reject(IMongoCollection<BsonDocument> saves, BsonDocument validator)
        => await saves.Database.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "collMod", saves.CollectionNamespace.CollectionName },
            { "validator", validator }
        });

    // 下一次写入照常执行，但回给服务端写关注错误（64 为 WriteConcernTimeout，驱动不自动重试）；只生效一次。
    public static async FTask FailNextWriteAfterApply(IMongoCollection<BsonDocument> saves)
        => await saves.Database.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", new BsonDocument("times", 1) },
            {
                "data", new BsonDocument
                {
                    { "failCommands", new BsonArray { "update" } },
                    { "namespace", saves.CollectionNamespace.FullName },
                    { "writeConcernError", new BsonDocument { { "code", 64 }, { "errmsg", "验收故障点" } } }
                }
            }
        });

    private static CSMergeOperation Encode(Operation item) => MergeCommandEncoder.Encode(item.Sequence, item.LogicalTime,
        MergeCommand.Create(item.Kind, item.A, item.B, item.C, item.Ink));

    public static bool Confirms(G2C_MergeCommandResponse response, IReadOnlyList<Step> steps,
        MergePlayStatus status = MergePlayStatus.Success)
        => MergeConfirmation.Confirms(response, steps.Select(step => step.Rejection), steps.SelectMany(step => step.Events),
            steps[^1].Digest, steps[^1].Operation.Sequence, status);

    private static bool IsBlank(G2C_MergeCommandResponse response, MergePlayStatus status)
        => response is { ErrorCode: 0, Sequence: 0, ExpectedSequence: 0, Rejections.Count: 0, Events.Count: 0, Snapshot: null } &&
            response.Status == status;

    private static void Require(bool condition, string check)
    {
        if (!condition)
            throw new InvalidOperationException($"回执与写档-{check}");
        Console.WriteLine($"PASS 回执与写档-{check}");
    }
}
