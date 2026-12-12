using System;
using System.Collections;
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

/// <summary>新一天弹窗（spec #216，#223）：领日奖励的表现播完后播来源 UI_PopNewDay 过场，结束后才换天。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 过场连拍：按真实时间每 0.5 秒一帧，共 6 帧（约 0–2.5 秒），与来源 src-reward-08-05…12 对照。
    private const int NEW_DAY_FRAMES = 6;
    private const float NEW_DAY_FRAME_SECONDS = 0.5f;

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

    /// <summary>弹窗上翻走的是刚完成的一天、翻出的是新一天，标题是界面文本 51000152。</summary>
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
    /// 弹窗播放中被打断：(a) 切后台，(b) 关掉棋盘页。两种情况弹窗、Director 与粒子都不留下，结束回报只有一次且不再生效，
    /// Timeline 资源各轨道静音状态不变；之后按新一天重建。
    /// </summary>
    [UnityTest]
    public IEnumerator InterruptingTheNewDayPopupLeavesNothingBehind() => Run(InterruptingTheNewDayPopupSteps());

    private static IEnumerator InterruptingTheNewDayPopupSteps()
    {
        yield return OnOrderRulesBoard(PausingDuringTheNewDayPopupSteps);
        yield return OnOrderRulesBoard(ClosingTheBoardDuringTheNewDayPopupSteps);
    }

    private static IEnumerator PausingDuringTheNewDayPopupSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return ClaimAndOpenNewDay(session);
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
    }

    private static IEnumerator ClosingTheBoardDuringTheNewDayPopupSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        yield return ClaimAndOpenNewDay(session);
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
    }

    /// <summary>交完当天订单、点进度卡、点领取，等到新一天弹窗出现（领取表现约 3 秒）。</summary>
    private static IEnumerator ClaimAndOpenNewDay(IMergeBoardSession session)
    {
        yield return DeliverDayAndOpenRewardPopup(session);
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场播完后可以点领取", 30);
        yield return Click(claim.gameObject);
        yield return WaitFor(() => Exists(nameof(MergeNewDayPopupUI)), "领取表现播完后新一天弹窗出现", 30);
    }

    /// <summary>
    /// 记下弹窗 Timeline 资源、各轨道静音状态，并给结束回报 <c>Finished</c> 计数（注入夹具：只包一层，原回调照常调用）。
    /// </summary>
    private static (TimelineAsset, bool[], Func<int>) WatchNewDayPopup()
    {
        var timeline = (TimelineAsset)Find("m_goNewDayDirector").GetComponent<PlayableDirector>().playableAsset;
        var data = GameModule.UIModule.GetWindow<MergeNewDayPopupUI>().UserData;
        var field = data.GetType().GetField("Finished");
        var finished = (Action)field.GetValue(data);
        int count = 0;
        field.SetValue(data, (Action)(() =>
        {
            count++;
            finished();
        }));
        return (timeline, Mutes(timeline), () => count);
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
    /// 被打断后再等过 Timeline 本该结束的时刻：<c>Finished</c> 只回调一次，没有播这条 Timeline 的 Director，
    /// 粒子节点不在，静音状态与打开时一致。
    /// </summary>
    private static IEnumerator AssertNewDayPopupLeftNothing(TimelineAsset timeline, bool[] mutes, Func<int> finished)
    {
        var until = Time.realtimeSinceStartup + (float)timeline.duration + 0.3f;
        while (Time.realtimeSinceStartup < until)
            yield return null;
        Assert.That(finished(), Is.EqualTo(1), "Finished 只回调一次");
        Assert.That(UnityEngine.Object.FindObjectsOfType<PlayableDirector>(true).Where(item => item.playableAsset == timeline),
            Is.Empty, "没有留下播新一天 Timeline 的 Director");
        Assert.That(Exists("fx_newday_group_001", false), Is.False, "粒子不留下");
        Assert.That(Mutes(timeline), Is.EqualTo(mutes), "静音状态不变");
    }
}
