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

/// <summary>第 1～4 天共用的转场、镜头淡入淡出、漂浮物和按钮呼吸（spec #625，票 #627）。时刻、颜色和数量取自策划版各天的演出脚本。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 前四天从棋盘进演出：棋盘下滑、顶栏上移、背景铺满，没有准备文字和道具图标，转场中点不到棋盘；第 2～4 天配乐从转场开始。
    /// 转场中切后台或关窗，棋盘和顶栏还在原位，能再进；中途重进和直接进结算没有转场。取图时三档屏幕各拍一组。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleEntersFromTheBoard() => Run(CrossingSteps());

    private static IEnumerator CrossingSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-cross", CrossingScreen, () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator CrossingScreen(RenderTexture target)
    {
        bool full = target.width == 1080 && target.height == 2400;
        for (int day = 1; day <= 4; day++)
        {
            int today = day;
            if (full)
                yield return OnStarBoard(null, session => FastForwardTo(session, today, ForwardStop.AllOrders), session => CrossingDay(session, today));
            if (Shooting)
                yield return OnStarBoard(null, session => FastForwardTo(session, today, ForwardStop.AllOrders), _ => ShootCrossing(target, today));
        }
        for (int day = 5; full && day <= 6; day++)
        {
            int today = day;
            yield return OnStarBoard(null, session => FastForwardTo(session, today, ForwardStop.AllOrders), _ => OpensWithoutCrossing(today));
        }
    }

    // 第 5、6 天的开头照旧：直接从暖白里露出第一个镜头。
    private static IEnumerator OpensWithoutCrossing(int day)
    {
        yield return PressStar("m_btnStarEntry");
        float peak = 0;
        void Check()
        {
            if (!Exists(nameof(StarScheduleUI)))
                return;
            Assert.That(Exists("m_goCrossing"), Is.False, $"第 {day} 天没有转场");
            var color = FadeColor();
            peak = Mathf.Max(peak, color.a);
            if (color.a > 0)
                Assert.That(Hex(color), Is.EqualTo(0xfff5df), $"第 {day} 天开场的暖白");
        }
        yield return EachFrame(WaitFor(() => Exists("m_btnStarSkip") && peak > 0 && FadeColor().a == 0, $"第 {day} 天开场"), Check);
    }

    private static IEnumerator ShootCrossing(RenderTexture target, int day)
    {
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_goCrossing"), "转场");
        // 日程窗口按真实时间走，读回并存一张图要约 0.1 秒：先在显存里留底，演完再存。
        var frames = new List<RenderTexture>();
        float start = Time.unscaledTime;
        try
        {
            for (int i = 0; i < 9; i++)
            {
                while (Time.unscaledTime - start < i * .1f)
                    yield return null;
                yield return new WaitForEndOfFrame();
                var copy = RenderTexture.GetTemporary(target.width, target.height, 0);
                Graphics.Blit(target, copy);
                copy.name = $"{target.name}-day{day}-{Time.unscaledTime - start:0.00}";
                frames.Add(copy);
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

    private static IEnumerator CrossingDay(IMergeBoardSession session, int day)
    {
        yield return WaitForIdle();
        var still = BoardPlaces();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_goCrossing"), $"第 {day} 天转场开始");
        AssertCrossingBlocksTheBoard(day);
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "转场中切后台关窗");
        Assert.That(BoardPlaces(), Is.EqualTo(still), $"第 {day} 天转场中切后台，棋盘和顶栏在原位");
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_goCrossing"), "再次转场");
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        yield return null;
        Assert.That(BoardPlaces(), Is.EqualTo(still), $"第 {day} 天转场中关窗，棋盘和顶栏在原位");

        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_goCrossing"), "第三次转场");
        int music = TbMergeShotConfig.DataList.Where(shot => shot.ScheduleId == session.Rules.Schedules[day].Id).OrderBy(shot => shot.Id).First().Music;
        bool heard = false;
        var samples = new List<(float Time, float Board, float Bar, float Scene, float Still)>();
        while (Exists("m_goCrossing"))
        {
            var scene = (RectTransform)Find("m_imgCrossScene").transform;
            samples.Add((Time.unscaledTime, Find("m_rimgCrossBoard").transform.localPosition.y, Find("m_rimgCrossBar").transform.localPosition.y,
                scene.rect.width, Find("m_rimgCrossStill").GetComponent<RawImage>().color.a));
            Assert.That(Exists("m_btnStarSkip"), Is.False, $"第 {day} 天转场里没有跳过");
            if (day > 1)
            {
                Assert.That(Shown("m_textSceneTitle") + Shown("m_textSceneCaption"), Is.Empty, $"第 {day} 天转场没有准备文字");
                Assert.That(Exists("m_imgLook0"), Is.False, $"第 {day} 天转场没有道具图标");
            }
            heard |= PlayingClip(music);
            yield return null;
        }
        yield return FirstShotFadesIn(day, samples[0].Time);
        var (first, last) = (samples[0], samples[^1]);
        float frame = samples.Zip(samples.Skip(1), (a, b) => b.Time - a.Time).Max();
        Assert.That(last.Time - first.Time, Is.EqualTo(.7f).Within(.1f + frame), $"第 {day} 天转场时长");
        Assert.That(first.Still, Is.GreaterThan(.9f), "开始时画面还是棋盘");
        Assert.That(last.Still, Is.Zero, "棋盘截图已经淡出");
        Assert.That(samples.Zip(samples.Skip(1), (a, b) => b.Board <= a.Board && b.Bar >= a.Bar && b.Scene >= a.Scene).All(ok => ok), Is.True,
            $"第 {day} 天棋盘一路下滑、顶栏一路上移、背景一路放大");
        Assert.That(first.Board - last.Board, Is.GreaterThan(1500), "棋盘滑出屏幕");
        Assert.That(last.Bar - first.Bar, Is.GreaterThan(140), "顶栏移出屏幕");
        Assert.That(last.Scene, Is.GreaterThan(first.Scene * 2), "背景放大铺满");
        Assert.That(heard, Is.EqualTo(day > 1), $"第 {day} 天配乐{(day > 1 ? "从转场开始" : "等转场演完")}");
        yield return WaitFor(() => PlayingClip(music) && Exists("m_btnStarSkip"), $"第 {day} 天进第一个镜头");

        yield return PressStar("m_btnStarSkip");
        yield return ReenterSchedule("演出中途");
        yield return NoCrossing(() => Exists("m_btnTone0") || Exists("m_btnGlasses") || Exists("m_btnStarAction"), $"第 {day} 天中途重进");
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        yield return null;
        TakePhoto(session);
        yield return SkipForwardedPresentation();
        yield return NoCrossing(() => Exists("m_rimgPhotograph"), $"第 {day} 天直接进结算");
    }

    // 各天第一个镜头里，画面和标题各露出一半的时刻，从转场开始算起：策划版各天脚本的 boardScene 和第一个镜头。
    private static readonly (float Veil, float Text)[] s_firstShotHalves = { (.855f, .88f), (.87f, .80f), (.88f, .931f), (.865f, .955f) };

    private static IEnumerator FirstShotFadesIn(int day, float start)
    {
        float veil = -1, text = -1, frame = 0, dense = 0;
        while (veil < 0 || text < 0)
        {
            float now = Time.unscaledTime - start, cover = FadeColor().a;
            Assert.That(now, Is.LessThan(2), $"第 {day} 天第一个镜头淡入");
            frame = Mathf.Max(frame, Time.unscaledDeltaTime);
            dense = Mathf.Max(dense, cover);
            if (veil < 0 && cover < dense * .5f)
                veil = now;
            // 填色最后画，最后一个顶点的不透明度就是标题的淡入进度。
            var colors = TitleColors();
            if (text < 0 && colors.Length > 0 && colors[^1].a > 127)
                text = now;
            yield return null;
        }
        var expected = s_firstShotHalves[day - 1];
        Assert.That(veil, Is.EqualTo(expected.Veil).Within(.1f), $"第 {day} 天第一个镜头露出一半的时刻，最长一帧 {frame:0.000}");
        Assert.That(text, Is.EqualTo(expected.Text).Within(.1f), $"第 {day} 天标题露出一半的时刻，最长一帧 {frame:0.000}");
    }

    private static IEnumerator NoCrossing(Func<bool> ready, string at)
    {
        void Check()
        {
            if (!Exists(nameof(StarScheduleUI)))
                return;
            Assert.That(Exists("m_goCrossing"), Is.False, $"{at}不播转场");
            Assert.That(FadeColor().a, Is.Zero, $"{at}没有遮罩");
        }
        yield return EachFrame(WaitFor(ready, at), Check);
    }

    // 台面、棋盘第一格、顶栏头像的位置和缩放。
    private static Vector3[] BoardPlaces() =>
        new[] { "m_rectFloor", "MergeCell0", "m_btnDay" }.Select(name => Find(name).transform).SelectMany(node => new[] { node.position, node.lossyScale }).ToArray();

    private static void AssertCrossingBlocksTheBoard(int day)
    {
        var cell = Find("MergeCell0");
        var pointer = ScreenPointer.Press(ScreenCenter(cell));
        Assert.That(pointer.Data.rawPointerPress.transform.IsChildOf(Find(nameof(StarScheduleUI)).transform), Is.True, $"第 {day} 天转场中点不到棋盘");
        pointer.Release();
    }

    private static Color FadeColor() => Find("m_imgStarFlash").GetComponent<Image>().color;

    // 各天依次出现的遮罩：颜色和从开始变浓到完全退去的秒数（前一段的淡出加后一段的淡入）。
    private static readonly (int Color, float Seconds)[][] s_fades =
    {
        new[] { (0xfff5db, .69f), (0x180e30, .77f), (0xfff6fa, .58f), (0xfff4ff, .26f), (0xfff4ff, .26f), (0xfff4ff, .26f), (0xfff1fc, .6f), (0xffffff, .71f) },
        new[] { (0xfff5db, .74f), (0xfff8e4, .62f), (0xffffff, .68f) },
        new[] { (0xfff5db, .75f), (0xfff3e4, .69f), (0xfff4ec, .86f), (0xffffff, .71f) },
        new[] { (0xfff5db, .38f), (0xfff5dd, .35f), (0xfff1df, .68f), (0xedffff, .86f), (0xfff9ec, 1.07f), (0xffffff, .71f) }
    };
    // 各天依次看到的花瓣片数，和主按钮依次用过的宽度。
    private static readonly int[][] s_petalCounts = { new[] { 0 }, new[] { 0, 15, 17, 34 }, new[] { 0, 13, 0, 14, 36 }, new[] { 0, 12, 0, 10, 0, 32 } };
    private static readonly int[][] s_actionWidths = { new[] { 723, 661, 701 }, new[] { 706, 711 }, new[] { 657, 684, 653, 717 }, new[] { 735, 670, 745, 699 } };

    /// <summary>
    /// 从转场走到结算，逐帧核对镜头首尾遮罩的颜色、次序和时长，花瓣片数，主按钮的宽度和呼吸；另开一局点跳过，遮罩照样退干净。
    /// 按真实时间播完整段演出，第 1 天约 20 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleFadesBetweenShots([Values(1, 2, 3, 4)] int day) => Run(FadeSteps(day));

    private static IEnumerator FadeSteps(int day)
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, day, ForwardStop.AllOrders), _ => FadeTour(day));
        yield return OnStarBoard(null, session => FastForwardTo(session, day, ForwardStop.AllOrders), _ => SkipTour(day));
    }

    private static IEnumerator FadeTour(int day)
    {
        yield return WaitForIdle();
        var fades = new List<(int Color, float From, float To, float Peak)>();
        var petals = new List<int>();
        var widths = new List<int>();
        float frame = 0, swing = 0;
        bool faded = false;
        int seen = -1;
        void Sample()
        {
            if (!Exists(nameof(StarScheduleUI)))
                return;
            float now = Time.unscaledTime;
            frame = Mathf.Max(frame, Time.unscaledDeltaTime);
            var color = FadeColor();
            // 两个遮罩挨着时靠颜色分开；同色的前后两次之间一定有退干净的一帧。
            if (color.a <= 0)
                faded = false;
            else if (faded && fades[^1].Color == Hex(color))
                fades[^1] = (Hex(color), fades[^1].From, now, Mathf.Max(fades[^1].Peak, color.a));
            else
            {
                fades.Add((Hex(color), now, now, color.a));
                faded = true;
            }
            int count = PetalCount("m_goAudience") + PetalCount("m_goLightRig");
            // 换到另一层画时，前一层先停、后一层下一帧才有网格：连续两帧一样才算。
            if (count == seen && (petals.Count == 0 || petals[^1] != count))
                petals.Add(count);
            seen = count;
            if (!Exists("m_btnStarAction"))
                return;
            var button = (RectTransform)Find("m_btnStarAction").transform;
            int width = Mathf.RoundToInt(button.sizeDelta.x);
            if (widths.Count == 0 || widths[^1] != width)
                widths.Add(width);
            swing = Mathf.Max(swing, Mathf.Abs(button.localScale.x - 1));
        }
        yield return EachFrame(PlayWholeShow(day), Sample);

        Assert.That(fades.Select(fade => fade.Color.ToString("x6")), Is.EqualTo(s_fades[day - 1].Select(fade => fade.Color.ToString("x6"))),
            $"第 {day} 天镜头首尾遮罩的颜色和次序");
        for (int i = 0; i < fades.Count; i++)
            Assert.That(fades[i].To - fades[i].From, Is.EqualTo(s_fades[day - 1][i].Seconds).Within(.1f + frame),
                $"第 {day} 天第 {i + 1} 次遮罩 {fades[i].Color:x6} 的时长");
        Assert.That(petals, Is.EqualTo(s_petalCounts[day - 1]), $"第 {day} 天依次看到的花瓣片数");
        Assert.That(widths, Is.EqualTo(s_actionWidths[day - 1]), $"第 {day} 天主按钮的宽度");
        Assert.That(swing, Is.InRange(.008f, .02f), $"第 {day} 天主按钮在呼吸");
    }

    private static IEnumerator SkipTour(int day)
    {
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        yield return Clear();
        if (day > 1)
            yield break;
        yield return PressStar("m_btnStarAction");
        yield return PressStar("m_btnStarSkip");
        yield return Clear();

        static IEnumerator Clear()
        {
            yield return WaitFor(() => FadeColor().a == 0, "跳过后遮罩退干净", 1);
            for (float until = Time.realtimeSinceStartup + .3f; Time.realtimeSinceStartup < until;)
            {
                yield return null;
                Assert.That(FadeColor().a, Is.Zero, "跳过后不再出现遮罩");
            }
        }
    }

    /// <summary>不跳过，从日程入口走到可以领取。每次等淡入结束再点。</summary>
    private static IEnumerator PlayWholeShow(int day)
    {
        yield return PressStar("m_btnStarEntry");
        yield return Tap(day == 2 ? "m_btnGlasses" : "m_btnStarAction");
        if (day == 3)
        {
            yield return WaitFor(() => Exists("m_btnStarAlt"), "一键签名写完");
            yield return Tap("m_btnStarAction");
        }
        if (day == 4)
            yield return Tap("m_btnPump");
        if (day != 2)
            yield return Tap("m_btnShutter");
        yield return WaitForSettlement();

        static IEnumerator Tap(string button)
        {
            yield return WaitFor(() => Exists(button) && !Exists("m_goCrossing") && FadeColor().a == 0, button, 20);
            yield return PressStar(button);
        }
    }

    // 每片花瓣的网格里只有最下面的顶点是这个颜色。
    private static int PetalCount(string layer)
    {
        var mesh = Exists(layer) ? Find(layer).GetComponent<CanvasRenderer>().GetMesh() : null;
        return mesh == null ? 0 : mesh.colors32.Count(color => Hex(color) == 0xd5666a);
    }
}
