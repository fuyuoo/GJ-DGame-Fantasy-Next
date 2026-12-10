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
    public IEnumerator PlayerCanOpenPredictAndResendTheOnlineBoard() => Run(PlayOnline(reconnect: false));

    [UnityTest]
    public IEnumerator ReconnectResendsAnOfflineBatchAfterValidatingTheSnapshot() => Run(PlayOnline(reconnect: true));

    [UnityTest]
    public IEnumerator CancelledConnectAndRepeatLoginLeaveNoOldSession() =>
        Run(PlayOnline(reconnect: false, repeatLogin: true));

    [UnityTest]
    public IEnumerator PlayerCompletesDayOneByProductionAlone() => Run(PlayOnline(reconnect: false, production: true));

    /// <summary>
    /// 新账号 GM 放 804：页面自己提交的自动补位、界面点两次 804 的产出都经真实协议、Gate、Game 往返，
    /// 服务器确认与本地预测一致，没有快照恢复（spec #100 Q18）。
    /// </summary>
    [UnityTest]
    public IEnumerator AutoEmitterFillsOnTheServer() => Run(PlayOnline(reconnect: false, autoEmitter: true));

    /// <summary>失败路径也执行 <see cref="PlayOnline"/> 和沿途协程的 finally，见 <see cref="OfflineMergeBoardTests.Run"/>。</summary>
    [TearDown]
    public void DisposeAbandonedTest() => DisposeAbandoned();

    /// <param name="production">新账号只用界面输入、不用 GM 完成第 1 天并领取日奖励（spec #86 Q17）。</param>
    /// <param name="autoEmitter">新账号只验证自动发射器的自动补位与点击产出得到服务器确认（spec #100）。</param>
    private static IEnumerator PlayOnline(bool reconnect, bool repeatLogin = false, bool production = false,
        bool autoEmitter = false)
    {
        const string fixture = "Library/DGame.MergeBoard.OnlineFixture";
        if (!File.Exists(fixture))
            Assert.Ignore("需启动隔离的 Fantasy 和 MongoDB，再运行联机验收。");

        var ports = File.ReadAllLines(fixture);
        Assert.That(ports.Length, Is.EqualTo(2));
        int authPort = int.Parse(ports[0]);
        int gatePort = int.Parse(ports[1]);
        yield return LoadLogin();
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
        bool wrongVersion = !reconnect && !repeatLogin && !production && !autoEmitter;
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
        var batches = new List<(string Branch, (long Sequence, MergeCommandType Kind, int A, int B)[] Commands, long[] Times)>();
        var confirmedEvents = new List<MergeEvent>();
        // 客户端已处理的最近一次服务器确认：序号、完整状态字节和摘要。arriving 是刚收到、客户端还没处理的那一条。
        long confirmed = 0;
        byte[] confirmedState = null;
        string confirmedDigest = null;
        (long Sequence, byte[] State, string Digest) arriving = default;
        long openedSequence = -1;
        byte[] openingState = null;
        // 按序号记录发给服务器的指令（重发覆盖同一序号）和服务器对每条指令的拒绝原因。
        var sent = new SortedDictionary<long, (MergeCommand Command, long Time)>();
        var serverRejections = new List<int>();
        var commits = new List<MergeCommitted>();
        void OnCommitted(IMergeBoardSession _, MergeCommitted commit) => commits.Add(commit);
        // 客户端按服务器快照恢复（握手校验失败或数据不一致）时发出。
        int restores = 0;
        void OnRestored(IMergeBoardSession _) => restores++;
        // 客户端处理完一条确认后会通知界面刷新。
        void OnChanged(IMergeBoardSession _)
        {
            if (arriving.State != null)
                (confirmed, confirmedState, confirmedDigest) = arriving;
        }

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
            {
                batches.Add((command.Branch,
                    command.Commands.Select(item => (item.Sequence, (MergeCommandType)item.Kind, item.A, item.B)).ToArray(),
                    command.Commands.Select(item => item.LogicalTime).ToArray()));
                foreach (var item in command.Commands)
                    sent[item.Sequence] = (MergeCommand.Create((MergeCommandType)item.Kind, item.A, item.B, item.C), item.LogicalTime);
            }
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
                if (opened.Status == MergePlayStatus.Success && string.IsNullOrEmpty(previousBranch))
                    (openedSequence, openingState) = (opened.Snapshot.ConfirmedSequence, opened.Snapshot.State.ToArray());
                if (reconnect && opened.Status == MergePlayStatus.Success && !string.IsNullOrEmpty(previousBranch) &&
                    ++recoveries == 1)
                    opened.Snapshot.Digest = "bad-digest";
            }
            if (message is G2C_MergeCommandResponse { Status: MergePlayStatus.Success } confirmation)
            {
                foreach (var item in confirmation.Events)
                    confirmedEvents.Add(new MergeEvent((MergeEventKind)item.Kind, item.Source, item.Target, item.Piece, item.Value));
                serverRejections.AddRange(confirmation.Rejections);
                if (!reconnect && !production && !autoEmitter && ++confirmations == 1)
                    DelayResponse(session, release => releaseFirstConfirmation = release);
                else
                    arriving = (confirmation.Sequence, confirmation.Snapshot.State.ToArray(), confirmation.Snapshot.Digest);
            }
        }

        MessageLogger.OnSendMessage += OnSend;
        MessageLogger.OnReceiveMessage += OnReceive;
        Application.logMessageReceived += OnLog;
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardChanged(OnChanged);
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardRestored(OnRestored);
        // 联机流程按真实时间等超时和重连，这里加快表现动画，免得两次拖拽之间插进重连。
        float savedTimeScale = Time.timeScale;
        Time.timeScale = 4f;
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
            Assert.That(openedSequence, Is.Zero, "新账号的权威快照从序号 0 开始");
            yield return Click(Find("m_btnOnlineMerge"));
            var session = OnlineSession();
            yield return OpenBoard(session, "读取权威初始棋盘");
            var opening = session.State;
            Assert.That(opening.Cells, Is.EqualTo(InitialBoard()));
            Assert.That(Math.Abs(opening.LogicalTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds()), Is.LessThan(120),
                "开局逻辑时间是服务器下发的 Unix 秒");
            AssertBoard(opening);
            AssertTopBar(opening);
            // 每到一个检查点：页面提交的指令全部得到服务器确认，服务器回来的事件、状态摘要和完整状态与本地预测一致。
            IEnumerator AssertConfirmedAsPredicted(string what)
            {
                yield return WaitFor(() => confirmed == commits.Count && session.PendingCount == 0,
                    $"{what}得到服务器确认，待确认队列清空", 60);
                Assert.That(sent.Keys, Is.EqualTo(Enumerable.Range(1, commits.Count).Select(sequence => (long)sequence)),
                    "服务器确认序号等于提交条数，发出的序号从 1 连续");
                Assert.That(sent.Values.Select(item => item.Command), Is.EqualTo(commits.Select(commit => commit.Command)),
                    "发给服务器的指令就是页面提交的指令");
                Assert.That(serverRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝任何指令");
                Assert.That(confirmedEvents, Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                    "服务器确认的事件与本地预测逐条相同");
                var replay = MergeGame.Restore(session.Rules, openingState);
                foreach (var item in sent)
                    replay.Submit(item.Value.Command, item.Key, item.Value.Time, allowGm: true);
                Assert.That(replay.ComputeStateDigest(confirmed), Is.EqualTo(confirmedDigest),
                    "本地从开局按同一批指令结算出的状态摘要与服务器一致");
                AssertServerMatchesPrediction(session, confirmedState, $"服务器确认{what}后的状态与本地预测相同");
                Assert.That(restores, Is.Zero, "全程没有快照恢复");
                Assert.That(session.NeedsReplay, Is.Not.True, "客户端没有丢弃本地操作");
                Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));
            }

            if (autoEmitter)
            {
                // 新账号棋盘没有空格：连合两次腾出两格。GM 把 804 放到行优先第一个空格，另一格是它的邻格，
                // 第二次合成的结果在八邻格外，留给点击产出腾地方。
                var opening1 = FirstMergeablePair(session);
                yield return Drag(opening1.Source, opening1.Target);
                yield return WaitForPresentation(session);
                var opening2 = FirstMergeablePair(session);
                yield return Drag(opening2.Source, opening2.Target);
                yield return WaitForPresentation(session);
                var empties = Enumerable.Range(0, session.State.Cells.Count)
                    .Where(cell => session.State.States[cell] == CellState.Empty).ToArray();
                Assert.That(empties, Is.EquivalentTo(new[] { opening1.Source, opening2.Source }), "两次合成腾出两格");
                int merged = opening2.Target;

                ClientGM.Instance.HandleClientGm($"merge_put {JEWELRY_BOX}");
                Assert.That(commits[^1].Command.Kind, Is.EqualTo(MergeCommandType.GmPutPiece), "GM 放 804 在本地立即生效");
                int box = commits[^1].Events[0].Target;
                Assert.That(box, Is.EqualTo(empties.Min()), "804 放在行优先第一个空格");
                int width = session.State.Width;
                Assert.That(box % width > 0 && box % width < width - 1 && box / width > 0 &&
                    (box + width) < session.State.Cells.Count, Is.True, "804 在棋盘内部，八邻格都在盘上");
                var neighbours = NeighboursOf(width, box);
                int vacated = empties.Max();
                Assert.That(neighbours, Has.Member(vacated), "另一个空格是 804 的邻格");
                Assert.That(neighbours, Has.No.Member(merged), "第二次合成的结果在八邻格外");

                // 页面空闲后自己提交自动补位，补上邻格里唯一的空格。
                yield return WaitFor(() => commits.Any(commit => commit.Command.Kind == MergeCommandType.AutoEmit),
                    "棋盘空闲后页面提交自动补位");
                var autoEmit = commits.Single(commit => commit.Command.Kind == MergeCommandType.AutoEmit);
                var filled = autoEmit.Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).ToArray();
                Assert.That(filled.Select(item => (item.Source, item.Target)), Is.EqualTo(new[] { (box, vacated) }),
                    "产物从 804 飞到空着的邻格");
                Assert.That(neighbours.All(cell => session.State.States[cell] != CellState.Empty), Is.True, "八邻格补满");
                yield return WaitForPresentation(session);
                AssertBoard(session.State);
                yield return Capture("online-auto-emit-filled");
                yield return AssertConfirmedAsPredicted("自动补位");

                // 把八邻格外的合成结果收进背包腾出一格，再用界面点两次 804：第一次选中，第二次产出一件，落在八邻格外。
                yield return DragToBag(merged);
                Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.StoreToBag(merged)), "合成结果收进背包");
                yield return WaitForPresentation(session);
                yield return WaitForIdle();
                int beforeBoxTaps = commits.Count;
                yield return Tap(box);
                Assert.That(commits, Has.Count.EqualTo(beforeBoxTaps), "第一次点是选中");
                yield return Tap(box);
                Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.TapEmitter(box)), "第二次点产出");
                var tapped = commits[^1].Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).ToArray();
                Assert.That(tapped, Has.Length.EqualTo(1), "每次一件");
                Assert.That(tapped[0].Source, Is.EqualTo(box));
                Assert.That(neighbours.Contains(tapped[0].Target) || tapped[0].Target == box, Is.False, "产物落在八邻格外");
                yield return WaitForPresentation(session);
                AssertBoard(session.State);
                AssertTopBar(session.State);
                yield return Capture("online-auto-emitter-tapped");
                yield return AssertConfirmedAsPredicted("点 804 的产出");
                Assert.That(commits.Count(commit => commit.Command.Kind == MergeCommandType.AutoEmit), Is.EqualTo(1),
                    "邻格补满后不再自动补位");
                yield break;
            }

            if (production)
            {
                // 步数预算是当前配置下第 1 天指令数的 1.5 倍（spec #86 Q17、Q18）：从开局快照按同一选步、开局逻辑时间在本地跑完第 1 天得到条数。
                var rules = session.Rules;
                var simulated = MergeGame.Restore(rules, openingState);
                int simulatedSteps = 0;
                while (simulated.State.Day == 1)
                {
                    long time = simulated.State.LogicalTime;
                    var next = ProductionStepPicker.Next(rules, simulated.Project(time));
                    Assert.That(next, Is.Not.Null, $"本地模拟第 {simulatedSteps + 1} 步没有可做的事");
                    Assert.That(simulated.Submit(next.Value, ++simulatedSteps, time).Rejection, Is.EqualTo(MergeRejection.None),
                        $"本地模拟第 {simulatedSteps} 步被拒绝");
                }
                int budget = simulatedSteps * 3 / 2;

                // 每步等表现落地后按当前状态选（与 Headless 脚本同一份选步），只经界面输入，直到领取日奖励并关闭弹窗。
                while (session.State.Day == 1)
                {
                    Assert.That(commits.Count, Is.LessThan(budget), $"{budget} 步内完成第 1 天");
                    var step = ProductionStepPicker.Next(rules, session.Project());
                    Assert.That(step, Is.Not.Null, $"第 {commits.Count + 1} 步没有可做的事");
                    yield return PlayStep(session, step.Value);
                }

                var played = commits.Select(commit => commit.Command).ToArray();
                Debug.Log($"纯生产第 1 天：{played.Length} 步（本地模拟 {simulatedSteps} 步，预算 {budget}）");
                Assert.That(played.Count(command => command.Kind == MergeCommandType.DeliverOrder),
                    Is.EqualTo(rules.Days[0].OrderIds.Count), "第 1 天每个订单交付一次");
                Assert.That(played.Count(command => command.Kind == MergeCommandType.ClaimDayReward), Is.EqualTo(1));
                Assert.That(session.State.Day, Is.EqualTo(2), "日奖励领取、弹窗关闭后进入第 2 天");
                yield return WaitFor(() => confirmed == commits.Count && session.PendingCount == 0,
                    "全部指令得到服务器确认，待确认队列清空", 60);
                Assert.That(sent.Keys, Is.EqualTo(Enumerable.Range(1, commits.Count).Select(sequence => (long)sequence)),
                    "发给服务器的序号从 1 连续到提交条数");
                Assert.That(sent.Values.Select(item => item.Command), Is.EqualTo(played), "发给服务器的指令就是界面提交的指令");
                Assert.That(played.Where(command => command.IsGm), Is.Empty, "没有 GM 指令");
                Assert.That(serverRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝任何指令");
                var replay = MergeGame.Restore(rules, openingState);
                foreach (var item in sent)
                    replay.Submit(item.Value.Command, item.Key, item.Value.Time);
                Assert.That(replay.ComputeStateDigest(confirmed), Is.EqualTo(confirmedDigest),
                    "本地从开局按同一批指令结算出的状态摘要与服务器一致");
                AssertServerMatchesPrediction(session, confirmedState, "服务器确认后的状态与本地预测相同");
                Assert.That(session.NeedsReplay, Is.Not.True, "客户端没有丢弃本地操作");
                AssertBoard(session.State);
                AssertTopBar(session.State);
                AssertOrderBar(session);
                Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));
                yield return Capture("online-production-day-one");
                yield break;
            }
            // 第一对合成后，结果与棋盘上另一个同 ID 棋子组成第二对。
            var first = FirstMergeablePair(session);
            (int Source, int Target, int Result) second = default;
            IEnumerator DragFirst()
            {
                yield return Drag(first.Source, first.Target);
                Assert.That(session.State.Cells[first.Target], Is.EqualTo(first.Result), "合成结果取自棋子表");
                Assert.That(commits[^1].Events.Any(item => item.Kind == MergeEventKind.CellStateChanged), Is.True,
                    "合成解开了相邻遮罩");
                yield return WaitForPresentation(session);
                AssertBoard(session.State);
                second = FirstMergeablePair(session);
            }
            IEnumerator DragSecond()
            {
                yield return Drag(second.Source, second.Target);
                Assert.That(session.State.Cells[second.Target], Is.EqualTo(second.Result));
                yield return WaitForPresentation(session);
                AssertBoard(session.State);
            }

            if (repeatLogin)
            {
                Assert.That(redacted, Is.EquivalentTo(new[] { nameof(C2A_RegisterRequest), nameof(C2A_LoginRequest),
                    nameof(A2C_LoginResponse), nameof(C2G_LoginRequest) }));
                yield return DragFirst();
                yield return WaitFor(() => releaseFirstConfirmation != null, "旧会话还有一条待确认指令");
                var oldSession = OnlineSession();
                Assert.That(oldSession.PendingCount, Is.EqualTo(1));
                LogAssert.Expect(LogType.Error, new Regex("账号在别处登录"));
                LoginFromAnotherSession(auth.Token, login.CurServerInfo.ServerID).Coroutine();
                yield return WaitFor(() => replacementLoggedIn && GameObject.Find("MergeGmEntry") != null,
                    "另一会话登录后，旧会话返回登录页");
                Assert.That(GameClient.Instance.Status, Is.EqualTo(GameClientStatus.StatusClose));
                Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
                Assert.That(auth.Token, Is.Null);
                Assert.That(login.CurServerInfo.ServerID, Is.Zero);
                Assert.That(oldSession.PendingCount, Is.Zero);
                yield break;
            }

            if (reconnect)
            {
                auth.Token = "expired-fixture-token";
                GameClient.Instance.Disconnect();
                Assert.That(Feedback(), Does.Contain("断网续玩"));
                yield return DragFirst();
                yield return Capture("offline-continue-merged-unmasked");
                yield return DragSecond();
                var predicted = session.State;
                Assert.That(Feedback(), Does.Contain("待同步 2").Or.Contain("恢复服务器进度失败"));
                Assert.That(batches, Is.Empty);
                yield return WaitFor(() => recoveries == 1 && Feedback().Contains("恢复服务器进度失败"),
                    "拒绝摘要损坏的快照");
                AssertBoard(predicted);
                Assert.That(batches, Is.Empty);
                yield return WaitFor(() => confirmed == 2, "自动重连并批量补发两条指令");
                Assert.That(recoveries, Is.EqualTo(2));
                Assert.That(authentications, Is.EqualTo(2), "过期凭证触发静默重新认证");
                Assert.That(batches, Has.Count.EqualTo(1));
                Assert.That(batches[0].Branch, Is.Not.EqualTo(previousBranch));
                Assert.That(batches[0].Commands, Is.EqualTo(new[]
                    { (1L, MergeCommandType.Drag, first.Source, first.Target), (2L, MergeCommandType.Drag, second.Source, second.Target) }));
                Assert.That(confirmedEvents, Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                    "服务器确认的事件与本地预测逐条相同");
                Assert.That(batches[0].Times, Is.Ordered, "补发保留每条指令提交时的逻辑时间，先后不乱");
            }
            else
            {
                yield return Drag(first.Source, first.Source);
                Assert.That(batches, Is.Empty, "本地拒绝之外无待同步指令");
                yield return DragFirst();
                yield return Capture("online-merged-unmasked");
                yield return WaitFor(() => releaseFirstConfirmation != null, "暂扣首条服务器确认");
                yield return DragSecond();
                Assert.That(confirmed, Is.Zero, "首条确认被暂扣，客户端还没有收到任何确认");
                yield return WaitFor(() => Feedback().Contains("操作尚未确认"), "确认超时后可以重试");
                yield return Click(Find("RetryMergeSync"));
                yield return WaitFor(() => confirmed == 2, "原序号重试成功");
                Assert.That(batches[1].Branch, Is.EqualTo(batches[0].Branch));
                Assert.That(batches[0].Commands, Is.EqualTo(new[] { (1L, MergeCommandType.Drag, first.Source, first.Target) }));
                Assert.That(batches[1].Commands, Is.EqualTo(new[]
                    { (1L, MergeCommandType.Drag, first.Source, first.Target), (2L, MergeCommandType.Drag, second.Source, second.Target) }));
                Assert.That(confirmedEvents, Is.EqualTo(commits[0].Events.Concat(commits[0].Events).Concat(commits[1].Events)),
                    "重发的首条返回同一份事件，服务器确认的事件与本地预测逐条相同");
            }
            Assert.That(commits, Has.Count.EqualTo(2));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertServerMatchesPrediction(session, confirmedState, "服务器确认两次合成后的状态与本地预测相同");
            Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));

            // 生产：在线直接做；断网续玩先断开，操作留在本地，重连后一批补发。
            // 正式配置下合成出手动发射器，点击产出直到有一对能合成，再合成一次。
            int duplicated = confirmedEvents.Count - commits.Sum(commit => commit.Events.Length);
            if (reconnect)
            {
                GameClient.Instance.Disconnect();
                Assert.That(Feedback(), Does.Contain("断网续玩"));
            }
            for (int i = 0; i < 4 && ProductionStepPicker.FirstManualEmitter(session.Rules, session.State) < 0; i++)
            {
                var pair = ProductionStepPicker.FirstMerge(session.Rules, session.State, mergeOnlyTarget: true);
                Assert.That(pair, Is.Not.Null, "正式棋盘能合成出手动发射器");
                yield return Drag(pair.Value.Source, pair.Value.Target);
                if (reconnect && i == 0)
                    Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的指令留在本地等待补发");
                yield return WaitForPresentation(session);
            }
            int emitter = ProductionStepPicker.FirstManualEmitter(session.Rules, session.State);
            Assert.That(emitter, Is.GreaterThanOrEqualTo(0), "正式棋盘能合成出手动发射器");
            int beforeTaps = commits.Count;
            int stamina = session.State.Stamina;
            for (int i = 0; i < 12 && ProductionStepPicker.FirstMerge(session.Rules, session.State, mergeOnlyTarget: false) == null; i++)
                yield return Tap(emitter);
            int outputs = commits.Skip(beforeTaps).Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter);
            Assert.That(outputs, Is.GreaterThanOrEqualTo(2), "发射器至少产出两次");
            Assert.That(session.State.Stamina, Is.EqualTo(stamina - outputs * session.Rules.Settings.EmitterStaminaCost));
            Assert.That(Shown("EnergyValue"), Is.EqualTo(session.State.Stamina.ToString()), "花掉的体力立即扣");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            var produced = ProductionStepPicker.FirstMerge(session.Rules, session.State, mergeOnlyTarget: false).Value;
            int result = session.Rules.Pieces[session.State.Cells[produced.Source]].MergeResultId;
            yield return Drag(produced.Source, produced.Target);
            Assert.That(session.State.Cells[produced.Target], Is.EqualTo(result), "产出的棋子合成下一级");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            yield return Capture(reconnect ? "offline-continue-produced-merged" : "online-produced-merged");
            yield return WaitFor(() => confirmed == commits.Count, "生产指令全部得到服务器确认", 60);
            Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind),
                Does.Contain(MergeCommandType.TapEmitter), "点击发射器的指令发到了服务器");
            Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                "服务器确认的产出与合成事件和本地预测逐条相同");
            AssertServerMatchesPrediction(session, confirmedState, "服务器确认后的状态（含发射器充能）与本地预测相同");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));

            // 气泡 → 收取 → 领取：正式数据下难以自然到达，用 GM 配置表的快捷项生成局面。
            // GM 生成和玩家操作一样是玩法指令：本地立即执行，在线随批同步上报，断网续玩时留在本地等重连补发。
            var putBubble = TbGmConfig.DataList.First(row => row.GmOrder == "merge_put" && row.Num > 0);
            var storeReward = TbGmConfig.DataList.First(row => row.GmOrder == "merge_store");
            string prefix = reconnect ? "offline-continue" : "online";
            int beforeGm = commits.Count;
            if (reconnect)
            {
                GameClient.Instance.Disconnect();
                Assert.That(Feedback(), Does.Contain("断网续玩"));
            }
            ClientGM.Instance.HandleClientGm($"{putBubble.GmOrder} {putBubble.OrderID} {putBubble.Num}");
            Assert.That(commits, Has.Count.EqualTo(beforeGm + 1), "GM 生成在本地立即生效");
            if (reconnect)
                Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的 GM 指令留在本地等待补发");
            int bubble = commits[^1].Events[0].Target;
            Assert.That(session.State.States[bubble], Is.EqualTo(CellState.Bubble));
            Assert.That(session.State.Cells[bubble], Is.EqualTo(putBubble.OrderID));
            Assert.That(session.State.BubbleEndTime(bubble), Is.EqualTo(session.State.LogicalTime + putBubble.Num));
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            Assert.That(BubbleActive(bubble), Is.True, "GM 生成的气泡显示在棋盘上");

            // 气泡：选中后出现戳破和钻石释放；释放保留里面的资源棋子。
            yield return Tap(bubble);
            yield return WaitFor(() => GameObject.Find("PopByDiamond") != null, "选中的气泡出现释放按钮");
            int releasePrice = MergeGame.BubbleReleasePrice(session.Rules, session.Project(), bubble);
            Assert.That(Find("PopByDiamond").GetComponentInChildren<Text>().text, Is.EqualTo(PriceLabel(releasePrice, Texts.Get)));
            if (!reconnect)
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Bubble)), "气泡的说明是来源的固定文案");
            yield return Capture($"{prefix}-bubble-selected");
            var beforeRelease = session.State;
            yield return Click(Find("PopByDiamond"));
            Assert.That(session.State.States[bubble], Is.EqualTo(CellState.Normal));
            Assert.That(session.State.Cells[bubble], Is.EqualTo(putBubble.OrderID), "释放保留原棋子");
            Assert.That(session.State.Diamond, Is.EqualTo(beforeRelease.Diamond - releasePrice));
            yield return WaitFor(() => !BubbleActive(bubble), "气泡破掉后消失");
            yield return WaitForPresentation(session);

            // 收取：再点一次已选中的资源棋子，资源落地后入账。
            var resource = session.Rules.Pieces[putBubble.OrderID];
            yield return Tap(bubble);
            Assert.That(session.State.Cells[bubble], Is.Zero, "资源棋子被收走");
            Assert.That(commits[^1].Events, Does.Contain(new MergeEvent(MergeEventKind.ResourceChanged, bubble, -1,
                (int)resource.ResourceType, resource.ResourceValue)), "收取的资源按棋子表入账");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            AssertTopBar(session.State);
            yield return Capture($"{prefix}-collected");

            // 领取：GM 往临时奖励仓放一个棋子，点入口领取到行优先第一个空格。
            ClientGM.Instance.HandleClientGm($"{storeReward.GmOrder} {storeReward.OrderID}");
            Assert.That(session.State.RewardDepot, Is.EqualTo(new[] { storeReward.OrderID }));
            yield return WaitFor(() => GameObject.Find("MergeRewardDepot") != null, "临时奖励仓入口出现");
            int claimTarget = session.State.States.ToList().IndexOf(CellState.Empty);
            Find("MergeRewardDepot").transform.Find("RewardDepot/Rewards").GetComponent<Button>().onClick.Invoke();
            yield return null;
            Assert.That(session.State.RewardDepot, Is.Empty);
            Assert.That(session.State.Cells[claimTarget], Is.EqualTo(storeReward.OrderID), "领取到行优先第一个空格");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            Assert.That(GameObject.Find("MergeRewardDepot"), Is.Null, "领完后入口隐藏");
            yield return Capture($"{prefix}-claimed");

            Assert.That(commits.Skip(beforeGm).Select(commit => commit.Command.Kind), Is.EqualTo(new[]
            {
                MergeCommandType.GmPutPiece, MergeCommandType.ReleaseBubble, MergeCommandType.CollectResource,
                MergeCommandType.GmStoreReward, MergeCommandType.ClaimReward
            }));
            yield return WaitFor(() => confirmed == commits.Count, "GM 生成与气泡、收取、领取指令全部得到服务器确认", 60);
            Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
            {
                MergeCommandType.GmPutPiece, MergeCommandType.ReleaseBubble, MergeCommandType.CollectResource,
                MergeCommandType.GmStoreReward, MergeCommandType.ClaimReward
            }), "GM 生成和后续指令都发到了服务器");
            Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                "服务器按同一套规则结算 GM 生成：确认的事件和本地预测逐条相同");
            AssertServerMatchesPrediction(session, confirmedState, "服务器确认后的状态（含气泡和临时奖励仓）与本地预测相同");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));

            // 处置与背包：出售 → 撤销 → 入包 → 扩容 → 出包。可出售的棋子用 GM 指令摆到第一个空格；
            // 在线直接做，断网续玩先断开、重连后一批补发。价格与售价取正式配置。
            var sellable = session.Rules.Pieces.Values.Where(piece => piece.Disposal == PieceDisposal.Sell)
                .OrderBy(piece => piece.Id).First();
            int beforeDisposal = commits.Count;
            if (reconnect)
            {
                GameClient.Instance.Disconnect();
                Assert.That(Feedback(), Does.Contain("断网续玩"));
            }
            int sellCell = session.State.States.ToList().IndexOf(CellState.Empty);
            ClientGM.Instance.HandleClientGm($"merge_put {sellable.Id}");
            Assert.That(session.State.Cells[sellCell], Is.EqualTo(sellable.Id), "GM 把可出售的棋子摆到第一个空格");
            if (reconnect)
                Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的指令留在本地等待补发");
            yield return WaitForPresentation(session);
            var beforeSale = session.State;

            yield return Tap(sellCell);
            yield return Click(Find("Sell"));
            Assert.That(session.State.Cells[sellCell], Is.Zero);
            Assert.That(session.State.Gold, Is.EqualTo(beforeSale.Gold + sellable.SellPrice), "出售按棋子表的售价加金币");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            AssertTopBar(session.State);
            if (!reconnect)
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.UndoSell, sellable.SellPrice)));
            yield return Capture($"{prefix}-sold-undo-button");

            yield return Click(Find("Revert"));
            Assert.That(session.State.Cells[sellCell], Is.EqualTo(sellable.Id), "撤销把棋子放回原格");
            Assert.That(session.State.Gold, Is.EqualTo(beforeSale.Gold), "撤销扣回金币");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            yield return Capture($"{prefix}-undone");

            yield return DragToBag(sellCell);
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { sellable.Id }));
            Assert.That(session.State.Cells[sellCell], Is.Zero);
            AssertBoard(session.State);
            yield return Click(Find("BtnBag"));
            yield return WaitFor(() => GameObject.Find("MergeBagSlot0") != null, "打开背包面板");
            yield return WaitForIcons(session);
            AssertBag(session);
            yield return Capture($"{prefix}-bag-stored");

            int capacity = session.State.BackpackCapacity;
            int expandPrice = MergeGame.BackpackExpandPrice(session.Rules, session.State);
            int diamond = session.State.Diamond;
            Assert.That(BagSlot(capacity, "UnLockSlotButton/GameText").GetComponent<Text>().text, Is.EqualTo(expandPrice.ToString()));
            yield return Click(BagSlot(capacity, "UnLockSlotButton").gameObject);
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(capacity + 1));
            Assert.That(session.State.Diamond, Is.EqualTo(diamond - expandPrice), "扩容按扩容表扣钻石");
            AssertBag(session);
            yield return Capture($"{prefix}-bag-expanded");

            yield return Click(BagSlot(0, "Item").gameObject);
            Assert.That(session.State.Backpack, Is.Empty);
            Assert.That(session.State.Cells[sellCell], Is.EqualTo(sellable.Id), "出包到行优先第一个空格");
            AssertBag(session);
            yield return Click(Find("Exitbutton"));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            yield return Capture($"{prefix}-bag-taken");

            Assert.That(commits.Skip(beforeDisposal).Select(commit => commit.Command.Kind), Is.EqualTo(new[]
            {
                MergeCommandType.GmPutPiece, MergeCommandType.Sell, MergeCommandType.Undo, MergeCommandType.StoreToBag,
                MergeCommandType.ExpandBag, MergeCommandType.TakeFromBag
            }));
            yield return WaitFor(() => confirmed == commits.Count, "出售、撤销、入包、扩容、出包全部得到服务器确认", 60);
            Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
            {
                MergeCommandType.Sell, MergeCommandType.Undo, MergeCommandType.StoreToBag, MergeCommandType.ExpandBag,
                MergeCommandType.TakeFromBag
            }), "处置与背包指令都发到了服务器");
            Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                "服务器确认的处置与背包事件和本地预测逐条相同");
            AssertServerMatchesPrediction(session, confirmedState, "服务器确认后的状态（含背包和撤销记录）与本地预测相同");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));

            // 订单与换天：交付当天全部订单，领取日奖励，奖励弹窗关闭后进入新一天。
            // 在线直接做；断网续玩先断开，交付和领取留在本地，重连后一批补发。
            int beforeDay = commits.Count;
            int day = session.State.Day;
            if (reconnect)
            {
                GameClient.Instance.Disconnect();
                Assert.That(Feedback(), Does.Contain("断网续玩"));
            }
            // 出包后棋盘又满了：卖掉那个棋子，腾出一格摆订单要的棋子。
            yield return Tap(sellCell);
            yield return Click(Find("Sell"));
            Assert.That(session.State.Cells[sellCell], Is.Zero);
            yield return CompleteDayAndClaim(session, prefix, slow: false);
            Assert.That(session.State.Day, Is.EqualTo(day + 1));
            var dayCommands = commits.Skip(beforeDay).Select(commit => commit.Command.Kind).ToArray();
            Assert.That(dayCommands.Count(kind => kind == MergeCommandType.DeliverOrder),
                Is.EqualTo(session.Rules.Days[day - 1].OrderIds.Count), "当天每个订单交付一次");
            Assert.That(dayCommands.Count(kind => kind == MergeCommandType.ClaimDayReward), Is.EqualTo(1));
            yield return WaitFor(() => confirmed == commits.Count, "交付订单和领取日奖励全部得到服务器确认", 60);
            Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
                { MergeCommandType.DeliverOrder, MergeCommandType.ClaimDayReward }), "交付和领取指令都发到了服务器");
            Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                "服务器确认的交付与换天事件和本地预测逐条相同");
            AssertServerMatchesPrediction(session, confirmedState, "服务器确认后的状态（含经营日和订单）与本地预测相同");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
            Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));
            yield return Capture($"{prefix}-day-synced");
        }
        finally
        {
            Release(ref releaseFirstConfirmation);
            MessageLogger.OnSendMessage -= OnSend;
            MessageLogger.OnReceiveMessage -= OnReceive;
            Application.logMessageReceived -= OnLog;
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardChanged(OnChanged);
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardRestored(OnRestored);
            Time.timeScale = savedTimeScale;
            GameClient.Instance.EnableLogMessage = savedLogging;
            replacement?.Dispose();
            config.AuthenticationAddress = savedAddress;
            config.AuthenticationPort = savedPort;
            auth.Token = savedToken;
            login.OnRoleLogout();
            login.CurServerInfo = savedServer;
            typeof(GameModule).GetMethod("ResetOnlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null); // redline-ok: 反射只用于重置联机会话夹具，不用于断言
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

    private static IMergeBoardSession OnlineSession() => (IMergeBoardSession)typeof(GameModule)
        .GetProperty("OnlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null); // redline-ok: 反射只用于取得被测联机会话，不用于断言

    /// <summary>
    /// 全部指令确认后，服务器回包里的快照和客户端的预测是同一个状态：逐项比较玩法状态查询能看到的全部内容。
    /// 客户端自己也核对摘要，对不上会丢弃本地操作并提示重做。
    /// </summary>
    private static void AssertServerMatchesPrediction(IMergeBoardSession session, byte[] confirmedState, string because)
    {
        Assert.That(confirmedState, Is.Not.Null, "收到过服务器确认");
        var server = MergeGame.Restore(session.Rules, confirmedState).State;
        var local = session.State;
        Assert.That(server.Cells, Is.EqualTo(local.Cells), because);
        Assert.That(server.States, Is.EqualTo(local.States), because);
        Assert.That(server.RewardDepot, Is.EqualTo(local.RewardDepot), because);
        Assert.That(server.Backpack, Is.EqualTo(local.Backpack), because);
        Assert.That(server.OrderDone, Is.EqualTo(local.OrderDone), because);
        Assert.That(server.DayRewardReady, Is.EqualTo(local.DayRewardReady), because);
        Assert.That(
            (server.LogicalTime, server.Day, server.Stamina, server.Gold, server.Diamond, server.StaminaAnchor,
                server.BubbleReleaseCount, server.SkipChargeCount, server.BackpackCapacity, server.UndoPiece,
                server.UndoCell, server.UndoGold),
            Is.EqualTo((local.LogicalTime, local.Day, local.Stamina, local.Gold, local.Diamond, local.StaminaAnchor,
                local.BubbleReleaseCount, local.SkipChargeCount, local.BackpackCapacity, local.UndoPiece,
                local.UndoCell, local.UndoGold)), because);
        for (int cell = 0; cell < local.Cells.Count; cell++)
        {
            Assert.That(server.BubbleEndTime(cell), Is.EqualTo(local.BubbleEndTime(cell)), $"{because}：格 {cell} 的气泡到期时间");
            Assert.That(server.ChargeEndTime(cell), Is.EqualTo(local.ChargeEndTime(cell)), $"{because}：格 {cell} 的充能结束时间");
        }
        Assert.That(Feedback(), Is.Not.EqualTo(G.R(Texts.RestoredReplay)), "客户端没有因为数据不一致丢弃本地操作");
    }
}
