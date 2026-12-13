using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 合成直接在目标格回弹（spec #266 合成和飞行、票 #271）：合成被接受时任务当场开始（不等别的任务），棋盘页在开始播放时落地，
/// 源格清空、目标格显示结果和选中在同一次显示里出现，结果只兑现一次；回弹期间只锁源格和目标格，播完才按原顺序播遮罩翻开、
/// 收益和掉落；跳到终态、播放出错都不留锁、不重发。回弹的帧序、光晕与爆发由 PlayMode BoardMergeRebound 用例覆盖。
/// </summary>
internal static class BoardMergeReboundCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardMergeReboundLandsOnceWhenItStarts), BoardMergeReboundLandsOnceWhenItStarts),
        (nameof(BoardMergeReboundKeepsTheOrderAndLocksOnlyItsCells), BoardMergeReboundKeepsTheOrderAndLocksOnlyItsCells),
        (nameof(BoardMergeReboundMarksFollowTheLandedPiece), BoardMergeReboundMarksFollowTheLandedPiece),
        (nameof(BoardMergeReboundInterruptsLeaveNoLocksOrRepeats), BoardMergeReboundInterruptsLeaveNoLocksOrRepeats)
    ];

    /// <summary>
    /// 正常合成与合成到半遮罩格：提交当场开始播放合成（没有排队），选中已在目标格；在开始播放时落地，同一次显示里源格清空、
    /// 目标格是结果、选中在目标格。重复落地不再刷新。拖向正在回弹的格子被拒，不提交、不播放。
    /// </summary>
    private static void BoardMergeReboundLandsOnceWhenItStarts()
    {
        foreach (var (cells, what) in new[] { ("5N 5N 0E 5N", "正常合成"), ("5N 5H 0E 5N", "半遮罩合成") })
        {
            var board = new Board(Build(2, cells));
            var data = board.View.Data;
            int plays = board.View.Plays.Count;
            Check.True(board.Logic.Drag(0, 1), $"{what}被接受");
            var merge = board.View.Plays.Skip(plays).Single();
            Check.Equal(MergeEventKind.PiecesMerged, merge.Event.Kind, $"{what}：提交当场开始播放合成");
            Check.Equal(1, data.Selected, $"{what}：选中已在目标格");
            Check.Equal(Plain, data.Cells[0].Piece, $"{what}：开始播放前源格仍是旧棋子");

            merge.Land();
            Check.Equal(0, data.Cells[0].Piece, $"{what}：落地时源格清空");
            Check.Equal(6, data.Cells[1].Piece, $"{what}：落地时目标格是结果");
            Check.Equal(board.Session.State.States[1], data.Cells[1].State, $"{what}：落地时目标格状态与逻辑一致");
            Check.Equal(1, data.Selected, $"{what}：落地时选中在目标格");
            int renders = board.View.Renders;
            merge.Land();
            Check.Equal(renders, board.View.Renders, $"{what}：重复落地不再刷新");

            int submitted = board.Session.Submitted.Count;
            Check.True(!board.Logic.Drag(3, 1), $"{what}：拖向回弹中的目标格被拒");
            Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：被拒的合成不提交");
            Check.Equal(1, board.View.Pending.Count(), $"{what}：被拒的合成不播放");

            board.View.CompleteAll();
            Check.True(board.Logic.Idle, $"{what}：播完后空闲");
            board.AssertShows(board.Session.State, $"{what}：播完后");
        }
    }

    /// <summary>
    /// 合成揭开奖励遮罩：回弹（合成这条表现）播完前遮罩、体力和临时奖励仓都不变，源格和目标格锁定，无关格可拖、可合成；
    /// 回弹播完才依次播遮罩翻开、体力、奖励入仓，各自落地时才显示。另一对合成出 2 带掉落：掉落在回弹播完后才播。
    /// </summary>
    private static void BoardMergeReboundKeepsTheOrderAndLocksOnlyItsCells()
    {
        const int rewardCell = 1, source = 4, target = 5;
        var board = new Board(Build(4, "9N 9R 9N 9N 5N 5N 7N 7N 1N 1N 0E 0E",
            rewards: new() { [rewardCell] = [new(RewardType.Stamina, 0, 4), new(RewardType.Piece, Other, 1)] }));
        var opening = board.Session.State;
        board.Logic.Drag(source, target);
        var merge = board.View.Pending.Single();
        merge.Land();
        Check.Equal(CellState.RewardMask, board.View.Data.Cells[rewardCell].State, "回弹中遮罩仍盖着");
        Check.Equal(opening.Stamina, board.View.Data.Stamina, "回弹中体力未兑现");
        Check.Equal(0, board.View.Data.DepotCount, "回弹中奖励未入仓");
        Check.True(!board.Logic.CanDrag(source) && !board.Logic.CanDrag(target), "回弹中源格和目标格锁定");
        Check.True(board.Logic.CanDrag(6) && board.Logic.CanMerge(6, 7), "回弹中无关格可拖、可合成");

        merge.Complete();
        var order = new List<MergeEventKind>();
        while (board.View.Pending.FirstOrDefault() is { } play)
        {
            order.Add(play.Event.Kind);
            play.Land();
            play.Complete();
        }
        Check.Sequence([MergeEventKind.CellStateChanged, MergeEventKind.ResourceChanged, MergeEventKind.RewardStored], order,
            "回弹播完后按原顺序播遮罩、收益和入仓");
        board.AssertShows(board.Session.State, "全部落地后");

        // 1 + 1 合成出 2 掉落一个体力气泡：回弹播完前掉落不播。
        Check.True(board.Logic.Drag(8, 9), "合成出 2 被接受");
        merge = board.View.Pending.Single();
        Check.Equal(MergeEventKind.PiecesMerged, merge.Event.Kind, "先播合成");
        merge.Land();
        Check.Equal(1, board.View.Pending.Count(), "回弹中掉落不播");
        merge.Complete();
        Check.Equal(MergeEventKind.PieceSpawned, board.View.Pending.Single().Event.Kind, "回弹播完后播掉落");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "掉落落地后");
    }

    /// <summary>合成出资源链顶和新发射器：落地前目标格没有满级光效、发射器角标，落地当次显示就带上，跟随显示的棋子。</summary>
    private static void BoardMergeReboundMarksFollowTheLandedPiece()
    {
        int top = PrerequisiteLow + 2;
        var board = new Board(Build(3, $"{GoldResource}N {GoldResource}N 0E {top}N {top}N 0E"));
        var data = board.View.Data;
        board.Logic.Drag(0, 1);
        board.Logic.Drag(3, 4);
        Check.Equal(MergeMaxLevelMark.None, data.Cells[1].MaxLevelMark, "落地前没有满级光效");
        Check.Equal(MergeEmitterBadge.None, data.Cells[4].EmitterBadge, "落地前没有发射器角标");
        foreach (var play in board.View.Pending.ToArray())
            play.Land();
        Check.Equal(GoldResourceTop, data.Cells[1].Piece, "资源链顶落地");
        Check.Equal(MergeMaxLevelMark.MarkAndGlow, data.Cells[1].MaxLevelMark, "资源链顶落地当次带满级光效");
        Check.Equal(FirstStageEmitter, data.Cells[4].Piece, "新发射器落地");
        Check.Equal(MergeEmitterBadge.StarAndStamina, data.Cells[4].EmitterBadge, "新发射器落地当次带角标");
        board.View.CompleteAll();
    }

    /// <summary>
    /// 回弹中跳到终态（关页、切后台、恢复时调用）：直接显示最新状态、解锁，旧任务之后的落地和完成不再刷新；
    /// 同一格随即再合成照常开始。播放出错：还没落地的结果直接落地一次、解锁，体力不重发。
    /// </summary>
    private static void BoardMergeReboundInterruptsLeaveNoLocksOrRepeats()
    {
        var board = new Board(Build(3, "1N 1N 2N 5N 5N 0E 0E 0E 0E"));
        board.Logic.Drag(0, 1);
        var stale = board.View.Pending.Single();
        stale.Land();
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.True(board.Logic.Idle, "跳到终态后没有任务");
        board.AssertShows(board.Session.State, "跳到终态后");
        int renders = board.View.Renders;
        stale.Land();
        stale.Complete();
        Check.Equal(renders, board.View.Renders, "旧任务回调不再刷新");

        Check.True(board.Logic.Drag(2, 1), "同一格随即再合成");
        var again = board.View.Pending.First();
        Check.Equal(MergeEventKind.PiecesMerged, again.Event.Kind, "再合成照常开始播放");
        again.Land();
        Check.Equal(3, board.View.Data.Cells[1].Piece, "再合成落地");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "再合成播完后");

        int stamina = board.View.Data.Stamina;
        board.Logic.Drag(3, 4);
        board.View.Pending.Single().Complete(faulted: true);
        Check.True(board.Logic.Idle && board.Logic.CanDrag(4), "播放出错后解锁");
        board.AssertShows(board.Session.State, "播放出错后结果落地");
        Check.Equal(stamina, board.View.Data.Stamina, "体力不重发");
    }
}
