using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UI;

/// <summary>新一天弹窗（spec #216，#223）：领日奖励的表现播完后播来源 UI_PopNewDay 过场，结束后才换天。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 过场连拍：按真实时间每 0.5 秒一帧，共 6 帧（约 0–2.5 秒），与来源 src-reward-08-05…12 对照。
    private const int NEW_DAY_FRAMES = 6;
    private const float NEW_DAY_FRAME_SECONDS = 0.5f;

    // 真实生产四日，按需在 Library/DGame.StarCapture.Agenda 下录制每次领取到新订单入场。
    [UnityTest, Explicit("四日订单底图和日程预告实录")]
    public IEnumerator AgendaTransitionsFull() => Run(AgendaTransitions(1080, 2400, true));

    [UnityTest, Explicit("短屏、跳过和中断后重绘")]
    public IEnumerator AgendaTransitionsShort() => Run(AgendaTransitions(1080, 1920, false));

    private static IEnumerator AgendaTransitions(int width, int height, bool record)
    {
        yield return LoadLogin();
        const string folder = StarCapture.Folder + ".Agenda";
        var previous = s_sessionField.GetValue(null);
        string slot = Path.Combine(Application.temporaryCachePath, $"agenda-{Guid.NewGuid():N}.save");
        var target = new RenderTexture(width, height, 24);
        var cameras = Camera.allCameras;
        var originals = cameras.Select(camera => camera.targetTexture).ToArray();
        float scale = Time.timeScale;
        var route = new CampaignRoute();
        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            if (!Directory.Exists(folder)) yield break;
            var texture = ReadTarget(target);
            File.WriteAllBytes($"{folder}/{width}x{height}-{name}.png", texture.EncodeToPNG());
            UnityEngine.Object.Destroy(texture);
        }
        try
        {
            foreach (var camera in cameras) camera.targetTexture = target;
            yield return null;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            route.Session = session;
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var rules = session.Rules;
            var backgrounds = new HashSet<string>();
            for (int day = 1; day <= 5; day++)
            {
                yield return WaitForIdle();
                yield return WaitForVisibleOrderRoles("当日订单入场");
                yield return new WaitForSecondsRealtime(.65f);
                Assert.AreEqual(day, session.State.Day);
                Assert.IsFalse(Exists("m_imgOrderTheme"), $"第 {day} 天不显示订单标题底板");
                Assert.IsFalse(Exists("m_textOrderTheme"), $"第 {day} 天不显示订单标题");
                Assert.That(Find(Find("MergeProgressCard"), "m_textProgress").GetComponent<Text>().text,
                    Is.EqualTo($"0/{rules.Days[day - 1].OrderIds.Count}"), "礼盒保留当日订单进度");
                yield return Shot($"board{day}");
                if (route.Capture != null) { route.Capture.Finish(); route.Capture = null; }
                if (day == 5)
                {
                    Assert.IsFalse(Exists("m_rimgOrderBackdrop"), "第 5 日未配置活动，恢复主干底图");
                    Assert.AreEqual(4, session.State.Photos.Count);
                    break;
                }
                var row = TbMergeScheduleConfig.DataMap[rules.Schedules[day].Id];
                var bg = Find("m_rimgOrderBackdrop").GetComponent<RawImage>();
                Assert.AreEqual(row.OrderBackdrop, bg.texture.name);
                Assert.IsTrue(backgrounds.Add(bg.texture.name), "四日的场景应当不同");
                Assert.IsFalse(bg.raycastTarget);
                Time.timeScale = 4;
                if (day == 4) yield return route.Orders();
                for (int i = 0; !session.State.DayRewardReady; i++)
                {
                    Assert.Less(i, 300);
                    var step = ProductionStepPicker.Next(rules, session.Project());
                    Assert.IsTrue(step.HasValue && !step.Value.IsGm);
                    yield return PlayStep(session, step.Value);
                }
                Time.timeScale = 1;
                yield return WaitFor(() => Exists("m_btnStarAction") &&
                    Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "显影完成后可领取日奖");
                if (record && Directory.Exists(folder))
                {
                    string dir = Directory.CreateDirectory($"{folder}/to{day + 1}").FullName;
                    var listener = UnityEngine.Object.FindObjectsOfType<AudioListener>().First(l => l.isActiveAndEnabled);
                    route.Capture = listener.gameObject.AddComponent<StarCapture>();
                    route.Capture.Begin(target, dir);
                    yield return new WaitForSecondsRealtime(.55f);
                }
                yield return route.Press("m_btnStarAction");
                yield return WaitFor(() => Exists("m_textAgendaTitle"), "日程横幅出现", 30);
                yield return new WaitForSecondsRealtime(1.45f);
                yield return Shot($"next{day+1}");
                var next = rules.Schedules.TryGetValue(day + 1, out var scheduled)
                    ? TbMergeScheduleConfig.DataMap[scheduled.Id] : null;
                Assert.AreEqual(G.R(51000720, day + 1, G.R(next?.Title ?? 51000718)), Shown("m_textAgendaTitle"));
                Assert.AreEqual(next != null ? G.R(next.PreviewLine) : G.R(51000719, rules.Days[day].OrderIds.Count),
                    Shown("m_textAgendaNote"));
                Assert.AreEqual(0f, Find("m_tmpNewDayTitle").GetComponentInParent<CanvasGroup>().alpha);
                Assert.AreEqual(1f, Find("m_canvasGroupAgenda").GetComponent<CanvasGroup>().alpha);
                if (!record && day == 2) { SimulatePause(true); SimulatePause(false); }
                else if (!record) yield return SkipNewDay();
                yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)), "预告结束", 5);
                if (!record && day == 3)
                {
                    GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
                    yield return WaitFor(() => !Exists("MergeCell0"), "旧棋盘销毁后再重开");
                    GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                    yield return OpenBoard(session);
                }
            }
        }
        finally
        {
            if (route.Capture != null) route.Capture.Finish();
            Time.timeScale = scale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            if (File.Exists(slot)) File.Delete(slot);
            for (int i = 0; i < cameras.Length; i++)
                if (cameras[i] != null) cameras[i].targetTexture = originals[i];
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
    }

    /// <summary>
    /// 点领取、领取表现播完（奖励弹窗已关、收益已入账、飞行图标已消失）后新一天弹窗出现；
    /// 弹窗期间顶栏仍是旧天数、订单栏没有新订单、进度卡已是新一天的 0/N、棋盘不空闲；
    /// 弹窗按 Timeline 时长播完关掉，之后顶栏为新天数、新订单入场、棋盘可操作。
    /// </summary>
    [UnityTest]
    public IEnumerator NewDayPopupPlaysBetweenTheClaimAndTheNewOrders() =>
        Run(OnOrderRulesBoard(NewDayPopupPlaysBetweenTheClaimAndTheNewOrdersSteps));

    private static IEnumerator NewDayPopupPlaysBetweenTheClaimAndTheNewOrdersSteps(IMergeBoardSession session)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        yield return ClaimAndOpenNewDay(session);

        Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.False, "奖励弹窗已关");
        // 让出一帧再看飞行图标：FlyRewardIcon 先回调 arrived()（最后一枚到达即请求弹窗），图标的 Destroy 到帧末才生效；
        // 弹窗预制体已缓存时同帧就打开，会看到这枚待销毁的图标。飞行要持续很多帧，图标还在飞时弹窗就开了照样抓得到。
        yield return null;
        Assert.That(PresentationLanded(session) && FlyingIcons().Length == 0, Is.True, "领取的收益与遮罩都已落地，飞行图标已消失");
        var director = Find("m_goNewDayDirector").GetComponent<PlayableDirector>();
        double duration = director.duration;
        Assert.That(director.state, Is.EqualTo(PlayState.Playing), "Timeline 在播");
        Assert.That(duration, Is.InRange(2.7, 2.9), "来源 fx_newday_group_timeline 约 2.83 秒");
        float openedAt = Time.realtimeSinceStartup - (float)director.time;

        var sequence = CaptureSequence("new-day", NEW_DAY_FRAMES, NEW_DAY_FRAME_SECONDS);
        while (sequence.MoveNext())
        {
            if (Exists(nameof(MergeNewDayPopupUI)))
                AssertStillTheOldDay(session, day);
            yield return sequence.Current;
        }
        yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)), "Timeline 播完后弹窗关闭");
        Assert.That(Time.realtimeSinceStartup - openedAt, Is.InRange(duration - 0.05, duration + 0.5),
            $"按 Timeline 时长（{duration:0.00}s）关窗");

        yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "弹窗结束后新一天的订单入场");
        yield return WaitForIdle();
        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "顶栏为新天数");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    /// <summary>弹窗期间：顶栏旧天数、没有新订单、进度卡是新一天 0/N、棋盘不空闲。</summary>
    private static void AssertStillTheOldDay(IMergeBoardSession session, int day)
    {
        Assert.That(Shown("m_textDay"), Is.EqualTo(day.ToString()), "弹窗期间顶栏仍是旧天数");
        Assert.That(OrderCards(), Is.Empty, "弹窗期间订单栏没有新订单");
        Assert.That(Find(Find("MergeProgressCard"), "m_textProgress").GetComponent<Text>().text,
            Is.EqualTo($"0/{session.Rules.Days[day].OrderIds.Count}"), "进度卡已是新一天的 0/N");
        Assert.That(GameModule.UIModule.GetWindow<GmMergeBoardUI>() is MergeBoardUI { Idle: false }, Is.True,
            "弹窗期间棋盘不可操作");
    }

    /// <summary>弹窗上翻走的是刚完成的一天、翻出的是新一天，标题是界面文本 51000152（spec #216「配置」文本行）。</summary>
    [UnityTest]
    public IEnumerator NewDayPopupShowsTheOldAndNewDay() => Run(OnOrderRulesBoard(NewDayPopupShowsTheOldAndNewDaySteps));

    private static IEnumerator NewDayPopupShowsTheOldAndNewDaySteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return ClaimAndOpenNewDay(session);
        Assert.That(Find("m_tmpOldDay").GetComponent<TMP_Text>().text, Is.EqualTo(day.ToString()), "旧天数");
        Assert.That(Find("m_tmpNewDay").GetComponent<TMP_Text>().text, Is.EqualTo((day + 1).ToString()), "新天数");
        Assert.That(Find("m_tmpNewDayTitle").GetComponent<TMP_Text>().text, Is.EqualTo(G.R(51000152)), "「新的一天」");
        yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)), "弹窗播完关闭");
        yield return WaitForIdle();
    }

    /// <summary>
    /// 弹窗播放中被打断：(a) 切后台，(b) 关掉棋盘页，(c) 弹窗还在加载时切后台。三种情况弹窗、Director 与粒子都不留下，
    /// 打断（队列已取消）后不回报结束，Timeline 资源各轨道静音状态不变；之后按新一天重建。
    /// </summary>
    [UnityTest]
    public IEnumerator InterruptingTheNewDayPopupLeavesNothingBehind() => Run(InterruptingTheNewDayPopupSteps());

    private static IEnumerator InterruptingTheNewDayPopupSteps()
    {
        yield return OnOrderRulesBoard(PausingDuringTheNewDayPopupSteps);
        yield return OnOrderRulesBoard(ClosingTheBoardDuringTheNewDayPopupSteps);
        yield return OnOrderRulesBoard(PausingWhileTheNewDayPopupLoadsSteps);
    }

    // 弹窗已请求、预制体还在异步加载时切后台：加载完也不打开，不回报。
    private static IEnumerator PausingWhileTheNewDayPopupLoadsSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return FastClaimUntilNewDayRequested(session);
        Assert.That(Exists(nameof(MergeNewDayPopupUI)), Is.False, "请求后的第一帧弹窗还在加载");
        var finished = CountFinished(GameModule.UIModule.GetWindow<MergeNewDayPopupUI>().UserData);

        SimulatePause(true);
        SimulatePause(false);
        // 保留真实时间：弹窗预制体按真实时间异步加载，timeScale 加速不了，只能等够加载时长。
        var until = Time.realtimeSinceStartup + 3.2f;
        while (Time.realtimeSinceStartup < until)
        {
            Assert.That(Exists(nameof(MergeNewDayPopupUI)), Is.False, "加载中被打断的弹窗加载完也不打开");
            yield return null;
        }
        Assert.That(finished(), Is.EqualTo(0), "打断后不回报");
        Assert.That(Exists("fx_newday_group_001", false), Is.False, "粒子不留下");

        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "按新一天重建");
        yield return WaitForIdle();
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        yield return AssertNewDayRoles(session, "加载中打断后");
    }

    /// <summary>新一天的视口内订单卡显示当天这一单的角色，循环待机，没有前一天的角色或反馈残留（#316）。</summary>
    private static IEnumerator AssertNewDayRoles(IMergeBoardSession session, string what)
    {
        yield return WaitForVisibleOrderRoles(what);
        Assert.That(SceneOrderRoles().Length, Is.LessThanOrEqualTo(OrderCards().Length), $"{what}没有前一天的角色留下");
        AssertOrderRoleIdentity(session, what);
        AssertNoRoleFeedbackLeft(what);
    }

    private static IEnumerator PausingDuringTheNewDayPopupSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return FastClaimAndOpenNewDay(session);
        var (timeline, mutes, finished) = WatchNewDayPopup();
        yield return WaitForNewDayParticles();

        SimulatePause(true);
        yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)), "切后台时新一天弹窗关掉");
        SimulatePause(false);
        yield return AssertNewDayPopupLeftNothing(timeline, mutes, finished);

        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "回到前台按新一天重建");
        yield return WaitForIdle();
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        yield return AssertNewDayRoles(session, "切后台打断后");
    }

    private static IEnumerator ClosingTheBoardDuringTheNewDayPopupSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return FastClaimAndOpenNewDay(session);
        var (timeline, mutes, finished) = WatchNewDayPopup();
        yield return WaitForNewDayParticles();

        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)) && !Exists("MergeCell0"), "棋盘页关闭时新一天弹窗一起关掉");
        yield return AssertNewDayPopupLeftNothing(timeline, mutes, finished);

        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新打开棋盘页");
        yield return null;
        Assert.That(Exists(nameof(MergeNewDayPopupUI)), Is.False, "重建后不再弹新一天弹窗");
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "重开后为新一天");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        yield return AssertNewDayRoles(session, "关页打断后重开");
    }

    // 来源 Timeline 的跳过按钮淡入（0.317 秒起）与两个音效时刻（照来源 UI_PopNewDay_Logic）。
    // 音效 ID 依据 spec #216「配置」音效 7 行中的翻页、新一天两行。
    private const double SKIP_VISIBLE_FROM = 0.31666666;
    private const double CALENDAR_FLIP_TIME = 0.6;
    private const double DAY_START_TIME = 1.833333333;
    private const int SOUND_CALENDAR_FLIP = 1100062;
    private const int SOUND_DAY_START = 1100063;

    /// <summary>
    /// 跳过按钮整体在屏幕内，淡入后按屏幕坐标射线命中的就是它；点弹窗其他位置（屏幕中心）弹窗照播；
    /// 点跳过后同一帧 Timeline 停下、弹窗关闭，结束回报一次，随即换到新一天（不等 Timeline 原本的 2.83 秒）。
    /// </summary>
    [UnityTest]
    public IEnumerator NewDayPopupSkipLandsImmediately() => Run(OnOrderRulesBoard(NewDayPopupSkipLandsImmediatelySteps));

    private static IEnumerator NewDayPopupSkipLandsImmediatelySteps(IMergeBoardSession session)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        yield return ClaimAndOpenNewDay(session);
        var (_, _, finished) = WatchNewDayPopup();
        var director = Find("m_goNewDayDirector").GetComponent<PlayableDirector>();
        var skip = Find("m_btnSkipNewDay").GetComponent<Button>();
        yield return WaitFor(() => skip.targetGraphic.color.a > 0.6f, "跳过按钮淡入到最高不透明度", 2);
        Assert.That(director.time, Is.GreaterThan(SKIP_VISIBLE_FROM), "照 Timeline 曲线 0.317 秒后才可见");

        var camera = skip.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var corners = new Vector3[4];
        ((RectTransform)skip.transform).GetWorldCorners(corners);
        var screen = new Rect(0, 0, Screen.width, Screen.height);
        Assert.That(corners.Select(corner => RectTransformUtility.WorldToScreenPoint(camera, corner)).Where(point => !screen.Contains(point)),
            Is.Empty, $"跳过按钮整体在屏幕（{Screen.width}×{Screen.height}）内");
        yield return Capture("new-day-skip");

        // 点其他位置：屏幕中心射线命中的节点收到点击，弹窗照播。
        var elsewhere = RaycastTop(new Vector2(Screen.width / 2f, Screen.height / 2f));
        Assert.That(elsewhere.transform.IsChildOf(skip.transform), Is.False, "屏幕中心不是跳过按钮");
        ExecuteEvents.ExecuteHierarchy(elsewhere, Pointer(), ExecuteEvents.pointerClickHandler);
        yield return null;
        Assert.That(Exists(nameof(MergeNewDayPopupUI)) && director.state == PlayState.Playing, Is.True, "点其他位置弹窗仍在播");

        // 点跳过：按屏幕坐标射线找到的就是跳过按钮，点击后同一帧关窗。
        var center = RectTransformUtility.WorldToScreenPoint(camera, (corners[0] + corners[2]) / 2);
        var hit = RaycastTop(center);
        Assert.That(hit.transform.IsChildOf(skip.transform), Is.True, $"跳过按钮可点（射线命中 {hit.name}）");
        double skippedAt = director.time;
        Assert.That(skippedAt, Is.LessThan(director.duration - 0.5), "跳过时 Timeline 离播完还早");
        ExecuteEvents.ExecuteHierarchy(hit, Pointer(), ExecuteEvents.pointerClickHandler);
        yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)), "点跳过后弹窗关闭", 0.5f);
        Assert.That(finished(), Is.EqualTo(1), "点跳过走结束回报");
        yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "跳过后新一天的订单入场", 3);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "跳过后顶栏为新天数");
        yield return WaitForIdle();
        yield return WaitForIcons(session);
        Assert.That(finished(), Is.EqualTo(1), "结束回报只有一次");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    /// <summary>
    /// 自然播完：先后请求 1100062、1100063，请求时的 Timeline 时间分别在 0.6 与 1.833 秒 ±1 帧内；
    /// 在 0.6 秒前点跳过：两个音效都不请求，之后也不补播。
    /// </summary>
    [UnityTest]
    public IEnumerator NewDayPopupPlaysItsTwoSounds() => Run(NewDayPopupPlaysItsTwoSoundsSteps());

    private static IEnumerator NewDayPopupPlaysItsTwoSoundsSteps()
    {
        yield return OnOrderRulesBoard(NewDaySoundsPlayOnTheTimelineSteps);
        yield return OnOrderRulesBoard(SkippingBeforeTheSoundsPlaysNoneSteps);
    }

    private static IEnumerator NewDaySoundsPlayOnTheTimelineSteps(IMergeBoardSession session)
    {
        yield return FastClaimAndOpenNewDay(session);
        // 逐帧记下上一帧看到的 Timeline 时间：音效请求那一帧的帧长 = 请求时的时间 − 上一帧的时间。
        var director = Find("m_goNewDayDirector").GetComponent<PlayableDirector>();
        double last = director.time;
        var sounds = WatchNewDaySounds(() => last);
        var deadline = Time.realtimeSinceStartup + 15;
        while (Exists(nameof(MergeNewDayPopupUI)) && Time.realtimeSinceStartup < deadline)
        {
            last = director.time;
            yield return null;
        }
        Assert.That(Exists(nameof(MergeNewDayPopupUI)), Is.False, "Timeline 播完后弹窗关闭");
        Assert.That(sounds.Select(sound => sound.Id), Is.EqualTo(new[] { SOUND_CALENDAR_FLIP, SOUND_DAY_START }), "按顺序各请求一次");
        foreach (var (sound, expected) in sounds.Zip(new[] { CALENDAR_FLIP_TIME, DAY_START_TIME }, (sound, time) => (sound, time)))
            Assert.That(sound.Time, Is.InRange(expected - sound.Frame, expected + sound.Frame),
                $"音效 {sound.Id} 在 Timeline {sound.Time:0.000}s 请求，应在 {expected:0.000}s ±1 帧（{sound.Frame:0.000}s）内");
        yield return WaitForIdle();
    }

    private static IEnumerator SkippingBeforeTheSoundsPlaysNoneSteps(IMergeBoardSession session)
    {
        yield return FastClaimAndOpenNewDay(session);
        var sounds = WatchNewDaySounds(() => 0);
        var director = Find("m_goNewDayDirector").GetComponent<PlayableDirector>();
        var skip = Find("m_btnSkipNewDay").GetComponent<Button>();
        yield return WaitFor(() => skip.targetGraphic.color.a > 0f, "跳过按钮开始淡入", 2);
        Assert.That(director.time, Is.LessThan(CALENDAR_FLIP_TIME), "在 0.6 秒前点跳过");
        yield return Click(skip.gameObject);
        yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)), "点跳过后弹窗关闭", 0.5f);
        // 音效由 Director 按游戏时间触发：按游戏时间等过 1.833 秒那一刻。
        yield return WaitGameSeconds(DAY_START_TIME + 0.5);
        Assert.That(sounds, Is.Empty, "0.6 秒前跳过：两个音效都不播，也不补播");
        yield return WaitForIdle();
    }

    /// <summary>
    /// 给弹窗的音效请求 <c>PlaySound</c> 包一层（注入夹具，原回调照常调用），记下音效 ID、当时的 Timeline 时间，
    /// 以及这一帧 Timeline 前进的时长（相对 <paramref name="lastSeen"/> 给出的上一帧时间）。
    /// </summary>
    private static List<(int Id, double Time, double Frame)> WatchNewDaySounds(Func<double> lastSeen)
    {
        var director = Find("m_goNewDayDirector").GetComponent<PlayableDirector>();
        var data = GameModule.UIModule.GetWindow<MergeNewDayPopupUI>().UserData;
        var field = data.GetType().GetField("PlaySound");
        var play = (Action<int>)field.GetValue(data);
        var sounds = new List<(int, double, double)>();
        field.SetValue(data, (Action<int>)(id =>
        {
            sounds.Add((id, director.time, director.time - lastSeen()));
            play(id);
        }));
        return sounds;
    }

    private static PointerEventData Pointer() => new(EventSystem.current) { button = PointerEventData.InputButton.Left };

    /// <summary>按屏幕坐标做 UI 射线，返回最上层命中的节点。</summary>
    private static GameObject RaycastTop(Vector2 position)
    {
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
        Assert.That(hits, Is.Not.Empty, $"屏幕 {position} 有可点的界面");
        return hits[0].gameObject;
    }

    /// <summary>
    /// 走领取流程的用例共用：等新一天弹窗出现、跳过按钮淡入后点跳过，等弹窗关闭（spec #216 Testing Decisions）。
    /// </summary>
    internal static IEnumerator SkipNewDay()
    {
        yield return WaitFor(() => Exists(nameof(MergeNewDayPopupUI)), "领取表现播完后新一天弹窗出现", 30);
        var skip = Find("m_btnSkipNewDay").GetComponent<Button>();
        yield return WaitFor(() => skip.targetGraphic.color.a > 0f, "跳过按钮淡入", 2);
        yield return Click(skip.gameObject);
        yield return WaitFor(() => !Exists(nameof(MergeNewDayPopupUI)), "点跳过后新一天弹窗关闭", 0.5f);
    }

    /// <summary>交完当天订单、点进度卡、点领取，等到新一天弹窗出现（领取表现约 3 秒）。</summary>
    internal static IEnumerator ClaimAndOpenNewDay(IMergeBoardSession session)
    {
        yield return DeliverDayAndOpenRewardPopup(session);
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场播完后可以点领取", 30);
        yield return Click(claim.gameObject);
        yield return WaitFor(() => Exists(nameof(MergeNewDayPopupUI)), "领取表现播完后新一天弹窗出现", 30);
    }

    /// <summary>
    /// 慢用例（#410）用：交完当天订单、点领取，停在新一天弹窗已请求、还在加载的时刻。交付、奖励入场与领取表现按
    /// <see cref="CHAIN_TIME_SCALE"/> 倍速走，弹窗加载完成之前已还原 1 倍速，弹窗 Timeline 从头按原速播。
    /// </summary>
    private static IEnumerator FastClaimUntilNewDayRequested(IMergeBoardSession session) =>
        AtChainSpeed(ClaimUntilNewDayRequested(session));

    private static IEnumerator ClaimUntilNewDayRequested(IMergeBoardSession session)
    {
        yield return OpenClaimableRewardPopup(session);
        yield return Click(Find("m_btnClaimReward"));
        yield return WaitFor(() => GameModule.UIModule.GetWindow<MergeNewDayPopupUI>() != null, "领取表现播完后请求新一天弹窗", 30);
    }

    /// <summary>同 <see cref="ClaimAndOpenNewDay"/>，共用链路按倍速走（见 <see cref="FastClaimUntilNewDayRequested"/>）。</summary>
    private static IEnumerator FastClaimAndOpenNewDay(IMergeBoardSession session)
    {
        yield return FastClaimUntilNewDayRequested(session);
        yield return WaitFor(() => Exists(nameof(MergeNewDayPopupUI)), "新一天弹窗加载完成后出现", 30);
    }

    /// <summary>
    /// 记下弹窗 Timeline 资源、各轨道静音状态，并给结束回报 <c>Finished</c> 计数（注入夹具：只包一层，原回调照常调用）。
    /// </summary>
    private static (TimelineAsset, bool[], Func<int>) WatchNewDayPopup()
    {
        var timeline = (TimelineAsset)Find("m_goNewDayDirector").GetComponent<PlayableDirector>().playableAsset;
        return (timeline, Mutes(timeline), CountFinished(GameModule.UIModule.GetWindow<MergeNewDayPopupUI>().UserData));
    }

    /// <summary>给弹窗数据的结束回报 <c>Finished</c> 计数（注入夹具：只包一层，原回调照常调用）。</summary>
    private static Func<int> CountFinished(object data)
    {
        var field = data.GetType().GetField("Finished");
        var finished = (Action)field.GetValue(data);
        int count = 0;
        field.SetValue(data, (Action)(() =>
        {
            count++;
            finished();
        }));
        return () => count;
    }

    private static bool[] Mutes(TimelineAsset timeline) => timeline.GetOutputTracks().Select(track => track.muted).ToArray();

    /// <summary>等 Control 轨道把粒子放出来（片段 0.08 秒起）。</summary>
    private static IEnumerator WaitForNewDayParticles()
    {
        var particles = Find("fx_newday_group_001").GetComponentsInChildren<ParticleSystem>(true);
        yield return WaitFor(() => particles.Any(ps => ps.particleCount > 0), "新一天粒子在播");
        Assert.That(Exists(nameof(MergeNewDayPopupUI)), Is.True, "弹窗还在播");
    }

    /// <summary>
    /// 被打断后按游戏时间（弹窗 Director 按游戏时间播）再等过 Timeline 本该结束的时刻：队列已取消，<c>Finished</c> 不回调，
    /// 没有播这条 Timeline 的 Director，粒子节点不在，静音状态与打开时一致。
    /// </summary>
    private static IEnumerator AssertNewDayPopupLeftNothing(TimelineAsset timeline, bool[] mutes, Func<int> finished)
    {
        yield return WaitGameSeconds(timeline.duration + 0.3);
        Assert.That(finished(), Is.EqualTo(0), "打断后不回报");
        Assert.That(UnityEngine.Object.FindObjectsOfType<PlayableDirector>(true).Where(item => item.playableAsset == timeline),
            Is.Empty, "没有留下播新一天 Timeline 的 Director");
        Assert.That(Exists("fx_newday_group_001", false), Is.False, "粒子不留下");
        Assert.That(Mutes(timeline), Is.EqualTo(mutes), "静音状态不变");
    }
}
