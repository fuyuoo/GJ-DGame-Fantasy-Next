using System;
using System.Collections;
using System.Collections.Generic;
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
/// 成功发射与合成的音效与触感（spec #274 BoardSuccessFeedback，票 #278）：在真实棋盘页上逐操作核对音效 ID、发起与实际起播、
/// 触感请求的档位和设备收到的时长与幅度。意图的次数、时点和身份推算由 GameClientTests 同名用例覆盖，这里核对配置换算、
/// 音频模块与设备两端的真实输出：开关、受控配置、加载失败与设备异常、跳到终态与首次加载取消、声道满载。
/// 设备换成记录端（支持幅度），声音与触感的去向从 <see cref="MergeFeedbackOutput"/> 的记录取。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：左上角自动发射器 FB_AUTO 的三个邻格空着（开页即自动补位），前两行其余摆填充棋子；第 3 行依次摆
    // 两枚 1 级、两枚 14 级的产品（按等级从正式配置挑）、两枚改成 15 级的产品、填充；第 4 行两枚改成 16 级的产品、空、手动发射器 FB_EMITTER（每层 20 次）、
    // 空、两次即耗尽成填充棋子的手动发射器 FB_DEPLETE、空；其余全空。
    private const int FB_AUTO = 0, FB_P1 = 14, FB_P14 = 16, FB_L15 = 18, FB_L16 = 21, FB_EMITTER = 24, FB_DEPLETE = 26, FB_FILLER = 20;
    private static readonly int[] s_feedbackAutoNeighbours = { 1, 7, 8 };
    internal const int SOUND_EMIT = 1100025, SOUND_MERGE_1 = 1100008, SOUND_MERGE_14 = 1100021, SOUND_MERGE_15 = 1100022;

    /// <summary>正式配置里该档的触感预设（时长、幅度）；生产值在 EditMode BoardFeedbackConfigTests 对照 spec。</summary>
    internal static (int, int) ProductionHaptic(BoardHapticLevel level)
    {
        var preset = BoardFeedbackConfigMgr.Instance.Settings.Haptic(level);
        return (preset.DurationMs, preset.Amplitude);
    }

    private static (int, int) LightHaptic => ProductionHaptic(BoardHapticLevel.Light);
    private static (int, int) MediumHaptic => ProductionHaptic(BoardHapticLevel.Medium);

    /// <summary>
    /// 正式反馈配置：开页自动补位三枚各一次发射音效、不震；点手动发射器第一下只选中，复点同帧连点两次是两次操作，各一次发射音效与轻震；
    /// 点自动发射器同样轻震；落地不再震。1 级源合成播 1100008、14 级源播 1100021，各中震一次，合成的额外掉落不算发射。
    /// 移动、交换、GM 生成、入包没有声音和触感。两次即耗尽的发射器两次都照常反馈，耗尽后格上是耗尽棋子。每条音效都实际起播。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSuccessFeedbackPlaysEachOperation() =>
        Run(OnFeedbackBoard(BoardSuccessFeedbackPlaysEachOperationSteps));

    private static IEnumerator BoardSuccessFeedbackPlaysEachOperationSteps(IMergeBoardSession session, FeedbackLog log)
    {
        yield return AssertOutput(log, default, SOUND_EMIT, 3, 1, null, "开页自动补位");
        Assert.That(log.Sounds.Where(item => item.Outcome == MergeSoundOutcome.Started).Select(item => item.Frame).Distinct().Count(),
            Is.EqualTo(3), "自动补位逐枚起飞、逐枚起播");
        var mark = log.Mark();
        yield return Tap(FB_EMITTER);
        Assert.That(log.CountSince(mark), Is.Zero, "第一下只选中");

        using var commits = new CommitLog(session);
        PressCell(FB_EMITTER, false).Release();
        PressCell(FB_EMITTER, false).Release();
        Assert.That(commits.Commits.Select(commit => commit.Command.Kind),
            Is.EqualTo(new[] { MergeCommandType.TapEmitter, MergeCommandType.TapEmitter }), "同帧连点两次产出");
        Assert.That(log.HapticsSince(mark).Select(report => (report.DurationMs, report.Amplitude)), Is.EqualTo(new[] { LightHaptic, LightHaptic }),
            "两次操作在起飞当帧各轻震一次");
        yield return Capture("board-success-feedback-emit");
        yield return AssertOutput(log, mark, SOUND_EMIT, 2, 2, LightHaptic, "连点两次");
        yield return WaitForIdle();
        Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(2), "落地不再震");

        mark = log.Mark();
        yield return Tap(FB_AUTO);
        yield return Tap(FB_AUTO);
        Assert.That(commits.Commits.Last().Command, Is.EqualTo(MergeCommand.TapEmitter(FB_AUTO)), "点自动发射器产出");
        yield return AssertOutput(log, mark, SOUND_EMIT, 1, 1, LightHaptic, "点自动发射器");
        yield return WaitForIdle();

        foreach (var (source, id, level) in new[] { (FB_P1, SOUND_MERGE_1, 1), (FB_P14, SOUND_MERGE_14, 14) })
        {
            Assert.That(TbMergePieceConfig.DataMap[session.State.Cells[source]].Level, Is.EqualTo(level), $"源棋子 {level} 级");
            mark = log.Mark();
            MergeRelease(source, source + 1);
            Assert.That(commits.Commits.Last().Events.Count(item => item.Kind == MergeEventKind.PiecesMerged), Is.EqualTo(1),
                $"{level} 级合成");
            Assert.That(log.HapticsSince(mark).Select(report => (report.DurationMs, report.Amplitude)), Is.EqualTo(new[] { MediumHaptic }),
                $"{level} 级合成：回弹当帧中震一次");
            yield return Capture($"board-success-feedback-merge-{level}");
            yield return AssertOutput(log, mark, id, 1, 1, MediumHaptic, $"{level} 级合成");
            yield return WaitForIdle();
            Assert.That(log.SoundsSince(mark).Where(item => item.SoundId == SOUND_EMIT), Is.Empty, $"{level} 级合成：掉落不算发射");
        }

        mark = log.Mark();
        yield return Drag(FB_FILLER, 27);
        yield return Drag(27, FB_L16);
        Assert.That(commits.Commits.Skip(commits.Commits.Count - 2).SelectMany(commit => commit.Events).Select(item => item.Kind),
            Is.EqualTo(new[] { MergeEventKind.PieceMoved, MergeEventKind.PiecesSwapped }), "移动、交换");
        int empty = Enumerable.Range(0, session.State.Cells.Count).First(cell => session.State.States[cell] == CellState.Empty);
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(empty, session.State.Cells[FB_P1 + 1], 0), out var put) &&
                    put == MergeRejection.None, Is.True, "GM 直接生成");
        yield return WaitForIdle();
        yield return DragToBag(empty);
        Assert.That(commits.Commits.Last().Command, Is.EqualTo(MergeCommand.StoreToBag(empty)), "入包");
        yield return WaitForIdle();
        yield return Frames(10);
        Assert.That(log.CountSince(mark), Is.Zero, "移动、交换、GM 生成、入包都没有反馈");

        mark = log.Mark();
        yield return Tap(FB_DEPLETE);
        PressCell(FB_DEPLETE, false).Release();
        PressCell(FB_DEPLETE, false).Release();
        Assert.That(commits.Commits.Last().Events.Any(item => item.Kind == MergeEventKind.EmitterDepleted), Is.True,
            "第二次用完次数、耗尽");
        yield return AssertOutput(log, mark, SOUND_EMIT, 2, 2, LightHaptic, "耗尽的发射器");
        yield return WaitForIdle();
        Assert.That(session.State.Cells[FB_DEPLETE], Is.EqualTo(session.State.Cells[2]), "耗尽后是填充棋子");
        AssertBoard(session.State);
        Assert.That(log.Haptics.Select(report => report.Outcome).Distinct(), Is.EqualTo(new[] { HapticOutcome.Committed }),
            "触感都提交给设备");
        Assert.That(log.Vibrations, Has.Count.EqualTo(log.Haptics.Count), "设备收到的次数与请求相同");
        yield return CaptureSettled("board-success-feedback-after");
    }

    /// <summary>
    /// 发射、落地命中、合成各一次（特殊落地的受控棋盘）：记录端收到三条声音的发起与起播、一次落地和两次触感，
    /// 日志里没有 [BoardSound]、[BoardLanding]（spec #765）。声震开关、音效和触感档位用受控配置固定，调正式表不影响这里。
    /// 加载失败仍写日志由 BoardSuccessFeedbackFollowsSwitchesAndControlledConfig 核对。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardFeedbackRecordsWithoutLogs() => Run(OnLandingBoard(BoardFeedbackRecordsWithoutLogsSteps, false, () =>
    {
        var config = BoardFeedbackConfigMgr.Instance.Settings.Config.DeepCopy();
        config.SoundEnabled = config.HapticsEnabled = true;
        config.EmitSound = SOUND_EMIT;
        config.SpecialLandingSound = 1100029;
        config.MergeSounds = new List<int> { SOUND_MERGE_1 };
        config.TapEmitHaptic = BoardHapticLevel.Light;
        config.MergeHaptic = BoardHapticLevel.Medium;
        return Feedback(config);
    }));

    private static IEnumerator BoardFeedbackRecordsWithoutLogsSteps(IMergeBoardSession session, FeedbackLog log, LandingLog landings)
    {
        using var written = new BoardFeedbackConsole();
        yield return SelectEmitter(LD_404);
        PressCell(LD_404, false).Release();
        yield return WaitFor(() => landings.Records.Count == 1, "产物落地");
        Assert.That(landings.Records[0].Tier, Is.GreaterThan(0), "记录端收到命中的落地");
        yield return WaitForIdle();
        int source = Enumerable.Range(0, session.State.Cells.Count).First(cell => session.State.Cells[cell] == 313);
        MergeRelease(source, source + 1);
        yield return WaitFor(() => log.Sounds.Count(item => item.Outcome != MergeSoundOutcome.Requested) == 3, "三条音效都有去向", 3);
        yield return WaitForIdle();
        foreach (var outcome in new[] { MergeSoundOutcome.Requested, MergeSoundOutcome.Started })
            Assert.That(log.Sounds.Where(item => item.Outcome == outcome).Select(item => item.Cause),
                Is.EquivalentTo(new[] { MergeSoundCause.Emit, MergeSoundCause.SpecialLanding, MergeSoundCause.Merge }), $"记录端收到 {outcome}");
        Assert.That(log.Haptics, Has.Count.EqualTo(2), "记录端收到发射与合成的触感");
        Assert.That(written.Lines, Is.Empty, "操作时不写音效、落地日志");
    }

    /// <summary>
    /// 受控配置 A（发射音效换成 1100029、点击中震、自动补位轻震、合成轻震、轻 5/255、中 300/1，合成音效 15 项第 15 项为 1100022）：
    /// 开页自动补位只震一次，点击按新档位与幅度，15 级与 16 级源合成都取 1100022（音效表没有这条，按加载失败记）且照常落地、解锁、
    /// 能接着操作，1 级源仍是 1100008。再分别关音效、关震动、两者都关：关掉的一项没有输出（关震动时请求为 Disabled、设备没被调用），
    /// 另一项与普通落地照常。设备抛错时记 Failed，棋盘照常，下一次照常提交给设备。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSuccessFeedbackFollowsSwitchesAndControlledConfig() =>
        Run(OnFeedbackBoard(BoardSuccessFeedbackSwitchSteps, () =>
        {
            var config = BoardFeedbackConfigMgr.Instance.Settings.Config.DeepCopy();
            config.EmitSound = 1100029;
            config.TapEmitHaptic = BoardHapticLevel.Medium;
            config.AutoEmitHaptic = BoardHapticLevel.Light;
            config.MergeHaptic = BoardHapticLevel.Light;
            config.LightHaptic = new BoardHapticPreset { DurationMs = 5, Amplitude = 255 };
            config.MediumHaptic = new BoardHapticPreset { DurationMs = 300, Amplitude = 1 };
            config.MergeSounds = Enumerable.Range(SOUND_MERGE_1, 15).ToList();
            return Feedback(config);
        }));

    private static IEnumerator BoardSuccessFeedbackSwitchSteps(IMergeBoardSession session, FeedbackLog log)
    {
        (int, int) light = (5, 255), medium = (300, 1);
        yield return AssertOutput(log, default, 1100029, 3, 1, light, "A：开页自动补位只震一次");
        var mark = log.Mark();
        yield return Tap(FB_EMITTER);
        yield return Tap(FB_EMITTER);
        yield return AssertOutput(log, mark, 1100029, 1, 1, medium, "A：点击发射");
        yield return WaitForIdle();

        foreach (var (source, level) in new[] { (FB_L15, 15), (FB_L16, 16) })
        {
            mark = log.Mark();
            using var written = new BoardFeedbackConsole();
            MergeRelease(source, source + 1);
            yield return WaitForIdle();
            Assert.That(written.Lines, Has.Count.EqualTo(1), $"A：{level} 级合成只有加载失败写日志");
            Assert.That(written.Lines[0], Does.Contain("[BoardSound]").And.Contain($"id={SOUND_MERGE_15} outcome=Failed"),
                $"A：{level} 级合成的加载失败日志");
            var sounds = log.SoundsSince(mark);
            Assert.That(sounds.Select(item => (item.SoundId, item.Outcome)), Is.EqualTo(new[]
            {
                (SOUND_MERGE_15, MergeSoundOutcome.Requested), (SOUND_MERGE_15, MergeSoundOutcome.Failed)
            }), $"A：{level} 级源取 1100022，音效表没有，按加载失败记");
            Assert.That(log.HapticsSince(mark).Select(report => (report.DurationMs, report.Amplitude)), Is.EqualTo(new[] { light }),
                $"A：{level} 级合成轻震");
            AssertBoard(session.State);
        }
        mark = log.Mark();
        MergeRelease(FB_P1, FB_P1 + 1);
        yield return AssertOutput(log, mark, SOUND_MERGE_1, 1, 1, light, "A：声音失败后 1 级合成照常");
        yield return WaitForIdle();

        // 合成后选中在合成目标格：先选中发射器，之后每点一下产出一枚。
        yield return Tap(FB_EMITTER);
        using var commits = new CommitLog(session);
        // 盖掉整局的 A 组配置：从这里起以正式配置为基础。
        using var formal = BoardFeedbackConfigMgr.OverrideForTests(null);
        var production = BoardFeedbackConfigMgr.Instance.Settings.Config;
        foreach (var (sound, haptics) in new[] { (false, true), (true, false), (false, false) })
        {
            string what = $"音效{(sound ? "开" : "关")}、震动{(haptics ? "开" : "关")}";
            var config = production.DeepCopy();
            config.SoundEnabled = sound;
            config.HapticsEnabled = haptics;
            using var scope = BoardFeedbackConfigMgr.OverrideForTests(Feedback(config));
            mark = log.Mark();
            int vibrations = log.Vibrations.Count;
            int before = commits.Commits.Count;
            yield return Tap(FB_EMITTER);
            Assert.That(commits.Commits.Skip(before).Single().Command, Is.EqualTo(MergeCommand.TapEmitter(FB_EMITTER)),
                $"{what}：发射被接受");
            yield return WaitForIdle();
            yield return Frames(5);
            var sounds = log.SoundsSince(mark);
            if (sound)
                Assert.That(sounds.Select(item => (item.SoundId, item.Outcome)), Is.EqualTo(new[]
                {
                    (SOUND_EMIT, MergeSoundOutcome.Requested), (SOUND_EMIT, MergeSoundOutcome.Started)
                }), $"{what}：发射音效实际起播");
            else
                Assert.That(sounds, Is.Empty, $"{what}：没有声音请求");
            var report = log.HapticsSince(mark).Single();
            Assert.That(report.Outcome, Is.EqualTo(haptics ? HapticOutcome.Committed : HapticOutcome.Disabled), $"{what}：触感请求的结果");
            Assert.That(log.Vibrations.Count - vibrations, Is.EqualTo(haptics ? 1 : 0), $"{what}：设备调用次数");
            AssertBoard(session.State);
            yield return CaptureSettled($"board-success-feedback-{(sound ? "sound" : "mute")}-{(haptics ? "haptic" : "still")}");
        }

        log.Throws = true;
        mark = log.Mark();
        yield return Tap(FB_EMITTER);
        yield return WaitForIdle();
        Assert.That(log.HapticsSince(mark).Single().Outcome, Is.EqualTo(HapticOutcome.Failed), "设备抛错记 Failed");
        AssertBoard(session.State);
        log.Throws = false;
        mark = log.Mark();
        yield return Tap(FB_EMITTER);
        yield return AssertOutput(log, mark, SOUND_EMIT, 1, 1, LightHaptic, "设备异常后下一次照常");
        yield return WaitForIdle();
        AssertBoard(session.State);
    }

    /// <summary>
    /// 按当前导出的正式反馈配置（不换受控配置）点一次发射器、合成一次 1 级源：音效开时两条都实际起播，关时没有声音请求；
    /// 震动开时两次触感都提交给设备，关时为 Disabled、设备没被调用；普通落地照常。按 #276 的步骤把四种开关组合的
    /// tbboardfeedbackconfig.bytes 依次换进来各跑一次，日志里的 [BoardSuccessFeedback] 行记下本轮读到的组合。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSuccessFeedbackFollowsExportedSwitches() =>
        Run(OnFeedbackBoard(BoardSuccessFeedbackExportedSwitchSteps));

    private static IEnumerator BoardSuccessFeedbackExportedSwitchSteps(IMergeBoardSession session, FeedbackLog log)
    {
        var config = BoardFeedbackConfigMgr.Instance.Settings.Config;
        Debug.Log($"[BoardSuccessFeedback] exported sound={config.SoundEnabled} haptics={config.HapticsEnabled}");
        yield return WaitForIdle();
        var mark = log.Mark();
        yield return Tap(FB_EMITTER);
        yield return Tap(FB_EMITTER);
        yield return WaitForIdle();
        MergeRelease(FB_P1, FB_P1 + 1);
        yield return WaitForIdle();
        yield return Frames(5);
        var sounds = log.SoundsSince(mark);
        if (config.SoundEnabled)
            Assert.That(sounds.Select(item => (item.SoundId, item.Outcome)), Is.EqualTo(new[]
            {
                (SOUND_EMIT, MergeSoundOutcome.Requested), (SOUND_EMIT, MergeSoundOutcome.Started),
                (SOUND_MERGE_1, MergeSoundOutcome.Requested), (SOUND_MERGE_1, MergeSoundOutcome.Started)
            }), "音效开：发射与合成音效都实际起播");
        else
            Assert.That(sounds, Is.Empty, "音效关：没有声音请求");
        var haptics = log.HapticsSince(mark);
        Assert.That(haptics.Select(report => (report.DurationMs, report.Amplitude)), Is.EqualTo(new[] { LightHaptic, MediumHaptic }),
            "点击轻震、合成中震的请求");
        Assert.That(haptics.Select(report => report.Outcome), Is.All.EqualTo(config.HapticsEnabled
            ? DGame.HapticOutcome.Committed : DGame.HapticOutcome.Disabled), "触感请求的结果随开关");
        Assert.That(log.Vibrations, Has.Count.EqualTo(config.HapticsEnabled ? haptics.Length : 0), "设备调用次数");
        AssertBoard(session.State);
        Debug.Log($"[BoardSuccessFeedback] sounds={string.Join(",", sounds.Select(item => $"{item.SoundId}:{item.Outcome}"))} " +
                  $"haptics={string.Join(",", haptics.Select(report => $"{report.Level}:{report.Outcome}"))} vibrations={log.Vibrations.Count}");
        yield return CaptureSettled($"board-success-feedback-exported-{(config.SoundEnabled ? "sound" : "mute")}-" +
                                    $"{(config.HapticsEnabled ? "haptic" : "still")}");
    }

    /// <summary>
    /// 首次加载期间切后台、快照恢复、关页（合成音效在本页第一次用到）：这条声音记为取消，之后不起播、也没有音源在播它；触感已在当下给出。
    /// 产物在飞时切后台、快照恢复、关页重开：没有补播的声音和触感。之后点发射器照常起播，打开商城的界面音效照常播放。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSuccessFeedbackCancelsLoadsAndNeverReplays() =>
        Run(OnFeedbackBoard(BoardSuccessFeedbackCancelSteps));

    private static IEnumerator BoardSuccessFeedbackCancelSteps(IMergeBoardSession session, FeedbackLog log)
    {
        yield return WaitForIdle();
        yield return ForgetLoadedSounds();
        var modes = new[] { "切后台", "快照恢复", "关页" };
        var pairs = new[] { (FB_P1, SOUND_MERGE_1), (FB_P14, SOUND_MERGE_14), (FB_L15, SOUND_MERGE_14) };
        for (int i = 0; i < modes.Length; i++)
        {
            var (source, id) = pairs[i];
            var mark = log.Mark();
            MergeRelease(source, source + 1);
            Assert.That(log.SoundsSince(mark).Select(item => (item.SoundId, item.Outcome)),
                Is.EqualTo(new[] { (id, MergeSoundOutcome.Requested) }), $"{modes[i]}：本页第一次用到，加载中");
            Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(1), $"{modes[i]}：触感当下给出");
            yield return Interrupt(session, i);
            yield return Frames(30);
            Assert.That(log.SoundsSince(mark).Select(item => item.Outcome),
                Is.EqualTo(new[] { MergeSoundOutcome.Requested, MergeSoundOutcome.Cancelled }), $"{modes[i]}：加载完也不播");
            Assert.That(PlayingClip(id), Is.False, $"{modes[i]}：没有音源在播旧声");
            Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(1), $"{modes[i]}：没有补震");
            yield return WaitForIdle();
            AssertBoard(session.State);
        }

        for (int i = 0; i < modes.Length; i++)
        {
            yield return Tap(FB_EMITTER);
            PressCell(FB_EMITTER, false).Release();
            Assert.That(Settling(), Is.True, $"{modes[i]}：产物在飞");
            var mark = log.Mark();
            yield return Interrupt(session, i);
            yield return WaitForIdle();
            yield return Frames(30);
            // 重开后的新页第一次用到发射音效时，中断前还在加载的那条只记取消。
            Assert.That(log.SoundsSince(mark).Select(item => item.Outcome), Is.All.EqualTo(MergeSoundOutcome.Cancelled),
                $"{modes[i]}：没有补播的声音");
            Assert.That(log.HapticsSince(mark), Is.Empty, $"{modes[i]}：没有补震");
        }

        var again = log.Mark();
        yield return Tap(FB_EMITTER);
        yield return Tap(FB_EMITTER);
        yield return AssertOutput(log, again, SOUND_EMIT, 1, 1, LightHaptic, "之后照常");
        yield return WaitForIdle();
        string shopOpen = SoundConfigMgr.Instance.GetOrDefault(1100042).Location;
        yield return Click(Find("m_btnShop"));
        yield return WaitFor(() => PlayingClip(1100042), $"打开商城播 {shopOpen}", 3);
        GameModule.UIModule.CloseWindow<MergeShopUI>();
        yield return Frames(2);
    }

    /// <summary>第 <paramref name="mode"/> 种中断：切后台、快照恢复、关页并重开。</summary>
    private static IEnumerator Interrupt(IMergeBoardSession session, int mode)
    {
        switch (mode)
        {
            case 0:
                SimulatePause(true);
                SimulatePause(false);
                break;
            case 1:
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
                break;
            default:
                GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
                yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
                GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                yield return OpenBoard(session);
                break;
        }
    }

    /// <summary>
    /// 先在空闲声道确认发射音效实际起播；再用四条等优先级的循环声音占满界面音效声道（代表其他界面），同帧连点三次：
    /// 每次操作都是发起后通道拒播，四条循环声音仍在播，之后也不起播、不补播；放开声道后下一次照常起播。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSuccessFeedbackRejectsOnFullChannelsWithoutStealing() =>
        Run(OnFeedbackBoard(BoardSuccessFeedbackFullChannelSteps));

    private static IEnumerator BoardSuccessFeedbackFullChannelSteps(IMergeBoardSession session, FeedbackLog log)
    {
        yield return WaitForIdle();
        var mark = log.Mark();
        yield return Tap(FB_EMITTER);
        yield return Tap(FB_EMITTER);
        yield return AssertOutput(log, mark, SOUND_EMIT, 1, 1, LightHaptic, "空闲声道");
        yield return WaitForIdle();
        yield return new WaitForSeconds(0.3f);

        string loop = SoundConfigMgr.Instance.GetOrDefault(SOUND_MERGE_1).Location;
        try
        {
            var occupied = OccupyUIChannels();
            mark = log.Mark();
            for (int i = 0; i < 3; i++)
                PressCell(FB_EMITTER, false).Release();
            var sounds = log.SoundsSince(mark);
            Assert.That(sounds.Select(item => (item.SoundId, item.Outcome)), Is.EqualTo(Enumerable.Repeat(new[]
            {
                (SOUND_EMIT, MergeSoundOutcome.Requested), (SOUND_EMIT, MergeSoundOutcome.Rejected)
            }, 3).SelectMany(pair => pair)), "三次操作都是发起后通道拒播");
            Assert.That(sounds.Select(item => item.Operation).Distinct().Count(), Is.EqualTo(3), "逐操作记录");
            Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(3), "触感不受声道影响");
            Assert.That(occupied.All(agent => agent.AudioSource.isPlaying && agent.AudioSource.clip.name == loop), Is.True,
                "其他界面的声音没被挤掉");
            yield return WaitForIdle();
            yield return new WaitForSeconds(0.5f);
            Assert.That(log.SoundsSince(mark), Has.Length.EqualTo(6), "之后没有起播或补播");
            Assert.That(PlayingClip(SOUND_EMIT), Is.False, "没有音源在播发射音效");
        }
        finally
        {
            GameModule.AudioModule.Stop(DGame.AudioType.UISound, false);
        }
        yield return null;
        mark = log.Mark();
        yield return Tap(FB_EMITTER);
        yield return AssertOutput(log, mark, SOUND_EMIT, 1, 1, LightHaptic, "放开声道后");
        yield return WaitForIdle();
    }

    /// <summary>
    /// 自 <paramref name="mark"/> 起：<paramref name="operations"/> 次操作共发起 <paramref name="sounds"/> 条 <paramref name="soundId"/>，
    /// 都实际起播（等最多 3 秒）；每次操作一次触感（档位预设为 <paramref name="haptic"/>，null 为不震），都提交给了设备。
    /// </summary>
    internal static IEnumerator AssertOutput(FeedbackLog log, (int Sounds, int Haptics) mark, int soundId, int sounds,
        int operations, (int, int)? haptic, string what)
    {
        yield return WaitFor(() => log.SoundsSince(mark).Count(item => item.Outcome != MergeSoundOutcome.Requested) >= sounds,
            $"{what}：{sounds} 条音效都有去向", 3);
        var records = log.SoundsSince(mark);
        var requested = records.Where(item => item.Outcome == MergeSoundOutcome.Requested).ToArray();
        Assert.That(requested.Select(item => item.SoundId), Is.EqualTo(Enumerable.Repeat(soundId, sounds)), $"{what}：发起的音效");
        Assert.That(records.Count(item => item.Outcome == MergeSoundOutcome.Started), Is.EqualTo(sounds), $"{what}：都实际起播");
        Assert.That(records, Has.Length.EqualTo(2 * sounds), $"{what}：没有别的去向");
        var ops = requested.Select(item => item.Operation).Distinct().ToArray();
        Assert.That(ops, Has.Length.EqualTo(operations), $"{what}：操作数");
        var haptics = log.HapticsSince(mark);
        if (haptic == null)
        {
            Assert.That(haptics, Is.Empty, $"{what}：不震");
            yield break;
        }
        Assert.That(haptics.Select(report => report.Sequence), Is.EquivalentTo(ops), $"{what}：每次操作一次触感");
        Assert.That(haptics.Select(report => (report.DurationMs, report.Amplitude)).Distinct(), Is.EqualTo(new[] { haptic.Value }),
            $"{what}：触感档位");
        Assert.That(haptics.Select(report => report.Outcome).Distinct(), Is.EqualTo(new[] { HapticOutcome.Committed }),
            $"{what}：提交给设备");
    }

    /// <summary>有音源正在播这条音效。</summary>
    internal static bool PlayingClip(int soundId)
    {
        string location = SoundConfigMgr.Instance.GetOrDefault(soundId).Location;
        return UnityEngine.Object.FindObjectsOfType<AudioSource>()
            .Any(source => source.isPlaying && source.clip != null && source.clip.name == location);
    }

    /// <summary>受控配置：正式的特殊落地组合，加给定的开关、预设与音效。</summary>
    internal static BoardFeedbackSettings Feedback(BoardFeedbackConfig config) => BoardFeedbackSettings.Assemble(config,
        TbBoardLandingTierConfig.DataMap, TbBoardLandingFeedbackConfig.DataList, TbMergePieceConfig.GetOrDefault);

    /// <summary>
    /// 在 BoardSuccessFeedback 的受控棋盘上执行 <paramref name="steps"/>：开页前接上记录端（设备换成支持幅度的记录端），
    /// <paramref name="settings"/> 给出时换成受控反馈配置；结束后都恢复。
    /// </summary>
    private static IEnumerator OnFeedbackBoard(Func<IMergeBoardSession, FeedbackLog, IEnumerator> steps,
        Func<BoardFeedbackSettings> settings = null)
    {
        yield return LoadLogin();
        using var log = new FeedbackLog();
        using var scope = BoardFeedbackConfigMgr.OverrideForTests(settings?.Invoke());
        yield return OnPointerBoard(session => steps(session, log), ArrangeFeedbackBoard);
    }

    /// <summary>BoardSuccessFeedback 的受控棋盘，见 <see cref="FB_AUTO"/> 处的说明。</summary>
    private static void ArrangeFeedbackBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var pieces = production.Pieces.Values.OrderBy(piece => piece.Id).ToArray();
        var auto = pieces.First(piece => piece.Emitter?.Mode == EmitMode.Auto);
        var manuals = pieces.Where(piece => piece.Emitter?.Mode == EmitMode.Manual).ToArray();
        var filler = pieces.First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId == 0);
        var mergeable = pieces.Where(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0).ToArray();
        var p1 = mergeable.First(piece => piece.Level == 1);
        var p14 = mergeable.First(piece => piece.Level == 14);
        // 应援礼盒按等级抽棋子，规则要求每条链这些等级都有，改等级时避开它们。
        var others = mergeable.Where(piece => piece.Id != p1.Id && piece.Id != p14.Id && piece.AfterMergeDrops.Count == 0 &&
            production.Assist.LaterLevels.All(level => level.Value != piece.Level)).ToArray();
        var l15 = others[0];
        var l16 = others.First(piece => piece.ChainId != l15.ChainId);
        MergeEmitterRule Uses(MergePiece piece, int uses, int depleted) => new(mode: piece.Emitter.Mode,
            dropBag: piece.Emitter.DropBag, usesPerLayer: uses, layers: 1, chargeSeconds: 600,
            skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: depleted);
        tables.Pieces = pieces.Select(piece =>
            piece.Id == manuals[0].Id ? WithRules(piece, piece.AfterMergeDrops, Uses(piece, 20, 0)) :
            piece.Id == manuals[1].Id ? WithRules(piece, piece.AfterMergeDrops, Uses(piece, 2, filler.Id)) :
            piece.Id == l15.Id ? WithLevel(piece, 15) :
            piece.Id == l16.Id ? WithLevel(piece, 16) :
            piece).ToArray();
        ArrangeCells(production, tables, index => index switch
        {
            FB_AUTO => (auto.Id, CellState.Normal),
            _ when s_feedbackAutoNeighbours.Contains(index) => (0, CellState.Empty),
            < 14 or FB_FILLER => (filler.Id, CellState.Normal),
            FB_P1 or FB_P1 + 1 => (p1.Id, CellState.Normal),
            FB_P14 or FB_P14 + 1 => (p14.Id, CellState.Normal),
            FB_L15 or FB_L15 + 1 => (l15.Id, CellState.Normal),
            FB_L16 or FB_L16 + 1 => (l16.Id, CellState.Normal),
            FB_EMITTER => (manuals[0].Id, CellState.Normal),
            FB_DEPLETE => (manuals[1].Id, CellState.Normal),
            _ => (0, CellState.Empty)
        });
    }

    /// <summary>复制一个棋子，只改等级（受控的 15 级、16 级合成源）。</summary>
    private static MergePiece WithLevel(MergePiece piece, int level) => new(
        id: piece.Id, kind: piece.Kind, resourceType: piece.ResourceType, level: level, chainId: piece.ChainId,
        mergeResultId: piece.MergeResultId, resourceValue: piece.ResourceValue,
        bubbleReleasePrice: piece.BubbleReleasePrice, disposal: piece.Disposal, sellPrice: piece.SellPrice,
        shopDiamondPrice: piece.ShopDiamondPrice, afterMergeDrops: piece.AfterMergeDrops, emitter: piece.Emitter);

    /// <summary>收集写进日志的 [BoardSound]、[BoardLanding]，Dispose 时退订。</summary>
    private sealed class BoardFeedbackConsole : IDisposable
    {
        public List<string> Lines { get; } = new();

        public BoardFeedbackConsole() => Application.logMessageReceived += OnLog;

        private void OnLog(string message, string trace, LogType type)
        {
            if (message.Contains("[BoardSound]") || message.Contains("[BoardLanding]"))
                Lines.Add(message);
        }

        public void Dispose() => Application.logMessageReceived -= OnLog;
    }

    /// <summary>
    /// 反馈记录端：订阅 <see cref="MergeFeedbackOutput"/> 的声音去向与触感结果，并把震动设备换成支持幅度的记录端
    /// （<see cref="Throws"/> 为真时设备调用抛错）。Dispose 时退订并换回原设备。
    /// <see cref="Sounds"/> 只有棋盘反馈（起因不是 <see cref="MergeSoundCause.Window"/>）；<see cref="AllSounds"/> 另含其他界面音效的发起，
    /// 供核对“何时请求播放了哪条音效”（按 <see cref="MergeSoundRecord.Sequence"/> 排先后，带帧与时刻）。
    /// </summary>
    internal sealed class FeedbackLog : IHapticDevice, IDisposable
    {
        private readonly IHapticDevice m_previous = DeviceHaptics.Device;
        public List<MergeSoundRecord> Sounds { get; } = new();
        public List<MergeSoundRecord> AllSounds { get; } = new();
        public List<HapticReport> Haptics { get; } = new();
        public List<(int DurationMs, int Amplitude)> Vibrations { get; } = new();
        public bool Throws { get; set; }

        public FeedbackLog()
        {
            DeviceHaptics.Device = this;
            MergeFeedbackOutput.SoundRecorded += OnSound;
            MergeFeedbackOutput.HapticRecorded += OnHaptic;
        }

        HapticCapability IHapticDevice.Capability => HapticCapability.Amplitude;

        void IHapticDevice.Vibrate(int durationMs, int amplitude)
        {
            Vibrations.Add((durationMs, amplitude));
            if (Throws)
                throw new InvalidOperationException("受控设备异常");
        }

        /// <summary>当前已记下的声音与触感条数，之后用 <see cref="SoundsSince"/>、<see cref="HapticsSince"/> 取这之后的。</summary>
        public (int Sounds, int Haptics) Mark() => (Sounds.Count, Haptics.Count);

        public MergeSoundRecord[] SoundsSince((int Sounds, int Haptics) mark) => Sounds.Skip(mark.Sounds).ToArray();

        public HapticReport[] HapticsSince((int Sounds, int Haptics) mark) => Haptics.Skip(mark.Haptics).ToArray();

        /// <summary>自 <paramref name="mark"/> 起记下的声音与触感总条数。</summary>
        public int CountSince((int Sounds, int Haptics) mark) => Sounds.Count - mark.Sounds + Haptics.Count - mark.Haptics;

        private void OnSound(MergeSoundRecord record)
        {
            AllSounds.Add(record);
            if (record.Cause != MergeSoundCause.Window)
                Sounds.Add(record);
        }

        private void OnHaptic(HapticReport report) => Haptics.Add(report);

        public void Dispose()
        {
            MergeFeedbackOutput.SoundRecorded -= OnSound;
            MergeFeedbackOutput.HapticRecorded -= OnHaptic;
            DeviceHaptics.Device = m_previous;
        }
    }
}
