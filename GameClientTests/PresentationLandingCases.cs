using DGame.SharedGameplay;
using static ControlledRules;

/// <summary>
/// 表现兑现、锁格与跳到终态（原 PlayMode <c>PresentationLandsGainsLocksCellsAndSkipsToLatestOnClose</c>、
/// <c>PoppedBubbleShowsItsReplacementWhenThePopLands</c>）。逻辑在提交时立即结算，界面在每条表现落地时才显示它的结果。
/// </summary>
internal static class PresentationLandingCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(GainsLandOnlyWhenTheirPresentationLands), GainsLandOnlyWhenTheirPresentationLands),
        (nameof(PlayingTaskLocksOnlyItsCells), PlayingTaskLocksOnlyItsCells),
        (nameof(SkipToLatestDropsTasksAndShowsTheFinalState), SkipToLatestDropsTasksAndShowsTheFinalState),
        (nameof(PoppedBubbleClearsTheCellThenPaysGold), PoppedBubbleClearsTheCellThenPaysGold),
        (nameof(PartyUpgradesLandAfterTheMerge), PartyUpgradesLandAfterTheMerge)
    ];

    // 一对 5 摆在奖励遮罩（格 1）下面，合成目标格 5 揭开它：体力 +4，棋子 7 进临时奖励仓。另一对 7 在格 6、7。
    private const int RewardCell = 1, Source = 4, Target = 5, OtherSource = 6, OtherTarget = 7, RewardStamina = 4;

    private static Board PairBesideRewardMask() => new(Build(4, "9N 9R 9N 9N 5N 5N 7N 7N 9N 9N 9N 0E",
        rewards: new() { [RewardCell] = [new(RewardType.Stamina, 0, RewardStamina), new(RewardType.Piece, Other, 1)] }));

    /// <summary>
    /// 合成揭开奖励遮罩：逻辑立即结算；落地前界面全是旧值，之后每条事件落地只兑现自己的那一部分
    /// （合成结果、遮罩揭开、体力、临时奖励仓），全部落地后与逻辑一致。
    /// </summary>
    private static void GainsLandOnlyWhenTheirPresentationLands()
    {
        var board = PairBesideRewardMask();
        var opening = board.Session.State;
        board.AssertShows(opening, "开局");
        Check.Equal(0, board.View.Data.DepotCount, "临时奖励仓为空时入口隐藏");

        board.Logic.Drag(Source, Target);
        var merged = board.Session.State;
        Check.Equal(6, merged.Cells[Target], "逻辑立即合成");
        Check.Equal(CellState.HalfMask, merged.States[RewardCell], "逻辑立即揭开奖励遮罩");
        Check.Equal(opening.Stamina + RewardStamina, merged.Stamina, "逻辑立即发体力");
        Check.Sequence([Other], merged.RewardDepot, "逻辑立即把奖励棋子放进临时奖励仓");
        board.AssertShows(opening, "落地前界面是旧值");

        // 同一任务的事件逐条播放：落地一条、播完再播下一条。
        var data = board.View.Data;
        var play = Playing(board, MergeEventKind.PiecesMerged);
        play.Land();
        Check.Equal(0, data.Cells[Source].Piece, "合成落地后源格为空");
        Check.Equal(6, data.Cells[Target].Piece, "合成落地后目标格是结果");
        Check.Equal(CellState.RewardMask, data.Cells[RewardCell].State, "遮罩揭开前仍盖着");
        Check.Equal(opening.Stamina, data.Stamina, "体力落地前是旧值");

        play.Complete();
        play = Playing(board, MergeEventKind.CellStateChanged);
        play.Land();
        Check.Equal(CellState.HalfMask, data.Cells[RewardCell].State, "遮罩揭开落地");
        Check.Equal(opening.Stamina, data.Stamina, "体力落地前是旧值");

        play.Complete();
        play = Playing(board, MergeEventKind.ResourceChanged);
        play.Land();
        Check.Equal(merged.Stamina, data.Stamina, "体力落地后入账");
        Check.Equal(0, data.DepotCount, "奖励棋子落地前入口不出现");

        play.Complete();
        play = Playing(board, MergeEventKind.RewardStored);
        play.Land();
        Check.Equal(1, data.DepotCount, "奖励棋子落地后入口显示件数");
        Check.Equal(Other, data.DepotTopPiece, "入口显示最后入仓的棋子");

        play.Complete();
        Check.True(board.Logic.Idle, "表现全部播完后棋盘空闲");
        board.AssertShows(merged, "全部落地后");
    }

    /// <summary>播放中的任务只锁它涉及的格子：拖锁定的格子不提交，其余格子照常操作、并行播放；先播完的任务先解锁。</summary>
    private static void PlayingTaskLocksOnlyItsCells()
    {
        var board = PairBesideRewardMask();
        board.Logic.Drag(Source, Target);
        Check.True(!board.Logic.CanDrag(Source) && !board.Logic.CanDrag(Target), "播放中的格子不能拖起");

        board.Logic.Drag(Target, Source);
        board.Logic.Drag(OtherSource, Target);
        Check.Equal(1, board.Session.Submitted.Count, "拖向或拖起锁定格都不提交");

        Check.True(board.Logic.CanDrag(OtherSource), "未锁定的格子可以拖起");
        board.Logic.Drag(OtherSource, OtherTarget);
        Check.Equal(2, board.Session.Submitted.Count, "未锁定的格子不用等表现");
        Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, "未锁定格子的合成被接受");
        Check.Equal(8, board.Session.State.Cells[OtherTarget], "未锁定格子的合成立即结算");
        Check.Equal(2, board.View.Pending.Count(), "两条任务并行播放");
        Check.Equal(CellState.RewardMask, board.View.Data.Cells[RewardCell].State, "第一条的表现仍在播放");

        board.View.Pending.Last().Complete();
        Check.True(board.Logic.CanDrag(OtherTarget), "后提交的任务先播完，它的格子先解锁");
        Check.True(!board.Logic.CanDrag(Target), "先提交的任务仍在播，它的格子仍锁定");

        board.View.CompleteAll();
        Check.True(board.Logic.CanDrag(Target), "全部播完后解锁");
        board.AssertShows(board.Session.State, "全部落地后");
    }

    /// <summary>
    /// 表现播到一半跳到终态（关闭页面、切后台时调用）：丢掉全部任务和未落地收益，直接显示最新逻辑状态，
    /// 补间直接完成；之后旧任务的落地与完成回调不再改显示。
    /// </summary>
    private static void SkipToLatestDropsTasksAndShowsTheFinalState()
    {
        var board = PairBesideRewardMask();
        var opening = board.Session.State;
        board.Logic.Drag(Source, Target);
        Playing(board, MergeEventKind.PiecesMerged).Land();
        board.Logic.Drag(OtherSource, OtherTarget);
        Check.Equal(2, board.Session.Committed.Count, "两次合成都被接受");
        var latest = board.Session.State;
        Check.Equal(Other, board.View.Data.Cells[OtherTarget].Piece, "跳到终态前第二条表现还没落地");
        Check.Equal(opening.Stamina, board.View.Data.Stamina, "跳到终态前体力未落地");
        var stale = board.View.Pending.ToArray();

        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.Equal(1, board.View.CompletedAnimations, "补间直接完成");
        Check.True(board.Logic.Idle, "跳到终态后没有任务");
        board.AssertShows(latest, "跳到终态后");

        int renders = board.View.Renders;
        foreach (var play in stale)
        {
            play.Land();
            play.Complete();
        }
        Check.Equal(renders, board.View.Renders, "旧任务的回调不重新显示");
        board.AssertShows(latest, "旧任务回调之后");
    }

    /// <summary>
    /// 合成触发升级派对（触发等级 5，合出 5 级发射器）：两个棋子 1 逻辑立即升到 3；合成的表现播完前仍显示 1、格子锁定，
    /// 之后逐件落地，全部播完后与逻辑一致、解锁。
    /// </summary>
    private static void PartyUpgradesLandAfterTheMerge()
    {
        const int first = 3, second = 5;
        var board = new Board(Build(3, $"{FirstStageEmitter}N {FirstStageEmitter}N 9N 1N 9N 1N",
            Settings(partyUnlockDay: 1, partyTriggerLevel: 5)));
        board.Logic.Drag(0, 1);
        var latest = board.Session.State;
        Check.Sequence([5], latest.PartyLevels, "逻辑立即记下触发的等级");
        Check.True(latest.Cells[first] == 3 && latest.Cells[second] == 3, "逻辑立即升级");

        var play = Playing(board, MergeEventKind.PiecesMerged);
        play.Land();
        Check.Equal(ProducingEmitter, board.View.Data.Cells[1].Piece, "合成先落地");
        Check.True(board.View.Data.Cells[first].Piece == 1 && !board.Logic.CanDrag(first), "升级落地前显示旧棋子、格子锁定");
        play.Complete();
        Playing(board, MergeEventKind.PartyStarted).Complete();
        Playing(board, MergeEventKind.PartyPieceUpgraded).Complete();
        Check.True(board.View.Data.Cells[first].Piece == 3 && board.View.Data.Cells[second].Piece == 1, "逐件落地");
        Playing(board, MergeEventKind.PartyPieceUpgraded).Complete();
        Check.True(board.Logic.Idle && board.Logic.CanDrag(first), "播完后空闲、解锁");
        board.AssertShows(latest, "派对播完后");
    }

    /// <summary>
    /// 戳破气泡：确认提交后逻辑立即清空格子、加金币、不花钻石；落地前格子仍显示气泡和里面的棋子、格子锁定；
    /// 落地后格子为空、取消选中，金币飞到顶栏才入账。
    /// </summary>
    private static void PoppedBubbleClearsTheCellThenPaysGold()
    {
        const int bubble = 0, empty = 2;
        var board = new Board(Build(3, "11B 7N 0E 9N 9N 9N"));
        var before = board.Session.State;
        board.Logic.Tap(bubble);
        Check.True(board.View.Data.CanPopBubble, "选中的气泡显示戳破按钮");

        board.Logic.RequestPopBubble();
        Check.Equal(0, board.Session.Submitted.Count, "首次点戳破只请求确认");
        var request = board.Logic.PendingBubble;
        Check.Equal(before.Cells[bubble], request.Piece, "预览显示原棋子");
        board.AssertShows(before, "确认前");
        request.Confirm(skipReminder: false);
        var popped = board.Session.State;
        Check.Equal(MergeRejection.None, board.Session.Submitted.Single().Rejection, "戳破被接受");
        Check.Equal(CellState.Empty, popped.States[bubble], "逻辑立即清空格子");
        Check.Equal(before.Gold + PopGold, popped.Gold, "逻辑立即加金币");
        Check.Equal(before.Diamond, popped.Diamond, "戳破不花钻石");
        board.AssertShows(before, "气泡破掉前");
        Check.Equal(-1, board.View.Data.Selected, "戳破后取消选中");

        board.Logic.Drag(bubble, empty);
        Check.Equal(1, board.Session.Submitted.Count, "戳破表现播放中格子锁定");

        var play = Playing(board, MergeEventKind.BubblePopped);
        play.Land();
        Check.Equal(CellState.Empty, board.View.Data.Cells[bubble].State, "气泡破掉后格子为空");
        Check.Equal(before.Gold, board.View.Data.Gold, "金币落地前是旧值");
        play.Complete();
        Playing(board, MergeEventKind.ResourceChanged).Land();
        Check.Equal(popped.Gold, board.View.Data.Gold, "金币落地后入账");
        board.View.CompleteAll();
        board.AssertShows(popped, "全部落地后");
        Check.True(!board.View.Data.CanPopBubble && board.View.Data.ReleasePrice < 0, "气泡按钮隐藏");
    }

    /// <summary>最早开始、还没播完的表现，它的事件应为 <paramref name="kind"/>。</summary>
    private static FakePlayback Playing(Board board, MergeEventKind kind)
    {
        var play = board.View.Pending.First();
        Check.Equal(kind, play.Event.Kind, "正在播放的事件");
        return play;
    }
}
