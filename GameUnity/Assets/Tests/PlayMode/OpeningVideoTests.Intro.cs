using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 开场视频窗口与棋盘开局入场的接入（spec #481 V3，票 #484）：窗口创建时棋盘藏起来，播完、跳过、失败都在淡出开始的同一帧入场，
/// 窗口等淡出与入场都完成才关，被打断、窗口加载失败、<c>OnCreate</c> 中途失败、棋盘先销毁各走各的收尾。
/// 要冻住入场、单看窗口的用例按 0 倍速走（<see cref="OfflineMergeBoardTests.AtTimeScale"/>）：窗口淡出用不受缩放的时间，入场补间用受缩放的时间。
/// </summary>
public sealed partial class OpeningVideoTests
{
    private static IMergeBoardSession BoardSession() => (IMergeBoardSession)s_sessionField.GetValue(null);

    private static CanvasGroup OpeningGroup() => Find("m_canvasGroupOpening").GetComponent<CanvasGroup>();

    /// <summary>窗口正在淡出：淡出补间在跑。</summary>
    private static bool Fading() => Present() && DOTween.IsTweening(OpeningGroup());

    private static MergeBoardIntro.Phase IntroState() => IntroBoard().Intro.State;

    /// <summary>棋盘页空闲、入场部件未启用，各节点与 <paramref name="rest"/> 相等。</summary>
    private static void AssertBoardSettled((string Name, Vector3 Scale, Vector2 Position)[] rest, string when)
    {
        var board = IntroBoard();
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Off), $"{when}：入场部件未启用");
        Assert.That(board.Idle, Is.True, $"{when}：棋盘页空闲");
        AssertIntroPose(board, BoardSession().State, rest, $"{when}：棋盘各节点是终值");
        Assert.That(board.rectTransform.GetComponentsInChildren<UnityEngine.UI.Image>(true).Any(image => image.name == "IntroDim"), Is.False,
            $"{when}：压暗遮罩已移除");
    }

    /// <summary>把音乐音量设成已知值；音频被禁用时跳过用例。</summary>
    private static float SetKnownVolume()
    {
        const float before = 0.6f;
        GameModule.AudioModule.MusicVolume = before;
        if (Mathf.Abs(GameModule.AudioModule.MusicVolume - before) > 1e-4f)
            Assert.Ignore("音频被禁用，音乐音量不可设置");
        return before;
    }

    private static IEnumerator HoldFor(float seconds, Action each)
    {
        float until = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < until)
        {
            each();
            yield return null;
        }
    }

    /// <summary>窗口创建后、视频播放期间，棋盘处于藏起来：棋子、订单卡、顶栏不可见，棋盘页不空闲。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoHidesTheBoardWhileItPlays() => Run(OnBoard(HidesTheBoardWhilePlaying));

    private static IEnumerator HidesTheBoardWhilePlaying()
    {
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        yield return null;
        Assert.That(IntroState(), Is.EqualTo(MergeBoardIntro.Phase.Hidden), "播放期间棋盘藏起来");
        AssertIntroHidden(IntroBoard(), BoardSession().State, "视频播放中");
    }

    /// <summary>播完：窗口开始淡出的同一帧棋盘开始入场。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoCompletionStartsTheIntroWithTheFade() =>
        Run(OnBoard(() => IntroStartsWithTheFade(ReachLastFrame)));

    /// <summary>跳过：窗口开始淡出的同一帧棋盘开始入场。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoSkipStartsTheIntroWithTheFade() =>
        Run(OnBoard(() => IntroStartsWithTheFade(SkipOnceShown), skipDelay: 1000));

    private static IEnumerator IntroStartsWithTheFade(Func<IEnumerator> end)
    {
        var board = IntroBoard();
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Hidden), "结束前棋盘藏着");
        yield return end();
        yield return WaitFor(() => board.Intro.State != MergeBoardIntro.Phase.Hidden, "结束后棋盘开始入场", 10);
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Playing), "棋盘在入场");
        Assert.That(Fading(), Is.True, "入场开始的这一帧，窗口已经开始淡出");
        Assert.That(Present(), Is.True, "此时窗口还在");
    }

    /// <summary>
    /// 播放失败（资源缺失在 <c>OnCreate</c> 内同步失败）：统一入口返回时棋盘已藏起来并开始入场、窗口开始淡出，入场没有被起点覆盖；
    /// 之后棋盘入场播完回到终态。
    /// </summary>
    [UnityTest]
    public IEnumerator OpeningVideoFailureStartsTheIntroInTheSameFrame() =>
        Run(OnBoard(FailureStartsTheIntro, play: false, address: MISSING_ADDRESS));

    private static IEnumerator FailureStartsTheIntro()
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, BoardSession().State);
        Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True, "未播放时打开窗口");
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Playing), "同步失败的这一帧棋盘已开始入场");
        AssertIntroHidden(board, BoardSession().State, "入场开始时仍是起点");
        Assert.That(Fading(), Is.True, "窗口同一帧开始淡出");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1), "失败也记为已播放");
        Assert.That(board.rectTransform.localScale.x, Is.EqualTo(MergeBoardIntroPlan.ENTRY_SCALE).Within(1e-3f), "棋盘根从略放大起步");
        Assert.That(board.rectTransform.GetComponentsInChildren<UnityEngine.UI.Image>().Any(image => image.name == "IntroDim"), Is.True, "压暗遮罩在");

        yield return WaitFor(() => !Present(), "入场与淡出结束后窗口关闭", 10);
        yield return WaitForPlacement();
        AssertBoardSettled(rest, "失败后入场播完");
    }

    /// <summary>淡出时长常量为 0.5 秒，淡出期间窗口 <see cref="CanvasGroup"/> 的 alpha 单调下降到 0。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoFadesOutOverHalfASecond() =>
        Run(OnBoard(FadesOut, play: false, address: MISSING_ADDRESS));

    private static IEnumerator FadesOut()
    {
        Assert.That(OpeningVideoUI.FADE_OUT_SECONDS, Is.EqualTo(0.5f), "淡出时长");
        Assert.That(OpeningVideo.PlayIfNeeded(IntroBoard()), Is.True);
        var alphas = new List<float>();
        var times = new List<float>();
        float until = Time.realtimeSinceStartup + 10;
        while (Present() && Time.realtimeSinceStartup < until)
        {
            alphas.Add(OpeningGroup().alpha);
            times.Add(Time.realtimeSinceStartup);
            yield return null;
        }
        Assert.That(Present(), Is.False, "窗口最终关闭");
        for (int i = 1; i < alphas.Count; i++)
            Assert.That(alphas[i], Is.LessThanOrEqualTo(alphas[i - 1] + 1e-4f), $"第 {i} 帧的 alpha 不回升");
        Assert.That(alphas.Any(alpha => alpha > 0.01f && alpha < 0.99f), Is.True, "淡出有中间帧");
        Assert.That(alphas.Min(), Is.LessThan(0.001f), "淡出到全透明");
        int first = alphas.FindIndex(alpha => alpha < 0.99f);
        int last = alphas.FindIndex(alpha => alpha < 0.001f);
        Assert.That(times[last] - times[first], Is.GreaterThanOrEqualTo(OpeningVideoUI.FADE_OUT_SECONDS - 0.1f), "淡出用了常量规定的时长");
    }

    /// <summary>入场未完成时窗口不关（淡出到全透明后仍在），入场完成后才关，棋盘回到终态。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoStaysUntilTheIntroIsDone() =>
        Run(OnBoard(StaysUntilTheIntroIsDone, play: false, address: MISSING_ADDRESS));

    private static IEnumerator StaysUntilTheIntroIsDone()
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, BoardSession().State);
        // 冻住入场补间：淡出（不受缩放的时间）照常走完。
        yield return AtTimeScale(0f, FadeWithTheIntroFrozen());

        IEnumerator FadeWithTheIntroFrozen()
        {
            Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True);
            yield return WaitFor(() => OpeningGroup().alpha <= 0f, "淡出到全透明", 5);
            yield return HoldFor(0.5f, () =>
            {
                Assert.That(Present(), Is.True, "淡出完成而入场未完成时窗口不关");
                Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Playing), "入场还在播");
            });
        }

        yield return WaitFor(() => !Present(), "入场完成后窗口关闭", 10);
        yield return WaitForPlacement();
        AssertBoardSettled(rest, "入场完成后");
    }

    /// <summary>淡出结束而入场未完时，真实指针点棋盘格落在视频窗口上，棋盘没有响应。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoBlocksTheBoardUntilTheIntroIsDone() =>
        Run(OnBoard(BlocksTheBoardAfterTheFade, play: false, address: MISSING_ADDRESS));

    private static IEnumerator BlocksTheBoardAfterTheFade()
    {
        var board = IntroBoard();
        var state = BoardSession().State;
        yield return WaitForPlacement();
        int cell = EnteringCells(state).First();
        yield return AtTimeScale(0f, PressAfterTheFade());

        IEnumerator PressAfterTheFade()
        {
            Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True);
            yield return WaitFor(() => OpeningGroup().alpha <= 0f, "淡出到全透明", 5);
            Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Playing), "入场未完");

            var pointer = ScreenPointer.Press(CellCenter(cell));
            var hit = pointer.Data.pointerPressRaycast.gameObject;
            Assert.That(hit != null && hit.transform.IsChildOf(Find("m_canvasGroupOpening").transform), Is.True,
                $"点击落在视频窗口上，实际命中 {hit?.name}");
            pointer.Release();
            yield return null;
            Assert.That(Find("m_tfChoose", active: false).activeSelf, Is.False, "棋盘格没有被选中（选中框存在且未显示）");
            Assert.That(Present(), Is.True, "点击没有关掉窗口");
        }
    }

    /// <summary>视频播放中窗口被外部关闭（被打断）：棋盘直接收到终态不入场，标记仍为 0，音乐音量恢复，视频释放。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoInterruptedSettlesTheBoardWithoutTheIntro() => Run(OnBoard(InterruptedWhilePlaying, play: false));

    private static IEnumerator InterruptedWhilePlaying()
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, BoardSession().State);
        float before = SetKnownVolume();
        Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True);
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Hidden));

        GameModule.UIModule.CloseWindow<OpeningVideoUI>();
        AssertBoardSettled(rest, "被打断后");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "被打断不记已播放");
        Assert.That(GameModule.AudioModule.MusicVolume, Is.EqualTo(before), "音乐音量恢复");
        yield return WaitFor(() => Player() == null && !HasVideoTexture(), "视频与 RenderTexture 已释放", 5);
    }

    /// <summary>视频播放中棋盘先被销毁（顶号、回登录页）：窗口随之关闭，标记仍为 0，音乐音量恢复。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoClosesWhenTheBoardGoesWhilePlaying() => Run(OnBoard(BoardGoesWhilePlaying, play: false));

    private static IEnumerator BoardGoesWhilePlaying()
    {
        float before = SetKnownVolume();
        Assert.That(OpeningVideo.PlayIfNeeded(IntroBoard()), Is.True);
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);

        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Present(), "棋盘销毁后视频窗口随之关闭", 5);
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "被打断不记已播放");
        Assert.That(GameModule.AudioModule.MusicVolume, Is.EqualTo(before), "音乐音量恢复");
        yield return WaitFor(() => Player() == null && !HasVideoTexture(), "视频与 RenderTexture 已释放", 5);
    }

    /// <summary>入场进行中棋盘被销毁：窗口随之关闭，不等淡出，也不等超时。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoClosesWhenTheBoardIsDestroyedDuringTheIntro() =>
        Run(OnBoard(BoardGoesDuringTheIntro, play: false, address: MISSING_ADDRESS));

    private static IEnumerator BoardGoesDuringTheIntro()
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        // 冻住入场，窗口留在“淡出开始、入场未完”的状态。
        yield return AtTimeScale(0f, CloseTheBoard());

        IEnumerator CloseTheBoard()
        {
            Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True);
            Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Playing));

            float closed = Time.realtimeSinceStartup;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Present(), "棋盘销毁后窗口随之关闭", 5);
            Assert.That(Time.realtimeSinceStartup - closed, Is.LessThan(OpeningVideoUI.FADE_OUT_SECONDS), "没有等淡出结束");
            Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.EqualTo(1), "失败已记为已播放");
        }
    }

    /// <summary>已播放：统一入口返回 false，不开窗口，棋盘各节点是终值。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoAlreadyPlayedLeavesTheBoardAtRest() => Run(OnBoard(AlreadyPlayed, play: false));

    private static IEnumerator AlreadyPlayed()
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, BoardSession().State);
        LoginSaveData.Get.OpeningVideoPlayed = 1;
        Assert.That(OpeningVideo.PlayIfNeeded(board), Is.False, "已播放时返回 false");
        yield return null;
        Assert.That(Present(), Is.False, "不开窗口");
        AssertBoardSettled(rest, "已播放");
    }

    /// <summary>音乐音量在淡出开始时已恢复，不等窗口关闭。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoRestoresTheMusicWhenTheFadeStarts() =>
        Run(OnBoard(RestoresTheMusicAtTheFade, play: false, address: MISSING_ADDRESS));

    private static IEnumerator RestoresTheMusicAtTheFade()
    {
        float before = SetKnownVolume();
        Assert.That(OpeningVideo.PlayIfNeeded(IntroBoard()), Is.True);
        Assert.That(Fading(), Is.True, "淡出已开始");
        Assert.That(Present(), Is.True, "窗口还在");
        Assert.That(GameModule.AudioModule.MusicVolume, Is.EqualTo(before), "淡出开始时音乐音量已恢复");
        yield return null;
    }

    /// <summary>真实播完：窗口开始淡出（窗口还在）时音乐音量已恢复，不等窗口关闭。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoRestoresTheMusicWhenTheFadeStartsAfterCompletion() =>
        Run(OnBoard(() => MusicRestoredWhenTheFadeStarts(ReachLastFrame), play: false));

    /// <summary>真实跳过：窗口开始淡出（窗口还在）时音乐音量已恢复，不等窗口关闭。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoRestoresTheMusicWhenTheFadeStartsAfterSkip() =>
        Run(OnBoard(() => MusicRestoredWhenTheFadeStarts(SkipOnceShown), play: false, skipDelay: 1000));

    private static IEnumerator MusicRestoredWhenTheFadeStarts(Func<IEnumerator> end)
    {
        float before = SetKnownVolume();
        Assert.That(OpeningVideo.PlayIfNeeded(IntroBoard()), Is.True);
        yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
        Assert.That(GameModule.AudioModule.MusicVolume, Is.LessThanOrEqualTo(0.0002f), "播放期间音乐音量压到最小");
        yield return end();
        yield return WaitFor(Fading, "结束后窗口开始淡出", 10);
        Assert.That(Present(), Is.True, "窗口还在");
        Assert.That(GameModule.AudioModule.MusicVolume, Is.EqualTo(before), "淡出开始时音乐音量已恢复");
    }

    /// <summary>
    /// 入场一直完不成（补间被冻住）：窗口淡出完仍在拦截输入，到 <see cref="OpeningVideoUI.CLOSE_TIMEOUT_SECONDS"/> 才直接关闭，
    /// 不提前也不卡死；关闭时棋盘收到终态。超时用不受缩放的真实时间，直接等满，约 2.5 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator OpeningVideoClosesAfterTheTimeoutWhenTheIntroNeverFinishes() =>
        Run(OnBoard(ClosesAtTheTimeout, play: false, address: MISSING_ADDRESS));

    private static IEnumerator ClosesAtTheTimeout()
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, BoardSession().State);
        yield return AtTimeScale(0f, WaitForTheTimeout());

        IEnumerator WaitForTheTimeout()
        {
            float started = Time.realtimeSinceStartup;
            Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True);
            yield return WaitFor(() => OpeningGroup().alpha <= 0f, "淡出到全透明", 5);
            Assert.That(Present(), Is.True, "淡出完而入场未完时窗口不关");
            Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Playing), "入场被冻住");

            yield return WaitFor(() => !Present(), "超时后窗口直接关闭", OpeningVideoUI.CLOSE_TIMEOUT_SECONDS + 2);
            float elapsed = Time.realtimeSinceStartup - started;
            Assert.That(elapsed, Is.GreaterThanOrEqualTo(OpeningVideoUI.CLOSE_TIMEOUT_SECONDS), "没有在超时之前关闭");
            Assert.That(elapsed, Is.LessThan(OpeningVideoUI.CLOSE_TIMEOUT_SECONDS + 1f), "超时后及时关闭");
        }

        yield return WaitForPlacement();
        AssertBoardSettled(rest, "超时关窗后");
    }

    /// <summary>运行 <paramref name="scenario"/>，期间把错误、异常与断言日志收进 <paramref name="errors"/> 且不让它们判失败；结束时还原。</summary>
    private static IEnumerator CaptureErrors(List<string> errors, Func<IEnumerator> scenario)
    {
        Application.LogCallback capture = (message, _, type) =>
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert)
                errors.Add(message);
        };
        Application.logMessageReceived += capture;
        LogAssert.ignoreFailingMessages = true;
        try
        {
            yield return scenario();
        }
        finally
        {
            LogAssert.ignoreFailingMessages = false;
            Application.logMessageReceived -= capture;
        }
    }

    /// <summary>指向不存在 Prefab 的视频窗口：窗口加载失败，<c>OnCreate</c> 不会执行。</summary>
    private sealed class MissingPrefabOpeningVideoUI : OpeningVideoUI
    {
        public override string AssetLocation => "OpeningVideoMissingPrefab";
    }

    /// <summary>窗口加载失败（经 <c>ShowWindowAsyncAwait(UIWindow, userData)</c> 打开）：棋盘没有被藏起来，<c>OnDestroy</c> 不抛异常，音乐音量不被写成 0。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoWindowLoadFailureLeavesTheBoardAlone() => Run(OnBoard(WindowLoadFails, play: false));

    private static IEnumerator WindowLoadFails()
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, BoardSession().State);
        float before = SetKnownVolume();
        var window = new MissingPrefabOpeningVideoUI();
        var errors = new List<string>();
        yield return CaptureErrors(errors, LoadFailure);
        IEnumerator LoadFailure()
        {
            GameModule.UIModule.ShowWindowAsyncAwait(window, board).Forget();
            yield return WaitFor(() => window.IsDestroyed, "窗口加载失败后被关闭", 10);
            yield return null;
        }
        Assert.That(errors.Where(message => message.Contains("初始化UI窗口")), Is.Empty, "关闭窗口时 OnDestroy 没有抛异常");
        AssertBoardSettled(rest, "窗口加载失败后");
        Assert.That(GameModule.AudioModule.MusicVolume, Is.EqualTo(before), "音乐音量没被写成 0");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "没有记已播放");
    }

    /// <summary><c>OnCreate</c> 中途失败（传入已销毁的棋盘，藏起来时抛异常）：框架关窗，<c>OnDestroy</c> 不再抛异常，音乐音量不被写成 0，没有视频残留。</summary>
    [UnityTest]
    public IEnumerator OpeningVideoCreateFailureDoesNotTouchTheMusic() => Run(OnBoard(CreateFailsMidway, play: false));

    private static IEnumerator CreateFailsMidway()
    {
        var dead = IntroBoard();
        float before = SetKnownVolume();
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "棋盘页关闭");
        var errors = new List<string>();
        yield return CaptureErrors(errors, CreateFailure);
        IEnumerator CreateFailure()
        {
            Assert.That(OpeningVideo.PlayIfNeeded(dead), Is.True, "统一入口打开了窗口");
            yield return WaitFor(() => !Present(), "OnCreate 失败后窗口被关闭", 5);
            yield return null;
        }
        Assert.That(errors.Count(message => message.Contains("初始化UI窗口")), Is.EqualTo(1),
            "只有 OnCreate 的那一次失败，OnDestroy 没有再抛异常：" + string.Join(" | ", errors));
        Assert.That(dead.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Off), "棋盘不是藏起来状态");
        Assert.That(GameModule.AudioModule.MusicVolume, Is.EqualTo(before), "音乐音量没被写成 0");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "没有记已播放");
        Assert.That(Player(), Is.Null, "没有视频残留");
    }
}
