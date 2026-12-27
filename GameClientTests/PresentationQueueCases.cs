using DGame.SharedGameplay;
using GameLogic;

/// <summary>
/// 表现任务队列的回调契约（spec #109 Q5）与夹具冒烟。队列用例直接驱动 <see cref="MergePresentationQueue"/>：
/// 手写事件入队，由假界面的表现手动落地、完成，只看落地回调、锁格和未落地收益。
/// </summary>
internal static class PresentationQueueCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(EveryEventKindHasAPresentationClass), EveryEventKindHasAPresentationClass),
        (nameof(EveryEventKindMergesItsRefresh), EveryEventKindMergesItsRefresh),
        (nameof(ToolEventsLockTheirCellsAndCountTheDepot), ToolEventsLockTheirCellsAndCountTheDepot),
        (nameof(FaultedPresentationLandsTheRestAndUnlocks), FaultedPresentationLandsTheRestAndUnlocks),
        (nameof(LandingFailureOnCompletionLandsTheRestAndUnlocks), LandingFailureOnCompletionLandsTheRestAndUnlocks),
        (nameof(RefreshFailureOnFinishStillStartsTheSuccessor), RefreshFailureOnFinishStillStartsTheSuccessor),
        (nameof(CallbacksAfterSkipAreIgnored), CallbacksAfterSkipAreIgnored),
        (nameof(SameCellSuccessorStartsWhenTheEarlierTaskCompletes), SameCellSuccessorStartsWhenTheEarlierTaskCompletes),
        (nameof(MaskBatchPlaysTogetherAndUnlocksCellByCell), MaskBatchPlaysTogetherAndUnlocksCellByCell),
        (nameof(FaultInAMaskBatchLandsTheRestAndIgnoresTheOthers), FaultInAMaskBatchLandsTheRestAndIgnoresTheOthers),
        (nameof(AssistGiftsLockTheirCellsAndCountTowardsTheDepot), AssistGiftsLockTheirCellsAndCountTowardsTheDepot),
        (nameof(MergeShowsTheOldPiecesUntilItLands), MergeShowsTheOldPiecesUntilItLands)
    ];

    /// <summary>
    /// 应援礼盒：打开礼盒不等表现；发到棋盘的一件锁住落点格，进临时奖励仓的计入未落地件数，落地后才减。
    /// </summary>
    private static void AssistGiftsLockTheirCellsAndCountTowardsTheDepot()
    {
        var probe = new QueueProbe();
        probe.Enqueue(new MergeEvent(MergeEventKind.AssistBoxOpened, -1, -1, 0, 1), new MergeEvent(MergeEventKind.AssistGiftGiven, -1, 3, 5, 0),
            new MergeEvent(MergeEventKind.AssistGiftGiven, -1, -1, 7, 1));
        Check.True(probe.Queue.IsLocked(3), "落点格锁定");
        Check.Equal(1, probe.Queue.PendingDepot, "落地前未落地临时奖励仓件数");

        probe.View.CompleteAll();
        Check.Equal(3, probe.Landed.Count, "落地的事件数");
        Check.True(probe.Queue.Idle && !probe.Queue.IsLocked(3), "播完后解锁");
        Check.Equal(0, probe.Queue.PendingDepot, "播完后未落地临时奖励仓件数");
    }

    /// <summary>遍历全部事件类型：都有表现分类（不抛），变化的格子不为负。</summary>
    private static void EveryEventKindHasAPresentationClass()
    {
        foreach (var kind in Enum.GetValues<MergeEventKind>())
        {
            var cells = MergePresentationQueue.ChangedCells(new MergeEvent(kind, 0, 1, 1, 1));
            Check.True(cells.All(cell => cell >= 0), $"{kind} 的变化格子有负数：[{string.Join(", ", cells)}]");
        }
    }

    /// <summary>
    /// 每种事件的重算合并（spec #708「重算怎么合并」）：入队的重算是否并进开始播放、任务结束的重算是否并进落地。
    /// 一条事件单独入队后播完，看队列在什么时候刷新：入队的重算没并掉时先刷新再开始播放；
    /// 任务结束的重算并进落地时，落地的那次刷新已经没有任务。
    /// </summary>
    private static void EveryEventKindMergesItsRefresh()
    {
        var table = new Dictionary<MergeEventKind, (bool IntoStart, bool IntoLanding)>
        {
            [MergeEventKind.PieceMoved] = (false, false),
            [MergeEventKind.PiecesSwapped] = (false, false),
            [MergeEventKind.PiecesMerged] = (true, false),
            [MergeEventKind.CellStateChanged] = (false, false),
            [MergeEventKind.ResourceChanged] = (false, false),
            [MergeEventKind.RewardStored] = (false, false),
            [MergeEventKind.PieceSpawned] = (false, true),
            [MergeEventKind.BubbleReleased] = (false, false),
            [MergeEventKind.BubblePopped] = (false, false),
            [MergeEventKind.PieceCollected] = (false, false),
            [MergeEventKind.RewardClaimed] = (false, false),
            [MergeEventKind.EmitterDepleted] = (false, true),
            [MergeEventKind.ChargeSkipped] = (false, false),
            [MergeEventKind.PieceDisposed] = (false, false),
            [MergeEventKind.PieceRestored] = (false, false),
            [MergeEventKind.PieceStored] = (false, false),
            [MergeEventKind.PieceTaken] = (false, false),
            [MergeEventKind.BagExpanded] = (false, false),
            [MergeEventKind.PieceDelivered] = (true, false),
            [MergeEventKind.OrderDelivered] = (false, false),
            [MergeEventKind.DayRewardReady] = (false, false),
            [MergeEventKind.DayAdvanced] = (false, false),
            [MergeEventKind.ShelfRefreshed] = (false, false),
            [MergeEventKind.SchedulePhotoRecorded] = (false, false),
            [MergeEventKind.AllDaysCompleted] = (false, false),
            [MergeEventKind.ToolUsed] = (false, false),
            [MergeEventKind.SecondToolUsed] = (false, false),
            [MergeEventKind.ToolMerged] = (false, false),
            [MergeEventKind.PieceSwept] = (false, false),
            [MergeEventKind.ToolProduced] = (false, false),
            [MergeEventKind.ButterflyFilled] = (false, false),
            [MergeEventKind.PartyStarted] = (false, false),
            [MergeEventKind.PartyPieceUpgraded] = (false, false),
            [MergeEventKind.AssistStarAdded] = (false, false),
            [MergeEventKind.AssistBoxOpened] = (false, false),
            [MergeEventKind.AssistGiftGiven] = (false, false)
        };
        Check.Sequence(Enum.GetValues<MergeEventKind>().Order(), table.Keys.Order(), "表里列出的事件类型");

        // 资源变化取收益：花费不播放，不会是第一条要播放的事件。
        var rows = table.Select(row => (row.Key, Source: 0, Target: 1, row.Value)).Concat(
        [
            // 同一种事件不涉及棋盘格的写法：从背包交付，进临时奖励仓。
            (MergeEventKind.PieceDelivered, -1, 1, (true, false)),
            (MergeEventKind.ToolProduced, 0, -1, (false, false)),
            (MergeEventKind.ButterflyFilled, 0, -1, (false, false)),
            (MergeEventKind.AssistGiftGiven, 0, -1, (false, false))
        ]);
        var wrong = new List<string>();
        foreach (var (kind, source, target, expected) in rows)
        {
            var probe = new QueueProbe();
            probe.View.Render(new MergeBoardViewData());
            probe.Enqueue(new MergeEvent(kind, source, target, 1, 1));
            probe.View.CompleteAll();
            var actual = (probe.RefreshLog.First().Plays > 0, probe.RefreshLog.First(refresh => refresh.Landed > 0).Idle);
            if (actual != expected)
                wrong.Add($"{kind}（{source} → {target}）期望 {expected}，实际 {actual}");
        }
        Check.True(wrong.Count == 0, $"（并进开始播放，并进落地）不符：{string.Join("；", wrong)}");
    }

    /// <summary>
    /// 道具的六种事件：用掉的道具、卷入的棋子锁所在的格，合成锁两格，产物和蝴蝶补件锁落点格，只作落点或来源的格不锁；
    /// 进临时奖励仓的各记一件未落地。
    /// </summary>
    private static void ToolEventsLockTheirCellsAndCountTheDepot()
    {
        var probe = new QueueProbe();
        probe.Enqueue(new MergeEvent(MergeEventKind.ToolUsed, 0, 8, 90, (int)MergeToolEffect.TwinWind),
            new MergeEvent(MergeEventKind.SecondToolUsed, 1, 8, 90, 0),
            new MergeEvent(MergeEventKind.ToolMerged, 2, 3, 7, 1),
            new MergeEvent(MergeEventKind.PieceSwept, 4, 4, 5, 1),
            new MergeEvent(MergeEventKind.ToolProduced, -1, 5, 7, 0),
            new MergeEvent(MergeEventKind.ToolProduced, -1, -1, 7, 1),
            new MergeEvent(MergeEventKind.ButterflyFilled, 8, 6, 7, 101),
            new MergeEvent(MergeEventKind.ButterflyFilled, 8, -1, 7, 101));
        Check.Sequence([0, 1, 2, 3, 4, 5, 6], Enumerable.Range(0, 9).Where(probe.Queue.IsLocked), "播放中锁定的格子");
        Check.Equal(2, probe.Queue.PendingDepot, "落地前未落地临时奖励仓件数");
        probe.View.Plays.Single().Complete(faulted: true);
        Check.True(probe.Queue.Idle, "任务结束");
        Check.Equal(0, probe.Queue.PendingDepot, "落地后未落地临时奖励仓件数");
    }

    /// <summary>表现以“出错”完成：本任务剩余事件直接落地（已落地的不重复、花费不落地），格子解锁，未落地收益清零。</summary>
    private static void FaultedPresentationLandsTheRestAndUnlocks()
    {
        var probe = new QueueProbe();
        var merge = Merged(0, 1);
        var gain = Resource(RewardType.Gold, 5);
        var stored = new MergeEvent(MergeEventKind.RewardStored, -1, -1, 7, 2);
        probe.Enqueue(merge, Resource(RewardType.Gold, -3), gain, stored);
        Check.True(probe.Queue.IsLocked(0) && probe.Queue.IsLocked(1), "播放中合成的两格锁定");
        Check.Equal(5, probe.Queue.PendingGain(RewardType.Gold), "落地前未落地金币");
        Check.Equal(2, probe.Queue.PendingDepot, "落地前未落地临时奖励仓件数");

        var play = probe.View.Plays.Single();
        play.Land();
        play.Complete(faulted: true);

        Check.Sequence(Texts(merge, gain, stored), Texts(probe.Landed), "落地的事件");
        Check.Equal(1, probe.View.Plays.Count, "出错后不再播放剩余事件");
        Check.True(probe.Queue.Idle && !probe.Queue.IsLocked(0) && !probe.Queue.IsLocked(1), "出错后任务结束、格子解锁");
        Check.Equal(0, probe.Queue.PendingGain(RewardType.Gold), "出错后未落地金币");
        Check.Equal(0, probe.Queue.PendingDepot, "出错后未落地临时奖励仓件数");
    }

    /// <summary>
    /// 表现正常播完、由队列补落地时落地回调出错：异常照旧抛出，本任务剩余事件直接落地（花费不落地），
    /// 任务结束、格子解锁、未落地收益清零，等它的同格任务开始。
    /// </summary>
    private static void LandingFailureOnCompletionLandsTheRestAndUnlocks()
    {
        var probe = new QueueProbe();
        var merge = Merged(0, 1);
        var gain = Resource(RewardType.Gold, 5);
        var stored = new MergeEvent(MergeEventKind.RewardStored, -1, -1, 7, 2);
        var respawn = Spawned(1, 3);
        probe.Enqueue(merge, Resource(RewardType.Gold, -3), gain, stored);
        probe.Enqueue(respawn);
        Check.Equal(1, probe.View.Plays.Count, "同格后继任务等更早的任务");

        probe.FailNextLanding = true;
        ExpectProbeFailure(() => probe.View.Plays[0].Complete(), "完成时落地出错");

        Check.Sequence(Texts(merge, gain, stored), Texts(probe.Landed), "落地的事件");
        Check.True(!probe.Queue.IsLocked(0), "出错的任务结束、格子解锁");
        Check.Equal(0, probe.Queue.PendingGain(RewardType.Gold), "出错后未落地金币");
        Check.Equal(0, probe.Queue.PendingDepot, "出错后未落地临时奖励仓件数");
        Check.Sequence(Texts(merge, respawn), Texts(probe.View.Plays.Select(play => play.Event)), "同格后继任务已开始");

        probe.View.Plays[1].Complete();
        Check.Sequence(Texts(merge, gain, stored, respawn), Texts(probe.Landed), "后继任务落地的事件");
        Check.True(probe.Queue.Idle && !probe.Queue.IsLocked(1), "全部播完、格子解锁");
    }

    /// <summary>任务结束时刷新出错：异常照旧抛出，任务已解锁，等它的同格任务照样开始。</summary>
    private static void RefreshFailureOnFinishStillStartsTheSuccessor()
    {
        var probe = new QueueProbe();
        var spawn = Spawned(1, 1);
        var deliver = Delivered(1);
        probe.Enqueue(spawn);
        probe.Enqueue(deliver);
        Check.Equal(1, probe.View.Plays.Count, "同格后继任务等更早的任务");

        probe.FailNextRefresh = true;
        ExpectProbeFailure(() => probe.View.Plays[0].Complete(), "任务结束时刷新出错");

        Check.Sequence(Texts(spawn, deliver), Texts(probe.View.Plays.Select(play => play.Event)), "同格后继任务已开始");
        Check.Sequence(Texts(spawn), Texts(probe.Landed), "更早的任务已落地");

        probe.View.Plays[1].Complete();
        Check.Sequence(Texts(spawn, deliver), Texts(probe.Landed), "后继任务落地的事件");
        Check.True(probe.Queue.Idle && !probe.Queue.IsLocked(1), "全部播完、格子解锁");
    }

    /// <summary><see cref="MergePresentationQueue.Skip"/> 之后旧任务的落地与完成回调不落地、不刷新、不开始排在后面的任务，也不影响新任务。</summary>
    private static void CallbacksAfterSkipAreIgnored()
    {
        var probe = new QueueProbe();
        probe.Enqueue(Merged(0, 1));
        probe.Enqueue(Delivered(1));
        var old = probe.View.Plays.Single();

        probe.Queue.Skip();
        int refreshes = probe.Refreshes;
        old.Land();
        old.Complete();
        Check.Equal(0, probe.Landed.Count, "Skip 后旧回调落地的事件数");
        Check.Equal(refreshes, probe.Refreshes, "Skip 后旧回调引起的刷新");
        Check.Equal(1, probe.View.Plays.Count, "Skip 后排队的同格任务不开始");
        Check.True(probe.Queue.Idle, "Skip 后没有任务");

        var merge = Merged(0, 1);
        probe.Enqueue(merge);
        var current = probe.View.Plays[^1];
        old.Land();
        old.Complete(faulted: true);
        Check.Equal(0, probe.Landed.Count, "旧回调不落地新任务");
        Check.True(probe.Queue.IsLocked(1), "旧回调不结束新任务");

        current.Complete();
        Check.Sequence(Texts(merge), Texts(probe.Landed), "新任务落地的事件");
        Check.True(probe.Queue.Idle, "新任务播完");
    }

    /// <summary>
    /// 同格的后继任务在更早任务完成的同一次调用里开始；不同格的任务并行。
    /// 假界面改为立即完成后，同格链上的任务在一次调用里依次播完，每条事件只落地一次、按提交顺序。
    /// </summary>
    private static void SameCellSuccessorStartsWhenTheEarlierTaskCompletes()
    {
        var probe = new QueueProbe();
        var spawn = Spawned(1, 1);
        var deliver = Delivered(1);
        var gain = Resource(RewardType.Gold, 4);
        var other = Spawned(2, 5);
        var respawn = Spawned(1, 3);
        probe.Enqueue(spawn);
        probe.Enqueue(deliver, Resource(RewardType.Stamina, -1), gain);
        probe.Enqueue(other);
        probe.Enqueue(respawn);
        Check.Sequence(Texts(spawn, other), Texts(probe.View.Plays.Select(play => play.Event)), "入队后开始播放的事件");

        probe.View.Plays[0].Complete();
        Check.Sequence(Texts(spawn, other, deliver), Texts(probe.View.Plays.Select(play => play.Event)),
            "更早任务完成的同一次调用里开始的事件");
        Check.Sequence(Texts(spawn), Texts(probe.Landed), "没有手动落地的事件在完成时落地");

        probe.View.CompletesAtOnce = true;
        probe.View.Plays[2].Complete();
        Check.Sequence(Texts(spawn, deliver, gain, respawn), Texts(probe.Landed), "立即完成时同格链上落地的事件");
        Check.True(!probe.Queue.IsLocked(1) && probe.Queue.IsLocked(2), "同格链播完解锁，不同格的任务仍在播");

        var last = Spawned(1, 4);
        probe.Enqueue(last);
        Check.Sequence(Texts(spawn, deliver, gain, respawn, last), Texts(probe.Landed), "立即完成时新入队任务直接落地");

        probe.View.Plays[1].Complete();
        Check.Sequence(Texts(spawn, deliver, gain, respawn, last, other), Texts(probe.Landed), "全部落地的事件");
        Check.True(probe.Queue.Idle, "全部播完");
    }

    /// <summary>
    /// 同一任务里连续的遮罩变化（换天一次解开多格）在同一次调用里全部开始，同时翻开；每格各自落地，
    /// 自己那条播完、且本任务后面没有事件再涉及它时解锁，等它的同格任务随即开始。乱序完成也每条只落地一次，
    /// 整批播完才播下一条事件。
    /// </summary>
    private static void MaskBatchPlaysTogetherAndUnlocksCellByCell()
    {
        var probe = new QueueProbe();
        var gain = Resource(RewardType.Gold, 5);
        var masks = new[] { Unmasked(2), Unmasked(3), Unmasked(4) };
        var spawn = Spawned(4, 7);
        var successor = Spawned(3, 8);
        probe.Enqueue([gain, .. masks, spawn]);
        probe.Enqueue(successor);
        Check.Sequence(Texts(gain), Texts(probe.View.Plays.Select(play => play.Event)), "遮罩前的事件先播");

        probe.View.Plays[0].Complete();
        Check.Sequence(Texts([gain, .. masks]), Texts(probe.View.Plays.Select(play => play.Event)),
            "上一条播完的同一次调用里整批遮罩全部开始");
        Check.True(masks.All(mask => probe.Queue.IsLocked(mask.Target)), "翻开期间三格都锁定");

        probe.View.Plays[2].Complete();
        Check.Sequence(Texts(gain, masks[1]), Texts(probe.Landed), "先播完的一格只落地自己");
        Check.Sequence(Texts(successor), Texts(probe.View.Pending.Skip(2).Select(play => play.Event)),
            "先播完的一格解锁，它的同格后继任务随即开始");
        Check.True(probe.Queue.IsLocked(2) && probe.Queue.IsLocked(4), "同批其余格仍锁");

        probe.View.Plays[^1].Complete();
        Check.True(!probe.Queue.IsLocked(3) && probe.Queue.IsLocked(2) && probe.Queue.IsLocked(4),
            "后继任务播完，先翻开的一格解锁，其余仍锁");

        probe.View.Plays[1].Land();
        probe.View.Plays[1].Complete();
        Check.Sequence(Texts(gain, masks[1], successor, masks[0]), Texts(probe.Landed), "乱序完成的一格落地一次");
        Check.True(!probe.Queue.IsLocked(2) && probe.Queue.IsLocked(4), "第二格播完解锁");

        probe.View.Plays[3].Complete();
        Check.Sequence(Texts(gain, masks[1], successor, masks[0], masks[2]), Texts(probe.Landed), "整批落地的事件");
        Check.True(probe.Queue.IsLocked(4), "本任务后面的事件还涉及的格子不解锁");
        Check.Sequence(Texts(spawn), Texts(probe.View.Pending.Select(play => play.Event)), "整批播完才播下一条事件");

        probe.View.Pending.Single().Complete();
        Check.Sequence(Texts(gain, masks[1], successor, masks[0], masks[2], spawn), Texts(probe.Landed),
            "全部事件各落地一次");
        Check.True(probe.Queue.Idle && !probe.Queue.IsLocked(4), "全部播完、格子解锁");
    }

    /// <summary>一批遮罩里有一格出错：整批和剩余事件直接落地、任务结束、格子解锁；同批其他格之后的回调一律忽略。</summary>
    private static void FaultInAMaskBatchLandsTheRestAndIgnoresTheOthers()
    {
        var probe = new QueueProbe();
        var masks = new[] { Unmasked(2), Unmasked(3) };
        var spawn = Spawned(5, 7);
        probe.Enqueue([.. masks, spawn]);
        Check.Equal(2, probe.View.Plays.Count, "整批遮罩一起开始");

        probe.View.Plays[0].Complete(faulted: true);
        Check.Sequence(Texts([.. masks, spawn]), Texts(probe.Landed), "出错后整批和剩余事件直接落地");
        Check.True(probe.Queue.Idle && !probe.Queue.IsLocked(3) && !probe.Queue.IsLocked(5), "出错后任务结束、格子解锁");

        int refreshes = probe.Refreshes;
        probe.View.Plays[1].Land();
        probe.View.Plays[1].Complete();
        Check.Equal(3, probe.Landed.Count, "同批其他格之后的回调不再落地");
        Check.Equal(2, probe.View.Plays.Count, "同批其他格之后的回调不再播放后面的事件");
        Check.Equal(refreshes, probe.Refreshes, "同批其他格之后的回调不刷新");
    }

    /// <summary>夹具冒烟（正式规则）：假会话提交一次合成，落地前假界面显示原来的两格，手动落地后显示合成结果。</summary>
    private static void MergeShowsTheOldPiecesUntilItLands()
    {
        var rules = Fixture.FormalRules;
        var board = new Board(rules);
        var state = board.Session.State;
        var (source, target) = ProductionStepPicker.FirstMerge(rules, state, mergeOnlyTarget: false) ??
                               throw new CheckFailed("正式初始棋盘上没有可合成的一对棋子");
        int piece = state.Cells[source];

        board.Logic.Drag(source, target);
        Check.Equal(MergeRejection.None, board.Session.Submitted.Single().Rejection, "合成的提交结果");
        var data = board.View.Data;
        Check.Equal(piece, data.Cells[source].Piece, "落地前源格");
        Check.Equal(piece, data.Cells[target].Piece, "落地前目标格");
        Check.True(!board.Logic.Idle, "合成表现播放中棋盘不空闲");

        board.View.Pending.Single(play => play.Event.Kind == MergeEventKind.PiecesMerged).Land();
        Check.Equal(0, board.View.Data.Cells[source].Piece, "落地后源格");
        Check.Equal(rules.Pieces[piece].MergeResultId, board.View.Data.Cells[target].Piece, "落地后目标格");

        board.View.CompleteAll();
        Check.True(board.Logic.Idle, "表现全部播完后棋盘空闲");
    }

    private static MergeEvent Merged(int source, int target) => new(MergeEventKind.PiecesMerged, source, target, 2, 0);

    private static MergeEvent Spawned(int target, int piece) => new(MergeEventKind.PieceSpawned, 0, target, piece, 0);

    private static MergeEvent Unmasked(int cell) => new(MergeEventKind.CellStateChanged, -1, cell, 0, 0);

    private static MergeEvent Delivered(int source) => new(MergeEventKind.PieceDelivered, source, 1, 1, 0);

    private static MergeEvent Resource(RewardType type, int amount) =>
        new(MergeEventKind.ResourceChanged, -1, -1, (int)type, amount);

    private static IEnumerable<string> Texts(params MergeEvent[] events) => Texts((IEnumerable<MergeEvent>)events);

    private static IEnumerable<string> Texts(IEnumerable<MergeEvent> events) =>
        events.Select(item => $"{item.Kind}({item.Source}>{item.Target} {item.Piece}/{item.Value})");

    /// <summary><paramref name="action"/> 抛出探针故意制造的异常。</summary>
    private static void ExpectProbeFailure(Action action, string what)
    {
        try
        {
            action();
        }
        catch (ProbeFailure)
        {
            return;
        }
        throw new CheckFailed($"{what}：异常没有照旧抛出");
    }

    /// <summary>探针按设置在落地或刷新回调里故意抛出的异常。</summary>
    private sealed class ProbeFailure(string what) : Exception(what);

    /// <summary>直接驱动队列：落地回调记下事件，刷新回调计数；可以让下一次落地或刷新抛出 <see cref="ProbeFailure"/>。</summary>
    private sealed class QueueProbe
    {
        public FakeView View { get; } = new();
        public List<MergeEvent> Landed { get; } = [];
        public int Refreshes => RefreshLog.Count;
        /// <summary>每次刷新时已经开始播放的表现条数、已经落地的事件条数，以及队列是否已经没有任务。</summary>
        public List<(int Plays, int Landed, bool Idle)> RefreshLog { get; } = [];
        public MergePresentationQueue Queue { get; }
        /// <summary>下一次落地记下事件后抛出。</summary>
        public bool FailNextLanding { get; set; }
        /// <summary>下一次刷新计数后抛出。</summary>
        public bool FailNextRefresh { get; set; }

        public QueueProbe() => Queue = new MergePresentationQueue(View, (_, item, _) =>
        {
            Landed.Add(item);
            if (FailNextLanding)
            {
                FailNextLanding = false;
                throw new ProbeFailure("落地");
            }
        }, _ => { }, () =>
        {
            RefreshLog.Add((View.Plays.Count, Landed.Count, Queue.Idle));
            if (FailNextRefresh)
            {
                FailNextRefresh = false;
                throw new ProbeFailure("刷新");
            }
        });

        public void Enqueue(params MergeEvent[] events) =>
            Queue.Enqueue(new MergeCommitted(MergeCommand.ExpandBag(), events, null));
    }
}
