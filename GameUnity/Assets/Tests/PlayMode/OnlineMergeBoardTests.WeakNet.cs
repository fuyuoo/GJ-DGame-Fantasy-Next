using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using DGame.SharedGameplay;
using Fantasy;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 弱网（spec #520，#521）：先核对中转自身的延迟、丢包、断网和切网，再经它量出三档下的单步确认、登录、切网恢复耗时，
/// 另有不加弱网的本机对照（<see cref="WeakNetGrade.Local"/>，只量单步确认和登录）。只量不判合格线；一步操作指把一枚棋子拖到空格，上一步确认后再做下一步。
/// 用例受真实网络延迟、确认期限和重连间隔限制，多数超过 20 秒；<c>[Timeout]</c> 按满次数写。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    private const string WEAK_NET_DIRECTORY = "Library/DGame.MergeBoard.WeakNet";
    private const int STEPS = 100;
    private const int ROUNDS = 5;
    /// <summary>一次确认或恢复的等待上限：改前切网、授权过期、再叠加丢包的最坏情况约 40 秒。</summary>
    private const float SYNC_SECONDS = 90;

    /// <summary>目录存在时跑满次数并把数据写进去；不存在时每项只跑 1 次，数据只打日志。</summary>
    private static bool FullCount => Directory.Exists(WEAK_NET_DIRECTORY);

    [UnityTest, Timeout(180_000)]
    public IEnumerator WeakNetRelayDelaysDropsAndRebinds() => Run(CheckRelay());

    [UnityTest, Timeout(900_000)]
    public IEnumerator WeakNetProfilesReportTheirStepTimings([Values] WeakNetGrade grade) =>
        Run(PlayOnline(online => MeasureSteps(online, grade), WeakNetProfile.Of(grade)));

    [UnityTest, Timeout(600_000)]
    public IEnumerator WeakNetProfilesReportTheirLoginTimings([Values] WeakNetGrade grade) =>
        Run(PlayOnline(online => MeasureLogins(online, grade), WeakNetProfile.Of(grade)));

    [UnityTest, Timeout(600_000)]
    public IEnumerator WeakNetProfilesReportTheirSwitchTimings(
        [Values(WeakNetGrade.Good, WeakNetGrade.Mid, WeakNetGrade.Poor)] WeakNetGrade grade) =>
        Run(PlayOnline(online => MeasureSwitches(online, grade, expired: false), WeakNetProfile.Of(grade)));

    [UnityTest, Timeout(600_000)]
    public IEnumerator WeakNetProfilesReportTheirExpiredSwitchTimings(
        [Values(WeakNetGrade.Good, WeakNetGrade.Mid, WeakNetGrade.Poor)] WeakNetGrade grade) =>
        Run(PlayOnline(online => MeasureSwitches(online, grade, expired: true), WeakNetProfile.Of(grade)));

    [UnityTest, Timeout(180_000)]
    public IEnumerator WeakNetProfilesReportTheBacklogWithoutRetry() =>
        Run(PlayOnline(MeasureBacklogWithoutRetry, WeakNetProfile.Of(WeakNetGrade.Mid)));

    private static IEnumerator CheckRelay()
    {
        foreach (WeakNetGrade grade in Enum.GetValues(typeof(WeakNetGrade)))
            yield return CheckDelay(grade);
        yield return CheckLossAndOutage();
        // 固定单程 150 ms、不丢包：切网能稳定落在“服务端已处理、确认还在路上”的时候。
        yield return PlayOnline(CheckRebind, new WeakNetProfile(150, 0, 0, 0));
    }

    /// <summary>逐个往返，避免排队影响；回包等到下一帧才读得到，容差因此加一帧。</summary>
    private static IEnumerator CheckDelay(WeakNetGrade grade)
    {
        const int count = 15;
        var profile = WeakNetProfile.Of(grade);
        using var echo = new EchoServer();
        using var relay = new WeakNetRelay(echo.Port, new WeakNetProfile(profile.OneWayMs, profile.Jitter, 0, 0), seed: 1);
        using var client = new UdpProbe(relay.Port);
        var samples = new List<double>();
        var frames = new List<double>();
        for (int i = 0; i < count; i++)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            client.Send(i);
            yield return WaitFor(() => client.Poll().Count > i, $"{grade} 第 {i + 1} 个包返回", 5);
            samples.Add((Time.realtimeSinceStartupAsDouble - start) * 1000);
            frames.Add(Time.unscaledDeltaTime * 1000);
        }
        string measured = $"[WeakNet] 往返 {grade} 设定={profile.RoundTripMs} 中位={Median(samples):0.0} 一帧={Median(frames):0.0} ms：" +
                          string.Join(" ", samples.Select(value => value.ToString("0")));
        Debug.Log(measured);
        Assert.That(Median(samples), Is.EqualTo(profile.RoundTripMs).Within(20 + Median(frames)), measured);
        Assert.That(samples.Min(), Is.GreaterThanOrEqualTo(profile.RoundTripMs * (1 - profile.Jitter) - 1), measured);
    }

    private static IEnumerator CheckLossAndOutage()
    {
        const int count = 200;
        var profile = WeakNetProfile.Of(WeakNetGrade.Poor);
        var runs = new List<int[]>();
        using var echo = new EchoServer();
        for (int run = 0; run < 2; run++)
        {
            using var relay = new WeakNetRelay(echo.Port, profile, seed: 7);
            using var client = new UdpProbe(relay.Port);
            for (int i = 0; i < count; i++)
                client.Send(i);
            yield return new WaitForSecondsRealtime(profile.RoundTripMs * 2 / 1000f);
            runs.Add(client.Poll().ToArray());
        }
        Assert.That(runs[0].Length, Is.InRange(count * 8 / 10, count - 1), "两个方向各丢约 5%");
        Assert.That(runs[1], Is.EqualTo(runs[0]), "同一种子收到的包逐个相同");

        using var outage = new WeakNetRelay(echo.Port, WeakNetProfile.Of(WeakNetGrade.Good), seed: 7);
        using var probe = new UdpProbe(outage.Port);
        outage.GoOffline();
        for (int i = 0; i < 20; i++)
            probe.Send(i);
        yield return new WaitForSecondsRealtime(0.5f);
        Assert.That(probe.Poll(), Is.Empty, "断网期间没有任何回包");
        outage.GoOnline();
        for (int i = 100; i < 120; i++)
            probe.Send(i);
        yield return new WaitForSecondsRealtime(0.5f);
        Assert.That(probe.Poll(), Is.Not.Empty, "放行后恢复收发");
        Assert.That(probe.Poll(), Is.All.GreaterThanOrEqualTo(100), "断网期间的包不会补到");
    }

    /// <summary>真实 KCP 连接：换端口后服务端不认旧连接，直到客户端自己断开都收不到回包，重连后继续同步。</summary>
    private static IEnumerator CheckRebind(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        int recoveries = online.Recoveries;
        var first = FirstMove(online.BoardSession);
        Assert.That(online.BoardSession.TrySubmit(MergeCommand.Drag(first.Source, first.Target), out _), Is.True);
        yield return new WaitForSecondsRealtime(0.22f);
        Assert.That(online.BoardSession.PendingCount, Is.EqualTo(1), "确认还在路上");
        online.Net.SwitchNetwork();
        yield return WaitFor(() => !GameClient.Instance.IsStatusEnter, "旧连接收不到回包，由心跳发现断线", 20);
        Assert.That(online.Net.Gate.RepliesToOldAddress, Is.Positive, "服务端仍在往旧地址发包");
        Assert.That(online.Net.Gate.RepliesToOldFlows, Is.Zero, "更换端口后旧连接收不到任何回包");
        yield return WaitFor(() => online.Recoveries > recoveries && online.BoardSession.Status == EMergeSessionStatus.Ready,
            "从新端口重连", SYNC_SECONDS);

        // 整段断开与恢复：断开期间连不上，放行后自动重连并补发。
        yield return WaitForSynced(online);
        yield return WaitForIdle();
        online.Net.GoOffline();
        var move = FirstMove(online.BoardSession);
        yield return Drag(move.Source, move.Target);
        yield return WaitFor(() => !GameClient.Instance.IsStatusEnter, "断网后由心跳发现断线", 20);
        Assert.That(online.BoardSession.PendingCount, Is.EqualTo(1), "断网期间的操作还没有确认");
        online.Net.GoOnline();
        yield return WaitForSynced(online);
        yield return AssertSettledOnce(online);
    }

    private static IEnumerator MeasureSteps(OnlineFixture online, WeakNetGrade grade)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        var report = new WeakNetReport("steps", grade);
        var (at, empty) = FirstMove(online.BoardSession);
        for (int i = 0; i < (FullCount ? STEPS : 1); i++)
        {
            yield return PlayMove(online, at, empty);
            yield return WaitForSynced(online, () => report.Note($"第 {i + 1} 步确认停住，点重试"));
            report.Add(online.SyncedAt - online.CommittedAt);
            (at, empty) = (empty, at);
        }
        yield return AssertSettledOnce(online);
    }

    /// <summary>从点“进入游戏”到棋盘空闲、可以提交操作；按正常速度播放，不加快动画。</summary>
    private static IEnumerator MeasureLogins(OnlineFixture online, WeakNetGrade grade)
    {
        Time.timeScale = 1;
        var report = new WeakNetReport("login", grade);
        for (int i = 0; i < (FullCount ? ROUNDS : 1); i++)
        {
            if (i > 0)
                yield return ReturnToLogin();
            yield return online.StartLogin();
            yield return WaitFor(() => Exists("MergeCell0"), "棋盘出现", SYNC_SECONDS);
            double shown = Time.realtimeSinceStartupAsDouble - online.EnterClickedAt;
            yield return WaitFor(() => GameModule.UIModule.GetWindow<MergeBoardUI>() is MergeBoardUI { Idle: true } && OnlineSession().CanSubmit,
                "棋盘可操作", SYNC_SECONDS);
            report.Note($"第 {i + 1} 次棋盘出现 {shown:0.000} 秒");
            report.Add(Time.realtimeSinceStartupAsDouble - online.EnterClickedAt);
            yield return online.EnterBoard();
        }
        yield return MakeEmptyCells(online, 1);
        var move = FirstMove(online.BoardSession);
        yield return PlayMove(online, move.Source, move.Target);
        yield return WaitForSynced(online);
        yield return AssertSettledOnce(online);
    }

    /// <summary>从更换端口起，到切网后走的那一步也得到确认。</summary>
    private static IEnumerator MeasureSwitches(OnlineFixture online, WeakNetGrade grade, bool expired)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        var report = new WeakNetReport(expired ? "switch-expired" : "switch", grade);
        var (at, empty) = FirstMove(online.BoardSession);
        for (int i = 0; i < (FullCount ? ROUNDS : 1); i++)
        {
            yield return WaitForIdle();
            // Gate 对过期和无效的授权走同一条路：验证不过就直接断开。
            if (expired)
                online.LoginData.Token = "expired-fixture-token";
            int recoveries = online.Recoveries, authentications = online.Authentications;
            double switched = Time.realtimeSinceStartupAsDouble;
            online.Net.SwitchNetwork();
            yield return PlayMove(online, at, empty);
            yield return WaitFor(() => online.Recoveries > recoveries, "切网后重新开局", SYNC_SECONDS);
            yield return WaitForSynced(online, () => report.Note($"第 {i + 1} 次恢复后确认停住，点重试"));
            Assert.That(online.Authentications > authentications || !expired, Is.True, "授权过期时重新认证过");
            report.Add(online.SyncedAt - switched);
            (at, empty) = (empty, at);
        }
        yield return AssertSettledOnce(online);
    }

    /// <summary>连接正常、只有首条确认迟迟不来：停住后再走几步、不点重试，记下积压和发送次数，最后才点重试收尾。</summary>
    private static IEnumerator MeasureBacklogWithoutRetry(OnlineFixture online)
    {
        const int moves = 5;
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        var session = online.BoardSession;
        var report = new WeakNetReport("backlog", WeakNetGrade.Mid);
        var (at, empty) = FirstMove(session);
        int before = online.Batches.Count;
        online.HoldFirstConfirmation = true;
        yield return PlayMove(online, at, empty);
        double committed = online.CommittedAt;
        yield return WaitFor(() => session.Status == EMergeSessionStatus.AwaitingCommandRetry || session.PendingCount == 0,
            "确认超时", 20);
        report.Note($"{Time.realtimeSinceStartupAsDouble - committed:0.0} 秒后 {session.Status}，积压 {session.PendingCount}，已发 {online.Batches.Count - before} 批");
        for (int i = 0; i < moves; i++)
        {
            (at, empty) = (empty, at);
            yield return PlayMove(online, at, empty);
        }
        // 比确认期限加一轮重连更久：仍没有新的发送，就不是还没轮到。
        yield return new WaitForSecondsRealtime(15);
        bool stalled = session.PendingCount == moves + 1 && online.Batches.Count == before + 1;
        report.Note($"不点重试再走 {moves} 步并等 15 秒：{session.Status}，积压 {session.PendingCount}，已发 {online.Batches.Count - before} 批，" +
                    $"连接{(GameClient.Instance.IsStatusEnter ? "正常" : "已断")}，{(stalled ? "停住" : "没有停住")}");
        report.Add(session.PendingCount);
        yield return WaitForSynced(online, () => report.Note("点重试"));
        yield return AssertSettledOnce(online);
    }

    private static IEnumerator PlayMove(OnlineFixture online, int source, int target)
    {
        yield return WaitForIdle();
        int commits = online.Commits.Count;
        yield return Drag(source, target);
        Assert.That(online.Commits, Has.Count.EqualTo(commits + 1), "棋子拖到空格，本地接受一步");
        Assert.That(online.Commits[^1].Command.Kind, Is.EqualTo(MergeCommandType.Drag));
    }

    /// <summary>等积压清空、会话就绪；确认停在“等玩家重试”时替玩家点重试，并回调 <paramref name="onRetry"/>。</summary>
    private static IEnumerator WaitForSynced(OnlineFixture online, Action onRetry = null)
    {
        var session = online.BoardSession;
        yield return WaitFor(() =>
        {
            if (session.Status == EMergeSessionStatus.AwaitingCommandRetry)
            {
                onRetry?.Invoke();
                session.Retry();
            }
            return session.Status == EMergeSessionStatus.Ready && session.PendingCount == 0;
        }, "积压全部确认", SYNC_SECONDS);
        Assert.That(session.NeedsReplay, Is.Not.True, "没有丢弃本地操作");
    }

    private static IEnumerator ReturnToLogin()
    {
        LoginNetMgr.Instance.ReturnToLogin();
        yield return WaitFor(() => Exists("m_btnOpenLogin"), "回到登录页");
    }

    /// <summary>
    /// 每条指令恰好结算一次：从开局把每条指令各结算一遍，得到的摘要、序号与重新登录后服务器读出的存档相同，也与客户端相同。
    /// 弱网下确认会丢失或重发，不能像 <see cref="OnlineFixture.AssertConfirmedAsPredicted"/> 那样逐条比较收到的事件。
    /// </summary>
    private static IEnumerator AssertSettledOnce(OnlineFixture online)
    {
        var session = online.BoardSession;
        Assert.That(online.Sent.Keys, Is.EqualTo(Enumerable.Range(1, online.Commits.Count).Select(sequence => (long)sequence)),
            "发出的序号从 1 连续，条数等于本地接受的步数");
        Assert.That(online.Sent.Values.Select(item => item.Command), Is.EqualTo(online.Commits.Select(commit => commit.Command)));
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝任何指令");
        var replay = MergeGame.Restore(session.Rules, online.OpeningState);
        foreach (var item in online.Sent)
            replay.Submit(item.Value.Command, item.Key, item.Value.Time, allowGm: true);

        yield return ReturnToLogin();
        yield return online.SignIn();
        yield return WaitFor(() => Exists("MergeCell0"), "重新登录读取服务器存档", SYNC_SECONDS);
        yield return OpenBoard(OnlineSession());
        long saved = online.OpenedSequence;
        Assert.That(saved, Is.EqualTo(online.Commits.Count), "服务器存档的确认序号等于本地步数");
        Assert.That(MergeGame.Restore(session.Rules, online.OpeningState).ComputeStateDigest(saved),
            Is.EqualTo(replay.ComputeStateDigest(saved)), "服务器存档等于每条指令各结算一次的结果");
        AssertServerMatchesPrediction(session, online.OpeningState, "服务器存档与退出前的客户端相同");
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    /// <summary>一个档位、一项指标的样本（秒；backlog 为条数）。每加一个就写一次，中途失败或断电也留下已有数据。</summary>
    private sealed class WeakNetReport
    {
        private readonly string m_name;
        private readonly List<double> m_samples = new();
        private readonly List<string> m_notes = new();
        private readonly MachineCpu m_cpu = new();

        public WeakNetReport(string metric, WeakNetGrade grade) => m_name = $"{metric}-{grade}";

        public void Note(string text)
        {
            m_notes.Add(text);
            Debug.Log($"[WeakNet] {m_name} {text}");
        }

        public void Add(double sample)
        {
            m_samples.Add(sample);
            var sorted = m_samples.OrderBy(value => value).ToArray();
            string summary = $"{m_name} n={sorted.Length} 中位={Median(sorted):0.000} " +
                             $"P95={sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1]:0.000} 最大={sorted[^1]:0.000} 整机CPU均值={m_cpu.AveragePercent():0}%";
            Debug.Log($"[WeakNet] {summary}");
            if (FullCount)
                File.WriteAllLines($"{WEAK_NET_DIRECTORY}/{m_name}.txt",
                    new[] { summary, "样本 " + string.Join(" ", m_samples.Select(value => value.ToString("0.000"))) }.Concat(m_notes));
        }
    }

    /// <summary>从创建到读取之间的整机 CPU 平均占用（含本机其他进程），用来判断量的时候机器忙不忙。只支持 Windows。</summary>
    private sealed class MachineCpu
    {
        private readonly (long Idle, long Total) m_start = Read();

        public double AveragePercent()
        {
            var now = Read();
            return 100.0 * (1 - (double)(now.Idle - m_start.Idle) / Math.Max(1, now.Total - m_start.Total));
        }

        private static (long Idle, long Total) Read()
        {
            if (!GetSystemTimes(out long idle, out long kernel, out long user))
                throw new System.ComponentModel.Win32Exception();
            // 内核时间已包含空闲时间。
            return (idle, kernel + user);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    }

    /// <summary>把收到的 UDP 包原样发回，独立线程，不受帧率影响。</summary>
    private sealed class EchoServer : IDisposable
    {
        private readonly UdpClient m_socket = new(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly Thread m_thread;
        private volatile bool m_disposed;

        public int Port => ((IPEndPoint)m_socket.Client.LocalEndPoint).Port;

        public EchoServer()
        {
            m_socket.Client.ReceiveTimeout = 100;
            m_thread = new Thread(Loop) { IsBackground = true, Name = "WeakNetEcho" };
            m_thread.Start();
        }

        private void Loop()
        {
            while (!m_disposed)
            {
                try
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    var data = m_socket.Receive(ref from);
                    m_socket.Send(data, data.Length, from);
                }
                catch (SocketException error) when (error.SocketErrorCode is SocketError.TimedOut or SocketError.WouldBlock
                                                        or SocketError.ConnectionReset)
                {
                    // 到期后回去看是否该结束；对端先关闭属正常。
                }
            }
        }

        public void Dispose()
        {
            m_disposed = true;
            m_thread.Join();
            m_socket.Dispose();
        }
    }

    /// <summary>发带编号的包，按到达顺序记下收回的编号。</summary>
    private sealed class UdpProbe : IDisposable
    {
        private readonly UdpClient m_socket = new(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly List<int> m_received = new();

        public UdpProbe(int port) => m_socket.Connect(IPAddress.Loopback, port);

        public void Send(int number) => m_socket.Send(BitConverter.GetBytes(number), sizeof(int));

        public IReadOnlyList<int> Poll()
        {
            while (m_socket.Available > 0)
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                m_received.Add(BitConverter.ToInt32(m_socket.Receive(ref from), 0));
            }
            return m_received;
        }

        public void Dispose() => m_socket.Dispose();
    }
}
