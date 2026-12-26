using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>第 4 天的片名、对白、试色、试香、喷雾、取景和声音（spec #625，票 #632）。时刻、位置和颜色取自策划版第 4 天的演出脚本，片名从那边的 9.7 秒开始。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 从片名走到按下快门：片名没淡完第一句对白已经淡入，两句对白各自淡入、一起淡出；试色界面整组淡入淡出，三个色球在策划版的位置，选中的名称放大；
    /// 试香没有压暗，“重新试色”有底框；喷洒后标题和按钮淡出、星光散开；取景是虚化背景，照片缩到位。取图时三档屏幕各拍一组，另拍三种唇色。
    /// 约 15 秒，受演出的真实时间限制。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleCampaignFollowsThePlanner() => Run(CampaignLookSteps());

    private static IEnumerator CampaignLookSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-campaign", target =>
        {
            bool full = target.width == 1080 && target.height == 2400;
            return full || Shooting ? OnStarBoard(null, session => FastForwardTo(session, 4, ForwardStop.AllOrders), _ => CampaignLook(target, full)) : null;
        }, () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator CampaignLook(RenderTexture target, bool full)
    {
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 4);
        using var film = new ConcertFilm(target);
        float ActionAlpha() => Find("m_btnStarAction").GetComponent<CanvasGroup>().alpha;
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_goCrossing"), "转场");
        yield return WaitFor(() => !Exists("m_goCrossing"), "片名");
        float start = Time.unscaledTime;
        if (full)
            Assert.That(Alpha("m_textSceneCaption"), Is.LessThan(.05f), "画面刚显影时还没有片名");
        yield return film.Shoot("reveal", start, .05f, .1f, .2f);
        if (full && !Shooting)
        {
            yield return HalfShown(() => Alpha("m_textSceneCaption"), start, .255f, "片名淡入");
            Assert.That(Hues("m_goAudience"), Is.SupersetOf(new[] { 0x123c43, 0xfff0b6 }), "从青绿的暗场亮起来，顶上的灯在闪");
        }
        yield return film.Shoot("reveal", start, .3f, .45f, .6f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneCaption") == 1, "片名停好");
            Assert.That((Shown("m_textSceneTitle"), Shown("m_textSceneCaption")), Is.EqualTo((G.R(row.TitleTextId), "首次品牌合作")));
            AssertDesignPoint("m_textSceneCaption", new Vector2(540, 370), "片名框里的字");
            Assert.That((Alpha("m_textSceneLine"), Alpha("m_textSceneNote")), Is.EqualTo((0f, 0f)), "还没有对白");
        }
        yield return film.Shoot("reveal", start, 1);
        if (full)
        {
            yield return WaitFor(() => !Hues("m_goAudience").Overlaps(new[] { 0x123c43, 0xfff0b6 }), "暗场和灯都收了", 1);
            yield return HalfShown(() => Alpha("m_textSceneLine"), start, 1.33f, "第一句淡入");
            if (!Shooting)
                Assert.That(Alpha("m_textSceneCaption"), Is.GreaterThan(.05f), "第一句淡入时片名还没淡完");
        }
        yield return film.Shoot("reveal", start, 1.3f, 1.45f, 1.8f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneCaption") == 0 && Alpha("m_textSceneLine") == 1, "片名淡完，第一句停好", 1);
            AssertDesignPoint("m_textSceneLine", new Vector2(424, 189), "第一句对白");
            Assert.That(Hex(Find("m_textSceneLine").GetComponent<Text>().color), Is.EqualTo(0x15464c), "对白是深青字");
            yield return HalfShown(() => Alpha("m_textSceneNote"), start, 2.372f, "第二句淡入");
        }
        yield return film.Shoot("reveal", start, 2.45f, 2.9f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneNote") == 1, "第二句停好");
            AssertDesignPoint("m_textSceneNote", new Vector2(684, 385), "第二句对白");
            yield return WaitFor(() => !Exists("m_btnStarSkip"), "对白快完时收掉跳过按钮");
            Assert.That(Time.unscaledTime - start, Is.EqualTo(3.2f).Within(.1f + Time.unscaledDeltaTime), "收掉跳过按钮的时刻");
        }
        yield return film.Shoot("reveal", start, 3.3f);
        if (full)
        {
            yield return HalfShown(() => 1 - Alpha("m_textSceneLine"), start, 3.495f, "第一句淡出");
            Assert.That(Alpha("m_textSceneNote"), Is.EqualTo(Alpha("m_textSceneLine")).Within(1e-3f), "两句一起淡出");
        }
        yield return film.Shoot("reveal", start, 3.45f, 3.6f);

        yield return WaitFor(() => Exists(STAR_OPTION + 0), "试色");
        start = Time.unscaledTime;
        float Zoom() => Find("m_rimgMirror").transform.localScale.x;
        float near = Zoom();
        yield return film.Shoot("fit", start, .1f, .2f);
        if (full && !Shooting)
            yield return HalfShown(ActionAlpha, start, .35f, "试色界面淡入");
        yield return film.Shoot("fit", start, .35f, .6f);
        if (full)
        {
            yield return WaitFor(() => ActionAlpha() == 1, "试色界面停好");
            Assert.That(near / Zoom(), Is.EqualTo(1.05f).Within(.01f), "进试色时镜头缩回");
            for (int i = 0; i < 3; i++)
            {
                AssertDesignPoint(STAR_OPTION + i, new Vector2(252 + 288 * i, 1794), "色球的点击范围");
                AssertDesignPoint(STAR_OPTION_NAME + i, new Vector2(252 + 288 * i, 1898), "色号名称");
            }
            AssertDesignPoint("m_btnStarAction", new Vector2(540, 2129), "就用这一色");
            Assert.That(Find(STAR_OPTION_NAME + 0).GetComponent<Text>().fontSize, Is.GreaterThan(Find(STAR_OPTION_NAME + 1).GetComponent<Text>().fontSize), "选中的名称放大");
            Assert.That(Hues("m_goAudience"), Is.SupersetOf(new[] { 0xfff1bc, 0xfff8db, 0xffa98a, 0xbf5340, 0x8b1039, 0xc43169 }), "色球的外圈和三段渐变");
            Assert.That(Hues("m_goAudience"), Has.No.Member(0xffc777), "试色没有左上的暖光");
        }
        yield return film.Shoot("fit", start, 1.5f);
        if (Shooting)
        {
            foreach (int i in new[] { 1, 2, 0 })
            {
                yield return PressStar(STAR_OPTION + i);
                yield return film.Shoot($"tone{i}at", Time.unscaledTime - Time.unscaledDeltaTime, .05f, .1f, .2f, .3f, .6f);
            }
        }

        yield return PressStar("m_btnStarAction");
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return film.Shoot("wear", start, .1f, .2f);
        if (full && !Shooting)
            yield return HalfShown(() => 1 - ActionAlpha(), start, .245f, "试色界面淡出");
        yield return film.Shoot("wear", start, .3f, .4f);

        yield return WaitFor(() => Exists("m_btnPump"), "试香");
        start = Time.unscaledTime;
        yield return film.Shoot("bottle", start, .05f, .1f);
        if (full && !Shooting)
            yield return HalfShown(ActionAlpha, start, .215f, "试香的标题和按钮淡入");
        yield return film.Shoot("bottle", start, .2f, .35f, .6f);
        if (full)
        {
            yield return WaitFor(() => ActionAlpha() == 1, "试香停好");
            AssertDesignPoint("m_textSceneCaption", new Vector2(540, 494), "试香的说明");
            AssertDesignPoint("m_btnStarAction", new Vector2(540, 2050), "喷洒香水");
            AssertDesignPoint("m_btnStarAlt", new Vector2(540, 2241), "重新试色");
            Assert.That(Hues("m_goAudience"), Is.SupersetOf(new[] { 0x113737, 0xfffce2, 0xfffacd }), "重新试色的底框、喷头的光圈");
            Assert.That(Hues("m_goAudience"), Has.No.Member(0x291426).And.No.Member(0x3f2c39), "试香不压暗");
        }
        yield return film.Shoot("bottle", start, 1.5f);

        yield return PressStar("m_btnPump");
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        if (full)
            Assert.That((Exists("m_btnStarAlt"), Exists("m_btnPump")), Is.EqualTo((false, false)), "点下立刻收掉重新试色");
        yield return film.Shoot("mist", start, .05f, .1f);
        if (full && !Shooting)
            yield return HalfShown(() => 1 - ActionAlpha(), start, .14f, "喷洒后按钮淡出");
        yield return film.Shoot("mist", start, .2f, .3f, .5f);
        int most = 0;
        void CountMist()
        {
            if (Exists("m_rimgMist"))
                most = Mathf.Max(most, Find("m_rimgMist").GetComponent<CanvasRenderer>().GetMesh().vertexCount);
        }
        if (full)
        {
            yield return ObserveFrames(() => Time.unscaledTime - start >= .7f, CountMist, "星光散开");
            Assert.That(Exists("m_btnStarAction"), Is.False, "按钮已经收掉");
            // 每颗星光的光晕四个顶点。
            Assert.That(SparkCount("m_rimgMist", 0xfffae0), Is.GreaterThan(4 * 12), "星光从喷口散开");
        }
        yield return film.Shoot("mist", start, .8f, 1.1f, 1.4f);

        yield return ObserveFrames(() => Exists("m_btnShutter"), CountMist, "取景");
        if (full)
            Assert.That(most, Is.InRange(1000, 2500), "喷雾任一帧的顶点数");
        start = Time.unscaledTime;
        yield return film.Shoot("cam", start, .1f, .2f, .35f, .5f, .8f);
        if (full)
        {
            Assert.That(Find("m_imgScene").GetComponent<Image>().sprite.name, Is.EqualTo(row.BlurBackdrop), "取景垫的是事先虚化的图");
            yield return WaitFor(() => Mathf.Abs(Find("m_rimgSelfie").transform.localScale.x * 1015 - 1014) < .1f, "照片缩到位", 1);
            AssertDesignPoint("m_rimgSelfie", new Vector2(540, 1010), "照片");
            AssertDesignPoint("m_textSceneCaption", new Vector2(540, 366), "取景的说明");
            AssertDesignPoint("m_btnShutter", new Vector2(540, 1761), "快门");
            AssertDesignPoint("m_btnStarAction", new Vector2(540, 1973), "拍摄品牌照");
            AssertDesignPoint("m_btnStarAlt", new Vector2(540, 2187), "重新试色");
            Assert.That(Shown("m_textSceneCaption"), Does.StartWith("香氛系列").And.EndWith(G.R(row.NameTextIds[0])));
            // 策划版“香氛系列   /   蜜桃茶”43 号宽 396。
            Assert.That(FrameBox("m_textSceneCaption").width, Is.EqualTo(396).Within(396 * .03f), "说明的字宽");
            Assert.That(Find("m_textSceneCaption").GetComponent<Outline>().enabled, Is.False, "取景的说明没有描边");
            Assert.That((SparkCount("m_goLightRig") > 20, SparkCount("m_goAudience")), Is.EqualTo((true, 1)), "闪星在照片后面，前面只有一颗");
        }
        yield return film.Shoot("cam", start, 1.5f);
        if (Shooting && full)
        {
            foreach (int i in new[] { 1, 2, 0 })
            {
                yield return PressStar("m_btnStarAlt");
                yield return film.Shoot($"retry{i}at", Time.unscaledTime, .1f);
                yield return PressStar(STAR_OPTION + i);
                yield return PressStar("m_btnStarAction");
                yield return PressStar("m_btnPump");
                yield return WaitFor(() => Exists("m_btnShutter"), "换色后的取景");
                yield return film.Shoot($"camtone{i}at", Time.unscaledTime, 1.5f);
            }
        }

        yield return PressStar("m_btnShutter");
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        if (full)
            Assert.That(Exists("m_btnStarAlt"), Is.False, "按下快门收掉重新试色");
        yield return film.Shoot("snap", start, .05f, .1f, .2f);
        film.Save();
    }

    // 每颗普通闪星的光晕只有中心一个顶点不透明，颜色是这个。
    private static int SparkCount(string layer, int halo = 0xfff1ae)
    {
        var mesh = Find(layer).GetComponent<CanvasRenderer>().GetMesh();
        return mesh == null ? 0 : mesh.colors32.Count(color => color.a > 0 && Hex(color) == halo);
    }

    /// <summary>
    /// 换唇色时先回到没涂的原唇，再从左往右抹上新颜色；抹到一半换另一种，最后停在新选的颜色上，取景、成片和存档都是它。
    /// 约 10 秒，受演出的真实时间限制。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleCampaignLipsWipe() => Run(LipsWipeSteps());

    private static IEnumerator LipsWipeSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-lips", target => target.width == 1080 && target.height == 2400
            ? OnStarBoard(null, session => FastForwardTo(session, 4, ForwardStop.AllOrders), session => LipsWipe(session, target)) : null,
            () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator LipsWipe(IMergeBoardSession session, RenderTexture target)
    {
        // 嘴唇左右两边各取一点，试妆图的像素。
        Vector2 left = new(470, 797), right = new(566, 788);
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists(STAR_OPTION + 0), "试色");
        yield return WaitRealSeconds(.8f);

        // 逐帧记下抹到哪里，和那一帧的画面。
        IEnumerator Wipe(int shade, List<(float Edge, Color32 Left, Color32 Right)> seen)
        {
            var frames = new List<(float Edge, RenderTexture Image)>();
            yield return PressStar(STAR_OPTION + shade);
            for (float until = Time.unscaledTime + .8f; Time.unscaledTime < until;)
            {
                yield return new WaitForEndOfFrame();
                float edge = Exists("m_rimgLip") ? LipEdge() : 425;
                if (frames.Count > 0 && Mathf.Approximately(frames[^1].Edge, edge) && Time.unscaledTime < until - .1f)
                    continue;
                var copy = RenderTexture.GetTemporary(target.width, target.height, 0);
                Graphics.Blit(target, copy);
                frames.Add((edge, copy));
            }
            Vector2Int a = MirrorPoint(left), b = MirrorPoint(right);
            foreach (var (edge, frame) in frames)
            {
                var image = ReadTarget(frame);
                seen.Add((edge, image.GetPixel(a.x, a.y), image.GetPixel(b.x, b.y)));
                UnityEngine.Object.Destroy(image);
                RenderTexture.ReleaseTemporary(frame);
            }
        }

        static int Apart(Color32 a, Color32 b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
        static bool Partly((float Edge, Color32 Left, Color32 Right) frame) => frame.Edge is > 425 and < 555;
        static bool Halfway((float Edge, Color32 Left, Color32 Right) frame) => frame.Edge is > 490 and < 555;
        List<(float Edge, Color32 Left, Color32 Right)> berry = new(), rose = new();
        // 抹到一半只有几帧，机器一卡就会跳过去：没采到就换回上一种颜色再点一次，最多五次。
        for (int i = 0; i < 5 && (!berry.Any(Partly) || !rose.Any(Halfway)); i++)
        {
            berry.Clear();
            rose.Clear();
            yield return Wipe(1, berry);
            yield return Wipe(2, rose);
        }
        Assert.That(berry[^1].Edge, Is.EqualTo(590).Within(.5f), "抹到最右边");
        Assert.That(Apart(berry[^1].Left, rose[^1].Left), Is.GreaterThan(30), "两种颜色看得出不同");
        // 闪星跟着抹到的位置走，会盖住左边那一点，左边只看颜色已经变了。
        var half = rose.First(Halfway);
        var bare = berry.First(Partly);
        Assert.That(Apart(half.Left, berry[^1].Left), Is.GreaterThan(30), "抹到一半，左边已经是新颜色");
        Assert.That(Apart(half.Right, bare.Right), Is.LessThan(12), "抹到一半，右边是没涂的原唇，不留上一种颜色");
        Assert.That(Apart(half.Right, berry[^1].Right), Is.GreaterThan(30), "上一种颜色已经收掉");

        // 抹到一半换另一种。
        yield return PressStar(STAR_OPTION + 0);
        yield return WaitFor(() => Exists("m_rimgLip"), "开始抹");
        Assert.That(((RectTransform)Find("m_rimgLip").transform).anchorMax.x * 887, Is.LessThan(585), "还没抹完");
        var last = new List<(float Edge, Color32 Left, Color32 Right)>();
        yield return Wipe(1, last);
        Assert.That((Apart(last[^1].Left, berry[^1].Left), Apart(last[^1].Right, berry[^1].Right)), Is.EqualTo((0, 0)), "停在新选的颜色上");
        yield return PressStar("m_btnStarAction");
        yield return PressStar("m_btnPump");
        yield return WaitFor(() => Exists("m_btnShutter"), "取景");
        Assert.That(Shown("m_textSceneCaption"), Does.EndWith(G.R(TbMergeScheduleConfig.DataList.Single(item => item.Day == 4).NameTextIds[1])));
        var preview = SignedImage("m_rimgSelfie");
        yield return PressStar("m_btnShutter");
        Assert.That(session.State.Photos.Last().Choice, Is.EqualTo(session.Rules.Schedules[4].Choices[1]), "照片记下新选的色号");
        yield return WaitForSettlement();
        Assert.That(SignedImage(), Is.EqualTo(preview), "成片就是取景时的样子");
    }

    /// <summary>
    /// 顺着演出走进试色、试香、取景时，画面显出来以前点了没反应，到时刻才能点（策划版从镜头开始算 0.35、0.34、0.26 秒）；
    /// 从点下去到下一个镜头能点以前不停地点，只推进一步；重新试色和中途重进，第一帧就能点。约 12 秒，受演出的真实时间限制。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleCampaignIgnoresEarlyTaps() => Run(EarlyTapSteps());

    private static IEnumerator EarlyTapSteps()
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, 4, ForwardStop.AllOrders), EarlyTaps);
    }

    private static void Tap(string name) => Find(name).GetComponent<Button>().onClick.Invoke();

    /// <summary>换到有 <paramref name="shown"/> 的镜头以后每帧都点 <paramref name="tap"/>，直到 <paramref name="done"/>；第一次有反应的时刻要对。</summary>
    private static IEnumerator TapUntil(string shown, string tap, float expected, Func<bool> done, string what)
    {
        yield return WaitFor(() => Exists(shown), what);
        float start = Time.unscaledTime;
        Tap(tap);
        Assert.That(done(), Is.False, $"{what}刚出现，点了没反应");
        yield return WaitFor(() =>
        {
            if (!done()) Tap(tap);
            return done();
        }, $"{what}能点了", 2);
        Assert.That(Time.unscaledTime - start, Is.EqualTo(expected).Within(.1f + Time.unscaledDeltaTime), $"{what}能点的时刻");
    }

    /// <summary>
    /// 第 1～3 天同样到时刻才能点：选色 0.49、取景 0.31，碰杯 0.44，签名 0.65、取景 0.41 秒；水晶星、杯子和口袋也一样。
    /// 换色重演、重签和中途重进，第一帧就能点。约 25 秒，受演出的真实时间限制。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleFirstDaysIgnoreEarlyTaps() => Run(FirstDaysEarlyTapSteps());

    private static IEnumerator FirstDaysEarlyTapSteps()
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), ConcertEarlyTaps);
        yield return OnStarBoard(null, session => FastForwardTo(session, 2, ForwardStop.AllOrders), _ => ToastEarlyTaps(false));
        yield return OnStarBoard(null, session => FastForwardTo(session, 2, ForwardStop.AllOrders), _ => ToastEarlyTaps(true));
        yield return OnStarBoard(null, session => FastForwardTo(session, 3, ForwardStop.AllOrders), SigningEarlyTaps);
    }

    private static IEnumerator SkipIntoShow()
    {
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
    }

    private static IEnumerator ConcertEarlyTaps(IMergeBoardSession session)
    {
        int photos = session.State.Photos.Count;
        float Size(int i) => Find(STAR_OPTION_NAME + i).GetComponent<Text>().fontSize;
        yield return SkipIntoShow();
        yield return WaitFor(() => Exists("m_btnCrystal"), "选色");
        Tap("m_btnCrystal");
        Assert.That(Exists("m_btnCrystal"), Is.True, "刚进选色，水晶星没反应");
        yield return TapUntil(STAR_OPTION + 2, STAR_OPTION + 2, .49f, () => Size(2) > Size(0), "选色");
        Tap("m_btnCrystal");
        yield return PressStar("m_btnStarSkip");
        yield return TapUntil("m_btnShutter", "m_btnStarAlt", .31f, () => !Exists("m_btnShutter"), "取景");
        Tap(STAR_OPTION + 1);
        Assert.That(Size(1), Is.GreaterThan(Size(0)), "换色重演后立即能选色");
        Tap("m_btnStarAction");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnShutter"), "再次取景");
        Tap("m_btnShutter");
        Assert.That(session.State.Photos.Count, Is.EqualTo(photos), "刚进取景，快门没反应");
        yield return ReenterSchedule("取景时");
        yield return WaitFor(() => Exists("m_btnShutter"), "重进回到取景");
        Tap("m_btnShutter");
        Assert.That(session.State.Photos.Count, Is.EqualTo(photos + 1), "重进后快门立即能按");
    }

    private static IEnumerator ToastEarlyTaps(bool reenter)
    {
        yield return SkipIntoShow();
        if (!reenter)
        {
            yield return WaitFor(() => Exists("m_btnGlasses"), "碰杯");
            Tap("m_btnStarAction");
            Assert.That(Exists("m_btnGlasses"), Is.True, "刚进碰杯，按钮没反应");
            yield return TapUntil("m_btnGlasses", "m_btnGlasses", .44f, () => !Exists("m_btnGlasses"), "碰杯");
            yield break;
        }
        yield return WaitFor(() => Exists("m_btnGlasses"), "碰杯");
        yield return ReenterSchedule("碰杯时");
        yield return WaitFor(() => Exists("m_btnGlasses"), "重进回到碰杯");
        Tap("m_btnGlasses");
        Assert.That(Exists("m_btnGlasses"), Is.False, "重进后立即能碰杯");
    }

    private static IEnumerator SigningEarlyTaps(IMergeBoardSession session)
    {
        int photos = session.State.Photos.Count;
        // 写着的时候和写好以后都有重签。
        IEnumerator Write(bool works, string what)
        {
            var pen = ScreenPointer.Press(InkScreenPoint(200, 1460), null, 31);
            pen.MoveTo(InkScreenPoint(310, 1540));
            pen.Release();
            yield return null;
            Assert.That(Exists("m_btnStarAlt"), Is.EqualTo(works), what);
        }

        yield return SkipIntoShow();
        yield return WaitFor(() => Exists("m_rectSigning"), "签名页");
        float start = Time.unscaledTime;
        yield return null;
        yield return Write(false, "刚进签名页，写不上");
        Tap("m_btnStarAction");
        Assert.That(Exists("m_btnStarAction"), Is.True, "刚进签名页，一键签名没反应");
        yield return WaitFor(() =>
        {
            if (Exists("m_btnStarAction")) Tap("m_btnStarAction");
            return !Exists("m_btnStarAction");
        }, "一键签名能点了", 2);
        Assert.That(Time.unscaledTime - start, Is.EqualTo(.65f).Within(.1f + Time.unscaledDeltaTime), "签名页能点的时刻");
        yield return WaitFor(() => Exists("m_btnStarAlt"), "一键签名写完");
        Tap("m_btnStarAlt");
        yield return null;
        yield return Write(true, "重签后立即能写");
        yield return ReenterSchedule("签好以后");
        yield return WaitFor(() => Exists("m_btnStarAlt"), "重进回到签好的样子");
        Tap("m_btnStarAlt");
        yield return null;
        yield return Write(true, "重进后立即能重签、能写");
        Tap("m_btnStarAction");
        yield return TapUntil("m_btnShutter", "m_btnShutter", .41f, () => session.State.Photos.Count > photos, "取景");
        Assert.That(session.State.Photos.Count, Is.EqualTo(photos + 1), "只拍一张");
    }

    private static IEnumerator EarlyTaps(IMergeBoardSession session)
    {
        // 点下 tap 以后每帧接着点主按钮，直到 shown 的镜头出现后 seconds 秒，离能点还差一帧以上才点。
        IEnumerator Hammer(string tap, string shown, float seconds)
        {
            yield return PressStar(tap);
            var action = Find("m_btnStarAction").GetComponent<Button>();
            float start = -1;
            while (start < 0 || Time.unscaledTime + 2 * Time.unscaledDeltaTime - start < seconds)
            {
                action.onClick.Invoke();
                yield return null;
                if (start < 0 && Exists(shown)) start = Time.unscaledTime;
            }
        }

        int photos = session.State.Photos.Count;
        float Size(int i) => Find(STAR_OPTION_NAME + i).GetComponent<Text>().fontSize;
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        yield return TapUntil(STAR_OPTION + 2, STAR_OPTION + 2, .35f, () => Size(2) > Size(0), "试色");

        yield return Hammer("m_btnStarAction", "m_btnPump", .34f);
        Assert.That(Exists("m_btnPump"), Is.True, "停在试香，没有喷");
        Tap("m_btnPump");
        Assert.That((Exists("m_btnPump"), Exists("m_btnStarAlt")), Is.EqualTo((true, false)), "还没到时刻，喷头没反应，也没有重新试色");
        yield return WaitFor(() => Exists("m_btnStarAlt"), "重新试色和能点的时刻一起出现", 1);

        yield return Hammer("m_btnStarAction", "m_btnShutter", .26f);
        Assert.That((Exists("m_btnShutter"), session.State.Photos.Count), Is.EqualTo((true, photos)), "停在取景，没有拍照");
        Tap("m_btnShutter");
        Assert.That(session.State.Photos.Count, Is.EqualTo(photos), "还没到时刻，快门没反应");

        // 重新试色不用等，再走一遍量试香和取景能点的时刻。
        yield return PressStar("m_btnStarAlt");
        Assert.That(Exists(STAR_OPTION + 1), Is.True, "回到试色");
        Tap(STAR_OPTION + 1);
        Assert.That(Size(1), Is.GreaterThan(Size(0)), "重新试色后立即能选色");
        Tap("m_btnStarAction");
        yield return TapUntil("m_btnPump", "m_btnPump", .34f, () => !Exists("m_btnPump"), "试香");
        yield return WaitFor(() => Exists("m_btnShutter"), "取景");
        yield return ReenterSchedule("取景时");
        yield return WaitFor(() => Exists("m_btnShutter"), "重进回到取景");
        Tap("m_btnStarAlt");
        Assert.That(Exists(STAR_OPTION + 1), Is.True, "重进后立即能点");
        Tap("m_btnStarAction");
        yield return PressStar("m_btnPump");
        yield return TapUntil("m_btnShutter", "m_btnShutter", .26f, () => session.State.Photos.Count > photos, "取景");
        Assert.That(session.State.Photos.Count, Is.EqualTo(photos + 1), "只拍一张");
    }

    /// <summary>
    /// 第 4 天的声音：转场开头 pop，0.61 秒片名声，4.29 秒翻页；三种唇色三种声音，就用这一色 makeup；喷洒开头 spritz、0.68 秒 mist，
    /// 取景 pop；重新试色 retry；按下快门后 0.53 秒闪光声、1.89 秒领奖声。跳过对白时不翻页。配乐从转场放到结算不断。约 25 秒，受演出的真实时间限制。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleCampaignSounds() => Run(CampaignSoundRuns());

    private static IEnumerator CampaignSoundRuns()
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, 4, ForwardStop.AllOrders), CampaignSounds);
        yield return OnStarBoard(null, session => FastForwardTo(session, 4, ForwardStop.AllOrders), _ => SkippedTalkIsQuiet());
    }

    private static IEnumerator CampaignSounds(IMergeBoardSession session)
    {
        const int bloom = 1100240, chime = 1100221, flip = 1100281, makeup = 1100375, spritz = 1100242, mist = 1100376,
            pop = 1100280, shutter = 1100282, glitter = 1100283, reward = 1100284, retry = 1100285;
        var tunes = TbMergeScheduleConfig.DataList.Single(item => item.Day == 4).Tunes;
        var log = new SoundLog(new[] { bloom, chime, flip, makeup, spritz, mist, pop, shutter, glitter, reward, retry }.Concat(tunes));
        float start = 0;
        void Heard(int id, float expected) =>
            Assert.That(log.Starts.Last(item => item.Clip == log.Names[id]).At - start, Is.EqualTo(expected).Within(.1f + log.Frame), log.Names[id]);
        IEnumerator Press(string button)
        {
            log.Frame = 0;
            yield return log.Heard(PressStar(button));
            start = Time.unscaledTime - Time.unscaledDeltaTime;
        }

        yield return WaitForIdle();
        yield return log.Heard(PressStar("m_btnStarEntry"));
        yield return log.Until(() => log.On(pop), "转场 pop");
        start = log.Starts.Last(item => item.Clip == log.Names[pop]).At;
        log.Frame = 0;
        yield return log.Until(() => Exists(STAR_OPTION + 0) && FadeColor().a == 0, "试色");
        Heard(chime, .61f);
        Heard(flip, 4.29f);
        Assert.That((log.Count(chime), log.Count(flip)), Is.EqualTo((1, 1)), "各响一次");

        Assert.That(tunes.Select(id => log.Names[id]).Distinct().Count(), Is.EqualTo(3), "三种唇色三种声音");
        foreach (int i in new[] { 1, 2, 0 })
        {
            yield return Press(STAR_OPTION + i);
            yield return log.Until(() => log.On(tunes[i]), $"第 {i} 种唇色声");
            Heard(tunes[i], 0);
        }
        yield return Press("m_btnStarAction");
        yield return log.Until(() => Exists("m_btnPump") && FadeColor().a == 0, "试香");
        Heard(makeup, 0);
        yield return Press("m_btnPump");
        yield return log.Until(() => Exists("m_btnShutter") && FadeColor().a == 0, "取景");
        Heard(spritz, 0);
        Heard(mist, .68f);
        Heard(pop, 1.54f);

        yield return Press("m_btnStarAlt");
        yield return log.Until(() => log.On(retry), "重新试色的 retry");
        Heard(retry, 0);
        Assert.That(log.Count(flip), Is.EqualTo(1), "重新试色不翻页");
        yield return log.Heard(PressStar("m_btnStarAction"));
        yield return log.Heard(PressStar("m_btnPump"));
        yield return log.Until(() => Exists("m_btnShutter") && FadeColor().a == 0, "再次取景");
        yield return Press("m_btnShutter");
        yield return log.Heard(WaitForSettlement());
        yield return log.Until(() => log.On(reward), "领奖声");
        foreach (var (id, expected) in new[] { (shutter, 0f), (glitter, .53f), (reward, 1.89f) })
            Heard(id, expected);
        Assert.That((log.On(bloom), log.Count(bloom)), Is.EqualTo((true, 1)), "配乐一直没断");
        Assert.That(session.State.Photos.Count, Is.EqualTo(4), "只拍一张");
    }

    private static IEnumerator SkippedTalkIsQuiet()
    {
        const int flip = 1100281;
        var log = new SoundLog(new[] { flip });
        yield return WaitForIdle();
        yield return log.Heard(PressStar("m_btnStarEntry"));
        yield return log.Heard(PressStar("m_btnStarSkip"));
        yield return log.Until(() => Exists(STAR_OPTION + 0) && FadeColor().a == 0, "跳过到试色");
        yield return log.Heard(WaitRealSeconds(.3f));
        Assert.That(log.Count(flip), Is.Zero, "跳过对白时不翻页");
    }
}
