using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using static OfflineMergeBoardTests;

public sealed class OnlineMergeBoardTests
{
    [UnityTest]
    public IEnumerator PlayerCanOpenPredictAndResendTheOnlineBoard() => PlayOnline(reconnect: false);

    [UnityTest]
    public IEnumerator ReconnectResendsAnOfflineBatchAfterValidatingTheSnapshot() => PlayOnline(reconnect: true);

    [UnityTest]
    public IEnumerator CancelledConnectAndRepeatLoginLeaveNoOldSession() => PlayOnline(reconnect: false, repeatLogin: true);

    private static IEnumerator PlayOnline(bool reconnect, bool repeatLogin = false)
    {
        const string fixture = "Library/DGame.MergeBoard.OnlineFixture";
        if (!File.Exists(fixture))
            Assert.Ignore("需启动隔离的 Fantasy 和 MongoDB，再运行联机验收。");

        var ports = File.ReadAllLines(fixture);
        Assert.That(ports.Length, Is.EqualTo(2));
        int authPort = int.Parse(ports[0]);
        int gatePort = int.Parse(ports[1]);
        if (SceneManager.GetActiveScene().name != "GameStart")
            yield return SceneManager.LoadSceneAsync("GameStart");
        yield return WaitFor(() => GameObject.Find("MergeGmEntry") != null, "默认打开登录窗口");
        Assert.That(GameObject.Find("m_btnOnlineMerge"), Is.Null);

        var config = TbFuncParamConfig.Instance.Data;
        string savedAddress = config.AuthenticationAddress;
        int savedPort = config.AuthenticationPort;
        var auth = QuickAuthSaveData.Get;
        string savedToken = auth.Token;
        var login = LoginDataMgr.Instance;
        var savedServer = login.CurServerInfo;
        login.OnRoleLogout();
        login.CurServerInfo = new CSServerInfo();
        config.AuthenticationAddress = "127.0.0.1";
        config.AuthenticationPort = authPort;
        bool registered = false;
        bool authenticated = false;
        bool mismatch = false;
        bool wrongVersion = !reconnect && !repeatLogin;
        bool? cancelledConnect = null;
        bool replacementLoggedIn = false;
        Session replacement = null;
        bool savedLogging = GameClient.Instance.EnableLogMessage;
        var redacted = new HashSet<string>();
        Action releaseFirstConfirmation = null;
        int authentications = 0;
        int confirmations = 0;
        int recoveries = 0;
        string previousBranch = "";
        var batches = new List<(string Branch, (long Sequence, int Source, int Target)[] Commands)>();
        var confirmedEvents = new List<(long Tick, int Source, int Target, int Item)>();

        void OnLog(string text, string _, LogType __)
        {
            if (!text.Contains("[credentials redacted]"))
                return;
            foreach (string message in new[] { nameof(C2A_RegisterRequest), nameof(C2A_LoginRequest),
                         nameof(A2C_LoginResponse), nameof(C2G_LoginRequest) })
            {
                if (text.Contains(message))
                    redacted.Add(message);
            }
        }

        void OnSend(Session _, IMessage message)
        {
            if (message is C2G_OpenMergeRequest open)
            {
                previousBranch = open.PreviousBranch;
                if (wrongVersion)
                    open.PlayVersion = "merge-fixture-version";
            }
            if (message is C2G_MergeCommandRequest command)
                batches.Add((command.Branch, command.Commands.Select(item => (item.Sequence, item.Drag.Source, item.Drag.Target)).ToArray()));
        }

        void OnReceive(Session session, IMessage message)
        {
            if (message is A2C_RegisterResponse register)
                registered = register.ErrorCode == 0;
            if (message is A2C_LoginResponse loginResponse)
            {
                authenticated = loginResponse.ErrorCode == 0;
                if (authenticated)
                    authentications++;
                foreach (var server in loginResponse.ServerInfoList)
                {
                    server.Address = "127.0.0.1";
                    server.Port = gatePort;
                }
            }
            if (message is G2C_OpenMergeResponse opened)
            {
                mismatch = opened.Status == MergePlayStatus.VersionMismatch && opened.Snapshot == null;
                if (reconnect && opened.Status == MergePlayStatus.Success && !string.IsNullOrEmpty(previousBranch) &&
                    ++recoveries == 1)
                    opened.Snapshot.Digest = "bad-digest";
            }
            if (message is G2C_MergeCommandResponse { Status: MergePlayStatus.Success } confirmation)
            {
                foreach (var item in confirmation.Events)
                    confirmedEvents.Add((item.LogicalTick, item.Source, item.Target, item.Item));
                if (!reconnect && ++confirmations == 1)
                    DelayResponse(session, release => releaseFirstConfirmation = release);
            }
        }

        MessageLogger.OnSendMessage += OnSend;
        MessageLogger.OnReceiveMessage += OnReceive;
        Application.logMessageReceived += OnLog;
        try
        {
            GameClient.Instance.EnableLogMessage = repeatLogin;
            if (repeatLogin)
            {
                ConnectAndObserve().Coroutine();
                Assert.That(cancelledConnect, Is.Null, "等待中的连接尚未返回");
                GameClient.Instance.Disconnect();
                yield return WaitFor(() => cancelledConnect.HasValue, "已处理迟到的连接结果");
                Assert.That(cancelledConnect, Is.False);
                Assert.That(GameClient.Instance.Status, Is.EqualTo(GameClientStatus.StatusClose));
            }

            string username = $"merge_{Guid.NewGuid():N}".Substring(0, 24);
            string password = Guid.NewGuid().ToString("N");
            LoginNetMgr.Instance.RegisterRequest(username, password).Coroutine();
            yield return WaitFor(() => registered, "Authentication 已注册隔离账号");
            LoginNetMgr.Instance.LoginAuthRequest(username, password).Coroutine();
            yield return WaitFor(() => authenticated && login.CurServerInfo.ServerID > 0, "已认证并选择 Gate");
            LoginNetMgr.Instance.LoginGateRequest().Coroutine();

            if (wrongVersion)
            {
                yield return WaitFor(() => mismatch && !GameClient.Instance.IsStatusEnter, "版本不匹配时退出 Gate");
                Assert.That(GameObject.Find("m_btnOnlineMerge"), Is.Null);
                Assert.That(GameObject.Find("MergeGmEntry"), Is.Not.Null);
                wrongVersion = false;
                LoginNetMgr.Instance.LoginGateRequest().Coroutine();
            }

            yield return WaitFor(() => GameObject.Find("m_btnOnlineMerge") != null, "同步快照后进入主页");
            Assert.That(ConfirmedSequence(), Is.Zero);
            yield return Click(Find("m_btnOnlineMerge"));
            yield return WaitFor(() => GameObject.Find("MergeCell0") != null, "读取权威初始棋盘");
            var initial = InitialBoard();
            var pairs = MergeablePairs(initial);
            var (first, second) = (pairs[0], pairs[1]);
            var merged = After(initial, first, second);
            long firstTick = TbMergeBoardConfig.DataList[0].FirstLogicalTick;
            var firstEvent = (firstTick, first.Source, first.Target, first.Result);
            var secondEvent = (firstTick + 1, second.Source, second.Target, second.Result);
            AssertBoard(initial);

            if (repeatLogin)
            {
                Assert.That(redacted, Is.EquivalentTo(new[] { nameof(C2A_RegisterRequest), nameof(C2A_LoginRequest),
                    nameof(A2C_LoginResponse), nameof(C2G_LoginRequest) }));
                yield return Drag(first.Source, first.Target);
                yield return WaitFor(() => releaseFirstConfirmation != null, "旧会话还有一条待确认指令");
                var oldSession = OnlineSession();
                var hasPending = oldSession.GetType().GetProperty("HasPending");
                Assert.That(hasPending.GetValue(oldSession), Is.True);
                LogAssert.Expect(LogType.Error, new Regex("账号在别处登录"));
                LoginFromAnotherSession(auth.Token, login.CurServerInfo.ServerID).Coroutine();
                yield return WaitFor(() => replacementLoggedIn && GameObject.Find("MergeGmEntry") != null,
                    "另一会话登录后，旧会话返回登录页");
                Assert.That(GameClient.Instance.Status, Is.EqualTo(GameClientStatus.StatusClose));
                Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
                Assert.That(auth.Token, Is.Null);
                Assert.That(login.CurServerInfo.ServerID, Is.Zero);
                Assert.That(hasPending.GetValue(oldSession), Is.False);
                yield break;
            }

            if (reconnect)
            {
                auth.Token = "expired-fixture-token";
                GameClient.Instance.Disconnect();
                Assert.That(Feedback(), Does.Contain("断网续玩"));
                yield return Drag(first.Source, first.Target);
                yield return Drag(second.Source, second.Target);
                AssertBoard(merged);
                Assert.That(Feedback(), Does.Contain("待同步 2"));
                Assert.That(batches, Is.Empty);
                yield return WaitFor(() => recoveries == 1 && Feedback().Contains("恢复服务器进度失败"),
                    "拒绝摘要损坏的快照");
                AssertBoard(merged);
                Assert.That(batches, Is.Empty);
                yield return WaitFor(() => ConfirmedSequence() == 2, "自动重连并批量补发两条指令");
                Assert.That(recoveries, Is.EqualTo(2));
                Assert.That(authentications, Is.EqualTo(2), "过期凭证触发静默重新认证");
                Assert.That(batches, Has.Count.EqualTo(1));
                Assert.That(batches[0].Branch, Is.Not.EqualTo(previousBranch));
                Assert.That(batches[0].Commands, Is.EqualTo(new[]
                    { (1L, first.Source, first.Target), (2L, second.Source, second.Target) }));
                Assert.That(confirmedEvents, Is.EqualTo(new[] { firstEvent, secondEvent }));
            }
            else
            {
                yield return Drag(first.Source, first.Source);
                Assert.That(batches, Is.Empty, "本地拒绝之外无待同步指令");
                yield return Drag(first.Source, first.Target);
                yield return WaitFor(() => releaseFirstConfirmation != null, "暂扣首条服务器确认");
                yield return Drag(second.Source, second.Target);
                AssertBoard(merged);
                Assert.That(ConfirmedSequence(), Is.Zero);
                yield return WaitFor(() => Feedback().Contains("操作尚未确认"), "确认超时后可以重试");
                yield return Click(Find("RetryMergeSync"));
                yield return WaitFor(() => ConfirmedSequence() == 2, "原序号重试成功");
                Assert.That(batches[1].Branch, Is.EqualTo(batches[0].Branch));
                Assert.That(batches[0].Commands, Is.EqualTo(new[] { (1L, first.Source, first.Target) }));
                Assert.That(batches[1].Commands, Is.EqualTo(new[]
                    { (1L, first.Source, first.Target), (2L, second.Source, second.Target) }));
                Assert.That(confirmedEvents, Is.EqualTo(new[] { firstEvent, firstEvent, secondEvent }));
            }
            AssertBoard(merged);
            Assert.That(ReadSessionGame("m_confirmed").Board.Cells, Is.EqualTo(merged));
            Assert.That(Feedback(), Does.Not.Contain("待确认"));
        }
        finally
        {
            Release(ref releaseFirstConfirmation);
            MessageLogger.OnSendMessage -= OnSend;
            MessageLogger.OnReceiveMessage -= OnReceive;
            Application.logMessageReceived -= OnLog;
            GameClient.Instance.EnableLogMessage = savedLogging;
            replacement?.Dispose();
            config.AuthenticationAddress = savedAddress;
            config.AuthenticationPort = savedPort;
            auth.Token = savedToken;
            login.OnRoleLogout();
            login.CurServerInfo = savedServer;
            typeof(GameModule).GetMethod("ResetOnlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            if (GameClient.IsValid)
                GameClient.Instance.Disconnect();
            GameModule.UIModule.CloseWindow<MergeBoardUI>();
            GameModule.UIModule.CloseWindow<GameMainUI>();
            GameModule.UIModule.CloseWindow<MainLoginUI>();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }

        async FTask ConnectAndObserve()
        {
            cancelledConnect = await GameClient.Instance.ConnectAsync("127.0.0.1", authPort, showProgress: false);
        }

        async FTask LoginFromAnotherSession(string token, int serverId)
        {
            replacement = await Session.Connect($"127.0.0.1:{gatePort}", NetworkProtocolType.KCP);
            var request = C2G_LoginRequest.Create();
            request.Token = token;
            request.ServerID = serverId;
            using var response = await replacement.Call(request);
            replacementLoggedIn = response is G2C_LoginResponse { ErrorCode: 0 };
        }
    }

    private static void DelayResponse(Session session, Action<Action> hold)
    {
        var callback = session.Callback.Single();
        var delayed = FTask<IResponse>.Create();
        session.Callback[callback.Key] = delayed;
        HoldResponse().Coroutine();

        async FTask HoldResponse()
        {
            var response = await delayed;
            hold(() => callback.Value.SetResult(response));
        }
    }

    private static void Release(ref Action pending)
    {
        var release = pending;
        pending = null;
        release?.Invoke();
    }

    private static string Feedback() => Find("MergeFeedback").GetComponent<Text>().text;

    private static object OnlineSession() => typeof(GameModule)
        .GetProperty("OnlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

    private static object ReadSessionField(string name)
    {
        var session = OnlineSession();
        return session.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
    }

    private static long ConfirmedSequence() => (long)ReadSessionField("m_confirmedSequence");

    private static MergeGame ReadSessionGame(string name) => (MergeGame)ReadSessionField(name);

    private static IEnumerator WaitFor(Func<bool> ready, string expected)
    {
        var deadline = Time.realtimeSinceStartup + 15;
        while (!ready() && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(ready(), Is.True, expected);
    }
}
