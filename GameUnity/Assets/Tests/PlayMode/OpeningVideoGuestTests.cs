using System;
using System.Collections;
using System.IO;
using DGame;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using static OfflineMergeBoardTests;
using static OpeningVideoTests;

/// <summary>
/// 登录页“游客进入”与 GM 入口的开场视频（spec #472，票 #476）：两个入口共用同一个离线入口方法和同一个“已播放”标记。
/// <see cref="OfflineMergeBoardTests.LoadLogin"/> 把标记预置为 1；本类每个用例自己置 0，并在 finally 里还原标记、音乐音量、内测开关和语言
/// （共享单例，失败也不能污染后续用例）。离线棋盘用独立存档槽。
/// </summary>
public sealed class OpeningVideoGuestTests
{
    /// <summary>标记为 0 时点“游客进入”：离线棋盘窗口出现（保存、清空、关闭可见），视频在其上；结束后标记为 1，退出再进不再播。</summary>
    [UnityTest]
    public IEnumerator GuestEntryOpensTheOfflineBoardAndPlaysTheOpeningOnce() => Run(OnLogin(GuestPlaysOnce));

    private static IEnumerator GuestPlaysOnce()
    {
        Assert.That(Exists("m_btnGuestEnter"), Is.True, "首屏有游客进入");
        yield return Enter(Guest);
        yield return WaitFor(Present, "首次进入出现视频窗口", 5);
        var ui = GameModule.UIModule;
        Assert.That(ui.GetWindow<OpeningVideoUI>().SortingOrder, Is.GreaterThan(ui.GetWindow<GmMergeBoardUI>().SortingOrder),
            "视频窗口在离线棋盘之上");
        foreach (string name in new[] { "m_btnSave", "m_btnClear", "m_btnCloseBoard" })
            Assert.That(Exists(name), Is.True, name + "：离线棋盘保留保存、清空、关闭");
        Assert.That(GameClient.Instance.IsStatusEnter, Is.False, "游客进入不联网");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "播放中还没记标记");

        yield return FinishOpening();
        Assert.That(Exists("MergeCell0"), Is.True, "播完后直接是棋盘");
        yield return CloseBoard();
        yield return Enter(Guest);
        yield return ExpectNoOpening("再次游客进入");
    }

    /// <summary>GM 命令 merge_offline 先进：会播；之后游客进入不再播。</summary>
    [UnityTest]
    public IEnumerator GmEntryPlaysTheOpeningOnceSharedWithGuest() => Run(OnLogin(() => SharedMarker(Gm, Guest)));

    /// <summary>反向：游客进入先播；之后 GM 命令入口不再播。</summary>
    [UnityTest]
    public IEnumerator GuestEntryPlaysTheOpeningOnceSharedWithGm() => Run(OnLogin(() => SharedMarker(Guest, Gm)));

    private static IEnumerator SharedMarker(Func<IEnumerator> first, Func<IEnumerator> second)
    {
        yield return Enter(first);
        yield return WaitFor(Present, "首次进入出现视频窗口", 5);
        yield return FinishOpening();
        yield return CloseBoard();
        yield return Enter(second);
        yield return ExpectNoOpening("另一个入口");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1));
    }

    /// <summary>已播放（标记为 1）后执行 GM 命令 opening_video_reset：标记回到 0，下一次游客进入再播一次视频。</summary>
    [UnityTest]
    public IEnumerator ResetCommandLetsTheOpeningPlayAgain() => Run(OnLogin(ResetThenGuest));

    private static IEnumerator ResetThenGuest()
    {
        LoginSaveData.Get.OpeningVideoPlayed = 1;
        Assert.That(OpeningVideo.Played, Is.True);
        ClientGM.Instance.HandleClientGm("opening_video_reset");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "重置命令清掉标记");
        Assert.That(OpeningVideo.Played, Is.False);
        yield return Enter(Guest);
        yield return WaitFor(Present, "重置后再次进入又出现视频窗口", 5);
        yield return FinishOpening();
    }

    /// <summary>
    /// 游客进入只在首屏（与登录按钮同时）显示：位于登录按钮之下，中英文取文本行；账号弹窗打开、认证后待开始时隐藏；
    /// 连点两次只打开一个棋盘。
    /// </summary>
    [UnityTest]
    public IEnumerator GuestEntryShowsOnlyOnTheFirstScreenAndIgnoresReentry() => Run(OnLogin(FirstScreenOnly));

    private static IEnumerator FirstScreenOnly()
    {
        var shown = new System.Collections.Generic.List<string>();
        foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
        {
            GameModule.LocalizationModule.SetLanguage(locale);
            yield return null;
            Assert.That(Shown("m_textGuestEnter"), Is.EqualTo(G.R(51000237)), locale + "：游客进入取文本行");
            shown.Add(Shown("m_textGuestEnter"));
        }
        Assert.That(shown[0], Is.Not.EqualTo(shown[1]), "中英文文本不同");

        Assert.That(Exists("m_btnOpenLogin") && Exists("m_btnGuestEnter"), Is.True, "首屏两个入口同时显示");
        Assert.That(LoginControlBounds(Find("m_btnGuestEnter")).center.y, Is.LessThan(LoginControlBounds(Find("m_btnOpenLogin")).yMin),
            "游客进入在登录按钮之下");
        yield return TapLoginControl(Find("m_btnOpenLogin"));
        Assert.That(Exists("m_btnGuestEnter"), Is.False, "账号弹窗打开时隐藏");
        yield return TapLoginControl(Find("m_btnCloseAccount"));
        Assert.That(Exists("m_btnGuestEnter") && Exists("m_btnOpenLogin"), Is.True, "收起账号弹窗后恢复首屏");

        GameEvent.Get<ILoginUI>().OnLoginAuthSuccess();
        yield return null;
        Assert.That(Exists("m_btnGuestEnter"), Is.False, "认证后待开始时隐藏");
        Assert.That(Exists("m_btnStartGame"), Is.True);
        yield return ReopenLogin();

        // 连点：同一帧点两次，只打开一个棋盘（全局查找要求名字唯一，开了两个会抛错）。
        var button = Find("m_btnGuestEnter").GetComponent<Button>();
        ClickButton(button);
        ClickButton(button);
        yield return OpenBoard(GameModule.OfflineMergeBoard);
        Assert.That(Exists(nameof(GmMergeBoardUI)), Is.True, "只有一个离线棋盘窗口");
        yield return WaitFor(Present, "首次进入出现视频窗口", 5);
        yield return FinishOpening();
    }

    /// <summary>内测包（InviteOnly）下游客进入同样显示且可用，进入的是不联网的离线棋盘，GM 在线指令仍不放开。</summary>
    [UnityTest]
    public IEnumerator GuestEntryStaysAvailableInTheInviteOnlyBuild() => Run(OnLogin(InviteOnlyGuest, inviteOnly: true));

    private static IEnumerator InviteOnlyGuest()
    {
        Assert.That(TbFuncParamConfig.InviteOnly, Is.True);
        Assert.That(Exists("m_btnGuestEnter"), Is.True, "内测首屏有游客进入");
        // 刚重开的登录页没画过的 Graphic 深度为 -1，射线检测跳过它。
        yield return WaitFor(() => Find("m_btnGuestEnter").GetComponent<Graphic>().depth >= 0, "游客进入画出", 5);
        yield return Enter(Guest);
        yield return WaitFor(Present, "内测下游客进入也播开场视频", 5);
        Assert.That(GameClient.Instance.IsStatusEnter, Is.False, "离线棋盘不联网");
        Assert.That(ClientGM.OnlineAllowed, Is.False, "内测不接受联机 GM 指令");
        yield return FinishOpening();
        Assert.That(Exists("MergeCell0"), Is.True);
    }

    /// <summary>离线棋盘已打开时再执行 GM 命令 merge_offline：不重复打开，也不重载会话、不再播视频。</summary>
    [UnityTest]
    public IEnumerator GmCommandDoesNotReopenAnOpenOfflineBoard() => Run(OnLogin(GmCommandWhileOpen));

    private static IEnumerator GmCommandWhileOpen()
    {
        yield return Enter(Guest);
        yield return WaitFor(Present, "首次进入出现视频窗口", 5);
        yield return FinishOpening();
        var board = GameModule.UIModule.GetWindow<GmMergeBoardUI>();
        var state = GameModule.OfflineMergeBoard.State;
        LoginSaveData.Get.OpeningVideoPlayed = 0;
        ClientGM.Instance.HandleClientGm("merge_offline");
        yield return ExpectNoOpening("棋盘已打开时执行 merge_offline");
        Assert.That(GameModule.UIModule.GetWindow<GmMergeBoardUI>(), Is.SameAs(board), "不重复打开窗口");
        Assert.That(GameModule.OfflineMergeBoard.State, Is.SameAs(state), "不重载会话");
    }

    /// <summary>三档屏幕：游客进入完整落在画面内、位于登录按钮之下且不与它重叠；取图存到截图目录供与原稿并排。</summary>
    [UnityTest]
    public IEnumerator GuestEntryFitsTheLoginPageOnEveryScreen() => Run(OnLogin(FitsEveryScreen));

    private static IEnumerator FitsEveryScreen()
    {
        foreach (var size in s_boardScreens)
        {
            var target = new RenderTexture(size.x, size.y, 24) { name = $"login-guest-{size.x}x{size.y}" };
            var cameras = Camera.allCameras;
            try
            {
                foreach (var camera in cameras)
                    camera.targetTexture = target;
                yield return null;
                yield return null;
                var guest = Find("m_btnGuestEnter");
                var login = Find("m_btnOpenLogin");
                var eye = guest.GetComponentInParent<GraphicRaycaster>().eventCamera;
                var guestRect = ScreenRect(guest, eye);
                var loginRect = ScreenRect(login, eye);
                Assert.That(guestRect.xMin >= -0.5f && guestRect.yMin >= -0.5f && guestRect.xMax <= target.width + 0.5f &&
                            guestRect.yMax <= target.height + 0.5f, Is.True, $"{target.name}：游客进入在画面内 {guestRect}");
                Assert.That(guestRect.yMax, Is.LessThanOrEqualTo(loginRect.yMin), $"{target.name}：游客进入在登录按钮之下");
                yield return CaptureTarget(target, target.name);
            }
            finally
            {
                foreach (var camera in cameras)
                {
                    if (camera != null)
                        camera.targetTexture = null;
                }
                target.Release();
                UnityEngine.Object.Destroy(target);
            }
        }
    }

    private static IEnumerator Guest()
    {
        yield return TapLoginControl(Find("m_btnGuestEnter"));
    }

    /// <summary>登录页 GM 入口 → GM 面板里 merge_offline 那一行（tbgmconfig 快捷项）。</summary>
    private static IEnumerator Gm() => OpenGmBoard(Find("m_btnGm"));

    private static IEnumerator Enter(Func<IEnumerator> entry)
    {
        yield return entry();
        yield return OpenBoard(GameModule.OfflineMergeBoard);
    }

    /// <summary>把视频拨到片尾前，等窗口关闭，标记记为 1。</summary>
    private static IEnumerator FinishOpening()
    {
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        yield return FinishVideo("拨到片尾后视频窗口关闭", 15);
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1), "播完记为已播放");
    }

    private static IEnumerator ExpectNoOpening(string name)
    {
        float until = Time.realtimeSinceStartup + 1.5f;
        while (Time.realtimeSinceStartup < until)
        {
            Assert.That(Present(), Is.False, name + "：已播放不再出现视频窗口");
            yield return null;
        }
        Assert.That(Exists("MergeCell0"), Is.True, name + "：棋盘已打开");
    }

    private static IEnumerator CloseBoard()
    {
        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists(nameof(GmMergeBoardUI)) && Exists("m_btnGuestEnter"), "返回登录页首屏");
    }

    /// <summary>
    /// 登录页上执行场景：标记置 0，离线棋盘用独立存档槽；结束时（含失败）还原标记、音乐音量、内测开关与语言，
    /// 关闭视频与离线棋盘，并重开登录页回到首屏。
    /// </summary>
    private static IEnumerator OnLogin(Func<IEnumerator> scenario, bool inviteOnly = false)
    {
        yield return LoadLogin();
        var save = LoginSaveData.Get;
        int marker = save.OpeningVideoPlayed;
        var audio = GameModule.AudioModule;
        float volume = audio.MusicVolume;
        var config = TbFuncParamConfig.Instance.Data;
        bool savedInvite = config.InviteOnly;
        var language = GameModule.LocalizationModule.CurrentLanguage;
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            save.OpeningVideoPlayed = 0;
            if (inviteOnly)
            {
                config.InviteOnly = true;
                yield return ReopenLogin();
            }
            yield return scenario();
        }
        finally
        {
            GameModule.UIModule.CloseWindow<OpeningVideoUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            audio.MusicVolume = volume;
            config.InviteOnly = savedInvite;
            GameModule.LocalizationModule.SetLanguage(language);
            save.OpeningVideoPlayed = marker;
            GameModule.UIModule.CloseWindow<MainLoginUI>();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }
    }

    [TearDown]
    public void DisposeAbandonedTest() => DisposeAbandoned();
}
