using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DGame.SharedGameplay;
using Fantasy;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 强退后接着同步（spec #520，#526）。“强退”是丢掉会话和内存里的积压，只留那一刻磁盘上的文件（<see cref="Kill"/>），再重新登录。
/// 文件内容对不上、损坏、版本不同的判断在 GameClientTests 的 Ledger 用例。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    private const int ONE_BATCH = MergeGame.MaxCommandsPerBatch;

    private static string[] BacklogFiles(OnlineFixture online) => Directory.Exists(online.SaveRoot)
        ? Directory.GetFiles(online.SaveRoot, "*", SearchOption.AllDirectories)
        : Array.Empty<string>();

    /// <summary>强退：取下此刻磁盘上的文件，会话照常释放后再换回去，释放时补写的内容不算。</summary>
    private static IEnumerator Kill(OnlineFixture online)
    {
        var left = BacklogFiles(online).ToDictionary(path => path, File.ReadAllBytes);
        yield return ReturnToLogin();
        foreach (string path in BacklogFiles(online))
            File.Delete(path);
        foreach (var (path, bytes) in left)
            File.WriteAllBytes(path, bytes);
    }

    private static IEnumerator WaitForSaved() => new WaitForSecondsRealtime(1);

    private static void AssertSameState(IMergeQuery expected, IMergeQuery actual, string what)
    {
        Assert.That(actual.Cells, Is.EqualTo(expected.Cells), what);
        Assert.That(actual.States, Is.EqualTo(expected.States), what);
        Assert.That(actual.OrderDone, Is.EqualTo(expected.OrderDone), what);
        Assert.That(actual.RewardDepot, Is.EqualTo(expected.RewardDepot), what);
        Assert.That(actual.Backpack, Is.EqualTo(expected.Backpack), what);
        Assert.That((actual.Day, actual.Gold, actual.Diamond, actual.Stamina, actual.LogicalTime),
            Is.EqualTo((expected.Day, expected.Gold, expected.Diamond, expected.Stamina, expected.LogicalTime)), what);
    }

    /// <summary>断网做超过一批的操作（含交付订单、拍照和领取日奖励）后强退：登录后棋盘与强退前相同，全部按原序号同步，只结算一次。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator KilledOfflineProgressResumesAfterLogin() => Run(PlayOnline(ResumeOfflineProgress));

    private static IEnumerator ResumeOfflineProgress(OnlineFixture online)
    {
        yield return online.Login();
        byte[] opening = online.OpeningState;
        yield return MakeEmptyCells(online, 1);
        var session = online.BoardSession;
        int confirmed = online.Commits.Count;
        Assert.That(BacklogFiles(online), Is.Empty, "全部确认后没有本机文件");

        online.HoldOffline();
        // 连续操作 2 秒：合并着写，不是每步各写一次。
        var writes = new HashSet<DateTime>();
        int moves = 0;
        var end = After(2);
        while (!end() || moves < ONE_BATCH)
        {
            var (at, empty) = FirstMove(session);
            Assert.That(session.TrySubmit(MergeCommand.Drag(at, empty), out _), Is.True);
            moves++;
            yield return null;
            foreach (string path in BacklogFiles(online).Where(path => path.EndsWith(".save")))
                writes.Add(File.GetLastWriteTimeUtc(path));
        }
        Debug.Log($"[Backlog] 连续 {moves} 步写盘 {writes.Count} 次");
        Assert.That(writes.Count, Is.InRange(1, moves / 5), "连续操作不会每步各写一次");

        int day = session.State.Day;
        FastForwardTo(session, day + 1);
        Assert.That(online.Commits.Skip(confirmed).Select(commit => commit.Command.Kind),
            Is.SupersetOf(new[] { MergeCommandType.DeliverOrder, MergeCommandType.ClaimDayReward }));
        int steps = online.Commits.Count - confirmed;
        Assert.That(steps, Is.GreaterThanOrEqualTo(70));
        Assert.That(session.PendingCount, Is.EqualTo(steps));
        yield return WaitForSaved();
        string text = Encoding.UTF8.GetString(File.ReadAllBytes(BacklogFiles(online).Single()));
        foreach (string secret in new[] { online.Username, online.Password, online.LoginData.Token, online.PreviousBranch }.Where(item => item.Length > 0))
            Assert.That(text.Contains(secret) || BacklogFiles(online)[0].Contains(secret), Is.False, "本机文件不含账号名、口令、授权和分支号");
        var before = session.State;
        int batches = online.Batches.Count;

        yield return Kill(online);
        online.Net.GoOnline();
        yield return online.Relogin();
        session = online.BoardSession;
        Assert.That(session.SavedProgress is { Resumed: true } saved && saved.Steps == steps, Is.True, "接上全部步数");
        Assert.That(Feedback(), Is.EqualTo($"已接上次没同步完的 {steps} 步操作"));
        Assert.That(session.State.Day, Is.EqualTo(day + 1));
        AssertSameState(before, session.State, "棋盘与强退前相同");
        yield return WaitForSynced(online);

        var sent = online.Batches.Skip(batches).SelectMany(batch => batch.Commands).Select(command => command.Sequence).ToArray();
        Assert.That(sent.Take(steps), Is.EqualTo(Enumerable.Range(confirmed + 1, steps).Select(sequence => (long)sequence)),
            "从第一条没确认的起按原序号同步，每条只发一次");
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)),
            "服务器事件与强退前的预测逐条相同，奖励只发一次");
        yield return WaitFor(() => BacklogFiles(online).Length == 0, "同步完成后删掉本机文件", 2);
        yield return AssertSettledOnce(online, opening);
    }

    /// <summary>服务端已存下第一步、确认丢了，第二步还没发：强退后只续发第二步。之后在线正常玩时强退，进度也齐全。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator KilledAfterALostConfirmationSettlesOnce() => Run(PlayOnline(ResumeAfterLostConfirmation));

    private static IEnumerator ResumeAfterLostConfirmation(OnlineFixture online)
    {
        yield return online.Login();
        byte[] opening = online.OpeningState;
        yield return MakeEmptyCells(online, 1);
        int confirmed = online.Commits.Count;
        var (at, empty) = FirstMove(online.BoardSession);
        online.LoseConfirmations = 1;
        yield return PlayMove(online, at, empty);
        yield return PlayMove(online, empty, at);
        yield return WaitFor(() => online.LostEvents.Count == 1, "服务端已结算第一步，确认丢了", 5);
        yield return WaitForSaved();
        Assert.That(online.BoardSession.PendingCount, Is.EqualTo(2));
        int batches = online.Batches.Count;
        var before = online.BoardSession.State;

        yield return Kill(online);
        yield return online.Relogin();
        Assert.That(online.OpenedSequence, Is.EqualTo(confirmed + 1), "服务端已存下第一步");
        Assert.That(online.BoardSession.SavedProgress is { Resumed: true, Steps: 1 }, Is.True, "跳过已处理的一步，接上余下的一步");
        AssertSameState(before, online.BoardSession.State, "棋盘与强退前相同");
        yield return WaitForSynced(online);
        Assert.That(online.Batches.Skip(batches).SelectMany(batch => batch.Commands).Select(command => command.Sequence),
            Is.EqualTo(new[] { confirmed + 2L }), "只续发余下的一步");
        Assert.That(online.LostEvents[0], Is.EqualTo(online.Commits[confirmed].Events));
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.Where((_, index) => index != confirmed).SelectMany(commit => commit.Events)));

        // 在线：每步很快就确认，强退时没有要接的，也没有误报。
        for (int i = 0; i < 3; i++)
        {
            yield return PlayMove(online, at, empty);
            (at, empty) = (empty, at);
        }
        yield return WaitFor(() => online.BoardSession.PendingCount == 0, "在线确认", 5);
        before = online.BoardSession.State;
        yield return Kill(online);
        yield return online.Relogin();
        Assert.That(online.BoardSession.SavedProgress, Is.Null, "没有要接的操作");
        AssertSameState(before, online.BoardSession.State, "在线强退进度齐全");
        yield return AssertSettledOnce(online, opening);
    }

    /// <summary>写档一直失败时退出，失败期间重新登录进不去；恢复后登录，没确认的操作按原序号同步，只结算一次。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator KilledWhileSavesFailResumesAfterRecovery() => Run(PlayOnline(ResumeAfterSaveOutage));

    private static IEnumerator ResumeAfterSaveOutage(OnlineFixture online)
    {
        yield return online.Login();
        byte[] opening = online.OpeningState;
        yield return MakeEmptyCells(online, 1);
        int confirmed = online.Commits.Count;
        var (at, empty) = FirstMove(online.BoardSession);
        online.SavesDown = true;
        for (int i = 0; i < 3; i++)
        {
            yield return PlayMove(online, at, empty);
            (at, empty) = (empty, at);
        }
        yield return WaitFor(() => online.SaveFailedAt.Count > 0, "写档失败", 5);
        Assert.That(online.BoardSession.PendingCount, Is.EqualTo(3));
        var before = online.BoardSession.State;

        yield return ReturnToLogin();
        yield return online.SignIn();
        yield return WaitFor(() => TipText() == G.R(51000236), "写档仍失败，进不了棋盘", 10);
        Assert.That(BacklogFiles(online), Has.Length.EqualTo(1), "进不去时本机文件不动");

        online.SavesDown = false;
        int batches = online.Batches.Count;
        yield return online.Enter();
        yield return online.WaitForBoard();
        Assert.That(online.OpenedSequence, Is.EqualTo(confirmed), "失败期间服务器什么都没存");
        Assert.That(online.BoardSession.SavedProgress is { Resumed: true, Steps: 3 }, Is.True, "三步都接上");
        AssertSameState(before, online.BoardSession.State, "棋盘与退出前相同");
        yield return WaitForSynced(online);
        Assert.That(online.Batches.Skip(batches).SelectMany(batch => batch.Commands).Select(command => command.Sequence),
            Is.EqualTo(new[] { confirmed + 1L, confirmed + 2L, confirmed + 3L }), "按原序号各发一次");
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)));
        yield return AssertSettledOnce(online, opening);
    }

    /// <summary>重新登录后正在补发本机存下的积压，第一批已确认、第二批发出时切网：按局内重连处理，余下的接着发，只结算一次。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator KilledProgressSurvivesANetworkSwitchWhileResuming() => Run(PlayOnline(SwitchWhileResuming));

    private static IEnumerator SwitchWhileResuming(OnlineFixture online)
    {
        yield return online.Login();
        byte[] opening = online.OpeningState;
        yield return MakeEmptyCells(online, 1);
        int confirmed = online.Commits.Count, steps = ONE_BATCH + 3;
        var (at, empty) = FirstMove(online.BoardSession);
        online.HoldOffline();
        for (int i = 0; i < steps; i++)
        {
            Assert.That(online.BoardSession.TrySubmit(MergeCommand.Drag(at, empty), out _), Is.True);
            (at, empty) = (empty, at);
        }
        yield return WaitForSaved();
        yield return Kill(online);

        online.Net.GoOnline();
        int batch = online.Batches.Count, gates = online.GateLogins, recoveries = online.Recoveries, restores = online.Restores;
        online.Sending = (_, message) =>
        {
            if (message is not C2G_MergeCommandRequest || online.Batches.Count != batch + 1)
                return;
            online.Sending = null;
            online.Net.SwitchNetwork();
            online.Network = MergeNetworkKind.Mobile;
        };
        yield return online.Relogin();
        Assert.That(online.BoardSession.SavedProgress is { Resumed: true } saved && saved.Steps == steps, Is.True, "接上全部步数");
        yield return WaitFor(() => online.Recoveries == recoveries + 1, "切网后重连", 5);
        yield return WaitForSynced(online);
        Assert.That(online.GateLogins, Is.EqualTo(gates + 2), "登录一次、重连一次");
        Assert.That(online.Restores, Is.EqualTo(restores), "没有整页恢复");
        Assert.That(online.Batches[batch].Commands[0].Sequence, Is.EqualTo(confirmed + 1));
        Assert.That(online.Batches.Skip(batch + 1).Select(item => item.Commands[0].Sequence),
            Is.All.EqualTo(confirmed + 1L + ONE_BATCH), "已确认的一批不再重发，余下的从原序号续发");
        yield return WaitFor(() => BacklogFiles(online).Length == 0, "同步完成后删掉本机文件", 2);
        yield return AssertSettledOnce(online, opening);
    }

    /// <summary>
    /// 登录时本机文件一直读不出：等待提示不断，约 1 秒后按服务器进度进棋盘并提示重做，文件留着。
    /// 没有新操作就退出，下次读得出时照常接上；有了新操作，旧文件作废。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator KilledProgressStaysWhenItsFileCannotBeRead([Values] bool played) =>
        Run(PlayOnline(online => EnterWithAnUnreadableFile(online, played)));

    private static IEnumerator EnterWithAnUnreadableFile(OnlineFixture online, bool played)
    {
        yield return online.Login();
        byte[] opening = online.OpeningState;
        yield return MakeEmptyCells(online, 1);
        var (at, empty) = FirstMove(online.BoardSession);
        var server = online.BoardSession.State;
        online.HoldOffline();
        for (int i = 0; i < 3; i++)
        {
            yield return PlayMove(online, at, empty);
            (at, empty) = (empty, at);
        }
        yield return WaitForSaved();
        var before = online.BoardSession.State;
        yield return Kill(online);
        online.Net.GoOnline();
        string file = BacklogFiles(online).Single();
        byte[] saved = File.ReadAllBytes(file);

        LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("没同步完的操作读不出"));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            yield return online.SignIn();
            yield return WaitFor(() => Exists(nameof(WaitingUI)), "显示等待提示", 1);
            var late = After(5);
            while (!Exists("MergeCell0"))
            {
                Assert.That(late(), Is.False, "5 秒内进入棋盘");
                Assert.That(Exists(nameof(WaitingUI)), Is.True, "等待提示一直在");
                yield return null;
            }
            yield return online.WaitForBoard();
            Assert.That(online.BoardSession.SavedProgress is { Resumed: false, Steps: null }, Is.True, "没接上，步数读不出");
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.RestoredReplay)), "提示重做");
            AssertSameState(server, online.BoardSession.State, "进度是服务器的");
            yield return WaitForSaved();
        }
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(saved), "文件原样留着");

        if (played)
        {
            (at, empty) = FirstMove(online.BoardSession);
            yield return PlayMove(online, at, empty);
            yield return WaitForConfirmed(online);
            yield return WaitFor(() => BacklogFiles(online).Length == 0, "新操作确认后旧文件作废", 2);
            yield return ReturnToLogin();
            yield return online.Relogin();
            Assert.That(online.BoardSession.SavedProgress, Is.Null, "不再提示");
            yield break;
        }

        yield return ReturnToLogin();
        yield return online.Relogin();
        Assert.That(online.BoardSession.SavedProgress is { Resumed: true, Steps: 3 }, Is.True, "这次读得出，照常接上");
        AssertSameState(before, online.BoardSession.State, "棋盘与强退前相同");
        yield return WaitForSynced(online);
        yield return AssertSettledOnce(online, opening);
    }

    /// <summary>A 有积压时换 B 登录：B 的进度不受影响；A 输错一次口令再登录，积压仍能接上。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator KilledProgressNeverCrossesAccounts() => Run(PlayOnline(SwitchAccountsWithBacklog));

    private static IEnumerator SwitchAccountsWithBacklog(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        string first = online.Username;
        int confirmed = online.Commits.Count;
        var (at, empty) = FirstMove(online.BoardSession);
        online.HoldOffline();
        for (int i = 0; i < 3; i++)
        {
            yield return PlayMove(online, at, empty);
            (at, empty) = (empty, at);
        }
        yield return WaitForSaved();
        var before = online.BoardSession.State;
        yield return Kill(online);
        online.Net.GoOnline();

        online.UseAccount();
        yield return online.Login();
        Assert.That(online.BoardSession.SavedProgress, Is.Null, "B 没有要接的操作");
        yield return MergeNext(online.BoardSession);
        yield return WaitForSynced(online);
        yield return AssertSettledOnce(online);
        Assert.That(BacklogFiles(online), Has.Length.EqualTo(1), "A 的文件还在");
        yield return ReturnToLogin();

        online.UseAccount(first);
        LoginNetMgr.Instance.LoginAuthRequest(first, Guid.NewGuid().ToString("N")).Coroutine();
        yield return WaitFor(() => TipText() == G.R(Texts.WrongAccount), "口令输错一次", 5);
        Assert.That(BacklogFiles(online), Has.Length.EqualTo(1), "手动输入被拒时保留");
        yield return WaitFor(() => TipText() == null && !Exists(nameof(WaitingUI)), "提示消失", TipGoneSeconds);
        yield return online.Relogin();
        Assert.That(online.OpenedSequence, Is.EqualTo(confirmed));
        Assert.That(online.BoardSession.SavedProgress is { Resumed: true, Steps: 3 }, Is.True, "A 的三步仍能接上");
        AssertSameState(before, online.BoardSession.State, "A 的棋盘与强退前相同");
        yield return WaitForSynced(online);
        Assert.That(online.Sent.Keys, Is.EqualTo(new[] { confirmed + 1L, confirmed + 2L, confirmed + 3L }), "只同步 A 自己的三步");
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None));
    }

    /// <summary>签名后的满额状态、500 步积压：每次操作在主线程上为存盘多花的时间，95 分位不超过 1 毫秒。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator KilledProgressSavingCostsUnderAMillisecond() => Run(PlayOnline(MeasureSaving));

    private static IEnumerator MeasureSaving(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        FastForwardTo(session, 3, ForwardStop.AllOrders);
        var strokes = Enumerable.Range(0, ScheduleInk.MaxStrokes).Select(index =>
        {
            var stroke = new ScheduleInk.Stroke(index % 2);
            for (int point = 0; point < ScheduleInk.MaxPoints / ScheduleInk.MaxStrokes; point++)
                stroke.Points.Add(new ScheduleInk.Point(point * 7 % ScheduleInk.Width, index * 8));
            return stroke;
        }).ToArray();
        var ink = ScheduleInk.Create(strokes);
        Assert.That(ink.Copy(), Has.Length.EqualTo(ScheduleInk.MaxBytes), "满额笔迹");
        Assert.That(session.TrySubmit(MergeCommand.RecordSchedulePhoto(3, session.Rules.Schedules[3].Choices[0], ink), out var rejection), Is.True);
        Assert.That(rejection, Is.EqualTo(MergeRejection.None));
        Assert.That(session.TrySubmit(MergeCommand.ClaimDayReward(), out _), Is.True);
        yield return SkipForwardedPresentation();
        yield return WaitForSynced(online);
        yield return ReturnToLogin();
        yield return online.Relogin();

        var signed = MergeGame.Restore(session.Rules, online.OpeningState);
        Assert.That(signed.State.Photos.Last().Ink.Equals(ink), Is.True, "服务器存档带满额笔迹");
        var ledger = new MergeConfirmationLedger(allowGm: true);
        ledger.Adopt(signed, online.OpenedSequence, signed.ComputeStateDigest(online.OpenedSequence));
        var store = new MergeBacklogStore(MergeBacklogStore.PathOf(online.SaveRoot, "measure", "measure", 1));
        long time = ledger.State.LogicalTime;
        var command = MergeCommand.GmStoreReward(session.Rules.Pieces.Keys.Min());
        for (int i = 0; i < 500; i++)
            Assert.That(ledger.Submit(command, time).Accepted, Is.True);
        var costs = new List<double>();
        for (int i = 0; i < 200; i++)
        {
            // 与会话同一个入口：标记变化、取出要写的一份，再交给后台线程。
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            store.MarkChanged(ledger);
            var writing = Task.Run(store.TakeWrite(ledger));
            costs.Add((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            while (!writing.IsCompleted)
                yield return null;
            Assert.That(writing.IsFaulted, Is.False);
        }
        costs.Sort();
        double p95 = costs[(int)Math.Ceiling(costs.Count * 0.95) - 1];
        Debug.Log($"[Backlog] 主线程耗时 95 分位 {p95:0.000} 毫秒，最大 {costs[^1]:0.000} 毫秒，文件 {new FileInfo(BacklogFiles(online).Single(path => path.EndsWith(".save"))).Length} 字节");
        Assert.That(p95, Is.LessThanOrEqualTo(1));
    }
}
