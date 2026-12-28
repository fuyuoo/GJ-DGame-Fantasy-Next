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

public sealed partial class OnlineMergeBoardTests
{
    [UnityTest]
    public IEnumerator LoginFixtureRestoresEmptyFormAfterBoardAndServerPicker() => Run(CheckLoginIsolation());

    private static IEnumerator CheckLoginIsolation()
    {
        yield return PlayOnline(online => online.Login());
        yield return PlayOnline(InterruptServerPicker);
        yield return PlayOnline(RejectEmptyCredentials);
    }

    private static IEnumerator InterruptServerPicker(OnlineFixture online)
    {
        Assert.That(online.LoginData.IsAgreeUserPrivacy, Is.False);
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        yield return RegisterThroughForm();
        Assert.That(Find("m_toggleUserPrivacy").GetComponent<Toggle>().isOn, Is.False);
        yield return Click(Find("m_btnSelectServer"));
        yield return WaitFor(() => Exists("m_scrollRightScroll"), "在选服弹窗中结束本轮");
    }

    [UnityTest]
    public IEnumerator LoginFormRejectsEmptyCredentials() => Run(PlayOnline(RejectEmptyCredentials));

    private static IEnumerator RejectEmptyCredentials(OnlineFixture online)
    {
        Assert.That(GameModule.UIModule.GetWindow<SelectServerUI>(), Is.Null);
        Assert.That(GameModule.UIModule.GetWindow<ComTipsUI>(), Is.Null);
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        Assert.That(online.LoginData.ServerInfoList, Is.Empty);
        Assert.That(string.IsNullOrEmpty(online.LoginData.Token), Is.True);
        yield return Click(Find("m_btnOpenLogin"));
        foreach (string field in new[] { "m_inputAccount", "m_inputPassword" })
            Assert.That(string.IsNullOrEmpty(Find(field).GetComponent<InputField>().text), Is.True);
        foreach (var button in new[] { "m_btnRegister", "m_btnLogin" })
        {
            yield return Click(Find(button));
            yield return WaitFor(() => TipText() == G.R(1010), button + " 提示补齐输入", 3);
            Assert.That(Exists("m_goAccountNode"), Is.True);
            Assert.That(online.AuthRequests, Is.Zero, "空输入不提交");
            yield return WaitForTipGone();
        }
    }

    [UnityTest]
    public IEnumerator LoginCancellationIgnoresLateRepliesAndAllowsRetry() => Run(PlayOnline(CancelAccountRequest));

    private static IEnumerator CancelAccountRequest(OnlineFixture online)
    {
        yield return Click(Find("m_btnOpenLogin"));
        var account = Find("m_inputAccount").GetComponent<InputField>();
        string name = Guid.NewGuid().ToString("N").Substring(0, 20);
        account.text = name;
        Find("m_inputPassword").GetComponent<InputField>().text = Guid.NewGuid().ToString("N");
        online.HoldAccountRequest = true;
        yield return Click(Find("m_btnRegister"));
        yield return WaitFor(() => online.HeldAccount != null, "暂扣注册响应");
        yield return Click(Find("m_btnLogin"));
        Assert.That(online.AuthRequests, Is.EqualTo(1), "注册未结束时不能交叉提交登录");
        yield return Click(Find("m_btnCloseAccount"));
        Release(ref online.HeldAccount);
        yield return null;
        Assert.That(TipText(), Is.Null, "取消后不弹出旧注册结果");
        yield return Click(Find("m_btnOpenLogin"));
        yield return Click(Find("m_btnLogin"));
        yield return WaitFor(() => online.HeldAccount != null, "暂扣成功认证");
        account.text = Guid.NewGuid().ToString("N").Substring(0, 20);
        yield return Click(Find("m_btnLogin"));
        yield return Click(Find("m_btnRegister"));
        Assert.That(online.AuthRequests, Is.EqualTo(2), "认证中重复登录或注册不再提交");
        Assert.That(online.Auth.Uid == name, Is.True, "未提交的输入不覆盖已保存账号");
        yield return Click(Find("m_btnCloseAccount"));
        Assert.That(Exists("m_btnOpenLogin"), Is.True);
        Assert.That(online.LoginData.ServerInfoList, Is.Empty);
        Assert.That(string.IsNullOrEmpty(online.LoginData.Token), Is.True);
        online.LateAccount = online.HeldAccount;
        online.HeldAccount = null;
        yield return Click(Find("m_btnOpenLogin"));
        account.text = name;
        yield return Click(Find("m_btnLogin"));
        yield return WaitFor(() => online.HeldAccount != null, "重开表单后重新认证");
        Release(ref online.LateAccount);
        yield return null;
        Assert.That(Exists("m_goAccountNode"), Is.True);
        Assert.That(Exists("m_btnStartGame"), Is.False);
        Assert.That(online.LoginData.ServerInfoList, Is.Empty);
        Assert.That(string.IsNullOrEmpty(online.LoginData.Token), Is.True);
        yield return Click(Find("m_btnRegister"));
        Assert.That(online.AuthRequests, Is.EqualTo(3), "旧回包不能解锁新一轮提交");
        Release(ref online.HeldAccount);
        yield return WaitFor(() => Exists("m_btnStartGame"), "新认证正常生效");
        Assert.That(online.LoginData.ServerInfoList, Is.Not.Empty);
    }

    [UnityTest]
    public IEnumerator LoginFormRegistersAndRetriesAfterFailure() => Run(PlayOnline(RegisterAndRetry));

    private static IEnumerator RegisterAndRetry(OnlineFixture online)
    {
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            GameModule.LocalizationModule.SetLanguage(LocalAreaType.EN);
            yield return Click(Find("m_btnOpenLogin"));
            var account = Find("m_inputAccount").GetComponent<InputField>();
            var password = Find("m_inputPassword").GetComponent<InputField>();
            string secret = Guid.NewGuid().ToString("N");
            account.text = Guid.NewGuid().ToString("N").Substring(0, 20);
            password.text = secret;
            yield return null;
            Assert.That(password.textComponent.text.Length, Is.Positive);
            Assert.That(password.textComponent.text.All(c => c == password.asteriskChar), Is.True, "密码显示为掩码");

            yield return Click(Find("m_btnRegister"));
            yield return WaitFor(() => TipText() == G.R(1014), "注册成功提示使用当前语言", 5);
            Assert.That(Exists("m_goAccountNode"), Is.True);
            yield return Click(Find("m_btnRegister"));
            yield return WaitFor(() => TipText() == G.R(1001), "重复注册有反馈", 5);
            password.text = Guid.NewGuid().ToString("N");
            yield return Click(Find("m_btnLogin"));
            yield return WaitFor(() => TipText() == G.R(Texts.WrongAccount), "错误密码提示账号或密码错误", 5);
            Assert.That(Exists("m_btnStartGame"), Is.False);
            Assert.That(password.isActiveAndEnabled && password.IsInteractable(), Is.True);
            password.text = secret;
            yield return Click(Find("m_btnLogin"));
            yield return WaitFor(() => Exists("m_btnStartGame"), "更正密码后继续登录");
            Assert.That(online.Authentications, Is.EqualTo(1));
            Assert.That(Exists("m_goAccountNode"), Is.False);
            online.LoginData.Token = null;
            Find("m_toggleUserPrivacy").GetComponent<Toggle>().SetIsOnWithoutNotify(true);
            yield return Click(Find("m_btnStartGame"));
            Assert.That(Exists("m_goAccountNode"), Is.False, "认证失效不自动展开表单");
            Assert.That(online.GateLogins, Is.Zero);
            yield return WaitFor(() => TipText() == G.R(51000235), "提示重新登录", 3);
            yield return Click(Find("m_btnUser"));
            Assert.That(Exists("m_goAccountNode"), Is.True);
            yield return Click(Find("m_btnCloseAccount"));
            Assert.That(Exists("m_goAccountNode"), Is.False);
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    [UnityTest]
    public IEnumerator LoginRequiresConsentAndEntersFromAllServers() => Run(PlayOnline(LoginFromForm));

    private static IEnumerator LoginFromForm(OnlineFixture online)
    {
        yield return RegisterThroughForm();
        Assert.That(online.LoginData.RecentServerRoleInfoList.Count, Is.Zero);
        var agreement = Find("m_toggleUserPrivacy").GetComponent<Toggle>();
        agreement.isOn = false;
        yield return TapLoginControl(Find("m_btnStartGame"));
        yield return WaitFor(() => TipText() == G.R(51000233), "未同意协议时提示", 3);
        Assert.That(online.GateLogins, Is.Zero);
        yield return WaitForTipGone();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                Assert.That(Shown("m_textStartGame"), Is.EqualTo(G.R(10000027)));
                Assert.That(Shown("m_textSwitchAccount"), Is.EqualTo(G.R(51000217)));
                yield return CaptureSettled("login-ready-" + locale);
                foreach (var (button, id) in new[] { ("m_btnNoticeOrigin", 51000218), ("m_btnAgeTips", 51000219),
                             ("m_btnUserAgreement", 51000230), ("m_btnUserPrivacy", 51000232) })
                {
                    // 公告按钮先展开内测演练公告，原公告从公告面板进入。
                    if (button == "m_btnNoticeOrigin")
                        yield return TapLoginControl(Find("m_btnNotify"));
                    yield return TapLoginControl(Find(button));
                    yield return WaitFor(() => Exists("m_textContent") && Shown("m_textContent") == G.R(id), button);
                    yield return WaitFor(() => PlayingAnimations().Length == 0, "弹窗展开", 3);
                    Assert.That(Shown("m_textTitle"), Is.EqualTo(G.R(id)));
                    if (id == 51000230)
                        yield return CaptureSettled("login-agreement-" + locale);
                    yield return TapLoginControl(Find("m_btnClose"));
                    yield return WaitFor(() => !Exists("m_textContent"), "回到登录页");
                    if (button == "m_btnNoticeOrigin")
                        yield return TapLoginControl(Find("m_btnCloseNotice"));
                    Assert.That(agreement.isOn, Is.False, "阅读不代表同意");
                }
                yield return TapLoginControl(agreement.gameObject);
                Assert.That(online.LoginData.IsAgreeUserPrivacy, Is.True);
                online.LoginData.CurServerInfo = null;
                yield return TapLoginControl(Find("m_btnStartGame"));
                yield return WaitFor(() => Exists("m_scrollRightScroll"), "未选服打开全部区服");
                Assert.That(online.GateLogins, Is.Zero);
                Assert.That(Shown("m_textSelectedText"), Is.EqualTo(G.R(51000222)));
                var server = online.LoginData.ServerInfoList.First();
                yield return CaptureSettled("login-servers-" + locale);
                yield return ChooseServer("m_scrollRightScroll", server);
                if (locale == LocalAreaType.CN)
                    yield return TapLoginControl(agreement.gameObject);
            }
            yield return TapLoginControl(Find("m_btnStartGame"));
            yield return online.EnterBoard();
            Assert.That(online.GateLogins, Is.EqualTo(1));
            yield return CaptureSettled("login-form-board");
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    private static IEnumerator ChooseServer(string list, CSServerInfo server)
    {
        var label = Find(list).GetComponentsInChildren<Text>().Single(t => t.text == server.Name);
        yield return TapLoginControl(label.GetComponentInParent<Button>().gameObject);
        yield return WaitFor(() => !Exists(list), "选服后返回登录页", 3);
        Assert.That(Shown("m_textServer"), Is.EqualTo(server.Name));
        Assert.That(LoginDataMgr.Instance.CurServerInfo.ServerID, Is.EqualTo(server.ServerID));
    }

    [UnityTest]
    public IEnumerator LoginSwitchClearsAuthorizationEvenOnCancelOrFailure() => Run(PlayOnline(SwitchAccount));

    private static IEnumerator RegisterThroughForm()
    {
        yield return Click(Find("m_btnOpenLogin"));
        Find("m_inputAccount").GetComponent<InputField>().text = Guid.NewGuid().ToString("N").Substring(0, 20);
        Find("m_inputPassword").GetComponent<InputField>().text = Guid.NewGuid().ToString("N");
        yield return Click(Find("m_btnRegister"));
        yield return WaitFor(() => TipText() == G.R(1014), "隔离账号注册完成", 5);
        yield return Click(Find("m_btnLogin"));
        yield return WaitFor(() => Exists("m_btnStartGame") && !Exists(nameof(WaitingUI)) && TipText() == null, "认证成功");
        Assert.That(Exists("m_goAccountNode"), Is.False);
    }

    private static IEnumerator SwitchAccount(OnlineFixture online)
    {
        yield return RegisterThroughForm();
        int serverCount = online.LoginData.ServerInfoList.Count;
        Assert.That(serverCount, Is.Positive);
        online.WrongVersion = true;
        Find("m_toggleUserPrivacy").GetComponent<Toggle>().isOn = true;
        yield return Click(Find("m_btnStartGame"));
        yield return WaitFor(() => online.Mismatch && !GameClient.Instance.IsStatusEnter, "首次同步失败后允许切号");
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        Assert.That(online.FuncQueries, Is.Zero);
        Assert.That(online.GateLogins, Is.EqualTo(1));
        yield return Click(Find("m_btnUser"));
        Assert.That(online.LoginData.ServerInfoList.Count, Is.Zero);
        Assert.That(online.LoginData.CurServerInfo.ServerID, Is.Zero);
        Assert.That(string.IsNullOrEmpty(online.LoginData.Token), Is.True);
        yield return Click(Find("m_btnCloseAccount"));
        Assert.That(Exists("m_btnStartGame") || Exists("m_btnUser"), Is.False);
        Assert.That(DataCenterSys.Instance.CurRoleID, Is.Zero);
        yield return Click(Find("m_btnOpenLogin"));
        Find("m_inputAccount").GetComponent<InputField>().text = Guid.NewGuid().ToString("N").Substring(0, 20);
        Find("m_inputPassword").GetComponent<InputField>().text = Guid.NewGuid().ToString("N");
        yield return Click(Find("m_btnLogin"));
        yield return WaitFor(() => TipText() == G.R(Texts.WrongAccount), "未注册账号与错误密码同一提示", 5);
        Assert.That(string.IsNullOrEmpty(online.LoginData.Token), Is.True);
        yield return Click(Find("m_btnCloseAccount"));
        Assert.That(Exists("m_btnStartGame") || Exists("m_btnSelectServer"), Is.False);
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        Assert.That(online.GateLogins, Is.EqualTo(1), "失败与取消不能重进旧区服");
        yield return RegisterThroughForm();
        Assert.That(online.LoginData.ServerInfoList.Count, Is.EqualTo(serverCount));
        Assert.That(online.LoginData.RecentServerRoleInfoList.Count, Is.Zero);
        Assert.That(online.Authentications, Is.EqualTo(2));
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null, "新号同步前无旧角色");
        online.WrongVersion = false;
        yield return Click(Find("m_btnStartGame"));
        yield return online.EnterBoard();
        Assert.That(DataCenterSys.Instance.CurRoleID, Is.Positive);
    }

    [UnityTest]
    public IEnumerator LoginOpeningWaitsForItsOwnReplyWithAnotherRpcPending() => Run(PlayOnline(OverlapOpening));

    private static IEnumerator OverlapOpening(OnlineFixture online)
    {
        online.HoldOpening = true;
        online.OverlapQuery = true;
        yield return online.StartLogin();
        yield return WaitFor(() => online.HeldOpening != null && online.HeldQuery != null, "分别暂扣功能查询和首次快照");
        Release(ref online.HeldQuery);
        yield return null;
        Assert.That(Exists("m_btnStartGame"), Is.True);
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
        Release(ref online.HeldOpening);
        yield return online.EnterBoard();
    }

    [UnityTest]
    public IEnumerator LoginOpensOneBoardAfterSyncAndEscOnlyClosesTheBag() => Run(PlayOnline(LoginAndReturn));

    [UnityTest]
    public IEnumerator PlayerCanOpenPredictAndResendTheOnlineBoard() => Run(PlayOnline(OpenPredictAndResend));

    [UnityTest]
    public IEnumerator ReconnectResendsAnOfflineBatchAfterValidatingTheSnapshot() => Run(PlayOnline(ReconnectAndResend));

    [UnityTest]
    public IEnumerator CancelledConnectAndRepeatLoginLeaveNoOldSession() => Run(PlayOnline(CancelConnectAndRepeatLogin));

    /// <summary>新账号只用界面输入、不用 GM 完成第 1 天并领取日奖励（spec #86 Q17）。</summary>
    [UnityTest]
    public IEnumerator PlayerCompletesDayOneByProductionAlone() => Run(PlayOnline(CompleteDayOneByProduction));

    /// <summary>
    /// 联机签名与重登（spec #434，合并原第 2、3、4 天三条）：快进到第 3 天（GM 放棋子、交付、拍照、领取，联机夹具以 Develop 启动、接受 GM），
    /// 经界面签三笔并拍照；服务器确认后重登回到待领结算，成片与笔迹不变、重拍被拒；经界面领取后快进到第 5 天，
    /// 重登后相册四张照片按经营日排列，第 3 天的笔迹字节与签名时一致；服务器没有拒绝，按同一批指令重放的摘要与服务器一致。
    /// </summary>
    [UnityTest]
    public IEnumerator PlayerSignsOnlineAndKeepsTheAlbumAcrossRelogins() => Run(PlayOnline(SignAndKeepTheAlbum));

    private static IEnumerator SignAndKeepTheAlbum(OnlineFixture online)
    {
        yield return online.Login();
        var opening = online.OpeningState;
        var session = online.BoardSession;
        FastForwardTo(session, 3, ForwardStop.AllOrders);
        yield return SkipForwardedPresentation();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_rectSigning"), "跳过到签名板");
        yield return null;
        for (int stroke = 0; stroke < 3; stroke++)
            yield return DrawSigningMark(stroke);
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnShutter"), "带签名取景");
        var original = SignedImage("m_rimgSelfie");
        yield return PressStar("m_btnShutter");
        Assert.That(MergeGame.HasPendingPhoto(session.State), Is.True);
        var signed = session.State.Photos.Last();
        Assert.That(signed.Day, Is.EqualTo(3));
        Assert.That(signed.Ink.Unpack().Select(stroke => stroke.Side), Is.EqualTo(new[] { 0, 0, 1 }), "两笔在左袋、一笔在右袋");
        var ink = signed.Ink.Copy();

        yield return Relogin("待领结算从服务器恢复");
        yield return WaitFor(() => Exists("m_rimgPhotograph"), "重登回到待领结算");
        Assert.That(SignedImage(), Is.EqualTo(original), "成片不变");
        Assert.That(session.State.Photos.Last().Ink.Copy(), Is.EqualTo(ink), "笔迹字节不变");
        Assert.That(session.TrySubmit(MergeCommand.RecordSchedulePhoto(3, signed.Choice, signed.Ink), out var duplicate), Is.True);
        Assert.That(duplicate, Is.EqualTo(MergeRejection.ScheduleNotReady), "当天已有照片，重拍被拒");
        yield return PlayStep(session, MergeCommand.ClaimDayReward());
        Assert.That(session.State.Day, Is.EqualTo(4));

        FastForwardTo(session, 5);
        yield return SkipForwardedPresentation();
        yield return Relogin("四张照片从服务器恢复");
        Assert.That(session.State.Day, Is.EqualTo(5));
        Assert.That(session.State.Photos.Select(photo => photo.Day), Is.EqualTo(new[] { 1, 2, 3, 4 }), "相册按经营日排列");
        Assert.That(session.State.Photos[2].Ink.Copy(), Is.EqualTo(ink), "第 3 天的笔迹字节与签名时一致");
        yield return PressStar("m_btnDay");
        yield return PressStar("m_btnStarAlbum");
        yield return WaitFor(() => AlbumShows(1, 2, 3, 4), "相册四张照片");
        yield return PressAlbum(3);
        Assert.That(SignedImage(), Is.EqualTo(original), "相册第 3 张是签名合影");
        yield return PressStar("m_btnAlbumBack");
        yield return PressStar("m_btnStarAction");

        AssertServerReplays(online, session, opening);

        IEnumerator Relogin(string because)
        {
            yield return ReloginAndCompare(online, because);
            session = OnlineSession();
        }
    }

    /// <summary>等服务器确认完，回登录页用同一账号重登；重登后的棋盘与登出前服务器确认的状态一致。会话换新，之后取 <see cref="OnlineSession"/>。</summary>
    private static IEnumerator ReloginAndCompare(OnlineFixture online, string because)
    {
        yield return WaitFor(() => online.Confirmed == online.Commits.Count && OnlineSession().PendingCount == 0, "等待服务器确认", 60);
        var saved = online.ConfirmedState;
        LoginNetMgr.Instance.ReturnToLogin();
        yield return WaitFor(() => Exists("m_btnOpenLogin"), "返回登录页");
        yield return online.SignIn();
        yield return WaitFor(() => Exists("MergeCell0"), "同账号重新登录");
        var session = OnlineSession();
        yield return OpenBoard(session);
        AssertServerMatchesPrediction(session, saved, because);
    }

    /// <summary>服务器没有拒绝任何指令；从 <paramref name="opening"/> 重放同一批指令，摘要与服务器一致。</summary>
    private static void AssertServerReplays(OnlineFixture online, IMergeBoardSession session, byte[] opening)
    {
        Assert.That(online.Commits.Any(commit => commit.Command.IsGm), Is.True, "快进经 GM 指令");
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝任何指令");
        var replay = MergeGame.Restore(session.Rules, opening);
        // 联机夹具以 Develop 启动，服务器接受 GM；本地重放同样放行 GM。
        foreach (var item in online.Sent)
            replay.Submit(item.Value.Command, item.Key, item.Value.Time, allowGm: true);
        Assert.That(replay.ComputeStateDigest(online.Confirmed), Is.EqualTo(online.ConfirmedDigest), "按同一批指令重放的摘要与服务器一致");
    }

    /// <summary>
    /// 联机完成最后两天（spec #562 V9，票 #568）：第 5 天经界面手写签名、拍照，没领取就重登，回到结算，成片与笔迹不变，再领取；
    /// 第 6 天到过侧台没选颜色、选了颜色各重登一次，都从本机草稿接着演；拍照后没领取就重登仍能领取，领完自动打开相册。
    /// 全部完成后重登仍为全部完成，没有日程入口，相册里两张照片不变；服务器没有拒绝，重放的摘要与服务器一致。
    /// </summary>
    [UnityTest]
    public IEnumerator PlayerFinishesTheLastTwoSchedulesOnline() => Run(PlayOnline(FinishTheLastTwo));

    private static IEnumerator FinishTheLastTwo(OnlineFixture online)
    {
        // 用例隔离了本机存储，草稿改存在内存里，重登后换了棋盘页也读得到。
        using var drafts = StarScheduleDraft.Store.OverrideForTests();
        yield return FinishTheLastTwoSteps(online);
    }

    private static IEnumerator FinishTheLastTwoSteps(OnlineFixture online)
    {
        yield return online.Login();
        var opening = online.OpeningState;
        var session = online.BoardSession;
        FastForwardTo(session, 5, ForwardStop.AllOrders);
        yield return SkipForwardedPresentation();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_rectSigning"), "跳过到纪念卡");
        yield return null;
        yield return DrawStroke(new(220, 980), new(330, 1190), new(440, 960), new(560, 1180), new(700, 970));
        yield return DrawStroke(new(260, 1250), new(820, 1220));
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnShutter"), "带签名取景");
        var signed = SignedImage("m_rimgSelfie");
        yield return PressStar("m_btnShutter");
        var ink = session.State.Photos.Last().Ink.Copy();
        Assert.That(session.State.Photos.Last().Ink.Unpack(), Has.Count.EqualTo(2), "记下两笔手写");
        yield return ReturnsToSettlement(5, signed);
        Assert.That(session.State.Photos.Last().Ink.Copy(), Is.EqualTo(ink), "笔迹字节不变");
        yield return PlayStep(session, MergeCommand.ClaimDayReward());
        Assert.That(session.State.Day, Is.EqualTo(6));

        FastForwardTo(session, 6, ForwardStop.AllOrders);
        yield return SkipForwardedPresentation();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        AssertNoColor("跳过训练");
        yield return Relogin("第 6 天的订单从服务器恢复");
        yield return PressStar("m_btnStarEntry");
        AssertNoColor("到过侧台后重登");
        yield return PressStar(STAR_OPTION + 1);
        yield return Relogin("选色只存在本机");
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists(STAR_OPTION + 0) && Exists("m_btnStarAction"), "重登后回到侧台，颜色还在");
        yield return PressStar("m_btnStarAction");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnShutter"), "跳过演出后取景");
        var concert = SignedImage("m_rimgSelfie");
        yield return PressStar("m_btnShutter");
        int color = session.State.Photos.Last().Choice;
        Assert.That(color, Is.EqualTo(session.Rules.Schedules[6].Choices[1]), "照片是重登前选的颜色");
        yield return ReturnsToSettlement(6, concert);
        Assert.That(session.State.Photos.Last().Choice, Is.EqualTo(color), "颜色不变");
        int diamond = session.State.Diamond;
        yield return PlayStep(session, MergeCommand.ClaimDayReward());
        Assert.That((session.State.Day, session.State.AllDaysCompleted), Is.EqualTo((6, true)), "领取后全部完成");
        Assert.That(session.State.Diamond, Is.EqualTo(diamond + session.Rules.Days[5].Rewards
            .Where(reward => reward.Type == RewardType.Diamond).Sum(reward => reward.Count)), "最后一天的钻石到账");

        yield return Relogin("全部完成从服务器恢复");
        yield return WaitForIdle();
        Assert.That((session.State.Day, session.State.AllDaysCompleted), Is.EqualTo((6, true)), "重登后仍为全部完成");
        Assert.That(Exists(nameof(StarScheduleUI)) || Exists("m_btnStarEntry"), Is.False, "不重演，也没有日程入口");
        Assert.That(session.State.Photos.Select(photo => photo.Day), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }), "六张照片");
        Assert.That(session.State.Photos[4].Ink.Copy(), Is.EqualTo(ink), "第 5 天的笔迹不变");
        Assert.That(session.State.Photos[5].Choice, Is.EqualTo(color), "第 6 天的颜色不变");
        yield return PressStar("m_btnDay");
        yield return PressStar("m_btnStarAlbum");
        yield return WaitFor(() => AlbumShows(1, 2, 3, 4, 5, 6), "相册六张照片");
        Assert.That(AlbumImage(5), Is.EqualTo(signed), "第 5 张是签名合影");
        Assert.That(AlbumImage(6), Is.EqualTo(concert), "第 6 张是所选颜色的合影");
        yield return PressStar("m_btnStarAction");
        AssertServerReplays(online, session, opening);

        IEnumerator Relogin(string because)
        {
            yield return ReloginAndCompare(online, because);
            session = OnlineSession();
        }

        IEnumerator ReturnsToSettlement(int day, byte[] photo)
        {
            Assert.That(MergeGame.HasPendingPhoto(session.State), Is.True, $"第 {day} 天已拍照、还没领取");
            yield return Relogin($"第 {day} 天的照片从服务器恢复");
            yield return WaitFor(() => Exists("m_rimgPhotograph"), $"第 {day} 天重登回到待领结算");
            Assert.That(SignedImage(), Is.EqualTo(photo), $"第 {day} 天成片不变");
            Assert.That(session.State.Photos.Last().Day, Is.EqualTo(day));
        }
    }

    /// <summary>
    /// 服务器不认刚拍的照片（spec #654 V1）：第 1 天选的颜色、第 3 天手写的签名都还在，重开窗口停在取景，再按一次快门就行；
    /// 领取成功后草稿清空。
    /// </summary>
    [UnityTest]
    public IEnumerator StarDraftSurvivesPhotoCorrection() => Run(PlayOnline(CorrectPhotos));

    private static IEnumerator CorrectPhotos(OnlineFixture online)
    {
        using var drafts = StarScheduleDraft.Store.OverrideForTests();
        yield return online.Login();
        var session = online.BoardSession;
        yield return OpenShow(1);
        yield return PressStar("m_btnStarSkip");
        yield return PressStar(STAR_OPTION + 1);
        yield return PressStar("m_btnCrystal");
        yield return PressStar("m_btnStarSkip");
        yield return RejectThenRetake(1);
        Assert.That(session.State.Photos.Last().Choice, Is.EqualTo(session.Rules.Schedules[1].Choices[1]), "照片是被纠正前选的颜色");
        yield return ClaimClearsTheDraft(1);

        yield return OpenShow(3);
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_rectSigning"), "跳过到签名板");
        yield return null;
        for (int stroke = 0; stroke < 3; stroke++)
            yield return DrawSigningMark(stroke);
        yield return PressStar("m_btnStarAction");
        yield return RejectThenRetake(3);
        yield return ClaimClearsTheDraft(3);

        IEnumerator OpenShow(int day)
        {
            FastForwardTo(session, day, ForwardStop.AllOrders);
            yield return SkipForwardedPresentation();
            yield return WaitForConfirmed(online);
            yield return PressStar("m_btnStarEntry");
        }

        IEnumerator RejectThenRetake(int day)
        {
            yield return WaitFor(() => Exists("m_btnShutter"), $"第 {day} 天取景");
            int restores = online.Restores;
            online.TamperCommands = request => request.Commands[0].Kind = int.MaxValue;
            yield return PressStar("m_btnShutter");
            var photo = session.State.Photos.Last();
            Assert.That(photo.Day, Is.EqualTo(day), "本地先记下照片");
            yield return WaitFor(() => online.Restores == restores + 1, $"第 {day} 天的照片按快照恢复", 5);
            yield return AssertRestoredForReplay(online);
            Assert.That(MergeGame.HasPendingPhoto(session.State), Is.False, "服务器没有这张照片");
            Assert.That(Exists(nameof(StarScheduleUI)), Is.False, "纠正时关窗");

            yield return PressStar("m_btnStarEntry");
            yield return WaitFor(() => Exists("m_btnShutter"), $"第 {day} 天重开停在取景");
            yield return PressStar("m_btnShutter");
            var again = session.State.Photos.Last();
            Assert.That((again.Day, again.Choice), Is.EqualTo((day, photo.Choice)), "选项不变");
            Assert.That(again.Ink?.Copy(), Is.EqualTo(photo.Ink?.Copy()), "笔迹不变");
        }

        IEnumerator ClaimClearsTheDraft(int day)
        {
            yield return WaitForSettlement();
            yield return CloseSettlement();
            yield return PressStar("m_btnStarEntry");
            yield return WaitForSettlement();
            Assert.That(HasDraft(day), Is.True, "重进结算草稿还在");
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), $"第 {day} 天领取后关窗");
            Assert.That(session.State.Day, Is.EqualTo(day + 1), "领取成功");
            Assert.That(HasDraft(day), Is.False, "领取后草稿清空");
            // 换天的表现落地之后才能接着快进。
            yield return SkipForwardedPresentation();
        }

        // 另开一份从存储里读，和重新登录后一样。
        bool HasDraft(int day)
        {
            var row = TbMergeScheduleConfig.DataMap[session.Rules.Schedules[day].Id];
            var draft = new StarScheduleDraft();
            draft.Bind(session, row);
            return draft.Resume(row, out _, out _) || draft.Ink != null;
        }
    }

    /// <summary>
    /// 新账号 GM 放 804：页面自己提交的自动补位、界面点两次 804 的产出都经真实协议、Gate、Game 往返，
    /// 服务器确认与本地预测一致，没有快照恢复（spec #100 Q18）。
    /// </summary>
    [UnityTest]
    public IEnumerator AutoEmitterFillsOnTheServer() => Run(PlayOnline(FillByAutoEmitter));

    /// <summary>
    /// 联机棋盘的合成反馈（spec #274 BoardSuccessFeedback）：在线合成一次，回弹当帧中震、合成音效实际起播；断网续玩再合成一次，
    /// 反馈在本地提交当下给出。自动重连补发、服务器确认、之后再断开重连，都没有补播的声音或触感。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSuccessFeedbackOnlineNeverReplays() => Run(PlayOnline(FeedbackWithoutReplays));

    private static IEnumerator FeedbackWithoutReplays(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        using var log = new FeedbackLog();
        var mark = log.Mark();
        // 合成音效按并入前源棋子的等级取。
        int MergeSound((int Source, int Target, int Result) pair) => BoardFeedbackConfigMgr.Instance.Settings.MergeSound(
            TbMergePieceConfig.DataMap[session.State.Cells[pair.Source]].Level);

        var first = FirstMergeablePair(session);
        int sound = MergeSound(first);
        yield return Drag(first.Source, first.Target);
        yield return AssertOutput(log, mark, sound, 1, 1, ProductionHaptic(BoardHapticLevel.Medium), "在线合成");
        yield return WaitForPresentation(session);
        yield return online.AssertConfirmedAsPredicted("在线合成");

        yield return WaitForIdle();
        var second = FirstMergeablePair(session);
        sound = MergeSound(second);
        online.HoldOffline();
        Assert.That(Feedback(), Does.Contain("断网续玩"));
        mark = log.Mark();
        yield return Drag(second.Source, second.Target);
        Assert.That(Feedback(), Does.Contain("待同步 1"), "合成留在本地等待补发");
        Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(1), "断网续玩：合成当下就震");
        yield return AssertOutput(log, mark, sound, 1, 1, ProductionHaptic(BoardHapticLevel.Medium), "断网续玩合成");
        var offline = log.Mark();
        online.Net.GoOnline();
        // 自动重连按服务器快照校验并恢复，再补发积压的合成。
        yield return WaitFor(() => online.Confirmed == online.Commits.Count && session.PendingCount == 0,
            "自动重连补发并得到确认", 60);
        yield return WaitForPresentation(session);
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)),
            "服务器确认的事件与本地预测逐条相同");
        Assert.That(log.CountSince(offline), Is.Zero, "重连恢复、补发与确认没有补播");

        yield return ReconnectWithoutRebuild(online);
        yield return new WaitForSeconds(0.5f);
        Assert.That(log.CountSince(offline), Is.Zero, "断开重连没有补播");
        AssertBoard(session.State);
        yield return CaptureSettled("board-success-feedback-online");
    }

    /// <summary>
    /// 新账号从顶栏打开商城，在线买一次体力，服务器确认后与本地预测一致。断网续玩中再买一次，按配置即时扣钻，
    /// 自动重连后商城仍开着，补发得到确认后服务端状态与本地一致（#198）。
    /// </summary>
    [UnityTest]
    public IEnumerator ShopStaminaPurchaseIsConfirmedByTheServer() => Run(PlayOnline(BuyStaminaOnline));

    [UnityTest]
    public IEnumerator StaminaPopupPurchaseIsConfirmedByTheServer() => Run(PlayOnline(BuyFromStaminaPopupOnline));

    [UnityTest]
    public IEnumerator StaminaPopupBlocksOnlinePurchasesWhenGmTakesOver() => Run(PlayOnline(SwitchStaminaPopupToGm));

    private static IEnumerator SwitchStaminaPopupToGm(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var board = (IMergeBoardView)GameModule.UIModule.GetWindow<MergeBoardUI>();
        board.OpenStaminaPopup();
        yield return WaitFor(() => Exists("m_btnBuyStamina") && PlayingAnimations().Length == 0, "在线体力弹窗已打开");
        Assert.That(Shown("m_textStaminaAmount"), Is.EqualTo($"+{session.Rules.Shop.StaminaPerPurchase}"));
        var opening = session.State;
        int sent = online.Sent.Count;
        yield return BuyGmStaminaOverOnlineBoard(session);
        Assert.That(online.Sent, Has.Count.EqualTo(sent), "GM 购买不发送在线指令");
        Assert.That(session.State, Is.SameAs(opening));
        Assert.That(session.PendingCount, Is.Zero);
    }

    [UnityTest]
    public IEnumerator StaminaPopupClosesOnCorrectionButNotOnReconnect() => Run(PlayOnline(RestoreStaminaPopup));

    private static IEnumerator RestoreStaminaPopup(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var board = (IMergeBoardView)GameModule.UIModule.GetWindow<MergeBoardUI>();
        IEnumerator Open()
        {
            board.OpenStaminaPopup();
            yield return WaitFor(() => Exists("m_btnBuyStamina") && PlayingAnimations().Length == 0, "打开在线体力弹窗");
        }

        online.HoldFirstConfirmation = true;
        online.CorruptHeldDigest = true;
        yield return Open();
        yield return ClickDetailButton(Find("m_btnBuyStamina"));
        yield return WaitFor(() => online.HeldConfirmation != null, "暂扣购买确认");
        yield return WaitForPresentation(session);
        var paid = (session.State.Stamina, session.State.Diamond, session.State.StaminaFreeUsed);
        foreach (bool correction in new[] { true, false })
        {
            yield return Open();
            var popup = Find(nameof(MergeStaminaPopupUI));
            var cover = Find(popup, "Bigbg_cover");
            var glow = Find(popup, "fx_shop_diamond_glow");
            if (correction)
            {
                int restores = online.Restores;
                Release(ref online.HeldConfirmation);
                yield return WaitForRestoredPresentation(online, session, restores);
                yield return null;
                Assert.That(online.Restores, Is.EqualTo(restores + 1));
                Assert.That(popup == null && cover == null && glow == null, Is.True, "弹窗、遮罩与光效一起销毁");
                Assert.That(GameModule.UIModule.GetWindow<MergeStaminaPopupUI>(), Is.Null);
            }
            else
            {
                yield return ReconnectWithoutRebuild(online);
                Assert.That(popup.activeInHierarchy && cover.activeInHierarchy && glow.activeInHierarchy, Is.True, "没有分歧，弹窗还开着");
            }
            Assert.That(session.NeedsReplay, Is.EqualTo(correction), "摘要冲突才需要重做");
            Assert.That(online.Commits.Count(item => item.Command.Kind == MergeCommandType.BuyStamina), Is.EqualTo(1));
            Assert.That((session.State.Stamina, session.State.Diamond, session.State.StaminaFreeUsed), Is.EqualTo(paid));
            AssertTopBar(session.State);
            yield return CaptureSettled(correction ? "stamina-popup-corrected" : "stamina-popup-reconnected");
        }
    }

    [UnityTest]
    public IEnumerator BubbleConfirmationIsCancelledByServerCorrection() => Run(PlayOnline(CorrectBubble));

    [UnityTest]
    public IEnumerator BubbleConfirmationFromLoginThroughDetailToNextDay() => Run(PlayOnline(BubbleDay));

    private static IEnumerator BubbleDay(OnlineFixture online)
    {
        yield return CaptureSettled("bubble-day-login");
        yield return RegisterThroughForm();
        var agreement = Find("m_toggleUserPrivacy");
        if (!agreement.GetComponent<Toggle>().isOn)
            yield return TapLoginControl(agreement);
        yield return TapLoginControl(Find("m_btnStartGame"));
        yield return online.EnterBoard();
        var session = online.BoardSession;
        yield return CaptureSettled("bubble-day-board");
        var pair = FirstMergeablePair(session);
        yield return OpenDetailFromInfoBar(pair.Source);
        var piece = TbMergePieceConfig.DataMap[session.State.Cells[pair.Source]];
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(G.R(piece.NameTextId)));
        yield return CaptureSettled("bubble-day-detail");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("从详情返回棋盘");
        yield return CaptureSettled("bubble-day-selected");

        yield return PlayStep(session, MergeCommand.Drag(pair.Source, pair.Target));
        Assert.That(session.State.Cells[pair.Target], Is.EqualTo(pair.Result));
        yield return MakeRoomForBubble(online);
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        yield return PutBubble(session, cell);
        yield return ClickDetailButton(Find("m_btnPopBubble"));
        Assert.That(Exists("m_btnConfirmBubble"), Is.True);
        Assert.That(Exists("m_goBubbleCheck"), Is.False);
        yield return CaptureSettled("bubble-day-unchecked");
        yield return ClickDetailButton(Find("m_btnConfirmBubble"));
        yield return WaitForIdle();
        Assert.That(session.State.States[cell], Is.EqualTo(CellState.Empty));
        yield return CompleteDayAndClaim(session, "bubble");
        yield return online.AssertConfirmedAsPredicted("戳破后交付和换天");
        Assert.That(online.Commits.Count(item => item.Command.Kind == MergeCommandType.PopBubble), Is.EqualTo(1));
        yield return CaptureSettled("bubble-day-confirmed");
    }

    private static IEnumerator PrepareBubbleCell(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeRoomForBubble(online);
    }

    private static int FirstStorableCell(IMergeBoardSession session)
    {
        var state = session.State;
        return Enumerable.Range(0, state.Cells.Count).First(i =>
            MergeCellAccess.CanDrag(session.Rules, state, i) &&
            MergeCellAccess.Allows(session.Rules, state.States[i], CellAction.Store) &&
            session.Rules.Pieces[state.Cells[i]].Kind != PieceKind.Emitter);
    }

    // 开局满盘时直接把可入包棋子拖入背包，合成后的掉落可能再次占满棋盘。
    private static IEnumerator MakeRoomForBubble(OnlineFixture online)
    {
        var session = online.BoardSession;
        if (session.State.States.Contains(CellState.Empty))
            yield break;

        yield return DragToBag(FirstStorableCell(session));
        yield return WaitForIdle();
        Assert.That(session.State.States, Does.Contain(CellState.Empty));
        yield return online.AssertConfirmedAsPredicted("腾出气泡格");
    }

    [UnityTest]
    public IEnumerator BubbleConfirmationIsIsolatedWhenGmOpensOverOnline() => Run(PlayOnline(SwitchToGm));

    private static IEnumerator SwitchToGm(OnlineFixture online)
    {
        yield return PrepareBubbleCell(online);
        var session = online.BoardSession;
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        yield return PutBubble(session, cell);
        yield return online.AssertConfirmedAsPredicted("在线气泡");
        int before = online.Sent.Count;
        yield return RequestCheckedBubble();
        yield return PopGmBubbleOverOnlineBoard(session);
        Assert.That(online.Sent, Has.Count.EqualTo(before));
        Assert.That(session.PendingCount, Is.Zero);
        Assert.That(session.State.States[cell], Is.EqualTo(CellState.Bubble));
        Assert.That(session.SkipBubbleConfirmation, Is.False);
        yield return RequestCheckedBubble();
        yield return ClickDetailButton(Find("m_btnCancelBubble"));
    }

    [UnityTest]
    public IEnumerator BackpackShopPurchaseIsConfirmedByTheServer() => Run(PlayOnline(BuyFromBackpack));

    private static IEnumerator BuyFromBackpack(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        // 正式开局满盘。腾一格后用开发服 GM 凑齐每日订单，按正式解锁日等待首批货架。
        if (!session.State.States.Contains(CellState.Empty))
            yield return DragToBag(FirstStorableCell(session));
        while (session.State.Day < session.Rules.Shop.Shelf.UnlockDay)
        {
            int day = session.State.Day;
            if (session.Rules.Schedules.ContainsKey(day))
            {
                // 日程日必须先经界面拍照并等服务器确认，领取步骤会验证并跳过新一天弹窗。
                yield return CompleteDayAndClaim(session, "bag-shop");
                yield return online.AssertConfirmedAsPredicted("货架解锁前的日程拍照和换日");
                Assert.That(session.State.Photos.Count(photo => photo.Day == day), Is.EqualTo(1));
            }
            else
            {
                yield return ClaimAndOpenNewDay(session);
                yield return SkipNewDay();
            }
            Assert.That(session.State.Day, Is.EqualTo(day + 1));
            yield return WaitForIdle();
        }
        yield return WaitFor(() => session.State.ShelfRevision > 0, "经营日已解锁，货架结算完成");
        int CheapestSlot() => Enumerable.Range(0, MergeShopSettings.ShelfSlots)
            .Where(i => session.State.ShelfRemaining[i] > 0)
            .OrderBy(i => MergeGame.ShelfSlotPrice(session.Rules, session.State, i).Price).First();
        int slot = CheapestSlot();
        int piece = session.State.ShelfPieces[slot];
        yield return StoreAndInspect(session, piece);
        var before = session.State;
        int price = MergeGame.ShelfSlotPrice(session.Rules, before, slot).Price;
        yield return ClickDetailButton(Find(ChainCard(piece), "m_btnDetailCardBuy"));
        yield return WaitForPresentation(session);
        yield return online.AssertConfirmedAsPredicted("背包详情直购");
        Assert.That(online.Commits.Count(commit => commit.Command.Kind == MergeCommandType.BuyShelfPiece), Is.EqualTo(1));
        Assert.That(session.State.Diamond, Is.EqualTo(before.Diamond - price));
        Assert.That(session.State.ShelfRemaining[slot], Is.EqualTo(before.ShelfRemaining[slot] - 1));
        Assert.That(session.State.Backpack, Is.EqualTo(before.Backpack));
        Assert.That(session.State.RewardDepot, Is.EqualTo(before.RewardDepot.Append(piece)));
        yield return CaptureSettled("bag-buy-confirmed");

        // 按首单后的可售库存和价格重新挑选，不要求同一格能买两次。
        int nextSlot = CheapestSlot();
        int nextPiece = session.State.ShelfPieces[nextSlot];
        if (nextPiece != piece)
        {
            yield return CloseDetailOnce();
            yield return WaitDetailClosed("返回背包，准备另一件在售商品");
            yield return ClickDetailButton(Find("m_btnCloseBag"));
            yield return StoreAndInspect(session, nextPiece);
            yield return online.AssertConfirmedAsPredicted("第二笔直购前入包");
        }
        var second = session.State;
        int nextPrice = MergeGame.ShelfSlotPrice(session.Rules, second, nextSlot).Price;
        // 第二件在飞行时放行一条确认摘要冲突的回执，客户端应按服务器真实存档恢复。
        online.HoldFirstConfirmation = true;
        online.CorruptHeldDigest = true;
        yield return AtTimeScale(0.05f, RestoreDuringTheSecondFlight());

        IEnumerator RestoreDuringTheSecondFlight()
        {
            yield return ClickDetailButton(Find(ChainCard(nextPiece), "m_btnDetailCardBuy"));
            yield return WaitFor(() => online.HeldConfirmation != null, "暂扣第二笔购买确认");
            Assert.That(FlyingIcons(), Has.Length.EqualTo(1));
            Release(ref online.HeldConfirmation);
            yield return WaitForRestoredPresentation(online, session, 0);
        }

        Assert.That(session.NeedsReplay, Is.True);
        Assert.That(Exists(nameof(MergePieceDetailUI)), Is.False);
        Assert.That(Find("m_tfRewardFly").GetComponent<Canvas>().overrideSorting, Is.False);
        Assert.That(session.State.Diamond, Is.EqualTo(before.Diamond - price - nextPrice));
        Assert.That(session.State.ShelfRemaining, Is.EqualTo(second.ShelfRemaining
            .Select((count, i) => i == nextSlot ? count - 1 : count)));
        Assert.That(session.State.Backpack, Is.EqualTo(second.Backpack));
        Assert.That(session.State.RewardDepot, Is.EqualTo(before.RewardDepot.Append(piece).Append(nextPiece)));
        AssertBag(session);
        yield return CaptureSettled("bag-buy-restored");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    [UnityTest]
    public IEnumerator BackpackDetailClosesOnServerCorrection() => Run(PlayOnline(CorrectBackpackDetail));

    private static IEnumerator CorrectBackpackDetail(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        int source = FirstStorableCell(session);
        int piece = session.State.Cells[source];
        online.HoldFirstConfirmation = true;
        online.CorruptHeldDigest = true;
        yield return DragToBag(source);
        yield return WaitFor(() => online.HeldConfirmation != null, "暂扣入包的服务器确认");
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "查看预测入包的棋子");
        yield return OpenBagDetail(0, piece);
        Release(ref online.HeldConfirmation);
        yield return WaitForRestoredPresentation(online, session, 0);
        Assert.That(session.NeedsReplay, Is.True, "确认摘要冲突触发快照纠正");
        Assert.That(Exists(nameof(MergePieceDetailUI)), Is.False);
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { piece }));
        AssertBag(session);
        yield return OpenBagDetail(0, piece);
        yield return PressBoardEscape();
        yield return WaitDetailClosed("纠正后重新打开只有一层");
        Assert.That(Exists("MergeBagSlot0"), Is.True);
        yield return PressBoardEscape();
        Assert.That(Exists("MergeBagSlot0"), Is.False, "键盘 Esc 只关背包");
        Assert.That(Exists("MergeCell0"), Is.True);
    }

    private static IEnumerator CorrectBubble(OnlineFixture online)
    {
        yield return PrepareBubbleCell(online);
        var session = online.BoardSession;
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        online.HoldFirstConfirmation = true;
        online.CorruptHeldDigest = true;
        yield return PutBubble(session, cell);
        yield return WaitFor(() => online.HeldConfirmation != null, "暂扣放气泡的服务器确认");
        yield return RequestCheckedBubble();
        Release(ref online.HeldConfirmation);
        yield return WaitForRestoredPresentation(online, session, 0);
        Assert.That(session.NeedsReplay, Is.True, "确认摘要冲突触发快照纠正");
        // 订单角色（#316）：纠正后按当前订单显示，没有残留的反馈。
        AssertNoRoleFeedbackLeft("服务器纠正后");
        yield return WaitForVisibleOrderRoles("服务器纠正后");
        AssertOrderRoleIdentity(session, "服务器纠正后");
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
        Assert.That(BubbleActive(cell), Is.True);
        yield return Tap(cell);
        yield return RequestCheckedBubble();
        yield return ClickDetailButton(Find("m_btnCancelBubble"));
        Assert.That(online.Commits.Any(item => item.Command.Kind == MergeCommandType.PopBubble), Is.False);
    }

    [UnityTest]
    public IEnumerator BubbleConfirmationSkipSurvivesReconnectButResetsOnRelogin() => Run(PlayOnline(BubbleLogin));

    private static IEnumerator BubbleLogin(OnlineFixture online)
    {
        yield return PrepareBubbleCell(online);
        var session = online.BoardSession;
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        yield return PutBubble(session, cell);
        int before = online.Commits.Count;
        yield return RequestCheckedBubble();
        yield return ClickDetailButton(Find("m_btnCancelBubble"));
        yield return RequestCheckedBubble();
        yield return WaitFor(() => GameModule.UIModule.GetTopWindow() == typeof(MergeBubblePopupUI).FullName,
            "注册提示消失，确认文案无遮挡");
        yield return CaptureSettled("online-bubble-confirm");
        Assert.That(online.Commits, Has.Count.EqualTo(before));
        yield return ClickDetailButton(Find("m_btnConfirmBubble"));
        yield return WaitForIdle();
        Assert.That(online.Commits, Has.Count.EqualTo(before + 1));
        Assert.That(online.Commits[^1].Command, Is.EqualTo(MergeCommand.PopBubble(cell)));
        yield return online.AssertConfirmedAsPredicted("首次确认戳破");

        yield return PutBubble(session, cell);
        yield return online.AssertConfirmedAsPredicted("放入下一个气泡");
        yield return ReconnectWithoutRebuild(online);
        yield return Tap(cell);
        yield return ClickDetailButton(Find("m_btnPopBubble"));
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
        yield return WaitForIdle();
        Assert.That(session.State.States[cell], Is.EqualTo(CellState.Empty));
        yield return CaptureSettled("online-bubble-skip-after-reconnect");
        yield return PutBubble(session, cell);
        yield return WaitFor(() => online.Confirmed == online.Commits.Count && session.PendingCount == 0,
            "重连后第二次戳破与新气泡通过服务器确认", 30);
        AssertServerMatchesPrediction(session, online.ConfirmedState, "重连后的棋盘");
        Assert.That(online.Sent.Values.Count(sent => sent.Command.Kind == MergeCommandType.PopBubble), Is.EqualTo(2));

        LoginNetMgr.Instance.ReturnToLogin();
        yield return WaitFor(() => Exists("m_btnOpenLogin"), "退出后回到登录页");
        yield return online.SignIn();
        yield return WaitFor(() => Exists("MergeCell0"), "原账号重新登录");
        var next = OnlineSession();
        yield return OpenBoard(next);
        AssertServerMatchesPrediction(next, online.ConfirmedState, "重新登录读到退出前的快照");
        yield return Tap(cell);
        yield return RequestCheckedBubble();
        yield return CaptureSettled("online-bubble-relogin");
        yield return ClickDetailButton(Find("m_btnCloseBubble"));
        Assert.That(BubbleActive(cell), Is.True);
    }

    [SetUp]
    public void StartSilentTest() => StartSilent();

    /// <summary>失败路径也执行 <see cref="PlayOnline"/> 和沿途协程的 finally，见 <see cref="OfflineMergeBoardTests.Run"/>。</summary>
    [TearDown]
    public void DisposeAbandonedTest() => DisposeAbandoned();

    /// <summary>
    /// 读取隔离 Fantasy 的端口、回到登录页、装上联机夹具后执行一个场景，结束时（含失败）清理夹具。
    /// 认证和 Gate 都经中转，断网与切网开关见 <see cref="OnlineFixture.Net"/>；<paramref name="weakNet"/> 为空时不加延迟、不丢包。
    /// </summary>
    internal static IEnumerator PlayOnline(Func<OnlineFixture, IEnumerator> scenario, WeakNetProfile weakNet = null)
    {
        const string fixture = "Library/DGame.MergeBoard.OnlineFixture";
        if (!File.Exists(fixture))
            Assert.Ignore("需启动隔离的 Fantasy 和 MongoDB，再运行联机验收。");

        var ports = File.ReadAllLines(fixture);
        Assert.That(ports.Length, Is.EqualTo(3));
        yield return LoadLogin();
        Assert.That(Exists("m_btnOpenLogin"), Is.True);
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
        var online = new OnlineFixture(int.Parse(ports[0]), int.Parse(ports[1]), weakNet) { GameplayHome = ports[2] };
        try
        {
            yield return scenario(online);
        }
        finally
        {
            online.Dispose();
        }
    }

    private static IEnumerator LoginAndReturn(OnlineFixture online)
    {
        online.HoldOpening = true;
        yield return online.StartLogin();
        yield return WaitFor(() => online.HeldOpening != null, "暂扣首次快照");
        yield return Click(Find("m_btnStartGame"));
        var ui = GameModule.UIModule;
        Assert.That(ui.GetWindow<MainLoginUI>().IsVisible, Is.True);
        Assert.That(ui.GetWindow<MergeBoardUI>(), Is.Null, "快照未就绪时不能打开棋盘");
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        Assert.That(online.FuncQueries, Is.Zero);
        var session = OnlineSession();
        Release(ref online.HeldOpening);
        yield return online.EnterBoard();
        Assert.That(online.GateLogins, Is.EqualTo(1));
        Assert.That(online.Openings, Is.EqualTo(1));
        Assert.That(online.FuncQueries, Is.EqualTo(1));
        var board = ui.GetWindow<MergeBoardUI>();
        Assert.That(board.UserData, Is.SameAs(session));
        Assert.That(Exists("m_btnCloseBoard"), Is.False);
        yield return CaptureSettled("login-online-board");

        yield return Click(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "背包已打开");
        yield return WaitFor(() => ui.GetTopWindow() == typeof(MergeBackpackUI).FullName, "注册提示消失，背包位于顶层");
        Assert.That(ui.GetAndCloseTopWindow((int)UILayer.System), Is.True, "Esc 关闭背包");
        yield return WaitFor(() => !Exists("MergeBagSlot0"), "回到棋盘");
        Assert.That(ui.GetAndCloseTopWindow((int)UILayer.System), Is.False, "Esc 不关闭联机根页");
        Assert.That(ui.GetWindow<MergeBoardUI>(), Is.SameAs(board));
        Assert.That(board.IsVisible, Is.True);
        AssertBoard(session.State);
    }

    /// <summary>
    /// 版本不匹配时退出 Gate、换回正确版本后打开；本地拒绝不上报；首条确认被暂扣时确认超时，自动按原序号重发；
    /// 之后在线完成生产、GM 气泡与领取、处置与背包、换天。
    /// </summary>
    private static IEnumerator OpenPredictAndResend(OnlineFixture online)
    {
        online.WrongVersion = true;
        online.HoldFirstConfirmation = true;
        yield return online.StartLogin();
        yield return WaitFor(() => online.Mismatch && !GameClient.Instance.IsStatusEnter, "版本不匹配时退出 Gate");
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null, "同步失败不装载角色");
        Assert.That(online.FuncQueries, Is.Zero, "同步失败不查询功能开放");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
        Assert.That(Exists("m_btnStartGame"), Is.True);
        online.WrongVersion = false;
        yield return Click(Find("m_btnStartGame"));
        yield return online.EnterBoard();
        var session = online.BoardSession;
        var batches = online.Batches;
        Assert.That(Exists("m_btnSave") || Exists("m_btnClear"), Is.False, "联机棋盘隐藏 GM 保存和清空");

        var first = FirstMergeablePair(session);
        var opened = session.State;
        // 先越过阈值拿起（Drag 内断言），再回到格心松手：落点是源格，同格拖拽按原规则本地拒绝，不激活、不上报。
        yield return Drag(first.Source, first.Source);
        Assert.That(session.State, Is.SameAs(opened), "同格松手不改玩法、不激活");
        Assert.That(online.Commits, Is.Empty, "同格松手没有被接受的指令");
        Assert.That(batches, Is.Empty, "本地拒绝之外无待同步指令");
        yield return MergeFirstPair(online, first);
        var second = FirstMergeablePair(session);
        yield return Capture("online-merged-unmasked");
        yield return WaitFor(() => online.HeldConfirmation != null, "暂扣首条服务器确认");
        yield return MergeSecondPair(session, second);
        Assert.That(online.Confirmed, Is.Zero, "首条确认被暂扣，客户端还没有收到任何确认");
        yield return WaitFor(() => online.Confirmed == 2, "确认超时后不点按钮，自动按原序号重发");
        Assert.That(batches[1].Branch, Is.EqualTo(batches[0].Branch));
        Assert.That(batches[0].Commands, Is.EqualTo(new[] { (1L, MergeCommandType.Drag, first.Source, first.Target) }));
        Assert.That(batches[1].Commands, Is.EqualTo(new[]
            { (1L, MergeCommandType.Drag, first.Source, first.Target), (2L, MergeCommandType.Drag, second.Source, second.Target) }));
        var commits = online.Commits;
        Assert.That(online.ConfirmedEvents, Is.EqualTo(commits[0].Events.Concat(commits[0].Events).Concat(commits[1].Events)),
            "重发的首条返回同一份事件，服务器确认的事件与本地预测逐条相同");
        yield return PlayRestOfTheDay(online, offline: false);
    }

    /// <summary>
    /// 断网续玩两次合成；重连时拒绝摘要损坏的快照，过期凭证静默重新认证，再一批补发；
    /// 之后生产、GM 气泡与领取、处置与背包、换天各段都先断开、重连后一批补发；最后没有积压时断开重连，没有恢复提示。
    /// </summary>
    private static IEnumerator ReconnectAndResend(OnlineFixture online)
    {
        online.CorruptFirstRecoveryDigest = true;
        // 在登录成功事件刚发完时断线，让仍等回包的功能开放查询也走断线处理。
        online.HoldOpening = true;
        yield return online.StartLogin();
        yield return WaitFor(() => online.HeldOpening != null, "暂扣首次快照");
        int beforeLogin = online.FuncQueries;
        Release(ref online.HeldOpening);
        Assert.That(online.FuncQueries, Is.EqualTo(beforeLogin + 1), "登录成功发起功能开放查询");
        online.LoginData.Token = EXPIRED_TOKEN;
        online.HoldOffline();
        yield return online.EnterBoard();
        var session = online.BoardSession;
        var batches = online.Batches;

        var first = FirstMergeablePair(session);
        Assert.That(Feedback(), Does.Contain("断网续玩"));
        yield return MergeFirstPair(online, first);
        var second = FirstMergeablePair(session);
        yield return Capture("offline-continue-merged-unmasked");
        yield return MergeSecondPair(session, second);
        var predicted = session.State;
        Assert.That(Feedback(), Does.Contain("待同步 2"));
        Assert.That(batches, Is.Empty);
        online.Net.GoOnline();
        yield return WaitFor(() => online.Recoveries == 1 && Feedback().Contains("网络不稳，正在重连（待同步 2）"),
            "拒绝摘要损坏的快照");
        AssertBoard(predicted);
        Assert.That(batches, Is.Empty);
        yield return WaitFor(() => online.Confirmed == 2, "自动重连并批量补发两条指令");
        Assert.That(online.Recoveries, Is.EqualTo(2));
        Assert.That(online.Authentications, Is.EqualTo(2), "过期凭证触发静默重新认证");
        Assert.That(batches, Has.Count.EqualTo(1));
        Assert.That(batches[0].Branch, Is.Not.EqualTo(online.PreviousBranch));
        Assert.That(batches[0].Commands, Is.EqualTo(new[]
            { (1L, MergeCommandType.Drag, first.Source, first.Target), (2L, MergeCommandType.Drag, second.Source, second.Target) }));
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)),
            "服务器确认的事件与本地预测逐条相同");
        Assert.That(batches[0].Times, Is.Ordered, "补发保留每条指令提交时的逻辑时间，先后不乱");
        yield return PlayRestOfTheDay(online, offline: true);

        // 没有积压时断开重连：说明栏回到原来的文字，没有恢复提示。
        string feedback = Feedback();
        yield return ReconnectWithoutRebuild(online);
        Assert.That(Feedback(), Is.EqualTo(feedback), "没有恢复提示");
        // 订单角色（#316）：重连恢复后按当前订单显示，没有残留的反馈。
        AssertNoRoleFeedbackLeft("重连恢复后");
        yield return WaitForVisibleOrderRoles("重连恢复后");
        AssertOrderRoleIdentity(session, "重连恢复后");
        yield return Click(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包面板");
        yield return Click(BagSlot(session.State.BackpackCapacity, "m_btnExpand").gameObject);
        yield return Click(Find("m_btnCloseBag"));
        yield return WaitFor(() => online.Confirmed == online.Commits.Count, "扩容得到服务器确认", 60);
    }

    /// <summary>
    /// 等待中的连接被取消后迟到的结果不留旧会话；收发日志隐去凭证；
    /// 旧会话还有一条待确认指令时另一会话登录，旧会话回到登录页并清掉登录数据与待确认。
    /// </summary>
    private static IEnumerator CancelConnectAndRepeatLogin(OnlineFixture online)
    {
        online.HoldFirstConfirmation = true;
        GameClient.Instance.EnableLogMessage = true;
        online.ConnectAndObserve().Coroutine();
        Assert.That(online.CancelledConnect, Is.Null, "等待中的连接尚未返回");
        GameClient.Instance.Disconnect();
        yield return WaitFor(() => online.CancelledConnect.HasValue, "已处理迟到的连接结果");
        Assert.That(online.CancelledConnect, Is.False);
        Assert.That(GameClient.Instance.ConnectFailure, Is.EqualTo(ESessionFailure.None), "本地断开不算失败原因");
        Assert.That(GameClient.Instance.Status, Is.EqualTo(GameClientStatus.StatusClose));

        yield return online.Login();
        var session = online.BoardSession;
        var first = FirstMergeablePair(session);
        Assert.That(online.Redacted, Is.EquivalentTo(new[] { nameof(C2A_RegisterRequest), nameof(C2A_LoginRequest),
            nameof(A2C_LoginResponse), nameof(C2G_LoginRequest) }));
        yield return MergeFirstPair(online, first);
        yield return WaitFor(() => online.HeldConfirmation != null, "旧会话还有一条待确认指令");
        var oldSession = OnlineSession();
        Assert.That(oldSession.PendingCount, Is.EqualTo(1));
        LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(G.R(51000234))));
        var login = online.LoginData;
        online.LoginFromAnotherSession(online.LoginData.Token, login.CurServerInfo.ServerID).Coroutine();
        yield return WaitFor(() => online.ReplacementLoggedIn && Exists("m_btnOpenLogin"),
            "另一会话登录后，旧会话返回登录页");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null);
        Assert.That(Exists("MergeCell0"), Is.False);
        Assert.That(GameClient.Instance.Status, Is.EqualTo(GameClientStatus.StatusClose));
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        Assert.That(online.LoginData.Token, Is.Null);
        Assert.That(login.CurServerInfo.ServerID, Is.Zero);
        Assert.That(oldSession.PendingCount, Is.Zero);
        Assert.That(BacklogFiles(online), Has.Length.EqualTo(1), "顶号时没确认的操作留在本机");
    }

    private static IEnumerator CompleteDayOneByProduction(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var commits = online.Commits;
        // 步数预算是当前配置下第 1 天指令数的 1.5 倍（spec #86 Q17、Q18）：从开局快照按同一选步、开局逻辑时间在本地跑完第 1 天得到条数。
        var rules = session.Rules;
        var simulated = MergeGame.Restore(rules, online.OpeningState);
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
        Assert.That(played.Count(command => command.Kind == MergeCommandType.RecordSchedulePhoto), Is.EqualTo(1));
        Assert.That(played.Count(command => command.Kind == MergeCommandType.ClaimDayReward), Is.EqualTo(1));
        Assert.That(session.State.Day, Is.EqualTo(2), "日奖励领取、领取表现播完后进入第 2 天");
        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0,
            "全部指令得到服务器确认，待确认队列清空", 60);
        Assert.That(online.Sent.Keys, Is.EqualTo(Enumerable.Range(1, commits.Count).Select(sequence => (long)sequence)),
            "发给服务器的序号从 1 连续到提交条数");
        Assert.That(online.Sent.Values.Select(item => item.Command), Is.EqualTo(played), "发给服务器的指令就是界面提交的指令");
        Assert.That(played.Where(command => command.IsGm), Is.Empty, "没有 GM 指令");
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝任何指令");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "服务器确认后的状态与本地预测相同");
        Assert.That(session.NeedsReplay, Is.Not.True, "客户端没有丢弃本地操作");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        // 订单角色（#316）：服务端确认后的第 2 天，视口内的卡显示当天订单的角色，没有第 1 天的角色留下。
        yield return WaitForVisibleOrderRoles("联机第 2 天");
        AssertOrderRoleIdentity(session, "联机第 2 天");
        Assert.That(SceneOrderRoles().Length, Is.LessThanOrEqualTo(OrderCards().Length), "没有第 1 天的角色留下");
        Assert.That(Feedback(), Does.Not.Contain("待同步"));
        yield return Capture("online-production-day-one");
    }

    /// <summary>
    /// 连续操作一局（spec #266 验收第 2 行，票 #273）：登录同步进棋盘后，只用界面手势依次做格缝合成、合出发射器后连点、
    /// 拿起后切后台中断、交换后在收拢中再拿起，每段核对服务器确认与本地预测一致；断网续玩移动一枚并自动重连补发；
    /// 交付当天订单、领取日奖励（有棋子奖励时再领临时奖励仓）、换天；最后在联机棋盘之上打开 GM 离线棋盘操作，联机进度与发送不变，
    /// 关掉后联机棋盘照常操作并得到确认。
    /// </summary>
    [UnityTest]
    public IEnumerator ContinuousPlayFromLoginThroughGesturesReconnectAndNextDay() => Run(PlayOnline(PlayContinuously));

    private static IEnumerator PlayContinuously(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var commits = online.Commits;
        yield return WaitForIdle();

        // 格缝合成：指针停在目标格与一枚不能合成的横向邻格之间、离邻格更近，但在目标格的合成范围内：提示并合成到目标格。
        var seam = SeamMerge(session);
        var pointer = ScreenPointer.Press(CellCenter(seam.Source), Find($"MergeCell{seam.Source}"));
        pointer.MoveTo(seam.At);
        Assert.That(MergeHints(), Is.EqualTo(new[] { seam.Target }), "格缝悬停提示目标格");
        yield return Capture("chain-seam-hover");
        pointer.Release();
        yield return null;
        Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.Drag(seam.Source, seam.Target)), "格缝松手合成到目标格");
        Assert.That(session.State.Cells[seam.Target], Is.EqualTo(seam.Result));
        yield return WaitSettled();
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        yield return online.AssertConfirmedAsPredicted("格缝合成");

        // 连点发射器：正式棋盘按合成链合出手动发射器（同 PlayRestOfTheDay），点一下选中，再连续三帧各点一次：
        // 发射器在产物飞行中仍可点，花费立即显示。
        for (int i = 0; i < 4 && ProductionStepPicker.FirstManualEmitter(session.Rules, session.State) < 0; i++)
        {
            var pair = ProductionStepPicker.FirstMerge(session.Rules, session.State, mergeOnlyTarget: true);
            Assert.That(pair, Is.Not.Null, "正式棋盘能合成出手动发射器");
            yield return WaitForIdle();
            yield return Drag(pair.Value.Source, pair.Value.Target);
            yield return WaitForPresentation(session);
        }
        Assert.That(ProductionStepPicker.FirstManualEmitter(session.Rules, session.State), Is.GreaterThanOrEqualTo(0),
            "正式棋盘能合成出手动发射器");
        yield return MakeEmptyCells(online, 3);
        int emitter = ProductionStepPicker.FirstManualEmitter(session.Rules, session.State);
        Assert.That(emitter, Is.GreaterThanOrEqualTo(0), "腾格后手动发射器仍在");
        yield return Tap(emitter);
        int beforeTaps = commits.Count;
        int inFlight = 0;
        for (int i = 0; i < 3; i++)
        {
            yield return Tap(emitter);
            inFlight = Math.Max(inFlight, Find("m_tfFly").GetComponentsInChildren<Transform>(true).Count(node => node.name == "m_rectItem"));
        }
        var taps = commits.Skip(beforeTaps).Select(commit => commit.Command).ToArray();
        Assert.That(taps, Has.Length.GreaterThanOrEqualTo(2).And.All.EqualTo(MergeCommand.TapEmitter(emitter)), "连点每帧都提交发射");
        Assert.That(Shown("m_textStamina"), Is.EqualTo(session.State.Stamina.ToString()), "花费立即显示");
        Debug.Log($"[ContinuousPlay] 连点 {taps.Length} 次，同时在飞最多 {inFlight} 枚");
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        AssertTopBar(session.State);
        yield return Capture("chain-emitter-taps");
        yield return online.AssertConfirmedAsPredicted("连点发射器");
        yield return MakeEmptyCells(online, 1);

        // 中断：拿起后切后台，棋子立即回格，旧指针抬手不提交。
        int empty = session.State.States.ToList().IndexOf(CellState.Empty);
        int lifted = Enumerable.Range(0, session.State.Cells.Count)
            .First(cell => MergeCellAccess.CanDrag(session.Rules, session.State, cell));
        pointer = ScreenPointer.Press(CellCenter(lifted), Find($"MergeCell{lifted}"));
        pointer.MoveTo(CellCenter(empty));
        Assert.That(Settling(), Is.True, "拿起");
        int beforePause = commits.Count;
        SimulatePause(true);
        SimulatePause(false);
        Assert.That(Settling(), Is.False, "切后台后棋子立即回格");
        pointer.Release();
        yield return null;
        Assert.That(commits, Has.Count.EqualTo(beforePause), "中断后的旧抬手不提交");
        AssertBoard(session.State);

        // 快速交换：两枚不能合成的棋子交换，松手下一帧趁还在收拢按住源格（可能按到飞回的图标）再拿起，拖到空格。
        var (a, b) = FirstSwap(session);
        int moving = session.State.Cells[a], resting = session.State.Cells[b];
        pointer = ScreenPointer.Press(CellCenter(a), Find($"MergeCell{a}"));
        pointer.MoveTo(CellCenter(b));
        pointer.Release();
        Assert.That(commits[^1].Events.Select(item => item.Kind), Does.Contain(MergeEventKind.PiecesSwapped), "松手交换");
        yield return null;
        Assert.That(Settling(), Is.True, "交换后两枚棋子从松手位置收拢");
        var regrab = ScreenPointer.Press(CellCenter(a));
        regrab.MoveTo(CellCenter(empty));
        regrab.Release();
        yield return null;
        Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.Drag(a, empty)), "收拢中再拿起，按源格提交后的身份移动");
        Assert.That(session.State.Cells[empty], Is.EqualTo(resting));
        Assert.That(session.State.Cells[b], Is.EqualTo(moving));
        yield return WaitSettled();
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        yield return Capture("chain-swap-regrab");
        yield return online.AssertConfirmedAsPredicted("交换与收拢中再拿起");

        // 断网续玩：断开后移动一枚棋子，留在本地等待补发；自动重连恢复后一批补发并得到确认。
        int restores = online.Restores;
        int recoveries = online.Recoveries;
        online.HoldOffline();
        Assert.That(Feedback(), Does.Contain("断网续玩"));
        var move = FirstMove(session);
        yield return Drag(move.Source, move.Target);
        Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的指令留在本地等待补发");
        online.Net.GoOnline();
        yield return WaitForReconnected(online, recoveries);
        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0, "重连后补发得到服务器确认", 60);
        Assert.That(online.Restores, Is.EqualTo(restores), "没有分歧，不整页恢复");
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "断网续玩补发后的状态与本地预测相同");
        AssertBoard(session.State);

        // 交付、领奖与换天；日奖励里有棋子时再从临时奖励仓领一件。
        int day = session.State.Day;
        yield return CompleteDayAndClaim(session, "chain");
        Assert.That(session.State.Day, Is.EqualTo(day + 1));
        int depot = session.State.RewardDepot.Count;
        if (depot > 0)
        {
            yield return WaitFor(() => Exists("MergeRewardDepot"), "临时奖励仓入口出现");
            Find(Find("MergeRewardDepot"), "m_btnDepot").GetComponent<Button>().onClick.Invoke();
            yield return null;
            Assert.That(session.State.RewardDepot.Count, Is.EqualTo(depot - 1), "领取一件临时奖励");
            yield return WaitForPresentation(session);
        }
        Debug.Log($"[ContinuousPlay] 换天到第 {session.State.Day} 天，临时奖励仓领取前 {depot} 件");
        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0, "交付、领奖与换天得到服务器确认", 60);
        AssertServerMatchesPrediction(session, online.ConfirmedState, "换天后的状态与本地预测相同");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        yield return Capture("chain-next-day");

        // GM 离线游玩叠在联机棋盘上：GM 棋盘自己的操作不发给服务器、不改联机进度；关掉后联机棋盘照常操作并得到确认。
        var beforeGm = session.State;
        int sent = online.Sent.Count;
        int beforeGmCommits = commits.Count;
        yield return PopGmBubbleOverOnlineBoard(session);
        // 夹具按事件记下所有会话的提交，GM 棋盘自己的提交也在 commits 里；之后按发出的序号核对确认。
        Assert.That(commits.Count, Is.GreaterThan(beforeGmCommits), "GM 棋盘自己有提交");
        Assert.That(session.State, Is.SameAs(beforeGm), "GM 棋盘的操作不改联机进度");
        Assert.That(online.Sent, Has.Count.EqualTo(sent), "GM 棋盘的操作不发给服务器");
        AssertBoard(session.State);
        // 领完临时奖励仓棋盘可能已满，用一次交换核对联机棋盘照常可操作。
        var last = FirstSwap(session);
        yield return Drag(last.A, last.B);
        Assert.That(commits[^1].Command, Is.EqualTo(MergeCommand.Drag(last.A, last.B)), "关掉 GM 棋盘后联机棋盘照常操作");
        yield return WaitForPresentation(session);
        yield return WaitFor(() => online.Sent.Count == sent + 1 && online.Confirmed == online.Sent.Keys.Last() &&
            session.PendingCount == 0, "关掉 GM 棋盘后的联机操作得到确认", 60);
        Assert.That(online.Sent.Values.Last().Command, Is.EqualTo(MergeCommand.Drag(last.A, last.B)), "发出的是这次交换");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "整局结束时服务器与本地预测相同");
        yield return CaptureSettled("chain-end");
    }

    /// <summary>
    /// 格缝合成的落点：第一对可合成棋子里，目标格有一侧横向邻格不是源格、也不能与源格合成；指针放在目标格往这一侧、
    /// 合成范围内 5 个局部单位处（比邻格中心更近邻格）。
    /// </summary>
    private static (int Source, int Target, int Result, Vector2 At) SeamMerge(IMergeBoardSession session)
    {
        var rules = session.Rules;
        var state = session.State;
        var config = BoardGestureConfigMgr.Instance.Config;
        int width = state.Width;
        foreach (var (source, target) in ProductionStepPicker.Merges(rules, state, mergeOnlyTarget: false))
        {
            foreach (int side in new[] { 1, -1 })
            {
                int column = target % width + side, neighbour = target + side;
                if (column < 0 || column >= width || neighbour == source || MergeCellAccess.CanMerge(rules, state, source, neighbour))
                    continue;
                var rect = ((RectTransform)Find($"MergeCell{target}").transform).rect;
                float reach = (rect.width / 2 + config.TargetEdgePadding) * config.TargetResponseRatio + config.MergeExtraDistance - 5;
                var at = LocalPoint(target, new Vector2(side * reach, 0));
                if (Vector2.Distance(at, CellCenter(neighbour)) < Vector2.Distance(at, CellCenter(target)))
                    return (source, target, rules.Pieces[state.Cells[source]].MergeResultId, at);
            }
        }
        Assert.Fail("正式棋盘上有一对可合成棋子，目标格旁有不能合成的邻格");
        return default;
    }

    /// <summary>两枚能交换的棋子：都能拖起、种类不同、不能合成，目标格允许移动。</summary>
    private static (int A, int B) FirstSwap(IMergeBoardSession session)
    {
        var rules = session.Rules;
        var state = session.State;
        var cells = Enumerable.Range(0, state.Cells.Count).Where(cell => MergeCellAccess.CanDrag(rules, state, cell)).ToArray();
        foreach (int a in cells)
        foreach (int b in cells)
        {
            if (state.Cells[a] != state.Cells[b] && !MergeCellAccess.CanMerge(rules, state, a, b) &&
                MergeCellAccess.Allows(rules, state.States[b], CellAction.Move))
                return (a, b);
        }
        Assert.Fail("棋盘上有两枚能交换的棋子");
        return default;
    }

    /// <summary>
    /// 用界面腾出至少 <paramref name="count"/> 个空格：能合成就合成，合不了就把可入包的棋子拖进背包；等服务器确认。
    /// 快进后的正式棋盘最多腾出约 3 格，要摆更多棋子时换受控规则。
    /// </summary>
    private static IEnumerator MakeEmptyCells(OnlineFixture online, int count)
    {
        var session = online.BoardSession;
        int Empties() => session.State.States.Count(state => state == CellState.Empty);
        for (int i = 0; i < 12 && Empties() < count; i++)
        {
            yield return WaitForIdle();
            var state = session.State;
            var pair = ProductionStepPicker.FirstMerge(session.Rules, state, mergeOnlyTarget: false);
            if (pair != null)
            {
                yield return Drag(pair.Value.Source, pair.Value.Target);
            }
            else
            {
                int stored = Enumerable.Range(0, state.Cells.Count).Where(cell =>
                    MergeCellAccess.CanDrag(session.Rules, state, cell) &&
                    MergeCellAccess.Allows(session.Rules, state.States[cell], CellAction.Store) &&
                    session.Rules.Pieces[state.Cells[cell]].Kind != PieceKind.Emitter).DefaultIfEmpty(-1).First();
                Assert.That(stored, Is.GreaterThanOrEqualTo(0), $"还差 {count - Empties()} 个空格，棋盘上没有可合成或可入包的棋子");
                yield return DragToBag(stored);
            }
            yield return WaitForPresentation(session);
        }
        Assert.That(Empties(), Is.GreaterThanOrEqualTo(count), $"腾出 {count} 个空格");
        yield return WaitForIdle();
        yield return online.AssertConfirmedAsPredicted("合成腾格");
    }

    private static IEnumerator FillByAutoEmitter(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var commits = online.Commits;
        // 新账号棋盘没有空格：连合两次腾出两格。GM 把 804 放到行优先第一个空格，另一格是它的邻格，
        // 第二次合成的结果在八邻格外，留给点击产出腾地方。
        var opening1 = FirstMergeablePair(session);
        yield return Drag(opening1.Source, opening1.Target);
        yield return WaitForPresentation(session);
        // 遮罩翻开帧动画在落地后才播完，播完前合成目标格锁定。
        yield return WaitForIdle();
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
        yield return online.AssertConfirmedAsPredicted("自动补位");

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
        yield return online.AssertConfirmedAsPredicted("点 804 的产出");
        Assert.That(commits.Count(commit => commit.Command.Kind == MergeCommandType.AutoEmit), Is.EqualTo(1),
            "邻格补满后不再自动补位");
    }

    // 按 #191 从开局快照独立推算，先用免费次数，再按付费次数取阶梯价，末档封顶。
    private static (int Stamina, int Diamond, int FreeUsed, int PriceTier)[] ExpectedStaminaPurchases(
        IMergeBoardSession session)
    {
        var opening = session.State;
        var shop = session.Rules.Shop;
        Assert.That((opening.StaminaFreeUsed, opening.StaminaPriceTier), Is.EqualTo((0, 0)),
            "联机新档应未使用免费次数，体力商品从第一档开始");

        var expected = new (int, int, int, int)[2];
        int diamond = opening.Diamond;
        int cap = shop.StaminaCapAfterPurchase;
        int lastTier = shop.StaminaPrices.Count - 1;
        for (int i = 0; i < expected.Length; i++)
        {
            int count = i + 1;
            int free = Math.Min(count, shop.StaminaFreePurchases);
            int paid = count - free;
            int price = paid == 0 ? 0 : shop.StaminaPrices[Math.Min(paid - 1, lastTier)];
            if (diamond < price)
                Assert.Fail($"联机新档第 {count} 次买体力钻石不足，需 {price}，剩余 {diamond}，还差 {price - diamond}");
            long stamina = opening.Stamina + (long)count * shop.StaminaPerPurchase;
            if (stamina > cap)
                Assert.Fail($"联机新档第 {count} 次购买后体力为 {stamina}，上限 {cap}，超出 {stamina - cap}");

            diamond -= price;
            expected[i] = ((int)stamina, diamond, free, Math.Min(paid, lastTier));
        }
        return expected;
    }

    // 正式表与新账号。发射器耗尽体力的触发另由离线用例验证，这里从棋盘的真实开窗入口购买。
    private static IEnumerator BuyFromStaminaPopupOnline(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var expected = ExpectedStaminaPurchases(session);
        var board = (IMergeBoardView)GameModule.UIModule.GetWindow<MergeBoardUI>();
        for (int i = 0; i < expected.Length; i++)
        {
            board.OpenStaminaPopup();
            yield return WaitFor(() => Exists("m_btnBuyStamina") && PlayingAnimations().Length == 0, "在线弹窗已打开");
            int before = online.Commits.Count(commit => commit.Command.Kind == MergeCommandType.BuyStamina);
            yield return ClickDetailButton(Find("m_btnBuyStamina"));
            yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "购买后弹窗关闭");
            yield return WaitForPresentation(session);
            Assert.That(online.Commits.Count(commit => commit.Command.Kind == MergeCommandType.BuyStamina),
                Is.EqualTo(before + 1), "一次点击只提交一条购买指令");
            yield return online.AssertConfirmedAsPredicted($"弹窗第 {i + 1} 次购买");
            var server = MergeGame.Restore(session.Rules, online.ConfirmedState).State;
            foreach (var state in new[] { server, session.State })
                Assert.That((state.Stamina, state.Diamond, state.StaminaFreeUsed, state.StaminaPriceTier),
                    Is.EqualTo(expected[i]), "服务器确认的状态和本地的体力、钻石、已用免费次数及阶梯");
            AssertTopBar(session.State);
        }
        yield return CaptureSettled("online-stamina-popup-confirmed");
    }

    private static IEnumerator BuyStaminaOnline(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var commits = online.Commits;
        var expected = ExpectedStaminaPurchases(session);

        yield return Click(Find("m_btnStaminaAdd"));
        yield return WaitFor(() => Exists(nameof(MergeShopUI)) && Exists("m_btnBuyShopStamina"), "打开商城");
        yield return Click(Find("m_btnBuyShopStamina"));
        Assert.That(commits[^1].Command.Kind, Is.EqualTo(MergeCommandType.BuyStamina), "商城提交买体力");
        yield return WaitForPresentation(session);
        yield return online.AssertConfirmedAsPredicted("在线买第一次体力");
        Assert.That(session.State.Stamina, Is.EqualTo(expected[0].Stamina));
        Assert.That(session.State.Diamond, Is.EqualTo(expected[0].Diamond), "第一次按配置扣钻（有免费次数时不扣）");
        AssertTopBar(session.State);

        int recoveries = online.Recoveries;
        online.HoldOffline();
        Assert.That(Feedback(), Does.Contain("断网续玩"));
        yield return Click(Find("m_btnBuyShopStamina"));
        Assert.That(commits[^1].Command.Kind, Is.EqualTo(MergeCommandType.BuyStamina), "断网续玩中买体力");
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(expected[1].Diamond.ToString()), "钻石立即扣减");
        online.Net.GoOnline();
        yield return WaitForReconnected(online, recoveries);
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "没有分歧，自动重连后商城还开着");
        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0,
            "断网续玩中的购买补发后得到服务器确认", 60);
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "重连确认后服务端状态与本地预测相同");
        Assert.That(session.State.Stamina, Is.EqualTo(expected[1].Stamina));
        Assert.That(session.State.Diamond, Is.EqualTo(expected[1].Diamond));
        AssertTopBar(session.State);
        yield return Capture("online-shop-stamina-confirmed");
    }

    /// <summary>第一对合成：结果取自棋子表，并解开相邻遮罩。合成后的结果与棋盘上另一个同 ID 棋子组成第二对。</summary>
    private static IEnumerator MergeFirstPair(OnlineFixture online, (int Source, int Target, int Result) pair)
    {
        var session = online.BoardSession;
        yield return Drag(pair.Source, pair.Target);
        Assert.That(session.State.Cells[pair.Target], Is.EqualTo(pair.Result), "合成结果取自棋子表");
        Assert.That(online.Commits[^1].Events.Any(item => item.Kind == MergeEventKind.CellStateChanged), Is.True,
            "合成解开了相邻遮罩");
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
    }

    /// <summary>第二对合成：先等棋盘页空闲，第一次合成的表现锁格解除后再拖。</summary>
    private static IEnumerator MergeSecondPair(IMergeBoardSession session, (int Source, int Target, int Result) pair)
    {
        yield return WaitForIdle();
        yield return Drag(pair.Source, pair.Target);
        Assert.That(session.State.Cells[pair.Target], Is.EqualTo(pair.Result));
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
    }

    /// <summary>有分歧时：等会话按服务器快照整页恢复（发出恢复事件、说明栏不再是“正在恢复”），棋盘按恢复后的状态显示完。</summary>
    private static IEnumerator WaitForRestoredPresentation(OnlineFixture online, IMergeBoardSession session, int restores)
    {
        yield return WaitFor(() => online.Restores > restores && !Feedback().Contains("正在恢复"), "按服务器快照恢复", 30);
        yield return WaitForPresentation(session);
    }

    /// <summary>等第 <paramref name="recoveries"/> 次之后的一次自动重连完成。</summary>
    private static IEnumerator WaitForReconnected(OnlineFixture online, int recoveries)
    {
        yield return WaitFor(() => online.Recoveries > recoveries && online.BoardSession.Status == EMergeSessionStatus.Ready,
            "自动重连", 30);
        yield return WaitForPresentation(online.BoardSession);
    }

    /// <summary>断开后等自动重连：没有分歧，不整页恢复。</summary>
    private static IEnumerator ReconnectWithoutRebuild(OnlineFixture online)
    {
        int restores = online.Restores, recoveries = online.Recoveries;
        GameClient.Instance.Disconnect();
        yield return WaitForReconnected(online, recoveries);
        Assert.That(online.Restores, Is.EqualTo(restores), "没有分歧，不整页恢复");
    }

    /// <summary>
    /// 两次合成都确认后，依次做生产、GM 气泡与领取、处置与背包、交付订单与换天，每段结束等服务器确认并核对与预测一致。
    /// <paramref name="offline"/> 为真时每段先断开（断网续玩），操作留在本地，重连后一批补发。
    /// </summary>
    private static IEnumerator PlayRestOfTheDay(OnlineFixture online, bool offline)
    {
        var session = online.BoardSession;
        var commits = online.Commits;
        var batches = online.Batches;
        var confirmedEvents = online.ConfirmedEvents;
        Assert.That(commits, Has.Count.EqualTo(2));
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertServerMatchesPrediction(session, online.ConfirmedState, "服务器确认两次合成后的状态与本地预测相同");
        Assert.That(Feedback(), Does.Not.Contain("待同步"));

        // 生产：在线直接做；断网续玩先断开，操作留在本地，重连后一批补发。
        // 正式配置下合成出手动发射器，点击产出直到有一对能合成，再合成一次。
        int duplicated = confirmedEvents.Count - commits.Sum(commit => commit.Events.Length);
        if (offline)
        {
            online.HoldOffline();
            Assert.That(Feedback(), Does.Contain("断网续玩"));
        }
        for (int i = 0; i < 4 && ProductionStepPicker.FirstManualEmitter(session.Rules, session.State) < 0; i++)
        {
            var pair = ProductionStepPicker.FirstMerge(session.Rules, session.State, mergeOnlyTarget: true);
            Assert.That(pair, Is.Not.Null, "正式棋盘能合成出手动发射器");
            yield return WaitForIdle();
            yield return Drag(pair.Value.Source, pair.Value.Target);
            if (offline && i == 0)
                Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的指令留在本地等待补发");
            yield return WaitForPresentation(session);
        }
        int emitter = ProductionStepPicker.FirstManualEmitter(session.Rules, session.State);
        Assert.That(emitter, Is.GreaterThanOrEqualTo(0), "正式棋盘能合成出手动发射器");
        // 遮罩翻开帧动画在落地后才播完，播完前合成的格子锁定：输入前等棋盘页空闲。
        yield return WaitForIdle();
        int beforeTaps = commits.Count;
        int stamina = session.State.Stamina;
        for (int i = 0; i < 12 && ProductionStepPicker.FirstMerge(session.Rules, session.State, mergeOnlyTarget: false) == null; i++)
            yield return Tap(emitter);
        int outputs = commits.Skip(beforeTaps).Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter);
        Assert.That(outputs, Is.GreaterThanOrEqualTo(2), "发射器至少产出两次");
        Assert.That(session.State.Stamina, Is.EqualTo(stamina - outputs * session.Rules.Settings.EmitterStaminaCost));
        Assert.That(Shown("m_textStamina"), Is.EqualTo(session.State.Stamina.ToString()), "花掉的体力立即扣");
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        var produced = ProductionStepPicker.FirstMerge(session.Rules, session.State, mergeOnlyTarget: false).Value;
        int result = session.Rules.Pieces[session.State.Cells[produced.Source]].MergeResultId;
        yield return Drag(produced.Source, produced.Target);
        Assert.That(session.State.Cells[produced.Target], Is.EqualTo(result), "产出的棋子合成下一级");
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        yield return Capture(offline ? "offline-continue-produced-merged" : "online-produced-merged");
        online.Net.GoOnline();
        yield return WaitFor(() => online.Confirmed == commits.Count, "生产指令全部得到服务器确认", 60);
        Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind),
            Does.Contain(MergeCommandType.TapEmitter), "点击发射器的指令发到了服务器");
        Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
            "服务器确认的产出与合成事件和本地预测逐条相同");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "服务器确认后的状态（含发射器充能）与本地预测相同");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        Assert.That(Feedback(), Does.Not.Contain("待同步"));

        // 气泡 → 收取 → 领取：正式数据下难以自然到达，用 GM 配置表的快捷项生成局面。
        // GM 生成和玩家操作一样是玩法指令：本地立即执行，在线随批同步上报，断网续玩时留在本地等重连补发。
        var putBubble = TbGmConfig.DataList.First(row => row.GmOrder == "merge_put" && row.Num > 0);
        var storeReward = TbGmConfig.DataList.First(row => row.GmOrder == "merge_store");
        string prefix = offline ? "offline-continue" : "online";
        int beforeGm = commits.Count;
        if (offline)
        {
            online.HoldOffline();
            Assert.That(Feedback(), Does.Contain("断网续玩"));
        }
        ClientGM.Instance.HandleClientGm($"{putBubble.GmOrder} {putBubble.OrderID} {putBubble.Num}");
        Assert.That(commits, Has.Count.EqualTo(beforeGm + 1), "GM 生成在本地立即生效");
        if (offline)
            Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的 GM 指令留在本地等待补发");
        int bubble = commits[^1].Events[0].Target;
        Assert.That(session.State.States[bubble], Is.EqualTo(CellState.Bubble));
        Assert.That(session.State.Cells[bubble], Is.EqualTo(putBubble.OrderID));
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        Assert.That(BubbleActive(bubble), Is.True, "GM 生成的气泡显示在棋盘上");

        // 气泡：选中后出现戳破和钻石释放；释放保留里面的资源棋子。
        yield return Tap(bubble);
        yield return WaitFor(() => Exists("m_btnReleaseBubble"), "选中的气泡出现释放按钮");
        int releasePrice = MergeGame.BubbleReleasePrice(session.Rules, session.Project(), bubble);
        AssertPriceLabel("m_tmpReleasePrice", releasePrice, Texts.Get);
        if (!offline)
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Bubble, session.Rules.Settings.BubblePopGold)), "气泡的说明写明戳破得到的金币");
        yield return Capture($"{prefix}-bubble-selected");
        var beforeRelease = session.State;
        yield return ClickDetailButton(Find("m_btnReleaseBubble"));
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False, "钻石释放不需要确认");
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
        yield return WaitFor(() => Exists("MergeRewardDepot"), "临时奖励仓入口出现");
        int claimTarget = session.State.States.ToList().IndexOf(CellState.Empty);
        Find(Find("MergeRewardDepot"), "m_btnDepot").GetComponent<Button>().onClick.Invoke();
        yield return null;
        Assert.That(session.State.RewardDepot, Is.Empty);
        Assert.That(session.State.Cells[claimTarget], Is.EqualTo(storeReward.OrderID), "领取到行优先第一个空格");
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        Assert.That(Exists("MergeRewardDepot"), Is.False, "领完后入口隐藏");
        yield return Capture($"{prefix}-claimed");

        Assert.That(commits.Skip(beforeGm).Select(commit => commit.Command.Kind), Is.EqualTo(new[]
        {
            MergeCommandType.GmPutPiece, MergeCommandType.ReleaseBubble, MergeCommandType.CollectResource,
            MergeCommandType.GmStoreReward, MergeCommandType.ClaimReward
        }));
        online.Net.GoOnline();
        yield return WaitFor(() => online.Confirmed == commits.Count, "GM 生成与气泡、收取、领取指令全部得到服务器确认", 60);
        Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
        {
            MergeCommandType.GmPutPiece, MergeCommandType.ReleaseBubble, MergeCommandType.CollectResource,
            MergeCommandType.GmStoreReward, MergeCommandType.ClaimReward
        }), "GM 生成和后续指令都发到了服务器");
        Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
            "服务器按同一套规则结算 GM 生成：确认的事件和本地预测逐条相同");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "服务器确认后的状态（含气泡和临时奖励仓）与本地预测相同");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        Assert.That(Feedback(), Does.Not.Contain("待同步"));

        // 处置与背包：出售 → 撤销 → 入包 → 扩容 → 出包。可出售的棋子用 GM 指令摆到第一个空格；
        // 在线直接做，断网续玩先断开、重连后一批补发。价格与售价取正式配置。
        var sellable = session.Rules.Pieces.Values.Where(piece => piece.Disposal == PieceDisposal.Sell)
            .OrderBy(piece => piece.Id).First();
        int beforeDisposal = commits.Count;
        if (offline)
        {
            online.HoldOffline();
            Assert.That(Feedback(), Does.Contain("断网续玩"));
        }
        int sellCell = session.State.States.ToList().IndexOf(CellState.Empty);
        ClientGM.Instance.HandleClientGm($"merge_put {sellable.Id}");
        Assert.That(session.State.Cells[sellCell], Is.EqualTo(sellable.Id), "GM 把可出售的棋子摆到第一个空格");
        if (offline)
            Assert.That(Feedback(), Does.Contain("待同步 1"), "断网期间的指令留在本地等待补发");
        yield return WaitForPresentation(session);
        var beforeSale = session.State;

        yield return Tap(sellCell);
        yield return Click(Find("m_btnSell"));
        Assert.That(session.State.Cells[sellCell], Is.Zero);
        Assert.That(session.State.Gold, Is.EqualTo(beforeSale.Gold + sellable.SellPrice), "出售按棋子表的售价加金币");
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        AssertTopBar(session.State);
        if (!offline)
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.UndoSell, sellable.SellPrice)));
        yield return Capture($"{prefix}-sold-undo-button");

        yield return Click(Find("m_btnUndo"));
        Assert.That(session.State.Cells[sellCell], Is.EqualTo(sellable.Id), "撤销把棋子放回原格");
        Assert.That(session.State.Gold, Is.EqualTo(beforeSale.Gold), "撤销扣回金币");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        yield return Capture($"{prefix}-undone");

        yield return DragToBag(sellCell);
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { sellable.Id }));
        Assert.That(session.State.Cells[sellCell], Is.Zero);
        AssertBoard(session.State);
        yield return Click(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包面板");
        yield return WaitForIcons(session);
        AssertBag(session);
        yield return Capture($"{prefix}-bag-stored");

        int capacity = session.State.BackpackCapacity;
        int expandPrice = MergeGame.BackpackExpandPrice(session.Rules, session.State);
        int diamond = session.State.Diamond;
        Assert.That(BagSlot(capacity, "m_textExpandPrice").GetComponent<Text>().text, Is.EqualTo(expandPrice.ToString()));
        yield return Click(BagSlot(capacity, "m_btnExpand").gameObject);
        Assert.That(session.State.BackpackCapacity, Is.EqualTo(capacity + 1));
        Assert.That(session.State.Diamond, Is.EqualTo(diamond - expandPrice), "扩容按扩容表扣钻石");
        AssertBag(session);
        yield return Capture($"{prefix}-bag-expanded");

        yield return Click(BagSlot(0, "m_btnPiece").gameObject);
        Assert.That(session.State.Backpack, Is.Empty);
        Assert.That(session.State.Cells[sellCell], Is.EqualTo(sellable.Id), "出包到行优先第一个空格");
        AssertBag(session);
        yield return Click(Find("m_btnCloseBag"));
        AssertBoard(session.State);
        AssertTopBar(session.State);
        yield return Capture($"{prefix}-bag-taken");

        Assert.That(commits.Skip(beforeDisposal).Select(commit => commit.Command.Kind), Is.EqualTo(new[]
        {
            MergeCommandType.GmPutPiece, MergeCommandType.Sell, MergeCommandType.Undo, MergeCommandType.StoreToBag,
            MergeCommandType.ExpandBag, MergeCommandType.TakeFromBag
        }));
        online.Net.GoOnline();
        yield return WaitFor(() => online.Confirmed == commits.Count, "出售、撤销、入包、扩容、出包全部得到服务器确认", 60);
        Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
        {
            MergeCommandType.Sell, MergeCommandType.Undo, MergeCommandType.StoreToBag, MergeCommandType.ExpandBag,
            MergeCommandType.TakeFromBag
        }), "处置与背包指令都发到了服务器");
        Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
            "服务器确认的处置与背包事件和本地预测逐条相同");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "服务器确认后的状态（含背包和撤销记录）与本地预测相同");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        Assert.That(Feedback(), Does.Not.Contain("待同步"));

        // 订单与换天：交付当天全部订单，领取日奖励，领取表现播完后进入新一天。
        // 在线直接做；断网续玩先断开，交付留在本地，拍照或领取前放行（日程拍照要等服务器确认），重连补发发生在领取途中也不打断。
        int beforeDay = commits.Count;
        int day = session.State.Day;
        int restores = online.Restores;
        Func<IEnumerator> beforeClaim = null;
        if (offline)
        {
            online.HoldOffline();
            Assert.That(Feedback(), Does.Contain("断网续玩"));
            beforeClaim = Release;
            IEnumerator Release()
            {
                online.Net.GoOnline();
                yield break;
            }
        }
        // 出包后棋盘又满了：卖掉那个棋子，腾出一格摆订单要的棋子。
        yield return Tap(sellCell);
        yield return Click(Find("m_btnSell"));
        Assert.That(session.State.Cells[sellCell], Is.Zero);
        yield return CompleteDayAndClaim(session, prefix, beforeClaim);
        Assert.That(online.Restores, Is.EqualTo(restores), "没有整页恢复");
        Assert.That(session.State.Day, Is.EqualTo(day + 1));
        var dayCommands = commits.Skip(beforeDay).Select(commit => commit.Command.Kind).ToArray();
        Assert.That(dayCommands.Count(kind => kind == MergeCommandType.DeliverOrder),
            Is.EqualTo(session.Rules.Days[day - 1].OrderIds.Count), "当天每个订单交付一次");
        const MergeCommandType claimKind = MergeCommandType.ClaimDayReward;
        Assert.That(dayCommands.Count(kind => kind == claimKind), Is.EqualTo(1));
        yield return WaitFor(() => online.Confirmed == commits.Count, "交付订单和领取日奖励全部得到服务器确认", 60);
        Assert.That(batches.SelectMany(batch => batch.Commands).Select(command => command.Kind), Is.SupersetOf(new[]
            { MergeCommandType.DeliverOrder, claimKind }), "交付和领取指令都发到了服务器");
        Assert.That(confirmedEvents.Skip(duplicated), Is.EqualTo(commits.SelectMany(commit => commit.Events)),
            "服务器确认的交付与换天事件和本地预测逐条相同");
        AssertServerMatchesPrediction(session, online.ConfirmedState, "服务器确认后的状态（含经营日和订单）与本地预测相同");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        Assert.That(Feedback(), Does.Not.Contain("待同步"));
        yield return Capture($"{prefix}-day-synced");
    }

    /// <summary>
    /// 联机夹具：把登录指向隔离 Fantasy，记下收发的报文、服务器确认与页面提交，结束时恢复登录配置并重置联机会话。
    /// 场景按需打开三个报文干预：<see cref="WrongVersion"/>、<see cref="HoldFirstConfirmation"/>、<see cref="CorruptFirstRecoveryDigest"/>。
    /// </summary>
    internal sealed class OnlineFixture : IDisposable
    {
        private readonly int m_authPort;
        private readonly int m_gatePort;
        private readonly FuncParamConfig m_config;
        private readonly string m_savedAddress;
        private readonly int m_savedPort;
        private readonly bool m_savedInviteOnly;
        private readonly int m_savedSyncHintDelay;
        private readonly bool m_savedConsent;
        private readonly bool m_savedLogging;
        private readonly float m_savedTimeScale;
        private readonly Func<MergeNetworkKind> m_savedNetworkKind;
        private readonly Func<DateTime> m_savedUtcNow;
        private Session m_replacement;
        private bool m_registered;
        private bool m_authenticated;
        private readonly Func<string> m_savedSaveRoot = MergeDevice.SaveRoot;
        private string m_username = NewUsername();
        private readonly string m_password = Guid.NewGuid().ToString("N");
        private int m_confirmations;
        // 刚收到、客户端还没处理的那一条确认：序号和摘要。
        private (long Sequence, string Digest) m_arriving;

        /// <summary>打开玩法的请求带错误的玩法版本，服务器应回版本不匹配。</summary>
        public bool WrongVersion;
        /// <summary>改写开局请求报告的发布号与协议版本（为空不改）；改写前客户端自己报告的值记在 <see cref="ReportedOpenings"/>。</summary>
        public string OverrideRelease;
        public int? OverrideProtocol;
        public List<(string Release, string Host, int Protocol)> ReportedOpenings { get; } = new();
        /// <summary>改写收到的开局响应，模拟服务器目标缺失或要求换包（真实服务器的这两种由 MergeAuthority 验证）。</summary>
        public Action<G2C_OpenMergeResponse> TamperOpening;
        /// <summary>改写下一条成功的批次确认，模拟旧版确认与目标提示同时到达；用过即清。</summary>
        public Action<G2C_MergeCommandResponse> TamperConfirmation;
        /// <summary>认证和 Gate 地址改用这个主机名，由 <paramref name="lookup"/> 解析（在后台线程执行）；结束时还原。</summary>
        public void UseHostName(string host, Func<System.Net.IPAddress[]> lookup)
        {
            m_config.AuthenticationAddress = m_host = host;
            ServerAddress.Lookup = _ => lookup();
        }

        private string m_host = "127.0.0.1";
        private readonly Func<string, System.Net.IPAddress[]> m_savedLookup = ServerAddress.Lookup;
        /// <summary>每条消息真正发出之前先调用，用来改写请求或在这一刻扣住、丢掉回包。</summary>
        public Action<Session, IMessage> Sending;
        public bool HoldAccountRequest;
        public Action HeldAccount;
        public Action LateAccount;
        public bool OverlapQuery;
        public Action HeldQuery;
        public bool HoldOpening;
        public Action HeldOpening;
        public int GateLogins { get; private set; }
        /// <summary>最近一次发出 Gate 登录、最近一次局内断开的时刻（真实秒）。</summary>
        public double GateLoginAt { get; private set; }
        public double DisconnectedAt { get; private set; }
        public int AuthRequests { get; private set; }
        public int Openings { get; private set; }
        public int FuncQueries { get; private set; }
        /// <summary>暂扣第一条成功的服务器确认，放行函数存进 <see cref="HeldConfirmation"/>，夹具清理时放行。</summary>
        public bool HoldFirstConfirmation;
        public bool CorruptHeldDigest;
        /// <summary>把重连后第一份快照的摘要改坏，客户端应拒绝这份快照。</summary>
        public bool CorruptFirstRecoveryDigest;
        public Action HeldConfirmation;
        /// <summary>接下来几批的确认丢掉：服务器照常结算并存档，客户端等不到回包；丢掉的确认带的事件逐批记进 <see cref="LostEvents"/>。</summary>
        public int LoseConfirmations;
        public List<MergeEvent[]> LostEvents { get; } = new();
        /// <summary>接下来几批的成功确认改写成存档失败；改写时刻记进 <see cref="SaveFailedAt"/>（真实秒）。</summary>
        public int FailSaves;
        public List<double> SaveFailedAt { get; } = new();
        /// <summary>
        /// 写档一直失败：指令批次改成无效分支发出，服务器什么都不结算、不存，回包改写成存档失败；开局同样回存档失败。
        /// 数据库真的写不进时服务器同样什么都不存（#538 实测）。
        /// </summary>
        public bool SavesDown;
        /// <summary>本机玩法目录，换规则的用例在这里交运维命令。</summary>
        public string GameplayHome { get; set; }
        /// <summary>最近一次进入 Gate 的角色。</summary>
        public long Role { get; private set; }
        /// <summary>发出的结清回执（改写前）。</summary>
        public List<(MergeSwitchEntry Entry, string Branch, string Release, long Generation, bool Pending, long Confirmed, long Upper)> Receipts { get; } = new();
        /// <summary>改写发出的结清回执和收到的答复。</summary>
        public Action<C2G_MergeSettleRequest> TamperReceipt;
        public Action<G2C_MergeSettleResponse> TamperRuling;
        /// <summary>接下来几次结清回执的答复丢掉。</summary>
        public int LoseRulings;
        /// <summary>改写下一条指令批次的回包（任何结果），用过即清。</summary>
        public Action<G2C_MergeCommandResponse> TamperReply;
        /// <summary>改写下一批发往服务器的指令，让真实服务器拒绝；<see cref="Batches"/> 记的是改写前的，用过即清。</summary>
        public Action<C2G_MergeCommandRequest> TamperCommands;
        private bool m_losing;
        /// <summary>
        /// 受控服务响应模拟邀请撤销：Gate 登录回授权失效（1015），重新认证回账号不存在（1005），
        /// 开局和指令批次回未认证。真实撤销由服务端 Run-Invite 验证。
        /// </summary>
        public bool Revoked;
        /// <summary>含隔离账号口令的日志条数。</summary>
        public int PasswordLogs { get; private set; }

        public string Password => m_password;
        public QuickAuthSaveData Auth { get; }
        public LoginDataMgr LoginData { get; }
        public IMergeBoardSession BoardSession { get; private set; }
        public bool Mismatch { get; private set; }
        public bool? CancelledConnect { get; private set; }
        public bool ReplacementLoggedIn { get; private set; }
        public bool OtherDeviceLeft { get; private set; }
        /// <summary>收发日志里标为已隐去凭证的报文名。</summary>
        public HashSet<string> Redacted { get; } = new();
        public int Authentications { get; private set; }
        /// <summary>重连后成功打开玩法的次数（不含首次打开）。</summary>
        public int Recoveries { get; private set; }
        /// <summary>客户端按服务器快照恢复（握手校验失败或数据不一致）的次数。</summary>
        public int Restores { get; private set; }
        /// <summary>最近一次打开玩法请求带的上一个分支。</summary>
        public string PreviousBranch { get; private set; } = "";
        public List<(string Branch, (long Sequence, MergeCommandType Kind, int A, int B)[] Commands, long[] Times)> Batches { get; } = new();
        /// <summary>与 <see cref="Batches"/> 逐个对应的发送时刻（真实秒）。</summary>
        public List<double> SentAt { get; } = new();
        public List<MergeEvent> ConfirmedEvents { get; } = new();
        // 客户端已处理的最近一次服务器确认：序号和摘要。
        public long Confirmed { get; private set; }
        public string ConfirmedDigest { get; private set; }

        /// <summary>
        /// 最近一次服务器确认对应的完整状态字节，还没有确认时为空。批次确认不带状态：从开局快照按发给服务器的指令重放，
        /// 重放结果的摘要（覆盖确认序号和全部状态字节）必须等于服务器下发的摘要。不经过客户端会话的预测。
        /// </summary>
        public byte[] ConfirmedState
        {
            get
            {
                if (ConfirmedDigest == null)
                    return null;
                var replay = MergeGame.Restore(BoardSession.Rules, OpeningState);
                // 联机夹具以 Develop 启动，服务器接受 GM；本地重放同样放行 GM。
                foreach (var item in Sent.Where(item => item.Key > OpenedSequence && item.Key <= Confirmed))
                    replay.Submit(item.Value.Command, item.Key, item.Value.Time, allowGm: true);
                Assert.That(replay.ComputeStateDigest(Confirmed), Is.EqualTo(ConfirmedDigest),
                    "从开局快照重放已确认指令的状态摘要与服务器一致");
                return replay.SaveState();
            }
        }

        /// <summary>最近一次以空分支打开（首次登录或重新登录）时服务器下发的快照。</summary>
        public long OpenedSequence { get; private set; } = -1;
        public byte[] OpeningState { get; private set; }
        /// <summary>按序号记录发给服务器的指令（重发覆盖同一序号）。</summary>
        public SortedDictionary<long, (MergeCommand Command, long Time)> Sent { get; } = new();
        /// <summary>服务器对每条指令的拒绝原因。</summary>
        public List<int> ServerRejections { get; } = new();
        public List<MergeCommitted> Commits { get; } = new();
        /// <summary>客户端与隔离服务之间的中转。</summary>
        public WeakNetLink Net { get; }
        /// <summary>客户端看到的网络类型，改了就是切网信号；真正换掉连接用 <c>Net.SwitchNetwork()</c>。</summary>
        public MergeNetworkKind Network = MergeNetworkKind.Wifi;
        /// <summary>系统时间比真实时间快多少，用来模拟在后台待了多久。</summary>
        public TimeSpan ClockSkew;
        /// <summary>改客户端配置里显示“正在同步”的时长（毫秒），结束时还原。</summary>
        public int SyncHintDelay { set => m_config.SyncHintDelay = value; }
        /// <summary>最近一次点“进入游戏”、最近一条指令被本地接受、积压最近一次清空的时刻（真实秒）。</summary>
        public double EnterClickedAt { get; private set; }
        public double CommittedAt { get; private set; }
        public double SyncedAt { get; private set; }

        public OnlineFixture(int authPort, int gatePort, WeakNetProfile weakNet)
        {
            Net = new WeakNetLink(authPort, gatePort, weakNet ?? WeakNetProfile.Clean);
            m_authPort = authPort;
            m_gatePort = gatePort;
            m_config = TbFuncParamConfig.Instance.Data;
            m_savedAddress = m_config.AuthenticationAddress;
            m_savedPort = m_config.AuthenticationPort;
            m_savedInviteOnly = m_config.InviteOnly;
            m_savedSyncHintDelay = m_config.SyncHintDelay;
            Auth = QuickAuthSaveData.Get;
            LoginData = LoginDataMgr.Instance;
            m_savedConsent = LoginData.IsAgreeUserPrivacy;
            m_config.AuthenticationAddress = "127.0.0.1";
            m_config.AuthenticationPort = Net.Auth.Port;
            m_savedLogging = GameClient.Instance.EnableLogMessage;

            MessageLogger.OnSendMessage += OnSend;
            MessageLogger.OnReceiveMessage += OnReceive;
            Application.logMessageReceived += OnLog;
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardChanged(OnChanged);
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardRestored(OnRestored);
            GameEventHelper.AddEvent.GameClientEvent.OnGameConnectionClosed(OnDisconnected);
            m_savedNetworkKind = MergeDevice.NetworkKind;
            m_savedUtcNow = MergeDevice.UtcNow;
            MergeDevice.NetworkKind = () => Network;
            MergeDevice.UtcNow = () => DateTime.UtcNow + ClockSkew;
            MergeDevice.SaveRoot = () => SaveRoot;
            // 联机流程按真实时间等超时和重连，这里加快表现动画，免得两次拖拽之间插进重连。
            m_savedTimeScale = Time.timeScale;
            Time.timeScale = 4f;
            GameClient.Instance.EnableLogMessage = false;
        }

        /// <summary>立刻断开并保持断网：重连一直连不上，直到 <c>Net.GoOnline()</c> 放行。断网期间的操作都留在本地。</summary>
        public void HoldOffline()
        {
            Net.GoOffline();
            GameClient.Instance.Disconnect();
        }

        /// <summary>注册隔离账号、认证并选好 Gate，再发起 Gate 登录（不等结果）。</summary>
        public IEnumerator StartLogin()
        {
            if (!m_registered)
                yield return Register();
            yield return SignIn();
        }

        public IEnumerator Register()
        {
            LoginNetMgr.Instance.RegisterRequest(m_username, m_password).Coroutine();
            yield return WaitFor(() => m_registered, "Authentication 已注册隔离账号");
        }

        /// <summary>
        /// 给客户端注入受控内测配置：先在回环服务端预置隔离账号（相当于受邀账号），再打开内测开关并重开登录页。
        /// 服务端仍是回环环境，内测的服务端拒绝由 Run-Invite 验证。
        /// </summary>
        public IEnumerator EnterInviteMode()
        {
            yield return Register();
            m_config.InviteOnly = true;
            GameModule.UIModule.CloseWindow<MainLoginUI>();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
            yield return WaitFor(() => Exists("m_btnGm") && Exists("m_btnOpenLogin"), "内测登录页已打开");
        }

        public string Username => m_username;

        private static string NewUsername() => $"merge_{Guid.NewGuid():N}".Substring(0, 24);

        /// <summary>没同步完的操作存在这个隔离目录下，结束时删掉。</summary>
        public string SaveRoot { get; } = Path.Combine(Application.temporaryCachePath, $"merge-backlog-{Guid.NewGuid():N}");

        /// <summary>
        /// 之后的登录改用另一个账号，默认是还没注册的新账号；之前账号的收发和提交记录清空。在登录页调用。
        /// </summary>
        public void UseAccount(string username = null)
        {
            m_registered = username != null;
            m_username = username ?? NewUsername();
            Batches.Clear();
            SentAt.Clear();
            Sent.Clear();
            ConfirmedEvents.Clear();
            ServerRejections.Clear();
            Commits.Clear();
        }

        /// <summary>同一账号重新登录，等棋盘打开。</summary>
        public IEnumerator Relogin()
        {
            yield return SignIn();
            yield return WaitForBoard();
        }

        public IEnumerator WaitForBoard()
        {
            yield return WaitFor(() => Exists("MergeCell0"), "重新登录后进入棋盘");
            BoardSession = OnlineSession();
            yield return OpenBoard(BoardSession);
        }

        public IEnumerator SignIn()
        {
            StartAuthentication();
            yield return WaitFor(() => Authenticated, "已认证并选择 Gate");
            yield return Enter();
        }

        /// <summary>提交一次账号认证（不等结果），结果看 <see cref="Authenticated"/>。</summary>
        public void StartAuthentication()
        {
            m_authenticated = false;
            LoginNetMgr.Instance.LoginAuthRequest(m_username, m_password).Coroutine();
        }

        public bool Authenticated => m_authenticated && LoginData.CurServerInfo?.ServerID > 0;

        /// <summary>同意协议并点“进入游戏”，不等结果。</summary>
        public IEnumerator Enter()
        {
            Find("m_toggleUserPrivacy").GetComponent<Toggle>().isOn = true;
            EnterClickedAt = Time.realtimeSinceStartupAsDouble;
            yield return Click(Find("m_btnStartGame"));
        }

        /// <summary>同步成功直达棋盘页，核对权威初始棋盘。</summary>
        public IEnumerator EnterBoard()
        {
            yield return WaitFor(() => Exists("MergeCell0"), "同步快照后直接进入棋盘");
            Assert.That(OpenedSequence, Is.Zero, "新账号的权威快照从序号 0 开始");
            Assert.That(GameModule.UIModule.GetWindow<MainLoginUI>(), Is.Null);
            Assert.That(GameModule.UIModule.GetWindow<GameMainUI>(), Is.Null);
            BoardSession = OnlineSession();
            yield return OpenBoard(BoardSession, "读取权威初始棋盘");
            var opening = BoardSession.State;
            AssertServerMatchesPrediction(BoardSession, OpeningState, "棋盘与服务器初始快照一致");
            Assert.That(opening.Cells, Is.EqualTo(InitialBoard()));
            Assert.That(Math.Abs(opening.LogicalTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds()), Is.LessThan(120),
                "开局逻辑时间是服务器下发的 Unix 秒");
            AssertBoard(opening);
            AssertTopBar(opening);
        }

        public IEnumerator Login()
        {
            yield return StartLogin();
            yield return EnterBoard();
        }

        /// <summary>每到一个检查点：页面提交的指令全部得到服务器确认，服务器回来的事件、状态摘要和完整状态与本地预测一致。</summary>
        public IEnumerator AssertConfirmedAsPredicted(string what)
        {
            var session = BoardSession;
            yield return WaitFor(() => Confirmed == Commits.Count && session.PendingCount == 0,
                $"{what}得到服务器确认，待确认队列清空", 60);
            Assert.That(Sent.Keys, Is.EqualTo(Enumerable.Range(1, Commits.Count).Select(sequence => (long)sequence)),
                "服务器确认序号等于提交条数，发出的序号从 1 连续");
            Assert.That(Sent.Values.Select(item => item.Command), Is.EqualTo(Commits.Select(commit => commit.Command)),
                "发给服务器的指令就是页面提交的指令");
            Assert.That(ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝任何指令");
            Assert.That(ConfirmedEvents, Is.EqualTo(Commits.SelectMany(commit => commit.Events)),
                "服务器确认的事件与本地预测逐条相同");
            AssertServerMatchesPrediction(session, ConfirmedState, $"服务器确认{what}后的状态与本地预测相同");
            Assert.That(Restores, Is.Zero, "全程没有快照恢复");
            Assert.That(session.NeedsReplay, Is.Not.True, "客户端没有丢弃本地操作");
            Assert.That(FeedbackIfShown(), Does.Not.Contain("待同步"));
        }

        public async FTask ConnectAndObserve()
        {
            CancelledConnect = await GameClient.Instance.ConnectAsync("127.0.0.1", m_authPort);
        }

        public async FTask LoginFromAnotherSession(string token, int serverId)
        {
            m_replacement = await Session.Connect($"127.0.0.1:{m_gatePort}", NetworkProtocolType.KCP);
            var request = C2G_LoginRequest.Create();
            request.Token = token;
            request.ServerID = serverId;
            using var response = await m_replacement.Call(request);
            ReplacementLoggedIn = response is G2C_LoginResponse { ErrorCode: 0 };
        }

        /// <summary>规则切换中另一台设备用同一账号登录、开局并声明手里没有队列。不经过中转。</summary>
        public async FTask SettleOnAnotherDevice(string token, int serverId, long generation, Action<MergeSettleDisposition> done)
        {
            await LoginFromAnotherSession(token, serverId);
            var open = C2G_OpenMergeRequest.Create();
            open.PlayVersion = BoardSession.Rules.PlayVersion;
            open.ReleaseId = OnlineMergeBoardSession.LoadedReleaseId;
            open.HostVersion = Application.version;
            open.ProtocolVersion = MergeVersionCheck.ProtocolVersion;
            using var opened = (G2C_OpenMergeResponse)await m_replacement.Call(open);
            var settle = C2G_MergeSettleRequest.Create();
            var state = settle.State = CSMergeSwitchState.Create();
            state.Branch = opened.Branch;
            state.PlayVersion = BoardSession.Rules.PlayVersion;
            state.LoadedReleaseId = OnlineMergeBoardSession.LoadedReleaseId;
            state.Target = CSMergeVersionTarget.Create();
            state.Target.PlayVersion = opened.Target.PlayVersion;
            state.Target.ReleaseId = opened.Target.ReleaseId;
            state.Target.Generation = generation;
            state.Entry = MergeSwitchEntry.ColdLogin;
            state.ConfirmedSequence = state.PendingUpperSequence = opened.Snapshot.ConfirmedSequence;
            state.ConfirmedDigest = opened.Snapshot.Digest;
            using var settled = (G2C_MergeSettleResponse)await m_replacement.Call(settle);
            m_replacement.Dispose();
            done(settled.Disposition);
        }

        /// <summary>另一台设备用同一账号登录并开局两次，服务器的分支换两代；可再走一步 <paramref name="command"/>，然后下线。不经过中转。</summary>
        public async FTask PlayOnAnotherDevice(MergeCommand? command)
        {
            await LoginFromAnotherSession(LoginData.Token, LoginData.CurServerInfo.ServerID);
            string branch = string.Empty;
            long sequence = 0, time = 0;
            for (int i = 0; i < 2; i++)
            {
                var open = C2G_OpenMergeRequest.Create();
                open.PlayVersion = BoardSession.Rules.PlayVersion;
                open.PreviousBranch = branch;
                open.ReleaseId = OnlineMergeBoardSession.LoadedReleaseId;
                open.HostVersion = Application.version;
                open.ProtocolVersion = MergeVersionCheck.ProtocolVersion;
                using var opened = (G2C_OpenMergeResponse)await m_replacement.Call(open);
                Assert.That(opened.Status, Is.EqualTo(MergePlayStatus.Success), "另一台设备开局");
                (branch, sequence, time) = (opened.Branch, opened.Snapshot.ConfirmedSequence, opened.ServerTime);
            }
            if (command is { } move)
            {
                var batch = C2G_MergeCommandRequest.Create();
                batch.PlayVersion = BoardSession.Rules.PlayVersion;
                batch.Branch = branch;
                batch.Commands.Add(MergeCommandEncoder.Encode(sequence + 1, time, move));
                using var confirmed = (G2C_MergeCommandResponse)await m_replacement.Call(batch);
                Assert.That((confirmed.Status, confirmed.Rejections[0]),
                    Is.EqualTo((MergePlayStatus.Success, (int)MergeRejection.None)), "另一台设备走一步");
            }
            m_replacement.Dispose();
            OtherDeviceLeft = true;
        }

        private void OnCommitted(IMergeBoardSession _, MergeCommitted commit)
        {
            Commits.Add(commit);
            CommittedAt = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDisconnected() => DisconnectedAt = Time.realtimeSinceStartupAsDouble;

        private void OnRestored(IMergeBoardSession session)
        {
            Restores++;
            MarkSynced(session);
        }

        // 客户端处理完一条确认后会通知界面刷新。
        private void OnChanged(IMergeBoardSession session)
        {
            if (m_arriving.Digest != null)
                (Confirmed, ConfirmedDigest) = m_arriving;
            MarkSynced(session);
        }

        // 同一次积压清空只记第一次通知的时刻。
        private void MarkSynced(IMergeBoardSession session)
        {
            if (session.PendingCount == 0 && SyncedAt < CommittedAt)
                SyncedAt = Time.realtimeSinceStartupAsDouble;
        }

        private void OnLog(string text, string stack, LogType __)
        {
            if (text.Contains(m_password) || stack.Contains(m_password))
                PasswordLogs++;
            if (!text.Contains("[credentials redacted]"))
                return;
            foreach (string message in new[] { nameof(C2A_RegisterRequest), nameof(C2A_LoginRequest),
                         nameof(A2C_LoginResponse), nameof(C2G_LoginRequest) })
            {
                if (text.Contains(message))
                    Redacted.Add(message);
            }
        }

        private void OnSend(Session session, IMessage message)
        {
            // 只记被测客户端的收发。
            if (ReferenceEquals(session, m_replacement))
                return;
            Sending?.Invoke(session, message);
            if (message is C2A_RegisterRequest or C2A_LoginRequest)
            {
                AuthRequests++;
                if (HoldAccountRequest)
                    DelayResponse(session, release => HeldAccount = release);
            }
            if (message is C2G_LoginRequest)
            {
                GateLogins++;
                GateLoginAt = Time.realtimeSinceStartupAsDouble;
            }
            if (message is C2G_QueryFuncOpenListRequest)
            {
                FuncQueries++;
                if (OverlapQuery && FuncQueries == 1)
                    DelayResponse(session, release => HeldQuery = release);
            }
            if (message is C2G_OpenMergeRequest open)
            {
                Openings++;
                PreviousBranch = open.PreviousBranch;
                if (HoldOpening && string.IsNullOrEmpty(PreviousBranch))
                {
                    DelayResponse(session, release => HeldOpening = release);
                    if (OverlapQuery)
                        FuncOpenNetMgr.Instance.RequestFuncOpenList().Coroutine();
                }
                if (WrongVersion)
                    open.PlayVersion = "merge-fixture-version";
                ReportedOpenings.Add((open.ReleaseId, open.HostVersion, open.ProtocolVersion));
                if (OverrideRelease != null)
                    open.ReleaseId = OverrideRelease;
                if (OverrideProtocol is int protocol)
                    open.ProtocolVersion = protocol;
            }
            if (message is C2G_MergeSettleRequest { State: { } claim } settle)
            {
                Receipts.Add((claim.Entry, claim.Branch, claim.LoadedReleaseId, claim.Target.Generation, claim.HasPendingQueue,
                    claim.ConfirmedSequence, claim.PendingUpperSequence));
                TamperReceipt?.Invoke(settle);
                if (LoseRulings > 0)
                {
                    LoseRulings--;
                    DelayResponse(session, _ => { });
                }
            }
            if (message is C2G_MergeCommandRequest command)
            {
                if (HoldFirstConfirmation && ++m_confirmations == 1)
                    DelayResponse(session, release => HeldConfirmation = release);
                Batches.Add((command.Branch,
                    command.Commands.Select(item => (item.Sequence, (MergeCommandType)item.Kind, item.A, item.B)).ToArray(),
                    command.Commands.Select(item => item.LogicalTime).ToArray()));
                foreach (var item in command.Commands)
                    Sent[item.Sequence] = (MergeCommand.Create((MergeCommandType)item.Kind, item.A, item.B, item.C, item.Ink), item.LogicalTime);
                SentAt.Add(Time.realtimeSinceStartupAsDouble);
                m_losing = LoseConfirmations > 0;
                if (m_losing)
                {
                    LoseConfirmations--;
                    DelayResponse(session, _ => { });
                }
                var tamper = TamperCommands;
                TamperCommands = null;
                tamper?.Invoke(command);
                if (SavesDown)
                    command.Branch = "saves-down";
            }
        }

        private void OnReceive(Session session, IMessage message)
        {
            if (ReferenceEquals(session, m_replacement))
                return;
            if (message is A2C_RegisterResponse register)
                m_registered = register.ErrorCode == 0;
            if (Revoked && message is A2C_LoginResponse revokedLogin)
                revokedLogin.ErrorCode = 1005;
            if (Revoked && message is G2C_LoginResponse revokedGate)
                revokedGate.ErrorCode = 1015;
            if (Revoked && message is G2C_MergeCommandResponse revokedBatch)
                revokedBatch.Status = MergePlayStatus.NotAuthenticated;
            if (Revoked && message is G2C_OpenMergeResponse revokedOpening)
                revokedOpening.Status = MergePlayStatus.NotAuthenticated;
            if (message is G2C_LoginResponse { ErrorCode: 0 } entered)
                Role = (long)entered.PlayerData.RoleID;
            if (message is G2C_MergeSettleResponse ruling)
                TamperRuling?.Invoke(ruling);
            if (message is G2C_MergeCommandResponse reply && TamperReply is { } change)
            {
                TamperReply = null;
                change(reply);
            }
            if (message is A2C_LoginResponse loginResponse)
            {
                m_authenticated = loginResponse.ErrorCode == 0;
                if (!m_authenticated)
                    return;
                Authentications++;
                foreach (var server in loginResponse.ServerInfoList)
                {
                    server.Address = m_host;
                    server.Port = Net.Gate.Port;
                }
            }
            if (SavesDown && message is G2C_OpenMergeResponse refusedOpening)
            {
                refusedOpening.Status = MergePlayStatus.SaveUnavailable;
                return;
            }
            if (SavesDown && message is G2C_MergeCommandResponse refusedBatch)
            {
                refusedBatch.Status = MergePlayStatus.SaveUnavailable;
                refusedBatch.Snapshot = null;
                SaveFailedAt.Add(Time.realtimeSinceStartupAsDouble);
                return;
            }
            if (message is G2C_OpenMergeResponse opened)
            {
                TamperOpening?.Invoke(opened);
                Mismatch = opened.Status == MergePlayStatus.VersionMismatch && opened.Snapshot == null;
                if (opened.Status == MergePlayStatus.Success && string.IsNullOrEmpty(PreviousBranch))
                {
                    (OpenedSequence, OpeningState) = (opened.Snapshot.ConfirmedSequence, opened.Snapshot.State.ToArray());
                }
                if (opened.Status == MergePlayStatus.Success && !string.IsNullOrEmpty(PreviousBranch) &&
                    ++Recoveries == 1 && CorruptFirstRecoveryDigest)
                    opened.Snapshot.Digest = "bad-digest";
            }
            if (message is G2C_MergeCommandResponse { Status: MergePlayStatus.Success } lost && m_losing)
            {
                LostEvents.Add(lost.Events.Select(ReadEvent).ToArray());
                return;
            }
            if (message is G2C_MergeCommandResponse { Status: MergePlayStatus.Success } saved && FailSaves > 0)
            {
                FailSaves--;
                saved.Status = MergePlayStatus.SaveUnavailable;
                saved.Snapshot = null;
                SaveFailedAt.Add(Time.realtimeSinceStartupAsDouble);
                return;
            }
            if (message is G2C_MergeCommandResponse { Status: MergePlayStatus.Success } confirmation)
            {
                var tamper = TamperConfirmation;
                TamperConfirmation = null;
                tamper?.Invoke(confirmation);
                ConfirmedEvents.AddRange(confirmation.Events.Select(ReadEvent));
                ServerRejections.AddRange(confirmation.Rejections);
                if (!HoldFirstConfirmation || m_confirmations != 1)
                    m_arriving = (confirmation.Sequence, confirmation.Snapshot.Digest);
                else if (CorruptHeldDigest)
                    confirmation.Snapshot.Digest = "bad-digest";
            }
        }

        public void Dispose()
        {
            MessageLogger.OnSendMessage -= OnSend;
            MessageLogger.OnReceiveMessage -= OnReceive;
            Application.logMessageReceived -= OnLog;
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardChanged(OnChanged);
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardRestored(OnRestored);
            GameEventHelper.RemoveEvent.GameClientEvent.OnGameConnectionClosed(OnDisconnected);
            Time.timeScale = m_savedTimeScale;
            MergeDevice.NetworkKind = m_savedNetworkKind;
            MergeDevice.UtcNow = m_savedUtcNow;
            ServerAddress.Lookup = m_savedLookup;
            GameClient.Instance.EnableLogMessage = m_savedLogging;
            m_replacement?.Dispose();
            m_config.AuthenticationAddress = m_savedAddress;
            m_config.AuthenticationPort = m_savedPort;
            m_config.InviteOnly = m_savedInviteOnly;
            m_config.SyncHintDelay = m_savedSyncHintDelay;
            Auth.Uid = null;
            LoginData.SetAgreeUserPrivacy(m_savedConsent);
            LoginNetMgr.Instance.ReturnToLogin();
            MergeDevice.SaveRoot = m_savedSaveRoot;
            if (Directory.Exists(SaveRoot))
                Directory.Delete(SaveRoot, true);
            Release(ref LateAccount);
            Release(ref HeldAccount);
            Release(ref HeldQuery);
            Release(ref HeldOpening);
            Release(ref HeldConfirmation);
            Net.Dispose();
        }
    }

    private static MergeEvent ReadEvent(CSMergeEvent item) =>
        new((MergeEventKind)item.Kind, item.Source, item.Target, item.Piece, item.Value);

    private static void DelayResponse(Session session, Action<Action> hold)
    {
        // Session.Call 先登记递增的 RPC ID，再同步通知 OnSend，此时最大 ID 对应当前请求。
        long id = session.Callback.Keys.Max();
        var callback = session.Callback[id];
        var delayed = FTask<IResponse>.Create();
        session.Callback[id] = delayed;
        HoldResponse().Coroutine();

        async FTask HoldResponse()
        {
            IResponse response;
            try
            {
                response = await delayed;
            }
            catch (Exception error)
            {
                callback.SetException(error);
                return;
            }
            hold(() => callback.SetResult(response));
        }
    }

    private static void Release(ref Action pending)
    {
        var release = pending;
        pending = null;
        release?.Invoke();
    }

    internal static IMergeBoardSession OnlineSession() => (IMergeBoardSession)typeof(GameModule)
        .GetProperty("OnlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null); // redline-ok: 反射只用于取得被测联机会话，不用于断言

    /// <summary>
    /// 全部指令确认后，服务器状态（开局快照或 <see cref="OnlineFixture.ConfirmedState"/>）和客户端的预测是同一个状态：逐项比较玩法状态查询能看到的全部内容。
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
        Assert.That(server.OrderFirstNeeds, Is.EqualTo(local.OrderFirstNeeds), because);
        Assert.That(server.DayRewardReady, Is.EqualTo(local.DayRewardReady), because);
        Assert.That(server.AllDaysCompleted, Is.EqualTo(local.AllDaysCompleted), because);
        Assert.That(server.FirstEmissionUsed, Is.EqualTo(local.FirstEmissionUsed), because);
        Assert.That(server.PartyLevels, Is.EqualTo(local.PartyLevels), because);
        Assert.That(server.Photos, Is.EqualTo(local.Photos), because);
        Assert.That((server.AssistStars, server.AssistBoxes, server.AssistBoxesToday),
            Is.EqualTo((local.AssistStars, local.AssistBoxes, local.AssistBoxesToday)), because);
        Assert.That(
            (server.LogicalTime, server.Day, server.Stamina, server.Gold, server.Diamond, server.StaminaAnchor,
                server.SkipChargeCount, server.BackpackCapacity, server.UndoPiece,
                server.UndoCell, server.UndoGold),
            Is.EqualTo((local.LogicalTime, local.Day, local.Stamina, local.Gold, local.Diamond, local.StaminaAnchor,
                local.SkipChargeCount, local.BackpackCapacity, local.UndoPiece,
                local.UndoCell, local.UndoGold)), because);
        for (int cell = 0; cell < local.Cells.Count; cell++)
            Assert.That(server.ChargeEndTime(cell), Is.EqualTo(local.ChargeEndTime(cell)), $"{because}：格 {cell} 的充能结束时间");
        Assert.That(FeedbackIfShown(), Is.Not.EqualTo(G.R(Texts.RestoredReplay)), "客户端没有因为数据不一致丢弃本地操作");
    }

    /// <summary>信息栏的说明和会话状态；开着引导时没有状态就换成短句，这个节点收起，返回空串。</summary>
    private static string FeedbackIfShown() => Exists("m_textFeedback") ? Feedback() : "";
}
