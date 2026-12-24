using System;
using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>最后一天领取之后（spec #562「第 6 天领取后」「全部完成之后」，票 #568）：奖励飞完打开收齐的相册，之后只能看相册。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 第 6 天拍完照没领取就关页读档，重进回到结算；领取后奖励在棋盘上飞行并到账，飞完才自动打开相册并保持打开，
    /// 六张收齐、第 6 格写编号；返回后棋盘可玩、没有日程入口，从头像星标和进度卡的进度弹窗都能再开相册，读档后相同。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleFinalDayOpensTheAlbum() => Run(OnFinalDay(FinalDayOpensSteps));

    private static IEnumerator FinalDayOpensSteps(ScheduleRun run)
    {
        yield return WaitForSettlement();
        yield return CloseSettlement();
        yield return ReloadSchedule(run);
        var session = run.Session;
        Assert.That(MergeGame.HasPendingPhoto(session.State), Is.True, "读档后照片还没领取");
        yield return WaitForSettlement();

        var before = session.State;
        var (diamond, depot) = FinalRewards(session);
        TapStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "领取后日程窗口关闭");
        int flying = 0, shots = 0;
        float start = Time.realtimeSinceStartup;
        while (!Exists("m_goStarGrid"))
        {
            Assert.That(Time.realtimeSinceStartup - start, Is.LessThan(30), "奖励飞完后自动打开相册");
            Assert.That(Exists(nameof(MergeNewDayPopupUI)), Is.False, "没有新一天弹窗");
            if (FlyingIcons().Any(icon => icon.parent.name == "m_tfRewardFly"))
                flying++;
            yield return Shooting && Time.realtimeSinceStartup - start >= shots * .15f
                ? CaptureTarget(run.Target, $"{run.Target.name}-claim-{++shots:00}") : null;
        }
        Assert.That(flying, Is.GreaterThan(0), "打开相册前奖励在棋盘上飞行");
        // 最后一枚图标到达和相册打开在同一帧，这一帧结束时图标才真正销毁。
        yield return null;
        Assert.That(FlyingIcons(), Is.Empty, "奖励飞完才打开相册");
        Assert.That((session.State.Day, session.State.AllDaysCompleted), Is.EqualTo((before.Day, true)));
        Assert.That((session.State.Diamond, session.State.RewardDepot.Count), Is.EqualTo((diamond, depot)), "奖励到账");
        AssertTopBar(session.State);

        yield return AssertFinalAlbum(session);
        for (float until = Time.realtimeSinceStartup + 1; Time.realtimeSinceStartup < until;)
        {
            yield return null;
            Assert.That(Exists("m_goStarGrid"), Is.True, "相册保持打开");
        }
        yield return CaptureTarget(run.Target, $"{run.Target.name}-album");
        yield return LeaveFinalAlbum();
        yield return WaitForIdle();
        yield return AfterAllDays(session);
        yield return CaptureSettled($"{run.Target.name}-board", target: run.Target);

        yield return ReloadSchedule(run);
        yield return WaitForIdle();
        Assert.That(run.Session.State.AllDaysCompleted, Is.True, "读档后仍为全部完成");
        yield return AfterAllDays(run.Session);
    }

    /// <summary>奖励飞行中切后台再回来：奖励已到账，不自动打开相册，也不回到结算。</summary>
    [UnityTest]
    public IEnumerator StarScheduleFinalDayPauseSkipsTheAlbum() => Run(OnFinalDay(FinalDayPauseSteps));

    private static IEnumerator FinalDayPauseSteps(ScheduleRun run)
    {
        var session = run.Session;
        yield return WaitForSettlement();
        var (diamond, depot) = FinalRewards(session);
        TapStar("m_btnStarAction");
        yield return WaitFor(() => FlyingIcons().Length > 0, "奖励开始飞行");
        Assert.That(Shown("m_textDiamond") != diamond.ToString() || Exists("MergeRewardDepot") != depot > 0, Is.True, "切后台时奖励还没全部到账");
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitForIdle();
        Assert.That((session.State.Diamond, session.State.RewardDepot.Count), Is.EqualTo((diamond, depot)), "奖励到账");
        AssertTopBar(session.State);
        Assert.That(Exists("MergeRewardDepot"), Is.EqualTo(depot > 0), "奖励棋子在临时奖励仓");
        // 走过领取表现原本会播完的时间。
        yield return EachFrame(WaitGameSeconds(5), () =>
            Assert.That(Exists(nameof(StarScheduleUI)), Is.False, "切后台回来不自动打开相册"));
        Assert.That(Exists("m_btnStarEntry"), Is.False, "没有日程入口");
    }

    private static (int Diamond, int Depot) FinalRewards(IMergeBoardSession session)
    {
        var rewards = session.Rules.Days[session.State.Day - 1].Rewards;
        int Sum(RewardType type) => rewards.Where(reward => reward.Type == type).Sum(reward => reward.Count);
        return (session.State.Diamond + Sum(RewardType.Diamond), session.State.RewardDepot.Count + Sum(RewardType.Piece));
    }

    /// <summary>领取之后的相册网格：六张收齐，主按钮是返回棋盘。</summary>
    private static IEnumerator AssertFinalAlbum(IMergeBoardSession session)
    {
        yield return AssertAlbumGrid(session, false);
        Assert.That(Shown("m_textStarAction"), Is.EqualTo(G.R(51000614)), "主按钮为返回棋盘");
    }

    /// <summary>全部完成之后：没有日程入口，棋盘可玩；从头像星标和进度卡都能打开进度弹窗，再进相册、返回。</summary>
    private static IEnumerator AfterAllDays(IMergeBoardSession session)
    {
        Assert.That(Exists(nameof(StarScheduleUI)) || Exists("m_btnStarEntry"), Is.False, "不自动重演，也没有日程入口");
        var before = session.State;
        var move = FirstMove(session);
        yield return Drag(move.Source, move.Target);
        Assert.That(session.State, Is.Not.SameAs(before), "棋盘可以操作");
        yield return WaitForIdle();
        foreach (string entry in new[] { "m_btnDay", "m_btnDiaryCamera" })
        {
            yield return PressStar(entry);
            yield return PressStar("m_btnStarAlbum");
            yield return WaitFor(() => Exists("m_btnAlbumSlot0"), $"从 {entry} 打开相册");
            yield return AssertFinalAlbum(session);
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "返回棋盘");
        }
    }

    /// <summary>1080×2400 一档屏幕上，第 6 天已经拍照、还没领取的 GM 离线棋盘。</summary>
    private static IEnumerator OnFinalDay(Func<ScheduleRun, IEnumerator> steps)
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-final", target => target.width != 1080 || target.height != 2400 ? null : OnStarRun(null, session =>
        {
            FastForwardTo(session, session.Rules.Days.Count, ForwardStop.AllOrders);
            TakePhoto(session);
        }, run =>
        {
            run.Target = target;
            return steps(run);
        }), () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }
}
