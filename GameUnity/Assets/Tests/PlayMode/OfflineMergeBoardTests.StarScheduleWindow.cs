using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>日程窗口各模板共用的部分（spec #562，票 #563）：返回按钮的显隐、结算的奖励位与奖励起飞点。</summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string MISSING_ART = "StarScheduleMissingArt";

    /// <summary>
    /// 前六天经界面走完互动、取景和结算，逐帧核对窗口里没有返回按钮；相册网格与单张照片有，从相册回到结算又没有。
    /// 素材缺失、演出进行不下去时有，点它能离开。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleShowsNoExitDuringTheShow() => Run(NoExitSteps());

    private static IEnumerator NoExitSteps()
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), NoExitTour);
        yield return MissingArtCanLeave(false);
        yield return MissingArtCanLeave(true);
    }

    private static IEnumerator NoExitTour(IMergeBoardSession session)
    {
        for (int day = 1; day <= 6; day++)
        {
            if (day > 1)
            {
                Submit(session, MergeCommand.ClaimDayReward(), $"领取第 {day - 1} 天日奖励");
                yield return SkipForwardedPresentation();
                FastForwardTo(session, day, ForwardStop.AllOrders);
                yield return SkipForwardedPresentation();
            }
            var schedule = session.Rules.Schedules[day];
            int frames = 0;
            void NoExit()
            {
                if (!Exists(nameof(StarScheduleUI)))
                    return;
                frames++;
                Assert.That(Exists("m_btnStarExit"), Is.False, $"第 {day} 天演出和结算里没有返回按钮");
            }
            yield return EachFrame(PlayStep(session, MergeCommand.RecordSchedulePhoto(day, schedule.Choices[0],
                PhotoInk(schedule))), NoExit);
            yield return EachFrame(WaitForSettlement(), NoExit);
            Assert.That(frames, Is.GreaterThan(10), $"第 {day} 天逐帧核对过窗口");
        }

        yield return PressStar("m_btnStarAlt");
        yield return WaitFor(() => Exists("m_goStarGrid"), "从结算进相册网格");
        Assert.That(Exists("m_btnStarExit"), Is.True, "相册网格有返回按钮");
        yield return PressStar("m_btnAlbumSlot0");
        Assert.That(Exists("m_btnStarExit"), Is.True, "单张照片有返回按钮");
        yield return PressStar("m_btnStarAlt");
        yield return PressStar("m_btnStarAction");
        yield return WaitForSettlement();
        Assert.That(Exists("m_btnStarExit"), Is.False, "回到结算又没有返回按钮");
        AssertSettlement(session);
    }

    /// <summary>第 1 天缺底图：<paramref name="settling"/> 为假时缺开场背景，为真时缺结算照片的底片（领取按钮点不了）。</summary>
    private static IEnumerator MissingArtCanLeave(bool settling)
    {
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 1);
        var opening = TbMergeShotConfig.DataList.Where(shot => shot.ScheduleId == row.Id).OrderBy(shot => shot.Id).First();
        string plate = row.Photo, image = opening.Image;
        try
        {
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(MISSING_ART)));
            if (settling)
                row.Photo = MISSING_ART;
            else
                opening.Image = MISSING_ART;
            yield return OnStarBoard(null, session =>
            {
                FastForwardTo(session, 1, ForwardStop.AllOrders);
                if (settling)
                    TakePhoto(session);
            }, session => LeaveMissingArt(settling));
        }
        finally
        {
            row.Photo = plate;
            opening.Image = image;
        }
    }

    private static IEnumerator LeaveMissingArt(bool settling)
    {
        if (!settling)
            yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_btnStarExit"), settling ? "结算底片缺失时有返回按钮" : "开场背景缺失时有返回按钮");
        if (settling)
            Assert.That(Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), Is.False, "没有成片时不能领取");
        yield return PressStar("m_btnStarExit");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "从缺素材的画面离开");
    }

    /// <summary>
    /// 受控日奖励一、二、三项：结算里全部显示并按数量居中，领取时每项从自己的图标起飞。一、二项从待领取的照片直接恢复结算；
    /// 三项在第 2 天经界面碰杯拍照，走显影后才露出奖励的那条路。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleShowsThreeRewards() => Run(ThreeRewardsSteps());

    private static IEnumerator ThreeRewardsSteps()
    {
        yield return LoadLogin();
        for (int count = 1; count <= 3; count++)
        {
            int day = count == 3 ? 2 : 1;
            var rules = ScheduleRewardRules(day, count);
            yield return OnStarBoard(rules, session =>
            {
                FastForwardTo(session, day, ForwardStop.AllOrders);
                if (day == 1)
                    TakePhoto(session);
            }, RewardsSteps);
        }
    }

    private static IEnumerator RewardsSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        if (!MergeGame.HasPendingPhoto(session.State))
            yield return PlayStep(session, MergeCommand.RecordSchedulePhoto(day, session.Rules.Schedules[day].Choices[0]));
        yield return WaitForSettlement();

        var rewards = session.Rules.Days[day - 1].Rewards;
        var icons = Enumerable.Range(0, 3).Where(i => Exists("m_imgPrize" + i)).Select(i => Find("m_imgPrize" + i)).ToArray();
        var texts = Enumerable.Range(0, 3).Where(i => Exists("m_textPrize" + i)).Select(i => Find("m_textPrize" + i)).ToArray();
        Assert.That(icons.Select(icon => icon.GetComponent<Image>().sprite.name), Is.EqualTo(rewards.Select(RewardIcon)),
            $"{rewards.Count} 项奖励的图标全部显示");
        Assert.That(texts.Select(text => text.GetComponent<Text>().text), Is.EqualTo(rewards.Select(reward => $"×{reward.Count}")),
            "每项奖励都有数量");
        var camera = icons[0].GetComponentInParent<GraphicRaycaster>().eventCamera;
        var boxes = icons.Zip(texts, (icon, text) =>
        {
            Rect a = ScreenRect(icon, camera), b = ScreenRect(text, camera);
            return Rect.MinMaxRect(a.xMin, Mathf.Min(a.yMin, b.yMin), b.xMax, Mathf.Max(a.yMax, b.yMax));
        }).ToArray();
        var screen = camera.pixelRect;
        Assert.That((boxes.First().xMin + boxes.Last().xMax) / 2, Is.EqualTo(screen.center.x).Within(.01f * screen.width), "整排居中");
        Assert.That(boxes.All(box => Contains(screen, box)), Is.True, "奖励都在屏幕内");
        for (int i = 1; i < boxes.Length; i++)
            Assert.That(boxes[i].xMin, Is.GreaterThan(boxes[i - 1].xMax), "相邻两项不重叠");
        yield return CaptureSettled($"star-rewards-{rewards.Count}");

        // 第一条点下就起飞，首次看到时可能已弹出一点；它的后几枚还在起点错峰等待，所以按最近的一枚量。
        var origins = icons.Select(icon => icon.transform.position).ToArray();
        float near = .5f * ((RectTransform)icons[0].transform).rect.width * icons[0].transform.lossyScale.x;
        var flights = new List<Flight>();
        TapStar("m_btnStarAction");
        yield return TrackFlights(session, flights);
        for (int i = 0; i < rewards.Count; i++)
        {
            var reward = rewards[i];
            var own = flights.Where(flight => flight.Layer == "m_tfRewardFly" && (reward.Type == RewardType.Piece
                ? flight.Icon == RewardIcon(reward) : flight.Texture == RewardFlyTexture(reward.Type))).ToArray();
            Assert.That(own, Is.Not.Empty, $"第 {i} 项奖励 {reward.Type} 有飞行图标");
            Assert.That(own.Min(flight => Vector2.Distance(flight.Start, origins[i])), Is.LessThan(near),
                $"第 {i} 项奖励 {reward.Type} 从自己的图标起飞");
        }
    }

    /// <summary>正式规则，只把第 <paramref name="day"/> 天的日奖励换成钻石、棋子、体力里的前 <paramref name="count"/> 项。</summary>
    private static MergeRules ScheduleRewardRules(int day, int count)
    {
        var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType,
            Path.Combine(Application.temporaryCachePath, $"star-{Guid.NewGuid():N}"), null)).Rules;
        int piece = production.Pieces.Values.Where(item => item.Kind == PieceKind.Product).Min(item => item.Id);
        var rewards = new[]
        {
            new RewardEntry(RewardType.Diamond, 0, 4), new RewardEntry(RewardType.Piece, piece, 2),
            new RewardEntry(RewardType.Stamina, 0, 6)
        }.Take(count).ToArray();
        var tables = ControlledTables(production, $"star-rewards-{count}");
        tables.Schedules = production.Schedules.Values.ToArray();
        tables.Days = production.Days.Select(item => item.Day == day ? new MergeDay(item.Day, rewards, item.OrderIds) : item).ToArray();
        return MergeRules.FromTables(tables);
    }

    private static void TakePhoto(IMergeBoardSession session)
    {
        int day = session.State.Day;
        Submit(session, MergeCommand.RecordSchedulePhoto(day, session.Rules.Schedules[day].Choices[0]), "拍照");
    }

    /// <summary>开一局 GM 离线棋盘（<paramref name="rules"/> 为空时用正式规则），开页前先跑 <paramref name="prepare"/>。</summary>
    private static IEnumerator OnStarBoard(MergeRules rules, Action<IMergeBoardSession> prepare,
        Func<IMergeBoardSession, IEnumerator> steps)
    {
        var previous = s_sessionField.GetValue(null);
        string saves = Path.Combine(Application.temporaryCachePath, $"star-{Guid.NewGuid():N}");
        var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, rules);
        try
        {
            prepare(session);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session);
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
        }
    }

    /// <summary>照常跑 <paramref name="steps"/>（含嵌套步骤），每次让出一帧之后调一次 <paramref name="check"/>。</summary>
    private static IEnumerator EachFrame(IEnumerator steps, Action check)
    {
        try
        {
            while (steps.MoveNext())
            {
                yield return steps.Current is IEnumerator nested ? EachFrame(nested, check) : steps.Current;
                check();
            }
        }
        finally
        {
            (steps as IDisposable)?.Dispose();
        }
    }

    /// <summary>结算显影完成，可以领取。</summary>
    private static IEnumerator WaitForSettlement() => WaitFor(() => Exists("m_rimgPhotograph") && Exists("m_btnStarAction") &&
        Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "结算可以领取");

    /// <summary>拍照前切后台关掉日程窗口，回来再点入口：演出里没有返回按钮，中途离开只有这条路。</summary>
    private static IEnumerator ReenterSchedule(string at)
    {
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), $"{at}切后台关窗");
        yield return PressStar("m_btnStarEntry");
    }

    /// <summary>拍照后直接关窗：切后台会让棋盘页随后自动重开结算，挡住存档按钮。</summary>
    private static IEnumerator CloseSettlement()
    {
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "关闭结算");
    }
}
