using System.Collections;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameModule = GameLogic.GameModule;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 自然恢复与主动跳过的声音（spec #274 BoardChargeFeedback，票 #280）：在真实棋盘页上按会话逻辑时间（GM 离线会话的本机单调时钟）
/// 核对截止秒的恢复声、跳过声与不补播。层数、同秒先后、恢复和延迟回调等判定由 GameClientTests 同名用例覆盖。
/// 受控棋盘见 <see cref="ArrangeChargeBoard"/>；声音去向从 <see cref="MergeFeedbackOutput.SoundRecorded"/> 取。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 点一次进入充能：逻辑时间走到截止秒的那一帧（或下一帧）发起一次恢复声并实际起播，遮罩同时消失，之后不再响，不震。
    /// 再充能一次，把发射器移到空格、再与填充棋子交换：到截止秒在交换后的格子恢复，只响一次。
    /// 再充能一次后点跳过：跳过声一次，过了原截止秒也没有恢复声。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardChargeFeedbackPlaysOnceAtTheCutoffAndOnSkip() =>
        Run(OnLoggedBoard(ArrangeChargeBoard, BoardChargeFeedbackCutoffSteps));

    private static IEnumerator BoardChargeFeedbackCutoffSteps(IMergeBoardSession session, FeedbackLog log)
    {
        long end = 0;
        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        Assert.That(ChargeActive(CH_EMITTER), Is.True, "充能遮罩");
        yield return Capture("board-charge-charging");
        var mark = log.Mark();
        int crossed = -1;
        yield return WaitFor(() =>
        {
            if (crossed < 0 && session.LogicalTime >= end)
                crossed = Time.frameCount;
            return Recovered(log, mark).Any();
        }, "到截止秒发起恢复声", CH_CHARGE_SECONDS + 3);
        var requested = Recovered(log, mark).Single();
        Assert.That(requested.Frame - crossed, Is.InRange(0, 1), "逻辑时间走到截止秒的那一帧或下一帧发起");
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargeRecovered, SOUND_CHARGE_RECOVERED, 1, "自然恢复");
        Assert.That(ChargeActive(CH_EMITTER), Is.False, "遮罩消失");
        yield return Capture("board-charge-recovered");
        yield return NextLogicalSecond(session, "恢复后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark).Count(), Is.EqualTo(1), "之后不再响");

        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        mark = log.Mark();
        int empty = Enumerable.Range(CH_DEPLETE + 1, session.State.Cells.Count - CH_DEPLETE - 1)
            .First(cell => session.State.States[cell] == CellState.Empty);
        yield return Drag(CH_EMITTER, empty);
        yield return Drag(empty, CH_PRODUCT);
        Assert.That(session.State.ChargeEndTime(CH_PRODUCT), Is.EqualTo(end), "移动、交换后充能跟着发射器到了填充棋子的格子");
        Assert.That(session.LogicalTime, Is.LessThan(end), "移动、交换在截止秒前做完");
        yield return WaitFor(() => Recovered(log, mark).Any(), "移动交换后到截止秒发起恢复声", CH_CHARGE_SECONDS + 3);
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargeRecovered, SOUND_CHARGE_RECOVERED, 1, "移动交换后的自然恢复");
        Assert.That(ChargeActive(CH_PRODUCT), Is.False, "交换后的格子遮罩消失");
        yield return NextLogicalSecond(session, "恢复后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark).Count(), Is.EqualTo(1), "只响一次");

        yield return ChargeEmitter(CH_PRODUCT, value => end = value);
        mark = log.Mark();
        yield return Click(Find("m_btnSkipCharge"));
        Assert.That(session.State.ChargeEndTime(CH_PRODUCT), Is.Zero, "跳过成功");
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargeSkipped, SOUND_CHARGE_SKIPPED, 1, "跳过充能");
        yield return WaitForIdle();
        Assert.That(ChargeActive(CH_PRODUCT), Is.False, "跳过后遮罩消失");
        yield return CaptureSettled("board-charge-skipped");
        yield return WaitFor(() => session.LogicalTime > end, "过了原截止秒", CH_CHARGE_SECONDS + 3);
        yield return Frames(5);
        Assert.That(Recovered(log, mark), Is.Empty, "跳过后没有恢复声");
        AssertBoard(session.State);
    }

    /// <summary>
    /// 不误报、不补播：充能中被真实全屏窗口盖住，盖着时过了截止秒再露出，露出的首帧和之后都没有恢复声（遮罩已消失）；
    /// 切后台到截止秒之后再回来、GM 清空、关页过了截止秒再开，同样没有；受控发射器用完即耗尽成同 ID 的新发射器，不进入充能、也不响。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardChargeFeedbackNeverReplaysMissedRecoveries() =>
        Run(OnLoggedBoard(ArrangeChargeBoard, BoardChargeFeedbackMissedSteps));

    private static IEnumerator BoardChargeFeedbackMissedSteps(IMergeBoardSession session, FeedbackLog log)
    {
        long end = 0;
        var mark = log.Mark();
        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        GameModule.UIModule.ShowWindow<GameMainUI>();
        try
        {
            yield return WaitFor(() => !Board().IsVisible, "全屏窗口盖住棋盘页");
            yield return Capture("board-charge-covered");
            yield return WaitFor(() => session.LogicalTime > end, "盖着时过了截止秒", CH_CHARGE_SECONDS + 3);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GameMainUI>();
        }
        yield return WaitFor(() => Board().IsVisible, "棋盘页重新露出");
        Assert.That(Recovered(log, mark), Is.Empty, "露出的首帧没有恢复声");
        yield return Capture("board-charge-uncovered");
        yield return NextLogicalSecond(session, "露出后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark), Is.Empty, "露出之后也不补");
        Assert.That(ChargeActive(CH_EMITTER), Is.False, "遮罩已消失");

        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        SimulatePause(true);
        yield return WaitFor(() => session.LogicalTime > end, "后台时过了截止秒", CH_CHARGE_SECONDS + 3);
        SimulatePause(false);
        yield return NextLogicalSecond(session, "回前台后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark), Is.Empty, "后台到期：回来不补");

        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        yield return ClickDetailButton(Find("m_btnClear"));
        yield return ClickDetailButton(Find("m_btnClear"));
        yield return WaitForIdle();
        Assert.That(session.State.ChargeEndTime(CH_EMITTER), Is.Zero, "清空后是开局的新发射器");
        yield return WaitFor(() => session.LogicalTime > end + 1, "过了原截止秒", CH_CHARGE_SECONDS + 3);
        Assert.That(Recovered(log, mark), Is.Empty, "清空后不误报");

        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        yield return WaitFor(() => session.LogicalTime > end, "关着时过了截止秒", CH_CHARGE_SECONDS + 3);
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session);
        yield return NextLogicalSecond(session, "重开后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark), Is.Empty, "重开时已到期：不报");

        yield return ChargeEmitter(CH_DEPLETE);
        Assert.That(session.State.Cells[CH_DEPLETE], Is.EqualTo(session.Rules.Pieces[session.State.Cells[CH_DEPLETE]].Emitter
            .DepletedPieceId), "用完即耗尽成同 ID");
        Assert.That(session.State.ChargeEndTime(CH_DEPLETE), Is.Zero, "同格换入的新发射器不在充能");
        // 自然恢复只跟踪截止秒不为 0 的发射器（GameClientTests BoardChargeFeedbackNewPieceDropsTheOldCharge），再走一秒足以看出误报。
        yield return NextLogicalSecond(session, "耗尽后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark), Is.Empty, "耗尽换棋不报");
        Assert.That(log.HapticsSince(mark).Length, Is.EqualTo(5), "只有五次点击发射的轻震");
        AssertBoard(session.State);
        yield return CaptureSettled("board-charge-missed-after");
    }

    /// <summary>负向断言的等待：会话逻辑时间再走一秒，再等两帧让界面逻辑推进过它（自然恢复每帧按逻辑时间判断）。</summary>
    internal static IEnumerator NextLogicalSecond(IMergeBoardSession session, string what)
    {
        long now = session.LogicalTime;
        yield return WaitFor(() => session.LogicalTime > now, what, 3);
        yield return Frames(2);
    }

    /// <summary>自 <paramref name="mark"/> 起发起的恢复声。</summary>
    internal static System.Collections.Generic.IEnumerable<MergeSoundRecord> Recovered(FeedbackLog log, (int Sounds, int Haptics) mark) =>
        log.SoundsSince(mark).Where(item => item.Cause == MergeSoundCause.ChargeRecovered && item.Outcome == MergeSoundOutcome.Requested);

    private static UIWindow Board() => GameModule.UIModule.GetWindow<GmMergeBoardUI>();
}
