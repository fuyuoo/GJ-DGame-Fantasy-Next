using System.Collections;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine.TestTools;

/// <summary>
/// 声震连续操作一局（spec #274，票 #281）GM 一路：在 GM 离线棋盘上按一局的顺序连续做发射、特殊落地、充能中被拒、自然恢复、跳过、合成，
/// 中间插入快照恢复，再逐个切开关、让设备与声音失败。逐动作核对音效 ID、去向、触感档位与次数，以及恢复后不补播、失败后照常解锁。
/// 联机一路见 <c>OnlineMergeBoardTests.BoardFeedbackRoundOnlineNeverReplays</c>。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：左上角 609 只产 505（3 档）、每层 1 次、1 层、充能 CH_CHARGE_SECONDS 秒；右上角 404 只产 302（1 档）、每层 40 次；
    // 第 3 行两枚 1 级可合成产品；其余全空。钻石 100 够跳过充能。
    private const int RD_609 = 0, RD_404 = 6, RD_P1 = 14;

    /// <summary>
    /// 一局里依次：点 609 起飞一次发射音效与轻震、落地 3 档 1100029（不震）并进入充能；再点被拒 1100030；到截止秒自然恢复 1100095 一次；
    /// 再发射后跳过 1100090，过了原截止秒不报恢复；1 级合成 1100008 与中震。产物在飞时快照恢复：不查档、不补特殊落地；
    /// 充能中被拒后快照恢复不补拒绝声，截止秒仍只报一次恢复。最后点 404：关音效、关震动、两者都关各自独立，设备抛错与音效缺失时照常落地、解锁。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardFeedbackRoundOnGmBoard() => Run(OnRoundBoard(BoardFeedbackRoundGmSteps));

    private static IEnumerator BoardFeedbackRoundGmSteps(IMergeBoardSession session, FeedbackLog log, LandingLog landings)
    {
        using var commits = new CommitLog(session);

        // 发射、3 档特殊落地、进入充能。
        yield return SelectEmitter(RD_609);
        var mark = log.Mark();
        yield return Tap(RD_609);
        Assert.That(commits.Commits.Last().Command, Is.EqualTo(MergeCommand.TapEmitter(RD_609)), "点 609 产出");
        long end = session.State.ChargeEndTime(RD_609);
        Assert.That(end, Is.Positive, "一层一次：发射后进入充能");
        yield return WaitFor(() => landings.Records.Count == 1, "609 产物落地");
        Assert.That(landings.Records.Select(record => (record.Feedback.EmitterId, record.Feedback.Piece, record.Tier)),
            Is.EqualTo(new[] { (609, 505, 3) }), "落地按 609→505 命中 3 档");
        Assert.That(PlaysHighTier(landings.Records[0].Feedback.Cell), Is.True, "落点高档粒子");
        yield return AssertCauseSounds(log, mark, MergeSoundCause.Emit, SOUND_EMIT, 1, "发射");
        yield return AssertSpecialSounds(log, mark, 1, "3 档落地");
        Assert.That(log.HapticsSince(mark).Select(report => (report.DurationMs, report.Amplitude)), Is.EqualTo(new[] { LightHaptic }),
            "起飞轻震一次，落地不震");
        yield return Capture("board-feedback-round-gm-landing");
        yield return WaitForIdle();

        // 充能中被拒、到截止秒自然恢复。
        mark = log.Mark();
        yield return Tap(RD_609);
        yield return WaitForTip(Texts.Charging, "充能中的原提示");
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargingRejected, SOUND_CHARGING_REJECT, 1, "充能中被拒");
        yield return WaitFor(() => Recovered(log, mark).Any(), "到截止秒自然恢复", CH_CHARGE_SECONDS + 3);
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargeRecovered, SOUND_CHARGE_RECOVERED, 1, "自然恢复");
        Assert.That(ChargeActive(RD_609), Is.False, "遮罩消失");
        yield return NextLogicalSecond(session, "恢复后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark).Count(), Is.EqualTo(1), "只报一次");

        // 再发射后跳过：跳过声一次，过了原截止秒不报恢复。
        landings.Records.Clear();
        yield return Tap(RD_609);
        end = session.State.ChargeEndTime(RD_609);
        yield return WaitFor(() => landings.Records.Count == 1, "第二枚落地");
        yield return WaitForIdle();
        mark = log.Mark();
        yield return Click(Find("m_btnSkipCharge"));
        Assert.That(session.State.ChargeEndTime(RD_609), Is.Zero, "跳过成功");
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargeSkipped, SOUND_CHARGE_SKIPPED, 1, "跳过充能");
        yield return WaitFor(() => session.LogicalTime > end, "过了原截止秒", CH_CHARGE_SECONDS + 3);
        yield return Frames(5);
        Assert.That(Recovered(log, mark), Is.Empty, "跳过后没有恢复声");

        // 1 级合成。
        mark = log.Mark();
        MergeRelease(RD_P1, RD_P1 + 1);
        yield return AssertOutput(log, mark, SOUND_MERGE_1, 1, 1, MediumHaptic, "1 级合成");
        yield return WaitForIdle();

        // 产物在飞时快照恢复：不查档、不补特殊落地，起飞时的声音与触感不再重复。
        yield return SelectEmitter(RD_609);
        landings.Records.Clear();
        mark = log.Mark();
        PressCell(RD_609, false).Release();
        end = session.State.ChargeEndTime(RD_609);
        Assert.That(EmitterProductFlying(), Is.True, "产物在飞");
        GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitForIdle();
        yield return Frames(30);
        Assert.That(landings.Records, Is.Empty, "快照恢复：没有落地查档");
        Assert.That(log.SoundsSince(mark).Select(item => (item.SoundId, item.Outcome)), Is.EqualTo(new[]
        {
            (SOUND_EMIT, MergeSoundOutcome.Requested), (SOUND_EMIT, MergeSoundOutcome.Started)
        }), "快照恢复：只有起飞当下的发射音效，没有特殊落地音效");
        Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(1), "快照恢复：没有补震");
        Assert.That(LandingTips(), Is.Empty, "快照恢复：没有飘字");
        AssertBoard(session.State);

        // 充能中被拒后快照恢复：拒绝声不补；恢复观察从恢复时重新开始，截止秒仍只报一次。快照恢复会清掉选中，先重新选中。
        yield return SelectEmitter(RD_609);
        mark = log.Mark();
        yield return Tap(RD_609);
        yield return WaitForTip(Texts.Charging, "恢复后充能中的原提示");
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargingRejected, SOUND_CHARGING_REJECT, 1, "恢复后充能中被拒");
        var restored = log.Mark();
        GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return Frames(10);
        Assert.That(log.CountSince(restored), Is.Zero, "快照恢复：拒绝声不补");
        yield return WaitFor(() => session.LogicalTime >= end && Recovered(log, restored).Any(), "恢复后到截止秒自然恢复",
            CH_CHARGE_SECONDS + 3);
        yield return AssertCueSounds(log, restored, MergeSoundCause.ChargeRecovered, SOUND_CHARGE_RECOVERED, 1, "恢复后的自然恢复");
        yield return NextLogicalSecond(session, "恢复后逻辑时间再走一秒");
        Assert.That(Recovered(log, restored).Count(), Is.EqualTo(1), "截止秒只报一次");
        yield return WaitForIdle();

        // 开关互相独立：点 404（每次落地 1 档）。
        yield return SelectEmitter(RD_404);
        var production = BoardFeedbackConfigMgr.Instance.Settings.Config;
        foreach (var (sound, haptics) in new[] { (false, true), (true, false), (false, false) })
        {
            string what = $"音效{(sound ? "开" : "关")}、震动{(haptics ? "开" : "关")}";
            var config = production.DeepCopy();
            config.SoundEnabled = sound;
            config.HapticsEnabled = haptics;
            using var scope = BoardFeedbackConfigMgr.OverrideForTests(Feedback(config));
            landings.Records.Clear();
            mark = log.Mark();
            int vibrations = log.Vibrations.Count;
            yield return Tap(RD_404);
            Assert.That(commits.Commits.Last().Command, Is.EqualTo(MergeCommand.TapEmitter(RD_404)), $"{what}：发射被接受");
            yield return WaitFor(() => landings.Records.Count == 1, $"{what}：落地");
            Assert.That(landings.Records[0].Tier, Is.EqualTo(1), $"{what}：404→302 命中 1 档");
            Assert.That(PlaysHighTier(landings.Records[0].Feedback.Cell), Is.True, $"{what}：粒子照常");
            yield return WaitForIdle();
            yield return Frames(5);
            var sounds = log.SoundsSince(mark).Select(item => (item.SoundId, item.Outcome)).ToArray();
            if (sound)
                Assert.That(sounds, Is.EquivalentTo(new[]
                {
                    (SOUND_EMIT, MergeSoundOutcome.Requested), (SOUND_EMIT, MergeSoundOutcome.Started),
                    (SOUND_SPECIAL_LANDING, MergeSoundOutcome.Requested), (SOUND_SPECIAL_LANDING, MergeSoundOutcome.Started)
                }), $"{what}：发射与特殊落地音效都实际起播");
            else
                Assert.That(sounds, Is.Empty, $"{what}：没有声音请求");
            var report = log.HapticsSince(mark).Single();
            Assert.That(report.Outcome, Is.EqualTo(haptics ? HapticOutcome.Committed : HapticOutcome.Disabled), $"{what}：触感请求的结果");
            Assert.That(log.Vibrations.Count - vibrations, Is.EqualTo(haptics ? 1 : 0), $"{what}：设备调用次数");
            AssertBoard(session.State);
            yield return CaptureSettled($"board-feedback-round-gm-{(sound ? "sound" : "mute")}-{(haptics ? "haptic" : "still")}");
        }

        // 设备抛错、音效缺失：照常落地、解锁，下一次照常。
        log.Throws = true;
        mark = log.Mark();
        yield return Tap(RD_404);
        yield return WaitForIdle();
        log.Throws = false;
        Assert.That(log.HapticsSince(mark).Single().Outcome, Is.EqualTo(HapticOutcome.Failed), "设备抛错记 Failed");
        AssertBoard(session.State);

        var missing = production.DeepCopy();
        missing.EmitSound = SOUND_MERGE_15;
        missing.SpecialLandingSound = SOUND_MERGE_15;
        using (BoardFeedbackConfigMgr.OverrideForTests(Feedback(missing)))
        {
            landings.Records.Clear();
            mark = log.Mark();
            yield return Tap(RD_404);
            yield return WaitFor(() => landings.Records.Count == 1, "音效缺失：落地");
            yield return WaitForIdle();
            yield return Frames(5);
            Assert.That(log.SoundsSince(mark).Select(item => (item.Cause, item.SoundId, item.Outcome)), Is.EquivalentTo(new[]
            {
                (MergeSoundCause.Emit, SOUND_MERGE_15, MergeSoundOutcome.Requested),
                (MergeSoundCause.Emit, SOUND_MERGE_15, MergeSoundOutcome.Failed),
                (MergeSoundCause.SpecialLanding, SOUND_MERGE_15, MergeSoundOutcome.Requested),
                (MergeSoundCause.SpecialLanding, SOUND_MERGE_15, MergeSoundOutcome.Failed)
            }), "音效表没有这条：发射与特殊落地都记加载失败");
            Assert.That(log.HapticsSince(mark).Single().Outcome, Is.EqualTo(HapticOutcome.Committed), "音效缺失：触感照常");
            AssertBoard(session.State);
        }
        mark = log.Mark();
        landings.Records.Clear();
        yield return Tap(RD_404);
        yield return WaitFor(() => landings.Records.Count == 1, "失败之后：落地");
        yield return AssertCauseSounds(log, mark, MergeSoundCause.Emit, SOUND_EMIT, 1, "失败之后的发射");
        yield return AssertSpecialSounds(log, mark, 1, "失败之后的 1 档落地");
        yield return WaitForIdle();
        AssertBoard(session.State);
        yield return CaptureSettled("board-feedback-round-gm-after");
    }

    /// <summary>
    /// 自 <paramref name="mark"/> 起起因为 <paramref name="cause"/> 的声音：发起 <paramref name="count"/> 条 <paramref name="soundId"/>，
    /// 都实际起播（等最多 3 秒），没有别的去向。不看触感（同一段里可能有别的起因带触感）。
    /// </summary>
    internal static IEnumerator AssertCauseSounds(FeedbackLog log, (int Sounds, int Haptics) mark, MergeSoundCause cause, int soundId,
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
    }

    /// <summary>在一局用的受控棋盘上执行 <paramref name="steps"/>：开页前接上声震与落地记录端，结束后都恢复。</summary>
    private static IEnumerator OnRoundBoard(System.Func<IMergeBoardSession, FeedbackLog, LandingLog, IEnumerator> steps)
    {
        yield return LoadLogin();
        using var log = new FeedbackLog();
        using var landings = new LandingLog();
        yield return OnPointerBoard(session => steps(session, log, landings), ArrangeRoundBoard);
    }

    /// <summary>一局用的受控棋盘，见 <see cref="RD_609"/> 处的说明。</summary>
    private static void ArrangeRoundBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var pieces = production.Pieces.Values.OrderBy(piece => piece.Id).ToArray();
        var p1 = pieces.First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0 && piece.Level == 1);
        MergeEmitterRule Rule(MergePiece piece, int product, int uses, int chargeSeconds) => new(mode: piece.Emitter.Mode,
            dropBag: new[] { new PieceCount(product, 1) }, usesPerLayer: uses, layers: 1, chargeSeconds: chargeSeconds,
            skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: 0);
        var settings = production.Settings;
        tables.Settings = BagSettings(settings, settings.BackpackInitialSlots, settings.BackpackMaxSlots, 100);
        tables.Pieces = pieces.Select(piece =>
            piece.Id == 609 ? WithRules(piece, piece.AfterMergeDrops, Rule(piece, 505, 1, CH_CHARGE_SECONDS)) :
            piece.Id == 404 ? WithRules(piece, piece.AfterMergeDrops, Rule(piece, 302, 40, 600)) :
            piece).ToArray();
        ArrangeCells(production, tables, index => index switch
        {
            RD_609 => (609, CellState.Normal),
            RD_404 => (404, CellState.Normal),
            RD_P1 or RD_P1 + 1 => (p1.Id, CellState.Normal),
            _ => (0, CellState.Empty)
        });
    }
}
