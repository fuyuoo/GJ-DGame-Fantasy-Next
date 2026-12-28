using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Fantasy;
using Fantasy.Tasks;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 登录的每一步（spec #520「登录」，#525）：授权过期自动重新认证一次，认证结果丢失自动重来一次，等待提示贯穿全程，超时有说明。
/// 等待和超时的用例按真实的 4 秒暂扣、8 秒期限走，超过 20 秒。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    private const string EXPIRED_TOKEN = "expired-fixture-token";
    private static string EnterFailed => G.R(SessionFailure.TextOf(ESessionFailure.EnterFailed));

    [UnityTest, Timeout(180_000)]
    public IEnumerator ExpiredLoginEntersWithOneTap() => Run(PlayOnline(EnterWithExpiredToken));

    private static IEnumerator EnterWithExpiredToken(OnlineFixture online)
    {
        yield return Authenticate(online);
        // Gate 对过期和无效的授权走同一条路：验证不过就直接断开。
        online.LoginData.Token = EXPIRED_TOKEN;
        yield return online.Enter();
        var late = After(10);
        while (!Exists("MergeCell0"))
        {
            Assert.That(late(), Is.False, "点一次就进入棋盘");
            Assert.That(TipText(), Is.Null, "没有失败提示");
            yield return null;
        }
        yield return online.EnterBoard();
        Assert.That(online.Authentications, Is.EqualTo(2), "自动重新认证一次");
        Assert.That(online.GateLogins, Is.EqualTo(2));
        Assert.That(Session.All, Has.Count.EqualTo(1), "不残留旧会话");
    }

    /// <summary>重新认证后仍被 Gate 拒绝：只提示一次并停下，之后可以再点。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator ExpiredLoginRefusedAgainStopsAfterOneTip() => Run(PlayOnline(RefuseTwice));

    private static IEnumerator RefuseTwice(OnlineFixture online)
    {
        yield return Authenticate(online);
        online.Sending = (_, message) =>
        {
            if (message is C2G_LoginRequest login)
                login.Token = EXPIRED_TOKEN;
        };
        yield return online.Enter();
        yield return ExpectOneTip(EnterFailed, 0, 10);
        Assert.That(online.GateLogins, Is.EqualTo(2), "重新认证后只再试一次");
        Assert.That(online.Authentications, Is.EqualTo(2));

        online.Sending = null;
        yield return online.Enter();
        yield return online.EnterBoard();
    }

    /// <summary>重新认证时账号被明确拒绝：回登录页、清掉授权，之后可以重新登录。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator ExpiredLoginOfARejectedAccountReturnsToTheForm() => Run(PlayOnline(RejectOnRefresh));

    private static IEnumerator RejectOnRefresh(OnlineFixture online)
    {
        yield return Authenticate(online);
        var server = online.LoginData.CurServerInfo;
        string backlog = LoginNetMgr.Instance.BacklogPath;
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(backlog));
        System.IO.File.WriteAllText(backlog, "上次没同步完的操作");
        online.Revoked = true;
        yield return online.Enter();
        yield return ExpectOneTip(G.R(Texts.WrongAccount), 0, 10);
        Assert.That(Exists("m_btnOpenLogin"), Is.True, "回到登录页");
        Assert.That(Exists("m_btnStartGame"), Is.False);
        Assert.That(online.LoginData.Token, Is.Null, "清掉授权");
        Assert.That(BacklogFiles(online), Is.Empty, "删掉这个账号的本机文件");
        Assert.That(online.GateLogins, Is.EqualTo(1), "账号被拒后不再进 Gate");
        Assert.That(online.AuthRequests, Is.EqualTo(3), "注册、登录、重新认证各一次");

        // 口令也清掉了：即使还拿着过期授权去进 Gate，也没有口令可以重新认证。
        (online.LoginData.Token, online.LoginData.CurServerInfo) = (EXPIRED_TOKEN, server);
        GateEntry? entry = null;
        EnterGate().Coroutine();
        yield return WaitFor(() => entry.HasValue, "Gate 拒绝过期授权", 10);
        Assert.That(entry, Is.EqualTo(GateEntry.Failed));
        Assert.That(online.AuthRequests, Is.EqualTo(3), "没有用旧口令重新认证");

        online.Revoked = false;
        yield return online.SignIn();
        yield return online.EnterBoard();

        async FTask EnterGate() => entry = await LoginNetMgr.Instance.AuthenticateGateAsync(abandoned: () => false);
    }

    /// <summary>首次开局等回包时被另一台设备顶号：只提示顶号，不再提示开局失败。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LoginReplacedWhileOpeningTellsOnlyThat() => Run(PlayOnline(ReplaceWhileOpening));

    private static IEnumerator ReplaceWhileOpening(OnlineFixture online)
    {
        yield return Authenticate(online);
        online.HoldOpening = true;
        yield return online.Enter();
        yield return WaitFor(() => online.HeldOpening != null, "首次开局等回包");
        // 迟到的失败不论什么原因都算。
        var failures = ((ESessionFailure[])Enum.GetValues(typeof(ESessionFailure))).Select(failure => G.R(SessionFailure.TextOf(failure))).ToArray();
        int failureTips = 0;
        void Count(string text, string _, LogType __) => failureTips += failures.Any(text.Contains) ? 1 : 0;
        Application.logMessageReceived += Count;
        try
        {
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(G.R(51000234)));
            online.LoginFromAnotherSession(online.LoginData.Token, online.LoginData.CurServerInfo.ServerID).Coroutine();
            yield return WaitFor(() => TipText() == G.R(51000234), "提示顶号", 5);
            Release(ref online.HeldOpening);
            yield return WaitFor(() => TipText() == null && Exists("m_btnOpenLogin"), "提示消失，停在登录页", TipGoneSeconds);
            Assert.That(failureTips, Is.Zero, "没有再提示开局失败");
        }
        finally
        {
            Application.logMessageReceived -= Count;
        }
    }

    /// <summary>
    /// 认证结果丢失（#521 基线里“差”档卡住的那次）：服务端答复后 2 秒就断开，补发没赶上，客户端只收到断开。
    /// 丢一次时自动重新认证，玩家没有感觉；连丢两次时提示一次，之后可以重新登录。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LoginRecoversFromALostAuthenticationReply([Values(1, 2)] int lost) =>
        Run(PlayOnline(online => LoseAuthenticationReply(online, lost)));

    private static IEnumerator LoseAuthenticationReply(OnlineFixture online, int lost)
    {
        yield return Register(online);
        int left = lost, requests = online.AuthRequests;
        online.Sending = (_, message) =>
        {
            if (message is C2A_LoginRequest && left-- > 0)
                online.Net.Auth.LoseReplies();
        };
        online.StartAuthentication();
        if (lost == 1)
        {
            var late = After(8);
            while (!online.Authenticated)
            {
                Assert.That(late(), Is.False, "8 秒内自动重新认证成功");
                Assert.That(TipText(), Is.Null, "没有提示");
                yield return null;
            }
        }
        else
        {
            yield return ExpectOneTip(EnterFailed, 0, 8);
            Assert.That(online.Authenticated, Is.False);
        }
        Assert.That(online.AuthRequests, Is.EqualTo(requests + 2), "只自动重来一次");
        yield return online.SignIn();
        yield return online.EnterBoard();
    }

    /// <summary>依次扣住认证、Gate 登录和开局的回包：等待提示一直在，棋盘打开后消失。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LoginWaitingStaysUntilTheBoardOpens() => Run(PlayOnline(HoldEveryStep));

    private static IEnumerator HoldEveryStep(OnlineFixture online)
    {
        yield return Register(online);
        Func<bool> release = null;
        online.Sending = (_, message) =>
        {
            if (message is C2A_LoginRequest or C2G_LoginRequest)
            {
                (message is C2A_LoginRequest ? online.Net.Auth : online.Net.Gate).HoldReplies = true;
                release = After(4);
            }
        };
        online.StartAuthentication();
        yield return StayWaiting(() => online.Authenticated, "认证");
        yield return WaitFor(() => !Exists(nameof(WaitingUI)), "认证完成后消失", 1);

        // 开局扣 7 秒：点“进入游戏”起合计超过 10 秒，等待提示不能自己关掉。
        online.HoldOpening = true;
        yield return online.Enter();
        yield return StayWaiting(() => online.HeldOpening != null, "Gate 登录");
        release = After(7);
        yield return StayWaiting(() => release(), "开局");
        Release(ref online.HeldOpening);
        yield return StayWaiting(() => Exists("MergeCell0"), "打开棋盘");
        Assert.That(Time.realtimeSinceStartupAsDouble - online.EnterClickedAt, Is.GreaterThan(10));
        yield return WaitFor(() => !Exists(nameof(WaitingUI)), "棋盘打开后消失", 1);
        yield return online.EnterBoard();

        IEnumerator StayWaiting(Func<bool> done, string what)
        {
            yield return WaitFor(() => Exists(nameof(WaitingUI)), $"{what}：显示等待提示", 1);
            var late = After(10);
            while (!done())
            {
                Assert.That(late(), Is.False, $"{what}：10 秒内完成");
                Assert.That(Exists(nameof(WaitingUI)), Is.True, $"{what}：等待提示一直在");
                if (release?.Invoke() == true)
                    online.Net.Auth.HoldReplies = online.Net.Gate.HoldReplies = false;
                yield return null;
            }
        }
    }

    /// <summary>认证、Gate 登录满 8 秒没有回包：各提示一次，之后可以重新登录。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LoginTimeoutTellsThePlayer([Values] bool gate) => Run(PlayOnline(online => TimeOut(online, gate)));

    private static IEnumerator TimeOut(OnlineFixture online, bool gate)
    {
        yield return gate ? Authenticate(online) : Register(online);
        online.Sending = (session, message) =>
        {
            if (message is C2A_LoginRequest)
                online.Net.Auth.HoldReplies = true;
            else if (message is C2G_LoginRequest)
                DelayResponse(session, _ => { });
        };
        if (gate)
            yield return online.Enter();
        else
            online.StartAuthentication();
        yield return ExpectOneTip(G.R(Texts.LoginTimeout), 7.5, 9.5);

        online.Sending = null;
        online.Net.Auth.HoldReplies = false;
        yield return gate ? online.Enter() : online.SignIn();
        yield return online.EnterBoard();
    }

    /// <summary>点“进入游戏”时在哪一步断网。</summary>
    public enum LoginOutage
    {
        BeforeEntering,
        WaitingForGate,
        WaitingForOpening
    }

    /// <summary>从点“进入游戏”起看多久（秒）：提示之后再留 8 秒以上，看有没有第二条。</summary>
    private const double OUTAGE_WATCH_SECONDS = 18;

    /// <summary>
    /// 真实断网（两个方向全部丢弃）：9.5 秒内提示登录超时、只提示一次，恢复网络后点一次就进入（#669、#671）。
    /// 先把量到的数字打进 <c>[LoginOutage]</c> 日志，再判断。看满固定时长，单条超过 20 秒。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LoginOutageTellsThePlayerOnce([Values] LoginOutage outage) =>
        Run(PlayOnline(online => LoseNetworkWhileEntering(online, outage)));

    private static IEnumerator LoseNetworkWhileEntering(OnlineFixture online, LoginOutage outage)
    {
        yield return Authenticate(online);
        double offlineAt = 0;
        if (outage == LoginOutage.BeforeEntering)
            GoOffline();
        else
            online.Sending = (_, message) =>
            {
                if (outage == LoginOutage.WaitingForGate ? message is C2G_LoginRequest : message is C2G_OpenMergeRequest)
                    GoOffline();
            };
        yield return online.Enter();

        double clicked = online.EnterClickedAt;
        var tips = new List<(string Text, double At)>();
        string showing = null;
        while (Time.realtimeSinceStartupAsDouble - clicked < OUTAGE_WATCH_SECONDS)
        {
            string text = TipText();
            if (text != null && text != showing)
                tips.Add((text, Time.realtimeSinceStartupAsDouble - clicked));
            showing = text;
            yield return null;
        }
        bool waiting = Exists(nameof(WaitingUI));
        string measured = $"[LoginOutage] {outage} 断网={(offlineAt > 0 ? $"{offlineAt - clicked:0.000}" : "没有发生")} 秒 提示 {tips.Count} 次：" +
                          string.Join("；", tips.Select(tip => $"{tip.At:0.000} 秒“{tip.Text}”")) + $" 等待界面还在={waiting}";
        Debug.Log(measured);

        online.Sending = null;
        online.Net.GoOnline();
        Assert.That(offlineAt, Is.Positive, measured);
        Assert.That(tips, Has.Count.EqualTo(1), measured);
        Assert.That(waiting, Is.False, measured);
        Assert.That(tips[0].Text, Is.EqualTo(G.R(Texts.LoginTimeout)), measured);
        Assert.That(tips[0].At, Is.LessThan(9.5), measured);
        yield return online.Enter();
        yield return online.EnterBoard();

        void GoOffline()
        {
            online.Net.GoOffline();
            offlineAt = Time.realtimeSinceStartupAsDouble;
        }
    }

    /// <summary>
    /// 打开棋盘时服务器读不到进度、快照对不上、授权失效：登录页各提示一次对应原因，不打开棋盘；恢复后点一次就进入（#668）。
    /// 授权失效只来自这次开局回包，手里的授权 Gate 仍认，所以再点一次不用重新认证。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LoginOpeningFailureNamesTheReasonOnce(
        [Values(ESessionFailure.ProgressUnavailable, ESessionFailure.ProgressMismatch, ESessionFailure.LoginExpired)] ESessionFailure failure) =>
        Run(PlayOnline(online => FailOpening(online, failure)));

    private static IEnumerator FailOpening(OnlineFixture online, ESessionFailure failure)
    {
        yield return Authenticate(online);
        online.TamperOpening = response =>
        {
            if (failure == ESessionFailure.ProgressMismatch)
                response.Snapshot.Digest = "bad-digest";
            else
                response.Status = failure == ESessionFailure.LoginExpired ? MergePlayStatus.NotAuthenticated : MergePlayStatus.SaveUnavailable;
        };
        yield return online.Enter();
        yield return ExpectOneTip(G.R(SessionFailure.TextOf(failure)), 0, 10);
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null, "不打开棋盘");
        Assert.That(Exists("m_btnStartGame"), Is.True, "留在进入游戏页");

        online.TamperOpening = null;
        yield return online.Enter();
        yield return online.EnterBoard();
        Assert.That(online.Authentications, Is.EqualTo(1), "没有重新认证");
    }

    /// <summary>打开棋盘等回包时服务器主动断开（重启、维护）：断开 1 秒内提示进入服务器失败，不说登录超时；恢复后点一次就进入（#752）。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LoginServerCloseWhileOpeningNamesTheReasonOnce() => Run(PlayOnline(CloseWhileOpening));

    private static IEnumerator CloseWhileOpening(OnlineFixture online)
    {
        yield return Authenticate(online);
        online.Sending = (_, message) =>
        {
            if (message is C2G_OpenMergeRequest)
                online.Net.Gate.HoldReplies = true;
        };
        yield return online.Enter();
        yield return WaitFor(() => online.Openings == 1, "首次开局已发出");
        online.Net.Gate.DropClients();
        yield return ExpectOneTip(EnterFailed, 0, 1);
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null, "不打开棋盘");
        Assert.That(online.GateLogins, Is.EqualTo(1), "没有自己重进 Gate");

        online.Sending = null;
        online.Net.Gate.HoldReplies = false;
        yield return online.Enter();
        yield return online.EnterBoard();
        Assert.That(online.Authentications, Is.EqualTo(1), "没有重新认证");
    }

    /// <summary>解析服务器地址要 2 秒：期间画面不停。解析过的地址在 Gate 和重连时直接用，连不上才重新解析。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SlowNameLookupKeepsFramesRunning() => Run(PlayOnline(LookUpSlowly));

    private static IEnumerator LookUpSlowly(OnlineFixture online)
    {
        yield return Register(online);
        int lookups = 0;
        online.UseHostName($"{Guid.NewGuid():N}.test", () =>
        {
            Thread.Sleep(2000);
            Interlocked.Increment(ref lookups);
            return new[] { IPAddress.IPv6Loopback, IPAddress.Loopback };
        });
        online.StartAuthentication();
        double start = Time.realtimeSinceStartupAsDouble, last = start, longest = 0;
        while (Volatile.Read(ref lookups) == 0)
        {
            yield return null;
            double now = Time.realtimeSinceStartupAsDouble;
            longest = Math.Max(longest, now - last);
            last = now;
        }
        Debug.Log($"[NameLookup] 解析 {last - start:0.000} 秒，最长一帧 {longest * 1000:0} ms");
        Assert.That(last - start, Is.GreaterThan(1.9));
        Assert.That(longest, Is.LessThanOrEqualTo(0.2), "解析期间每帧间隔（秒）");
        yield return WaitFor(() => online.Authenticated, "解析后认证成功");
        yield return online.Enter();
        yield return online.EnterBoard();

        int recoveries = online.Recoveries;
        GameClient.Instance.Disconnect();
        yield return WaitFor(() => online.Recoveries > recoveries, "重连");
        Assert.That(lookups, Is.EqualTo(1), "Gate 和重连都用解析过的地址");

        online.HoldOffline();
        yield return WaitFor(() => online.BoardSession.Status == EMergeSessionStatus.RecoveryFailed, "第一轮连不上", 8);
        Assert.That(lookups, Is.EqualTo(1), "先用解析过的地址");
        recoveries = online.Recoveries;
        online.Net.GoOnline();
        yield return WaitFor(() => online.Recoveries > recoveries, "重新解析后重连");
        Assert.That(lookups, Is.EqualTo(2), "连不上才重新解析");
    }

    /// <summary>解析失败按连接失败提示；下次登录重新解析。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator SlowNameLookupFailureTellsThePlayer() => Run(PlayOnline(FailLookup));

    private static IEnumerator FailLookup(OnlineFixture online)
    {
        yield return Register(online);
        bool fail = true;
        online.UseHostName($"{Guid.NewGuid():N}.test", () => Volatile.Read(ref fail)
            ? throw new SocketException((int)SocketError.HostNotFound)
            : new[] { IPAddress.Loopback });
        online.StartAuthentication();
        yield return ExpectOneTip(EnterFailed, 0, 2);
        Assert.That(GameClient.Instance.ConnectFailure, Is.EqualTo(ESessionFailure.EnterFailed));
        Volatile.Write(ref fail, false);
        yield return online.SignIn();
        Assert.That(GameClient.Instance.ConnectFailure, Is.EqualTo(ESessionFailure.None), "不留上一次的原因");
        yield return online.EnterBoard();
    }

    /// <summary>注册隔离账号，等注册的提示和等待都消失。</summary>
    private static IEnumerator Register(OnlineFixture online)
    {
        yield return online.Register();
        yield return WaitFor(() => TipText() == G.R(1014), "注册成功", 5);
        yield return WaitFor(() => TipText() == null && !Exists(nameof(WaitingUI)), "注册提示消失", TipGoneSeconds);
    }

    /// <summary>注册并认证，停在“进入游戏”页，之前的提示和等待都已消失。</summary>
    private static IEnumerator Authenticate(OnlineFixture online)
    {
        yield return Register(online);
        online.StartAuthentication();
        yield return WaitFor(() => online.Authenticated && Exists("m_btnStartGame") && TipText() == null && !Exists(nameof(WaitingUI)),
            "停在进入游戏页");
    }

    /// <summary>第 <paramref name="from"/> 到 <paramref name="to"/> 秒之间提示 <paramref name="text"/>，等待界面随之消失，之后 3 秒不再有提示。</summary>
    private static IEnumerator ExpectOneTip(string text, double from, double to)
    {
        double start = Time.realtimeSinceStartupAsDouble;
        yield return WaitFor(() => TipText() != null, $"提示“{text}”", (float)to);
        Assert.That(TipText(), Is.EqualTo(text));
        Assert.That(Time.realtimeSinceStartupAsDouble - start, Is.InRange(from, to), "提示的时刻（秒）");
        yield return WaitFor(() => !Exists(nameof(WaitingUI)), "等待提示随之消失", 1);
        yield return WaitForTipGone();
        var end = After(3);
        while (!end())
        {
            Assert.That(TipText(), Is.Null, "只提示一次");
            Assert.That(Exists(nameof(WaitingUI)), Is.False);
            yield return null;
        }
    }
}
