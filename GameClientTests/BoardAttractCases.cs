using DGame.SharedGameplay;
using GameLogic;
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
        (nameof(BoardAttractPairsTheSparesOfAnOrderedPiece), BoardAttractPairsTheSparesOfAnOrderedPiece),
        (nameof(BoardAttractHalfMaskPairsNeedExactlyOneHalfMask),BoardAttractHalfMaskPairsNeedExactlyOneHalfMask),
        (nameof(BoardAttractPriorityPairsShutOutNormalPairs), BoardAttractPriorityPairsShutOutNormalPairs),
        (nameof(BoardAttractRotatesWithinTheTierAndReplaysASinglePair), BoardAttractRotatesWithinTheTierAndReplaysASinglePair),
        (nameof(BoardAttractChecksProjectTheStateOnlyOnce), BoardAttractChecksProjectTheStateOnlyOnce),
        (nameof(BoardAttractWaitsOneIntervalAndRestartsAfterPressAndRelease), BoardAttractWaitsOneIntervalAndRestartsAfterPressAndRelease),
        (nameof(BoardAttractDoesNotPlayWhileDraggingOrNotPlayable), BoardAttractDoesNotPlayWhileDraggingOrNotPlayable),
        (nameof(BoardAttractStopsWhenThePairIsNoLongerLegalAndKeepsItOtherwise), BoardAttractStopsWhenThePairIsNoLongerLegalAndKeepsItOtherwise),
        (nameof(BoardAttractSubmitsNoCommands), BoardAttractSubmitsNoCommands),
        (nameof(BoardAttractGroupingMatchesThePairwiseScan), BoardAttractGroupingMatchesThePairwiseScan)
    ];

    /// <summary>受控的检查间隔（秒）；整数个间隔由若干帧累计。</summary>
    private const float Interval = 2;

    /// <summary>计时用例的帧间隔（秒）：二进制可精确表示，累计不产生误差。</summary>
    private const float Step = 0.5f;

    /// <summary>单行棋盘（格子数就是宽度；下标即位置）。经营日遮罩需要大于 1 的解锁日，统一给 2。</summary>
    private static Board Open(string cells, MergeOrder[]? orders = null, float interval = Interval, MergeDay[]? days = null)
    {
        int count = cells.Split(' ').Length;
        var indexes = Enumerable.Range(0, count).ToArray();
        var rules = Build(count, cells, orders: orders, unlockDays: indexes.ToDictionary(i => i, _ => 2), days: days,
            rewards: cells.Contains('R') ? indexes.ToDictionary(i => i, _ => new[] { Gold(5) }) : null);
        return new Board(rules) { AttractInterval = interval };
    }

    /// <summary>按固定帧间隔走过 <paramref name="seconds"/> 秒（须是帧间隔的整数倍）。</summary>
    private static void Advance(Board board, float seconds) => board.Tick((int)(seconds / Step), Step);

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
        [new MergeOrder(1, [new PieceCount(piece, count)], [])];

    /// <summary>不相邻的两格成对；同一对只出现一次；多对按（小格下标，大格下标）升序轮到；不满一个间隔不播，帧间隔累计到点才播。</summary>
    private static void BoardAttractPairsAnyTwoMergeableCellsOnceInStableOrder()
    {
        var far = Open("5N 0E 0E 5N");
        Check.Sequence([(0, 3)], Plays(far, 1), "相隔很远的两格成对");

        // 三枚同种：三对，各出现一次；第 4 次回到第 1 对，说明没有重复的一对。
        var triple = Open("5N 5N 0E 5N");
        Check.Sequence([(0, 1), (0, 3), (1, 3), (0, 1)], Plays(triple, 4), "三枚同种按格序轮播");

        var frames = Open("5N 5N");
        int steps = (int)(Interval / Step);
        frames.Tick(steps - 1, Step);
        Check.Equal(0, frames.View.Attracts.Count, $"累计 {(steps - 1) * Step} 秒不到间隔不播");
        frames.Tick(1, Step);
        Check.Sequence([(0, 1)], frames.View.Attracts, $"累计满 {Interval} 秒播放");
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

    /// <summary>三件同款只留一件时，另外两件成对；正在播的一对有一件变成保留的就停，剩下一件不再成对。</summary>
    private static void BoardAttractPairsTheSparesOfAnOrderedPiece()
    {
        var spares = Open("5N 5N 5N", orders: OrderNeeding(5, 1));
        Check.Sequence([(1, 2), (1, 2)], Plays(spares, 2), "多出来的两件成对");

        // 在场上限 1：交付 7 后补位的订单要两件 5，多出来的一件变成保留的。
        var board = new Board(Build(4, "5N 5N 5N 7N", Settings(activeOrderLimit: 1),
            orders: [new(1, [new(7, 1)], []), new(2, [new(5, 2)], [])], days: [new(1, [], [1, 2])])) { AttractInterval = Interval };
        Check.Sequence([(0, 1), (0, 2), (1, 2)], Plays(board, 3), "没有订单要时三件都成对");
        Check.Equal(0, board.View.AttractStops, "还没停过");
        board.Logic.DeliverOrder(0);
        Check.Equal(1, board.View.AttractStops, "格 1 变成保留的，正在播的一对停下");
        board.View.CompleteAll();
        Check.Sequence([(-1, -1)], Plays(board, 1), "只剩一件多出来的，不成对");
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

    private const float PressX = 100, PressY = 200;
    private const int PressThreshold = 10;

    /// <summary>第 1 天一单要 3×1，第 2 天一单要 <paramref name="nextNeeds"/>×1；交付并领取日奖励（<see cref="ClaimTheDay"/>）后换天。</summary>
    private static Board TwoDays(string cells, int nextNeeds) => Open(cells,
        [new MergeOrder(1, [new PieceCount(3, 1)], []), new MergeOrder(2, [new PieceCount(nextNeeds, 1)], [])],
        days: [new MergeDay(1, [Gold(3)], [1]), new MergeDay(2, [Gold(9)], [2])]);

    /// <summary>交付第 1 天的订单、播完后点进度卡领取：逻辑立即换天，整盘在领取表现播完前不可操作。</summary>
    private static void ClaimTheDay(Board board)
    {
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.Logic.TapProgressCard();
        Check.Equal(MergeCommandType.ClaimDayReward, board.Session.Committed[^1].Command.Kind, "领取日奖励被接受");
    }

    /// <summary>
    /// 满一个间隔才播；按下棋盘格（有棋子、空格、拖动开始各一例）立刻收到停止，按住期间不播，手势结束后再满一个间隔才播；
    /// 两组不同的受控间隔都成立。订单交付、背包取出不经棋盘格手势，不重置累计。
    /// </summary>
    private static void BoardAttractWaitsOneIntervalAndRestartsAfterPressAndRelease()
    {
        foreach (float interval in new[] { 2f, 3.5f })
        {
            var board = Open("5N 5N 0E", interval: interval);
            var pointer = new MergeBoardPointer(board.Logic);
            var view = board.View;
            Advance(board, interval - Step);
            Check.Equal(0, view.Attracts.Count, $"间隔 {interval}：不满一个间隔不播");
            Advance(board, Step);
            Check.Equal(1, view.Attracts.Count, $"间隔 {interval}：满一个间隔才播");

            foreach (var (what, cell, drag) in new[] { ("按下有棋子的格", 0, false), ("按下空格", 2, false), ("拖动开始", 0, true) })
            {
                string label = $"间隔 {interval}、{what}";
                int plays = view.Attracts.Count, stops = view.AttractStops;
                Check.True(pointer.Down(1, cell, PressX, PressY, PressThreshold), $"{label}：按下");
                Check.Equal(stops + 1, view.AttractStops, $"{label}：立刻收到停止");
                if (drag)
                    Check.Equal(MergePointerStep.Lifted, pointer.Move(1, PressX + PressThreshold, PressY), $"{label}：拿起");
                Advance(board, interval * 2);
                Check.Equal(plays, view.Attracts.Count, $"{label}：手势进行中不播");
                Check.Equal(stops + 1, view.AttractStops, $"{label}：不重复通知停止");

                Check.True(pointer.Up(1) != MergePointerStep.Ignored, $"{label}：手势结束");
                Advance(board, interval - Step);
                Check.Equal(plays, view.Attracts.Count, $"{label}：手势结束后不满一个间隔不播");
                Advance(board, Step);
                Check.Equal(plays + 1, view.Attracts.Count, $"{label}：手势结束后满一个间隔才播");
            }
        }

        // 订单交付与背包取出：累计不被重置，满一个间隔照播。格 0、1 是一对，格 2 是订单要的 3，格 3 的 7 先入包。
        var untouched = Open("5N 5N 3N 7N", OrderNeeding(3, 1));
        var shown = untouched.View;
        Check.True(untouched.Logic.StoreToBag(3), "7 入包");
        Advance(untouched, Interval - Step);
        untouched.Logic.DeliverOrder(0);
        Check.Equal(MergeCommandType.DeliverOrder, untouched.Session.Committed[^1].Command.Kind, "订单交付被接受");
        Check.Equal(0, shown.Attracts.Count, "交付后不满一个间隔不播");
        Advance(untouched, Step);
        Check.Sequence([(0, 1)], shown.Attracts, "订单交付没有重置累计");
        Advance(untouched, Interval - Step);
        untouched.Logic.TakeFromBag(0);
        Check.Equal(MergeCommandType.TakeFromBag, untouched.Session.Committed[^1].Command.Kind, "背包取出被接受");
        Advance(untouched, Step);
        Check.Sequence([(0, 1), (0, 1)], shown.Attracts, "背包取出没有重置累计");
    }

    /// <summary>
    /// 拖动中、整盘模态、待确认戳破气泡、会话不可提交、不在前台、开局入场未结束时：已播的收到停止（一次），之后不播；
    /// 条件恢复后从零累计，满一个间隔才播。
    /// </summary>
    private static void BoardAttractDoesNotPlayWhileDraggingOrNotPlayable()
    {
        const string OnePair = "5N 5N 0E 0E";
        var cases = new (string Name, Func<Board> Make, Action<Board> Block, Action<Board> Unblock)[]
        {
            ("拖动中", () => Open(OnePair), b => b.Logic.SetDragging(true), b => b.Logic.SetDragging(false)),
            ("整盘模态", () => TwoDays("5N 5N 3N 0E", 7), ClaimTheDay, b => b.View.CompleteAll()),
            ("待确认戳破气泡", () => Open("5N 5N 11B 0E"), b =>
            {
                b.Logic.Tap(2);
                b.Logic.RequestPopBubble();
                Check.True(b.Logic.PendingBubble != null, "应弹出打破气泡确认");
            }, b => b.Logic.PendingBubble!.Cancel()),
            ("会话不可提交", () => Open(OnePair), b => b.Session.CanSubmit = false, b => b.Session.CanSubmit = true),
            ("不在前台", () => Open(OnePair), b => b.Logic.SetForeground(false), b => b.Logic.SetForeground(true)),
            ("开局入场未结束", () => Open(OnePair), b => b.IntroIdle = false, b => b.IntroIdle = true)
        };
        foreach (var (name, make, block, unblock) in cases)
        {
            var board = make();
            var view = board.View;
            Advance(board, Interval);
            Check.Equal(1, view.Attracts.Count, $"{name}：先播一对");
            Check.Equal(0, view.AttractStops, $"{name}：此时没有停止");

            block(board);
            board.Tick();
            Check.Equal(1, view.AttractStops, $"{name}：已播的收到一次停止");
            Advance(board, Interval * 3);
            Check.Equal(1, view.Attracts.Count, $"{name}：条件不成立时不播");
            Check.Equal(1, view.AttractStops, $"{name}：不重复通知停止");

            unblock(board);
            Advance(board, Interval - Step);
            Check.Equal(1, view.Attracts.Count, $"{name}：恢复后不满一个间隔不播");
            Advance(board, Step);
            Check.Equal(2, view.Attracts.Count, $"{name}：恢复后从零累计满一个间隔才播");
        }
    }

    /// <summary>
    /// 当前一对被合掉、移走、变成订单需要时收到停止（一次），之后按新局面检查；别处的棋子落地、倒计时刷新不停止也不重播，
    /// 到点换对时仍是同一对则重播。变成订单需要只出现在换天（新一天的订单要这对棋子），与整盘模态同时到来。
    /// </summary>
    private static void BoardAttractStopsWhenThePairIsNoLongerLegalAndKeepsItOtherwise()
    {
        var merged = Open("5N 5N 7N 7N");
        Advance(merged, Interval);
        Check.Sequence([(0, 1)], merged.View.Attracts, "先播 (0, 1)");
        Check.True(merged.Logic.Drag(0, 1), "合成被接受");
        Check.Equal(1, merged.View.AttractStops, "这一对被合掉：收到停止");
        merged.View.CompleteAll();
        Check.Equal(1, merged.View.AttractStops, "表现播完不重复停止");
        Advance(merged, Interval);
        Check.Sequence([(0, 1), (2, 3)], merged.View.Attracts, "下个间隔按新局面检查");

        var moved = Open("5N 5N 0E 0E");
        Advance(moved, Interval);
        Check.True(moved.Logic.Drag(0, 3), "移动被接受");
        Check.Equal(1, moved.View.AttractStops, "这一对里的棋子被移走：收到停止");
        moved.View.CompleteAll();
        Advance(moved, Interval);
        Check.Sequence([(0, 1), (1, 3)], moved.View.Attracts, "移走后按新局面成对");

        var needed = TwoDays("5N 5N 3N 0E", Plain);
        Advance(needed, Interval);
        ClaimTheDay(needed);
        Check.Equal(1, needed.View.AttractStops, "换天后订单要这对棋子：收到停止");
        needed.View.CompleteAll();
        Advance(needed, Interval * 3);
        Check.Sequence([(0, 1)], needed.View.Attracts, "订单需要的棋子不再被示意");

        var related = Open("5N 5N 0E 0E");
        Advance(related, Interval);
        Check.True(related.Session.TrySubmit(MergeCommand.GmPutPiece(2, Other, 0), out var put) && put == MergeRejection.None, "别处落一枚棋子");
        related.Session.LogicalTime += 1;
        related.Tick();
        related.View.CompleteAll();
        related.Session.LogicalTime += 1;
        related.Tick();
        Check.Equal(0, related.View.AttractStops, "无关的变化不停止");
        Check.Sequence([(0, 1)], related.View.Attracts, "无关的变化不重播");
        Advance(related, Interval);
        Check.Sequence([(0, 1), (0, 1)], related.View.Attracts, "到点仍是同一对则重播");
        Check.Equal(0, related.View.AttractStops, "重播不通知停止");
    }

    /// <summary>吸引只是表现：同一局面、同一串操作，吸引播与不播（间隔极大）两种情况下假会话收到的指令序列相同。</summary>
    private static void BoardAttractSubmitsNoCommands()
    {
        var playing = Open("5N 5N 7N 7N 0E");
        var quiet = Open("5N 5N 7N 7N 0E", interval: float.PositiveInfinity);
        foreach (var board in new[] { playing, quiet })
        {
            Advance(board, Interval * 2 + Step);
            board.Logic.Tap(4);
            Check.True(board.Logic.Drag(0, 1), "合成被接受");
            board.View.CompleteAll();
            Advance(board, Interval * 3);
            board.Logic.Tap(2);
            Check.True(board.Logic.Drag(2, 4), "移动被接受");
            board.View.CompleteAll();
            Advance(board, Interval * 3);
        }

        Check.True(playing.View.Attracts.Count > 0, "间隔受控的那局播了吸引");
        Check.Equal(0, quiet.View.Attracts.Count, "间隔极大的那局没播");
        Check.Sequence(quiet.Session.Submitted, playing.Session.Submitted, "两局收到的指令序列相同");
    }

    // 正式棋盘的大小。
    private const int FullWidth = 7, FullCount = 63;

    /// <summary>
    /// 逐对比较的参照（#542 之前的选法，独立于产品代码）：全部无向格对按（小格下标，大格下标）升序逐对问两个方向，
    /// 有优先组合时只留优先组合，用自己的游标轮播。
    /// </summary>
    private sealed class PairwiseScan(MergeRules rules)
    {
        private int _cursor;

        /// <summary>问过“会不会合成”的次数。</summary>
        public int Judged { get; private set; }

        public List<(int First, int Second)> Pairs(IMergeQuery now, MergeOrderBadge[] badges)
        {
            List<(int First, int Second)> priority = [], normal = [];
            for (int first = 0; first < now.Cells.Count; first++)
            {
                for (int second = first + 1; second < now.Cells.Count; second++)
                {
                    if (now.Cells[first] == 0 || now.Cells[second] == 0 ||
                        badges[first] != MergeOrderBadge.None || badges[second] != MergeOrderBadge.None ||
                        !Merges(now, first, second) && !Merges(now, second, first))
                        continue;

                    bool half = now.States[first] == CellState.HalfMask || now.States[second] == CellState.HalfMask;
                    bool emitter = rules.Pieces[now.Cells[first]].Emitter != null || rules.Pieces[now.Cells[second]].Emitter != null;
                    (half || emitter ? priority : normal).Add((first, second));
                }
            }
            return priority.Count > 0 ? priority : normal;
        }

        /// <summary>这一次检查该播的一对，没有为 null。</summary>
        public (int First, int Second)? Next(IMergeQuery now, MergeOrderBadge[] badges)
        {
            var pairs = Pairs(now, badges);
            if (pairs.Count == 0)
            {
                _cursor = 0;
                return null;
            }
            int index = _cursor % pairs.Count;
            _cursor = index + 1;
            return pairs[index];
        }

        private bool Merges(IMergeQuery now, int source, int target)
        {
            Judged++;
            return MergeCellAccess.CanMerge(rules, now, source, target);
        }
    }

    /// <summary>24 个 7×9 受控棋盘：一半满盘、一半留空；棋子覆盖全部可合成链、链顶、资源、前置物和发射器，掺气泡、半遮罩和普通遮罩。</summary>
    private static IEnumerable<(string Name, string Cells)> AttractBoards()
    {
        int[] pieces = [1, 2, 3, 5, 6, 7, 8, 9, 11, 12, 13, 14, 20, 47, 48, 61, 62, 63, 64, 65, 66, 70, 71];
        for (int seed = 0; seed < 24; seed++)
        {
            var random = new Random(seed);
            // 种类越少，同链同级越多。
            var kinds = pieces.OrderBy(_ => random.Next()).Take(3 + seed % 8 * 2).ToArray();
            bool full = seed % 2 == 0;
            // 每三局一局没有半遮罩，让普通组合也轮得到。
            string states = seed % 3 == 0 ? "NNNNNNNNBM" : "NNNNNNNBHM";
            var cells = Enumerable.Range(0, FullCount).Select(_ => !full && random.Next(3) == 0
                ? "0E"
                : $"{kinds[random.Next(kinds.Length)]}{states[random.Next(states.Length)]}");
            yield return ($"第 {seed} 局{(full ? "（满盘）" : "")}", string.Join(' ', cells));
        }
    }

    /// <summary>
    /// 选出的组合和轮换顺序与逐对比较完全相同：每局轮满一圈再多两次，合掉一对后接着比三次。
    /// 每链每级不超过 4 枚的满盘上，“会不会合成”的判定次数减少 80% 以上。
    /// </summary>
    private static void BoardAttractGroupingMatchesThePairwiseScan()
    {
        int played = 0, withoutPriority = 0;
        foreach (var (name, cells) in AttractBoards())
        {
            var board = new Board(Build(FullWidth, cells)) { AttractInterval = Interval };
            var scan = new PairwiseScan(board.Session.Rules);
            void Compare(int times, string when)
            {
                for (int i = 0; i < times; i++)
                {
                    var expected = scan.Next(board.Session.Project(), board.View.Data.OrderBadges);
                    Check.Equal(expected, NextPlay(board), $"{name}{when}第 {i + 1} 次检查");
                    played += expected == null ? 0 : 1;
                }
            }

            var pairs = scan.Pairs(board.Session.Project(), board.View.Data.OrderBadges);
            Compare(pairs.Count + 2, "");
            if (pairs.Count == 0)
                continue;

            var state = board.Session.State;
            var (first, second) = pairs[0];
            if (pairs.TrueForAll(pair => state.States[pair.First] != CellState.HalfMask && state.States[pair.Second] != CellState.HalfMask &&
                board.Session.Rules.Pieces[state.Cells[pair.First]].Emitter == null))
                withoutPriority++;
            Check.True(state.States[first] == CellState.HalfMask ? board.Logic.Drag(second, first) : board.Logic.Drag(first, second),
                $"{name}：合掉第一对被接受");
            board.View.CompleteAll();
            Compare(3, "合掉一对后");
        }
        Check.True(played > 100 && withoutPriority >= 3, $"受控棋盘有足够的组合（播 {played} 次，只有普通组合的 {withoutPriority} 局）");

        // 满盘：16 种棋子各不超过 4 枚，打散摆放。
        int[] kinds = [1, 2, 5, 6, 7, 8, 9, 12, 13, 14, 47, 61, 62, 64, 65, 70];
        var random = new Random(542);
        string crowded = string.Join(' ', Enumerable.Range(0, FullCount).Select(i => $"{kinds[i / 4]}N").OrderBy(_ => random.Next()));
        var full = new Board(Build(FullWidth, crowded));
        var rules = full.Session.Rules;
        var now = full.Session.Project();
        var reference = new PairwiseScan(rules);
        var next = reference.Next(now, full.View.Data.OrderBadges);
        int judged = 0;
        var view = new FakeView();
        new MergeAttractWatch(view, (query, source, target) =>
        {
            judged++;
            return MergeCellAccess.CanMerge(rules, query, source, target);
        }).Check(now, rules, full.View.Data.OrderBadges);
        Check.Sequence([next!.Value], view.Attracts, "满盘选出的一对");
        Check.True(judged * 5 <= reference.Judged, $"满盘判定次数减少 80% 以上：逐对 {reference.Judged} 次，现在 {judged} 次");
    }
}
