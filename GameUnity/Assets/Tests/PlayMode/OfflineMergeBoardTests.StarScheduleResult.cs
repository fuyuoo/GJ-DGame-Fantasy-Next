using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>第 1～4 天的结算动作和领取后的停留（spec #625，票 #628）。时刻、颜色和位置取自策划版各天的演出脚本，从结算画面出现或点下领取算起。</summary>
public sealed partial class OfflineMergeBoardTests
{
    private readonly struct ResultTimes
    {
        public readonly float Developed, StampFrom, StampTo, SweepFrom, SweepTo, RestFrom, RestTo, Glitter, Reward;

        public ResultTimes(float developed, float stampFrom, float stampTo, float sweepFrom, float sweepTo, float restFrom, float restTo, float glitter, float reward) =>
            (Developed, StampFrom, StampTo, SweepFrom, SweepTo, RestFrom, RestTo, Glitter, Reward) =
            (developed, stampFrom, stampTo, sweepFrom, sweepTo, restFrom, restTo, glitter, reward);
    }

    private static readonly ResultTimes[] s_resultTimes =
    {
        new(.80f, .93f, 1.22f, .58f, 2.24f, 1.00f, 1.72f, .19f, 1.66f), new(.77f, .88f, 1.12f, .52f, 2.21f, .93f, 1.54f, .33f, 1.56f),
        new(.82f, .91f, 1.20f, .75f, 2.36f, .96f, 1.71f, .19f, 1.54f), new(.79f, .87f, 1.25f, .59f, 2.26f, 1.05f, 1.73f, .32f, 1.68f)
    };
    private static readonly string[] s_resultBackdrops = { "StarDebut_wings_blur", "StarPicnic_cafe_blur", "StarSigning_fan_blur", "StarCampaign_fragrance_blur" };
    private static readonly int[] s_prizeTones = { 0xffebce, 0xffeba9, 0xffeaa9, 0xffeec9 };
    // 入册贴纸开始淡入的时刻（策划版 albumTime），0.32 秒贴好。
    private static readonly float[] s_stickerTimes = { 1.10f, .97f, 1.04f, 1.14f };
    // 点领取到提交领取的秒数。
    private static readonly float[] s_claimStays = { 1.11f, 0, .955f, 1.11f };

    /// <summary>
    /// 前四天拍完照：相纸从屏幕下方升起并显影，扫光、盖章，再缩小让位，标题和奖励淡入；动作播完前领取和相册都点不了。
    /// 背景是当天的虚化图，副标题写“已入册”，相册里不写。取图时三档屏幕各拍一组，连同领取后的停留。四天各走一遍演出，约 60 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleSettlementRisesAndDevelops() => Run(ResultSteps());

    private static IEnumerator ResultSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-result", ResultScreen, () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator ResultScreen(RenderTexture target)
    {
        for (int day = 1; day <= 4; day++)
        {
            int today = day;
            if (target.width == 1080 && target.height == 2400)
                yield return OnStarBoard(null, session => FastForwardTo(session, today, ForwardStop.AllOrders), session => RiseDay(session, today));
            if (Shooting)
                yield return OnStarBoard(null, session => FastForwardTo(session, today, ForwardStop.AllOrders), session => ShootResult(session, target, today));
        }
    }

    private static MergeCommand PhotoStep(IMergeBoardSession session)
    {
        int day = session.State.Day;
        var schedule = session.Rules.Schedules[day];
        return MergeCommand.RecordSchedulePhoto(day, schedule.Choices[0], PhotoInk(schedule));
    }

    private static bool OnResult(int day) => Exists("m_imgPrint") && Find("m_imgScene").GetComponent<Image>().sprite?.name == s_resultBackdrops[day - 1];

    private static float RendererAlpha(string name) => Find(name).GetComponent<CanvasRenderer>().GetAlpha();

    private static bool Clickable(string name) => Exists(name) && Find(name).GetComponent<Button>().IsInteractable();

    private static IEnumerator RiseDay(IMergeBoardSession session, int day)
    {
        string at = $"第 {day} 天结算";
        var times = s_resultTimes[day - 1];
        float start = -1, frame = 0, last = 0, height = float.MaxValue;
        int confetti = 0;
        bool opened = false;
        // 每件事第一次看到的时刻，从结算画面出现算起。
        var first = new Dictionary<string, float>();
        void Mark(string what, bool seen)
        {
            if (seen && !first.ContainsKey(what))
                first[what] = Time.unscaledTime - start;
        }
        void Sample()
        {
            if (!OnResult(day))
                return;
            // 换到结算的那一帧要合成照片，画面从下一帧起才动。
            if (!opened)
            {
                opened = true;
                return;
            }
            if (start < 0)
            {
                start = Time.unscaledTime;
                height = 1200 - Find("m_imgPrint").transform.localPosition.y;
                Assert.That(height, Is.GreaterThan(2000), $"{at}：相纸从屏幕下方升起");
            }
            else
                frame = Mathf.Max(frame, Time.unscaledDeltaTime);
            float y = 1200 - Find("m_imgPrint").transform.localPosition.y;
            Assert.That(y, Is.LessThanOrEqualTo(height + .01f), $"{at}：相纸一路上移");
            height = y;
            float title = RendererAlpha("m_textSceneTitle"), stamp = RendererAlpha("m_textStamp");
            Mark("显影", Find("m_rimgPhotograph").GetComponent<RawImage>().color.a >= 1);
            Mark("盖章开始", stamp > 0);
            Mark("盖好章", stamp >= 1);
            Mark("扫光", Exists("m_rectSweep"));
            if (Exists("m_rectSweep"))
                last = Time.unscaledTime - start;
            float sticker = Exists("m_imgDiaryCollected") ? RendererAlpha("m_imgDiaryCollected") : 0;
            Mark("贴纸露出", sticker > 0);
            Mark("贴纸贴好", sticker >= 1);
            Mark("贴纸闪星", Exists("m_rectFlare"));
            Mark("文字淡入", title > 0);
            Mark("停好", title >= 1);
            Mark("闪光声", PlayingClip(1100283));
            Mark("领奖声", PlayingClip(1100284));
            Mark("可以点", Clickable("m_btnStarAction"));
            Assert.That(Clickable("m_btnStarAction"), Is.EqualTo(Clickable("m_btnStarAlt")), $"{at}：领取和相册同时能点");
            Assert.That(RendererAlpha("m_textSceneLine"), Is.EqualTo(title).Within(1e-3f), $"{at}：奖励和标题一起淡入");
            confetti = Mathf.Max(confetti, ConfettiCount());
        }
        yield return ObserveFrames(PlayStep(session, PhotoStep(session)), Sample);
        yield return ObserveFrames(() => first.ContainsKey("停好") && last > 0 && !Exists("m_rectSweep"), Sample, $"{at}停好");
        yield return ObserveFrames(() => first.ContainsKey("领奖声"), Sample, $"{at}领奖声");

        float tolerance = .1f + frame;
        foreach (var (what, expected) in new[]
                 {
                     ("显影", times.Developed), ("盖章开始", times.StampFrom), ("盖好章", times.StampTo), ("扫光", times.SweepFrom),
                     ("贴纸露出", s_stickerTimes[day - 1]), ("贴纸贴好", s_stickerTimes[day - 1] + .32f), ("贴纸闪星", s_stickerTimes[day - 1] + .07f),
                     ("文字淡入", times.RestFrom), ("停好", times.RestTo), ("闪光声", times.Glitter), ("领奖声", times.Reward)
                 })
            Assert.That(first[what], Is.EqualTo(expected).Within(tolerance), $"{at}：{what}的时刻");
        Assert.That(last, Is.EqualTo(times.SweepTo).Within(tolerance), $"{at}：扫光结束的时刻");
        Assert.That(first["可以点"], Is.InRange(times.RestFrom + .5f * (times.RestTo - times.RestFrom), times.RestTo + tolerance), $"{at}：动作播完才能点");
        Assert.That(confetti, day == 1 ? Is.InRange(80, 108) : Is.Zero, $"{at}：彩带片数");
        AssertSettlement(session);

        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == day);
        string choice = G.R(row.NameTextIds[0]);
        int caption = 51000949 + day;
        Assert.That(Shown("m_textSceneCaption"), Is.EqualTo(day is 1 or 4 ? G.R(caption, choice) : G.R(caption)), $"{at}：副标题");
        Assert.That(Hex(Find("m_textSceneLine").GetComponent<Text>().color), Is.EqualTo(s_prizeTones[day - 1]), $"{at}：奖励标题颜色");
        var link = FrameBox("m_textStarAlt");
        Assert.That(link.center.y, Is.EqualTo(2115).Within(8), $"{at}：相册链接的高度");
        yield return PressStar("m_btnStarAlt");
        yield return PressAlbum(day);
        Assert.That(Shown("m_textSceneCaption"), Is.Empty, $"第 {day} 天相册里不写副标题");
    }

    // 每片彩带四个同色顶点，颜色只有五种，画在花瓣和闪星之前；不透明的才算。
    private static int ConfettiCount()
    {
        var mesh = Find("m_goAudience").GetComponent<CanvasRenderer>().GetMesh();
        if (mesh == null)
            return 0;
        var tones = new HashSet<int> { 0xffdf85, 0xffa1db, 0xffeab7, 0xc5a4ff, 0xadf3ff };
        return mesh.colors32.Count(color => tones.Contains(Hex(color))) / 4;
    }

    private static IEnumerator ShootResult(IMergeBoardSession session, RenderTexture target, int day)
    {
        var frames = new List<RenderTexture>();
        IEnumerator Shoot(string prefix, params float[] seconds)
        {
            float start = Time.unscaledTime;
            foreach (float at in seconds)
            {
                while (Time.unscaledTime - start < at - .005f)
                    yield return null;
                yield return new WaitForEndOfFrame();
                var copy = RenderTexture.GetTemporary(target.width, target.height, 0);
                Graphics.Blit(target, copy);
                copy.name = $"{target.name}-day{day}-{prefix}{at:0.00}";
                frames.Add(copy);
            }
        }
        try
        {
            // 走到快门为止，之后自己按，免得等表现结束。
            yield return PressStar("m_btnStarEntry");
            if (day == 1)
            {
                yield return PressStar("m_btnStarSkip");
                yield return PressStar("m_btnTone0");
                yield return PressStar("m_btnStarAction");
                yield return PressStar("m_btnStarSkip");
            }
            else
                yield return PressStar("m_btnStarSkip");
            if (day == 3)
            {
                yield return PressStar("m_btnStarAction");
                yield return WaitFor(() => Exists("m_btnStarAlt"), "一键签名写完");
                yield return PressStar("m_btnStarAction");
            }
            if (day == 4)
            {
                yield return PressStar("m_btnTone0");
                yield return PressStar("m_btnStarAction");
                yield return PressStar("m_btnPump");
            }
            yield return PressStar(day == 2 ? "m_btnGlasses" : "m_btnShutter");
            yield return WaitFor(() => OnResult(day), "结算");
            yield return null;
            yield return Shoot("r", .1f, .4f, .7f, 1, 1.3f, 1.6f, 2.6f);
            yield return WaitForSettlement();
            AssertInSafeArea(target, "m_btnStarAction");
            AssertInSafeArea(target, "m_btnStarAlt");
            if (day != 2)
            {
                TapStar("m_btnStarAction");
                yield return Shoot("c", .2f, .5f, .8f, day == 3 ? .9f : 1.05f);
            }
            foreach (var frame in frames)
            {
                var image = ReadTarget(frame);
                File.WriteAllBytes($"{SCREENSHOT_DIRECTORY}/{frame.name}.png", image.EncodeToPNG());
                UnityEngine.Object.Destroy(image);
            }
        }
        finally
        {
            frames.ForEach(RenderTexture.ReleaseTemporary);
        }
    }

    /// <summary>
    /// 点领取后，第 1、4 天停 1.11 秒、第 3 天停 0.955 秒、第 2 天立即提交，只提交一次；停留里顶栏淡入，奖励棋子飞进左上的临时奖励仓。
    /// 停留中切后台、按快照恢复、掉线都关窗且不领取，再进还在结算；提交失败时恢复成可以再次领取。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleClaimWaitsForTheFarewell() => Run(FarewellSteps());

    private static IEnumerator FarewellSteps()
    {
        yield return LoadLogin();
        for (int day = 1; day <= 4; day++)
        {
            int today = day;
            yield return OnStarBoard(null, Prepare(today), session => Farewell(session, today));
        }
        yield return OnStarBoard(null, Prepare(1), InterruptedFarewell);
        yield return OnStarBoard(null, Prepare(1), LostFarewell);

        static Action<IMergeBoardSession> Prepare(int day) => session =>
        {
            FastForwardTo(session, day, ForwardStop.AllOrders);
            TakePhoto(session);
        };
    }

    private static IEnumerator Farewell(IMergeBoardSession session, int day)
    {
        yield return WaitForSettlement();
        var rewards = session.Rules.Days[day - 1].Rewards;
        int claims = 0;
        void Count(IMergeBoardSession _, MergeCommitted commit) => claims += commit.Command.Kind == MergeCommandType.ClaimDayReward ? 1 : 0;
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(Count);
        try
        {
            float stay = s_claimStays[day - 1], start = Time.unscaledTime, frame = 0, shown = 0;
            var button = Find("m_btnStarAction").GetComponent<Button>();
            TapStar("m_btnStarAction");
            Assert.That(claims, Is.EqualTo(stay > 0 ? 0 : 1), $"第 {day} 天{(stay > 0 ? "停留结束才" : "立即")}提交领取");
            Vector2 landed = default;
            while (true)
            {
                if (stay > 0)
                    yield return null;
                frame = Mathf.Max(frame, Time.unscaledDeltaTime);
                if (claims > 0)
                    break;
                Assert.That(Exists("m_goClaim"), Is.True, $"第 {day} 天停留");
                Assert.That(Clickable("m_btnStarAction") || Clickable("m_btnStarAlt"), Is.False, $"第 {day} 天停留中不能再点");
                button.onClick.Invoke();
                float bar = Find("m_canvasGroupClaim").GetComponent<CanvasGroup>().alpha;
                Assert.That(bar, Is.GreaterThanOrEqualTo(shown), "顶栏一路淡入");
                shown = bar;
                for (int i = 0; i < 3; i++)
                    Assert.That(Exists("m_imgClaimPiece" + i), Is.EqualTo(i < rewards.Count && rewards[i].Type == RewardType.Piece), $"第 {i} 项只有棋子才飞");
                Assert.That(Exists("m_imgClaimDepot"), Is.EqualTo(rewards.Any(reward => reward.Type == RewardType.Piece)), "有棋子才露出奖励仓");
                int piece = rewards.ToList().FindIndex(reward => reward.Type == RewardType.Piece);
                if (piece >= 0)
                    landed = Find("m_rectStarFrame").transform.InverseTransformPoint(Find("m_imgClaimPiece" + piece).transform.position);
            }
            Assert.That(Time.unscaledTime - start, Is.EqualTo(stay).Within(.1f + frame), $"第 {day} 天停留的时长");
            if (stay > 0)
                Assert.That(shown, Is.GreaterThan(.8f), "顶栏已经淡入");
            yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "领取后关窗");
            if (day is 1 or 4)
                Assert.That(new[] { 540 + landed.x, 1200 - landed.y }, Is.EqualTo(new[] { 144f, 442f }).Within(1), $"第 {day} 天奖励棋子落进临时奖励仓");
            yield return WaitRealSeconds(.5f);
            Assert.That(claims, Is.EqualTo(1), $"第 {day} 天只领取一次");
            Assert.That(session.State.Day, Is.EqualTo(day + 1));
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(Count);
        }
    }

    // 点下领取，停留到一半。
    private static IEnumerator HalfFarewell()
    {
        yield return WaitForSettlement();
        TapStar("m_btnStarAction");
        yield return WaitRealSeconds(.4f);
        Assert.That(Exists("m_goClaim"), Is.True, "正在停留");
    }

    private static IEnumerator InterruptedFarewell(IMergeBoardSession session)
    {
        var interrupts = new (string What, Action Act)[]
        {
            ("切后台", () => { SimulatePause(true); SimulatePause(false); }),
            ("恢复快照", () => DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session))
        };
        foreach (var (what, act) in interrupts)
        {
            yield return HalfFarewell();
            var window = Find(nameof(StarScheduleUI));
            act();
            yield return WaitFor(() => window == null, $"停留中{what}关窗");
            yield return ObserveFrames(WaitRealSeconds(1.2f), () => Assert.That(MergeGame.HasPendingPhoto(session.State), Is.True, $"停留中{what}不领取"));
            yield return WaitForSettlement();
            Assert.That(Exists("m_goClaim"), Is.False, $"{what}后再进是没领取的结算");
        }
    }

    private static IEnumerator LostFarewell(IMergeBoardSession source)
    {
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        var session = new FlakySession(source);
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session);
        yield return HalfFarewell();
        session.Status = EMergeSessionStatus.Disconnected;
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "停留中掉线关窗");
        yield return WaitRealSeconds(1.2f);
        Assert.That((session.Claims, MergeGame.HasPendingPhoto(session.State)), Is.EqualTo((0, true)), "掉线不领取");
        session.Status = EMergeSessionStatus.Ready;

        yield return PressStar("m_btnStarEntry");
        yield return WaitForSettlement();
        session.Refuse = true;
        TapStar("m_btnStarAction");
        yield return WaitFor(() => session.Claims == 1, "停留结束提交领取");
        yield return null;
        Assert.That(Exists("m_goClaim"), Is.False, "提交失败收起停留");
        Assert.That(FadeColor().a, Is.Zero, "提交失败后画面不发白");
        Assert.That(Find("m_btnStarAction").GetComponent<CanvasGroup>().alpha, Is.EqualTo(1).Within(1e-3f), "领取按钮又露出来");
        session.Refuse = false;
        yield return WaitForSettlement();
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "再次领取后关窗");
        Assert.That((session.Claims, MergeGame.HasPendingPhoto(session.State)), Is.EqualTo((2, false)), "第二次领取成功");
    }

    /// <summary>借真实离线会话的状态，连接状态和提交成败由用例决定。</summary>
    private sealed class FlakySession : IMergeBoardSession
    {
        private readonly IMergeBoardSession m_source;
        public FlakySession(IMergeBoardSession source) => m_source = source;
        /// <summary>为真时提交不出去。</summary>
        public bool Refuse;
        /// <summary>提交过几次领取，含没提交出去的。</summary>
        public int Claims { get; private set; }
        public EMergeSessionStatus Status { get; set; } = EMergeSessionStatus.Ready;
        public ESessionFailure Failure => ESessionFailure.None;
        public MergeRules Rules => m_source.Rules;
        public IMergeQuery State => m_source.State;
        public long LogicalTime => m_source.LogicalTime;
        public IMergeQuery Project() => m_source.Project();
        public bool CanSubmit => true;
        public bool SkipBubbleConfirmation { get; set; }
        public bool CanRetry => false;
        public int PendingCount => 0;
        public bool SyncDelayed => false;
        public bool SwitchPaused => false;
        public bool? NeedsReplay => null;
        public bool DroppedPending => false;
        public MergeSavedProgress? SavedProgress => null;
        public string Notice => null;
        public void Retry() => throw new InvalidOperationException();

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            if (command.Kind == MergeCommandType.ClaimDayReward)
                Claims++;
            rejection = MergeRejection.None;
            return !Refuse && m_source.TrySubmit(command, out rejection);
        }
    }
}
