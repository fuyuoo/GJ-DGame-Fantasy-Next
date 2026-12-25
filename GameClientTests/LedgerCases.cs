using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 确认账本（spec #109 Q9）：纯内存，“服务器”是另一个 <see cref="MergeGame"/>，按同序号、同时间执行同一批指令得到拒绝码与摘要；
/// 分歧用改写的拒绝码或摘要构造。
/// 棋盘 3×3：格 0、1 是 5，格 3、4 是 7，其余空着。指令 A 合成 5（0→1），B 合成 7（3→4），C 把合成出的 6 移到格 2（1→2），
/// D 把格 3 的 7 移到格 5（与 B 冲突）。
/// </summary>
internal static class LedgerCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(LedgerConfirmsABatchWhenRejectionsAndDigestMatch), LedgerConfirmsABatchWhenRejectionsAndDigestMatch),
        (nameof(LedgerReportsDivergenceOnARejectionMismatch), LedgerReportsDivergenceOnARejectionMismatch),
        (nameof(LedgerReportsDivergenceOnADigestMismatch), LedgerReportsDivergenceOnADigestMismatch),
        (nameof(LedgerKeepsTheBacklogBeyondAMatchingPrefix), LedgerKeepsTheBacklogBeyondAMatchingPrefix),
        (nameof(LedgerDiscardsTheBacklogWhenThePrefixDiffers), LedgerDiscardsTheBacklogWhenThePrefixDiffers),
        (nameof(LedgerDiscardsTheBacklogAfterADivergence), LedgerDiscardsTheBacklogAfterADivergence),
        (nameof(LedgerDiscardsTheBacklogAfterAPermanentRejection), LedgerDiscardsTheBacklogAfterAPermanentRejection),
        (nameof(ResendBackoffGrowsToFifteenSecondsAndResets), ResendBackoffGrowsToFifteenSecondsAndResets),
        (nameof(LedgerDiscardsWhenTheSnapshotIsAheadOfThePending), LedgerDiscardsWhenTheSnapshotIsAheadOfThePending),
        (nameof(LedgerNeedsNoReplayWhenNothingWasPending), LedgerNeedsNoReplayWhenNothingWasPending),
        (nameof(LedgerAdoptsTheFirstSnapshot), LedgerAdoptsTheFirstSnapshot),
        (nameof(LedgerTakesAtMostOneBatch), LedgerTakesAtMostOneBatch),
        (nameof(LedgerRejectsEveryGmCommandOnline), LedgerRejectsEveryGmCommandOnline),
        (nameof(LedgerSendsOneInkPerBatch), LedgerSendsOneInkPerBatch),
        (nameof(LedgerBlocksSubmitAfterDivergenceAndAtTheSequenceCap), LedgerBlocksSubmitAfterDivergenceAndAtTheSequenceCap),
        (nameof(LedgerResumesFromASavedBacklog), LedgerResumesFromASavedBacklog),
        (nameof(LedgerDropsASavedBacklogThatDoesNotMatch), LedgerDropsASavedBacklogThatDoesNotMatch),
        (nameof(LedgerBacklogFilesAreSeparateAndCarryNoAccountName), LedgerBacklogFilesAreSeparateAndCarryNoAccountName),
        (nameof(LedgerBacklogMergesChangesIntoOneSave), LedgerBacklogMergesChangesIntoOneSave),
        (nameof(LedgerBacklogKeepsTheNewestSave), LedgerBacklogKeepsTheNewestSave),
        (nameof(LedgerBacklogRetriesAFailedWriteWhenSavingNow), LedgerBacklogRetriesAFailedWriteWhenSavingNow),
        (nameof(LedgerBacklogKeepsAnUnreadableFileUntilANewCommand), LedgerBacklogKeepsAnUnreadableFileUntilANewCommand),
        (nameof(LedgerBacklogReadRetriesWhileTheFileIsHeld), LedgerBacklogReadRetriesWhileTheFileIsHeld)
    ];

    private static readonly MergeRules s_rules = Build(3, "5N 5N 0E 7N 7N 0E 0E 0E 0E");
    private static readonly MergeCommand A = MergeCommand.Drag(0, 1), B = MergeCommand.Drag(3, 4),
        C = MergeCommand.Drag(1, 2), D = MergeCommand.Drag(3, 5);
    private const long T1 = Fixture.OpeningTime + 1, T2 = Fixture.OpeningTime + 2, T3 = Fixture.OpeningTime + 3;

    /// <summary>服务器一侧：按客户端给的序号和时间执行指令，握手时下发快照、确认序号和摘要。</summary>
    private sealed class Server(MergeRules? rules = null)
    {
        private readonly MergeGame _game = MergeGame.Create(rules ?? s_rules, Fixture.OpeningTime);
        private long _sequence;

        /// <returns>逐条拒绝码和最后一条之后的状态摘要。</returns>
        public (int[] Rejections, string Digest) Execute(params MergePendingCommand[] batch)
        {
            var rejections = batch.Select(item => (int)_game.Submit(item.Command, item.Sequence, item.Time).Rejection).ToArray();
            _sequence = batch[^1].Sequence;
            return (rejections, _game.ComputeStateDigest(_sequence));
        }

        public (bool Replaced, bool NeedsReplay, long LatestTime) Handshake(MergeConfirmationLedger ledger) =>
            ledger.Adopt(_game.Clone(), _sequence, _game.ComputeStateDigest(_sequence));

        public IMergeQuery State => _game.State;
    }

    /// <summary>首次握手后的账本和它的服务器。</summary>
    private static (MergeConfirmationLedger Ledger, Server Server) Opened(MergeRules? rules = null)
    {
        var ledger = new MergeConfirmationLedger(allowGm: false);
        var server = new Server(rules);
        server.Handshake(ledger);
        return (ledger, server);
    }

    private static void Submit(MergeConfirmationLedger ledger, MergeCommand command, long time) =>
        Check.True(ledger.Submit(command, time).Accepted, $"本地接受 {command.Kind} {command.A}→{command.B}");

    /// <summary>从开局按序号 1 起依次执行 <paramref name="commands"/> 得到的状态。</summary>
    private static IMergeQuery Played(params (MergeCommand Command, long Time)[] commands)
    {
        var game = MergeGame.Create(s_rules, Fixture.OpeningTime);
        for (int index = 0; index < commands.Length; index++)
            Check.True(game.Submit(commands[index].Command, index + 1, commands[index].Time).Accepted, $"参照第 {index + 1} 条被接受");
        return game.State;
    }

    private static void SameState(IMergeQuery expected, IMergeQuery actual, string what)
    {
        Check.Sequence(expected.Cells, actual.Cells, $"{what}：格子");
        Check.Sequence(expected.States, actual.States, $"{what}：格子状态");
        Check.Equal(expected.LogicalTime, actual.LogicalTime, $"{what}：逻辑时间");
    }

    /// <summary>内测在线（账本不接受 GM）：每种名字带 Gm 的指令都在预测前被拒，不进待确认。</summary>
    private static void LedgerRejectsEveryGmCommandOnline()
    {
        var (ledger, _) = Opened();
        var kinds = Enum.GetValues<MergeCommandType>().Where(kind => kind.ToString().StartsWith("Gm")).ToArray();
        Check.Sequence([MergeCommandType.GmPutPiece, MergeCommandType.GmStoreReward, MergeCommandType.GmAddAssistStars], kinds, "GM 指令");
        foreach (var kind in kinds)
            Check.Equal(MergeRejection.GmNotAllowed, ledger.Submit(MergeCommand.Create(kind, 1), T1).Rejection, $"{kind} 的提交结果");
        Check.Equal(0, ledger.PendingCount, "没有待确认的指令");
    }

    /// <summary>序号从已确认序号起连续；一批确认一致时出队、推进已确认序号，确认期间新提交的指令留在待确认里排在后面。</summary>
    private static void LedgerConfirmsABatchWhenRejectionsAndDigestMatch()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        Submit(ledger, B, T2);
        var batch = ledger.TakeBatch();
        Check.Sequence([1L, 2L], batch.Select(item => item.Sequence), "序号从 1 连续");
        Check.Sequence([T1, T2], batch.Select(item => item.Time), "带上提交时的逻辑时间");
        Submit(ledger, C, T3);

        var (rejections, digest) = server.Execute(batch);
        Check.True(ledger.Confirm(rejections, digest), "拒绝码和摘要都一致");
        Check.Equal(2L, ledger.ConfirmedSequence, "已确认序号推进到本批最后一条");
        Check.Equal(1, ledger.PendingCount, "只出队本批");
        Check.Sequence([3L], ledger.TakeBatch().Select(item => item.Sequence), "下一批从第 3 条起");
        SameState(Played((A, T1), (B, T2), (C, T3)), ledger.State, "预测含已确认和待确认");
        Check.True(ledger.CanSubmit, "一致后仍可提交");
    }

    /// <summary>服务器对某条的拒绝码与本地重放不同：报告分歧，已确认序号和待确认都不动。</summary>
    private static void LedgerReportsDivergenceOnARejectionMismatch()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        Submit(ledger, B, T2);
        var (rejections, digest) = server.Execute(ledger.TakeBatch());
        rejections[1] = (int)MergeRejection.TargetLocked;

        Check.True(!ledger.Confirm(rejections, digest), "第 2 条拒绝码不同时报告分歧");
        Check.Equal(0L, ledger.ConfirmedSequence, "分歧时不推进已确认序号");
        Check.Equal(2, ledger.PendingCount, "分歧时不出队");
    }

    /// <summary>拒绝码一致而状态摘要不同：同样报告分歧、不推进。</summary>
    private static void LedgerReportsDivergenceOnADigestMismatch()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        var (rejections, _) = server.Execute(ledger.TakeBatch());

        Check.True(!ledger.Confirm(rejections, "bad-digest"), "摘要不同时报告分歧");
        Check.Equal(0L, ledger.ConfirmedSequence, "分歧时不推进已确认序号");
        Check.Equal(1, ledger.PendingCount, "分歧时不出队");
    }

    /// <summary>
    /// 握手快照的序号落在待确认之内且前缀摘要一致（服务器已执行、确认没送达）：出队已确认的部分，保留余下积压，
    /// 预测 = 快照 + 余下积压，最晚指令时间取余下积压最后一条。
    /// </summary>
    private static void LedgerKeepsTheBacklogBeyondAMatchingPrefix()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        Submit(ledger, B, T2);
        Submit(ledger, C, T3);
        server.Execute(ledger.TakeBatch()[..2]);

        var (replaced, needsReplay, latest) = server.Handshake(ledger);
        Check.Equal(false, replaced, "接上原来的预测，界面不用重建");
        Check.Equal(false, needsReplay, "前缀一致时不需要重放");
        Check.Equal(2L, ledger.ConfirmedSequence, "已确认序号取快照的");
        Check.Sequence([3L], ledger.TakeBatch().Select(item => item.Sequence), "只保留快照之后的积压");
        SameState(Played((A, T1), (B, T2), (C, T3)), ledger.State, "预测是快照加余下积压");
        Check.Equal(T3, latest, "最晚指令时间是余下积压最后一条的");
        Check.True(ledger.CanSubmit, "握手后可以提交");
    }

    /// <summary>快照的前缀与本地待确认的执行结果不同：丢弃全部积压，需要重放，预测就是快照。</summary>
    private static void LedgerDiscardsTheBacklogWhenThePrefixDiffers()
    {
        var (ledger, server) = Opened();
        Submit(ledger, B, T1);
        Submit(ledger, A, T2);
        server.Execute(new MergePendingCommand(1, T1, D));

        var (replaced, needsReplay, latest) = server.Handshake(ledger);
        Check.Equal(true, replaced, "整体换成快照");
        Check.Equal(true, needsReplay, "有积压被丢弃时需要重放");
        Check.Equal(0, ledger.PendingCount, "丢弃全部积压");
        Check.Equal(1L, ledger.ConfirmedSequence, "已确认序号取快照的");
        SameState(server.State, ledger.State, "预测就是快照");
        Check.Equal(T1, latest, "最晚指令时间是快照的逻辑时间");
    }

    /// <summary>一批确认报告分歧后，下一次握手即使前缀一致也丢弃全部积压。</summary>
    private static void LedgerDiscardsTheBacklogAfterADivergence()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        Submit(ledger, B, T2);
        var (rejections, _) = server.Execute(ledger.TakeBatch()[..1]);
        Check.True(!ledger.Confirm(rejections, "bad-digest"), "先构造一次分歧");

        var (replaced, needsReplay, _) = server.Handshake(ledger);
        Check.Equal(true, replaced, "整体换成快照");
        Check.Equal(true, needsReplay, "分歧之后需要重放");
        Check.Equal(0, ledger.PendingCount, "前缀一致也丢弃全部积压");
        Check.Equal(1L, ledger.ConfirmedSequence, "已确认序号取快照的");
        SameState(server.State, ledger.State, "预测就是快照");
    }

    /// <summary>服务器永久拒绝积压、什么都没结算：握手前不再接受操作，握手时丢弃全部积压并要求重做，之后从同一序号继续。</summary>
    private static void LedgerDiscardsTheBacklogAfterAPermanentRejection()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        Submit(ledger, B, T2);
        ledger.Abandon();
        Check.True(!ledger.CanSubmit, "握手前不再接受操作");

        var (replaced, needsReplay, _) = server.Handshake(ledger);
        Check.Equal(true, replaced, "整体换成快照");
        Check.Equal(true, needsReplay, "需要重做");
        Check.Equal(0, ledger.PendingCount, "全部积压不再重发");
        SameState(server.State, ledger.State, "预测就是快照");
        Submit(ledger, B, T3);
        Check.Sequence([1L], ledger.TakeBatch().Select(item => item.Sequence), "从同一序号继续");
    }

    /// <summary>存档失败后的自动重发间隔（spec #520）：1、2、4、8、15 秒，之后固定 15 秒，重置后从头算。</summary>
    private static void ResendBackoffGrowsToFifteenSecondsAndResets()
    {
        var backoff = new MergeResendBackoff();
        Check.Sequence([1d, 2d, 4d, 8d, 15d, 15d, 15d], Enumerable.Range(0, 7).Select(_ => backoff.Next().TotalSeconds), "逐次加长，到 15 秒为止");
        backoff.Reset();
        Check.Equal(1d, backoff.Next().TotalSeconds, "重置后从 1 秒算起");
    }

    /// <summary>快照序号超过“已确认 + 待确认”（服务器执行了本机没有的指令）：丢弃全部积压，需要重放。</summary>
    private static void LedgerDiscardsWhenTheSnapshotIsAheadOfThePending()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        server.Execute(new(1, T1, A), new(2, T2, B));

        var (replaced, needsReplay, _) = server.Handshake(ledger);
        Check.Equal(true, replaced, "整体换成快照");
        Check.Equal(true, needsReplay, "快照超前时需要重放");
        Check.Equal(0, ledger.PendingCount, "丢弃全部积压");
        Check.Equal(2L, ledger.ConfirmedSequence, "已确认序号取快照的");
        SameState(server.State, ledger.State, "预测就是快照");
    }

    /// <summary>
    /// 没有积压时换成任何快照都不需要重放，最晚指令时间是快照的逻辑时间；快照与已确认状态相同时原样接上，
    /// 另一设备推进过时整体替换。
    /// </summary>
    private static void LedgerNeedsNoReplayWhenNothingWasPending()
    {
        var (ledger, server) = Opened();
        Check.Equal(false, server.Handshake(ledger).Replaced, "快照没有变化");
        server.Execute(new MergePendingCommand(1, T2, D));

        var (replaced, needsReplay, latest) = server.Handshake(ledger);
        Check.Equal(true, replaced, "快照超前，整体换成快照");
        Check.Equal(false, needsReplay, "没有积压时不需要重放");
        Check.Equal(1L, ledger.ConfirmedSequence, "已确认序号取快照的");
        SameState(server.State, ledger.State, "预测就是快照");
        Check.Equal(T2, latest, "最晚指令时间是快照的逻辑时间");
    }

    /// <summary>首次打开前没有已确认状态、不能提交；第一份快照直接采用，之后的序号接在快照之后。</summary>
    private static void LedgerAdoptsTheFirstSnapshot()
    {
        var ledger = new MergeConfirmationLedger(allowGm: false);
        Check.True(!ledger.CanSubmit, "没有已确认状态时不能提交");
        Check.Equal(null, ledger.State, "没有已确认状态时没有预测");
        var server = new Server();
        server.Execute(new(1, T1, A), new(2, T2, B));

        var (_, needsReplay, latest) = server.Handshake(ledger);
        Check.Equal(false, needsReplay, "首次打开不需要重放");
        Check.Equal(2L, ledger.ConfirmedSequence, "已确认序号取快照的");
        SameState(server.State, ledger.State, "预测就是快照");
        Check.Equal(T2, latest, "最晚指令时间是快照的逻辑时间");
        Check.True(ledger.CanSubmit, "采用快照后可以提交");
        Submit(ledger, C, T3);
        Check.Sequence([3L], ledger.TakeBatch().Select(item => item.Sequence), "下一条序号接在快照之后");
    }

    /// <summary>一批至多 <see cref="MergeGame.MaxCommandsPerBatch"/> 条；确认后下一批取余下的。</summary>
    private static void LedgerTakesAtMostOneBatch()
    {
        var (ledger, server) = Opened();
        int count = MergeGame.MaxCommandsPerBatch + 2;
        for (int index = 0; index < count; index++)
            Submit(ledger, index % 2 == 0 ? MergeCommand.Drag(0, 2) : MergeCommand.Drag(2, 0), T1);

        var first = ledger.TakeBatch();
        Check.Sequence(Enumerable.Range(1, MergeGame.MaxCommandsPerBatch).Select(sequence => (long)sequence),
            first.Select(item => item.Sequence), "第一批是最早的一整批");
        var (rejections, digest) = server.Execute(first);
        Check.True(ledger.Confirm(rejections, digest), "第一批得到确认");
        Check.Sequence([MergeGame.MaxCommandsPerBatch + 1L, MergeGame.MaxCommandsPerBatch + 2L],
            ledger.TakeBatch().Select(item => item.Sequence), "第二批是余下的两条");
    }

    /// <summary>
    /// 前三天各一单（交 5 或 7）、各有一条要签名的日程：积压里三条带笔迹的拍照夹着交付和领取。
    /// 每批遇到第二条带笔迹的就截断，三批按原顺序依次确认后账本清空。
    /// </summary>
    private static void LedgerSendsOneInkPerBatch()
    {
        MergeOrder Order(int id, int piece) => new(id, [new PieceCount(piece, 1)], []);
        var rules = Build(3, "5N 5N 0E 7N 7N 0E 0E 0E 0E",
            orders: [Order(101, Plain), Order(102, Other), Order(103, Other), Order(104, Plain)],
            days: [new(1, [], [101]), new(2, [], [102]), new(3, [], [103]), new(4, [], [104])],
            schedules: [new(1, 1, [1], requiresInk: true), new(2, 2, [1], requiresInk: true), new(3, 3, [1], requiresInk: true)]);
        var (ledger, server) = Opened(rules);
        MergeCommand Photo(int day) => MergeCommand.RecordSchedulePhoto(day, 1, ScheduleInk.Flower);
        var claim = MergeCommand.ClaimDayReward();
        var commands = new[]
        {
            MergeCommand.DeliverOrder(101), Photo(1), claim, MergeCommand.DeliverOrder(102),
            Photo(2), claim, MergeCommand.DeliverOrder(103), Photo(3), claim
        };
        foreach (var command in commands)
            Submit(ledger, command, T1);

        var sent = new List<long[]>();
        while (ledger.PendingCount > 0)
        {
            var batch = ledger.TakeBatch();
            Check.True(batch.Count(item => item.Command.Ink != null) <= ScheduleInk.MaxPerBatch, $"第 {sent.Count + 1} 批至多一条带笔迹");
            var (rejections, digest) = server.Execute(batch);
            Check.True(ledger.Confirm(rejections, digest), $"第 {sent.Count + 1} 批得到确认");
            sent.Add(batch.Select(item => item.Sequence).ToArray());
        }

        Check.Equal("1,2,3,4|5,6,7|8,9", string.Join("|", sent.Select(batch => string.Join(",", batch))),
            "三批按原顺序截断在下一条带笔迹的拍照之前");
        Check.Equal(9L, ledger.ConfirmedSequence, "全部确认");
        Check.Equal(4, server.State.Day, "三次领取换到第 4 天");
        Check.Equal(3, server.State.Photos.Count(photo => photo.Ink != null), "三张照片都带笔迹");
    }

    /// <summary>分歧后到下一次握手前不能提交；下一个序号会超过上限时不能提交。</summary>
    private static void LedgerBlocksSubmitAfterDivergenceAndAtTheSequenceCap()
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        var (rejections, _) = server.Execute(ledger.TakeBatch());
        Check.True(!ledger.Confirm(rejections, "bad-digest"), "先构造一次分歧");
        Check.True(!ledger.CanSubmit, "分歧后不能提交");
        server.Handshake(ledger);
        Check.True(ledger.CanSubmit, "下一次握手后恢复提交");

        var capped = new MergeConfirmationLedger(allowGm: false);
        var near = MergeGame.Create(s_rules, Fixture.OpeningTime);
        long sequence = MergeGame.MaxSequence - 1;
        capped.Adopt(near.Clone(), sequence, near.ComputeStateDigest(sequence));
        Check.True(capped.CanSubmit, "还剩一个序号时可以提交");
        Submit(capped, A, T1);
        Check.Equal(MergeGame.MaxSequence, capped.TakeBatch()[0].Sequence, "最后一个序号是上限");
        Check.True(!capped.CanSubmit, "序号到上限后不能再提交");
    }

    /// <summary>在临时目录里跑，结束后删掉。</summary>
    private static void WithSaveRoot(Action<string> run)
    {
        string root = Path.Combine(Path.GetTempPath(), $"merge-backlog-{Guid.NewGuid():N}");
        try
        {
            run(root);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    private static string PathOf(string root, string account = "player", int server = 1) =>
        MergeBacklogStore.PathOf(root, "test", account, server);

    /// <summary>把现在的积压存到 <paramref name="path"/>。</summary>
    private static void Save(string path, MergeConfirmationLedger ledger)
    {
        var store = new MergeBacklogStore(path);
        store.MarkChanged(ledger);
        store.SaveNow(ledger);
    }

    /// <summary>强退后重新登录：新的账本只有本机文件，读出后和服务器快照握手。</summary>
    private static (MergeConfirmationLedger Ledger, bool NeedsReplay, int? Steps) Relogin(string path, Server server, MergeRules? rules = null)
    {
        var saved = new MergeBacklogStore(path).Read(rules ?? s_rules) ?? throw new CheckFailed("本机没有文件");
        var ledger = new MergeConfirmationLedger(allowGm: false);
        if (saved.Backlog != null)
            ledger.Resume(saved.Backlog);
        Check.True(!ledger.CanSubmit, "核对之前不开放操作");
        bool needsReplay = server.Handshake(ledger).NeedsReplay || saved.Backlog == null;
        return (ledger, needsReplay, saved.Steps);
    }

    /// <summary>
    /// 有积压时存盘、换一个账本接上：服务器没收到、收到一部分、全部收到但确认丢了，都只续发余下的，序号、时间和笔迹原样。
    /// </summary>
    private static void LedgerResumesFromASavedBacklog() => WithSaveRoot(root =>
    {
        foreach (int processed in new[] { 0, 2, 3 })
        {
            var (ledger, server) = Opened();
            Submit(ledger, A, T1);
            var (rejections, digest) = server.Execute(ledger.TakeBatch());
            Check.True(ledger.Confirm(rejections, digest), "第 1 步已确认");
            Submit(ledger, B, T2);
            Submit(ledger, C, T2);
            Submit(ledger, MergeCommand.Drag(2, 0), T3);
            string path = PathOf(root);
            Save(path, ledger);
            if (processed > 0)
                server.Execute(ledger.TakeBatch()[..processed]);

            var (resumed, needsReplay, steps) = Relogin(path, server);
            string what = $"服务器已处理 {processed} 步";
            Check.Equal(false, needsReplay, $"{what}：不用重做");
            Check.Equal(3, steps, $"{what}：文件里有 3 步");
            Check.Sequence(ledger.TakeBatch()[processed..], resumed.TakeBatch(), $"{what}：只续发余下的，序号、时间和参数不变");
            Check.Equal(1L + processed, resumed.ConfirmedSequence, $"{what}：确认点取服务器的");
            SameState(ledger.State, resumed.State, $"{what}：棋盘与强退前相同");
        }

        // 带笔迹的拍照原样写进文件、原样读出。
        MergeOrder order = new(101, [new PieceCount(Plain, 1)], []);
        var rules = Build(3, "5N 5N 0E 7N 7N 0E 0E 0E 0E", orders: [order, new(102, [new PieceCount(Other, 1)], [])],
            days: [new(1, [], [101]), new(2, [], [102])],
            schedules: [new(1, 1, [1], requiresInk: true)]);
        var (signed, signedServer) = Opened(rules);
        Submit(signed, MergeCommand.DeliverOrder(101), T1);
        Submit(signed, MergeCommand.RecordSchedulePhoto(1, 1, Drawing()), T2);
        Save(PathOf(root, "signed"), signed);
        var restored = Relogin(PathOf(root, "signed"), signedServer, rules).Ledger;
        Check.Sequence(signed.TakeBatch(), restored.TakeBatch(), "拍照指令连同笔迹不变");
        Check.True(restored.TakeBatch()[1].Command.Ink.Equals(Drawing()), "笔迹字节不变");
    });

    private static ScheduleInk Drawing()
    {
        var stroke = new ScheduleInk.Stroke(1);
        stroke.Points.Add(new(10, 20));
        stroke.Points.Add(new(30, 40));
        return ScheduleInk.Create([stroke]);
    }

    /// <summary>另一设备已推进、玩法版本不同、文件截断或损坏：整体放弃，进度就是服务器的，尽量给出要重做的步数。</summary>
    private static void LedgerDropsASavedBacklogThatDoesNotMatch() => WithSaveRoot(root =>
    {
        string path = PathOf(root);
        void SaveThreeSteps()
        {
            var ledger = Opened().Ledger;
            Submit(ledger, A, T1);
            Submit(ledger, B, T2);
            Submit(ledger, C, T3);
            Save(path, ledger);
        }

        void AssertDropped(Server server, int? steps, string what, MergeRules? rules = null)
        {
            var (ledger, needsReplay, saved) = Relogin(path, server, rules);
            Check.Equal(true, needsReplay, $"{what}：需要重做");
            Check.Equal(steps, saved, $"{what}：要重做的步数");
            Check.Equal(0, ledger.PendingCount, $"{what}：一步都不发");
            SameState(server.State, ledger.State, $"{what}：进度就是服务器的");
            Check.True(ledger.CanSubmit, $"{what}：可以接着玩");
        }

        SaveThreeSteps();
        var ahead = new Server();
        ahead.Execute(new MergePendingCommand(1, T1, D));
        AssertDropped(ahead, 3, "另一设备做了别的操作");
        ahead = new Server();
        ahead.Execute(new(1, T1, A), new(2, T2, B), new(3, T3, C), new(4, T3, MergeCommand.Drag(2, 0)));
        AssertDropped(ahead, 3, "服务器比本机还多一步");
        var otherRules = Build(3, "5N 5N 0E 7N 7N 0E 0E 0E 7N");
        Check.True(otherRules.PlayVersion != s_rules.PlayVersion, "两套规则的玩法版本不同");
        AssertDropped(new Server(otherRules), 3, "玩法版本不同", otherRules);

        byte[] whole = File.ReadAllBytes(path);
        byte[] damaged = (byte[])whole.Clone();
        damaged[^40] ^= 1;
        File.WriteAllBytes(path, damaged);
        AssertDropped(new Server(), 3, "内容损坏");
        File.WriteAllBytes(path, whole[..^1]);
        AssertDropped(new Server(), 3, "尾部截断");
        foreach (int length in new[] { 0, 3, 20 })
        {
            File.WriteAllBytes(path, whole[..length]);
            AssertDropped(new Server(), null, $"只剩 {length} 字节");
        }
        // 每个截断位置都不能崩溃，也不能当成完整文件。
        for (int length = 0; length < whole.Length; length++)
        {
            File.WriteAllBytes(path, whole[..length]);
            Check.True(new MergeBacklogStore(path).Read(s_rules)!.Value.Backlog == null, $"截断到 {length} 字节时不接续");
        }
    });

    /// <summary>环境、区服、账号不同就是不同的文件；路径和内容都没有明文账号名；撤销只删这个账号的。</summary>
    private static void LedgerBacklogFilesAreSeparateAndCarryNoAccountName() => WithSaveRoot(root =>
    {
        const string account = "someone_1";
        var ledger = Opened().Ledger;
        Submit(ledger, A, T1);
        string[] mine = [PathOf(root, account), PathOf(root, account, server: 2)];
        string[] others = [PathOf(root, "someone_2"), MergeBacklogStore.PathOf(root, "other", account, 1)];
        string[] all = [.. mine, .. others];
        Check.Equal(4, all.Distinct().Count(), "四个文件各不相同");
        foreach (string path in all)
        {
            Save(path, ledger);
            Check.True(!path.Contains(account) && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(account),
                "没有明文账号名");
        }

        MergeBacklogStore.DeleteAccount(root, "test", account);
        Check.True(!mine.Any(File.Exists), "删掉这个账号在各区服的文件");
        Check.True(others.All(File.Exists), "别的账号和环境不受影响");
    });

    /// <summary>积压没变过不写，变过多次合并成一次；全部确认后写的是删文件，没有文件时不用删。</summary>
    private static void LedgerBacklogMergesChangesIntoOneSave() => WithSaveRoot(root =>
    {
        var (ledger, server) = Opened();
        var store = new MergeBacklogStore(PathOf(root));
        store.MarkChanged(ledger);
        Check.True(store.TakeWrite(ledger) == null, "没有积压也没有文件：不写");
        Submit(ledger, A, T1);
        store.MarkChanged(ledger);
        Submit(ledger, B, T2);
        store.MarkChanged(ledger);
        var write = store.TakeWrite(ledger);
        Check.True(store.TakeWrite(ledger) == null, "两次变化只取出一份");
        Submit(ledger, C, T3);
        write();
        Check.Equal(2, store.Read(s_rules)?.Steps, "写的是取出那一刻的积压");

        store.MarkChanged(ledger);
        var (rejections, digest) = server.Execute(ledger.TakeBatch());
        Check.True(ledger.Confirm(rejections, digest), "全部确认");
        store.MarkChanged(ledger);
        store.TakeWrite(ledger)();
        Check.Equal(null, store.Read(s_rules)?.Steps, "全部确认后删掉文件");
        store.MarkChanged(ledger);
        Check.True(store.TakeWrite(ledger) == null, "文件已删，不用再删");
    });

    /// <summary>后台迟到的旧内容不覆盖新的；没有积压时删掉文件，迟到的写入不会让它复现。</summary>
    private static void LedgerBacklogKeepsTheNewestSave() => WithSaveRoot(root =>
    {
        var (ledger, server) = Opened();
        var store = new MergeBacklogStore(PathOf(root));
        Submit(ledger, A, T1);
        store.MarkChanged(ledger);
        var late = store.TakeWrite(ledger);
        Submit(ledger, B, T2);
        store.MarkChanged(ledger);
        store.TakeWrite(ledger)();
        late();
        Check.Equal(2, store.Read(s_rules)?.Steps, "留下新的一份");

        // 后台那份还没写完就切后台：当场写一遍，后台那份随后作废。
        Submit(ledger, C, T3);
        store.MarkChanged(ledger);
        late = store.TakeWrite(ledger);
        store.SaveNow(ledger);
        Check.Equal(3, store.Read(s_rules)?.Steps, "切后台时当场写完");
        var (rejections, digest) = server.Execute(ledger.TakeBatch());
        Check.True(ledger.Confirm(rejections, digest), "全部确认");
        store.MarkChanged(ledger);
        store.SaveNow(ledger);
        late();
        Check.Equal(null, store.Read(s_rules)?.Steps, "文件已删，不复现");
    });

    /// <summary>写不进、删不掉时报错，积压不变就不再试；切后台时即使积压没变也重做一遍。</summary>
    private static void LedgerBacklogRetriesAFailedWriteWhenSavingNow() => WithSaveRoot(root =>
    {
        var (ledger, server) = Opened();
        string path = PathOf(root), directory = Path.GetDirectoryName(path)!;
        var store = new MergeBacklogStore(path);
        Directory.CreateDirectory(root);
        File.WriteAllText(directory, "占住目录名");
        Submit(ledger, A, T1);
        store.MarkChanged(ledger);
        Check.True(Fails(store.TakeWrite(ledger)), "写不进时报错");
        Check.True(store.TakeWrite(ledger) == null, "积压没变，后台不再试");
        File.Delete(directory);
        store.SaveNow(ledger);
        Check.Equal(1, store.Read(s_rules)?.Steps, "切后台时补写");
        File.Delete(path);
        store.SaveNow(ledger);
        Check.True(!File.Exists(path), "已写完，不重复写");

        Submit(ledger, B, T2);
        store.MarkChanged(ledger);
        store.SaveNow(ledger);
        var (rejections, digest) = server.Execute(ledger.TakeBatch());
        Check.True(ledger.Confirm(rejections, digest), "全部确认");
        store.MarkChanged(ledger);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Check.True(Fails(store.TakeWrite(ledger)), "删不掉时报错");
        store.SaveNow(ledger);
        Check.True(!File.Exists(path), "切后台时补删");
    });

    /// <summary>登录时文件一直读不出：玩家有新操作之前不删也不覆盖；有了新操作，照常覆盖，或在确认后删掉。</summary>
    private static void LedgerBacklogKeepsAnUnreadableFileUntilANewCommand() => WithSaveRoot(root =>
    {
        foreach (bool confirmedBeforeSaving in new[] { false, true })
        {
            string path = PathOf(root);
            var old = Opened().Ledger;
            Submit(old, A, T1);
            Submit(old, B, T2);
            Save(path, old);
            byte[] whole = File.ReadAllBytes(path);

            var (ledger, server) = Opened();
            var store = new MergeBacklogStore(path);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Check.True(Fails(() => store.ReadAsync(s_rules, () => Task.CompletedTask).GetAwaiter().GetResult()), "读不出");
            store.MarkChanged(ledger);
            Check.True(store.TakeWrite(ledger) == null, "没有新操作：后台不写");
            store.MarkChanged(ledger);
            store.SaveNow(ledger);
            Check.Sequence(whole, File.ReadAllBytes(path), "没有新操作：切后台也不动文件");

            Submit(ledger, A, T1);
            store.MarkChanged(ledger);
            if (confirmedBeforeSaving)
            {
                var (rejections, digest) = server.Execute(ledger.TakeBatch());
                Check.True(ledger.Confirm(rejections, digest), "还没存就全部确认");
                store.MarkChanged(ledger);
            }
            store.TakeWrite(ledger)();
            Check.Equal(confirmedBeforeSaving ? null : 1, store.Read(s_rules)?.Steps, "有新操作后覆盖，已全部确认的删掉");
        }

        // 读得出的旧文件归这次登录管：积压没接上时删掉。
        var dropped = Opened().Ledger;
        Submit(dropped, A, T1);
        Save(PathOf(root), dropped);
        var readable = new MergeBacklogStore(PathOf(root));
        Check.Equal(1, readable.ReadAsync(s_rules, () => Task.CompletedTask).GetAwaiter().GetResult()?.Steps, "读得出");
        var fresh = Opened().Ledger;
        readable.MarkChanged(fresh);
        readable.TakeWrite(fresh)();
        Check.True(!File.Exists(PathOf(root)), "没有积压时删掉旧文件");
    });

    private static bool Fails(Action run)
    {
        try
        {
            run();
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>文件被占用时等一会再读：放开后读出全部积压并接上；一直占用时报读不出，文件原样留着，之后仍能读。损坏的不重试。</summary>
    private static void LedgerBacklogReadRetriesWhileTheFileIsHeld() => WithSaveRoot(root =>
    {
        var (ledger, server) = Opened();
        Submit(ledger, A, T1);
        Submit(ledger, B, T2);
        string path = PathOf(root);
        Save(path, ledger);
        byte[] whole = File.ReadAllBytes(path);

        // 占住文件，等过 released 次后放开。
        (MergeSavedBacklog? Saved, bool Failed, int Waits) ReadWhileHeld(int released)
        {
            int waits = 0;
            using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            try
            {
                var saved = new MergeBacklogStore(path).ReadAsync(s_rules, () =>
                {
                    if (++waits == released)
                        held.Dispose();
                    return Task.CompletedTask;
                }).GetAwaiter().GetResult();
                return (saved, false, waits);
            }
            catch (IOException)
            {
                return (null, true, waits);
            }
        }

        var (_, failed, waited) = ReadWhileHeld(released: int.MaxValue);
        Check.True(failed, "一直占用：读不出，不当成损坏");
        Check.Equal(4, waited, "一直占用：重试 4 次后放弃");
        Check.Sequence(whole, File.ReadAllBytes(path), "一直占用：文件原样留着");

        var (saved, _, waits) = ReadWhileHeld(released: 1);
        Check.Equal(1, waits, "第一次读不出，第二次读出");
        var resumed = new MergeConfirmationLedger(allowGm: false);
        resumed.Resume(saved?.Backlog ?? throw new CheckFailed("没有读出积压"));
        Check.Equal(false, server.Handshake(resumed).NeedsReplay, "照常接上");
        Check.Sequence(ledger.TakeBatch(), resumed.TakeBatch(), "全部续发");

        File.WriteAllBytes(path, whole[..^1]);
        var damaged = new MergeBacklogStore(path).ReadAsync(s_rules, () => throw new CheckFailed("损坏的不重试")).GetAwaiter().GetResult();
        Check.True(damaged is { Backlog: null, Steps: 2 }, "损坏的照旧放弃，给出步数");
    });
}
