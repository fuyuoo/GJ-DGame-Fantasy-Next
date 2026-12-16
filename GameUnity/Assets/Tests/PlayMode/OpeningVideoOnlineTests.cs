using System;
using System.Collections;
using System.Text.RegularExpressions;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;
using static OnlineMergeBoardTests;
using static OpeningVideoTests;

/// <summary>
/// 联机登录路径的开场视频（spec #472，票 #475）：本机首次登录同步成功后，视频窗口盖在已打开的联机棋盘之上。
/// 其余联机、离线用例由 <see cref="OfflineMergeBoardTests.LoadLogin"/> 把“已播放”预置为 1；本类每个用例自己置 0，
/// 并在 finally 里还原标记和音乐音量（共享单例，失败也不能污染后续用例）。
/// </summary>
public sealed class OpeningVideoOnlineTests
{
    /// <summary>
    /// 先以“已播放”直接进入取首帧，再置 0 重新登录：联机棋盘窗口存在且视频窗口在其上，片尾结束后窗口关闭、标记为 1，
    /// 关窗后第一帧与直接进入的首帧各存一组图供对照；再次登录不再出现视频。
    /// </summary>
    [UnityTest]
    public IEnumerator OpeningVideoOnlinePlaysOverTheBoardThenReveals() => Run(PlayOnline(Unplayed(PlayOverTheBoard)));

    private static IEnumerator PlayOverTheBoard(OnlineFixture online)
    {
        var save = LoginSaveData.Get;
        var ui = GameModule.UIModule;
        save.OpeningVideoPlayed = 1;
        yield return online.Login();
        Assert.That(Present(), Is.False, "已播放时登录不出现视频窗口");
        // 首次登录要注册隔离账号，棋盘上会有“注册成功”提示；重登一次再取直接进入的首帧。
        yield return Reenter(online);
        Assert.That(Present(), Is.False, "已播放时重新登录也不出现视频窗口");
        yield return OpenBoard(OnlineSession());
        yield return WaitForIdle();
        yield return Shoot("opening-online-direct");

        save.OpeningVideoPlayed = 0;
        yield return Reenter(online);
        yield return WaitFor(Present, "登录同步成功后出现视频窗口", 20);
        var board = ui.GetWindow<MergeBoardUI>();
        Assert.That(board, Is.Not.Null, "联机棋盘窗口存在");
        Assert.That(board.UserData, Is.SameAs(OnlineSession()), "棋盘是联机会话的棋盘");
        Assert.That(ui.GetWindow<OpeningVideoUI>().SortingOrder, Is.GreaterThan(board.SortingOrder), "视频窗口在棋盘之上");
        Assert.That(Exists("MergeCell0"), Is.True, "棋盘在视频下面已就绪");
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        Assert.That(save.OpeningVideoPlayed, Is.Zero, "播放中还没记标记");

        yield return FinishVideo("拨到片尾后视频窗口关闭", 15);
        yield return Shoot("opening-online-revealed");
        Assert.That(save.OpeningVideoPlayed, Is.EqualTo(1), "播完记为已播放");
        Assert.That(ui.GetWindow<MergeBoardUI>(), Is.SameAs(board), "揭开的是同一个棋盘窗口");
        yield return WaitFor(() => Player() == null && !HasVideoTexture(), "视频与 RenderTexture 已释放", 5);

        yield return Reenter(online);
        yield return OpenBoard(OnlineSession());
        float until = Time.realtimeSinceStartup + 1.5f;
        while (Time.realtimeSinceStartup < until)
        {
            Assert.That(Present(), Is.False, "再次登录不再出现视频窗口");
            yield return null;
        }
        Assert.That(save.OpeningVideoPlayed, Is.EqualTo(1));
    }

    /// <summary>
    /// 视频期间对棋盘格（拖拽合成）、背包、商城入口的真实指针点击都落在视频窗口上，棋盘状态、指令序号和体力不变；
    /// 视频结束后同样的点击生效。
    /// </summary>
    [UnityTest]
    public IEnumerator OpeningVideoBlocksBoardInputWhilePlaying() => Run(PlayOnline(Unplayed(BlockInput)));

    private static IEnumerator BlockInput(OnlineFixture online)
    {
        var ui = GameModule.UIModule;
        yield return online.StartLogin();
        yield return WaitFor(Present, "登录同步成功后出现视频窗口", 20);
        yield return online.EnterBoard();
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        var session = online.BoardSession;
        var pair = FirstMergeablePair(session);
        var state = session.State;
        var stamina = state.Stamina;
        int commits = online.Commits.Count, sent = online.Sent.Count;
        long confirmed = online.Confirmed;

        var drag = ScreenPointer.Press(CellCenter(pair.Source));
        AssertCovered(drag, "棋盘格");
        drag.MoveTo(CellCenter(pair.Target));
        drag.Release();
        yield return null;
        yield return PressAndRelease(ScreenCenter(Find("m_btnBag")), "背包入口");
        // 商城入口在顶栏里：视频期间棋盘藏起来，顶栏在屏外上方（开局入场的起点），根本点不到。
        Assert.That(((MergeBoardUI)ui.GetWindow<MergeBoardUI>()).Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Hidden),
            "视频期间顶栏与商城入口藏在屏外");
        yield return WaitFrames(10);
        Assert.That(session.State, Is.SameAs(state), "棋盘快照没变");
        Assert.That(session.State.Cells[pair.Source], Is.EqualTo(state.Cells[pair.Source]), "源格棋子还在");
        Assert.That(session.State.Stamina, Is.EqualTo(stamina), "体力不变");
        Assert.That((online.Commits.Count, online.Sent.Count, online.Confirmed), Is.EqualTo((commits, sent, confirmed)),
            "没有新指令，确认序号不变");
        Assert.That(ui.GetWindow<MergeBackpackUI>(), Is.Null, "背包没打开");
        Assert.That(ui.GetWindow<MergeShopUI>(), Is.Null, "商城没打开");
        Assert.That(Present(), Is.True, "点击没有关掉视频");

        yield return FinishVideo("拨到片尾后视频窗口关闭", 15);
        yield return WaitForIdle();

        yield return PressAndRelease(ScreenCenter(Find("m_btnBag")), "视频结束后的背包入口", covered: false);
        yield return WaitFor(() => ui.GetWindow<MergeBackpackUI>() != null, "视频结束后点背包生效", 5);
        ui.CloseWindow<MergeBackpackUI>();
        yield return WaitFor(() => ui.GetWindow<MergeBackpackUI>() == null, "背包关闭");
        yield return PressAndRelease(ScreenCenter(Find("m_btnShop")), "视频结束后的商城入口", covered: false);
        yield return WaitFor(() => ui.GetWindow<MergeShopUI>() != null, "视频结束后点商城生效", 5);
        ui.CloseWindow<MergeShopUI>();
        yield return WaitFor(() => ui.GetWindow<MergeShopUI>() == null, "商城关闭");
        yield return WaitForIdle();
        yield return Drag(pair.Source, pair.Target);
        Assert.That(session.State.Cells[pair.Target], Is.EqualTo(pair.Result), "视频结束后同样的拖拽合成生效");
        yield return WaitFor(() => online.Commits.Count == commits + 1, "合成提交了一条指令", 5);
    }

    /// <summary>
    /// 视频期间回到登录页（登录页的取消、同步失败走同一条清理）或授权被撤销（顶号一类的服务器拒绝）：
    /// 视频窗口与棋盘一起关闭，视频与音量被还原，标记仍为 0，下次进入再播。
    /// </summary>
    [UnityTest]
    public IEnumerator OpeningVideoClosesWithTheBoardWhenTheSessionEnds() => Run(PlayOnline(Unplayed(CloseWithTheSession)));

    private static IEnumerator CloseWithTheSession(OnlineFixture online)
    {
        var ui = GameModule.UIModule;
        var save = LoginSaveData.Get;
        var audio = GameModule.AudioModule;
        float volume = audio.MusicVolume;
        yield return online.EnterInviteMode();
        yield return online.StartLogin();
        yield return WaitFor(Present, "登录同步成功后出现视频窗口", 20);
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        Assert.That(ui.GetWindow<MergeBoardUI>(), Is.Not.Null);

        LoginNetMgr.Instance.ReturnToLogin();
        yield return WaitFor(() => Exists("m_btnOpenLogin") && !Present() && ui.GetWindow<MergeBoardUI>() == null,
            "回到登录页时视频窗口与棋盘一起关闭", 10);
        yield return WaitFor(() => Player() == null && !HasVideoTexture(), "视频与 RenderTexture 已释放", 5);
        Assert.That(save.OpeningVideoPlayed, Is.Zero, "被打断不记已播放");
        Assert.That(audio.MusicVolume, Is.EqualTo(volume), "被打断后音乐音量恢复为播放前的值");

        yield return online.SignIn();
        yield return WaitFor(Present, "标记仍为 0，下次进入再播", 20);
        yield return WaitFor(Playing, "再次播放", 20);

        online.Revoked = true;
        LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(G.R(Texts.LoginExpired))));
        GameClient.Instance.Disconnect();
        yield return WaitFor(() => Exists("m_btnOpenLogin") && !Present() && ui.GetWindow<MergeBoardUI>() == null &&
                                   TipText() == G.R(Texts.LoginExpired), "授权被撤销时视频窗口与棋盘一起关闭，回到登录页", 30);
        yield return WaitFor(() => Player() == null && !HasVideoTexture(), "视频与 RenderTexture 已释放", 5);
        Assert.That(save.OpeningVideoPlayed, Is.Zero, "被撤销也不记已播放");
        Assert.That(audio.MusicVolume, Is.EqualTo(volume), "被撤销后音乐音量恢复为播放前的值");
    }

    /// <summary>把“已播放”置 0 再执行场景，结束时（含失败）还原标记、音乐音量并关掉残留的视频窗口。</summary>
    private static Func<OnlineFixture, IEnumerator> Unplayed(Func<OnlineFixture, IEnumerator> scenario) =>
        online => RunUnplayed(online, scenario);

    private static IEnumerator RunUnplayed(OnlineFixture online, Func<OnlineFixture, IEnumerator> scenario)
    {
        var save = LoginSaveData.Get;
        int marker = save.OpeningVideoPlayed;
        var audio = GameModule.AudioModule;
        float volume = audio.MusicVolume;
        try
        {
            save.OpeningVideoPlayed = 0;
            yield return scenario(online);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<OpeningVideoUI>();
            audio.MusicVolume = volume;
            save.OpeningVideoPlayed = marker;
        }
    }

    /// <summary>回到登录页后用同一个隔离账号重新登录，等联机棋盘窗口打开。</summary>
    private static IEnumerator Reenter(OnlineFixture online)
    {
        var ui = GameModule.UIModule;
        LoginNetMgr.Instance.ReturnToLogin();
        yield return WaitFor(() => Exists("m_btnOpenLogin") && ui.GetWindow<MergeBoardUI>() == null, "回到登录页", 10);
        yield return online.SignIn();
        yield return WaitFor(() => ui.GetWindow<MergeBoardUI>() != null && Exists("MergeCell0"), "重新登录后打开联机棋盘", 30);
    }

    /// <summary>截图目录存在时连拍三帧：第一帧就是当前可见帧。</summary>
    private static IEnumerator Shoot(string prefix)
    {
        if (Shooting)
            yield return CaptureSequence(prefix, 3, 0.1f);
    }

    private static IEnumerator PressAndRelease(Vector2 point, string what, bool covered = true)
    {
        var pointer = ScreenPointer.Press(point);
        if (covered)
            AssertCovered(pointer, what);
        pointer.Release();
        yield return null;
    }

    /// <summary>按下点落在视频窗口上，而不是棋盘页上的节点。</summary>
    private static void AssertCovered(ScreenPointer pointer, string what)
    {
        var hit = pointer.Data.pointerPressRaycast.gameObject;
        Assert.That(hit != null && hit.transform.IsChildOf(Find("m_canvasGroupOpening").transform), Is.True,
            $"{what}：点击落在视频窗口上，实际命中 {hit?.name}");
    }

    private static IEnumerator WaitFrames(int frames)
    {
        for (int i = 0; i < frames; i++)
            yield return null;
    }

    [TearDown]
    public void DisposeAbandonedTest() => DisposeAbandoned();
}
