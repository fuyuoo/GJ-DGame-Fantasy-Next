using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UI;

/// <summary>奖励弹窗的来源 Timeline 入场（spec #135 Q11–Q14、Q16）：只看界面节点，换天与奖励结算由共享玩法与 GameClientTests 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 入场连拍：Timeline 降到 1/4 速，按 Timeline 时间每 0.45 秒一帧，共 11 帧（约 0–4.6 秒），与来源 src-reward-07-01…11 对照。
    private const float REWARD_POPUP_TIME_SCALE = 0.25f;
    private const int REWARD_POPUP_FRAMES = 11;
    private const float REWARD_POPUP_FRAME_SECONDS = 0.45f;

    /// <summary>
    /// 领取日奖励后弹窗上 <c>m_goPopupDirector</c> 的 Director 唤醒即播；<c>open</c> 组动画轨道播完之前领取按钮不可点、之后可点；
    /// 烟花时段内烟花粒子在播；点领取后弹窗关闭，随后奖励入账、遮罩解开、新一天的订单入场。
    /// </summary>
    [UnityTest]
    public IEnumerator RewardPopupEntersWithTheSourceTimeline() => Run(RewardPopupEntersWithTheSourceTimelineSteps());

    private static IEnumerator RewardPopupEntersWithTheSourceTimelineSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, OrderRules(production).Rules);
            var rules = session.Rules;
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int day = session.State.Day;
            var unlocking = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
                session.State.States[cell] == CellState.DayMask && rules.InitialBoard[cell].UnlockDay <= day + 1).ToArray();
            yield return DeliverDayAndOpenRewardPopup(session);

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

            // 连拍期间逐帧看：open 组结束前不可点，结束后（留一帧余量）可点；烟花时段里烟花粒子在播。
            var fireworks = Find("fx_minecart_board_firework").GetComponentsInChildren<ParticleSystem>(true);
            bool sawLocked = false, sawUnlocked = false, sawFireworks = false;
            Time.timeScale = REWARD_POPUP_TIME_SCALE;
            var sequence = CaptureSequence("reward-popup-enter", REWARD_POPUP_FRAMES,
                REWARD_POPUP_FRAME_SECONDS / REWARD_POPUP_TIME_SCALE);
            while (sequence.MoveNext())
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
                yield return sequence.Current;
            }
            Time.timeScale = 1;
            Assert.That(sawLocked && sawUnlocked, Is.True, "连拍覆盖了 open 组结束前后");
            Assert.That(sawFireworks, Is.True, $"烟花时段（{fireworkStart:0.00}–{fireworkEnd:0.00}s）有烟花粒子在播");
            Assert.That(director.state, Is.EqualTo(PlayState.Playing), "循环特效继续播，不等 Director 结束");

            yield return Click(Find("m_btnClaimReward"));
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "点领取后弹窗关闭", 30);
            yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "弹窗关闭后显示新一天的订单");
            yield return WaitForPresentation(session);
            yield return WaitForIcons(session);
            foreach (int cell in unlocking)
                Assert.That(MaskActive(cell), Is.False, "弹窗关闭后经营日遮罩解开");
            Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    // 收起连拍：touch-close 按不受 timeScale 影响的时间播（约 1.8 秒），每 0.4 秒一帧，最后一帧落在弹窗关闭、奖励飞出时，
    // 与来源 src-reward-08-01…02 对照。
    private const int REWARD_CLOSE_FRAMES = 6;
    private const float REWARD_CLOSE_FRAME_SECONDS = 0.4f;

    /// <summary>奖励弹窗 Timeline 各根轨道平时的静音状态（spec #135 Q15）：只有入场组生效，弹窗怎么关都不能留下改动。</summary>
    private static readonly (string, bool)[] s_rewardTimelineMutes =
        { ("open", false), ("Activation Track", true), ("touch-close", true) };

    private static (string, bool)[] RootMutes(TimelineAsset timeline) =>
        timeline.GetRootTracks().Select(track => (track.name, track.muted)).ToArray();

    private static double TrackEnd(TrackAsset track) => track.GetClips().Select(clip => clip.end)
        .Concat(track.GetChildTracks().Select(TrackEnd)).DefaultIfEmpty(0).Max();

    /// <summary>
    /// 点领取后 Director 从 0 按不受 timeScale 影响的时间重播，只有 <c>touch-close</c> 组生效：
    /// <c>open</c> 组曲线不再把星星、横幅拉回入场起点，<c>touch-close</c> 把它们淡出；播到 <c>touch-close</c> 结束时弹窗关闭，
    /// 之后奖励飞出、新一天订单入场。点领取之后与关窗之后 Timeline 资源各根轨道的静音状态都与打开前一致。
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
                if (time > 0.55 && time < 1.0)
                {
                    Assert.That(star.localScale, Is.EqualTo(starScale), $"Timeline {time:0.00}s：open 组不再缩放星星");
                    Assert.That(trail.anchoredPosition, Is.EqualTo(trailPosition), $"Timeline {time:0.00}s：open 组不再移动横幅");
                    sawOpenWindow = true;
                }
                if (time > 1.1 && star.GetComponent<Image>().color.a < 0.01f)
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

        yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "弹窗关闭后显示新一天的订单");
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()));
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    /// <summary>
    /// 弹窗 Timeline 播放中被打断：(a) 入场烟花在播时切后台，(b) <c>touch-close</c> 播放中关掉棋盘页。
    /// 两种情况弹窗与它的 Director、烟花、收起光效都不留下，<c>Closed</c> 只回调一次，之后按新一天重建，
    /// Timeline 资源各根轨道静音状态与打开前一致。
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
        yield return DeliverDayAndOpenRewardPopup(session);
        var closed = CountRewardPopupClosed();
        var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
        var timeline = (TimelineAsset)director.playableAsset;
        var fireworks = Find("fx_minecart_board_firework").GetComponentsInChildren<ParticleSystem>(true);
        yield return WaitFor(() => fireworks.Any(ps => ps.particleCount > 0), "入场烟花在播");
        Assert.That(director.state, Is.EqualTo(PlayState.Playing), "入场还在播");

        var driver = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>().Single(item => item.GetType().Name == "MainMonoBehaviour");
        driver.SendMessage("OnApplicationPause", true);
        yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "切后台时奖励弹窗关掉");
        driver.SendMessage("OnApplicationPause", false);
        yield return AssertRewardPopupLeftNothing(timeline, closed, 1);

        yield return WaitForIcons(session);
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "回到前台按新一天重建");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    private static IEnumerator ClosingTheBoardDuringTouchCloseSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return DeliverDayAndOpenRewardPopup(session);
        var closed = CountRewardPopupClosed();
        var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
        var timeline = (TimelineAsset)director.playableAsset;
        double closeEnd = TrackEnd(timeline.GetRootTracks().Single(track => track.name == "touch-close"));
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场播完后可以点领取");
        yield return Click(claim.gameObject);
        yield return WaitFor(() => director.time > 0.3, "touch-close 在播");
        Assert.That(director.time, Is.LessThan(closeEnd), "touch-close 还没播完");

        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)) && !Exists("MergeCell0"),
            "棋盘页关闭时奖励弹窗一起关掉");
        yield return AssertRewardPopupLeftNothing(timeline, closed, closeEnd);

        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新打开棋盘页");
        yield return null;
        Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.False, "重建后不再弹奖励弹窗");
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()), "重开后为新一天");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
    }

    /// <summary>给打开着的奖励弹窗的 <c>Closed</c> 回调计数（注入夹具：只包一层，原回调照常调用）。</summary>
    private static Func<int> CountRewardPopupClosed()
    {
        var data = GameModule.UIModule.GetWindow<MergeRewardPopupUI>().UserData;
        var field = data.GetType().GetField("Closed");
        var original = (Action)field.GetValue(data);
        int count = 0;
        field.SetValue(data, (Action)(() =>
        {
            count++;
            original();
        }));
        return () => count;
    }

    /// <summary>
    /// 弹窗被打断后再等 <paramref name="seconds"/> 秒（真实时间，盖过被打断的收起本该结束的时刻）：
    /// <c>Closed</c> 只回调一次，没有播这条 Timeline 的 Director，烟花与收起光效节点都不在，静音状态与打开前一致。
    /// </summary>
    private static IEnumerator AssertRewardPopupLeftNothing(TimelineAsset timeline, Func<int> closed, double seconds)
    {
        var until = Time.realtimeSinceStartup + seconds + 0.3;
        while (Time.realtimeSinceStartup < until)
            yield return null;
        Assert.That(closed(), Is.EqualTo(1), "Closed 只回调一次");
        Assert.That(UnityEngine.Object.FindObjectsOfType<PlayableDirector>(true).Where(item => item.playableAsset == timeline),
            Is.Empty, "没有留下播奖励 Timeline 的 Director");
        Assert.That(Exists("fx_minecart_board_firework", false) || Exists("fx_common_icon_glow", false), Is.False,
            "烟花与收起光效不留下");
        Assert.That(RootMutes(timeline), Is.EqualTo(s_rewardTimelineMutes), "静音状态与打开前一致");
    }

    /// <summary>用 <see cref="OrderRules"/> 的受控订单打开 GM 离线棋盘页，跑完 <paramref name="steps"/> 后关窗、清存档。</summary>
    private static IEnumerator OnOrderRulesBoard(Func<IMergeBoardSession, IEnumerator> steps)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, OrderRules(production).Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }
}
