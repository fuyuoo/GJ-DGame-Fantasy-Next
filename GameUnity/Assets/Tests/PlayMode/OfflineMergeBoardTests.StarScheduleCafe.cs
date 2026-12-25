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

/// <summary>第 2 天的片名、对白、碰杯和声音（spec #625，票 #630）。时刻、位置和颜色取自策划版第 2 天的演出脚本，片名从那边的 4.18 秒开始。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 从片名走到碰杯：片名在对白画面淡入时还没淡完；两句对白先后淡入上移，结束前淡出；碰杯的背景是虚化图叠一层淡淡的原图；
    /// 点下后标题、取景框和按钮一起淡出，两杯相碰时闪一颗大星。取图时三档屏幕各拍一组。约 15 秒，受演出的真实时间限制。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleCafeFollowsThePlanner() => Run(CafeLookSteps());

    private static IEnumerator CafeLookSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-cafe", target =>
        {
            bool full = target.width == 1080 && target.height == 2400;
            return full || Shooting ? OnStarBoard(null, session => FastForwardTo(session, 2, ForwardStop.AllOrders), _ => CafeLook(target, full)) : null;
        }, () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator CafeLook(RenderTexture target, bool full)
    {
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 2);
        using var film = new ConcertFilm(target);
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_goCrossing"), "转场");
        yield return WaitFor(() => !Exists("m_goCrossing"), "片名");
        float start = Time.unscaledTime;
        yield return film.Shoot("cafe", start, .15f, .3f, .6f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneCaption") == 1, "片名停好");
            Assert.That((Shown("m_textSceneTitle"), Shown("m_textSceneCaption")), Is.EqualTo((G.R(row.TitleTextId), "首演后的午后")));
            Assert.That(Hex(Find("m_textSceneCaption").GetComponent<Text>().color), Is.EqualTo(0x355747), "副标题是深绿字");
            Assert.That(Hues("m_goAudience"), Is.SupersetOf(new[] { 0xfff9ea, 0xffefe4 }), "副标题的奶白圆角框和描边");
        }
        yield return film.Shoot("cafe", start, 1);

        yield return WaitFor(() => Exists("m_imgCast"), "对白");
        start = Time.unscaledTime;
        yield return film.Shoot("chat", start, .1f, .2f);
        if (full)
        {
            Assert.That(Alpha("m_textSceneCaption"), Is.GreaterThan(.05f), "对白画面淡入时片名还没淡完");
            Assert.That(Alpha("m_textSceneLine"), Is.Zero, "片名没淡完时没有对白");
            // 淡入先快后慢，到一半是 0.206 处。
            yield return HalfShown(() => Alpha("m_textSceneLine"), start, .476f, "第一句淡入");
            Assert.That(DesignY("m_textSceneLine"), Is.GreaterThan(460), "第一句从下方升上来");
            Assert.That(Alpha("m_textSceneCaption"), Is.Zero, "片名已经淡完");
        }
        yield return film.Shoot("chat", start, .6f, .9f);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneLine") == 1, "第一句停好");
            AssertDesignPoint("m_textSceneLine", new Vector2(439, 452), "第一句对白");
            yield return HalfShown(() => Alpha("m_textSceneNote"), start, 2.046f, "第二句淡入");
        }
        yield return film.Shoot("chat", start, 2.1f, 3);
        if (full)
        {
            yield return WaitFor(() => Alpha("m_textSceneNote") == 1, "第二句停好");
            AssertDesignPoint("m_textSceneNote", new Vector2(688, 662), "第二句对白");
            yield return film.Shoot("chat", start, 3.7f);
            yield return HalfShown(() => 1 - Alpha("m_textSceneLine"), start, 3.75f, "第一句淡出");
            yield return HalfShown(() => 1 - Alpha("m_textSceneNote"), start, 3.8f, "第二句淡出");
            Assert.That(DesignY("m_textSceneNote"), Is.GreaterThan(675), "淡出时原路退回");
        }
        else
            yield return film.Shoot("chat", start, 3.7f);
        yield return film.Shoot("chat", start, 3.85f);

        yield return WaitFor(() => Exists("m_btnGlasses"), "碰杯");
        start = Time.unscaledTime;
        yield return film.Shoot("toast", start, .1f, .25f, .4f, .7f, 1.5f);
        yield return WaitFor(() => Exists("m_btnStarAction") && Find("m_btnStarAction").GetComponent<CanvasGroup>().alpha == 1, "两杯举到位");
        Assert.That(Find("m_imgStarCover").GetComponent<Image>().sprite.name, Is.EqualTo(row.BlurBackdrop), "碰杯垫的是事先虚化的图");
        Assert.That(Alpha("m_imgScene"), Is.EqualTo(.21f).Within(1e-3f), "原图淡淡叠一层");
        Assert.That(Exists("m_rectActionSpark"), Is.True, "按钮两角的闪星");
        Assert.That(Hues("m_goAudience"), Does.Contain(0xfffbee), "取景框");
        // 与策划版的同一时刻点下，漂浮物才对得上。
        if (Shooting)
            yield return new WaitForSecondsRealtime(Mathf.Max(0, start + 2.25f - Time.unscaledTime));

        yield return PressStar("m_btnGlasses");
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return film.Shoot("clink", start, .1f);
        yield return HalfShown(() => 1 - Find("m_btnStarAction").GetComponent<CanvasGroup>().alpha, start, .135f, "按钮淡出一半");
        yield return film.Shoot("clink", start, .2f, .35f, .42f, .48f, .55f, .62f);
        if (!Shooting)
        {
            Assert.That(Hues("m_goAudience"), Has.No.Member(0xffffcd), "相碰前没有闪光");
            yield return WaitFor(() => Hues("m_goAudience").Contains(0xffffcd), "两杯相碰时闪一颗大星");
            Assert.That(Time.unscaledTime - start, Is.EqualTo(.4f).Within(.1f + Time.unscaledDeltaTime), "闪星的时刻");
            Assert.That(Exists("m_btnStarAction"), Is.False, "相碰时按钮已经淡出");
            Assert.That(Hues("m_goAudience"), Has.No.Member(0xfffbee), "取景框也淡出");
        }
        film.Save();
    }

    private static float DesignY(string name) =>
        1200 - Find("m_rectStarFrame").transform.InverseTransformPoint(Find(name).transform.position).y;

    private static HashSet<int> Hues(string layer)
    {
        var mesh = Find(layer).GetComponent<CanvasRenderer>().GetMesh();
        return mesh == null ? new HashSet<int>() : mesh.colors32.Where(color => color.a > 0).Select(color => Hex(color)).ToHashSet();
    }

    /// <summary>
    /// 第 2 天的声音：转场开头 pop，0.58 秒片名声；点下碰杯后 0.46 秒杯声、0.64 秒快门，再过 0.43 秒闪光声、1.66 秒领奖声。
    /// 配乐从转场放到结算不断，每声只响一次。约 15 秒，受演出的真实时间限制。
    /// </summary>
    private static IEnumerator CafeSounds(IMergeBoardSession session)
    {
        const int bistro = 1100220, chime = 1100221, clink = 1100222, pop = 1100280, shutter = 1100282, glitter = 1100283, reward = 1100284;
        var log = new SoundLog(new[] { bistro, chime, clink, pop, shutter, glitter, reward });
        yield return WaitForIdle();
        yield return log.Heard(PressStar("m_btnStarEntry"));
        yield return log.Until(() => log.On(pop), "转场 pop");
        log.Frame = 0;
        yield return log.Until(() => Exists("m_btnGlasses") && FadeColor().a == 0, "碰杯");
        float At(int id) => log.Starts.Single(item => item.Clip == log.Names[id]).At;
        Assert.That(At(chime) - At(pop), Is.EqualTo(.58f).Within(.1f + log.Frame), "片名声");
        Assert.That(log.On(bistro), Is.True, "配乐");

        log.Frame = 0;
        yield return log.Heard(PressStar("m_btnStarAction"));
        float start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return log.Heard(WaitForSettlement());
        yield return log.Until(() => log.On(reward), "领奖声");
        foreach (var (id, expected) in new[] { (clink, .46f), (shutter, .64f), (glitter, 1.07f), (reward, 2.3f) })
            Assert.That(At(id) - start, Is.EqualTo(expected).Within(.1f + log.Frame), log.Names[id]);
        Assert.That((log.On(bistro), log.Count(bistro)), Is.EqualTo((true, 1)), "配乐一直没断");
        Assert.That(session.State.Photos.Count, Is.EqualTo(2), "只拍一张");
    }
}
