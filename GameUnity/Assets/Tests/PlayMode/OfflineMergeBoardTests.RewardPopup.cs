using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UI;

/// <summary>奖励弹窗的来源 Timeline 入场（spec #135 Q11–Q14、Q16）：只看界面节点，换天与奖励结算由共享玩法与 GameClientTests 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 入场连拍（截图目录存在时）：Timeline 降到 1/4 速，按 Timeline 时间每 0.45 秒一帧，共 11 帧（约 0–4.6 秒），与来源 src-reward-07-01…11 对照。
    private const float REWARD_POPUP_TIME_SCALE = 0.25f;
    private const int REWARD_POPUP_FRAMES = 11;
    private const float REWARD_POPUP_FRAME_SECONDS = 0.45f;

    /// <summary>
    /// 领取日奖励后弹窗上 <c>m_goPopupDirector</c> 的 Director 唤醒即播；<c>open</c> 组动画轨道播完之前领取按钮不可点、之后可点；
    /// 烟花时段内烟花粒子在播；点领取后弹窗收起关闭，领取表现播完后奖励已入账、遮罩已解开、新一天的订单入场。
    /// </summary>
    [UnityTest]
    public IEnumerator RewardPopupEntersWithTheSourceTimeline() => Run(OnOrderRulesBoard(RewardPopupEntersWithTheSourceTimelineSteps));

    private static IEnumerator RewardPopupEntersWithTheSourceTimelineSteps(IMergeBoardSession session)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        var unlocking = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
            session.State.States[cell] == CellState.DayMask && rules.InitialBoard[cell].UnlockDay <= day + 1).ToArray();
        yield return AtChainSpeed(DeliverDayAndOpenRewardPopup(session));

        var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
        var timeline = (TimelineAsset)director.playableAsset;
        var open = timeline.GetRootTracks().Single(track => track.name == "open");
        double openEnd = open.GetChildTracks().OfType<AnimationTrack>().SelectMany(track => track.GetClips()).Max(clip => clip.end);
        var fireworkClips = open.GetChildTracks().Single(track => track.name == "firework").GetChildTracks()
            .SelectMany(track => track.GetClips()).ToArray();
        double fireworkStart = fireworkClips.Min(clip => clip.start), fireworkEnd = fireworkClips.Max(clip => clip.end);
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        Assert.That(director.state, Is.EqualTo(PlayState.Playing), "Director 唤醒即播");
        Assert.That(director.time, Is.LessThan(openEnd));
        Assert.That(claim.IsInteractable(), Is.False, "open 组动画轨道播完之前不能点领取");

        // 采样时看：open 组结束前不可点，结束后（留一帧余量）可点；烟花时段里烟花粒子在播。
        var fireworks = Find("fx_minecart_board_firework").GetComponentsInChildren<ParticleSystem>(true);
        bool sawLocked = false, sawUnlocked = false, sawFireworks = false;
        double Sample()
        {
            double time = director.time;
            if (time < openEnd)
            {
                Assert.That(claim.IsInteractable(), Is.False, $"Timeline {time:0.00}s，open 组 {openEnd:0.00}s 播完之前不能点领取");
                sawLocked = true;
            }
            else if (time > openEnd + 0.1)
            {
                Assert.That(claim.IsInteractable(), Is.True, $"Timeline {time:0.00}s，open 组 {openEnd:0.00}s 播完后可以点领取");
                sawUnlocked = true;
            }
            if (time > fireworkStart + 0.2 && time < fireworkEnd && fireworks.Any(ps => ps.particleCount > 0))
                sawFireworks = true;
            return time;
        }
        if (Shooting)
        {
            // 取图：1/4 速连拍，每张拍之前采样一次。
            Time.timeScale = REWARD_POPUP_TIME_SCALE;
            var sequence = CaptureSequence("reward-popup-enter", REWARD_POPUP_FRAMES,
                REWARD_POPUP_FRAME_SECONDS / REWARD_POPUP_TIME_SCALE);
            while (sequence.MoveNext())
            {
                Sample();
                yield return sequence.Current;
            }
            Time.timeScale = 1;
        }
        else
        {
            // 不取图：1 倍速逐帧采样，直到 Director 走过 open 组结束（含余量）与烟花时段。
            double sampleUntil = Math.Max(openEnd + 0.1, fireworkEnd);
            var deadline = Time.realtimeSinceStartup + 15;
            while (Sample() <= sampleUntil && Time.realtimeSinceStartup < deadline)
                yield return null;
        }
        Assert.That(sawLocked && sawUnlocked, Is.True, "采样覆盖了 open 组结束前后");
        Assert.That(sawFireworks, Is.True, $"烟花时段（{fireworkStart:0.00}–{fireworkEnd:0.00}s）有烟花粒子在播");
        Assert.That(director.state, Is.EqualTo(PlayState.Playing), "循环特效继续播，不等 Director 结束");

        // 收起、领取飞行与新一天弹窗只为走到换天后的终态，按链路倍速走（touch-close 不受 timeScale 影响）。
        IEnumerator ClaimAndSkipNewDay()
        {
            yield return Click(Find("m_btnClaimReward"));
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "点领取后弹窗关闭", 30);
            yield return SkipNewDay();
        }
        yield return AtChainSpeed(ClaimAndSkipNewDay());
        yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "领取表现播完后显示新一天的订单");
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        foreach (int cell in unlocking)
            Assert.That(MaskActive(cell), Is.False, "领取表现播完后经营日遮罩解开");
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()));
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    /// <summary>来源截图的屏幕尺寸（1220×2656）。</summary>
    private static readonly Vector2 s_sourceScreen = new(1220, 2656);

    /// <summary>
    /// 来源 <c>dump-reward-07-11-popup-full.txt</c> 里的屏幕矩形（左下原点，xMin、yMin、xMax、yMax），按本工程节点名列出；
    /// 来源名不同的：<c>m_btnClaimReward</c> 即 <c>Btn_green1</c>，<c>m_tmpCalendarDay</c> 即 <c>day_text</c>。
    /// </summary>
    private static readonly (string Node, Rect Source)[] s_sourceRewardPopupRects =
    {
        ("m_btnClaimReward", Rect.MinMaxRect(275, 211, 951, 447)),
        ("BigBg_calendar2", Rect.MinMaxRect(343, 1603, 874, 2139)),
        ("m_tmpCalendarDay", Rect.MinMaxRect(379, 1713, 847, 1911)),
        ("TXT_2_9_72_9_0", Rect.MinMaxRect(331, 601, 922, 682)),
    };

    /// <summary>与来源屏幕矩形各边允许的偏差（来源 1220×2656 下的像素）。</summary>
    private const float SOURCE_LAYOUT_TOLERANCE = 4;

    /// <summary>
    /// 奖励弹窗按来源 1080 宽适配（spec #167 Q11）：入场 <c>open</c> 组播完后，领取按钮、日历、日历天数与「您已成功经营 N 天」
    /// 的屏幕矩形换算到来源屏幕尺寸后，各边与来源相差不超过 <see cref="SOURCE_LAYOUT_TOLERANCE"/> 像素；全屏压暗盖满屏幕。
    /// </summary>
    [UnityTest]
    public IEnumerator RewardPopupMatchesTheSourceLayout() => Run(OnOrderRulesBoard(RewardPopupMatchesTheSourceLayoutSteps));

    private static IEnumerator RewardPopupMatchesTheSourceLayoutSteps(IMergeBoardSession session)
    {
        yield return DeliverDayAndOpenRewardPopup(session);
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场 open 组播完后可以点领取");
        yield return Capture("reward-popup-layout");

        var popup = Find(nameof(MergeRewardPopupUI));
        var camera = popup.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var offsets = s_sourceRewardPopupRects.Select(item =>
        {
            var shown = SourceScreenRect(Find(item.Node), camera);
            float offset = new[] { shown.xMin - item.Source.xMin, shown.yMin - item.Source.yMin,
                shown.xMax - item.Source.xMax, shown.yMax - item.Source.yMax }.Max(value => Mathf.Abs(value));
            return (Text: $"{item.Node} {RectText(shown)}，来源 {RectText(item.Source)}，最大偏差 {offset:0.0}", Offset: offset);
        }).ToArray();
        Assert.That(offsets.Where(item => item.Offset > SOURCE_LAYOUT_TOLERANCE).Select(item => item.Text), Is.Empty,
            $"与来源屏幕矩形的偏差不超过 {SOURCE_LAYOUT_TOLERANCE} 像素（{Screen.width}×{Screen.height} 换算到 1220×2656）");

        var dim = SourceScreenRect(Find(popup, "Bigbg_cover"), camera);
        Assert.That(dim.xMin <= 0 && dim.yMin <= 0 && dim.xMax >= s_sourceScreen.x && dim.yMax >= s_sourceScreen.y, Is.True,
            $"全屏压暗 {RectText(dim)} 盖满屏幕");
    }

    /// <summary>节点的屏幕矩形，按屏幕尺寸换算到来源 1220×2656（左下原点）。</summary>
    private static Rect SourceScreenRect(GameObject node, Camera camera)
    {
        var corners = new Vector3[4];
        ((RectTransform)node.transform).GetWorldCorners(corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
        Vector2 scale = new(s_sourceScreen.x / Screen.width, s_sourceScreen.y / Screen.height);
        return Rect.MinMaxRect(min.x * scale.x, min.y * scale.y, max.x * scale.x, max.y * scale.y);
    }

    private static string RectText(Rect rect) => $"[{rect.xMin:0},{rect.yMin:0},{rect.xMax:0},{rect.yMax:0}]";

    // 来源 UI_PopTodayReward 的 day_text（GameText）：顶点渐变上下两色与字号（spec #167 Q10）。
    private static readonly Color s_calendarDayTop = new(0.9607844f, 0.882353f, 0.30980393f, 1);
    private static readonly Color s_calendarDayBottom = new(0.93725497f, 0.63529414f, 0.26666668f, 1);
    private const float CALENDAR_DAY_FONT_SIZE = 176.07f;

    /// <summary>
    /// 弹窗日历上的经营日照来源 <c>day_text</c>（spec #167 Q10）：<c>m_tmpCalendarDay</c> 是不接射线的 <see cref="TextMeshProUGUI"/>，
    /// 字体资产 <c>HanChanYunMoHei-Bold</c>，开顶点渐变且四角等于来源上下两色，字号与来源相同，水平、垂直居中，文字是刚完成的经营日；
    /// 入场 <c>open</c> 组播完后 Timeline 曲线把它的透明度带到 1。「奖励」标题的 RGB 是来源运行态的米白（#178 第 1 条）。
    /// </summary>
    [UnityTest]
    public IEnumerator RewardPopupCalendarDayIsSourceTmp() => Run(OnOrderRulesBoard(RewardPopupCalendarDayIsSourceTmpSteps));

    private static IEnumerator RewardPopupCalendarDayIsSourceTmpSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return DeliverDayAndOpenRewardPopup(session);
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场 open 组播完后可以点领取");
        yield return Capture("reward-popup-calendar-day");

        var tmp = Find("m_tmpCalendarDay").GetComponent<TextMeshProUGUI>();
        Assert.That(tmp, Is.Not.Null, "日历天数是 TextMeshProUGUI");
        Assert.That(tmp.text, Is.EqualTo(day.ToString()), "显示刚完成的经营日");
        Assert.That(tmp.font.name, Is.EqualTo("HanChanYunMoHei-Bold"));
        Assert.That(tmp.fontSize, Is.EqualTo(CALENDAR_DAY_FONT_SIZE).Within(0.001f));
        Assert.That(tmp.alignment, Is.EqualTo(TextAlignmentOptions.Center), "水平、垂直居中");
        Assert.That(tmp.raycastTarget, Is.False, "不接射线");
        Assert.That(tmp.enableVertexGradient, Is.True, "开顶点渐变");
        var gradient = tmp.colorGradient;
        foreach (var (corner, shown, source) in new[] { ("左上", gradient.topLeft, s_calendarDayTop),
                     ("右上", gradient.topRight, s_calendarDayTop), ("左下", gradient.bottomLeft, s_calendarDayBottom),
                     ("右下", gradient.bottomRight, s_calendarDayBottom) })
            Assert.That(((Vector4)shown - (Vector4)source).magnitude, Is.LessThan(1e-4f), $"渐变{corner} {shown}，来源 {source}");
        Assert.That(tmp.color.a, Is.EqualTo(1).Within(0.001f), "open 组曲线把透明度带到 1");

        // 「奖励」标题照来源运行态（dump-reward-07-11-popup-full.txt 的 TXT_2_7_90_10_0）：Timeline 只驱动透明度，RGB 是米白。
        var title = Find("TXT_2_7_90_10_0").GetComponent<Text>();
        Assert.That(title.gameObject.activeInHierarchy, Is.True, "「奖励」标题显示");
        Assert.That(((Vector3)(Vector4)title.color - (Vector3)(Vector4)s_rewardTitleColor).magnitude, Is.LessThan(1e-3f),
            $"「奖励」标题 RGB {title.color}，来源 {s_rewardTitleColor}");
    }

    // 来源「奖励」标题运行态颜色 FFEFD4（GameText 按 FontColorID 7 换色，Prefab 里存的是黄色）。
    private static readonly Color s_rewardTitleColor = new(1f, 0xEF / 255f, 0xD4 / 255f, 1f);

    // 收起连拍：touch-close 按不受 timeScale 影响的时间播（约 1.8 秒），每 0.4 秒一帧，最后一帧落在弹窗关闭时，
    // 与来源 src-reward-08-01…02 对照。
    private const int REWARD_CLOSE_FRAMES = 6;
    private const float REWARD_CLOSE_FRAME_SECONDS = 0.4f;

    // 收起时的观察窗（Timeline 秒），取自来源 fx_reward_group_Timeline 的片段排布（基准 src-reward-08-*），换 Timeline 时同步修改：
    // open 组缩放星星、移动横幅的片段 0.52 秒起，取 0.55–1.0 秒看它们不再动；touch-close 在 1.1 秒前把星星淡出。
    private const double OPEN_CLIP_WINDOW_START = 0.55;
    private const double OPEN_CLIP_WINDOW_END = 1.0;
    private const double CLOSE_FADED_AFTER = 1.1;

    /// <summary>奖励弹窗 Timeline 各根轨道平时的静音状态（spec #135 Q15）：只有入场组生效，弹窗怎么关都不能留下改动。</summary>
    private static readonly (string, bool)[] s_rewardTimelineMutes =
        { ("open", false), ("Activation Track", true), ("touch-close", true) };

    private static (string, bool)[] RootMutes(TimelineAsset timeline) =>
        timeline.GetRootTracks().Select(track => (track.name, track.muted)).ToArray();

    /// <summary>Q15 契约：touch-close 整组结束时间，即轨道及其各层子轨道里所有片段的最晚结束时间（秒）。</summary>
    private static double TrackEnd(TrackAsset track) => track.GetClips().Select(clip => clip.end)
        .Concat(track.GetChildTracks().Select(TrackEnd)).DefaultIfEmpty(0).Max();

    /// <summary>
    /// 点领取后 Director 从 0 按不受 timeScale 影响的时间重播，只有 <c>touch-close</c> 组生效：
    /// <c>open</c> 组曲线不再把星星、横幅拉回入场起点，<c>touch-close</c> 把它们淡出；播到 <c>touch-close</c> 结束时弹窗关闭，
    /// 领取表现播完后新一天订单入场（奖励飞行与收起重叠见 <see cref="ClaimFlightsOverlapTheTouchClose"/>）。
    /// 点领取之后与关窗之后 Timeline 资源各根轨道的静音状态都与打开前一致。
    /// </summary>
    [UnityTest]
    public IEnumerator RewardPopupClosesWithTouchClose() => Run(OnOrderRulesBoard(RewardPopupClosesWithTouchCloseSteps));

    private static IEnumerator RewardPopupClosesWithTouchCloseSteps(IMergeBoardSession session)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        yield return DeliverDayAndOpenRewardPopup(session);

        var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
        var timeline = (TimelineAsset)director.playableAsset;
        Assert.That(RootMutes(timeline), Is.EqualTo(s_rewardTimelineMutes), "打开弹窗不改 Timeline 资源的静音状态");
        double closeEnd = TrackEnd(timeline.GetRootTracks().Single(track => track.name == "touch-close"));
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场播完后可以点领取");

        // open 组从 0 重播会把星星缩到 0、横幅移到屏幕左外（片段 0.52 秒起）；touch-close 不动这两项，只把它们淡出。
        var star = (RectTransform)Find("Img_star").transform;
        var trail = (RectTransform)Find("BigBg_trail4").transform;
        Vector3 starScale = star.localScale;
        Vector2 trailPosition = trail.anchoredPosition;
        double entered = director.time;
        float clickedAt = Time.realtimeSinceStartup;
        yield return Click(claim.gameObject);
        Assert.That(claim.IsInteractable(), Is.False, "点领取后按钮不可点");
        Assert.That(director.state, Is.EqualTo(PlayState.Playing));
        Assert.That(director.time, Is.LessThan(entered).And.LessThan(0.5), "Director 从 0 重播");
        Assert.That(director.timeUpdateMode, Is.EqualTo(DirectorUpdateMode.UnscaledGameTime));
        Assert.That(RootMutes(timeline), Is.EqualTo(s_rewardTimelineMutes), "建图后静音状态已还原");

        bool sawOpenWindow = false, sawFaded = false;
        float closedAt = 0;
        var sequence = CaptureSequence("reward-popup-close", REWARD_CLOSE_FRAMES, REWARD_CLOSE_FRAME_SECONDS);
        while (sequence.MoveNext())
        {
            if (director != null)
            {
                double time = director.time;
                if (time > OPEN_CLIP_WINDOW_START && time < OPEN_CLIP_WINDOW_END)
                {
                    Assert.That(star.localScale, Is.EqualTo(starScale), $"Timeline {time:0.00}s：open 组不再缩放星星");
                    Assert.That(trail.anchoredPosition, Is.EqualTo(trailPosition), $"Timeline {time:0.00}s：open 组不再移动横幅");
                    sawOpenWindow = true;
                }
                if (time > CLOSE_FADED_AFTER && star.GetComponent<Image>().color.a < 0.01f)
                    sawFaded = true;
            }
            else if (closedAt == 0)
                closedAt = Time.realtimeSinceStartup;
            yield return sequence.Current;
        }
        yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "touch-close 播完后弹窗关闭");
        if (closedAt == 0)
            closedAt = Time.realtimeSinceStartup;
        Assert.That(sawOpenWindow && sawFaded, Is.True, "收起过程中看到了 open 组片段时段与 touch-close 淡出之后");
        Assert.That(closedAt - clickedAt, Is.InRange(closeEnd - 0.05, closeEnd + 0.5),
            $"按 touch-close 时长（{closeEnd:0.00}s）关窗");
        Assert.That(RootMutes(timeline), Is.EqualTo(s_rewardTimelineMutes), "关窗后静音状态与打开前一致");

        yield return SkipNewDay();
        yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "领取表现播完后显示新一天的订单");
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()));
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    /// <summary>
    /// 弹窗 Timeline 播放中被打断：(a) 入场烟花在播时切后台，(b) <c>touch-close</c> 播放中关掉棋盘页。
    /// 两种情况弹窗与它的 Director、烟花、收起光效都不留下，<c>Closed</c> 只回调一次（<c>Claimed</c> 只在点了领取的 (b) 回调一次），
    /// 之后按新一天重建，Timeline 资源各根轨道静音状态与打开前一致。
    /// </summary>
    [UnityTest]
    public IEnumerator InterruptingTheRewardTimelineLeavesNothingBehind() => Run(InterruptingTheRewardTimelineSteps());

    private static IEnumerator InterruptingTheRewardTimelineSteps()
    {
        yield return OnOrderRulesBoard(PausingDuringTheRewardEntrySteps);
        yield return OnOrderRulesBoard(ClosingTheBoardDuringTouchCloseSteps);
    }

    private static IEnumerator PausingDuringTheRewardEntrySteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return AtChainSpeed(DeliverDayAndOpenRewardPopup(session));
        var callbacks = CountRewardPopupCallbacks();
        var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
        var timeline = (TimelineAsset)director.playableAsset;
        var fireworks = Find("fx_minecart_board_firework").GetComponentsInChildren<ParticleSystem>(true);
        yield return WaitFor(() => fireworks.Any(ps => ps.particleCount > 0), "入场烟花在播");
        Assert.That(director.state, Is.EqualTo(PlayState.Playing), "入场还在播");

        SimulatePause(true);
        yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "切后台时奖励弹窗关掉");
        SimulatePause(false);
        yield return AssertRewardPopupLeftNothing(timeline, callbacks, 0, 1, gameTime: true);

        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "回到前台按新一天重建");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    private static IEnumerator ClosingTheBoardDuringTouchCloseSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return AtChainSpeed(OpenClaimableRewardPopup(session, 15));
        var callbacks = CountRewardPopupCallbacks();
        var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
        var timeline = (TimelineAsset)director.playableAsset;
        double closeEnd = TrackEnd(timeline.GetRootTracks().Single(track => track.name == "touch-close"));
        yield return Click(Find("m_btnClaimReward"));
        yield return WaitFor(() => director.time > 0.3, "touch-close 在播");
        Assert.That(director.time, Is.LessThan(closeEnd), "touch-close 还没播完");

        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)) && !Exists("MergeCell0"),
            "棋盘页关闭时奖励弹窗一起关掉");
        yield return AssertRewardPopupLeftNothing(timeline, callbacks, 1, closeEnd, gameTime: false);

        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新打开棋盘页");
        yield return null;
        Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.False, "重建后不再弹奖励弹窗");
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "重开后为新一天");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    /// <summary>
    /// 给打开着的奖励弹窗的 <c>Claimed</c>（点领取放行）与 <c>Closed</c>（弹窗关掉，换天这条表现播完）回调计数
    /// （注入夹具：只包一层，原回调照常调用）。
    /// </summary>
    private static (Func<int> Claimed, Func<int> Closed) CountRewardPopupCallbacks()
    {
        var data = GameModule.UIModule.GetWindow<MergeRewardPopupUI>().UserData;
        var claimedField = data.GetType().GetField("Claimed");
        var closedField = data.GetType().GetField("Closed");
        var claimed = (Action<IReadOnlyList<Vector3>>)claimedField.GetValue(data);
        var closed = (Action)closedField.GetValue(data);
        int claimedCount = 0, closedCount = 0;
        claimedField.SetValue(data, (Action<IReadOnlyList<Vector3>>)(origins =>
        {
            claimedCount++;
            claimed(origins);
        }));
        closedField.SetValue(data, (Action)(() =>
        {
            closedCount++;
            closed();
        }));
        return (() => claimedCount, () => closedCount);
    }

    /// <summary>
    /// 弹窗被打断后再等 <paramref name="seconds"/> + 0.3 秒（盖过被打断的那段本该结束的时刻）：
    /// <c>Claimed</c> 回调 <paramref name="claimed"/> 次、<c>Closed</c> 只回调一次，没有播这条 Timeline 的 Director，
    /// 烟花、收起光效与奖励飞行图标都不在，静音状态与打开前一致。
    /// 被打断的是入场（Director 按游戏时间播）时 <paramref name="gameTime"/> 为 true，按游戏时间等（<see cref="WaitGameSeconds"/>）；
    /// 被打断的是 <c>touch-close</c>（按不受 timeScale 影响的时间播）时按真实时间等，不加速。
    /// </summary>
    private static IEnumerator AssertRewardPopupLeftNothing(TimelineAsset timeline,
        (Func<int> Claimed, Func<int> Closed) callbacks, int claimed, double seconds, bool gameTime)
    {
        if (gameTime)
            yield return WaitGameSeconds(seconds + 0.3);
        else
        {
            var until = Time.realtimeSinceStartup + seconds + 0.3;
            while (Time.realtimeSinceStartup < until)
                yield return null;
        }
        Assert.That(callbacks.Claimed(), Is.EqualTo(claimed), $"Claimed 回调 {claimed} 次");
        Assert.That(callbacks.Closed(), Is.EqualTo(1), "Closed 只回调一次");
        Assert.That(RewardFlightsLeft(), Is.False, "奖励飞行图标不留下");
        Assert.That(UnityEngine.Object.FindObjectsOfType<PlayableDirector>(true).Where(item => item.playableAsset == timeline),
            Is.Empty, "没有留下播奖励 Timeline 的 Director");
        Assert.That(Exists("fx_minecart_board_firework", false) || Exists("fx_common_icon_glow", false), Is.False,
            "烟花与收起光效不留下");
        Assert.That(RootMutes(timeline), Is.EqualTo(s_rewardTimelineMutes), "静音状态与打开前一致");
    }

    /// <summary>奖励飞行层里还有没有飞行图标；棋盘页已关时看场景里有没有任何飞行图标。</summary>
    private static bool RewardFlightsLeft() => Exists("m_tfRewardFly")
        ? FlyingIcons().Any(icon => icon.parent.name == "m_tfRewardFly")
        : Exists("MergeRewardFly", false);

    // 领取后连拍：0–2 秒每 0.2 秒一张（11 张），与来源 src-reward-08-01…04 对照（08-05 起是新一天页，本工程没有）。
    private const int CLAIM_FRAMES = 11;
    private const float CLAIM_FRAME_SECONDS = 0.2f;
    // 日奖励第 i 条点领取后 0.4i 秒出发（spec #167 Q6）；出发时刻按看到图标离开起点的那一帧算，连拍那几帧不采样，留 0.15 秒余量。
    private const float CLAIM_REWARD_INTERVAL = 0.4f;
    private const float CLAIM_DEPARTURE_TOLERANCE = 0.15f;

    /// <summary>
    /// 点领取即放行（spec #167 Q6–Q9）：点之前进度卡是领取中（滑条满、完成长条已收起），点下即变成新一天的 0/N（spec #216 已放行）；
    /// 点下后的下一帧（0.3 秒内）进度卡仍是已放行、弹窗还在、Director 从 0 播 <c>touch-close</c>，
    /// 奖励飞行层里已有飞行图标且排在弹窗与压暗之上，解锁格的桌布翻开帧动画在播；各条日奖励从弹窗里各自的奖励图标处起飞，
    /// 第 i 条比第一条晚约 0.4i 秒出发。整条领取表现播完前顶栏还是前一天、不显示新订单、棋盘不可操作；
    /// 最后一枚飞行图标消失后才换天：弹窗已关、新一天的订单从 0 弹出入场、棋盘可以操作。同时 0–2 秒每 0.2 秒连拍。
    /// </summary>
    [UnityTest]
    public IEnumerator ClaimFlightsOverlapTheTouchClose() => Run(OnOrderRulesBoard(ClaimFlightsOverlapTheTouchCloseSteps));

    private static IEnumerator ClaimFlightsOverlapTheTouchCloseSteps(IMergeBoardSession session)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        var rewards = rules.Days[day - 1].Rewards;
        var unlocking = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
            session.State.States[cell] == CellState.DayMask && rules.InitialBoard[cell].UnlockDay <= day + 1).ToArray();
        Assert.That(unlocking, Is.Not.Empty, "换天解开经营日遮罩");
        yield return DeliverDayAndOpenRewardPopup(session);
        var advanced = session.State;
        var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
        double closeEnd = TrackEnd(((TimelineAsset)director.playableAsset).GetRootTracks().Single(track => track.name == "touch-close"));
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场播完后可以点领取", 30);
        // 各条日奖励在弹窗里的图标（按图标名认）与位置，按日奖励配置顺序；起点误差容许图标宽度的 5%。
        Image[] PopupIcons() => Resources.FindObjectsOfTypeAll<GameObject>()
            .Where(item => item.name == "MergePopupReward" && item.activeInHierarchy)
            .Select(item => Find(item, "m_imgIcon").GetComponent<Image>()).ToArray();
        yield return WaitFor(() => PopupIcons().Select(icon => icon.sprite?.name).OrderBy(name => name)
            .SequenceEqual(rewards.Select(RewardIcon).OrderBy(name => name)), "奖励弹窗图标加载完成");
        var icons = PopupIcons().ToDictionary(icon => icon.sprite.name);
        var origins = rewards.Select(reward => (Vector2)icons[RewardIcon(reward)].transform.position).ToArray();
        float near = 0.05f * icons.Values.First().rectTransform.rect.width * icons.Values.First().transform.lossyScale.x;
        // 一枚飞行图标属于哪条奖励：棋子按图标名，资源按序列帧贴图。
        bool Belongs(RewardEntry reward, string icon, Texture texture) => reward.Type == RewardType.Piece
            ? icon == RewardIcon(reward)
            : texture == RewardFlyTexture(reward.Type);

        // 放行在点击里同步发生：这一刻全部飞行图标都已生成、还在起点（补间下一帧才推进）。
        int total = rules.Days[day - 1].OrderIds.Count;
        AssertProgressCard($"{total}/{total}", "点领取前进度卡是领取中：滑条满，完成长条已收起");
        float claimedAt = Time.time;
        ClickButton(claim);
        AssertProgressCard($"0/{rules.Days[day].OrderIds.Count}", "点领取即放行：进度卡是新一天的 0/N");
        var spawned = FlyingIcons().Where(icon => icon.parent.name == "m_tfRewardFly")
            .Select(icon => (Sprite: icon.GetComponent<Image>().sprite, Position: (Vector2)icon.position)).ToArray();
        for (int i = 0; i < rewards.Count; i++)
        {
            var reward = rewards[i];
            var own = spawned.Where(icon => Belongs(reward, icon.Sprite.name, icon.Sprite.texture)).ToArray();
            Assert.That(own, Has.Length.EqualTo(Mathf.Clamp(reward.Count, 1, 4)),
                $"第 {i} 条奖励 {reward.Type}×{reward.Count} 飞 clamp(数量, 1, 4) 枚图标");
            Assert.That(own.Select(icon => Vector2.Distance(icon.Position, origins[i])), Is.All.LessThan(near),
                $"第 {i} 条奖励 {reward.Type} 从弹窗第 {i} 个奖励图标处起飞");
        }
        yield return null;
        Assert.That(Time.time - claimedAt, Is.LessThan(0.3f), "点领取后 0.3 秒内");
        Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.True, "弹窗还在");
        AssertProgressCard($"0/{rules.Days[day].OrderIds.Count}", "点领取后 0.3 秒内进度卡仍是已放行");
        Assert.That(director.state, Is.EqualTo(PlayState.Playing));
        Assert.That(director.timeUpdateMode, Is.EqualTo(DirectorUpdateMode.UnscaledGameTime), "Director 在播 touch-close");
        Assert.That(director.time, Is.LessThan(0.3).And.LessThan(closeEnd), "touch-close 从 0 开始播");
        Assert.That(FlyingIcons().Where(icon => icon.parent.name == "m_tfRewardFly"), Is.Not.Empty, "奖励飞行层里已有飞行图标");
        Assert.That(unlocking.Where(cell => !MaskUnlockActive(cell)), Is.Empty, "解锁格的桌布翻开帧动画在播");
        var flyCanvas = Find("m_tfRewardFly").GetComponent<Canvas>();
        int popupOrder = Find(nameof(MergeRewardPopupUI)).GetComponent<Canvas>().sortingOrder;
        Assert.That(flyCanvas.overrideSorting && flyCanvas.sortingOrder > popupOrder, Is.True,
            $"奖励飞行层（{flyCanvas.sortingOrder}）排在弹窗与压暗（{popupOrder}）之上");
        var blocked = FirstMove(session);
        yield return Drag(blocked.Source, blocked.Target, covered: true);
        Assert.That(session.State, Is.SameAs(advanced), "领取表现播完前棋盘不可操作");

        // 逐帧记录飞行图标与时刻，同时连拍；新一天的订单第一次出现时记下那一帧的情况。
        var flights = new List<Flight>();
        var times = new Dictionary<int, float>();
        int newDayFrame = -1;
        float entering = 1;
        bool popupAtNewDay = true;
        void Observe()
        {
            times[Time.frameCount] = Time.time;
            if (OrderCards().Length == 0)
            {
                Assert.That(Shown("m_textDay"), Is.EqualTo(day.ToString()), "领取表现播完前顶栏还是前一天");
                Assert.That(GameModule.UIModule.GetWindow<GmMergeBoardUI>() is MergeBoardUI { Idle: false }, Is.True,
                    "领取表现播完前棋盘页不空闲");
                return;
            }
            if (newDayFrame >= 0)
                return;
            newDayFrame = Time.frameCount;
            popupAtNewDay = Exists(nameof(MergeRewardPopupUI));
            entering = OrderCards().Min(card => Find(card.gameObject, "m_rectCard").transform.localScale.x);
        }

        var shots = CaptureSequence("reward-claim", CLAIM_FRAMES, CLAIM_FRAME_SECONDS);
        var track = TrackFlights(session, flights, Observe);
        bool shooting = true, tracking = true;
        while (shooting || tracking)
        {
            if (tracking)
                tracking = track.MoveNext();
            if (shooting && (shooting = shots.MoveNext()))
                yield return shots.Current;
            else if (tracking)
                yield return null;
        }
        yield return SkipNewDay();
        yield return WaitFor(() =>
        {
            Observe();
            return newDayFrame >= 0;
        }, "领取表现播完后显示新一天的订单", 5);

        // 第 i 条（i ≥ 1）在起点等 0.4i 秒才出发；第一条点下即出发，开始记录时可能已离开起点，不在这里量。
        var rewardFlights = flights.Where(flight => flight.Layer == "m_tfRewardFly").ToArray();
        for (int i = 1; i < rewards.Count; i++)
        {
            var reward = rewards[i];
            var own = rewardFlights.Where(flight => Belongs(reward, flight.Icon, flight.Texture)).ToArray();
            Assert.That(own, Is.Not.Empty, $"第 {i} 条奖励 {reward.Type} 有飞行记录");
            float departure = own.Min(flight => times[flight.Path.First(step => step.Position != flight.Start).Frame]) - claimedAt;
            Assert.That(departure, Is.InRange(i * CLAIM_REWARD_INTERVAL, i * CLAIM_REWARD_INTERVAL + CLAIM_DEPARTURE_TOLERANCE),
                $"第 {i} 条奖励点领取后约 {i * CLAIM_REWARD_INTERVAL:0.0} 秒出发");
        }

        // 飞完才换天：新一天的订单不早于最后一枚飞行图标消失的那一帧出现，弹窗已关，订单从 0 弹出入场。
        Assert.That(newDayFrame, Is.GreaterThanOrEqualTo(rewardFlights.Max(flight => flight.LastFrame)), "最后一枚飞行图标到达后才换天");
        Assert.That(popupAtNewDay, Is.False, "换天时弹窗已关");
        Assert.That(entering, Is.LessThan(1f), "新一天的订单弹出入场");
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "领取表现播完后顶栏是新一天");
        Assert.That(flyCanvas.overrideSorting, Is.False, "弹窗关闭后奖励飞行层回到随棋盘页排序");
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        var free = FirstMove(session);
        yield return Drag(free.Source, free.Target);
        Assert.That(session.State, Is.Not.SameAs(advanced), "领取表现播完后棋盘可以操作");
        yield return WaitForPresentation(session);
    }

    /// <summary>
    /// 领取后奖励还在飞时被打断（spec #167 A9）：(a) 切后台，(b) 关掉棋盘页。两种情况弹窗与飞行图标都不留下，
    /// <c>Claimed</c>、<c>Closed</c> 各回调一次；回到前台或重开后直接是新一天的完整状态，棋盘可以操作。
    /// </summary>
    [UnityTest]
    public IEnumerator InterruptingClaimFlightsLeavesNothing() => Run(InterruptingClaimFlightsSteps());

    private static IEnumerator InterruptingClaimFlightsSteps()
    {
        yield return OnOrderRulesBoard(session => InterruptClaimFlightsSteps(session, closeBoard: false));
        yield return OnOrderRulesBoard(session => InterruptClaimFlightsSteps(session, closeBoard: true));
    }

    private static IEnumerator InterruptClaimFlightsSteps(IMergeBoardSession session, bool closeBoard)
    {
        int day = session.State.Day;
        yield return AtChainSpeed(OpenClaimableRewardPopup(session));
        var callbacks = CountRewardPopupCallbacks();
        var timeline = (TimelineAsset)Find("m_goPopupDirector").GetComponent<PlayableDirector>().playableAsset;
        yield return Click(Find("m_btnClaimReward"));
        yield return WaitFor(() => FlyingIcons().Any(icon => icon.parent.name == "m_tfRewardFly" && icon.localScale.x > 0.3f),
            "奖励图标弹出、正在飞", 2);
        Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.True, "弹窗还在收起");

        if (closeBoard)
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)) && !Exists("MergeCell0"), "棋盘页关闭时奖励弹窗一起关掉");
            Assert.That(RewardFlightsLeft(), Is.False, "关页后没有飞行图标");
            yield return AssertRewardPopupLeftNothing(timeline, callbacks, 1, 1, gameTime: false);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            yield return null;
            Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.False, "重建后不再弹奖励弹窗");
        }
        else
        {
            SimulatePause(true);
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)) && !RewardFlightsLeft(), "切后台时弹窗与飞行图标都不留下", 1);
            SimulatePause(false);
            yield return AssertRewardPopupLeftNothing(timeline, callbacks, 1, 1, gameTime: false);
        }

        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "直接是新一天");
        Assert.That(OrderCards(), Has.Length.EqualTo(session.Rules.Days[day].OrderIds.Count), "显示新一天的订单");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        var before = session.State;
        var move = FirstMove(session);
        yield return Drag(move.Source, move.Target);
        Assert.That(session.State, Is.Not.SameAs(before), "重建后棋盘可以操作");
        yield return WaitForPresentation(session);
    }

    // 慢用例提速（#410）：交付、奖励入场、领取表现这些共用链路只为走到被测时点、不受断言约束，临时按 4 倍速走
    // （联机夹具全程也是 4 倍速）；打断后按游戏时间确认不残留的等待也用这个倍速。touch-close 按不受 timeScale 影响的时间播，不会变快。
    private const float CHAIN_TIME_SCALE = 4f;

    /// <summary>
    /// 按 <see cref="CHAIN_TIME_SCALE"/> 倍速跑完 <paramref name="steps"/>，再还原 1 倍速；只包不受断言约束的共用链路。
    /// 只在 <see cref="OnOrderRulesBoard(Func{IMergeBoardSession, IEnumerator})"/> 内使用：中途失败时这里不还原，
    /// 由 TearDown 的 <see cref="DisposeAbandoned"/> 执行夹具的 finally 还原 1 倍速。
    /// </summary>
    private static IEnumerator AtChainSpeed(IEnumerator steps)
    {
        Time.timeScale = CHAIN_TIME_SCALE;
        yield return steps;
        Time.timeScale = 1;
    }

    /// <summary>
    /// 按游戏时间等 <paramref name="seconds"/> 秒，期间按 <see cref="CHAIN_TIME_SCALE"/> 倍速走：
    /// 打断后确认按游戏时间推进的 Director 与补间不回报、不残留。同 <see cref="AtChainSpeed"/>，失败时由夹具还原 timeScale。
    /// </summary>
    private static IEnumerator WaitGameSeconds(double seconds)
    {
        Time.timeScale = CHAIN_TIME_SCALE;
        var until = Time.timeAsDouble + seconds;
        while (Time.timeAsDouble < until)
            yield return null;
        Time.timeScale = 1;
    }

    /// <summary>交付当天订单、打开奖励弹窗，等入场 <c>open</c> 组播完、可以点领取（至多 <paramref name="seconds"/> 秒）。</summary>
    private static IEnumerator OpenClaimableRewardPopup(IMergeBoardSession session, float seconds = 30)
    {
        yield return DeliverDayAndOpenRewardPopup(session);
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场播完后可以点领取", seconds);
    }

    /// <summary>用 <see cref="OrderRules"/> 的受控订单打开 GM 离线棋盘页，跑完 <paramref name="steps"/> 后关窗、清存档。</summary>
    private static IEnumerator OnOrderRulesBoard(Func<IMergeBoardSession, IEnumerator> steps) =>
        OnOrderRulesBoard((session, _) => steps(session));

    /// <summary>同上，<paramref name="steps"/> 另收 <see cref="OrderRules"/> 的结果（受控订单 Big、Small）。</summary>
    private static IEnumerator OnOrderRulesBoard(
        Func<IMergeBoardSession, (MergeRules Rules, MergeOrder Big, MergeOrder Small), IEnumerator> steps)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = OrderRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session, config);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }
}
