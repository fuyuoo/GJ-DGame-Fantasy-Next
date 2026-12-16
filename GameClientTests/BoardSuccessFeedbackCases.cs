using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 成功发射与合成的反馈意图（spec #274 BoardSuccessFeedback，票 #278）：本页提交的点击发射器（含点自动发射器）、自动补位与拖拽合成
/// 按本地接受的单条操作给出反馈，在那条事件交给界面播放（起飞、回弹）之前到达；发射器 ID 与合成源等级按提交前的状态推算，
/// 不随之后的耗尽、移动、换位变化。移动、交换、被拒、取消、GM 生成、背包取出、合成掉落都没有；跳到终态与恢复后不补。
/// 音效 ID、触感档位与实际起播由 PlayMode 同名用例在真实界面上核对。
/// </summary>
internal static class BoardSuccessFeedbackCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardSuccessFeedbackTapSelectsThenEmitsOncePerOperation), BoardSuccessFeedbackTapSelectsThenEmitsOncePerOperation),
        (nameof(BoardSuccessFeedbackAutoEmitGivesEveryTakeoffOneFirst), BoardSuccessFeedbackAutoEmitGivesEveryTakeoffOneFirst),
        (nameof(BoardSuccessFeedbackKeepsTheEmitterOfTheOperation), BoardSuccessFeedbackKeepsTheEmitterOfTheOperation),
        (nameof(BoardSuccessFeedbackMergeUsesTheSourceLevel), BoardSuccessFeedbackMergeUsesTheSourceLevel),
        (nameof(BoardSuccessFeedbackNothingElseAndNoReplay), BoardSuccessFeedbackNothingElseAndNoReplay)
    ];

    /// <summary>反馈在它那条表现之前到达：收到时已开始的表现条数正好是那条表现的下标，那条表现是对应的事件。</summary>
    private static void AssertBeforeItsPlay(Board board, int index, MergeEventKind kind, string what)
    {
        var (feedback, playsBefore) = board.View.Feedbacks[index];
        Check.True(playsBefore < board.View.Plays.Count, $"{what}：反馈之后紧接着开始播放");
        var play = board.View.Plays[playsBefore].Event;
        Check.Equal(kind, play.Kind, $"{what}：紧接着播放的事件");
        Check.Equal(feedback.Cell, play.Target, $"{what}：紧接着播放的落点或目标格");
    }

    /// <summary>
    /// 手动发射器与自动发射器各点一遍：第一下只选中、没有反馈；复点产出一枚，产物起飞前给出一条主反馈（点击发射器、原发射器、产物、
    /// 落点）。飞行中再点一次是另一次操作，另给一条主反馈；落地、播完不再给。手动发射器两次用完后充能中被拒，没有反馈。
    /// </summary>
    private static void BoardSuccessFeedbackTapSelectsThenEmitsOncePerOperation()
    {
        foreach (var (emitter, product) in new[] { (Emitter, Produced), (AutoEmitter, Plain) })
        {
            string what = emitter == Emitter ? "手动发射器" : "点自动发射器";
            var board = new Board(Build(3, $"{emitter}N 0E 0E 0E 0E 0E"));
            var feedbacks = board.View.Feedbacks;
            board.Logic.Tap(0);
            Check.Equal(0, feedbacks.Count, $"{what}：第一下只选中，没有反馈");

            for (int shot = 1; shot <= 2; shot++)
            {
                board.Logic.Tap(0);
                var commit = board.Session.Committed.Last();
                Check.Equal(MergeCommandType.TapEmitter, commit.Command.Kind, $"{what}第 {shot} 次：点击发射器被接受");
                int target = commit.Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target;
                Check.Equal(shot, feedbacks.Count, $"{what}第 {shot} 次：一次操作一条反馈（前一枚还在飞）");
                var feedback = feedbacks[^1].Feedback;
                Check.Equal(new MergeFeedback(MergeFeedbackKind.Emit, shot, MergeCommandType.TapEmitter, true, emitter, product, target, 0),
                    feedback, $"{what}第 {shot} 次：主产物起飞的反馈");
                AssertBeforeItsPlay(board, shot - 1, MergeEventKind.PieceSpawned, $"{what}第 {shot} 次");
            }
            Check.Equal(2, board.View.Pending.Count(), $"{what}：两枚同时在飞");

            board.View.CompleteAll();
            Check.Equal(2, feedbacks.Count, $"{what}：落地、播完不再给反馈");
            if (emitter == Emitter)
            {
                board.Logic.Tap(0);
                Check.Equal(MergeRejection.EmitterCharging, board.Session.Submitted.Last().Rejection, $"{what}：两次用完后充能中");
                Check.Equal(2, feedbacks.Count, $"{what}：被拒没有反馈");
            }
        }
    }

    /// <summary>
    /// 页面自己提交的自动补位一次产出 8 枚：每枚轮到起飞时各给一条（同一次操作、自动补位、原发射器），只有第一枚是主反馈；
    /// 每条都在它那枚开始播放之前，前一枚播完才轮到下一枚。
    /// </summary>
    private static void BoardSuccessFeedbackAutoEmitGivesEveryTakeoffOneFirst()
    {
        const int width = 5, center = 12;
        var board = new Board(Build(width, string.Join(' ', Enumerable.Range(0, width * width)
            .Select(cell => cell == center ? $"{AutoEmitter}N" : "0E"))));
        var feedbacks = board.View.Feedbacks;
        board.Tick();
        var commit = board.AutoEmits.Single();
        var spawned = commit.Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).ToArray();
        Check.Equal(8, spawned.Length, "自动补位产出 8 枚");
        Check.Equal(1, feedbacks.Count, "第一枚起飞时只有一条");
        for (int i = 1; i < spawned.Length; i++)
        {
            board.View.Pending.Single().Complete();
            Check.Equal(i + 1, feedbacks.Count, $"第 {i} 枚播完才轮到第 {i + 1} 枚起飞");
        }
        board.View.CompleteAll();
        Check.Equal(spawned.Length, feedbacks.Count, "每枚一条，播完不再给");
        for (int i = 0; i < spawned.Length; i++)
        {
            Check.Equal(new MergeFeedback(MergeFeedbackKind.Emit, 1, MergeCommandType.AutoEmit, i == 0, AutoEmitter, Plain,
                spawned[i].Target, 0), feedbacks[i].Feedback, $"第 {i + 1} 枚的反馈");
            AssertBeforeItsPlay(board, i, MergeEventKind.PieceSpawned, $"第 {i + 1} 枚");
        }
    }

    /// <summary>
    /// 产物排在删除表现后面、还没起飞时把发射器移走或与别的棋子换位：起飞时的反馈仍是本次操作的原发射器（原格此时已不是发射器）。
    /// 再从新位置点一次用完次数、耗尽换成普通棋子：起飞时格上已是耗尽棋子，反馈仍是原发射器。
    /// </summary>
    private static void BoardSuccessFeedbackKeepsTheEmitterOfTheOperation()
    {
        foreach (var (moveTo, what) in new[] { (7, "移动"), (2, "换位") })
        {
            var board = new Board(Build(4, "20N 5N 7N 7N 7N 7N 0E 0E", emitterDepleted: Plain));
            var feedbacks = board.View.Feedbacks;
            board.Logic.Tap(1);
            board.Logic.Delete();
            var deleting = board.View.Pending.Single();
            board.Logic.Tap(0);
            board.Logic.Tap(0);
            var first = board.Session.Committed.Last();
            Check.Equal(MergeCommandType.TapEmitter, first.Command.Kind, $"{what}：点发射器被接受");
            Check.Equal(1, first.Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target, $"{what}：产物落在删空的格子");
            Check.Equal(0, feedbacks.Count, $"{what}：产物排在删除表现后面，还没起飞");

            Check.True(board.Logic.Drag(0, moveTo), $"{what}：起飞前把发射器拖走");
            Check.True(board.Session.State.Cells[0] != Emitter, $"{what}：原格已不是发射器");
            deleting.Complete();
            Check.Equal(1, feedbacks.Count, $"{what}：删除播完产物起飞");
            Check.Equal(new MergeFeedback(MergeFeedbackKind.Emit, 2, MergeCommandType.TapEmitter, true, Emitter, Produced, 1, 0),
                feedbacks[0].Feedback, $"{what}：仍是本次操作的原发射器");

            board.View.CompleteAll();
            board.Logic.Tap(moveTo);
            board.Logic.Tap(moveTo);
            var depleting = board.Session.Committed.Last();
            Check.True(depleting.Events.Any(item => item.Kind == MergeEventKind.EmitterDepleted), $"{what}：第二次用完次数、耗尽");
            Check.Equal(Plain, board.Session.State.Cells[moveTo], $"{what}：发射器已换成耗尽棋子");
            Check.Equal(2, feedbacks.Count, $"{what}：耗尽这次照常起飞");
            var last = feedbacks[^1].Feedback;
            Check.Equal((Emitter, true, MergeCommandType.TapEmitter), (last.EmitterId, last.First, last.Command),
                $"{what}：耗尽这次的反馈仍是原发射器");
            board.View.CompleteAll();
            Check.Equal(2, feedbacks.Count, $"{what}：播完不再给");
        }
    }

    /// <summary>
    /// 1 级并 1 级、2 级并 2 级：回弹开始前各给一条合成反馈，带并入前源棋子的等级（不是结果等级）和结果、目标格；
    /// 合成出 2 必掉的带气泡体力不算发射。移动、交换、被拒的拖拽、拖出棋盘取消都没有反馈。
    /// </summary>
    private static void BoardSuccessFeedbackMergeUsesTheSourceLevel()
    {
        var board = new Board(Build(3, "1N 1N 0E 2N 2N 0E 5N 7N 0E 0E 0E 0E"));
        var feedbacks = board.View.Feedbacks;
        foreach (var (source, target, level, result, op) in new[] { (0, 1, 1, Merged, 1L), (3, 4, 2, 3, 2L) })
        {
            Check.True(board.Logic.Drag(source, target), $"{level} 级合成被接受");
            Check.Equal(op, (long)feedbacks.Count, $"{level} 级合成：一条反馈");
            Check.Equal(new MergeFeedback(MergeFeedbackKind.Merge, op, MergeCommandType.Drag, true, 0, result, target, level),
                feedbacks[^1].Feedback, $"{level} 级合成的反馈");
            AssertBeforeItsPlay(board, feedbacks.Count - 1, MergeEventKind.PiecesMerged, $"{level} 级合成");
            board.View.CompleteAll();
            Check.Equal(op, (long)feedbacks.Count, $"{level} 级合成：掉落与回弹播完不再给");
        }
        Check.True(board.Session.Committed[0].Events.Any(item => item.Kind == MergeEventKind.PieceSpawned), "合成出 2 有掉落");

        int empty = Enumerable.Range(0, board.Session.State.Cells.Count).First(cell => board.Session.State.Cells[cell] == 0);
        Check.True(board.Logic.Drag(6, empty), "移动被接受");
        Check.True(board.Logic.Drag(empty, 7), "交换被接受");
        Check.True(!board.Logic.Drag(7, -1), "拖出棋盘取消");
        Check.True(!board.Logic.Drag(1, 1), "拖回原格不提交");
        board.View.CompleteAll();
        Check.Equal(2, feedbacks.Count, "移动、交换、取消都没有反馈");
    }

    /// <summary>
    /// 产物排队还没起飞时跳到终态（切后台、关页）或快照恢复：这一枚不再给反馈，之后的刷新、计时和播完也不补。
    /// GM 直接生成、入包与背包取出没有反馈。之后再点发射器照常给，操作序号继续递增。
    /// </summary>
    private static void BoardSuccessFeedbackNothingElseAndNoReplay()
    {
        foreach (bool restore in new[] { false, true })
        {
            string what = restore ? "快照恢复" : "跳到终态";
            var board = new Board(Build(4, "20N 5N 7N 7N 7N 7N 0E 0E"));
            var feedbacks = board.View.Feedbacks;
            board.Logic.Tap(1);
            board.Logic.Delete();
            board.Logic.Tap(0);
            board.Logic.Tap(0);
            Check.Equal(MergeCommandType.TapEmitter, board.Session.Committed.Last().Command.Kind, $"{what}：点发射器被接受");
            Check.Equal(0, feedbacks.Count, $"{what}：产物还没起飞");
            if (restore)
                board.Session.Restore(board.Session.Game);
            else
            {
                board.Logic.SkipToLatest();
                board.Logic.Refresh();
            }
            board.View.CompleteAll();
            board.Tick(3);
            board.Logic.Refresh();
            Check.Equal(0, feedbacks.Count, $"{what}：跳过的那一枚不补反馈");

            Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(7, Emitter, 0), out var put) && put == MergeRejection.None,
                $"{what}：GM 直接生成");
            board.View.CompleteAll();
            Check.True(board.Logic.StoreToBag(1), $"{what}：入包");
            board.Logic.TakeFromBag(0);
            Check.Equal(MergeCommandType.TakeFromBag, board.Session.Committed.Last().Command.Kind, $"{what}：背包取出");
            board.View.CompleteAll();
            Check.Equal(0, feedbacks.Count, $"{what}：GM 生成、入包、取出都没有反馈");

            board.Logic.Tap(7);
            board.Logic.Tap(7);
            Check.Equal(1, feedbacks.Count, $"{what}：之后再点发射器照常反馈");
            var feedback = feedbacks[0].Feedback;
            Check.Equal((Emitter, true, 5L), (feedback.EmitterId, feedback.First, feedback.Operation),
                $"{what}：操作序号按本页接受的操作递增（删除、点发射器、入包、取出之后；GM 不经本页不计）");
        }
    }
}
