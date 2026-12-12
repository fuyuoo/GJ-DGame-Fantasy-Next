using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 时间驱动的显示（原 PlayMode <c>TimedChangesShowWithoutInput</c>、<c>SkippingAChargeRecomputesTheNextChangePoint</c>，
/// 以及 <c>IdleBoardTicksTheCountdownWithoutRedrawingOtherCells</c> 的逻辑部分）。逻辑时间由假会话推进，每次推进后调一次 Tick：
/// 走到新的一秒只更新计时（<see cref="FakeView.ShowTimers"/>），到达变化点才整体重新显示（<see cref="FakeView.Render"/>）。
/// </summary>
internal static class TimerCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BubbleConfirmationExpiresEvenBeforeTheNextTick), BubbleConfirmationExpiresEvenBeforeTheNextTick),
        (nameof(TimedChangesRefreshAtTheNextChangePoint), TimedChangesRefreshAtTheNextChangePoint),
        (nameof(SkippingAChargeRecomputesTheNextChangePoint), SkippingAChargeRecomputesTheNextChangePoint),
        (nameof(IdleTickUpdatesTimersWithoutAFullRender), IdleTickUpdatesTimersWithoutAFullRender)
    ];

    private const int EmitterCell = 0;

    private static void BubbleConfirmationExpiresEvenBeforeTheNextTick()
    {
        foreach (bool tickFirst in new[] { true, false })
        {
            var board = new Board(Build(2, "0E 11B", Settings(initialStamina: 0, staminaRecoverSeconds: 10)));
            Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(0, StaminaResource, 5), out var result)
                       && result == MergeRejection.None, "放入限时气泡");
            board.View.CompleteAll();
            board.Logic.Tap(0);
            board.Logic.RequestPopBubble();
            var request = board.Logic.PendingBubble;
            board.Session.LogicalTime += 4;
            board.Tick();
            Check.True(request != null && request == board.Logic.PendingBubble, "截止前仍在确认");
            Check.Equal(6L, board.View.Data.StaminaCountdown, "确认期间计时继续");
            board.Session.LogicalTime++;
            if (tickFirst)
            {
                board.Tick();
                Check.True(board.Logic.PendingBubble == null, "到期立即关闭");
            }
            request.Confirm(skipReminder: true);
            Check.Equal(1, board.Session.Submitted.Count, "截止时点确认不提交");
            Check.Equal(Replacement, board.View.Data.Cells[0].Piece, "显示自动到期的替代棋子");

            board.Logic.Tap(1);
            board.Logic.RequestPopBubble();
            board.Session.LogicalTime += 60;
            board.Tick();
            var initial = board.Logic.PendingBubble;
            Check.True(initial != null, "失效未记住免提醒，初始气泡无期限");
            initial.Confirm(skipReminder: false);
            Check.Equal(MergeCommandType.PopBubble, board.Session.Committed[^1].Command.Kind, "无期限气泡可确认");
        }
    }

    /// <summary>
    /// 体力 3 秒恢复、充能 8 秒、气泡 5 秒。不操作时：体力到点加一，充能遮罩逐秒收起、结束时清零并显示体力角标，
    /// 气泡到点变成替换棋子；每个变化点只整体重新显示一次，其余秒只更新计时。
    /// </summary>
    private static void TimedChangesRefreshAtTheNextChangePoint()
    {
        const int recover = 3, charge = 8, bubbleSeconds = 5;
        var board = new Board(Build(3, "20N 0E 0E 0E 0E 0E", Settings(staminaRecoverSeconds: recover),
            chargeSeconds: charge, bubbleSeconds: bubbleSeconds));
        long start = Fixture.OpeningTime;
        board.ProduceTwice(EmitterCell);
        board.View.CompleteAll();
        var produced = Enumerable.Range(0, 6).Where(cell => board.Session.State.Cells[cell] == Produced).ToArray();
        board.Logic.Drag(produced[1], produced[0]);
        Check.Equal(MergeCommandType.Drag, board.Session.Committed[^1].Command.Kind, "两件产物合成");
        board.View.CompleteAll();
        int bubble = Enumerable.Range(0, 6).Single(cell => board.Session.State.States[cell] == CellState.Bubble);
        var data = board.View.Data;
        Check.Equal(StaminaMax - 2 * EmitterStaminaCost, data.Stamina, "产出两次后的体力");
        Check.Equal(1f, data.Charges[EmitterCell], "刚进入充能时遮罩是满的");
        Check.Equal((long)recover, data.StaminaCountdown, "体力恢复倒计时");
        Check.Equal(new MergeCellView(StaminaResource, CellState.Bubble, 0, 0, MergeMaxLevelMark.None, MergeEmitterBadge.None), data.Cells[bubble], "气泡落地");

        void At(long second, bool changes, string what)
        {
            int renders = board.View.Renders, timers = board.View.TimerUpdates;
            board.Session.LogicalTime = start + second;
            board.Tick();
            Check.Equal(renders + (changes ? 1 : 0), board.View.Renders, $"第 {second} 秒{what}：整体重新显示次数");
            Check.Equal(timers + (changes ? 0 : 1), board.View.TimerUpdates, $"第 {second} 秒{what}：只更新计时的次数");
        }

        At(1, false, "");
        Check.Equal(7f / charge, data.Charges[EmitterCell], "充能遮罩逐秒收起");
        Check.Equal((long)recover - 1, data.StaminaCountdown, "倒计时逐秒减少");
        At(2, false, "");
        At(recover, true, "体力恢复");
        Check.Equal(StaminaMax - 1, data.Stamina, "体力到点加一");
        At(4, false, "");
        Check.Equal(CellState.Bubble, data.Cells[bubble].State, "气泡到点前仍是气泡");
        At(bubbleSeconds, true, "气泡到期");
        Check.Equal(new MergeCellView(Replacement, CellState.Normal, 0, 0, MergeMaxLevelMark.Mark, MergeEmitterBadge.None), data.Cells[bubble],
            "气泡到点变成替换棋子（链顶，带满级标）");
        At(2 * recover, true, "体力恢复");
        Check.Equal(StaminaMax, data.Stamina, "体力恢复到上限");
        Check.Equal(-1L, data.StaminaCountdown, "体力满后不显示倒计时");
        At(7, false, "");
        Check.Equal(1f / charge, data.Charges[EmitterCell], "充能遮罩逐秒收起");
        At(charge, true, "充能结束");
        Check.Equal(0f, data.Charges[EmitterCell], "充能结束遮罩清零");
        Check.Equal(MergeEmitterBadge.StarAndStamina, data.Cells[EmitterCell].EmitterBadge, "充能结束后显示体力角标");
    }

    /// <summary>
    /// 体力 4 秒恢复、充能 2 秒：充能中跳过后遮罩和跳过价格立即消失、钻石立即扣；
    /// 跳过前求出的充能结束时间不再触发整体重新显示，体力仍在下一点恢复的时间到账。
    /// </summary>
    private static void SkippingAChargeRecomputesTheNextChangePoint()
    {
        const int recover = 4, charge = 2;
        var board = new Board(Build(3, "20N 0E 0E 0E 0E 0E", Settings(staminaRecoverSeconds: recover), chargeSeconds: charge));
        long start = Fixture.OpeningTime;
        board.ProduceTwice(EmitterCell);
        board.View.CompleteAll();
        var data = board.View.Data;
        board.Session.LogicalTime = start + 1;
        board.Tick();
        Check.Equal(0.5f, data.Charges[EmitterCell], "充能中");
        Check.Equal(SkipPrice, data.SkipPrice, "选中充能中的发射器显示跳过价格");

        int diamond = board.Session.State.Diamond;
        board.Logic.SkipCharge();
        Check.Equal(0L, board.Session.State.ChargeEndTime(EmitterCell), "跳过后发射器恢复可用");
        Check.Equal(0f, data.Charges[EmitterCell], "跳过后充能遮罩立即消失");
        Check.Equal(-1, data.SkipPrice, "跳过后跳过按钮隐藏");
        Check.Equal(diamond - SkipPrice, data.Diamond, "跳过的钻石立即扣");

        int renders = board.View.Renders;
        board.Session.LogicalTime = start + charge;
        board.Tick();
        Check.Equal(renders, board.View.Renders, "跳过前的充能结束时间不再整体重新显示");
        board.Session.LogicalTime = start + recover - 1;
        board.Tick();
        Check.Equal(StaminaMax - 2 * EmitterStaminaCost, data.Stamina, "体力恢复前");
        board.Session.LogicalTime = start + recover;
        board.Tick();
        Check.Equal(renders + 1, board.View.Renders, "体力恢复时整体重新显示");
        Check.Equal(StaminaMax - 2 * EmitterStaminaCost + 1, data.Stamina, "下一点体力按时到账");
    }

    /// <summary>体力 600 秒恢复、开局为 0、不操作：逐秒只更新倒计时，不整体重新显示；同一秒内多次 Tick 不重复更新。</summary>
    private static void IdleTickUpdatesTimersWithoutAFullRender()
    {
        const int recover = 600;
        var board = new Board(Build(2, "5N 0E 7N 0E", Settings(initialStamina: 0, staminaRecoverSeconds: recover)));
        long start = Fixture.OpeningTime;
        int renders = board.View.Renders;
        Check.Equal((long)recover, board.View.Data.StaminaCountdown, "开局倒计时");

        board.Session.LogicalTime = start + 1;
        board.Tick();
        Check.Equal(1, board.View.TimerUpdates, "走到新的一秒更新一次计时");
        Check.Equal((long)recover - 1, board.View.Data.StaminaCountdown, "倒计时逐秒变化");
        board.Tick(3);
        Check.Equal(1, board.View.TimerUpdates, "同一秒内不重复更新");
        board.Session.LogicalTime = start + 2;
        board.Tick();
        Check.Equal(2, board.View.TimerUpdates, "下一秒再更新一次");
        Check.Equal((long)recover - 2, board.View.Data.StaminaCountdown, "倒计时逐秒变化");
        Check.Equal(renders, board.View.Renders, "空闲计时不整体重新显示（格子和订单栏不动）");
    }
}
