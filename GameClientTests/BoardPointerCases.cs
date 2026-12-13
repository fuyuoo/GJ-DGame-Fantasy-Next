using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 棋盘手势（spec #266 输入与显示、票 #269）：首指独占，相对按下点的屏幕距离有实际位移且达到阈值才越过阈值，越过时能拖才拿起；
/// 没越过就抬手是点按（短按点选、复点激活一次、空格清选），越过后抬手不点按；中断后旧指针的移动和抬手无效。
/// 阈值是受控输入，不读生产配置；Unity 里经实际输入模块的分发由 PlayMode BoardPointer 用例覆盖。
/// </summary>
internal static class BoardPointerCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardPointerLiftsOnlyAtTheThreshold), BoardPointerLiftsOnlyAtTheThreshold),
        (nameof(BoardPointerZeroThresholdStillTapsInPlace), BoardPointerZeroThresholdStillTapsInPlace),
        (nameof(BoardPointerTapSelectsRetapActivatesOnceAndEmptyClears), BoardPointerTapSelectsRetapActivatesOnceAndEmptyClears),
        (nameof(BoardPointerReleaseAfterCrossingNeverTaps), BoardPointerReleaseAfterCrossingNeverTaps),
        (nameof(BoardPointerFirstPointerOwnsTheGesture), BoardPointerFirstPointerOwnsTheGesture),
        (nameof(BoardPointerLockedAndMaskedCellsCannotLift), BoardPointerLockedAndMaskedCellsCannotLift),
        (nameof(BoardPointerCancelIgnoresTheOldPointer), BoardPointerCancelIgnoresTheOldPointer)
    ];

    private const float X = 100, Y = 200;
    private const int Threshold = 10;

    /// <summary>
    /// 低于、等于和高于 10 的三组阈值：差一像素不拿起，刚达到和超过都拿起；斜向按直线距离（3-4-5）算。
    /// 每次都是新手势，前一次的越过不影响后一次。
    /// </summary>
    private static void BoardPointerLiftsOnlyAtTheThreshold()
    {
        foreach (int threshold in new[] { 6, 10, 14 })
        {
            foreach (var (distance, lifts) in new[] { (threshold - 1, false), (threshold, true), (threshold + 1, true) })
            {
                var board = new Board(Build(2, "5N 5N 0E 0E"));
                var pointer = new MergeBoardPointer(board.Logic);
                Check.True(pointer.Down(1, 0, X, Y, threshold), "首指按下");
                string what = $"阈值 {threshold}、位移 {distance}";
                Check.Equal(lifts ? MergePointerStep.Lifted : MergePointerStep.Held, pointer.Move(1, X + distance, Y), what);
                Check.Equal(lifts, pointer.Lifted, $"{what}：是否拿起");
                if (lifts)
                    Check.Equal(MergePointerStep.Dragged, pointer.Move(1, X + distance + 30, Y), $"{what}：拿起后继续移动");
            }
        }

        var diagonal = new MergeBoardPointer(new Board(Build(2, "5N 5N 0E 0E")).Logic);
        diagonal.Down(1, 0, X, Y, 5);
        Check.Equal(MergePointerStep.Held, diagonal.Move(1, X + 3, Y + 3), "斜向约 4.24 像素未达 5");
        Check.Equal(MergePointerStep.Lifted, diagonal.Move(1, X + 3, Y + 4), "斜向 5 像素达到 5");
    }

    /// <summary>阈值为零：静止点按仍是点按（选中），有实际位移才拿起，拿起后抬手是放下、不改选中。</summary>
    private static void BoardPointerZeroThresholdStillTapsInPlace()
    {
        var board = new Board(Build(2, "5N 5N 0E 0E"));
        var pointer = new MergeBoardPointer(board.Logic);
        pointer.Down(1, 0, X, Y, 0);
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X, Y), "零阈值没有位移不拿起");
        Check.Equal(MergePointerStep.Tapped, pointer.Up(1), "零阈值静止点按");
        Check.Equal(0, board.View.Data.Selected, "点按选中");

        pointer.Down(1, 1, X, Y, 0);
        Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + 1, Y), "零阈值移动一像素就拿起");
        Check.Equal(MergePointerStep.Dropped, pointer.Up(1), "拿起后抬手是放下");
        Check.Equal(0, board.View.Data.Selected, "放下没有当作点按改选中");
    }

    /// <summary>手动发射器与资源棋子：短按只选中，复点才发射或收取一次；点空格清选；未越过阈值的轻微抖动仍算点按。</summary>
    private static void BoardPointerTapSelectsRetapActivatesOnceAndEmptyClears()
    {
        const int emitter = 0, resource = 1;
        var board = new Board(Build(3, $"{Emitter}N {GoldResource}N 0E 0E 0E 0E 0E 0E 0E"));
        var pointer = new MergeBoardPointer(board.Logic);
        var data = board.View.Data;

        void Tap(int cell, float jitter = 0)
        {
            pointer.Down(1, cell, X, Y, Threshold);
            if (jitter != 0)
                Check.Equal(MergePointerStep.Held, pointer.Move(1, X + jitter, Y - jitter), "轻微抖动仍按住");
            Check.Equal(MergePointerStep.Tapped, pointer.Up(1), $"点格 {cell}");
        }

        int Count(MergeCommandType kind) => board.Session.Committed.Count(commit => commit.Command.Kind == kind);

        Tap(emitter, jitter: 6);
        Check.Equal(emitter, data.Selected, "短按选中发射器");
        Check.Equal(0, Count(MergeCommandType.TapEmitter), "短按不发射");
        Tap(emitter);
        Check.Equal(1, Count(MergeCommandType.TapEmitter), "复点发射一次");

        Tap(resource);
        Check.Equal(resource, data.Selected, "短按选中资源棋子");
        Check.Equal(0, Count(MergeCommandType.CollectResource), "短按不收取");
        Tap(resource);
        Check.Equal(1, Count(MergeCommandType.CollectResource), "复点收取一次");

        board.View.CompleteAll();
        Tap(emitter);
        var state = board.Session.State;
        Tap(Enumerable.Range(0, state.Cells.Count).First(cell => state.States[cell] == CellState.Empty));
        Check.Equal(-1, data.Selected, "点空格清选");
        Check.Equal(1, Count(MergeCommandType.TapEmitter), "清选前后都没有再发射");
    }

    /// <summary>选中的发射器拿起后回到原处抬手：不发射、不改选中。越过阈值但拿不起（遮罩格）后抬手也不点按、不选中。</summary>
    private static void BoardPointerReleaseAfterCrossingNeverTaps()
    {
        const int emitter = 0, masked = 1;
        var board = new Board(Build(2, $"{Emitter}N {Plain}M 0E 0E"));
        var pointer = new MergeBoardPointer(board.Logic);
        pointer.Down(1, emitter, X, Y, Threshold);
        pointer.Up(1);
        Check.Equal(emitter, board.View.Data.Selected, "先选中发射器");

        pointer.Down(1, emitter, X, Y, Threshold);
        Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + 40, Y), "拿起发射器");
        Check.Equal(MergePointerStep.Dragged, pointer.Move(1, X, Y), "回到按下点仍是拖动");
        Check.Equal(MergePointerStep.Dropped, pointer.Up(1), "拿起后的抬手是放下");
        Check.Equal(0, board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter),
            "拿起后的抬手不发射");

        pointer.Down(1, masked, X, Y, Threshold);
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X + 40, Y), "遮罩格越过阈值也拿不起");
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X, Y), "越过后回到按下点仍不拿起");
        Check.Equal(MergePointerStep.Ignored, pointer.Up(1), "越过阈值后的抬手不点按");
        Check.Equal(emitter, board.View.Data.Selected, "选中不变");
    }

    /// <summary>首指按下后第二指的按下、移动和抬手都被忽略（不点按、不拿起），首指照常拿起；首指抬手后第二指的下一次按下才有效。</summary>
    private static void BoardPointerFirstPointerOwnsTheGesture()
    {
        var board = new Board(Build(2, "5N 7N 0E 0E"));
        var pointer = new MergeBoardPointer(board.Logic);
        Check.True(pointer.Down(1, 0, X, Y, Threshold), "首指按下");
        Check.True(!pointer.Down(2, 1, X, Y, Threshold), "第二指按下被忽略");
        Check.Equal(MergePointerStep.Ignored, pointer.Move(2, X + 50, Y), "第二指移动不拿起");
        Check.Equal(MergePointerStep.Ignored, pointer.Up(2), "第二指抬手不点按");
        Check.Equal(-1, board.View.Data.Selected, "第二指没有选中");
        Check.Equal(0, pointer.Cell, "手势仍在首指按下的格子");
        Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + 50, Y), "首指照常拿起");
        Check.Equal(MergePointerStep.Dropped, pointer.Up(1), "首指放下");

        Check.True(pointer.Down(2, 1, X, Y, Threshold), "首指抬手后第二指可以开始新手势");
        Check.Equal(MergePointerStep.Tapped, pointer.Up(2), "第二指点按");
        Check.Equal(1, board.View.Data.Selected, "第二指选中");
    }

    /// <summary>合成落地前目标格锁定，越过阈值也拿不起；表现播完解锁后可以拿起。遮罩格始终拿不起。</summary>
    private static void BoardPointerLockedAndMaskedCellsCannotLift()
    {
        const int target = 1, masked = 3;
        var board = new Board(Build(2, $"{Produced}N {Produced}N 0E {Plain}M"));
        board.Logic.Drag(0, target);
        Check.Equal(Merged, board.Session.State.Cells[target], "逻辑立即合成");
        var pointer = new MergeBoardPointer(board.Logic);
        pointer.Down(1, target, X, Y, Threshold);
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X + 50, Y), "播放中的目标格拿不起");
        pointer.Up(1);

        board.View.CompleteAll();
        pointer.Down(1, target, X, Y, Threshold);
        Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + 50, Y), "播完后可以拿起");
        pointer.Up(1);

        pointer.Down(1, masked, X, Y, Threshold);
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X + 50, Y), "遮罩格拿不起");
    }

    /// <summary>
    /// 拿起和只按住两种手势被中断后：旧指针的移动不再拿起、抬手不点按也不放下；中断时立即放回，新指针可以继续操作。
    /// </summary>
    private static void BoardPointerCancelIgnoresTheOldPointer()
    {
        var board = new Board(Build(2, "5N 7N 0E 0E"));
        var pointer = new MergeBoardPointer(board.Logic);
        foreach (bool lifted in new[] { true, false })
        {
            pointer.Down(1, 0, X, Y, Threshold);
            if (lifted)
                Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + 50, Y), "中断前拿起");
            pointer.Cancel();
            string what = lifted ? "拿起后中断" : "按住时中断";
            Check.True(!pointer.Lifted && pointer.Cell == -1, $"{what}：手势清空");
            Check.Equal(MergePointerStep.Ignored, pointer.Move(1, X + 80, Y), $"{what}：旧指针移动无效");
            Check.Equal(MergePointerStep.Ignored, pointer.Up(1), $"{what}：旧指针抬手无效");
            Check.Equal(-1, board.View.Data.Selected, $"{what}：旧指针没有点按");

            Check.True(pointer.Down(2, 1, X, Y, Threshold), $"{what}：新指针按下");
            Check.Equal(MergePointerStep.Lifted, pointer.Move(2, X, Y + 50), $"{what}：新指针拿起");
            Check.Equal(MergePointerStep.Ignored, pointer.Up(1), $"{what}：旧指针抬手不结束新手势");
            Check.True(pointer.Lifted, $"{what}：新手势仍拿着");
            Check.Equal(MergePointerStep.Dropped, pointer.Up(2), $"{what}：新指针放下");
        }
        Check.Equal(0, board.Session.Submitted.Count, "手势本身不提交指令");
    }
}
