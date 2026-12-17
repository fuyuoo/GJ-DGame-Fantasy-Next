using DGame.SharedGameplay;
using static ControlledRules;

/// <summary>
/// 合成吸引选哪一对（spec #495、票 #497）：累计满一个检查间隔检查一次，两个方向都问界面逻辑已有的“会合成”判定，
/// 无向去重，显示订单底板和被表现队列锁住的格子不参与，优先组合独占，按（小格下标，大格下标）升序用游标轮播。
/// 用例只经界面逻辑和假界面断言“被要求播哪一对”；检查间隔是受控值，棋盘里没有自动发射器、货架没有解锁。
/// 棋子：1→2→3（合成出 2 掉一个带气泡的资源 11）、5→6、7→8；64→65 是阶段发射器；2 与 5、7 各自一条链。
/// </summary>
internal static class BoardAttractCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardAttractPairsAnyTwoMergeableCellsOnceInStableOrder), BoardAttractPairsAnyTwoMergeableCellsOnceInStableOrder),
        (nameof(BoardAttractSkipsBubblesMasksOrderNeededAndLockedCells), BoardAttractSkipsBubblesMasksOrderNeededAndLockedCells),
        (nameof(BoardAttractHalfMaskPairsNeedExactlyOneHalfMask), BoardAttractHalfMaskPairsNeedExactlyOneHalfMask),
        (nameof(BoardAttractPriorityPairsShutOutNormalPairs), BoardAttractPriorityPairsShutOutNormalPairs),
        (nameof(BoardAttractRotatesWithinTheTierAndReplaysASinglePair), BoardAttractRotatesWithinTheTierAndReplaysASinglePair),
        (nameof(BoardAttractChecksProjectTheStateOnlyOnce), BoardAttractChecksProjectTheStateOnlyOnce)
    ];

    /// <summary>受控的检查间隔（秒）；整数个间隔由若干帧累计。</summary>
    private const float Interval = 2;

    /// <summary>单行棋盘（格子数就是宽度；下标即位置）。经营日遮罩需要大于 1 的解锁日，统一给 2。</summary>
    private static Board Open(string cells, MergeOrder[]? orders = null)
    {
        int count = cells.Split(' ').Length;
        var indexes = Enumerable.Range(0, count).ToArray();
        var rules = Build(count, cells, orders: orders, unlockDays: indexes.ToDictionary(i => i, _ => 2),
            rewards: cells.Contains('R') ? indexes.ToDictionary(i => i, _ => new[] { Gold(5) }) : null);
        return new Board(rules) { AttractInterval = Interval };
    }

    /// <summary>走满一个间隔，返回这次被要求播放的一对；没有播放时为 null。</summary>
    private static (int First, int Second)? NextPlay(Board board)
    {
        int before = board.View.Attracts.Count;
        board.Tick(1, Interval);
        return board.View.Attracts.Count > before ? board.View.Attracts[^1] : null;
    }

    /// <summary>连续走满 <paramref name="count"/> 个间隔，按顺序返回每次被要求播放的一对（没有播放的记 (-1, -1)）。</summary>
    private static (int First, int Second)[] Plays(Board board, int count) =>
        Enumerable.Range(0, count).Select(_ => NextPlay(board) ?? (-1, -1)).ToArray();

    private static MergeOrder[] OrderNeeding(int piece, int count) =>
        [new MergeOrder(1, [new PieceCount(piece, count)], [Gold(10)])];

    /// <summary>不相邻的两格成对；同一对只出现一次；多对按（小格下标，大格下标）升序轮到；不满一个间隔不播，帧间隔累计到点才播。</summary>
    private static void BoardAttractPairsAnyTwoMergeableCellsOnceInStableOrder()
    {
        var far = Open("5N 0E 0E 5N");
        Check.Sequence([(0, 3)], Plays(far, 1), "相隔很远的两格成对");

        // 三枚同种：三对，各出现一次；第 4 次回到第 1 对，说明没有重复的一对。
        var triple = Open("5N 5N 0E 5N");
        Check.Sequence([(0, 1), (0, 3), (1, 3), (0, 1)], Plays(triple, 4), "三枚同种按格序轮播");

        var frames = Open("5N 5N");
        frames.Tick(3, 0.5f);
        Check.Equal(0, frames.View.Attracts.Count, "累计 1.5 秒不到间隔不播");
        frames.Tick(1, 0.5f);
        Check.Sequence([(0, 1)], frames.View.Attracts, "累计满 2 秒播放");
    }

    /// <summary>气泡、三种遮罩、显示订单底板的格（需要与可交付各一例）、被表现队列锁住的格都不成对；表现播完解锁后重新参与。</summary>
    private static void BoardAttractSkipsBubblesMasksOrderNeededAndLockedCells()
    {
        // 每种情形旁边放一对能播的 7 7，只有它被要求播放。
        foreach (string unwanted in new[] { "5N 5B", "5N 5M", "5N 5D", "5N 5R" })
            Check.Sequence([(2, 3)], Plays(Open($"{unwanted} 7N 7N"), 1), $"{unwanted} 不成对");

        var needed = Open("5N 5N 7N 7N", orders: OrderNeeding(5, 3));
        Check.Sequence([(2, 3)], Plays(needed, 2).Distinct(), "订单需要但没凑齐的格不成对");
        var ready = Open("5N 5N 7N 7N", orders: OrderNeeding(5, 1));
        Check.Sequence([(2, 3)], Plays(ready, 2).Distinct(), "订单已凑齐可交付的格不成对");

        // 合成 1 + 1 → 2，结果与旁边的 2 本可成对，但这一格在播放表现：不成对，播完后成对。
        var locked = Open("1N 1N 2N 0E");
        Check.True(locked.Logic.Drag(0, 1), "合成被接受");
        Check.Sequence([(-1, -1)], Plays(locked, 1), "合成结果的格子被锁住不成对");
        locked.View.CompleteAll();
        Check.Sequence([(1, 2)], Plays(locked, 1), "表现播完解锁后成对");
    }

    /// <summary>半遮罩格里的棋子只能作目标：两枚都在半遮罩格不成对；恰好一枚在半遮罩格成对，且是优先组合。</summary>
    private static void BoardAttractHalfMaskPairsNeedExactlyOneHalfMask()
    {
        var both = Open("5H 5H 7N 7N");
        Check.Sequence([(2, 3), (2, 3)], Plays(both, 2), "两枚都在半遮罩格不成对");

        var one = Open("5H 5N 7N 7N");
        Check.Sequence([(0, 1), (0, 1)], Plays(one, 2), "一枚在半遮罩格成对，且优先于普通组合");
    }

    /// <summary>有优先组合（半遮罩、发射器各一例）时连续多个间隔只播它；它消失后才播普通组合。</summary>
    private static void BoardAttractPriorityPairsShutOutNormalPairs()
    {
        var half = Open("5H 5N 7N 7N");
        Check.Sequence([(0, 1), (0, 1), (0, 1)], Plays(half, 3), "半遮罩组合独占");
        Check.True(half.Logic.Drag(1, 0), "合成到半遮罩格被接受");
        half.View.CompleteAll();
        Check.Sequence([(2, 3)], Plays(half, 1), "半遮罩组合消失后播普通组合");

        var emitter = Open($"{FirstStageEmitter}N {FirstStageEmitter}N 5N 5N");
        Check.Sequence([(0, 1), (0, 1), (0, 1)], Plays(emitter, 3), "发射器组合独占");
        Check.True(emitter.Logic.Drag(0, 1), "发射器合成被接受");
        emitter.View.CompleteAll();
        Check.Sequence([(2, 3)], Plays(emitter, 1), "发射器组合消失后播普通组合");
    }

    /// <summary>三对依次轮到并回到第一对；只有一对时每个间隔重播它；没有候选时不播。</summary>
    private static void BoardAttractRotatesWithinTheTierAndReplaysASinglePair()
    {
        var three = Open("5N 5N 7N 7N 1N 1N");
        Check.Sequence([(0, 1), (2, 3), (4, 5), (0, 1), (2, 3)], Plays(three, 5), "三对依次轮到并回到第一对");

        var single = Open("5N 0E 0E 5N");
        Check.Sequence([(0, 3), (0, 3), (0, 3)], Plays(single, 3), "只有一对时每个间隔重播");

        var none = Open("5N 7N 1N 0E");
        Check.Sequence([(-1, -1), (-1, -1), (-1, -1)], Plays(none, 3), "没有候选时不播");
    }

    /// <summary>一次检查只投影一次逻辑状态，不论有多少格、多少对。</summary>
    private static void BoardAttractChecksProjectTheStateOnlyOnce()
    {
        var board = Open("5N 5N 5N 7N 7N 7N 1N 1N 0E 0E 0E 0E");
        // 先走一帧不到点的 Tick，让每帧的观察和空闲提交先做完。
        board.Tick();
        int before = board.Session.Projections;
        board.Tick(1, Interval);
        Check.Equal(1, board.View.Attracts.Count, "这一帧到点并要求播放");
        Check.Equal(1, board.Session.Projections - before, "一次检查的投影次数");
    }
}
