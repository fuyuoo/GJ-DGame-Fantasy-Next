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
        var batches = new List<(string Branch, (long Sequence, MergeCommandKind Kind, int A, int B)[] Commands, long[] Times)>();
        var confirmedEvents = new List<MergeEvent>();
        var commits = new List<MergeCommitted>();
        void OnCommitted(IMergeBoardSession _, MergeCommitted commit) => commits.Add(commit);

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
                batches.Add((command.Branch,
                    command.Commands.Select(item => (item.Sequence, item.Kind,
                        item.Drag?.Source ?? item.Cell?.Cell ?? item.ClaimReward?.PieceId ?? item.TakeFromBag?.BagIndex ??
                        item.Gm?.PieceId ?? 0, item.Drag?.Target ?? 0)).ToArray(),
                    command.Commands.Select(item => item.LogicalTime).ToArray()));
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
                    confirmedEvents.Add(new MergeEvent((MergeEventKind)item.Kind, item.Source, item.Target, item.Piece, item.Value));
                if (!reconnect && ++confirmations == 1)
                    DelayResponse(session, release => releaseFirstConfirmation = release);
            }
        }

        MessageLogger.OnSendMessage += OnSend;
        MessageLogger.OnReceiveMessage += OnReceive;
        Application.logMessageReceived += OnLog;
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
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
            Assert.That(ConfirmedSequence(), Is.Zero);
            yield return Click(Find("m_btnOnlineMerge"));
            yield return WaitFor(() => GameObject.Find("MergeCell0") != null, "读取权威初始棋盘");
            var session = (IMergeBoardSession)OnlineSession();
            var opening = session.State;
            Assert.That(opening.Cells, Is.EqualTo(InitialBoard()));
            Assert.That(Math.Abs(opening.LogicalTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds()), Is.LessThan(120),
                "开局逻辑时间是服务器下发的 Unix 秒");
            AssertBoard(opening);
            AssertTopBar(opening);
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
                yield return WaitFor(() => ConfirmedSequence() == 2, "自动重连并批量补发两条指令");
                Assert.That(recoveries, Is.EqualTo(2));
                Assert.That(authentications, Is.EqualTo(2), "过期凭证触发静默重新认证");
                Assert.That(batches, Has.Count.EqualTo(1));
                Assert.That(batches[0].Branch, Is.Not.EqualTo(previousBranch));
                Assert.That(batches[0].Commands, Is.EqualTo(new[]
                    { (1L, MergeCommandKind.Drag, first.Source, first.Target), (2L, MergeCommandKind.Drag, second.Source, second.Target) }));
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
                Assert.That(ConfirmedSequence(), Is.Zero);
                yield return WaitFor(() => Feedback().Contains("操作尚未确认"), "确认超时后可以重试");
                yield return Click(Find("RetryMergeSync"));
                yield return WaitFor(() => ConfirmedSequence() == 2, "原序号重试成功");
                Assert.That(batches[1].Branch, Is.EqualTo(batches[0].Branch));
                Assert.That(batches[0].Commands, Is.EqualTo(new[] { (1L, MergeCommandKind.Drag, first.Source, first.Target) }));
                Assert.That(batches[1].Commands, Is.EqualTo(new[]
                    { (1L, MergeCommandKind.Drag, first.Source, first.Target), (2L, MergeCommandKind.Drag, second.Source, second.Target) }));
                Assert.That(confirmedEvents, Is.EqualTo(commits[0].Events.Concat(commits[0].Events).Concat(commits[1].Events)),
                    "重发的首条返回同一份事件，服务器确认的事件与本地预测逐条相同");
            }
            Assert.That(commits, Has.Count.EqualTo(2));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            var confirmedState = ReadSessionGame("m_confirmed").State;
            Assert.That(confirmedState.Cells, Is.EqualTo(session.State.Cells));
            Assert.That(confirmedState.States, Is.EqualTo(session.State.States));
            Assert.That(confirmedState.LogicalTime, Is.EqualTo(session.State.LogicalTime));
            Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));

            // 生产：在线直接做；断网续玩先断开，操作留在本地，重连后一批补发。
            // 正式配置下合成出手动发射器，点击产出直到有一对能合成，再合成一次。
            int duplicated = confirmedEvents.Count - commits.Sum(commit => commit.Events.Length);
            if (reconnect)
            {
                GameClient.Instance.Disconnect();
                Assert.That(Feedback(), Does.Contain("断网续玩"));
            }
            for (int i = 0; i < 4 && FirstManualEmitter(session) < 0; i++)
            {
                var pair = FirstMerge(session, halfMaskTarget: true);
                Assert.That(pair, Is.Not.Null, "正式棋盘能合成出手动发射器");
                yield return Drag(pair.Value.Source, pair.Value.Target);
                if (reconnect && i == 0)
                    Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的指令留在本地等待补发");
                yield return WaitForPresentation(session);
            }
            int emitter = FirstManualEmitter(session);
            Assert.That(emitter, Is.GreaterThanOrEqualTo(0), "正式棋盘能合成出手动发射器");
            int beforeTaps = commits.Count;
            int stamina = session.State.Stamina;
            for (int i = 0; i < 12 && FirstMerge(session, halfMaskTarget: false) == null; i++)
                yield return Tap(emitter);
            int outputs = commits.Skip(beforeTaps).Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter);
            Assert.That(outputs, Is.GreaterThanOrEqualTo(2), "发射器至少产出两次");
            Assert.That(session.State.Stamina, Is.EqualTo(stamina - outputs * session.Rules.Settings.EmitterStaminaCost));
            Assert.That(Shown("EnergyValue"), Is.EqualTo(session.State.Stamina.ToString()), "花掉的体力立即扣");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            var produced = FirstMerge(session, halfMaskTarget: false).Value;
            int result = session.Rules.Pieces[session.State.Cells[produced.Source]].MergeResultId;
            yield return Drag(produced.Source, produced.Target);
            Assert.That(session.State.Cells[produced.Target], Is.EqualTo(result), "产出的棋子合成下一级");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            yield return Capture(reconnect ? "offline-continue-produced-merged" : "online-produced-merged");
            yield return WaitFor(() => ConfirmedSequence() == commits.Count, "生产指令全部得到服务器确认", 60);
            Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind),
                Does.Contain(MergeCommandKind.TapEmitter), "点击发射器的指令发到了服务器");
            Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                "服务器确认的产出与合成事件和本地预测逐条相同");
            Assert.That(ReadSessionGame("m_confirmed").SaveState(), Is.EqualTo(ReadSessionGame("m_prediction").SaveState()),
                "服务器确认后的完整状态（含发射器次数和掉落袋）与本地预测逐字节相同");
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
            Assert.That(Find("PopByDiamond").GetComponentInChildren<Text>().text, Is.EqualTo(PriceLabel(releasePrice, 51000017)));
            if (!reconnect)
                Assert.That(Feedback(), Is.EqualTo(G.R(51000015)), "气泡的说明是来源的固定文案");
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
                resource.SubType, resource.ResourceValue)), "收取的资源按棋子表入账");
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
            yield return WaitFor(() => ConfirmedSequence() == commits.Count, "GM 生成与气泡、收取、领取指令全部得到服务器确认", 60);
            Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
            {
                MergeCommandKind.GmPutPiece, MergeCommandKind.ReleaseBubble, MergeCommandKind.CollectResource,
                MergeCommandKind.GmStoreReward, MergeCommandKind.ClaimReward
            }), "GM 生成和后续指令都发到了服务器");
            Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                "服务器按同一套规则结算 GM 生成：确认的事件和本地预测逐条相同");
            Assert.That(ReadSessionGame("m_confirmed").SaveState(), Is.EqualTo(ReadSessionGame("m_prediction").SaveState()),
                "服务器确认后的完整状态与本地预测逐字节相同");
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
                Assert.That(Feedback(), Is.EqualTo(G.R(51000022, sellable.SellPrice)));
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
            yield return WaitFor(() => ConfirmedSequence() == commits.Count, "出售、撤销、入包、扩容、出包全部得到服务器确认", 60);
            Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
            {
                MergeCommandKind.Sell, MergeCommandKind.Undo, MergeCommandKind.StoreToBag, MergeCommandKind.ExpandBag,
                MergeCommandKind.TakeFromBag
            }), "处置与背包指令都发到了服务器");
            Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
                "服务器确认的处置与背包事件和本地预测逐条相同");
            Assert.That(ReadSessionGame("m_confirmed").SaveState(), Is.EqualTo(ReadSessionGame("m_prediction").SaveState()),
                "服务器确认后的完整状态（含背包和撤销记录）与本地预测逐字节相同");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(Feedback(), Does.Not.Contain("待同步").And.Not.Contain("尚未确认"));
        }
        finally
        {
            Release(ref releaseFirstConfirmation);
            MessageLogger.OnSendMessage -= OnSend;
            MessageLogger.OnReceiveMessage -= OnReceive;
            Application.logMessageReceived -= OnLog;
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            Time.timeScale = savedTimeScale;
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

    private static object OnlineSession() => typeof(GameModule)
        .GetProperty("OnlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

    private static object ReadSessionField(string name)
    {
        var session = OnlineSession();
        return session.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
    }

    private static long ConfirmedSequence() => (long)ReadSessionField("m_confirmedSequence");

    private static MergeGame ReadSessionGame(string name) => (MergeGame)ReadSessionField(name);
}
