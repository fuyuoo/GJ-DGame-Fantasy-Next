using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 长按发射器连续发射（#651）：按住一段时间后开始显示进度圈，走满发第一件，之后按间隔一件一件发。
/// 时长是受控输入，取二进制能精确表示的秒数，不读生产参数；画面和真实输入由 PlayMode 的 EmitterHold 用例覆盖。
/// </summary>
internal static class EmitterHoldCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(EmitterHoldFiresWhenTheRingIsFullThenRepeats), EmitterHoldFiresWhenTheRingIsFullThenRepeats),
        (nameof(EmitterHoldNeverCatchesUpDroppedFrames), EmitterHoldNeverCatchesUpDroppedFrames),
        (nameof(EmitterHoldReleasedEarlyIsATap), EmitterHoldReleasedEarlyIsATap),
        (nameof(EmitterHoldReleasedAfterFiringDoesNotTap), EmitterHoldReleasedAfterFiringDoesNotTap),
        (nameof(EmitterHoldMovedEarlyIsADragAndMovedLaterStops), EmitterHoldMovedEarlyIsADragAndMovedLaterStops),
        (nameof(EmitterHoldWidensTheThresholdOnlyWhileHolding), EmitterHoldWidensTheThresholdOnlyWhileHolding),
        (nameof(EmitterHoldStopsWhenTheBoardIsFull), EmitterHoldStopsWhenTheBoardIsFull),
        (nameof(EmitterHoldStopsWithoutStamina), EmitterHoldStopsWithoutStamina),
        (nameof(EmitterHoldStopsWhenItCharges), EmitterHoldStopsWhenItCharges),
        (nameof(EmitterHoldStopsWhenTheEmitterIsReplaced), EmitterHoldStopsWhenTheEmitterIsReplaced),
        (nameof(EmitterHoldIgnoresOtherPieces), EmitterHoldIgnoresOtherPieces),
        (nameof(EmitterHoldStopsWhenInterrupted), EmitterHoldStopsWhenInterrupted)
    ];

    private const float X = 100, Y = 200;
    private const int Threshold = 10;

    /// <summary>受控时长：0.25 秒后出进度圈，再过 0.5 秒走满，之后每 0.25 秒一件。</summary>
    internal static readonly MergeHoldTimes Times = new(0.25, 0.5, 0.25);
    internal const double Full = 0.75;

    /// <summary>手动发射器在格 0；默认 10 层共 20 次，走不到充能。</summary>
    private static Board Open(string cells = "20N 0E 0E 0E 0E 0E 0E 0E 0E", int stamina = StaminaMax, int layers = 10, int depleted = 0)
    {
        var board = new Board(Build(3, cells, Settings(initialStamina: stamina), emitterLayers: layers, emitterDepleted: depleted));
        board.Tick();
        return board;
    }

    /// <summary>在 0 时刻按下一格并开始计时。</summary>
    internal static MergeBoardPointer Press(Board board, int cell = 0, int holdThreshold = Threshold)
    {
        var pointer = new MergeBoardPointer(board.Logic);
        pointer.Down(1, cell, X, Y, Threshold);
        pointer.StartHold(0, holdThreshold);
        return pointer;
    }

    private static int Emits(Board board) => board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter);

    /// <summary>进度圈显示前、填充中、走满、连发的每个时刻；不用先选中，发出时这一格变为选中。</summary>
    private static void EmitterHoldFiresWhenTheRingIsFullThenRepeats()
    {
        var board = Open();
        var pointer = Press(board);
        Check.True(pointer.Holding, "按下可用的手动发射器就开始计时");
        foreach (var (time, progress) in new[] { (0.0, 0.0), (0.25, 0.0), (0.5, 0.5), (0.625, 0.75) })
        {
            Check.Equal(MergeHoldStep.None, pointer.Hold(time, Times), $"{time} 秒还没发");
            Check.Equal(progress, pointer.HoldProgress, $"{time} 秒的进度");
        }
        Check.Equal(-1, board.View.Data.Selected, "走满前不改选中");

        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(Full, Times), "走满发第一件");
        Check.Equal(1, Emits(board), "发出一件");
        Check.Equal(0, board.View.Data.Selected, "发出时选中发射器");
        Check.Equal(MergeHoldStep.None, pointer.Hold(0.9, Times), "间隔没到不发");
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(1, Times), "到间隔发第二件");
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(1.25, Times), "再到间隔发第三件");
        Check.Equal(3, Emits(board), "一共三件");
        Check.Equal(1.0, pointer.HoldProgress, "连发时进度圈保持走满");
        Check.Equal(StaminaMax - 3 * EmitterStaminaCost, board.Session.State.Stamina, "每件扣一次体力");
    }

    /// <summary>卡住很久才来一帧也只发一件，下一件从这一帧起重新计间隔。</summary>
    private static void EmitterHoldNeverCatchesUpDroppedFrames()
    {
        var board = Open();
        var pointer = Press(board);
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(5, Times), "迟到的一帧发一件");
        Check.Equal(MergeHoldStep.None, pointer.Hold(5, Times), "同一时刻不再发");
        Check.Equal(MergeHoldStep.None, pointer.Hold(5.125, Times), "间隔从那一帧起算");
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(5.25, Times), "到间隔才发下一件");
        Check.Equal(2, Emits(board), "没有补发");
    }

    /// <summary>走满前松手和点按完全一样：没选中时选中，已选中时发一件。</summary>
    private static void EmitterHoldReleasedEarlyIsATap()
    {
        var board = Open();
        foreach (int emits in new[] { 0, 1 })
        {
            var pointer = Press(board);
            pointer.Hold(0.7, Times);
            Check.Equal(MergePointerStep.Tapped, pointer.Up(1), "走满前松手是点按");
            Check.True(!pointer.Holding, "松手后不再计时");
            Check.Equal(MergeHoldStep.None, pointer.Hold(3, Times), "松手后到点也不发");
            Check.Equal(0, board.View.Data.Selected, "选中发射器");
            Check.Equal(emits, Emits(board), "没选中时只选中，已选中时发一件");
        }
    }

    /// <summary>连发后松手只停止，不再算一次点按。</summary>
    private static void EmitterHoldReleasedAfterFiringDoesNotTap()
    {
        var board = Open();
        var pointer = Press(board);
        pointer.Hold(Full, Times);
        Check.Equal(MergePointerStep.Ignored, pointer.Up(1), "松手不点按");
        Check.Equal(MergeHoldStep.None, pointer.Hold(5, Times), "松手后停止");
        Check.Equal(1, Emits(board), "松手没有多发");
        Check.True(pointer.Down(2, 1, X, Y, Threshold), "可以开始新手势");
    }

    /// <summary>起拖阈值内的抖动不影响长按；走满前越过阈值是正常拖动；连发后越过阈值就停，也不会拿起。</summary>
    private static void EmitterHoldMovedEarlyIsADragAndMovedLaterStops()
    {
        var board = Open();
        var pointer = Press(board);
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X + Threshold - 1, Y), "阈值内仍按住");
        Check.True(pointer.Holding, "抖动不打断");
        Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + Threshold, Y), "走满前越过阈值拿起");
        Check.True(!pointer.Holding, "拖动后不再计时");
        Check.Equal(MergeHoldStep.None, pointer.Hold(5, Times), "拖动中不发");
        Check.Equal(MergePointerStep.Dropped, pointer.Up(1), "照常放下");
        Check.Equal(0, Emits(board), "没有发射");

        pointer = Press(board);
        pointer.Hold(Full, Times);
        Check.Equal(MergePointerStep.Ignored, pointer.Move(1, X + Threshold, Y), "连发后移开不拿起");
        Check.True(!pointer.Lifted && !pointer.Holding, "手势结束");
        Check.Equal(MergePointerStep.Ignored, pointer.Up(1), "之后的松手无效");
        Check.Equal(1, Emits(board), "移开后不再发");
    }

    /// <summary>长按给了更大的起拖距离：没到它仍能走满连发，连发中也不停，到了才拖动或停止；不能长按的棋子仍用原来的距离。</summary>
    private static void EmitterHoldWidensTheThresholdOnlyWhileHolding()
    {
        const int wide = 30;
        var board = Open("20N 5N 0E 0E 0E 0E 0E 0E 0E");
        var pointer = Press(board, holdThreshold: wide);
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X + wide - 1, Y), "走满前没到放宽的距离");
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(Full, Times), "照常发出");
        Check.Equal(MergePointerStep.Held, pointer.Move(1, X, Y + wide - 1), "连发中没到放宽的距离");
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(1, Times), "接着发");
        Check.Equal(MergePointerStep.Ignored, pointer.Move(1, X + wide, Y), "到了就停");
        Check.True(!pointer.Holding, "停止");

        pointer = Press(board, holdThreshold: wide);
        Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + wide, Y), "走满前到了就拿起");
        pointer.Up(1);

        pointer = Press(board, 1, wide);
        Check.Equal(MergePointerStep.Lifted, pointer.Move(1, X + Threshold, Y), "普通棋子仍按原来的距离拿起");
        pointer.Up(1);
    }

    /// <summary>发出最后一件后棋盘满了：当场停止并提示一次；一开始就是满的，走满时提示，一件不发。声音和点按时相同。</summary>
    private static void EmitterHoldStopsWhenTheBoardIsFull()
    {
        var board = Open("20N 0E 9N 9N 9N 9N 9N 9N 9N");
        var pointer = Press(board);
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(Full, Times), "填上最后一格");
        AssertFull(board, pointer, 1, "发满");

        board = Open("20N 9N 9N 9N 9N 9N 9N 9N 9N");
        pointer = Press(board);
        Check.Equal(MergeHoldStep.Stopped, pointer.Hold(Full, Times), "本来就满");
        AssertFull(board, pointer, 0, "本来就满");
        Check.Equal(0, board.View.Data.Selected, "没发出也选中发射器");

        static void AssertFull(Board board, MergeBoardPointer pointer, int emits, string what)
        {
            Check.True(!pointer.Holding, $"{what}：停止");
            Check.Equal(emits, Emits(board), $"{what}：发出的件数");
            Check.Sequence(["#51000021"], board.View.Tips, $"{what}：满盘提示一次");
            Check.Sequence([MergeSoundCause.BoardFullRejected], board.View.Cues.Select(cue => cue.Cause), $"{what}：满盘声一次");
            Check.Equal(MergePointerStep.Ignored, pointer.Up(1), $"{what}：松手无效");
        }
    }

    /// <summary>体力不够下一件：当场停止并打开体力弹窗，和点按时相同。</summary>
    private static void EmitterHoldStopsWithoutStamina()
    {
        var board = Open(stamina: 2);
        var pointer = Press(board);
        pointer.Hold(Full, Times);
        Check.Equal(0, board.View.StaminaPopups, "还够一件");
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(1, Times), "用完体力");
        Check.True(!pointer.Holding, "停止");
        Check.Equal(1, board.View.StaminaPopups, "弹一次体力弹窗");

        board = Open(stamina: 0);
        pointer = Press(board);
        Check.Equal(MergeHoldStep.Stopped, pointer.Hold(Full, Times), "一开始就没有体力");
        Check.Equal(0, Emits(board), "一件不发");
        Check.Equal(1, board.View.StaminaPopups, "同样弹体力弹窗");
    }

    /// <summary>用完次数进入充能就停，不再提交也不提示（策划版同样不提示）；充能中按住不计时，松手仍是点按。</summary>
    private static void EmitterHoldStopsWhenItCharges()
    {
        var board = Open(layers: 1);
        var pointer = Press(board);
        pointer.Hold(Full, Times);
        pointer.Hold(1, Times);
        Check.Equal(2, Emits(board), "两次用完");
        Check.Equal(MergeHoldStep.Stopped, pointer.Hold(1.0625, Times), "进入充能，下一帧停止");
        Check.Equal(2, board.Session.Submitted.Count, "没有再提交");
        Check.Equal(0, board.View.Tips.Count, "不提示");

        pointer = Press(board);
        Check.True(!pointer.Holding, "充能中不计时");
        Check.Equal(MergePointerStep.Tapped, pointer.Up(1), "松手仍是点按");
        Check.Sequence(["#51000018"], board.View.Tips, "点按照常提示充能中");
    }

    /// <summary>发射器用完换成别的棋子，或被换成另一台：停止，不对新棋子做任何事。</summary>
    private static void EmitterHoldStopsWhenTheEmitterIsReplaced()
    {
        var board = Open(layers: 1, depleted: SingleLevel);
        var pointer = Press(board);
        pointer.Hold(Full, Times);
        pointer.Hold(1, Times);
        Check.Equal(SingleLevel, board.Session.State.Cells[0], "用完换成别的棋子");
        Check.Equal(MergeHoldStep.Stopped, pointer.Hold(1.25, Times), "停止");
        Check.Equal(2, board.Session.Submitted.Count, "没有再提交");
        Check.Equal(MergePointerStep.Ignored, pointer.Up(1), "松手不点新棋子");

        // 走满之前和旁边另一台手动发射器换了位置。
        board = Open($"20N {FirstStageEmitter}N 0E 0E 0E 0E 0E 0E 0E");
        pointer = Press(board);
        pointer.Hold(0.5, Times);
        Check.True(board.Logic.Drag(1, 0), "换成另一台");
        Check.Equal(FirstStageEmitter, board.View.Data.Cells[0].Piece, "格 0 已是另一台");
        Check.Equal(MergeHoldStep.Stopped, pointer.Hold(Full, Times), "不是按下时的那台");
        Check.Equal(0, Emits(board), "没有发射");
    }

    /// <summary>自动发射器、遮罩下的发射器、普通棋子、资源和空格都不计时，松手照旧。</summary>
    private static void EmitterHoldIgnoresOtherPieces()
    {
        var board = Open($"{AutoEmitter}N 20H 5N {GoldResource}N 0E 0E 0E 0E 0E");
        foreach (int cell in new[] { 0, 1, 2, 3, 8 })
        {
            int submitted = board.Session.Submitted.Count;
            var pointer = Press(board, cell);
            Check.True(!pointer.Holding, $"格 {cell} 不计时");
            Check.Equal(MergeHoldStep.None, pointer.Hold(5, Times), $"格 {cell} 按多久都不发");
            Check.Equal(submitted, board.Session.Submitted.Count, $"格 {cell} 没有提交");
            Check.Equal(MergePointerStep.Tapped, pointer.Up(1), $"格 {cell} 松手是点按");
        }
    }

    /// <summary>弹窗、入场、切后台、断线、不能操作、失去焦点：按住就停，松手不算点按；恢复后重新按住可以再发。</summary>
    private static void EmitterHoldStopsWhenInterrupted()
    {
        (string What, Action<Board> Interrupt, Action<Board> Resume)[] reasons =
        [
            ("弹窗", board => board.OverlayOpen = true, board => board.OverlayOpen = false),
            ("入场", board => board.IntroIdle = false, board => board.IntroIdle = true),
            ("切后台", board => board.Logic.SetForeground(false), board => board.Logic.SetForeground(true)),
            ("断线", board => board.Session.Status = EMergeSessionStatus.Disconnected, board => board.Session.Status = EMergeSessionStatus.Ready),
            ("不能操作", board => board.Session.CanSubmit = false, board => board.Session.CanSubmit = true)
        ];
        foreach (var (what, interrupt, resume) in reasons)
        {
            foreach (bool fired in new[] { false, true })
            {
                var board = Open();
                var pointer = Press(board);
                double time = fired ? Full : 0.5;
                pointer.Hold(time, Times);
                interrupt(board);
                board.Tick();
                Check.Equal(MergeHoldStep.Stopped, pointer.Hold(time + 1, Times), $"{what}：停止（已连发 {fired}）");
                resume(board);
                board.Tick();
                Check.Equal(MergeHoldStep.None, pointer.Hold(time + 2, Times), $"{what}：恢复后旧的按住不接着发");
                Check.Equal(MergePointerStep.Ignored, pointer.Up(1), $"{what}：松手不点按");
                Check.Equal(fired ? 1 : 0, Emits(board), $"{what}：发出的件数");
                pointer = Press(board);
                Check.Equal(MergeHoldStep.Emitted, pointer.Hold(Full, Times), $"{what}：重新按住可以再发");
            }
        }

        // 失去焦点由界面告知：只取消长按，普通按住不受影响。
        var focused = Open("20N 5N 0E 0E 0E 0E 0E 0E 0E");
        var held = Press(focused);
        held.CancelHold();
        Check.Equal(MergePointerStep.Ignored, held.Up(1), "失去焦点：长按取消，松手不点按");
        held = Press(focused, 1);
        held.CancelHold();
        Check.Equal(MergePointerStep.Tapped, held.Up(1), "失去焦点：普通棋子照常点按");
    }
}
