using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using static OfflineMergeBoardTests;

/// <summary>
/// 内测客户端（受控注入 InviteOnly）对回环 Fantasy：受邀账号由夹具在回环服务端预置；真实云端的拒绝由服务端 Run-Invite 和云端联测验证。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>
    /// 「本次登录续玩」：不发注册；口令错误只提示账号或密码错误；取消后迟到的认证不打开旧角色；首次同步失败可重试，同步成功才进棋盘；
    /// 断线补发；口令和授权不进本地档和日志；强退重登与 GM 清空后都读回云端已确认的进度。
    /// </summary>
    [UnityTest]
    public IEnumerator InviteLoginSyncsTheInvitedAccountWithoutKeepingCredentials() => Run(PlayOnline(SyncInvitedAccount));

    private static IEnumerator SyncInvitedAccount(OnlineFixture online)
    {
        yield return online.EnterInviteMode();
        int requests = online.AuthRequests;
        LoginNetMgr.Instance.RegisterRequest(online.Username, online.Password).Coroutine();
        yield return null;
        Assert.That(online.AuthRequests, Is.EqualTo(requests), "内测客户端不发注册");

        yield return Click(Find("m_btnOpenLogin"));
        Assert.That(Exists("m_btnRegister"), Is.False, "内测表单没有注册");
        var account = Find("m_inputAccount").GetComponent<InputField>();
        var password = Find("m_inputPassword").GetComponent<InputField>();
        account.text = online.Username;
        password.text = Guid.NewGuid().ToString("N");
        yield return Click(Find("m_btnLogin"));
        yield return WaitFor(() => TipText() == G.R(Texts.WrongAccount), "口令错误只提示账号或密码错误", 5);
        Assert.That(Exists("m_btnStartGame"), Is.False);
        yield return WaitFor(() => TipText() == null, "提示消失", 4);

        password.text = online.Password;
        online.HoldAccountRequest = true;
        yield return Click(Find("m_btnLogin"));
        yield return WaitFor(() => online.HeldAccount != null, "暂扣受邀账号的认证回包");
        yield return Click(Find("m_btnCloseAccount"));
        Release(ref online.HeldAccount);
        yield return null;
        Assert.That(Exists("m_btnStartGame"), Is.False, "取消后迟到的认证不打开旧角色");
        Assert.That(online.LoginData.Token, Is.Null);
        online.HoldAccountRequest = false;

        yield return Click(Find("m_btnOpenLogin"));
        account.text = online.Username;
        password.text = online.Password;
        yield return Click(Find("m_btnLogin"));
        yield return WaitFor(() => Exists("m_btnStartGame") && !Exists(nameof(WaitingUI)) && TipText() == null, "受邀账号认证成功");
        online.WrongVersion = true;
        Find("m_toggleUserPrivacy").GetComponent<Toggle>().isOn = true;
        yield return Click(Find("m_btnStartGame"));
        yield return WaitFor(() => online.Mismatch && !GameClient.Instance.IsStatusEnter, "首次同步失败");
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null, "同步失败不开放操作");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
        online.WrongVersion = false;
        yield return Click(Find("m_btnStartGame"));
        yield return online.EnterBoard();
        var session = online.BoardSession;
        yield return MergeNext(session);
        yield return online.AssertConfirmedAsPredicted("受邀账号合成");
        yield return CaptureSettled("invite-online-board");

        // 临时掉线照原有续玩路径：断开时的操作留在本地，重连后补发确认。
        online.HoldOffline();
        yield return MergeNext(session);
        Assert.That(session.PendingCount, Is.Positive, "掉线期间的操作待同步");
        online.Net.GoOnline();
        yield return WaitFor(() => online.Confirmed == online.Commits.Count && session.PendingCount == 0, "重连后补发并确认", 30);
        AssertServerMatchesPrediction(session, online.ConfirmedState, "断线补发后的棋盘");

        Assert.That(typeof(QuickAuthSaveData).GetFields().Select(field => field.Name), Is.EqualTo(new[] { "Uid" }),
            "本地档只有账号名，没有口令和授权");
        Assert.That(online.Auth.Uid, Is.Not.EqualTo(online.Password));
        Assert.That(online.PasswordLogs, Is.Zero, "测试口令没有进入日志");

        // 强退重登：读回云端已确认的进度。
        LoginNetMgr.Instance.ReturnToLogin();
        yield return WaitFor(() => Exists("m_btnOpenLogin"), "退出回到登录页");
        Assert.That(online.LoginData.Token, Is.Null, "退出后不留旧授权");
        Assert.That(Exists("m_btnStartGame"), Is.False);
        yield return online.SignIn();
        yield return WaitFor(() => Exists("MergeCell0"), "原账号重新登录");
        var next = OnlineSession();
        yield return OpenBoard(next);
        AssertServerMatchesPrediction(next, online.ConfirmedState, "重登读到云端已确认的进度");

        // GM 清空只动本地档，不影响云端进度。
        LoginNetMgr.Instance.ReturnToLogin();
        yield return WaitFor(() => Exists("m_btnOpenLogin") && Exists("m_btnGm"), "回到登录页");
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            yield return OpenGmBoard(Find("m_btnGm"));
            var gm = GameModule.OfflineMergeBoard;
            yield return MergeNext(gm);
            yield return Click(Find("m_btnSave"));
            yield return Click(Find("m_btnClear"));
            yield return Click(Find("m_btnClear"));
            Assert.That(File.Exists(GmSlot(slot, gm.Rules)), Is.False, "GM 确认清空");
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists(nameof(GmMergeBoardUI)) && Exists("m_btnOpenLogin"), "GM 返回登录页");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
        yield return online.SignIn();
        yield return WaitFor(() => Exists("MergeCell0"), "GM 清空后重新登录");
        next = OnlineSession();
        yield return OpenBoard(next);
        AssertServerMatchesPrediction(next, online.ConfirmedState, "GM 清空不影响云端进度");
        Assert.That(online.PasswordLogs, Is.Zero, "测试口令没有进入日志");
    }

    /// <summary>「内测禁用在线 GM」：在线棋盘没有触屏 GM 入口；快捷键打开的面板、直接分发和直接提交都不能往确认账本加 GM 指令。</summary>
    [UnityTest]
    public IEnumerator InviteLoginOnlineBoardRejectsGmFromTouchShortcutAndDispatch() => Run(PlayOnline(RejectOnlineGm));

    private static IEnumerator RejectOnlineGm(OnlineFixture online)
    {
        yield return online.EnterInviteMode();
        yield return online.StartLogin();
        yield return online.EnterBoard();
        var session = online.BoardSession;
        Assert.That(Exists("m_btnBoardGm"), Is.False, "在线棋盘没有触屏 GM 入口");
        var cells = session.State.Cells.ToArray();
        var depot = session.State.RewardDepot.ToArray();
        int commits = online.Commits.Count;
        int sent = online.Sent.Count;
        int batches = online.Batches.Count;
        var put = TbGmConfig.DataList.First(row => row.GmOrder == "merge_put" && row.Num == 0);
        var store = TbGmConfig.DataList.First(row => row.GmOrder == "merge_store");
        var stars = TbGmConfig.DataList.First(row => row.GmOrder == "merge_assist");

        // F9 / F1 快捷键执行的就是打开 GM 面板。
        foreach (var row in new[] { put, store, stars })
        {
            GameModule.UIModule.ShowWindowAsync<GMPanel>();
            yield return WaitFor(() => Exists(nameof(GMPanel)), "快捷键打开 GM 面板");
            ClickButton(QuickGmButtons().Single(button => button.GetComponentInChildren<Text>().text == row.GmDesc));
            yield return WaitFor(() => !Exists(nameof(GMPanel)), row.GmDesc + "：执行后关闭面板");
        }
        ClientGM.Instance.HandleClientGm($"merge_put {put.OrderID}");
        ClientGM.Instance.HandleClientGm($"merge_store {store.OrderID}");
        ClientGM.Instance.HandleClientGm($"merge_assist {stars.OrderID}");
        foreach (var command in new[] { MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, put.OrderID, 0),
                     MergeCommand.GmStoreReward(store.OrderID), MergeCommand.GmAddAssistStars(stars.OrderID) })
        {
            Assert.That(session.TrySubmit(command, out var rejection), Is.True);
            Assert.That(rejection, Is.EqualTo(MergeRejection.GmNotAllowed), "预测前拒绝 GM 指令");
        }
        float until = Time.realtimeSinceStartup + 2;
        while (Time.realtimeSinceStartup < until)
            yield return null;
        Assert.That(session.State.Cells, Is.EqualTo(cells), "棋盘不变");
        Assert.That(session.State.RewardDepot, Is.EqualTo(depot), "临时仓不变");
        Assert.That(session.PendingCount, Is.Zero, "待确认数不变");
        Assert.That(online.Commits, Has.Count.EqualTo(commits));
        Assert.That(online.Sent, Has.Count.EqualTo(sent), "没有上行 GM 指令");
        Assert.That(online.Batches, Has.Count.EqualTo(batches), "上行批次不变");
        AssertBoard(session.State);
    }

    /// <summary>
    /// 受控服务响应模拟撤销邀请：断网积压后重连被 Gate 和认证明确拒绝，或在线批次被回未认证后重连被拒，
    /// 都停止重连、清除授权、丢弃积压并终止预测，提示后回到登录页。临时掉线的续玩路径见上一用例与 ReconnectResends…。
    /// </summary>
    [UnityTest]
    public IEnumerator InviteLoginRevocationStopsReconnectAndReturnsToLogin() => Run(PlayOnline(StopOnRevocation));

    private static IEnumerator StopOnRevocation(OnlineFixture online)
    {
        yield return online.EnterInviteMode();
        yield return online.StartLogin();
        yield return online.EnterBoard();
        var session = online.BoardSession;
        yield return MergeNext(session);
        yield return online.AssertConfirmedAsPredicted("撤销前的合成");

        // 断网积压后被拒。
        online.Revoked = true;
        int sent = online.Sent.Count;
        online.HoldOffline();
        yield return MergeNext(session);
        Assert.That(session.PendingCount, Is.Positive, "断网期间有积压");
        yield return WaitFor(() => BacklogFiles(online).Length == 1, "积压存到本机", 2);
        online.Net.GoOnline();
        yield return ExpectRejected(online, session, "断网积压后被拒");
        Assert.That(online.Sent, Has.Count.EqualTo(sent), "积压没有上行");
        Assert.That(BacklogFiles(online), Is.Empty, "撤销后删掉本机文件");

        // 在线批次被回未认证，重连同样被拒。
        online.Revoked = false;
        yield return online.SignIn();
        yield return WaitFor(() => Exists("MergeCell0"), "重新登录");
        session = OnlineSession();
        yield return OpenBoard(session);
        online.Revoked = true;
        yield return MergeNext(session);
        yield return ExpectRejected(online, session, "在线批次被拒");
    }

    private static IEnumerator ExpectRejected(OnlineFixture online, IMergeBoardSession session, string what)
    {
        LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(G.R(Texts.LoginExpired))));
        yield return WaitFor(() => Exists("m_btnOpenLogin") && GameModule.UIModule.GetWindow<MergeBoardUI>() == null &&
                                   TipText() == G.R(Texts.LoginExpired), $"{what}：提示后回到登录页", 30);
        yield return CaptureSettled("invite-revoked-login");
        Assert.That(session.PendingCount, Is.Zero, $"{what}：积压随会话丢弃");
        Assert.That(session.CanSubmit, Is.False, $"{what}：不再继续预测");
        Assert.That(online.LoginData.Token, Is.Null, $"{what}：清除授权");
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        Assert.That(Exists("m_btnStartGame"), Is.False);
        int gates = online.GateLogins;
        int auths = online.AuthRequests;
        float until = Time.realtimeSinceStartup + 8;
        while (Time.realtimeSinceStartup < until)
            yield return null;
        Assert.That(online.GateLogins, Is.EqualTo(gates), $"{what}：停止重连 Gate");
        Assert.That(online.AuthRequests, Is.EqualTo(auths), $"{what}：不再重新认证");
        Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
    }

    /// <summary>等棋盘空闲后做下一对可合成的合成，等表现播完。</summary>
    private static IEnumerator MergeNext(IMergeBoardSession session)
    {
        yield return WaitForIdle();
        var pair = FirstMergeablePair(session);
        yield return Drag(pair.Source, pair.Target);
        Assert.That(session.State.Cells[pair.Target], Is.EqualTo(pair.Result));
        yield return WaitForPresentation(session);
    }
}
