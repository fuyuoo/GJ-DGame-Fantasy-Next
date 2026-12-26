using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Tasks;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 换规则时先同步完当前对局（spec #301，#307）。批次由真实 Game 发起、裁决和放行：用例经玩法目录交运维命令，
/// 候选只比原规则多扣一点体力（<c>GameplayOperator.PrepareUnity</c>），放行过的用例最后撤回到原规则。
/// 撤销邀请、摘要分歧、放行的那一小段用改写报文模拟，真实服务器的这几种由 MergeAuthority 验证。
/// 用例受确认期限（8 秒）和回执间隔（3 秒）限制，部分超过 20 秒。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    private const int TEXT_REDO = 51000036;

    #region 运维一侧

    [Serializable]
    private sealed class OperatorReply
    {
        public string outcome;
        public string message;
        public OperatorVersion current;
        public OperatorBatch @switch;
    }

    [Serializable]
    private sealed class OperatorVersion
    {
        public long generation;
        public string playVersion;
    }

    [Serializable]
    private sealed class OperatorBatch
    {
        public OperatorBatchState batch;
        public OperatorSeat[] roles;
    }

    [Serializable]
    private sealed class OperatorBatchState
    {
        public string state;
    }

    [Serializable]
    private sealed class OperatorSeat
    {
        public long role;
    }

    /// <summary>一条用例里的运维：发起、取消、放行，结束时把规则撤回原样。</summary>
    private sealed class SwitchOperator
    {
        private readonly string m_home;
        private bool m_switched;

        public SwitchOperator(OnlineFixture online)
        {
            m_home = online.GameplayHome;
        }

        public OperatorReply Reply { get; private set; }
        public long Generation { get; private set; }
        private bool m_open;

        private IEnumerator Execute(string command)
        {
            string id = $"unity-{Directory.GetFiles(Path.Combine(m_home, "commands")).Length + 1:0000}";
            string path = Path.Combine(m_home, "commands", id), result = Path.Combine(m_home, "state", "results", id + ".json");
            File.WriteAllText(path + ".tmp", command);
            File.Move(path + ".tmp", path + ".json");
            yield return WaitFor(() => File.Exists(result), $"运维命令有结果：{command}", 20);
            // 改名刚完成的瞬间可能还被占着。
            yield return null;
            Reply = JsonUtility.FromJson<OperatorReply>(File.ReadAllText(result));
        }

        // 代次比当前和以往每一批都高；候选的代次是 1000 的倍数，执行过更高代次后换下一个候选。
        private static long Next(string home, long current, bool candidate)
        {
            long floor = candidate ? (current / 1000 + 1) * 1000 : current;
            return floor + Directory.GetFiles(Path.Combine(home, "commands")).Length + 1;
        }

        /// <summary>
        /// 发起一批，只等 <paramref name="online"/> 的角色，<paramref name="wait"/> 为假时谁都不等；
        /// <paramref name="capable"/> 为假时它的发布号不在有结清能力的名单里；<paramref name="back"/> 为真时撤回到原规则。
        /// </summary>
        public IEnumerator Begin(OnlineFixture online, bool capable = true, bool back = false, bool wait = true)
        {
            yield return Execute("{\"action\":\"status\"}");
            long current = Reply.current.generation;
            string candidate = back ? "" : $"\"candidate\":\"unity-{current / 1000 + 1}\",";
            // 先发起一批谁都没有能力的，取得库里全部角色，再取消。
            long probe = Next(m_home, current, !back);
            yield return Execute($"{{\"action\":\"switch\",{candidate}\"generation\":{probe},\"settleReleases\":[\"nobody\"]}}");
            Assert.That(Reply.outcome, Is.EqualTo("Paused").Or.EqualTo("AllSettled"), Reply.message);
            var others = (Reply.@switch?.roles ?? Array.Empty<OperatorSeat>()).Select(seat => seat.role).Where(role => !wait || role != online.Role).ToArray();
            yield return Execute($"{{\"action\":\"cancel\",\"generation\":{probe}}}");
            Assert.That(Reply.outcome, Is.EqualTo("cancelled"), Reply.message);

            Generation = Next(m_home, current, !back);
            string release = capable ? OnlineMergeBoardSession.LoadedReleaseId : "other-release";
            yield return Execute($"{{\"action\":\"switch\",{candidate}\"generation\":{Generation},\"settleReleases\":[\"{release}\"],\"absent\":[{string.Join(",", others)}]}}");
            Assert.That(Reply.outcome, Is.Not.EqualTo("rejected"), Reply.message);
            m_open = true;
        }

        public IEnumerator Cancel()
        {
            yield return Execute($"{{\"action\":\"cancel\",\"generation\":{Generation}}}");
            Assert.That(Reply.outcome, Is.EqualTo("cancelled"), Reply.message);
            m_open = false;
        }

        public IEnumerator Release()
        {
            yield return Execute($"{{\"action\":\"release\",\"generation\":{Generation},\"client\":\"{(m_switched ? "unity-base" : "unity-next")}\"}}");
            Assert.That(Reply.outcome, Is.EqualTo("effective"), Reply.message);
            (m_open, m_switched) = (false, !m_switched);
        }

        /// <summary>等服务器那边全部结清，不看客户端。</summary>
        public IEnumerator WaitForAllSettled()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 30;
            do
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "30 秒内全部结清");
                yield return Execute("{\"action\":\"status\"}");
            }
            while (Reply.@switch.batch.state != "AllSettled");
        }

        /// <summary>放行之后再激活下一个候选：规则相同，代次更高。</summary>
        public IEnumerator Repair()
        {
            yield return Execute("{\"action\":\"status\"}");
            yield return Execute($"{{\"action\":\"activate\",\"candidate\":\"unity-{Reply.current.generation / 1000 + 1}\"}}");
            Assert.That(Reply.outcome, Is.EqualTo("activated"), Reply.message);
        }

        /// <summary>没结束的批次取消，放行过的撤回；之后的用例仍在原规则上。</summary>
        public IEnumerator Restore(OnlineFixture online)
        {
            if (m_open)
                yield return Cancel();
            if (!m_switched)
                yield break;
            // 已切换的角色都不在线，不必等。
            yield return Begin(online, back: true, wait: false);
            yield return Release();
        }
    }

    // 用例体成功或失败都撤回，失败时由 DisposeAbandoned 执行这里的 finally。服务器是另一个进程，这里可以不让出帧等它。
    private static IEnumerator Switching(OnlineFixture online, Func<SwitchOperator, IEnumerator> steps)
    {
        var gameplay = new SwitchOperator(online);
        try
        {
            yield return steps(gameplay);
        }
        finally
        {
            Drain(gameplay.Restore(online));
        }

        static void Drain(IEnumerator waiting)
        {
            while (waiting.MoveNext())
            {
                if (waiting.Current is IEnumerator nested)
                    Drain(nested);
                else
                    System.Threading.Thread.Sleep(20);
            }
        }
    }

    #endregion

    private static IEnumerator WaitForSettled(OnlineFixture online, bool redo) => WaitFor(() =>
        online.BoardSession.Status == EMergeSessionStatus.SwitchSettled && Feedback() == SwitchText(PatchTexts.SETTLED_AWAIT_BATCH, redo),
        redo ? "旧分支按权威恢复关闭，提示重做" : "旧分支已结清，等待整批", 40);

    private static IEnumerator WaitForRecovered(OnlineFixture online) => WaitFor(() =>
        online.BoardSession.Status == EMergeSessionStatus.SwitchSettled && Feedback() == G.R(PatchTexts.RECOVERED_AWAIT_BATCH),
        "旧分支按权威恢复关闭，本机没有积压，只显示一句", 40);

    private static string SwitchText(int text, bool redo) => redo ? $"{G.R(TEXT_REDO)}\n{G.R(text)}" : G.R(text);

    /// <summary>中英文各走一遍，结束后换回原来的语言。</summary>
    private static IEnumerator InBothLanguages(Func<LocalAreaType, IEnumerator> steps)
    {
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                yield return steps(locale);
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    /// <summary>暂停时拖拽和会话提交都不生效，一段时间内也没有自动操作。</summary>
    private static IEnumerator AssertPaused(OnlineFixture online)
    {
        var session = online.BoardSession;
        int commits = online.Commits.Count;
        Assert.That(session.CanSubmit, Is.False);
        Assert.That(session.TrySubmit(MergeCommand.SettleShop(), out _), Is.False, "商城结算不提交");
        Assert.That(session.TrySubmit(MergeCommand.AutoEmit(), out _), Is.False, "自动补位不提交");
        var (at, empty) = FirstMove(session);
        var pointer = PressCell(at, false);
        pointer.MoveTo(CellCenter(empty));
        yield return null;
        Assert.That(Settling(), Is.False, "棋子拿不起来");
        pointer.Release();
        yield return new WaitForSecondsRealtime(0.5f);
        Assert.That(online.Commits, Has.Count.EqualTo(commits), "没有新操作");
    }

    private static IEnumerator QueueMoves(OnlineFixture online, int count)
    {
        var (at, empty) = FirstMove(online.BoardSession);
        for (int i = 0; i < count; i++)
        {
            yield return PlayMove(online, at, empty);
            (at, empty) = (empty, at);
        }
    }

    /// <summary>断网攒下操作时开始换规则：重连后停下新操作，队列照常发完，正常结清、不提示重做、不重播。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchSettlesTheOfflineQueue() =>
        Run(PlayOnline(online => Switching(online, gameplay => SettleOfflineQueue(online, gameplay))));

    private static IEnumerator SettleOfflineQueue(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var session = online.BoardSession;
        int confirmed = online.Commits.Count;
        online.HoldOffline();
        yield return QueueMoves(online, 3);
        yield return gameplay.Begin(online);

        var prompts = new List<string>();
        void Watch(IMergeBoardSession _)
        {
            if (Exists("m_textFeedback") && (prompts.Count == 0 || prompts[^1] != Feedback()))
                prompts.Add(Feedback());
        }
        int batch = online.Batches.Count;
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardChanged(Watch);
        try
        {
            // 第一次回执的答复丢掉，下一次要等到期限之后，“正在结清”停得住。
            online.LoseRulings = 1;
            online.Net.GoOnline();
            yield return WaitFor(() => session.SwitchPaused && Feedback() == G.R(PatchTexts.SETTLE_WAITING), "重连后停下新操作", 30);
            yield return AssertPaused(online);
            yield return CaptureSettled("switch-settling");
            yield return WaitForSettled(online, redo: false);
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardChanged(Watch);
        }
        yield return CaptureSettled("switch-settled");
        Assert.That(session.PendingCount, Is.Zero, "队列发完");
        Assert.That(session.NeedsReplay, Is.Not.True, "正常结清不要求重做");
        Assert.That(online.Restores, Is.Zero, "没有整页恢复，不重播表现");
        Assert.That(online.Batches.Skip(batch).SelectMany(item => item.Commands).Select(item => item.Sequence).Distinct(),
            Is.EqualTo(new[] { confirmed + 1L, confirmed + 2L, confirmed + 3L }), "只补未确认的后缀，按原序号");
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)), "每步只结算一次，事件与预测相同");
        Assert.That(online.Receipts.Select(item => item.Upper), Is.All.EqualTo(confirmed + 3L), "声明的上界一直不变");
        Assert.That(online.Receipts.Select(item => item.Entry), Is.All.EqualTo(MergeSwitchEntry.Resume), "同一进程续接");
        Assert.That(online.Receipts.Select(item => item.Release), Is.All.EqualTo(OnlineMergeBoardSession.LoadedReleaseId), "报告实际装载的发布号");
        Assert.That(prompts.Count(text => text == G.R(PatchTexts.SETTLED_AWAIT_BATCH)), Is.EqualTo(1), "结清只提示一次");
        yield return WaitFor(() => BacklogFiles(online).Length == 0, "本机文件已删", 2);
        yield return AssertPaused(online);
    }

    // 登录后换规则，本人已结清，等待整批。
    private static IEnumerator SettleOnline(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return gameplay.Begin(online);
        yield return WaitForSettled(online, redo: false);
    }

    private static IEnumerator SettleAndRelease(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return SettleOnline(online, gameplay);
        yield return gameplay.Release();
        yield return WaitFor(() => online.BoardSession.Status == EMergeSessionStatus.UpdateRequired && Feedback() == G.R(PatchTexts.UPDATE_RELOGIN),
            "整批生效后提示更新", 10);
    }

    /// <summary>结清后等待整批：回执定时重发，放行后不再发。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchReceiptsRepeatUntilTheRelease() =>
        Run(PlayOnline(online => Switching(online, gameplay => RepeatReceipts(online, gameplay))));

    private static IEnumerator RepeatReceipts(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return SettleOnline(online, gameplay);
        int receipts = online.Receipts.Count;
        yield return WaitFor(() => online.Receipts.Count >= receipts + 2, "等待整批时定时重发回执", 10);
        yield return gameplay.Release();
        yield return WaitFor(() => online.BoardSession.Status == EMergeSessionStatus.UpdateRequired, "得知整批生效", 10);
        receipts = online.Receipts.Count;
        yield return new WaitForSecondsRealtime(4);
        Assert.That(online.Receipts, Has.Count.EqualTo(receipts), "生效后不再发回执");
    }

    /// <summary>整批放行后提示更新，留在棋盘页，由玩家自己重开。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchReleaseAsksForTheUpdate() =>
        Run(PlayOnline(online => Switching(online, gameplay => AskForUpdate(online, gameplay))));

    private static IEnumerator AskForUpdate(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return SettleAndRelease(online, gameplay);
        yield return CaptureSettled("switch-update-required");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Not.Null, "不自动重启、不自动回登录页");
    }

    /// <summary>整批放行后旧客户端再登录：留在登录页提示更新，不开放云端棋盘。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchedOldClientIsAskedToUpdateAtLogin() =>
        Run(PlayOnline(online => Switching(online, gameplay => LoginWithOldClient(online, gameplay))));

    private static IEnumerator LoginWithOldClient(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return SettleAndRelease(online, gameplay);
        yield return ReturnToLogin();
        yield return online.SignIn();
        yield return WaitFor(() => TipText() == G.R(PatchTexts.UPDATE_RELOGIN), "旧客户端登录时提示更新", 15);
        yield return Capture("switch-login-update");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null, "错版不开放云端棋盘");
    }

    /// <summary>整批放行后没更新的客户端：游客离线棋盘照常能进。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchedOldClientStillPlaysOffline() =>
        Run(PlayOnline(online => Switching(online, gameplay => PlayOfflineWithOldClient(online, gameplay))));

    private static IEnumerator PlayOfflineWithOldClient(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return SettleAndRelease(online, gameplay);
        yield return ReturnToLogin();
        GameModule.OpenOfflineMergeBoard();
        yield return WaitFor(() => GameModule.UIModule.GetWindow<GmMergeBoardUI>() != null && Exists("MergeCell0"), "离线棋盘仍能进", 5);
        GameModule.UIModule.CloseAllWindows();
        yield return ReturnToLogin();
    }

    /// <summary>
    /// 结清了但确认和答复都丢了，断线期间整批放行、又激活了同规则的修复：目标代次已不是那一批的，
    /// 重连后仍得知自己那一批的结论，提示更新，不停在“请重连”，也不误报要重做。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchMissedBeforeALaterRepairStillAsksForTheUpdate() =>
        Run(PlayOnline(online => Switching(online, gameplay => MissTheReleaseThenRepair(online, gameplay))));

    private static IEnumerator MissTheReleaseThenRepair(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        online.SavesDown = true;
        yield return QueueMoves(online, 2);
        yield return gameplay.Begin(online);
        yield return WaitFor(() => online.Receipts.Count >= 2, "先声明上界，操作还没确认", 15);
        // 之后补交的操作在服务器上结清，确认和答复都收不到。
        online.LoseConfirmations = online.LoseRulings = int.MaxValue;
        online.SavesDown = false;
        yield return gameplay.WaitForAllSettled();
        online.HoldOffline();
        online.LoseConfirmations = online.LoseRulings = 0;
        yield return gameplay.Release();
        yield return gameplay.Repair();
        Assert.That(online.BoardSession.PendingCount, Is.EqualTo(2), "手里还有积压");
        online.Net.GoOnline();
        yield return WaitFor(() => online.BoardSession.Status == EMergeSessionStatus.UpdateRequired && Feedback() == G.R(PatchTexts.UPDATE_RELOGIN),
            "重连后提示更新，不提示重做", 30);
        Assert.That(online.BoardSession.PendingCount, Is.Zero, "丢了确认的操作算已结清");
    }

    /// <summary>
    /// 本人结清后整批取消：旧分支仍关着，按原版换新分支接着玩，序号连续；同代次和别人的迟到通知不改变状态。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchCancelledAfterSettlingOpensANewBranch() =>
        Run(PlayOnline(online => Switching(online, gameplay => CancelAfterSettling(online, gameplay))));

    private static IEnumerator CancelAfterSettling(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var session = (OnlineMergeBoardSession)online.BoardSession;
        string branch = online.Batches[^1].Branch;
        session.OnSwitchNotify(Notice(gameplay.Generation + 1, "someone-else", MergeSettleDisposition.NotYet));
        Assert.That(session.SwitchPaused, Is.False, "别的角色的通知不理会");

        yield return gameplay.Begin(online);
        yield return WaitForSettled(online, redo: false);
        session.OnSwitchNotify(Notice(gameplay.Generation - 1, branch, MergeSettleDisposition.TargetEffective));
        Assert.That(session.Status, Is.EqualTo(EMergeSessionStatus.SwitchSettled), "旧代次的生效通知不理会");

        int openings = online.Openings;
        yield return gameplay.Cancel();
        yield return WaitFor(() => TipText() == G.R(PatchTexts.SWITCH_CANCELLED), "提示已取消", 10);
        yield return WaitFor(() => session.Status == EMergeSessionStatus.Ready && session.CanSubmit, "换新分支后恢复操作", 10);
        yield return Capture("switch-cancelled");
        Assert.That(online.Openings, Is.EqualTo(openings + 1));
        Assert.That(online.PreviousBranch, Is.Empty, "原分支已封闭，以空分支开局");
        Assert.That(online.Restores, Is.Zero, "进度没变，界面不重建");

        yield return QueueMoves(online, 1);
        yield return WaitForConfirmed(online);
        string opened = online.Batches[^1].Branch;
        Assert.That(opened, Is.Not.EqualTo(branch));
        foreach (string target in new[] { branch, opened })
        {
            foreach (var late in new[] { MergeSettleDisposition.NotYet, MergeSettleDisposition.SettledAwaitBatch, MergeSettleDisposition.TargetEffective })
                session.OnSwitchNotify(Notice(gameplay.Generation, target, late));
        }
        Assert.That((session.Status, session.CanSubmit), Is.EqualTo((EMergeSessionStatus.Ready, true)), "取消后同代次的迟到通知不触发更新");
        yield return AssertSettledOnce(online);
    }

    private static G2C_MergeSwitchNotify Notice(long generation, string branch, MergeSettleDisposition disposition)
    {
        var notify = G2C_MergeSwitchNotify.Create();
        notify.Disposition = disposition;
        notify.State = CSMergeSwitchState.Create();
        notify.State.Branch = branch;
        notify.State.Target = CSMergeVersionTarget.Create();
        notify.State.Target.PlayVersion = "other-rules";
        notify.State.Target.ReleaseId = "other-release";
        notify.State.Target.Generation = generation;
        notify.State.Target.Action = disposition == MergeSettleDisposition.TargetEffective
            ? MergeVersionAction.UpdateRelogin : MergeVersionAction.SettleOldBranch;
        return notify;
    }

    /// <summary>还没结清就取消：接着用原分支，攒着的操作和之后的新操作都在原分支上确认。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchCancelledBeforeSettlingKeepsTheBranch() =>
        Run(PlayOnline(online => Switching(online, gameplay => CancelBeforeSettling(online, gameplay))));

    private static IEnumerator CancelBeforeSettling(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var session = online.BoardSession;
        string branch = online.Batches[^1].Branch;
        int openings = online.Openings;
        online.SavesDown = true;
        yield return QueueMoves(online, 1);
        yield return gameplay.Begin(online);
        yield return WaitFor(() => session.SwitchPaused, "收到通知，停下新操作", 10);
        yield return AssertPaused(online);
        Assert.That(session.PendingCount, Is.EqualTo(1), "没有结清");
        yield return gameplay.Cancel();
        yield return WaitFor(() => !session.SwitchPaused, "取消后不再暂停", 10);
        online.SavesDown = false;
        yield return QueueMoves(online, 1);
        yield return WaitFor(() => session.PendingCount == 0, "两步都确认", 30);
        Assert.That(online.Batches[^1].Branch, Is.EqualTo(branch), "接着用原分支");
        Assert.That(online.Openings, Is.EqualTo(openings));
        yield return AssertSettledOnce(online);
    }

    /// <summary>
    /// 确认、回执答复都丢，结清后又断线：各自重试，得到同一结果，只结算一次；离线时取消，重连后换新分支并提示。
    /// </summary>
    [UnityTest, Timeout(240_000)]
    public IEnumerator SwitchSurvivesLostRepliesAndDisconnects() =>
        Run(PlayOnline(online => Switching(online, gameplay => SettleThroughLosses(online, gameplay))));

    private static IEnumerator SettleThroughLosses(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var session = online.BoardSession;
        online.HoldOffline();
        yield return QueueMoves(online, 2);
        yield return gameplay.Begin(online);
        online.LoseConfirmations = 1;
        online.LoseRulings = 1;
        online.Net.GoOnline();
        yield return WaitFor(() => online.LostEvents.Count == 1 && online.LoseRulings == 0, "确认和回执答复都丢了", 30);
        // 旧分支此时已在服务器关闭。断开重来：开局没有分支，由回执取得结果。
        online.HoldOffline();
        yield return WaitFor(() => Feedback() == G.R(PatchTexts.RECONNECT_KEPT, 2), "提示操作已保留、正在重连", 10);
        yield return CaptureSettled("switch-reconnect-kept");
        yield return AssertPaused(online);
        online.Net.GoOnline();
        yield return WaitForSettled(online, redo: false);
        Assert.That(session.PendingCount, Is.Zero, "丢了确认的操作算已结清");
        Assert.That(online.Restores, Is.Zero, "不重播表现");

        // 等待时断线：恢复后还是等待，不更新、不换分支。
        GameClient.Instance.Disconnect();
        Assert.That(session.Status, Is.EqualTo(EMergeSessionStatus.Disconnected));
        yield return WaitForSettled(online, redo: false);

        online.HoldOffline();
        yield return gameplay.Cancel();
        online.Net.GoOnline();
        yield return WaitFor(() => session.Status == EMergeSessionStatus.Ready && session.CanSubmit, "取消通知丢了，重连后照样换新分支", 30);
        yield return QueueMoves(online, 1);
        yield return WaitForConfirmed(online);
        yield return AssertSettledOnce(online);
    }

    /// <summary>
    /// 换规则途中强退，本机留着积压：重新登录先核对积压再声明，按原序号发完，正常结清、不提示重做。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchColdLoginWithASavedBacklogSettles() =>
        Run(PlayOnline(online => Switching(online, gameplay => SettleSavedBacklog(online, gameplay))));

    private static IEnumerator SettleSavedBacklog(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        byte[] opening = online.OpeningState;
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        int confirmed = online.Commits.Count;
        online.HoldOffline();
        yield return QueueMoves(online, 3);
        yield return WaitForSaved();
        var before = online.BoardSession.State;
        yield return Kill(online);
        yield return gameplay.Begin(online);
        online.Net.GoOnline();

        yield return online.Relogin();
        Assert.That(online.BoardSession.SavedProgress is { Resumed: true, Steps: 3 }, Is.True, "接上本机积压");
        AssertSameState(before, online.BoardSession.State, "棋盘与强退前相同");
        yield return WaitForSettled(online, redo: false);
        Assert.That((online.Receipts[0].Entry, online.Receipts[0].Upper), Is.EqualTo((MergeSwitchEntry.ColdLogin, confirmed + 3L)),
            "首次声明就带上整段积压");
        yield return WaitFor(() => BacklogFiles(online).Length == 0, "本机文件已删", 2);
        yield return gameplay.Cancel();
        yield return WaitForSynced(online);
        yield return AssertSettledOnce(online, opening);
    }

    /// <summary>
    /// 换规则途中没有积压的冷登录：服务器不能确定有没有丢操作，按权威恢复关闭旧分支，提示如有未同步的操作请重做。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchColdLoginWithoutABacklogIsToldToRedo() =>
        Run(PlayOnline(online => Switching(online, gameplay => RecoverColdLogin(online, gameplay))));

    private static IEnumerator RecoverColdLogin(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var before = online.BoardSession.State;
        yield return ReturnToLogin();
        yield return gameplay.Begin(online);
        yield return online.Relogin();
        yield return InBothLanguages(CaptureRecovered);
        IEnumerator CaptureRecovered(LocalAreaType locale)
        {
            yield return WaitForRecovered(online);
            yield return CaptureSettled("switch-recovered-" + locale);
        }
        AssertSameState(before, online.BoardSession.State, "进度是服务器的，没有重复发奖");
        Assert.That((online.Receipts[0].Entry, online.Receipts[0].Pending), Is.EqualTo((MergeSwitchEntry.ColdLogin, false)));
    }

    /// <summary>冷登录结清后、整批放行前再登录：登录页给出和棋盘页同样的一句，不开放棋盘。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchLoginWhileWaitingKeepsTheBoardClosed() =>
        Run(PlayOnline(online => Switching(online, gameplay => LoginWhileWaiting(online, gameplay))));

    private static IEnumerator LoginWhileWaiting(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return RecoverColdLogin(online, gameplay);
        yield return InBothLanguages(LoginAgain);

        IEnumerator LoginAgain(LocalAreaType locale)
        {
            yield return ReturnToLogin();
            yield return online.SignIn();
            yield return WaitFor(() => TipText() == G.R(PatchTexts.RECOVERED_AWAIT_BATCH), "再登录时说明已恢复、等待新版本", 15);
            yield return Capture("switch-login-waiting-" + locale);
            Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null, "没有分支，不开放棋盘");
        }
    }

    /// <summary>登录要先结清而服务器答“还不能结清”、没给裁决或回错误：都请玩家稍后重试。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchLoginWithoutARulingAsksToTryLater() =>
        Run(PlayOnline(online => Switching(online, gameplay => LoginWithoutARuling(online, gameplay))));

    private static IEnumerator LoginWithoutARuling(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return ReturnToLoginUnsettled(online, gameplay);
        var cases = new (string What, Action<G2C_MergeSettleResponse> Tamper)[]
        {
            ("还不能结清", response => response.Disposition = MergeSettleDisposition.NotYet),
            ("没给裁决", response => response.Disposition = MergeSettleDisposition.Unknown),
            ("回错误", response => response.ErrorCode = 1)
        };
        for (int i = 0; i < cases.Length; i++)
        {
            var (what, tamper) = cases[i];
            online.TamperRuling = tamper;
            if (i == 0)
                yield return online.SignIn();
            else
                yield return online.Enter();
            yield return ExpectLoginStops(what, PatchTexts.VERSION_UNKNOWN);
            online.TamperRuling = null;
        }
    }

    /// <summary>登录要先结清而服务器一直没有答复：等满 8 秒期限后提示登录超时。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchLoginWithoutAReplyTimesOut() =>
        Run(PlayOnline(online => Switching(online, gameplay => LoginWithoutAReply(online, gameplay))));

    private static IEnumerator LoginWithoutAReply(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return ReturnToLoginUnsettled(online, gameplay);
        online.LoseRulings = 1;
        yield return online.SignIn();
        yield return ExpectLoginStops("没有答复", Texts.LoginTimeout);
    }

    /// <summary>整批放行前回到登录页，再登录时要先向服务器问裁决；之前的提示已消失。</summary>
    private static IEnumerator ReturnToLoginUnsettled(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return RecoverColdLogin(online, gameplay);
        yield return ReturnToLogin();
        yield return WaitFor(() => TipText() == null, "之前的提示消失", 4);
    }

    /// <summary>登录停下：登录页提示 <paramref name="text"/>，不打开棋盘；等提示消失后返回。</summary>
    private static IEnumerator ExpectLoginStops(string what, int text)
    {
        yield return WaitFor(() => TipText() != null, $"{what}：登录页有提示", 15);
        Assert.That(TipText(), Is.EqualTo(G.R(text)), what);
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null, $"{what}：不打开棋盘");
        yield return WaitFor(() => TipText() == null, "提示消失", 4);
    }

    /// <summary>冷登录结清后整批取消：再登录照常进入，进度不变。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchCancelledAfterAColdLoginReopensTheBoard() =>
        Run(PlayOnline(online => Switching(online, gameplay => LoginAfterCancel(online, gameplay))));

    private static IEnumerator LoginAfterCancel(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return RecoverColdLogin(online, gameplay);
        var before = online.BoardSession.State;
        yield return ReturnToLogin();
        yield return gameplay.Cancel();
        yield return online.Relogin();
        Assert.That(online.BoardSession.CanSubmit, Is.True, "取消后照常进入");
        AssertSameState(before, online.BoardSession.State, "进度不变");
    }

    /// <summary>换规则期间新角色不开局，提示稍后重试。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchKeepsNewPlayersOut() =>
        Run(PlayOnline(online => Switching(online, gameplay => LoginAsNewPlayer(online, gameplay))));

    private static IEnumerator LoginAsNewPlayer(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return ReturnToLogin();
        yield return gameplay.Begin(online);
        online.UseAccount();
        yield return online.StartLogin();
        yield return WaitFor(() => TipText() == G.R(PatchTexts.VERSION_UNKNOWN), "提示稍后重试", 15);
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
    }

    /// <summary>强退后一直没上线，整批没有等它就放行了：再登录时先说明积压作废要重做，再提示更新，本机不再留着积压。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchReleasedWithoutThePlayerAsksForRedoAndUpdate() =>
        Run(PlayOnline(online => Switching(online, gameplay => MissTheRelease(online, gameplay))));

    private static IEnumerator MissTheRelease(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        online.HoldOffline();
        yield return QueueMoves(online, 2);
        yield return WaitForSaved();
        yield return Kill(online);
        yield return gameplay.Begin(online, wait: false);
        yield return gameplay.Release();
        online.Net.GoOnline();
        yield return online.SignIn();
        yield return WaitFor(() => TipText() == SwitchText(PatchTexts.UPDATE_RELOGIN, redo: true), "说明要重做并提示更新", 15);
        yield return Capture("switch-login-redo-update");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null, "错版不开放云端棋盘");
        Assert.That(BacklogFiles(online), Is.Empty);
    }

    /// <summary>
    /// 本机留着积压时另一台设备登录并接管：旧分支按权威恢复关闭；原设备再登录时提示重做，作废的积压不再留在本机。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchTakenOverByAnotherDeviceDropsTheBacklog() =>
        Run(PlayOnline(online => Switching(online, gameplay => LoseToAnotherDevice(online, gameplay))));

    private static IEnumerator LoseToAnotherDevice(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        online.HoldOffline();
        yield return QueueMoves(online, 2);
        yield return WaitForSaved();
        string token = online.LoginData.Token;
        int server = online.LoginData.CurServerInfo.ServerID;
        yield return Kill(online);
        yield return gameplay.Begin(online);
        MergeSettleDisposition? ruling = null;
        online.SettleOnAnotherDevice(token, server, gameplay.Generation, result => ruling = result).Coroutine();
        yield return WaitFor(() => ruling != null, "另一台设备开局并声明", 15);
        Assert.That(ruling, Is.EqualTo(MergeSettleDisposition.SettledAwaitBatch));

        online.Net.GoOnline();
        Assert.That(BacklogFiles(online), Has.Length.EqualTo(1));
        yield return online.SignIn();
        yield return WaitFor(() => TipText() == SwitchText(PatchTexts.SETTLED_AWAIT_BATCH, redo: true), "原设备登录时提示重做", 15);
        yield return Capture("switch-login-redo-waiting");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
        Assert.That(BacklogFiles(online), Is.Empty, "作废的积压不再保留");
    }

    /// <summary>同版摘要对不上：服务器按权威恢复关闭旧分支，没确认的操作丢弃，界面退回已确认状态并提示重做。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchDigestMismatchRestoresTheConfirmedState() =>
        Run(PlayOnline(online => Switching(online, gameplay => SettleWithBadDigest(online, gameplay))));

    private static IEnumerator SettleWithBadDigest(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var confirmed = online.BoardSession.State;
        // 指令批次写不进去，积压留在手里。
        online.SavesDown = true;
        yield return QueueMoves(online, 1);
        online.TamperReceipt = request => request.State.ConfirmedDigest = "bad-digest";
        yield return gameplay.Begin(online);
        yield return InBothLanguages(AskForRedo);
        IEnumerator AskForRedo(LocalAreaType locale)
        {
            yield return WaitForSettled(online, redo: true);
            yield return CaptureSettled("switch-redo-" + locale);
        }
        Assert.That(online.BoardSession.PendingCount, Is.Zero);
        Assert.That(online.Restores, Is.EqualTo(1), "只恢复一次");
        AssertSameState(confirmed, online.BoardSession.State, "退回服务器已确认的状态");
        online.TamperReceipt = null;
        online.SavesDown = false;
        yield return gameplay.Cancel();
        yield return WaitFor(() => online.BoardSession.CanSubmit, "取消后换新分支接着玩", 15);
        AssertSameState(confirmed, online.BoardSession.State, "从已确认状态接着玩");
    }

    /// <summary>结清途中邀请被撤销：回到登录页并说明，积压和本机文件都丢掉。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchRevokedInviteReturnsToLogin() =>
        Run(PlayOnline(online => Switching(online, gameplay => RevokeWhileSettling(online, gameplay))));

    private static IEnumerator RevokeWhileSettling(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        online.SavesDown = true;
        yield return QueueMoves(online, 1);
        yield return WaitForSaved();
        Assert.That(BacklogFiles(online), Is.Not.Empty);
        online.TamperRuling = response => response.Disposition = MergeSettleDisposition.InviteRevoked;
        yield return gameplay.Begin(online);
        yield return WaitFor(() => Exists("m_btnOpenLogin") && TipText() == G.R(PatchTexts.SWITCH_INVITE_REVOKED), "回到登录页并说明", 15);
        yield return Capture("switch-revoked");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        Assert.That(online.LoginData.Token, Is.Null);
        Assert.That(BacklogFiles(online), Is.Empty);
    }

    /// <summary>客户端的发布号不在有结清能力的名单里：整批暂停，这个客户端收不到任何提示，照常玩。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchLeavesOtherClientsPlaying() =>
        Run(PlayOnline(online => Switching(online, gameplay => PlayWhilePaused(online, gameplay))));

    private static IEnumerator PlayWhilePaused(OnlineFixture online, SwitchOperator gameplay)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var session = online.BoardSession;
        yield return gameplay.Begin(online, capable: false);
        Assert.That(gameplay.Reply.outcome, Is.EqualTo("Paused"));
        yield return QueueMoves(online, 1);
        yield return WaitForConfirmed(online);
        Assert.That(session.SwitchPaused, Is.False);
        Assert.That(online.Receipts, Is.Empty);
        yield return AssertSettledOnce(online);
    }

    /// <summary>放行的那一小段服务器不收操作：保留队列、自动重试，不当成错版。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SwitchReleaseWindowOnlyDelaysTheCommit() => Run(PlayOnline(CommitDuringTheRelease));

    private static IEnumerator CommitDuringTheRelease(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForConfirmed(online);
        var seen = new HashSet<EMergeSessionStatus>();
        void Watch(IMergeBoardSession changed) => seen.Add(changed.Status);
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardChanged(Watch);
        try
        {
            online.TamperReply = response =>
            {
                response.Status = MergePlayStatus.VersionMismatch;
                response.Target.Action = MergeVersionAction.Reconnect;
            };
            yield return QueueMoves(online, 1);
            yield return WaitForConfirmed(online);
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardChanged(Watch);
        }
        Assert.That(seen, Is.EquivalentTo(new[] { EMergeSessionStatus.Ready, EMergeSessionStatus.AwaitingCommandRetry }), "只是稍后重试，不当成错版");
        yield return AssertSettledOnce(online);
    }
}
