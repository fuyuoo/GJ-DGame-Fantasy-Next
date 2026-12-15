using System;
using System.Collections;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameModule = GameLogic.GameModule;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 发射拒绝与满包的声音（spec #274 BoardRejectionFeedback，票 #280）：在真实棋盘页上逐次核对拒绝的音效 ID、发起与实际起播、
/// 没有触感、原提示与回源。意图的判定（原指令与原因、预检拦下、没提交、其他拒绝）由 GameClientTests 同名用例覆盖；
/// 体力不足只开弹窗见 <c>StaminaPopupOpensWhenATapIsRejected</c>。声音去向从 <see cref="MergeFeedbackOutput.SoundRecorded"/> 取。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int SOUND_CHARGING_REJECT = 1100030, SOUND_BOARD_FULL_REJECT = 1100089, SOUND_BAG_FULL_REJECT = 1100088,
        SOUND_CHARGE_RECOVERED = 1100095, SOUND_CHARGE_SKIPPED = 1100090;
    // 棋盘已满、背包已满的原提示。
    private const int TEXT_BOARD_FULL = 51000021, TEXT_BAG_FULL = 51000024;

    // 充能用的受控棋盘（7 列）：两个手动发射器每层 1 次、1 层、充能 CH_CHARGE_SECONDS 秒，都只产出一种不能合成的填充棋子；
    // CH_DEPLETE 用完即耗尽成它自己（同格换入同 ID 的新发射器）。CH_PRODUCT 是一枚填充棋子，其余全空。
    private const int CH_EMITTER = 22, CH_PRODUCT = 24, CH_DEPLETE = 40, CH_EMPTY = 0, CH_CHARGE_SECONDS = 4;

    /// <summary>
    /// 满盘（BoardPointer 的满包棋盘）：点击发射器被拒两次，各播一次满盘拒绝声；GM 直接提交的满盘没有声音。
    /// 发射器拖进背包是不能入包，只有原提示；单格背包满时再拖一枚，播满包拒绝声，棋子回到原格。
    /// 满盘时背包取出、临时奖励仓领取被拒，各播一次满盘拒绝声。腾出格子后领取、取出成功，没有拒绝声。全程不震，原提示照旧。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardRejectionFeedbackPlaysForBoardAndBagFull() =>
        Run(OnLoggedBoard(ArrangeFullBagBoard, BoardRejectionFeedbackFullSteps));

    private static IEnumerator BoardRejectionFeedbackFullSteps(IMergeBoardSession session, FeedbackLog log)
    {
        var start = session.State;
        yield return Tap(POINTER_EMITTER);
        var mark = log.Mark();
        for (int i = 0; i < 2; i++)
        {
            yield return Tap(POINTER_EMITTER);
            yield return WaitForTip(TEXT_BOARD_FULL, $"第 {i + 1} 次：棋盘已满的原提示");
        }
        Assert.That(session.State, Is.SameAs(start), "满盘不产出");
        yield return AssertCueSounds(log, mark, MergeSoundCause.BoardFullRejected, SOUND_BOARD_FULL_REJECT, 2, "点击发射器满盘两次");
        yield return Capture("board-rejection-board-full");

        mark = log.Mark();
        Assert.That(session.TrySubmit(MergeCommand.TapEmitter(POINTER_EMITTER), out var gm) && gm == MergeRejection.BoardFull, Is.True,
            "GM 直接提交满盘被拒");
        yield return DragToBag(POINTER_EMITTER);
        yield return WaitForTip(Texts.CannotStore, "不能入包的原提示");
        yield return Frames(10);
        Assert.That(log.SoundsSince(mark), Is.Empty, "GM 满盘、不能入包没有声音");

        int stored = start.Cells[POINTER_A];
        yield return DragToBag(POINTER_A);
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { stored }), "第一枚入包");
        mark = log.Mark();
        yield return DragToBag(POINTER_B);
        yield return WaitForTip(TEXT_BAG_FULL, "背包已满的原提示");
        Assert.That(session.State.Cells[POINTER_B], Is.EqualTo(start.Cells[POINTER_B]), "满包：棋子留在原格");
        AssertBoard(session.State);
        yield return AssertCueSounds(log, mark, MergeSoundCause.BagFullRejected, SOUND_BAG_FULL_REJECT, 1, "拖入满包");
        yield return CaptureSettled("board-rejection-bag-full");

        yield return PutPiece(session, POINTER_A, stored);
        yield return ClickDetailButton(Find("m_btnBag"));
        try
        {
            yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包");
            yield return WaitForIcons(session);
            mark = log.Mark();
            yield return ClickDetailButton(BagSlot(0, "m_btnPiece"));
            yield return WaitForTip(TEXT_BOARD_FULL, "背包取出：棋盘已满的原提示");
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { stored }), "没取出");
            yield return AssertCueSounds(log, mark, MergeSoundCause.BoardFullRejected, SOUND_BOARD_FULL_REJECT, 1, "背包取出满盘");
            yield return Capture("board-rejection-take-board-full");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        }
        yield return Frames(2);

        Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(stored), out var depot) && depot == MergeRejection.None, Is.True,
            "GM 往临时奖励仓放一件");
        yield return WaitFor(() => Exists("MergeRewardDepot"), "临时奖励仓入口出现");
        yield return WaitForIdle();
        mark = log.Mark();
        yield return Click(Find(Find("MergeRewardDepot"), "m_btnDepot"));
        yield return WaitForTip(TEXT_BOARD_FULL, "领取：棋盘已满的原提示");
        Assert.That(session.State.RewardDepot, Is.EqualTo(new[] { stored }), "没领取");
        yield return AssertCueSounds(log, mark, MergeSoundCause.BoardFullRejected, SOUND_BOARD_FULL_REJECT, 1, "临时奖励仓领取满盘");

        // 腾出格子后领取与取出：照常入盘，没有拒绝声。
        mark = log.Mark();
        yield return FreeCell(POINTER_A);
        yield return Click(Find(Find("MergeRewardDepot"), "m_btnDepot"));
        yield return WaitForIdle();
        Assert.That(session.State.RewardDepot, Is.Empty, "领取成功");
        Assert.That(session.State.Cells[POINTER_A], Is.EqualTo(stored), "领到腾出的格子");
        yield return FreeCell(POINTER_A);
        yield return ClickDetailButton(Find("m_btnBag"));
        try
        {
            yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包");
            yield return WaitForIcons(session);
            yield return ClickDetailButton(BagSlot(0, "m_btnPiece"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        }
        yield return WaitForIdle();
        Assert.That(session.State.Backpack, Is.Empty, "取出成功");
        Assert.That(session.State.Cells[POINTER_A], Is.EqualTo(stored), "取到腾出的格子");
        yield return Frames(10);
        Assert.That(log.SoundsSince(mark), Is.Empty, "领取、取出成功没有拒绝声");
        Assert.That(log.HapticsSince(default), Is.Empty, "全程不震");
        AssertBoard(session.State);
        yield return CaptureSettled("board-rejection-after-claims");
    }

    /// <summary>
    /// 受控发射器每层 1 次：点一次产出后充能中，再点两次各被拒一次，各播一次充能中拒绝声（不震），原提示照旧，不产出。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardRejectionFeedbackPlaysForEachChargingTap() =>
        Run(OnLoggedBoard(ArrangeChargeBoard, BoardRejectionFeedbackChargingSteps));

    private static IEnumerator BoardRejectionFeedbackChargingSteps(IMergeBoardSession session, FeedbackLog log)
    {
        yield return ChargeEmitter(CH_EMITTER);
        var charging = session.State;
        var mark = log.Mark();
        for (int i = 0; i < 2; i++)
        {
            yield return Tap(CH_EMITTER);
            yield return WaitForTip(Texts.Charging, $"第 {i + 1} 次：充能中的原提示");
        }
        Assert.That(session.State, Is.SameAs(charging), "充能中不产出");
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargingRejected, SOUND_CHARGING_REJECT, 2, "充能中点击两次");
        yield return Capture("board-rejection-charging");
    }

    /// <summary>
    /// 受控配置关掉音效：充能中被拒照旧提示、没有声音请求；到截止秒自然恢复没有声音，遮罩照常消失，再点照常产出；拖入满包照旧提示并回源。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardRejectionFeedbackSilentWithSoundOff() =>
        Run(OnLoggedBoard(ArrangeChargeBoard, BoardRejectionFeedbackSilentSteps, () =>
        {
            var config = BoardFeedbackConfigMgr.Instance.Settings.Config.DeepCopy();
            config.SoundEnabled = false;
            return Feedback(config);
        }));

    private static IEnumerator BoardRejectionFeedbackSilentSteps(IMergeBoardSession session, FeedbackLog log)
    {
        long end = 0;
        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        yield return Tap(CH_EMITTER);
        yield return WaitForTip(Texts.Charging, "关音效：充能中的原提示");
        yield return WaitFor(() => session.LogicalTime >= end && !ChargeActive(CH_EMITTER), "关音效：到截止秒遮罩消失",
            CH_CHARGE_SECONDS + 3);
        int before = session.State.Cells.Count(piece => piece != 0);
        yield return Tap(CH_EMITTER);
        yield return WaitForIdle();
        Assert.That(session.State.Cells.Count(piece => piece != 0), Is.EqualTo(before + 1), "关音效：恢复后照常产出");
        Assert.That(log.Sounds, Is.Empty, "关音效：没有声音请求");
        AssertBoard(session.State);
        yield return CaptureSettled("board-rejection-sound-off");
    }

    /// <summary>
    /// 自 <paramref name="mark"/> 起起因为 <paramref name="cause"/> 的声音：发起 <paramref name="count"/> 条 <paramref name="soundId"/>，
    /// 都实际起播（等最多 3 秒），没有别的去向；这期间没有触感。
    /// </summary>
    internal static IEnumerator AssertCueSounds(FeedbackLog log, (int Sounds, int Haptics) mark, MergeSoundCause cause, int soundId,
        int count, string what)
    {
        MergeSoundRecord[] Records() => log.SoundsSince(mark).Where(item => item.Cause == cause).ToArray();
        yield return WaitFor(() => Records().Count(item => item.Outcome != MergeSoundOutcome.Requested) >= count,
            $"{what}：{count} 条音效都有去向", 3);
        var records = Records();
        Assert.That(records.Where(item => item.Outcome == MergeSoundOutcome.Requested).Select(item => item.SoundId),
            Is.EqualTo(Enumerable.Repeat(soundId, count)), $"{what}：发起的音效");
        Assert.That(records.Count(item => item.Outcome == MergeSoundOutcome.Started), Is.EqualTo(count), $"{what}：都实际起播");
        Assert.That(records, Has.Length.EqualTo(2 * count), $"{what}：没有别的去向");
        Assert.That(log.HapticsSince(mark), Is.Empty, $"{what}：不震");
    }

    /// <summary>等提示框显示文本 <paramref name="textId"/>（提示窗口首次打开要等加载）。</summary>
    private static IEnumerator WaitForTip(int textId, string what) => WaitFor(() => TipText() == G.R(textId), what, 3);

    /// <summary>选中格 <paramref name="cell"/> 的普通棋子，出售或删除，等落定。</summary>
    private static IEnumerator FreeCell(int cell)
    {
        yield return Tap(cell);
        yield return Click(Find(Exists("m_btnSell") ? "m_btnSell" : "m_btnDelete"));
        yield return WaitForIdle();
    }

    /// <summary>先点空格取消选中，再选中格 <paramref name="emitter"/> 的发射器点一次产出、进入充能，等落定；给出截止秒。</summary>
    private static IEnumerator ChargeEmitter(int emitter, Action<long> end = null)
    {
        var session = (IMergeBoardSession)s_sessionField.GetValue(null);
        yield return Tap(CH_EMPTY);
        yield return Tap(emitter);
        int before = session.State.Cells.Count(piece => piece != 0);
        yield return Tap(emitter);
        Assert.That(session.State.Cells.Count(piece => piece != 0), Is.EqualTo(before + 1), $"格 {emitter} 产出一枚");
        long chargeEnd = session.State.ChargeEndTime(emitter);
        yield return WaitForIdle();
        end?.Invoke(chargeEnd);
    }

    /// <summary>
    /// 在受控棋盘上执行 <paramref name="steps"/>：开页前接上反馈记录端，<paramref name="settings"/> 给出时换成受控反馈配置；结束后都恢复。
    /// </summary>
    private static IEnumerator OnLoggedBoard(Action<MergeRules, MergeRuleSources> arrange,
        Func<IMergeBoardSession, FeedbackLog, IEnumerator> steps, Func<BoardFeedbackSettings> settings = null)
    {
        yield return LoadLogin();
        var log = new FeedbackLog();
        try
        {
            MergeFeedbackOutput.OverrideForTests(settings?.Invoke());
            yield return OnPointerBoard(session => steps(session, log), arrange);
        }
        finally
        {
            MergeFeedbackOutput.OverrideForTests(null);
            log.Dispose();
        }
    }

    /// <summary>充能用的受控棋盘，见 <see cref="CH_EMITTER"/> 处的说明；钻石 100 够跳过充能。</summary>
    private static void ArrangeChargeBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var pieces = production.Pieces.Values.OrderBy(piece => piece.Id).ToArray();
        var manuals = pieces.Where(piece => piece.Emitter?.Mode == EmitMode.Manual).ToArray();
        var filler = pieces.First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId == 0);
        MergeEmitterRule Rule(MergePiece piece, int depleted) => new(mode: piece.Emitter.Mode,
            dropBag: new[] { new PieceCount(filler.Id, 1) }, usesPerLayer: 1, layers: 1, chargeSeconds: CH_CHARGE_SECONDS,
            skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: depleted);
        var settings = production.Settings;
        tables.Settings = BagSettings(settings, settings.BackpackInitialSlots, settings.BackpackMaxSlots, 100);
        tables.Pieces = pieces.Select(piece =>
            piece.Id == manuals[0].Id ? WithRules(piece, piece.AfterMergeDrops, Rule(piece, 0)) :
            piece.Id == manuals[1].Id ? WithRules(piece, piece.AfterMergeDrops, Rule(piece, piece.Id)) :
            piece).ToArray();
        ArrangeCells(production, tables, index => index switch
        {
            CH_EMITTER => (manuals[0].Id, CellState.Normal),
            CH_DEPLETE => (manuals[1].Id, CellState.Normal),
            CH_PRODUCT => (filler.Id, CellState.Normal),
            _ => (0, CellState.Empty)
        });
    }
}
