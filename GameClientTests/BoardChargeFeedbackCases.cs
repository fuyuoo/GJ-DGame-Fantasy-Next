using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 自然恢复与主动跳过的声音意图（spec #274 BoardChargeFeedback，票 #280）：页面前台可见时，按会话逻辑时间跟踪全部层都不可用的发射器，
/// 走到截止秒报一次自然恢复（跟着棋子移动、交换）；尚有余量时单层恢复不报。截止秒当秒的点击或自动补位先报恢复、再起飞。
/// 本页跳过充能成功报一次跳过，不再报恢复；失败不报。隐藏、切后台、恢复、读档、清空、重开、合成、耗尽换入同 ID 都不误报，
/// 已错过的不补，重算、重复通知与延迟的提交回调不重复。音效 ID 与实际起播由 PlayMode 同名用例核对。
/// </summary>
internal static class BoardChargeFeedbackCases
{
    private const int Charge = 10;

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardChargeFeedbackRecoversOnceAtTheCutoff), BoardChargeFeedbackRecoversOnceAtTheCutoff),
        (nameof(BoardChargeFeedbackCutoffTapAndAutoEmitCueRecoveryFirst), BoardChargeFeedbackCutoffTapAndAutoEmitCueRecoveryFirst),
        (nameof(BoardChargeFeedbackFollowsMovesAndSwaps), BoardChargeFeedbackFollowsMovesAndSwaps),
        (nameof(BoardChargeFeedbackOnlyWhenEveryLayerWasUsed), BoardChargeFeedbackOnlyWhenEveryLayerWasUsed),
        (nameof(BoardChargeFeedbackSkipCuesOnlyTheSkip), BoardChargeFeedbackSkipCuesOnlyTheSkip),
        (nameof(BoardChargeFeedbackNoReplayWhenHiddenOrRestored), BoardChargeFeedbackNoReplayWhenHiddenOrRestored),
        (nameof(BoardChargeFeedbackNewPieceDropsTheOldCharge), BoardChargeFeedbackNewPieceDropsTheOldCharge)
    ];

    /// <summary>立即播完表现、已开始观察（开页后的第一帧）的棋盘。</summary>
    private static Board Opened(MergeRules rules)
    {
        var board = new Board(rules) { View = { CompletesAtOnce = true } };
        board.Tick();
        return board;
    }

    /// <summary>格 <paramref name="cell"/> 的手动发射器已选中时，再点 <paramref name="times"/> 次，都被接受。</summary>
    private static void Emit(Board board, int cell, int times)
    {
        for (int i = 0; i < times; i++)
        {
            board.Logic.Tap(cell);
            Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, $"格 {cell} 第 {i + 1} 次发射被接受");
        }
    }

    private static MergeSoundCause[] Causes(Board board, int from = 0) => board.View.Cues.Skip(from).Select(cue => cue.Cause).ToArray();

    /// <summary>
    /// 两次用完进入充能：截止秒前一秒不报，走到截止秒报一次（格 0，不是操作）；之后的计时、整体重算、变化通知都不再报。
    /// 恢复后再用完是新一轮充能，到它的截止秒再报一次。
    /// </summary>
    private static void BoardChargeFeedbackRecoversOnceAtTheCutoff()
    {
        var board = Opened(Build(3, "20N 0E 0E 0E 0E 0E", chargeSeconds: Charge));
        board.Logic.Tap(0);
        for (int round = 1; round <= 2; round++)
        {
            Emit(board, 0, 2);
            long end = board.Session.Project().ChargeEndTime(0);
            Check.True(end > board.Session.LogicalTime, $"第 {round} 轮：两次用完进入充能");
            int from = board.View.Cues.Count;
            board.Session.LogicalTime = end - 1;
            board.Tick(3);
            Check.Equal(0, board.View.Cues.Count - from, $"第 {round} 轮：截止前不报");
            board.Session.LogicalTime = end;
            board.Tick();
            Check.Equal(new FakeCue(MergeSoundCause.ChargeRecovered, 0, 0, 0, board.View.Plays.Count, board.View.Feedbacks.Count),
                board.View.Cues.Skip(from).Single(), $"第 {round} 轮：截止秒报一次自然恢复");
            board.Tick(3);
            board.Logic.Refresh();
            board.Logic.OnBoardChanged(board.Session);
            board.Session.LogicalTime = end + 1;
            board.Tick(3);
            Check.Equal(1, board.View.Cues.Count - from, $"第 {round} 轮：计时、重算、变化通知不再报");
        }
    }

    /// <summary>
    /// 截止秒当秒点击（没经过那一秒的计时）：先报恢复，再给这次发射的起飞反馈，各一次。
    /// 自动发射器两次补位用完、截止秒当秒自动补位一枚：同样先报恢复，再起飞。
    /// </summary>
    private static void BoardChargeFeedbackCutoffTapAndAutoEmitCueRecoveryFirst()
    {
        var board = Opened(Build(3, "20N 0E 0E 0E 0E 0E", chargeSeconds: Charge));
        board.Logic.Tap(0);
        Emit(board, 0, 2);
        long end = board.Session.Project().ChargeEndTime(0);
        board.Session.LogicalTime = end;
        int feedbacks = board.View.Feedbacks.Count;
        Emit(board, 0, 1);
        var cue = board.View.Cues.Single();
        Check.Equal(MergeSoundCause.ChargeRecovered, cue.Cause, "截止秒点击：恢复");
        Check.Equal(feedbacks, cue.FeedbacksBefore, "恢复先于这次起飞");
        Check.Equal(feedbacks + 1, board.View.Feedbacks.Count, "这次点击一条起飞反馈");

        // 自动发射器在中心、每层 2 次：开页补位两枚后充能，其余邻格空着。
        var auto = Opened(Build(3, "0E 0E 0E 0E 30N 0E 0E 0E 0E", chargeSeconds: Charge, autoUses: 2));
        auto.Tick(3);
        Check.Equal(2, auto.View.Feedbacks.Count, "开页自动补位两枚");
        long autoEnd = auto.Session.Project().ChargeEndTime(4);
        Check.True(autoEnd > auto.Session.LogicalTime, "自动发射器两次用完进入充能");
        auto.Session.LogicalTime = autoEnd;
        auto.Tick(3);
        Check.Sequence([MergeSoundCause.ChargeRecovered], Causes(auto), "截止秒：恢复一次");
        Check.Equal(2, auto.View.Cues[0].FeedbacksBefore, "恢复先于截止秒的自动补位");
        Check.True(auto.View.Feedbacks.Count > 2, "截止秒自动补位起飞");
        Check.Equal(autoEnd, auto.AutoEmits.Last().After.LogicalTime, "补位就在截止秒");
    }

    /// <summary>充能中的发射器移到空格、再与别的棋子交换：充能跟着棋子，截止秒报一次。</summary>
    private static void BoardChargeFeedbackFollowsMovesAndSwaps()
    {
        var board = Opened(Build(3, "20N 0E 7N 0E 0E 0E", chargeSeconds: Charge));
        board.Logic.Tap(0);
        Emit(board, 0, 2);
        long end = board.Session.Project().ChargeEndTime(0);
        var targets = board.Session.Committed.Select(commit =>
            commit.Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target).ToArray();
        int empty = Enumerable.Range(0, 6).First(cell => board.Session.State.States[cell] == CellState.Empty);
        Check.True(board.Logic.Drag(0, empty), "移到空格");
        Check.True(board.Logic.Drag(empty, 2), "与格 2 的棋子交换");
        Check.Equal(Emitter, board.Session.State.Cells[2], "发射器到了格 2");
        Check.Equal(end, board.Session.Project().ChargeEndTime(2), "充能跟着棋子");
        board.Session.LogicalTime = end - 1;
        board.Tick(3);
        Check.Equal(0, board.View.Cues.Count, $"截止前不报（产物落在 {string.Join(",", targets)}）");
        board.Session.LogicalTime = end;
        board.Tick(3);
        Check.Sequence([MergeSoundCause.ChargeRecovered], Causes(board), "截止秒报一次");
    }

    /// <summary>
    /// 两层、每层 2 次：第一层用完、第二层还有次数时第一层到期不报；两层都用完后最早一层到期报一次，另一层随后到期不报。
    /// </summary>
    private static void BoardChargeFeedbackOnlyWhenEveryLayerWasUsed()
    {
        var board = Opened(Build(3, "20N 0E 0E 0E 0E 0E 0E 0E 0E", chargeSeconds: Charge, emitterLayers: 2));
        long start = board.Session.LogicalTime;
        board.Logic.Tap(0);
        Emit(board, 0, 2);
        Check.Equal(0L, board.Session.Project().ChargeEndTime(0), "第一层用完，第二层还有次数");
        board.Session.LogicalTime = start + Charge;
        board.Tick(3);
        Check.Equal(0, board.View.Cues.Count, "尚有余量时单层恢复不报");

        // 第一层在 +13 秒、第二层在 +15 秒各用完：两层都不可用，最早一层 +23 秒到期，另一层 +25 秒。
        board.Session.LogicalTime = start + Charge + 3;
        Emit(board, 0, 2);
        board.Session.LogicalTime = start + Charge + 5;
        Emit(board, 0, 2);
        long end = board.Session.Project().ChargeEndTime(0);
        Check.Equal(start + 2 * Charge + 3, end, "两层都用完：最早一层的截止秒");
        board.Session.LogicalTime = end;
        board.Tick(3);
        Check.Sequence([MergeSoundCause.ChargeRecovered], Causes(board), "两层都用完后最早一层到期报一次");
        board.Session.LogicalTime = start + 2 * Charge + 5;
        board.Tick(3);
        Check.Equal(1, board.View.Cues.Count, "另一层随后到期不报");
    }

    /// <summary>
    /// 本页跳过充能成功：一条跳过（这次操作的序号、发射器所在格），之后到原截止秒不报恢复。钻石不足跳过失败：不报跳过，到截止秒照常报恢复。
    /// </summary>
    private static void BoardChargeFeedbackSkipCuesOnlyTheSkip()
    {
        var board = Opened(Build(3, "20N 0E 0E 0E 0E 0E", chargeSeconds: Charge));
        board.Logic.Tap(0);
        Emit(board, 0, 2);
        long end = board.Session.Project().ChargeEndTime(0);
        board.Logic.SkipCharge();
        Check.Equal(MergeCommandType.SkipCharge, board.Session.Committed[^1].Command.Kind, "跳过被接受");
        Check.Equal(new FakeCue(MergeSoundCause.ChargeSkipped, 3, 0, 0, board.View.Plays.Count, board.View.Feedbacks.Count),
            board.View.Cues.Single(), "一条跳过：第 3 次操作");
        board.Session.LogicalTime = end;
        board.Tick(3);
        Check.Equal(1, board.View.Cues.Count, "跳过后到原截止秒不报恢复");

        var poor = Opened(Build(3, "20N 0E 0E 0E 0E 0E", Settings(initialDiamond: 0), chargeSeconds: Charge));
        poor.Logic.Tap(0);
        Emit(poor, 0, 2);
        poor.Logic.SkipCharge();
        Check.Equal(MergeRejection.NotEnoughDiamond, poor.Session.Submitted[^1].Rejection, "跳过失败");
        Check.Equal(0, poor.View.Cues.Count, "跳过失败不报");
        poor.Session.LogicalTime = poor.Session.Project().ChargeEndTime(0);
        poor.Tick();
        Check.Sequence([MergeSoundCause.ChargeRecovered], Causes(poor), "跳过失败后照常在截止秒报恢复");
    }

    /// <summary>
    /// 隐藏到截止秒之后再回来：回来时和之后都不补。隐藏后在截止秒前回来：截止秒照常报。
    /// 开页时已过截止秒（重开、刚回前台已到期）：不报。快照恢复、读档、清空后：之前的跟踪作废，到原截止秒不报。
    /// 报过之后重复的变化通知、延迟到达的旧提交回调不重复报。
    /// </summary>
    private static void BoardChargeFeedbackNoReplayWhenHiddenOrRestored()
    {
        var rules = Build(3, "20N 0E 0E 0E 0E 0E", chargeSeconds: Charge);
        Board Charging(out long end)
        {
            var board = Opened(rules);
            board.Logic.Tap(0);
            Emit(board, 0, 2);
            end = board.Session.Project().ChargeEndTime(0);
            return board;
        }

        var hidden = Charging(out long end);
        hidden.Logic.SetForeground(false);
        hidden.Session.LogicalTime = end + 2;
        hidden.Tick(3);
        hidden.Logic.SetForeground(true);
        hidden.Tick(3);
        hidden.Session.LogicalTime = end + 5;
        hidden.Tick(3);
        Check.Equal(0, hidden.View.Cues.Count, "隐藏期间到期：回来后不补");

        var back = Charging(out end);
        back.Session.LogicalTime = end - 5;
        back.Logic.SetForeground(false);
        back.Session.LogicalTime = end - 3;
        back.Logic.SetForeground(true);
        back.Tick();
        back.Session.LogicalTime = end;
        back.Tick();
        Check.Sequence([MergeSoundCause.ChargeRecovered], Causes(back), "截止前回到前台：截止秒照常报");

        // 关页后过了截止秒再开：同一会话换一个新页面。
        var closed = Charging(out end);
        closed.Session.LogicalTime = end + 1;
        var view = new FakeView { CompletesAtOnce = true };
        var reopened = new MergeBoardViewLogic(closed.Session, view, new FakeTexts(), Details());
        closed.Session.Logic = reopened;
        reopened.Refresh();
        for (int i = 0; i < 3; i++)
            reopened.Tick(0, float.PositiveInfinity, introIdle: true, overlayOpen: false);
        Check.Equal(0, view.Cues.Count + closed.View.Cues.Count, "开页时已过截止秒：不报");

        foreach (var (what, restore) in new (string, Action<FakeSession>)[]
                 {
                     ("快照恢复到充能前", session => session.Restore(MergeGame.Create(rules, Fixture.OpeningTime))),
                     ("读档或清空", session => session.StartGmRun(MergeGame.Create(rules, Fixture.OpeningTime)))
                 })
        {
            var board = Charging(out end);
            restore(board.Session);
            board.Tick();
            board.Session.LogicalTime = end;
            board.Tick(3);
            Check.Equal(0, board.View.Cues.Count, $"{what}：到原截止秒不报");
        }

        var late = Charging(out end);
        var stale = late.Session.Committed[^1];
        late.Session.LogicalTime = end;
        late.Tick();
        Check.Equal(1, late.View.Cues.Count, "截止秒报一次");
        late.Logic.OnBoardChanged(late.Session);
        late.Logic.OnCommitted(late.Session, stale);
        late.Session.LogicalTime = end + 1;
        late.Tick(3);
        Check.Equal(1, late.View.Cues.Count, "重复的变化通知、延迟的旧提交回调不重复报");
    }

    /// <summary>
    /// 换成新棋子不沿用旧计时：两枚充能中的同级发射器合成，结果是新发射器，到截止秒不报；
    /// 受控规则把手动发射器的耗尽棋子设成它自己，用完后同格换入同 ID 的新发射器，不进入充能、也不报。
    /// </summary>
    private static void BoardChargeFeedbackNewPieceDropsTheOldCharge()
    {
        var merge = Opened(Build(3, $"{FirstStageEmitter}N {FirstStageEmitter}N 0E 0E 0E 0E", chargeSeconds: Charge));
        merge.Logic.Tap(0);
        Emit(merge, 0, 2);
        long end = merge.Session.Project().ChargeEndTime(0);
        Check.True(end > 0, "格 0 充能中");
        Check.True(merge.Logic.Drag(1, 0), "合成");
        Check.Equal(ProducingEmitter, merge.Session.State.Cells[0], "合成出新发射器");
        merge.Session.LogicalTime = end;
        merge.Tick(3);
        Check.Equal(0, merge.View.Cues.Count, "合成后的新发射器到原截止秒不报");

        var depleted = Opened(Build(3, "20N 0E 0E 0E 0E 0E", chargeSeconds: Charge, emitterDepleted: Emitter));
        depleted.Logic.Tap(0);
        Emit(depleted, 0, 2);
        Check.True(depleted.Session.Committed[^1].Events.Any(item => item.Kind == MergeEventKind.EmitterDepleted), "第二次用完耗尽");
        Check.Equal(Emitter, depleted.Session.State.Cells[0], "同格换入同 ID");
        Check.Equal(0L, depleted.Session.Project().ChargeEndTime(0), "换入的是新发射器，不在充能");
        depleted.Session.LogicalTime += Charge;
        depleted.Tick(3);
        Check.Equal(0, depleted.View.Cues.Count, "耗尽换棋不报");
    }
}
