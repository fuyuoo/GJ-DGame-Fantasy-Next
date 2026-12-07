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
    public IEnumerator PlayerCanOpenPredictResendAndRecoverTheOnlineBoard()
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
        bool mismatch = false;
        bool wrongVersion = true;
        string sentVersion = null;
        Action releaseFirstConfirmation = null;
        Action releaseLostConfirmation = null;
        Action releaseLostSnapshot = null;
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
                foreach (var server in login.ServerInfoList)
                {
                    server.Address = "127.0.0.1";
                    server.Port = gatePort;
                }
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
                    if (recoveryBranches.Count == 1)
                        DelayResponse(session, release => releaseLostSnapshot = release);
                    if (recoveryBranches.Count == 2)
                        opened.Snapshot.Digest = "bad-digest";
                }
            }

            if (message is G2C_MergeCommandResponse { Status: MergePlayStatus.Success } confirmation)
            {
                foreach (var item in confirmation.Events)
                    confirmationEvents.Add($"{confirmation.Sequence}:{item.LogicalTick}:{item.Source}->{item.Target}:{item.Item}");

                if (confirmation.Sequence == 1)
                    // 让真实服务端确认稍晚交给在线棋盘，期间玩家仍可进行下一次预测。
                    DelayResponse(session, release => releaseFirstConfirmation = release);

                if (confirmation.Sequence == 2 && ++sequenceTwoConfirmations == 1)
                    DelayResponse(session, release => releaseLostConfirmation = release);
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
            yield return WaitFor(() => LoginDataMgr.Instance.CurServerInfo.ServerID > 0, "Authentication 已选择 Gate");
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
            yield return WaitFor(() => recoveryBranches.Count == 1 && Feedback().Contains("恢复服务器进度失败"), "第一次快照下载失败，仍暂停");
            Assert.That(recoveredCells, Is.EqualTo(new[] { 0, 2, 1, 1 }));
            Assert.That(recoveredSeed, Is.EqualTo(12345));
            Assert.That(recoveredSequence, Is.EqualTo(3));
            AssertBoard("空", "B", "空", "B");
            yield return Drag(mouse, 1, 2);
            Assert.That(commands.Select(item => item.Sequence), Is.EqualTo(new long[] { 1, 2, 2, 3 }));
            yield return Click(mouse, Find("RetryMergeSync"));
            yield return WaitFor(() => recoveryBranches.Count == 2 && Feedback().Contains("恢复服务器进度失败"), "摘要校验失败，仍暂停");
            AssertBoard("空", "B", "空", "B");
            yield return Click(mouse, Find("RetryMergeSync"));
            yield return WaitFor(() => recoveryBranches.Count == 3 && Feedback() == "已恢复服务器进度", "第三次下载验证通过");
            Release(ref releaseLostSnapshot);
            Assert.That(recoveryBranches.Distinct().Count(), Is.EqualTo(1));
            Assert.That(recoveryBranches[0], Is.Not.EqualTo(oldBranch));
            Assert.That(openRequests.TakeLast(3), Is.EqualTo(new[] { oldBranch, oldBranch, oldBranch }));
            AssertBoard("空", "B", "A", "A");
            Assert.That(ConfirmedSequence(), Is.EqualTo(3));
            Assert.That(ReadSessionGame("m_confirmed").ComputeStateDigest(), Is.EqualTo(recoveredDigest));

            MergePlayStatus? staleStatus = null;
            SendLateCommand(oldBranch).Coroutine();
            yield return WaitFor(() => staleStatus.HasValue, "收到旧分支迟到指令的结果");
            Assert.That(staleStatus, Is.EqualTo(MergePlayStatus.BranchClosed));
            yield return Drag(mouse, 2, 3);
            yield return WaitFor(() => ConfirmedSequence() == 4, "新分支从下一序号确认合成");
            Assert.That(commands.Last(), Is.EqualTo((recoveryBranches[0], 4L, 2, 3)));
            AssertBoard("空", "B", "空", "B");
            Assert.That(confirmationEvents, Is.EqualTo(new[] { "2:101:0->1:2", "2:101:0->1:2", "4:103:2->3:2" }));
            Debug.Log("[OnlineMergeReplay] mismatch=blocked; prediction=ahead-of-confirmed; resend=(same-branch,2,0,1); recovery=download-failed,digest-failed,restored");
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
            Release(ref releaseFirstConfirmation);
            Release(ref releaseLostConfirmation);
            Release(ref releaseLostSnapshot);
            MessageLogger.OnSendMessage -= OnSend;
            MessageLogger.OnReceiveMessage -= OnReceive;
            config.AuthenticationAddress = savedAddress;
            config.AuthenticationPort = savedPort;
            if (GameClient.IsValid)
                GameClient.Instance.Disconnect();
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
