using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using static OfflineMergeBoardTests;

public sealed class OnlineMergeBoardTests
{
    [UnityTest]
    public IEnumerator PlayerCanOpenPredictResendAndRecoverTheOnlineBoard() => PlayOnline(reconnect: false);

    [UnityTest]
    public IEnumerator ReconnectingAfterTwoMissingConfirmationsSendsTheRemainingPrediction() => PlayOnline(reconnect: true);

    private static IEnumerator PlayOnline(bool reconnect)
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
        yield return WaitFor(() => GameObject.Find("OnlineLoginEntry") != null, "选择游戏模式");
        var mouse = InputSystem.AddDevice<Mouse>();
        var config = TbFuncParamConfig.Instance.Data;
        string savedAddress = config.AuthenticationAddress;
        int savedPort = config.AuthenticationPort;
        config.AuthenticationAddress = "127.0.0.1";
        config.AuthenticationPort = authPort;
        bool registered = false;
        bool authenticated = false;
        bool mismatch = false;
        bool wrongVersion = true;
        string sentVersion = null;
        Action releaseFirstConfirmation = null;
        var reconnectConfirmations = new List<Action>();
        Action releaseLostConfirmation = null;
        Action releaseLostSnapshot = null;
        Action releaseDivergentConfirmation = null;
        Action releaseFirstRecoveryLogin = null;
        Action releaseRetryRecoveryLogin = null;
        int recoveryLogins = 0;
        int sequenceTwoConfirmations = 0;
        var commands = new List<(string Branch, long Sequence, int Source, int Target)>();
        var openRequests = new List<string>();
        var recoveryBranches = new List<string>();
        var confirmationEvents = new List<string>();
        var recoveredCells = Array.Empty<int>();
        int recoveredSeed = 0;
        long recoveredSequence = -1;
        string recoveredDigest = null;
        const string version = "merge-r1-c1-p1";

        void OnSend(Session _, IMessage message)
        {
            if (message is C2G_OpenMergeRequest request)
            {
                sentVersion = request.PlayVersion;
                openRequests.Add(request.PreviousBranch);
                if (wrongVersion)
                    request.PlayVersion = "merge-fixture-version";
            }

            if (message is C2G_MergeCommandRequest command)
                commands.Add((command.Branch, command.Sequence, command.Source, command.Target));
        }

        void OnReceive(Session session, IMessage message)
        {
            if (message is A2C_RegisterResponse register)
                registered = register.ErrorCode == 0;
            if (message is A2C_LoginResponse login)
            {
                authenticated = login.ErrorCode == 0;
                foreach (var server in login.ServerInfoList)
                {
                    server.Address = "127.0.0.1";
                    server.Port = gatePort;
                }
            }
            if (message is G2C_LoginResponse && reconnect && reconnectConfirmations.Count == 2)
            {
                if (++recoveryLogins == 1)
                    DelayResponse(session, release => releaseFirstRecoveryLogin = release);
                else if (recoveryLogins == 2)
                    DelayResponse(session, release => releaseRetryRecoveryLogin = release);
            }

            if (message is G2C_OpenMergeResponse opened)
            {
                mismatch = opened.Status == MergePlayStatus.VersionMismatch && opened.Snapshot == null;
                if (opened.Status == MergePlayStatus.Success && !string.IsNullOrEmpty(openRequests.Last()))
                {
                    recoveryBranches.Add(opened.Branch);
                    recoveredCells = opened.Snapshot.Cells.ToArray();
                    recoveredSeed = opened.Snapshot.Seed;
                    recoveredSequence = opened.Snapshot.ConfirmedSequence;
                    recoveredDigest = opened.Snapshot.Digest;
                    if (!reconnect && recoveryBranches.Count == 1)
                        DelayResponse(session, release => releaseLostSnapshot = release);
                    if (!reconnect && recoveryBranches.Count == 2)
                        opened.Snapshot.ConfirmedSequence++;
                    if (!reconnect && recoveryBranches.Count == 3)
                        opened.Snapshot.Digest = "bad-digest";
                }
            }

            if (message is G2C_MergeCommandResponse { Status: MergePlayStatus.Success } confirmation)
            {
                foreach (var item in confirmation.Events)
                    confirmationEvents.Add($"{confirmation.Sequence}:{item.LogicalTick}:{item.Source}->{item.Target}:{item.Item}");

                if (reconnect && confirmation.Sequence == 1)
                    DelayResponse(session, reconnectConfirmations.Add);

                if (!reconnect && confirmation.Sequence == 1)
                    // 让真实服务端确认稍晚交给在线棋盘，期间玩家仍可进行下一次预测。
                    DelayResponse(session, release => releaseFirstConfirmation = release);

                if (!reconnect && confirmation.Sequence == 2 && ++sequenceTwoConfirmations == 1)
                    DelayResponse(session, release => releaseLostConfirmation = release);

                if (!reconnect && confirmation.Sequence == 3)
                    DelayResponse(session, release => releaseDivergentConfirmation = release);
            }
        }

        MessageLogger.OnSendMessage += OnSend;
        MessageLogger.OnReceiveMessage += OnReceive;
        try
        {
            yield return Click(mouse, Find("OnlineLoginEntry"));
            yield return WaitFor(() => GameObject.Find("m_btnRegister") != null, "登录窗口");
            GameClient.Instance.EnableLogMessage = false;
            string username = $"merge_{Guid.NewGuid():N}".Substring(0, 24);
            string password = Guid.NewGuid().ToString("N");
            LoginNetMgr.Instance.RegisterRequest(username, password).Coroutine();
            yield return WaitFor(() => registered, "Authentication 已注册隔离账号");
            LoginNetMgr.Instance.LoginAuthRequest(username, password).Coroutine();
            yield return WaitFor(() => authenticated && LoginDataMgr.Instance.CurServerInfo.ServerID > 0,
                "当前账号的 Authentication 响应已选择 Gate");
            LoginNetMgr.Instance.LoginGateRequest().Coroutine();
            yield return WaitFor(() => GameObject.Find("OnlineMergeEntry") != null, "Gate 登录后的在线棋盘入口");
            yield return Click(mouse, Find("OnlineMergeEntry"));
            yield return WaitFor(() => mismatch, "服务器拒绝错误玩法版本");
            Assert.That(sentVersion, Is.EqualTo(version));
            Assert.That(Feedback(), Does.Contain("更新"));
            Assert.That(GameObject.Find("MergeCell0"), Is.Null);

            // 保持同一角色，完成一次新的 Gate 登录，以匹配版本重新开局。
            yield return Click(mouse, Find("CloseMergeBoard"));
            wrongVersion = false;
            GameClient.Instance.Disconnect();
            LoginNetMgr.Instance.LoginGateRequest().Coroutine();
            yield return WaitFor(() => GameClient.Instance.IsStatusEnter, "重新登录 Gate");
            yield return Click(mouse, Find("OnlineMergeEntry"));
            yield return WaitFor(() => GameObject.Find("MergeCell0") != null, "版本匹配并装入初始棋盘");
            AssertBoard("A", "A", "A", "A");

            if (reconnect)
            {
                yield return Drag(mouse, 0, 1);
                yield return WaitFor(() => reconnectConfirmations.Count == 1, "第一份真实确认暂扣");
                yield return Drag(mouse, 2, 3);
                AssertBoard("空", "B", "空", "B");
                Assert.That(commands.Select(item => item.Sequence), Is.EqualTo(new long[] { 1 }));

                yield return WaitFor(() => Feedback().Contains("操作尚未确认"), "首次超时后重试原指令");
                yield return Click(mouse, Find("RetryMergeSync"));
                yield return WaitFor(() => reconnectConfirmations.Count == 2 &&
                    Feedback().Contains("恢复服务器进度失败"), "同一确认第二次超时断开");
                Assert.That(commands[1], Is.EqualTo(commands[0]));
                Assert.That(GameClient.Instance.IsStatusEnter, Is.False);

                yield return Click(mouse, Find("RetryMergeSync"));
                yield return WaitFor(() => releaseFirstRecoveryLogin != null, "真实恢复登录应答已暂扣");
                yield return WaitFor(() => Feedback().Contains("恢复服务器进度失败"), "恢复登录超时后可重试");
                Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
                Assert.That(recoveryBranches, Is.Empty, "登录完成前保持原分支");
                AssertBoard("空", "B", "空", "B");
                int opensBeforeRetry = openRequests.Count;

                yield return Click(mouse, Find("RetryMergeSync"));
                yield return WaitFor(() => releaseRetryRecoveryLogin != null, "第二个连接的登录应答已暂扣");
                Release(ref releaseFirstRecoveryLogin);
                yield return null;
                Assert.That(GameClient.Instance.IsStatusEnter, Is.False, "旧连接的应答无法认证新连接");
                Assert.That(openRequests.Count, Is.EqualTo(opensBeforeRetry));
                Release(ref releaseRetryRecoveryLogin);
                yield return WaitFor(() => confirmationEvents.Contains("2:101:2->3:2"),
                    "重新认证后，未发预测继续按原序号 2 确认");
                Assert.That(recoveredSequence, Is.EqualTo(1));
                Assert.That(recoveredCells, Is.EqualTo(new[] { 0, 2, 1, 1 }));
                Assert.That(commands.Last(), Is.EqualTo((recoveryBranches.Single(), 2L, 2, 3)));
                Assert.That(confirmationEvents, Is.EqualTo(new[] { "1:100:0->1:2", "1:100:0->1:2", "2:101:2->3:2" }));
                AssertBoard("空", "B", "空", "B");
                Debug.Log("[OnlineMergeReplay] reconnect=two-missing-confirmations; auth=timeout,retry,ignore-late; snapshot-sequence=1; resumed-sequence=2");
                yield break;
            }

            yield return Drag(mouse, 0, 0);
            yield return WaitFor(() => releaseFirstConfirmation != null, "同格拒绝确认已到但暂缓交给客户端");
            Assert.That(Feedback(), Does.Contain("待确认"));
            yield return Drag(mouse, 0, 1);
            AssertBoard("空", "B", "A", "A");
            Assert.That(commands.Select(item => item.Sequence), Is.EqualTo(new long[] { 1 }));
            Release(ref releaseFirstConfirmation);
            yield return WaitFor(() => Feedback().Contains("操作尚未确认"), "合法合成确认丢失后可重试");
            Assert.That(recoveryBranches, Is.Empty, "未确认的预测不会触发恢复");
            yield return Click(mouse, Find("RetryMergeSync"));
            yield return WaitFor(() => sequenceTwoConfirmations == 2 && !Feedback().Contains("确认"), "用原序号收到重复确认");
            Release(ref releaseLostConfirmation);
            Assert.That(commands[2], Is.EqualTo(commands[1]));
            Assert.That(commands.Select(item => item.Sequence), Is.EqualTo(new long[] { 1, 2, 2 }));
            Assert.That(confirmationEvents, Is.EqualTo(new[] { "2:101:0->1:2", "2:101:0->1:2" }));
            string oldBranch = commands[2].Branch;

            DivergeAtConfirmedSequence(2);
            AssertBoard("空", "B", "空", "B");
            yield return Drag(mouse, 0, 1);
            yield return WaitFor(() => releaseDivergentConfirmation != null, "暂扣将触发逻辑分歧的确认");
            yield return Drag(mouse, 2, 3);
            Assert.That(commands.Last().Sequence, Is.EqualTo(3), "预测仅排队，尚无序号 4 请求");
            Release(ref releaseDivergentConfirmation);
            yield return WaitFor(() => recoveryBranches.Count == 1 && Feedback().Contains("恢复服务器进度失败"), "第一次快照下载失败，仍暂停");
            Assert.That(recoveredCells, Is.EqualTo(new[] { 0, 2, 1, 1 }));
            Assert.That(recoveredSeed, Is.EqualTo(12345));
            Assert.That(recoveredSequence, Is.EqualTo(3));
            AssertBoard("空", "B", "空", "B");
            yield return Drag(mouse, 1, 2);
            Assert.That(commands.Select(item => item.Sequence), Is.EqualTo(new long[] { 1, 2, 2, 3 }));
            yield return Click(mouse, Find("RetryMergeSync"));
            yield return WaitFor(() => recoveryBranches.Count == 2 && Feedback().Contains("恢复服务器进度失败"), "只篡改合法快照序号，摘要校验失败并保持暂停");
            AssertBoard("空", "B", "空", "B");
            yield return Click(mouse, Find("RetryMergeSync"));
            yield return WaitFor(() => recoveryBranches.Count == 3 && Feedback().Contains("恢复服务器进度失败"), "摘要损坏后保持暂停");
            AssertBoard("空", "B", "空", "B");
            yield return Click(mouse, Find("RetryMergeSync"));
            yield return WaitFor(() => recoveryBranches.Count == 4 && Feedback() == "已恢复服务器进度", "第四次下载验证通过");
            Release(ref releaseLostSnapshot);
            Assert.That(recoveryBranches.Distinct().Count(), Is.EqualTo(1));
            Assert.That(recoveryBranches[0], Is.Not.EqualTo(oldBranch));
            Assert.That(openRequests.TakeLast(4), Is.EqualTo(new[] { oldBranch, oldBranch, oldBranch, oldBranch }));
            Assert.That(commands.Select(item => item.Sequence), Is.EqualTo(new long[] { 1, 2, 2, 3 }),
                "逻辑分歧恢复清理旧分支上尚未发送的序号 4");
            AssertBoard("空", "B", "A", "A");
            Assert.That(ConfirmedSequence(), Is.EqualTo(3));
            Assert.That(ReadSessionGame("m_confirmed").ComputeStateDigest(recoveredSequence), Is.EqualTo(recoveredDigest));

            MergePlayStatus? staleStatus = null;
            SendLateCommand(oldBranch).Coroutine();
            yield return WaitFor(() => staleStatus.HasValue, "收到旧分支迟到指令的结果");
            Assert.That(staleStatus, Is.EqualTo(MergePlayStatus.BranchClosed));
            yield return Drag(mouse, 2, 3);
            yield return WaitFor(() => ConfirmedSequence() == 4, "新分支从下一序号确认合成");
            Assert.That(commands.Last(), Is.EqualTo((recoveryBranches[0], 4L, 2, 3)));
            AssertBoard("空", "B", "空", "B");
            Assert.That(confirmationEvents, Is.EqualTo(new[] { "2:101:0->1:2", "2:101:0->1:2", "4:103:2->3:2" }));
            Debug.Log("[OnlineMergeReplay] mismatch=blocked; prediction=ahead-of-confirmed; resend=(same-branch,2,0,1); recovery=download-failed,sequence-tampered,digest-failed,restored");
            Debug.Log($"[OnlineMergeReplay] recovered-sequence={recoveredSequence}; recovered-cells={string.Join(",", recoveredCells)}; seed={recoveredSeed}; digest={recoveredDigest}; late-old-branch={staleStatus}");
            Debug.Log($"[OnlineMergeReplay] final-sequence={ConfirmedSequence()}; final-cells={string.Join(",", ReadSessionGame("m_confirmed").Board.Cells)}; events={string.Join(",", confirmationEvents)}");

            async FTask SendLateCommand(string branch)
            {
                var request = C2G_MergeCommandRequest.Create();
                request.PlayVersion = version;
                request.Branch = branch;
                request.Sequence = 4;
                request.Source = 2;
                request.Target = 3;
                using var response = await GameClient.Instance.Call(request);
                if (response is G2C_MergeCommandResponse { ErrorCode: 0 } late)
                    staleStatus = late.Status;
            }
        }
        finally
        {
            foreach (var confirmation in reconnectConfirmations)
                confirmation();
            Release(ref releaseFirstConfirmation);
            Release(ref releaseLostConfirmation);
            Release(ref releaseLostSnapshot);
            Release(ref releaseDivergentConfirmation);
            Release(ref releaseFirstRecoveryLogin);
            Release(ref releaseRetryRecoveryLogin);
            MessageLogger.OnSendMessage -= OnSend;
            MessageLogger.OnReceiveMessage -= OnReceive;
            config.AuthenticationAddress = savedAddress;
            config.AuthenticationPort = savedPort;
            if (GameClient.IsValid)
                GameClient.Instance.Disconnect();
            GameModule.UIModule.CloseWindow<MergeBoardUI>();
            GameModule.UIModule.CloseWindow<GameMainUI>();
            GameModule.UIModule.CloseWindow<MainLoginUI>();
            InputSystem.RemoveDevice(mouse);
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

    private static void DivergeAtConfirmedSequence(long sequence)
    {
        Assert.That(ConfirmedSequence(), Is.EqualTo(sequence));
        var command = new MergeCommand(2, 3);
        Assert.That(ReadSessionGame("m_confirmed").Submit(command, 0), Is.EqualTo(MergeRejection.None));
        Assert.That(ReadSessionGame("m_prediction").Submit(command, 0), Is.EqualTo(MergeRejection.None));
    }

    private static IEnumerator WaitFor(Func<bool> ready, string expected)
    {
        var deadline = Time.realtimeSinceStartup + 15;
        while (!ready() && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(ready(), Is.True, expected);
    }
}
