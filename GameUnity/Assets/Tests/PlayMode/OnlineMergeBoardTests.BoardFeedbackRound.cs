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
using static OfflineMergeBoardTests;

/// <summary>
/// 声震连续操作一局（spec #274，票 #281）正常游玩一路：新账号登录联机棋盘，按一局的顺序连续操作，逐动作核对音效 ID、去向与触感，
/// 并核对重连补发确认与快照恢复都不补播。棋盘上的发射器由 GM 指令放入（联机会话同样提交、同样经服务器确认）：
/// 609 的正式掉落袋里六成是特殊产物，204 每层 26 次、1 层、充能 60 秒，是正式表里能在用例时长内用完并自然恢复的发射器。
/// GM 离线一路见 <c>OfflineMergeBoardTests.BoardFeedbackRoundOnGmBoard</c>。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>
    /// 在线：点 609 到盘满，每次起飞一条发射音效与轻震，落地命中的播 1100029（不震），再点播满盘拒绝声，服务器确认与预测一致；
    /// 断开重连做快照恢复，已播的特殊落地与拒绝都不补。204 用完一层：被拒 1100030，前台到截止秒自然恢复 1100095 一次，快照恢复不补。
    /// 再用完一层后断网续玩：被拒、跳过 1100090、发射当下都有反馈；自动重连补发并确认后不补播，再断开做快照恢复也不补播。
    /// 最后关音效、关震动、两者都关各自独立，设备抛错与音效缺失时照常落地、解锁，补发全部得到确认。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardFeedbackRoundOnlineNeverReplays() => Run(PlayOnline(PlayFeedbackRound));

    private const int ROUND_SPECIAL_EMITTER = 609, ROUND_CHARGE_EMITTER = 204;

    private static IEnumerator PlayFeedbackRound(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var commits = online.Commits;
        using var log = new FeedbackLog();
        using var landings = new LandingLog();
        var light = ProductionHaptic(BoardHapticLevel.Light);

        // 开局盘满、能动的棋子很少：腾出空格，GM 放入 609。
        yield return MakeEmptyCells(online, 3);
        var mark = log.Mark();
        int special = PutByGm(online, ROUND_SPECIAL_EMITTER);
        yield return WaitForIdle();
        Assert.That(log.CountSince(mark), Is.Zero, "GM 放棋子没有声震");

        // 一、在线点 609，直到盘满且至少一枚是特殊产物（盘满还没命中就合成或入包腾一格再点）。
        var settings = BoardFeedbackConfigMgr.Instance.Settings;
        bool Special(int piece) => settings.TryGetLanding(ROUND_SPECIAL_EMITTER, piece, out _);
        mark = log.Mark();
        int before = commits.Count, taps = 0, predicted = 0;
        for (int i = 0; i < 12; i++)
        {
            bool full = !session.State.States.Any(state => state == CellState.Empty);
            if (full && predicted > 0)
                break;
            if (full)
                yield return FreeOneCell(online, special);
            yield return SelectEmitter(special);
            yield return Tap(special);
            Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.TapEmitter(special)), "点 609 产出");
            taps++;
            predicted += commits[^1].Events.Count(item => item.Kind == MergeEventKind.PieceSpawned && Special(item.Piece));
        }
        Assert.That(session.State.States.Any(state => state == CellState.Empty), Is.False, "点到盘满");
        int merges = commits.Skip(before).Count(commit => commit.Events.Any(item => item.Kind == MergeEventKind.PiecesMerged));
        yield return WaitFor(() => landings.Records.Count == taps, "609 的产物逐枚落地查档");
        Assert.That(landings.Records.Select(record => (record.Feedback.Command, record.Feedback.EmitterId)),
            Is.All.EqualTo((MergeCommandType.TapEmitter, ROUND_SPECIAL_EMITTER)), "按起飞时的发射器查档");
        var hits = landings.Records.Where(record => record.Tier > 0).ToArray();
        Assert.That(hits, Has.Length.EqualTo(predicted).And.Not.Empty, "落地命中的就是起飞时按配置可查到的特殊产物");
        foreach (var (feedback, tier) in landings.Records)
        {
            bool hit = BoardFeedbackConfigMgr.Instance.Settings.TryGetLanding(ROUND_SPECIAL_EMITTER, feedback.Piece, out var config);
            Assert.That(tier, Is.EqualTo(hit ? config.Tier : 0), $"609→{feedback.Piece} 的档位取配置");
        }
        yield return Capture("board-feedback-round-online-landing");
        yield return AssertCauseSounds(log, mark, MergeSoundCause.Emit, SOUND_EMIT, taps, "在线点 609");
        yield return AssertCauseSounds(log, mark, MergeSoundCause.SpecialLanding, SOUND_SPECIAL_LANDING, hits.Length, "在线特殊落地");
        var tapped = log.HapticsSince(mark);
        Assert.That(tapped.Select(report => report.Outcome), Is.All.EqualTo(HapticOutcome.Committed), "触感都提交给设备");
        Assert.That(tapped.Count(report => (report.DurationMs, report.Amplitude) == light), Is.EqualTo(taps), "每次起飞轻震一次");
        Assert.That(tapped, Has.Length.EqualTo(taps + merges), "落地不震，其余只有腾格合成的中震");
        Debug.Log($"[BoardFeedbackRound] online taps={taps} merges={merges} landings=" +
                  string.Join(",", landings.Records.Select(record => $"{record.Feedback.Piece}@{record.Feedback.Cell}:{record.Tier}")));

        // 等特殊落地音效（约 1.7 秒）播完再点，拒绝声不与它抢声道：声道满载时拒绝声会淡出一条普通界面音再起播（见 RejectionSoundsPlayWhenTheChannelsAreFull）。
        yield return WaitFor(() => !PlayingClip(SOUND_SPECIAL_LANDING), "特殊落地音效播完", 3);
        mark = log.Mark();
        yield return Tap(special);
        yield return WaitForTip(TEXT_BOARD_FULL, "盘满的原提示");
        yield return AssertCueSounds(log, mark, MergeSoundCause.BoardFullRejected, SOUND_BOARD_FULL_REJECT, 1, "在线盘满再点");
        yield return WaitForIdle();
        yield return online.AssertConfirmedAsPredicted("在线点 609");

        // 二、快照恢复：已播的特殊落地与拒绝不补。
        yield return RestoreWithoutReplay(online, log, landings, "点 609 之后");

        // 三、腾一格让 GM 放 204，用完一层：被拒、前台到截止秒自然恢复一次；快照恢复不补。
        yield return FreeOneCell(online, special);
        int charge = PutByGm(online, ROUND_CHARGE_EMITTER);
        yield return WaitForIdle();
        yield return DrainEmitter(online, charge, special);
        mark = log.Mark();
        yield return Tap(charge);
        yield return WaitForTip(Texts.Charging, "充能中的原提示");
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargingRejected, SOUND_CHARGING_REJECT, 1, "在线充能中被拒");
        yield return Capture("board-feedback-round-online-charging");
        yield return WaitFor(() => Recovered(log, mark).Any(), "前台到截止秒自然恢复", 75);
        yield return AssertCueSounds(log, mark, MergeSoundCause.ChargeRecovered, SOUND_CHARGE_RECOVERED, 1, "在线自然恢复");
        Assert.That(ChargeActive(charge), Is.False, "遮罩消失");
        yield return NextLogicalSecond(session, "恢复后逻辑时间再走一秒");
        Assert.That(Recovered(log, mark).Count(), Is.EqualTo(1), "只报一次");
        yield return RestoreWithoutReplay(online, log, landings, "自然恢复之后");

        // 四、再用完一层，留一个空格；断网续玩：被拒、跳过、发射当下有反馈。
        yield return DrainEmitter(online, charge, special);
        yield return FreeOneCell(online, special, charge);
        yield return SelectEmitter(charge);
        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0, "断开前已有操作都得到确认", 60);
        Assert.That(session.Project().ChargeEndTime(charge), Is.Positive, "断开前 204 仍在充能（用完一层不到 60 秒）");
        online.HoldOffline();
        Assert.That(Feedback(), Does.Contain("断网续玩"));
        mark = log.Mark();
        yield return Tap(charge);
        yield return Capture("board-feedback-round-online-offline-charging");
        yield return WaitFor(() => Exists("m_btnSkipCharge"), "选中充能中的 204 后出现跳过按钮", 3);
        yield return Click(Find("m_btnSkipCharge"));
        Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.SkipCharge(charge)), "断网续玩：跳过充能");
        Assert.That(session.State.ChargeEndTime(charge), Is.Zero, "跳过后可用");
        yield return Tap(charge);
        Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.TapEmitter(charge)), "断网续玩：跳过后点 204 产出");
        Assert.That(Feedback(), Does.Contain("待同步 2"), "跳过与发射留在本地等待补发");
        yield return AssertCauseSounds(log, mark, MergeSoundCause.ChargingRejected, SOUND_CHARGING_REJECT, 1, "断网续玩：充能中被拒");
        yield return AssertCauseSounds(log, mark, MergeSoundCause.ChargeSkipped, SOUND_CHARGE_SKIPPED, 1, "断网续玩：跳过");
        yield return AssertCauseSounds(log, mark, MergeSoundCause.Emit, SOUND_EMIT, 1, "断网续玩：发射");
        Assert.That(log.HapticsSince(mark).Select(report => (report.DurationMs, report.Amplitude)), Is.EqualTo(new[] { light }),
            "断网续玩：只有发射轻震一次");
        var offline = log.Mark();
        online.Net.GoOnline();
        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0, "自动重连补发并得到确认", 60);
        yield return WaitForPresentation(session);
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝");
        Assert.That(online.ConfirmedEvents, Is.EqualTo(commits.SelectMany(commit => commit.Events)),
            "服务器确认的事件与本地预测逐条相同");
        yield return Frames(30);
        Assert.That(log.CountSince(offline), Is.Zero, "重连恢复、补发与确认没有补播");
        yield return RestoreWithoutReplay(online, log, landings, "补发确认之后");

        // 五、开关互相独立，设备与声音失败照常落地、解锁。
        var production = BoardFeedbackConfigMgr.Instance.Settings.Config;
        foreach (var (sound, haptics) in new[] { (false, true), (true, false), (false, false) })
        {
            string what = $"音效{(sound ? "开" : "关")}、震动{(haptics ? "开" : "关")}";
            var config = production.DeepCopy();
            config.SoundEnabled = sound;
            config.HapticsEnabled = haptics;
            yield return FreeOneCell(online, special, charge);
            yield return SelectEmitter(charge);
            using var scope = BoardFeedbackConfigMgr.OverrideForTests(OfflineMergeBoardTests.Feedback(config));
            mark = log.Mark();
            int vibrations = log.Vibrations.Count;
            yield return Tap(charge);
            Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.TapEmitter(charge)), $"{what}：发射被接受");
            yield return WaitForIdle();
            yield return Frames(5);
            var sounds = log.SoundsSince(mark).Select(item => (item.SoundId, item.Outcome)).ToArray();
            if (sound)
                Assert.That(sounds, Is.EqualTo(new[] { (SOUND_EMIT, MergeSoundOutcome.Requested), (SOUND_EMIT, MergeSoundOutcome.Started) }),
                    $"{what}：发射音效实际起播");
            else
                Assert.That(sounds, Is.Empty, $"{what}：没有声音请求");
            var report = log.HapticsSince(mark).Single();
            Assert.That(report.Outcome, Is.EqualTo(haptics ? HapticOutcome.Committed : HapticOutcome.Disabled), $"{what}：触感请求的结果");
            Assert.That(log.Vibrations.Count - vibrations, Is.EqualTo(haptics ? 1 : 0), $"{what}：设备调用次数");
            AssertBoard(session.State);
        }

        yield return FreeOneCell(online, special, charge);
        yield return SelectEmitter(charge);
        log.Throws = true;
        mark = log.Mark();
        yield return Tap(charge);
        yield return WaitForIdle();
        log.Throws = false;
        Assert.That(log.HapticsSince(mark).Single().Outcome, Is.EqualTo(HapticOutcome.Failed), "设备抛错记 Failed");
        AssertBoard(session.State);

        var missing = production.DeepCopy();
        missing.EmitSound = SOUND_MERGE_15;
        yield return FreeOneCell(online, special, charge);
        yield return SelectEmitter(charge);
        using (BoardFeedbackConfigMgr.OverrideForTests(OfflineMergeBoardTests.Feedback(missing)))
        {
            mark = log.Mark();
            yield return Tap(charge);
            yield return WaitForIdle();
            yield return Frames(5);
            Assert.That(log.SoundsSince(mark).Select(item => (item.SoundId, item.Outcome)), Is.EqualTo(new[]
            {
                (SOUND_MERGE_15, MergeSoundOutcome.Requested), (SOUND_MERGE_15, MergeSoundOutcome.Failed)
            }), "音效表没有这条：记加载失败");
            Assert.That(log.HapticsSince(mark).Single().Outcome, Is.EqualTo(HapticOutcome.Committed), "音效缺失：触感照常");
            AssertBoard(session.State);
        }

        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0, "全部操作得到服务器确认", 60);
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝");
        Assert.That(online.ConfirmedEvents, Is.EqualTo(commits.SelectMany(commit => commit.Events)),
            "服务器确认的事件与本地预测逐条相同");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "一局结束时服务端状态与本地预测相同");
        yield return CaptureSettled("board-feedback-round-online");
    }

    /// <summary>GM 在行优先第一个空格放一枚 <paramref name="piece"/>，返回格子。</summary>
    private static int PutByGm(OnlineFixture online, int piece)
    {
        ClientGM.Instance.HandleClientGm($"merge_put {piece}");
        var commit = online.Commits[^1];
        Assert.That(commit.Command.Kind, Is.EqualTo(MergeCommandType.GmPutPiece), $"GM 放 {piece}");
        return commit.Events[0].Target;
    }

    /// <summary>
    /// 断开后等自动重连做快照恢复，再等逻辑时间走一秒：这期间没有新的声音、触感和落地查档，飘字已清，棋盘与逻辑一致。
    /// </summary>
    private static IEnumerator RestoreWithoutReplay(OnlineFixture online, FeedbackLog log, LandingLog landings, string what)
    {
        var session = online.BoardSession;
        var mark = log.Mark();
        int landed = landings.Records.Count;
        int restores = online.Restores;
        GameClient.Instance.Disconnect();
        yield return WaitForRestoredPresentation(online, session, restores);
        yield return NextLogicalSecond(session, $"{what}：快照恢复后逻辑时间再走一秒");
        Assert.That(log.CountSince(mark), Is.Zero, $"{what}：快照恢复没有补播声音或触感");
        Assert.That(landings.Records, Has.Count.EqualTo(landed), $"{what}：快照恢复没有补查落地");
        Assert.That(((MergeBoardUI)GameModule.UIModule.GetWindow<MergeBoardUI>()).PlayingLandingTips, Is.Empty,
            $"{what}：快照恢复后没有飘字");
        AssertBoard(session.State);
    }

    /// <summary>
    /// 点 <paramref name="emitter"/> 直到它全部层用完、进入充能；没有空格时先腾一格。充能按结算到当前逻辑时间的状态判断
    /// （<see cref="IMergeBoardSession.State"/> 停在最近一次提交，自然恢复后仍是旧截止秒）。
    /// </summary>
    private static IEnumerator DrainEmitter(OnlineFixture online, int emitter, params int[] keep)
    {
        var session = online.BoardSession;
        var kept = keep.Append(emitter).ToArray();
        Assert.That(session.Project().ChargeEndTime(emitter), Is.Zero, $"{emitter} 开始时可用");
        for (int i = 0; i < 100 && session.Project().ChargeEndTime(emitter) == 0; i++)
        {
            yield return FreeOneCell(online, kept);
            yield return SelectEmitter(emitter);
            int before = online.Commits.Count;
            yield return Tap(emitter);
            Assert.That(online.Commits, Has.Count.EqualTo(before + 1), $"点 {emitter} 产出");
        }
        Assert.That(session.State.ChargeEndTime(emitter), Is.Positive, $"{emitter} 用完一层进入充能");
        yield return WaitForIdle();
    }

    /// <summary>
    /// 棋盘没有空格时用界面腾一格：能合成就合成，合不了就选中最低级的非发射器棋子出售或删除（开局能动的棋子少、背包只有 8 格，
    /// 用完一层要处置二十多枚产物）；<paramref name="keep"/> 里的格子不动。
    /// </summary>
    private static IEnumerator FreeOneCell(OnlineFixture online, params int[] keep)
    {
        var session = online.BoardSession;
        int Empties() => session.State.States.Count(state => state == CellState.Empty);
        if (Empties() > 0)
            yield break;
        yield return WaitForIdle();
        int before = Empties();
        var rules = session.Rules;
        var state = session.State;
        var pair = ProductionStepPicker.Merges(rules, state, mergeOnlyTarget: false)
            .Where(item => !keep.Contains(item.Source) && !keep.Contains(item.Target))
            .Select(item => ((int Source, int Target)?)item).FirstOrDefault();
        if (pair != null)
        {
            yield return Drag(pair.Value.Source, pair.Value.Target);
        }
        else
        {
            int spare = Enumerable.Range(0, state.Cells.Count).Where(cell => !keep.Contains(cell) &&
                    (MergeCellAccess.CanDispose(rules, state, cell, PieceDisposal.Sell) ||
                     MergeCellAccess.CanDispose(rules, state, cell, PieceDisposal.Delete)) &&
                    rules.Pieces[state.Cells[cell]].Kind != PieceKind.Emitter)
                .OrderBy(cell => rules.Pieces[state.Cells[cell]].Level).ThenBy(cell => cell).DefaultIfEmpty(-1).First();
            Assert.That(spare, Is.GreaterThanOrEqualTo(0), "棋盘上没有可合成或可处置的棋子");
            yield return Tap(spare);
            yield return Click(Find(Exists("m_btnSell") ? "m_btnSell" : "m_btnDelete"));
        }
        Assert.That(Empties(), Is.GreaterThan(before), "腾出一格");
        yield return WaitForIdle();
    }
}
