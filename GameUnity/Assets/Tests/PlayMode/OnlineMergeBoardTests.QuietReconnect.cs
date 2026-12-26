using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame;
using Fantasy;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 切网与切回前台（spec #520，#524）：网络类型改变、无网恢复、后台 5 秒以上回来时立即重连，没有分歧就什么都不打断；
/// 第一轮没连上才提示一次。网络类型和系统时间由夹具给出，真实的旧连接靠中转更换端口失效。
/// 无网恢复和逐轮失败的用例受心跳断线、5 秒连接期限和 3 秒重连间隔限制，超过 20 秒。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>切网信号到积压全部确认的合格线（秒，spec #520「合格线」）。</summary>
    private static double SwitchLimit(WeakNetGrade grade, bool expired) => (grade, expired) switch
    {
        (WeakNetGrade.Good, false) => 2,
        (WeakNetGrade.Mid, false) => 3,
        (WeakNetGrade.Poor, false) => 5,
        (WeakNetGrade.Good, true) => 3,
        (WeakNetGrade.Mid, true) => 5,
        (WeakNetGrade.Poor, true) => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(grade))
    };

    /// <summary>三档弱网下切网后自动恢复、不打断、不丢不重；耗时每次都打日志，合格线只在满次数（<see cref="FullCount"/>）时判，机器忙不误报。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator NetworkSwitchRecoversQuietly(
        [Values(WeakNetGrade.Good, WeakNetGrade.Mid, WeakNetGrade.Poor)] WeakNetGrade grade, [Values] bool expired) =>
        Run(PlayOnline(online => SwitchQuietly(online, grade, expired), WeakNetProfile.Of(grade)));

    private static IEnumerator SwitchQuietly(OnlineFixture online, WeakNetGrade grade, bool expired)
    {
        yield return LoginWithAnEmptyCell(online);
        if (expired)
            online.LoginData.Token = EXPIRED_TOKEN;
        int gates = online.GateLogins;
        double signalled = 0;
        yield return KeepPlayingThrough(online, () =>
        {
            signalled = Time.realtimeSinceStartupAsDouble;
            online.Network = MergeNetworkKind.Mobile;
        }, SYNC_SECONDS);
        double seconds = online.SyncedAt - signalled;
        Debug.Log($"[NetworkSwitch] {grade} 授权{(expired ? "过期" : "有效")} {seconds:0.000} 秒");
        if (FullCount)
            Assert.That(seconds, Is.LessThanOrEqualTo(SwitchLimit(grade, expired)), "切网信号到积压全部确认");
        Assert.That(online.GateLogins, Is.EqualTo(gates + (expired ? 2 : 1)), "授权过期时重新认证后再进一次 Gate");
        yield return AssertSettledOnce(online);
    }

    /// <summary>无网时不主动断开；第 10 秒恢复，信号一到就重连，不等下一轮。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator NetworkSwitchRecoversQuietlyAfterTenSecondsWithoutNetwork() => Run(PlayOnline(RecoverFromNoNetwork));

    private static IEnumerator RecoverFromNoNetwork(OnlineFixture online)
    {
        yield return LoginWithAnEmptyCell(online);
        double lost = Time.realtimeSinceStartupAsDouble;
        online.Network = MergeNetworkKind.None;
        online.Net.GoOffline();
        yield return Quietly(online, () => Time.realtimeSinceStartupAsDouble >= lost + 2, "无网 2 秒", 3);
        Assert.That(GameClient.Instance.IsStatusEnter, Is.True, "变为无网时不主动断开");
        yield return KeepPlayingThrough(online, null, 0);
        yield return Quietly(online, () => Time.realtimeSinceStartupAsDouble >= lost + 10, "无网 10 秒", 10);
        Assert.That(GameClient.Instance.IsStatusEnter, Is.False, "心跳已发现断线");
        double signalled = Time.realtimeSinceStartupAsDouble;
        online.Net.GoOnline();
        online.Network = MergeNetworkKind.Wifi;
        yield return AssertRecoveredQuietly(online, 0, 2);
        Assert.That(online.SyncedAt - signalled, Is.LessThan(2), "信号到来后立即重连");
        yield return AssertSettledOnce(online);
    }

    /// <summary>重连途中网络又变了两次：卡住的那次连接被放弃并立即重来，它迟到的结果不留会话。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator NetworkSwitchCancelsTheStaleAttempt() => Run(PlayOnline(SwitchWhileReconnecting));

    private static IEnumerator SwitchWhileReconnecting(OnlineFixture online)
    {
        yield return LoginWithAnEmptyCell(online);
        int gates = online.GateLogins, recoveries = online.Recoveries;
        online.Net.GoOffline();
        online.Network = MergeNetworkKind.Mobile;
        yield return Quietly(online, () => !GameClient.Instance.IsStatusEnter, "切网后立即放弃旧连接", 1);
        yield return KeepPlayingThrough(online, null, 0);
        online.Network = MergeNetworkKind.None;
        yield return Quietly(online, After(0.7), "检测到无网", 2);
        double signalled = Time.realtimeSinceStartupAsDouble;
        online.Net.GoOnline();
        online.Network = MergeNetworkKind.Mobile;
        yield return AssertRecoveredQuietly(online, recoveries, 2);
        Assert.That(online.SyncedAt - signalled, Is.LessThan(2), "不等卡住的连接到期");
        // 比连接期限更久：迟到的旧连接也已处理完。
        yield return Quietly(online, After(6), "旧连接尝试到期", 7);
        Assert.That(online.GateLogins, Is.EqualTo(gates + 1), "被放弃的连接没有再去登录");
        Assert.That(online.Recoveries, Is.EqualTo(recoveries + 1));
        Assert.That(Session.All, Has.Count.EqualTo(1), "不残留旧会话");
        yield return AssertSettledOnce(online);
    }

    [UnityTest, Timeout(180_000)]
    public IEnumerator ForegroundReturnRecoversQuietly([Values(3, 5)] int seconds) =>
        Run(PlayOnline(online => ReturnToForeground(online, seconds)));

    private static IEnumerator ReturnToForeground(OnlineFixture online, int seconds)
    {
        yield return LoginWithAnEmptyCell(online);
        int gates = online.GateLogins;
        void ComeBack()
        {
            SimulatePause(true);
            online.ClockSkew += TimeSpan.FromSeconds(seconds);
            SimulatePause(false);
        }

        if (seconds < 5)
        {
            ComeBack();
            yield return Quietly(online, After(3), "回来后照常", 4);
            Assert.That(GameClient.Instance.IsStatusEnter, Is.True, "连接不变");
            Assert.That(online.GateLogins, Is.EqualTo(gates), "没有重新登录 Gate");
            yield break;
        }

        yield return KeepPlayingThrough(online, ComeBack, 2);
        Assert.That(online.GateLogins, Is.EqualTo(gates + 1));
        yield return AssertSettledOnce(online);
    }

    /// <summary>第一轮重连期间没有提示；失败后提示一次，之后各轮不再提示，状态栏改用“网络不稳”。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FirstFailedRoundShowsTheDisconnectTipOnce() => Run(PlayOnline(FailTheFirstRounds));

    private static IEnumerator FailTheFirstRounds(OnlineFixture online)
    {
        string tip = G.R(SessionFailure.CONNECTION_LOST), first = "断网续玩（待同步 0）", later = "网络不稳，正在重连（待同步 0）";
        yield return LoginWithAnEmptyCell(online);
        online.HoldOffline();
        double dropped = Time.realtimeSinceStartupAsDouble;
        while (Feedback() == first && Time.realtimeSinceStartupAsDouble < dropped + 10)
        {
            Assert.That(TipText(), Is.Null, "第一轮结束前没有提示");
            yield return null;
        }
        Assert.That(Time.realtimeSinceStartupAsDouble - dropped, Is.InRange(4.5, 6.5), "第一轮不等间隔，5 秒连不上算失败");
        yield return WaitFor(() => TipText() == tip, "第一轮失败后提示", 1);

        // 再过两轮（每轮间隔 3 秒加 5 秒期限）。
        int tips = 1;
        string shown = tip;
        var end = After(17);
        while (!end())
        {
            Assert.That(Feedback(), Is.EqualTo(later), "之后各轮的断开和恢复中");
            string now = TipText();
            if (now != null && shown == null)
                tips++;
            shown = now;
            yield return null;
        }
        Assert.That(tips, Is.EqualTo(1), "只提示一次");
        online.Net.GoOnline();
        yield return AssertRecoveredQuietly(online, 0, 10, later);
    }

    /// <summary>连接正常但确认迟迟不来：超过配置的时长才显示待同步数量，确认后消失；很快就确认的操作从头到尾不显示。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SlowConfirmationShowsThePendingCount([Values(600, 1500)] int delay) =>
        Run(PlayOnline(online => ConfirmSlowly(online, delay)));

    private static IEnumerator ConfirmSlowly(OnlineFixture online, int delay)
    {
        const string hint = "正在同步（待同步 1）";
        online.SyncHintDelay = delay;
        yield return LoginWithAnEmptyCell(online);
        var session = online.BoardSession;
        var (at, empty) = FirstMove(session);
        yield return PlayMove(online, at, empty);
        while (session.PendingCount > 0)
        {
            Assert.That(Feedback(), Does.Not.Contain("正在同步"), "很快就确认");
            yield return null;
        }
        Assert.That(online.SyncedAt - online.CommittedAt, Is.LessThan(delay / 1000.0));

        online.HoldFirstConfirmation = true;
        yield return PlayMove(online, empty, at);
        yield return WaitFor(() => Feedback() == hint, "超过时长后显示待同步数量", 3);
        Assert.That(Time.realtimeSinceStartupAsDouble - online.CommittedAt, Is.InRange(delay / 1000.0, delay / 1000.0 + 0.2));
        Assert.That(GameClient.Instance.IsStatusEnter, Is.True, "连接一直正常");
        Release(ref online.HeldConfirmation);
        yield return WaitFor(() => session.PendingCount == 0, "收到确认", 1);
        yield return null;
        Assert.That(Feedback(), Does.Not.Contain("正在同步"), "确认后消失");
        yield return AssertSettledOnce(online);
    }

    private static IEnumerator LoginWithAnEmptyCell(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        yield return WaitForIdle();
        yield return WaitFor(() => TipText() == null, "登录前后的提示消失");
    }

    /// <summary>
    /// 旧连接失效后移动一枚棋子（选中它），打开它的详情，再执行 <paramref name="signal"/>：<paramref name="seconds"/> 秒内积压全部确认，
    /// 期间和之后选中、详情都在，没有提示、恢复文字和补播。<paramref name="signal"/> 为空时只做到打开详情。
    /// </summary>
    private static IEnumerator KeepPlayingThrough(OnlineFixture online, Action signal, double seconds)
    {
        int recoveries = online.Recoveries;
        online.Net.SwitchNetwork();
        var move = FirstMove(online.BoardSession);
        yield return PlayMove(online, move.Source, move.Target);
        yield return ClickDetailButton(Find("m_btnPieceDetail"));
        yield return WaitFor(DetailOpen, "打开选中棋子的详情", 3);
        Assert.That(online.BoardSession.PendingCount, Is.EqualTo(1), "这一步还没有确认");
        if (signal == null)
            yield break;
        signal();
        yield return AssertRecoveredQuietly(online, recoveries, seconds);
    }

    private static IEnumerator AssertRecoveredQuietly(OnlineFixture online, int recoveries, double seconds, string status = null)
    {
        var session = online.BoardSession;
        int restores = online.Restores, commits = online.Commits.Count;
        bool detail = DetailOpen(), chosen = Exists("m_tfChoose");
        string title = Shown("m_textInfoTitle");
        using var log = new FeedbackLog();
        var mark = log.Mark();
        yield return Quietly(online, () => online.Recoveries > recoveries && session.Status == EMergeSessionStatus.Ready &&
                                           session.PendingCount == 0, "重连并确认全部积压", seconds, status);
        yield return Quietly(online, After(0.5), "恢复之后", 1);
        Assert.That(online.Restores, Is.EqualTo(restores), "没有整页恢复");
        Assert.That(session.NeedsReplay, Is.Not.True);
        Assert.That(online.Commits, Has.Count.EqualTo(commits));
        Assert.That(DetailOpen(), Is.EqualTo(detail), "详情还在");
        Assert.That(Exists("m_tfChoose"), Is.EqualTo(chosen), "选中框还在");
        Assert.That(Shown("m_textInfoTitle"), Is.EqualTo(title), "选中的棋子没变");
        Assert.That(log.CountSince(mark), Is.Zero, "没有补播声音和触感");
        Assert.That(FlyingIcons(), Is.Empty, "没有重播奖励飞行");
        AssertBoard(session.State);
    }

    private static bool DetailOpen() => Exists(nameof(MergePieceDetailUI)) && Exists("m_textDetailName");

    /// <summary>从现在起过了 <paramref name="seconds"/> 秒（真实时间）。</summary>
    private static Func<bool> After(double seconds)
    {
        double at = Time.realtimeSinceStartupAsDouble + seconds;
        return () => Time.realtimeSinceStartupAsDouble >= at;
    }

    /// <summary>逐帧等 <paramref name="ready"/>：期间没有提示和等待界面，状态栏只允许断网续玩或 <paramref name="status"/>，打开着的详情一直在。</summary>
    private static IEnumerator Quietly(OnlineFixture online, Func<bool> ready, string what, double seconds, string status = null)
    {
        var banned = new List<string> { G.R(Texts.Restored), G.R(Texts.RestoredReplay), "正在恢复" };
        if (status == null)
            banned.Add("网络不稳");
        bool detail = DetailOpen();
        var late = After(seconds);
        while (!ready())
        {
            Assert.That(late(), Is.False, $"{what}：{seconds} 秒内（{online.BoardSession.Status}，待同步 {online.BoardSession.PendingCount}）");
            Assert.That(TipText(), Is.Null, $"{what}：没有弹出提示");
            Assert.That(Exists(nameof(WaitingUI)), Is.False, $"{what}：没有等待界面");
            Assert.That(banned.Any(Feedback().Contains), Is.False, $"{what}：状态栏“{Feedback()}”");
            Assert.That(DetailOpen(), Is.EqualTo(detail), $"{what}：详情没有被关掉");
            yield return null;
        }
        Assert.That(TipText(), Is.Null, $"{what}：没有弹出提示");
    }
}
