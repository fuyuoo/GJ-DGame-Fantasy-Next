using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>第 3 天的对白、签名、合影和声音（spec #625，票 #631）。时刻、位置和颜色取自策划版第 3 天的演出脚本，对白从那边的 8.71 秒开始。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 签名示范的线和钢笔的颜色：口袋上是浅金，第 5 天的卡片上是深金。
    private const int DEMO_INK = 0xfff8c2, PEN_GOLD = 0xffd28c;

    /// <summary>
    /// 从对白走到按下快门：三句对白各有自己的气泡，先后淡入上移，结束前淡出，昨天的照片跟着淡出；进签名页时镜头缩回，两个口袋轮流示范；
    /// 一键签名描笔时有钢笔、没有按钮；一起合影时镜头推近；取景是虚化背景，没有重签。取图时三档屏幕各拍一组。
    /// 约 25 秒，受演出的真实时间限制。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleSigningFollowsThePlanner() => Run(SigningLookSteps());

    private static IEnumerator SigningLookSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-sign", target =>
        {
            bool full = target.width == 1080 && target.height == 2400;
            return full || Shooting ? OnStarBoard(null, session => FastForwardTo(session, 3, ForwardStop.AllOrders), _ => SigningLook(target, full)) : null;
        }, () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator SigningLook(RenderTexture target, bool full)
    {
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 3);
        using var film = new ConcertFilm(target);
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_goCrossing"), "转场");
        yield return WaitFor(() => !Exists("m_goCrossing"), "对白");
        float start = Time.unscaledTime;
        if (full)
        {
            Assert.That(Alpha("m_textSceneTitle"), Is.LessThan(.05f), "画面刚显影时还没有对白");
            // 淡入先快后慢，到一半是 0.206 处。
            if (!Shooting)
                yield return HalfShown(() => Alpha("m_textSceneTitle"), start, .221f, "第一句淡入");
        }
        yield return film.Shoot("fan", start, .15f, .25f, .35f, .6f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneTitle") == 1, "第一句停好");
            AssertDesignPoint("m_textSceneTitle", new Vector2(640, 204), "第一句对白");
            Assert.That(Hex(Find("m_textSceneTitle").GetComponent<Text>().color), Is.EqualTo(0x673351), "对白是深紫红字");
            Assert.That((Alpha("m_textSceneCaption"), Alpha("m_textSceneLine")), Is.EqualTo((0f, 0f)), "后两句还没出来");
            Assert.That(Find("m_imgPrint").GetComponent<CanvasGroup>().alpha, Is.EqualTo(1), "昨天的照片");
        }
        yield return film.Shoot("fan", start, 1);
        if (full)
        {
            yield return HalfShown(() => Alpha("m_textSceneCaption"), start, 1.587f, "第二句淡入");
            yield return HalfShown(() => 1 - Alpha("m_textSceneTitle"), start, 1.635f, "第一句淡出");
        }
        yield return film.Shoot("fan", start, 1.65f, 1.9f, 2.4f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneCaption") == 1 && Find("m_imgPrint").GetComponent<CanvasGroup>().alpha == 0, "第二句停好，昨天的照片淡出", 1);
            AssertDesignPoint("m_textSceneCaption", new Vector2(650, 204), "第二句对白");
            yield return HalfShown(() => Alpha("m_textSceneLine"), start, 2.837f, "第三句淡入");
        }
        yield return film.Shoot("fan", start, 2.9f, 3.3f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneLine") == 1, "第三句停好");
            AssertDesignPoint("m_textSceneLine", new Vector2(381, 415), "第三句对白");
            yield return film.Shoot("fan", start, 4);
            yield return HalfShown(() => 1 - Alpha("m_textSceneLine"), start, 4.06f, "第三句淡出");
        }
        else
            yield return film.Shoot("fan", start, 4);
        yield return film.Shoot("fan", start, 4.2f);

        yield return WaitFor(() => Exists("m_rectSigning"), "签名页");
        start = Time.unscaledTime;
        float Zoom() => Find("m_imgScene").transform.localScale.x;
        if (full)
            Assert.That(Zoom(), Is.EqualTo(1.11f).Within(.02f), "进签名页时镜头推近着");
        yield return film.Shoot("sign", start, .1f, .3f, .66f);
        if (full)
        {
            yield return WaitFor(() => Zoom() == 1, "镜头缩回");
            Assert.That(Time.unscaledTime - start, Is.EqualTo(.67f).Within(.1f + Time.unscaledDeltaTime), "镜头缩回的时刻");
            Assert.That((Shown("m_textSceneTitle"), Shown("m_textSceneCaption")), Is.EqualTo((G.R(row.TitleTextId), G.R(51000668))));
            AssertDesignPoint("m_textSceneCaption", new Vector2(540, 327), "说明框里的字");
            AssertDesignPoint("m_btnStarAction", new Vector2(540, 2078), "一键签名");
            Assert.That(Hues("m_goAudience"), Is.SupersetOf(new[] { 0xfff9ea, 0xffefe4 }), "说明的奶白圆角框");
            yield return WaitFor(() => DemoSide() == 0, "左边口袋示范", 1);
        }
        yield return film.Shoot("sign", start, 1.5f, 2.4f);
        if (full)
        {
            yield return WaitFor(() => DemoSide() == 1, "换到右边口袋示范", 3);
            Assert.That(Time.unscaledTime - start, Is.EqualTo(.65f + 2.6f).Within(.2f + Time.unscaledDeltaTime), "每 2.6 秒换一个口袋");
            Assert.That(PadHues(), Does.Contain(PEN_GOLD), "示范的钢笔是浅金色");
        }
        yield return film.Shoot("sign", start, 3.9f, 4.6f);

        // 手写到一半：示范停掉，说明换成描笔的那句，笔尖有光。
        var points = new Vector2[] { new(135, 1543), new(196, 1390), new(231, 1537), new(334, 1394), new(291, 1530), new(315, 1551), new(372, 1498) };
        var pen = ScreenPointer.Press(InkScreenPoint(points[0].x, points[0].y), Find("m_rectSigning"), 31);
        foreach (var point in points.Skip(1))
            pen.MoveTo(InkScreenPoint(point.x, point.y));
        yield return null;
        yield return null;
        if (full)
        {
            Assert.That(PadHues(), Has.No.Member(DEMO_INK).And.No.Member(PEN_GOLD), "落笔后示范立即停");
            Assert.That(Shown("m_textSceneCaption"), Is.EqualTo(G.R(51000680)), "写的时候的说明");
            Assert.That(Hues("m_goAudience"), Does.Contain(0xffdf72), "笔尖的光");
        }
        yield return film.Shoot("hand", Time.unscaledTime, 0);
        pen.Release();
        yield return null;
        yield return null;
        yield return film.Shoot("handup", Time.unscaledTime, 0);
        if (full)
            Assert.That((Shown("m_textSceneTitle"), Shown("m_textSceneCaption")), Is.EqualTo((G.R(51000672), G.R(51000673))), "写好以后的标题和说明");
        yield return PressStar("m_btnStarAlt");
        if (full)
            Assert.That(DemoSide(), Is.Not.EqualTo(1), "重签后示范从左边口袋重新开始");

        yield return PressStar("m_btnStarAction");
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return film.Shoot("auto", start, .3f, .8f);
        if (full)
        {
            Assert.That(Exists("m_btnStarAction") || Exists("m_btnStarAlt"), Is.False, "描笔时没有按钮");
            yield return WaitFor(() => PadHues().Contains(PEN_GOLD), "描笔时有钢笔", 1);
        }
        yield return film.Shoot("auto", start, 1.4f, 1.8f, 2.05f);
        yield return WaitFor(() => Exists("m_btnStarAlt"), "一键签名写完");
        if (full)
        {
            yield return null;
            Assert.That(PadHues(), Has.No.Member(PEN_GOLD), "描完收起钢笔");
            AssertDesignPoint("m_btnStarAction", new Vector2(540, 2030), "一起合影");
            AssertDesignPoint("m_btnStarAlt", new Vector2(540, 2206), "重签");
            Assert.That(Hues("m_goAudience"), Is.SupersetOf(new[] { 0x502535, 0xfff6cd, 0xfffbe6 }), "重签的底框和口袋附近的闪星");
        }
        yield return film.Shoot("auto", start, 2.6f);

        yield return PressStar("m_btnStarAction");
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return film.Shoot("pose", start, .1f, .2f);
        if (full && !Shooting)
        {
            yield return HalfShown(() => 1 - Find("m_btnStarAction").GetComponent<CanvasGroup>().alpha, start, .17f, "按钮淡出一半");
            Assert.That(Zoom(), Is.GreaterThan(1.01f), "镜头推近");
            Assert.That(Find("m_rectSigning").transform.localScale.x, Is.EqualTo(Zoom()).Within(1e-3f), "笔迹跟着口袋一起放大");
        }
        yield return film.Shoot("pose", start, .3f, .4f);

        yield return WaitFor(() => Exists("m_btnShutter"), "合影取景");
        start = Time.unscaledTime;
        yield return film.Shoot("selfie", start, .1f, .3f, .5f, .8f, 1.4f);
        if (full)
        {
            Assert.That(Find("m_imgScene").GetComponent<Image>().sprite.name, Is.EqualTo(row.BlurBackdrop), "取景垫的是事先虚化的图");
            Assert.That(Exists("m_btnStarAlt"), Is.False, "取景没有重签");
            AssertDesignPoint("m_btnShutter", new Vector2(540, 1866), "快门");
            AssertDesignPoint("m_btnStarAction", new Vector2(540, 2105), "拍张合影");
            AssertDesignPoint("m_textSceneCaption", new Vector2(540, 1654), "台词");
            yield return WaitFor(() => Mathf.Approximately(Find("m_rimgSelfie").transform.localScale.x, .98f), "合影缩到位", 1);
        }
        yield return PressStar("m_btnShutter");
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return film.Shoot("snap", start, .1f, .2f);
        film.Save();
    }

    private static int[] PadHues() => Hues("m_rectSigning").ToArray();

    /// <summary>正在示范的口袋：0 左、1 右，这一刻没有示范线为 -1。</summary>
    private static int DemoSide()
    {
        var mesh = Exists("m_rectSigning") ? Find("m_rectSigning").GetComponent<CanvasRenderer>().GetMesh() : null;
        if (mesh == null)
            return -1;
        var vertices = mesh.vertices;
        var line = mesh.colors32.Select((color, i) => (color, i)).Where(item => item.color.a > 0 && Hex(item.color) == DEMO_INK).ToArray();
        return line.Length == 0 ? -1 : line.Average(item => vertices[item.i].x) < 0 ? 0 : 1;
    }

    /// <summary>进签名页时镜头还在缩回就落笔：笔迹就在手指按下和划过的地方。写完重签清空。</summary>
    private static IEnumerator InkFollowsTheCamera()
    {
        Assert.That(Find("m_rectSigning").transform.localScale.x, Is.GreaterThan(1.02f), "镜头还在缩回");
        var pen = ScreenPointer.Press(InkScreenPoint(200, 1460), Find("m_rectSigning"));
        yield return null;
        var end = new Vector2(310, 1540);
        pen.MoveTo(InkScreenPoint(end.x, end.y));
        yield return null;
        var vertices = Find("m_rectSigning").GetComponent<CanvasRenderer>().GetMesh().vertices;
        Assert.That(vertices.Min(v => Vector2.Distance(new Vector2(540 + v.x, 1200 - v.y), end)), Is.LessThan(4), "笔迹跟着笔尖");
        Assert.That(Exists("m_btnStarAlt"), Is.True, "写的时候就有重签");
        pen.Release();
        yield return PressStar("m_btnStarAlt");
        yield return null;
        Assert.That(Exists("m_btnStarAlt"), Is.False, "重签清空笔迹");
    }

    /// <summary>
    /// 第 3 天的声音：转场开头 pop，0.55 秒对白的提示音，4.87 秒翻页；手写两种笔触声轮换，重签 retry；一键签名开头和 1.29 秒各一声笔触，
    /// 2.04 秒描完；一起合影 pop，按下快门后 0.41 秒闪光声、1.76 秒领奖声。配乐从转场放到结算不断。约 25 秒，受演出的真实时间限制。
    /// </summary>
    private static IEnumerator SigningSounds(IMergeBoardSession session)
    {
        const int garden = 1100230, chime = 1100221, flip = 1100281, clothA = 1100231, clothB = 1100371, gold = 1100372,
            pop = 1100280, shutter = 1100282, glitter = 1100283, reward = 1100284, retry = 1100285;
        var log = new SoundLog(new[] { garden, chime, flip, clothA, clothB, gold, pop, shutter, glitter, reward, retry });
        float At(int id) => log.Starts.Last(item => item.Clip == log.Names[id]).At;
        void Heard(int id, float from, float expected) =>
            Assert.That(At(id) - from, Is.EqualTo(expected).Within(.1f + log.Frame), log.Names[id]);

        yield return WaitForIdle();
        yield return log.Heard(PressStar("m_btnStarEntry"));
        yield return log.Until(() => log.On(pop), "转场 pop");
        float start = At(pop);
        log.Frame = 0;
        yield return log.Until(() => Exists("m_rectSigning") && FadeColor().a == 0, "签名页");
        Heard(chime, start, .55f);
        Heard(flip, start, 4.87f);
        Assert.That((log.Count(chime), log.Count(flip)), Is.EqualTo((1, 1)), "各响一次");

        yield return log.Heard(DrawSigningMark(0));
        Assert.That((log.Count(clothA), log.Count(clothB)), Is.EqualTo((1, 0)), "第一笔");
        yield return log.Heard(DrawSigningMark(1));
        Assert.That((log.Count(clothA), log.Count(clothB)), Is.EqualTo((1, 1)), "第二笔换一种笔触声");
        yield return log.Heard(PressStar("m_btnStarAlt"));
        yield return log.Until(() => log.On(retry), "重签的 retry");
        yield return log.Until(() => !log.On(clothA) && !log.On(clothB), "笔触声播完");

        log.Frame = 0;
        yield return log.Heard(PressStar("m_btnStarAction"));
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return log.Until(() => Exists("m_btnStarAlt"), "一键签名写完");
        yield return log.Heard(Frames(2));
        Heard(clothA, start, .06f);
        Heard(clothB, start, 1.29f);
        Heard(gold, start, 2.04f);
        Assert.That((log.Count(clothA), log.Count(clothB), log.Count(gold)), Is.EqualTo((2, 2, 1)), "一键签名每声只响一次");
        Assert.That(log.Count(flip), Is.EqualTo(1), "签名页里不再翻页");

        log.Frame = 0;
        yield return log.Heard(PressStar("m_btnStarAction"));
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return log.Until(() => Exists("m_btnShutter") && FadeColor().a == 0, "合影取景");
        Heard(pop, start, .01f);
        log.Frame = 0;
        yield return log.Heard(PressStar("m_btnShutter"));
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return log.Heard(WaitForSettlement());
        yield return log.Until(() => log.On(reward), "领奖声");
        foreach (var (id, expected) in new[] { (shutter, .04f), (glitter, .41f), (reward, 1.76f) })
            Heard(id, start, expected);
        Assert.That((log.On(garden), log.Count(garden)), Is.EqualTo((true, 1)), "配乐一直没断");
        Assert.That(session.State.Photos.Count, Is.EqualTo(3), "只拍一张");
    }
}
