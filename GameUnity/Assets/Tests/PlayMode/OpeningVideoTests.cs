using System;
using System.Collections;
using System.Linq;
using DGame;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.Video;
using static OfflineMergeBoardTests;
using Object = UnityEngine.Object;

/// <summary>
/// 开场视频窗口与统一入口（spec #472，票 #474）：先打开 GM 离线棋盘，再调用统一入口，视频窗口盖在棋盘之上。
/// 视频是约 17 秒的真实资源，用例通过把 <see cref="VideoPlayer.time"/> 拨到片尾附近触发结束，不等满时长。
/// 夹具把“已播放”标记置 0，并在 finally 里还原标记、音乐音量和被改的配置值：共享单例，失败也不能污染后续用例。
/// </summary>
public sealed partial class OpeningVideoTests
{
    private const string MISSING_ADDRESS = "OpeningVideoMissing";

    [UnityTest]
    public IEnumerator OpeningVideoSkipAppearsAfterTheConfiguredDelay() => Run(OnBoard(SkipAppears, skipDelay: 2000));

    private static IEnumerator SkipAppears()
    {
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        var ui = GameModule.UIModule;
        Assert.That(ui.GetWindow<OpeningVideoUI>().SortingOrder, Is.GreaterThan(ui.GetWindow<GmMergeBoardUI>().SortingOrder),
            "视频窗口在棋盘之上");
        Assert.That(Exists("MergeCell0"), Is.True, "棋盘仍在视频下面");
        var player = Player();
        Assert.That(player.time * 1000, Is.LessThan(2000), "还没到配置的延迟");
        Assert.That(Exists("m_btnSkipOpening"), Is.False, "延迟前跳过不可见");

        yield return WaitFor(() => Exists("m_btnSkipOpening"), "延迟后出现跳过", 10);
        Assert.That(player.time * 1000, Is.GreaterThanOrEqualTo(2000), "跳过在配置的延迟之后才出现");
        yield return ClickSkip();
        yield return WaitFor(() => !Present(), "点跳过后窗口关闭", 5);
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1), "跳过记为已播放");
        Assert.That(Exists("MergeCell0"), Is.True, "跳过后直接是棋盘");
    }

    [UnityTest]
    public IEnumerator OpeningVideoEndsWhenThePlayerReachesTheLastFrame() => Run(OnBoard(EndsAtLastFrame));

    private static IEnumerator EndsAtLastFrame()
    {
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        var player = Player();
        Assert.That(player.canSetTime, Is.True);
        Assert.That(player.audioTrackCount, Is.GreaterThan((ushort)0), "视频带声音轨");
        yield return FinishVideo("拨到片尾后窗口关闭", 10);
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1), "播完记为已播放");
        yield return WaitFor(() => Player() == null && !HasVideoTexture(), "视频与 RenderTexture 已释放", 5);
        Assert.That(Exists("MergeCell0"), Is.True, "播完后直接是棋盘");
    }

    [UnityTest]
    public IEnumerator OpeningVideoFailureStillOpensTheBoard() => Run(OnBoard(FailsToTheBoard, address: MISSING_ADDRESS));

    private static IEnumerator FailsToTheBoard()
    {
        yield return WaitFor(() => !Present(), "资源缺失时窗口直接关闭", 5);
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1), "失败也记为已播放");
        Assert.That(Exists("MergeCell0"), Is.True, "棋盘仍在");
        yield return WaitFor(() => Player() == null && !HasVideoTexture(), "没有残留的视频与 RenderTexture", 5);
    }

    [UnityTest]
    public IEnumerator OpeningVideoLowersMusicVolumeAndRestoresIt() => Run(OnBoard(VolumeFollowsThePlayback, play: false, skipDelay: 1000));

    private static IEnumerator VolumeFollowsThePlayback()
    {
        string real = TbFuncParamConfig.OpeningVideoAddress;
        yield return VolumeRound("跳过", SkipOnceShown, real);
        yield return VolumeRound("播完", ReachLastFrame, real);
        // 失败在 OnCreate 里同步结束，音量在淡出开始时就恢复（spec #481），窗口打开后看不到压低的音量。
        yield return VolumeRound("失败", Nothing, MISSING_ADDRESS, lowered: false);
    }

    private static IEnumerator SkipOnceShown()
    {
        yield return WaitFor(() => Exists("m_btnSkipOpening"), "出现跳过", 10);
        yield return ClickSkip();
    }

    /// <summary>用真实指针点跳过。刚激活的按钮在画布重建前深度为 -1，射线会跳过它，要等画出来再点。</summary>
    private static IEnumerator ClickSkip()
    {
        yield return WaitFor(() => Exists("m_btnSkipOpening") && Find("m_btnSkipOpening").GetComponent<Graphic>().depth >= 0,
            "跳过按钮画出", 5);
        var button = Find("m_btnSkipOpening");
        ScreenPointer.Press(ScreenCenter(button), button).Release();
    }

    private static IEnumerator ReachLastFrame()
    {
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        SeekToEnd();
    }

    /// <summary>距片尾的余量：留够让播放器自己走到末尾并触发 loopPointReached。</summary>
    internal const double END_MARGIN_SECONDS = 0.3;

    /// <summary>把视频拨到片尾前，不等窗口关闭。</summary>
    internal static void SeekToEnd()
    {
        var player = Player();
        player.time = player.length - END_MARGIN_SECONDS;
    }

    /// <summary>把视频拨到片尾前，等窗口关闭。</summary>
    internal static IEnumerator FinishVideo(string expected, float seconds)
    {
        SeekToEnd();
        yield return WaitFor(() => !Present(), expected, seconds);
    }

    private static IEnumerator Nothing()
    {
        yield break;
    }

    private static IEnumerator VolumeRound(string name, Func<IEnumerator> end, string address, bool lowered = true)
    {
        var audio = GameModule.AudioModule;
        LoginSaveData.Get.OpeningVideoPlayed = 0;
        const float before = 0.6f;
        audio.MusicVolume = before;
        if (Mathf.Abs(audio.MusicVolume - before) > 1e-4f)
            Assert.Ignore("音频被禁用，音乐音量不可设置");
        TbFuncParamConfig.Instance.Data.OpeningVideoAddress = address;
        Assert.That(OpeningVideo.PlayIfNeeded(IntroBoard()), Is.True, name + "：未播放时打开窗口");
        yield return WaitFor(Present, name + "：窗口打开", 5);
        if (lowered)
            Assert.That(audio.MusicVolume, Is.LessThanOrEqualTo(0.0002f), name + "：播放期间音乐音量压到最小");
        yield return end();
        yield return WaitFor(() => !Present(), name + "：窗口关闭", 10);
        Assert.That(audio.MusicVolume, Is.EqualTo(before), name + "：结束后恢复为播放前的值");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1), name + "：记为已播放");
    }

    [UnityTest]
    public IEnumerator OpeningVideoIgnoresEscAndBackKey() => Run(OnBoard(IgnoresEscape));

    private static IEnumerator IgnoresEscape()
    {
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        // 安卓返回键在输入系统里就是 Escape 键。
        yield return PressBoardEscape();
        Assert.That(Present(), Is.True, "Esc 不关视频");
        Assert.That(GameModule.UIModule.GetAndCloseTopWindow((int)UILayer.System), Is.False, "返回键不关视频");
        Assert.That(Present(), Is.True);
        Assert.That(Player().isPlaying, Is.True, "视频仍在播放");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "没有结束就不记标记");
        Assert.That(Exists("MergeCell0"), Is.True, "棋盘没被关");
    }

    /// <summary>三档屏幕：视频铺满窗口无黑边，按视频比例等比放大，取图存到截图目录。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoFillsTheWindowOnEveryScreen() => Run(OnBoard(FillsEveryScreen, play: false));

    private static IEnumerator FillsEveryScreen()
    {
        foreach (var size in s_boardScreens)
        {
            var target = new RenderTexture(size.x, size.y, 24) { name = $"opening-video-{size.x}x{size.y}" };
            var cameras = Camera.allCameras;
            try
            {
                foreach (var camera in cameras)
                    camera.targetTexture = target;
                yield return null;
                LoginSaveData.Get.OpeningVideoPlayed = 0;
                Assert.That(OpeningVideo.PlayIfNeeded(IntroBoard()), Is.True);
                yield return WaitFor(Playing, $"{target.name}：开场视频出画面", 20);
                yield return null;
                var video = Find("m_rimgOpeningVideo");
                var eye = video.GetComponentInParent<GraphicRaycaster>().eventCamera;
                var shown = ScreenRect(video, eye);
                Assert.That(shown.xMin, Is.LessThanOrEqualTo(0.5f), $"{target.name}：左边铺满");
                Assert.That(shown.yMin, Is.LessThanOrEqualTo(0.5f), $"{target.name}：下边铺满");
                Assert.That(shown.xMax, Is.GreaterThanOrEqualTo(target.width - 0.5f), $"{target.name}：右边铺满");
                Assert.That(shown.yMax, Is.GreaterThanOrEqualTo(target.height - 0.5f), $"{target.name}：上边铺满");
                var player = Player();
                Assert.That(shown.width / shown.height, Is.EqualTo((float)player.width / player.height).Within(0.01f),
                    $"{target.name}：按视频比例等比放大，不拉伸");
                yield return CaptureTarget(target, target.name);
            }
            finally
            {
                GameModule.UIModule.CloseWindow<OpeningVideoUI>();
                foreach (var camera in cameras.Where(camera => camera != null))
                    camera.targetTexture = null;
                target.Release();
                Object.Destroy(target);
            }
            yield return WaitFor(() => Player() == null, $"{size}：关闭后视频已释放", 5);
        }
    }

    internal static bool Present() => GameModule.UIModule.GetWindow<OpeningVideoUI>() != null;

    internal static VideoPlayer Player() => Object.FindObjectsOfType<VideoPlayer>().SingleOrDefault();

    internal static bool Playing()
    {
        var player = Player();
        return player != null && player.isPlaying && player.frame >= 1 && Exists("m_rimgOpeningVideo")
            && Find("m_rimgOpeningVideo").GetComponent<RawImage>().enabled;
    }

    internal static bool HasVideoTexture() => Resources.FindObjectsOfTypeAll<RenderTexture>().Any(texture => texture.name == "OpeningVideoRT");

    /// <summary>
    /// 先打开 GM 离线棋盘（独立存档槽），把标记置 0，再按需调用统一入口并执行场景；结束时（含失败）还原标记、音乐音量与被改的配置值。
    /// </summary>
    private static IEnumerator OnBoard(Func<IEnumerator> scenario, bool play = true, int? skipDelay = null, string address = null)
    {
        yield return LoadLogin();
        using var opening = new OpeningVideoScope();
        using var scope = new SessionScope();
        var data = TbFuncParamConfig.Instance.Data;
        try
        {
            var session = scope.Open();
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            LoginSaveData.Get.OpeningVideoPlayed = 0;
            if (skipDelay.HasValue)
                data.OpeningVideoSkipDelay = skipDelay.Value;
            if (address != null)
                data.OpeningVideoAddress = address;
            if (play)
            {
                Assert.That(OpeningVideo.PlayIfNeeded(IntroBoard()), Is.True, "未播放时统一入口打开视频窗口");
                yield return WaitFor(Present, "视频窗口打开", 5);
            }
            yield return scenario();
        }
        finally
        {
            GameModule.UIModule.CloseWindow<OpeningVideoUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        }
    }

    /// <summary>
    /// 开场视频的现场：记下进入时的“已播放”标记、音乐音量和视频配置，释放时还原。声明在 <see cref="SessionScope"/> 之前，会话先还原。
    /// 视频窗口由用例在 <c>finally</c> 里先关掉：关窗自己会恢复音量。
    /// </summary>
    internal sealed class OpeningVideoScope : IDisposable
    {
        private readonly int m_played = LoginSaveData.Get.OpeningVideoPlayed;
        private readonly float m_volume = GameModule.AudioModule.MusicVolume;
        private readonly string m_address = TbFuncParamConfig.Instance.Data.OpeningVideoAddress;
        private readonly int m_skipDelay = TbFuncParamConfig.Instance.Data.OpeningVideoSkipDelay;

        public void Dispose()
        {
            GameModule.AudioModule.MusicVolume = m_volume;
            var data = TbFuncParamConfig.Instance.Data;
            data.OpeningVideoAddress = m_address;
            data.OpeningVideoSkipDelay = m_skipDelay;
            LoginSaveData.Get.OpeningVideoPlayed = m_played;
        }
    }

    [TearDown]
    public void DisposeAbandonedTest() => DisposeAbandoned();
}
