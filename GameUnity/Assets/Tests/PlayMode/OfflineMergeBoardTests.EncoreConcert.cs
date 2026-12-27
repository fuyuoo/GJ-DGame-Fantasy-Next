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

public sealed partial class OfflineMergeBoardTests
{
    /// <summary>人气爆棚演唱会（第 6 天）：训练室跟三拍 → 侧台选应援棒颜色 → 点亮、副歌 → 取景 → 快门。</summary>
    [UnityTest]
    public IEnumerator StarScheduleEncoreConcertTraining() => Run(ScheduleDay(6, EncoreSteps, EncoreClaimed));

    // 整局那档：开场 3 秒内没有拍点；不点就停在第一拍；只有当前拍能点；三拍后出现前往侧台。侧台没选颜色不能点亮，
    // 三种颜色的应援棒各不相同；没选颜色、选了颜色、取景各切后台再进一次；换色重演拍下最后选的颜色。
    // 另两档跳过训练，直接选色拍照。
    private static IEnumerator EncoreSteps(ScheduleRun run)
    {
        yield return WaitFor(() => Exists("m_rimgVocal"), "训练室");
        yield return CoversScreen(run, "training", true);
        SpansScreen(run, "m_rimgVocal");
        if (run.Full)
            yield return TrainingBeats(run);
        else
        {
            if (Shooting)
            {
                yield return WaitFor(() => Exists(STAR_OPTION + 0), "第一拍");
                yield return run.Shot("beat0", "m_btnStarSkip", STAR_OPTION + 0, STAR_OPTION + 1, STAR_OPTION + 2);
            }
            yield return PressStar("m_btnStarSkip");
        }

        yield return CoversScreen(run, "side", true);
        // 人物图的下边藏在底部的深色遮罩里，不用到屏底。
        var fan = SpansScreen(run, "m_imgCast");
        Assert.That(fan.yMax, Is.GreaterThan(run.Target.height - .5f), $"{run.Target.name}：人物图 {fan} 到屏幕顶边");
        AssertNoColor("进入侧台");
        if (run.Full)
        {
            yield return ReenterSchedule("没选颜色时");
            AssertNoColor("到过侧台后重进");
        }
        yield return Linger(1);
        yield return run.Shot("side", Tones(run));
        int count = run.Row.Choices.Count, color = count - 1;
        var sticks = new Color[count + 1];
        yield return StickColor(run, c => sticks[count] = c);
        for (int i = 0; i < count; i++)
        {
            yield return PressStar(STAR_OPTION + i);
            Assert.That(Shown("m_textStarAction"), Is.EqualTo(G.R(EncoreShot(MergeShotStage.SideStage).ActionTextId)), "选色后可以点亮");
            Assert.That(Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), Is.True);
            yield return StickColor(run, c => sticks[i] = c);
            if (run.Full)
            {
                yield return Linger(1);
                yield return run.Shot("side" + i, Tones(run).Append("m_btnStarAction").ToArray());
            }
        }
        for (int i = 0; i <= count; i++)
            for (int j = 0; j < i; j++)
                Assert.That(Mathf.Abs(sticks[i].r - sticks[j].r) + Mathf.Abs(sticks[i].g - sticks[j].g) + Mathf.Abs(sticks[i].b - sticks[j].b),
                    Is.GreaterThan(.2f), $"应援棒颜色 {i} 与 {j}（{count} 为未选）不同：{sticks[i]} {sticks[j]}");
        if (run.Full)
        {
            yield return ReenterSchedule("选色后");
            yield return WaitFor(() => Exists("m_btnStarAction"), "重开回到侧台，颜色还在");
            Assert.That(Exists(STAR_OPTION + 0), Is.True, "仍在侧台");
            Color kept = default;
            yield return StickColor(run, c => kept = c);
            Assert.That(Vector4.Distance(kept, sticks[color]), Is.LessThan(.15f), "重开后还是所选的颜色");
        }

        if (run.Full)
        {
            // 最后停在冰川蓝，与策划版的点亮、副歌截图同色。
            color = 1;
            foreach (int i in new[] { 0, 2, color })
                yield return PressStar(STAR_OPTION + i);
            // 选色声共用一路（策划版 show-audio.js），观众声不受影响。
            Assert.That(run.Row.Tunes.Where(PlayingClip), Is.EqualTo(new[] { run.Row.Tunes[color] }), "连着换色，后一声停掉前一声");
            Assert.That(PlayingClip(EncoreShot(MergeShotStage.SideStage).Sound), Is.True, "观众声还在响");
        }

        yield return PressStar("m_btnStarAction");
        if (run.Full)
            yield return EncoreShow(run, StarPhotoComposer.Hue(run.Row.Lights[color]));
        else
        {
            yield return CoversScreen(run, "light", true);
            yield return Linger(2);
            yield return run.Shot("light", "m_btnStarSkip");
            if (Shooting)
            {
                yield return WaitFor(() => Exists("m_rimgVocal"), "副歌");
                yield return CoversScreen(run, "chorus", true);
                yield return Linger(2.4f);
                yield return run.Shot("chorus", "m_btnStarSkip");
            }
            yield return PressStar("m_btnStarSkip");
        }
        yield return WaitFor(() => Exists("m_btnShutter"), "演完或跳过都进入取景");
        yield return CoversScreen(run, "camera", true);
        if (run.Full)
        {
            yield return ReenterSchedule("取景时");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开回到取景");
            var earlier = SignedImage("m_rimgSelfie");
            yield return PressStar("m_btnStarAlt");
            Assert.That(Exists(STAR_OPTION + 0) && Exists("m_btnStarAction"), Is.True, "换色重演回到侧台，保留所选颜色");
            int before = color;
            color = 0;
            yield return PressStar(STAR_OPTION + 0);
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_rimgVocal"), "换色后再到副歌");
            yield return PressStar("m_btnStarSkip");
            yield return WaitFor(() => Exists("m_btnShutter"), "从副歌跳过，再次取景");
            AssertPhotoColors(run, earlier, before, SignedImage("m_rimgSelfie"), color);
        }
        yield return Linger(1);
        yield return run.Shot("photo", "m_btnShutter", "m_btnStarAction", "m_btnStarAlt");
        var preview = SignedImage("m_rimgSelfie");
        yield return PressStar("m_btnShutter");
        Assert.That(run.Session.State.Photos.Last().Choice, Is.EqualTo(run.Choice(color)), "照片记下最后选的颜色");
        Assert.That(SignedImage(), Is.EqualTo(preview), "成片就是取景时的合影");
        Assert.That(Shown("m_textPhotoTitle"), Is.EqualTo(G.R(run.Row.PhotoTitleTextId)), "照片标题取日程表的照片标题");
        run.Print = preview;
    }

    /// <summary>两种颜色拍出的合影：观众席和应援棒各是所选的色相，互不相同；主唱的脸和舞台地面不受影响。取样点是 1254 见方底片上的位置。</summary>
    private static void AssertPhotoColors(ScheduleRun run, byte[] first, int firstColor, byte[] second, int secondColor)
    {
        static Color Sample(byte[] png, int x, int y, int half)
        {
            var image = new Texture2D(2, 2);
            image.LoadImage(png);
            Assert.That(image.width, Is.EqualTo(1254));
            var block = image.GetPixels(x - half, 1254 - y - half, 2 * half, 2 * half);
            Object.Destroy(image);
            return block.Aggregate(Color.clear, (sum, pixel) => sum + pixel) / block.Length;
        }
        static float Hue(Color color)
        {
            Color.RGBToHSV(color, out float hue, out _, out _);
            return hue;
        }
        foreach (var (what, x, y, half) in new[] { ("观众席", 300, 300, 30), ("应援棒", 725, 990, 5) })
        {
            Color a = Sample(first, x, y, half), b = Sample(second, x, y, half);
            Assert.That(Vector4.Distance(a, b), Is.GreaterThan(.4f), $"{what}随颜色不同：{a} {b}");
            Assert.That(Hue(a), Is.EqualTo(Hue(StarPhotoComposer.Hue(run.Row.Tones[firstColor]))).Within(.05f), $"{what}是第 {firstColor + 1} 种颜色：{a}");
            Assert.That(Hue(b), Is.EqualTo(Hue(StarPhotoComposer.Hue(run.Row.Tones[secondColor]))).Within(.05f), $"{what}是第 {secondColor + 1} 种颜色：{b}");
        }
        foreach (var (what, x, y) in new[] { ("脸", 700, 740), ("地面", 60, 760) })
            Assert.That(Sample(first, x, y, 8), Is.EqualTo(Sample(second, x, y, 8)), $"{what}不着色");
    }

    private static IEnumerator TrainingBeats(ScheduleRun run)
    {
        var shot = EncoreShot(MergeShotStage.Training);
        float start = Time.unscaledTime;
        AssertBeats(shot, 0, false);
        yield return Linger(.8f);
        yield return run.Shot("train-open", "m_btnStarSkip");
        yield return Linger(1.3f);
        yield return run.Shot("train-talk", "m_btnStarSkip");
        yield return WaitFor(() => Exists(STAR_OPTION + 0), "第一拍");
        // 进入训练室后等过几帧才开始计时，所以只会比 3 秒略短。
        Assert.That(Time.unscaledTime - start, Is.GreaterThan(Shooting ? 1f : 2.5f), "3 秒后才能点第一拍");
        AssertBeats(shot, 0, true);
        for (float wait = Time.unscaledTime + 1.5f; Time.unscaledTime < wait;)
        {
            yield return null;
            AssertBeats(shot, 0, true);
        }
        yield return run.Shot("beat0", "m_btnStarSkip", STAR_OPTION + 0, STAR_OPTION + 1, STAR_OPTION + 2);
        var cells = new Rect[4];
        cells[0] = DanceCell();
        for (int beat = 0; beat < 3; beat++)
        {
            yield return PressStar(STAR_OPTION + beat);
            AssertBeats(shot, beat + 1, true);
            yield return run.Shot("hit" + beat);
            yield return Linger(.6f);
            yield return WaitFor(() => Mathf.Approximately(DanceCell().width, cells[0].width), "点中的放大收回");
            cells[beat + 1] = DanceCell();
            yield return run.Shot("beat" + (beat + 1), STAR_OPTION + 0, STAR_OPTION + 1, STAR_OPTION + 2);
        }
        Assert.That(cells.Select(cell => cell.center).Distinct().Count(), Is.EqualTo(4), "静立和三个动作各是一格");
        yield return PressStar("m_btnStarAction");
    }

    /// <summary>三档屏幕上，训练提示在人物鞋底和拍点圆形之间，三拍前后都不压到（#654）。</summary>
    [UnityTest]
    public IEnumerator StarScheduleTrainingTipClearsTheShoes() => Run(TrainingTipSteps());

    private static IEnumerator TrainingTipSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-tip", target =>
            OnStarBoard(null, session => FastForwardTo(session, 6, ForwardStop.AllOrders), _ => TipOnScreen(target)),
            () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator TipOnScreen(RenderTexture target)
    {
        // 四格图（1256 见方）各格最低的鞋底，量自原图。拍点圆形中心 1875、直径 198，外面还有半圈描边。
        var soles = new[] { 581, 584, 585 + 627, 589 + 627 };
        const float beats = 1875 - 99 - 3;
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists(STAR_OPTION + 0), "第一拍");
        float rest = DanceCell().width;
        for (int beat = 0; beat <= 3; beat++)
        {
            yield return WaitFor(() => Mathf.Approximately(DanceCell().width, rest), "点中的放大收回");
            yield return null;
            var cell = DanceCell();
            var picture = FrameBox("m_rimgVocal");
            float sole = picture.yMin + picture.height * (soles[beat] / 1256f - (1 - cell.yMax)) / cell.height;
            var tip = FrameBox("m_textSceneLine");
            string at = $"{target.name} 点了 {beat} 拍：提示 {tip.yMin:0}～{tip.yMax:0}，鞋底 {sole:0}";
            Assert.That(tip.height, Is.GreaterThan(30), at);
            Assert.That(tip.yMin, Is.GreaterThan(sole), at);
            Assert.That(tip.yMax, Is.LessThan(beats), at);
            // 1080×1920 的画面更宽，提示才往下让；另两档照策划版的位置。
            if (target.height != 1920)
                AssertDesignPoint("m_textSceneLine", new Vector2(540, 1658), at);
            yield return CaptureSettled($"{target.name}-beat{beat}", target: target);
            if (beat < 3)
                yield return PressStar(STAR_OPTION + beat);
        }
    }

    /// <summary>
    /// 点亮和副歌各演一遍，不跳过。时刻取自 spec #562「第 6 天」和策划版：灯海 0、0.78、1.56 秒起由近到远三段；
    /// 副歌四格图在 0、1、1.65、2 秒换到第 1、2、4、3 格，1.73 秒落彩带，5 秒进取景。
    /// </summary>
    private static IEnumerator EncoreShow(ScheduleRun run, Color light)
    {
        float start = Time.unscaledTime;
        yield return CoversScreen(run, "light", true);
        var zones = EncoreShot(MergeShotStage.LightUp).StepTextIds;
        // 每段灯海各取一条只有自己的横带；近区那条混着前景荧光棒，只看有没有亮。
        var seen = new List<int[]>();
        foreach (float at in new[] { .5f, 1.2f, 2.2f })
        {
            while (Time.unscaledTime - start < at)
                yield return null;
            yield return new WaitForEndOfFrame();
            var image = ReadTarget(run.Target);
            seen.Add(new[] { LitPixels(image, 1990, 2110, light), LitPixels(image, 1742, 1850, light), LitPixels(image, 1420, 1620, light) });
            Object.Destroy(image);
            Assert.That(Shown("m_textSceneCaption"), Is.EqualTo(G.R(zones[seen.Count - 1])), $"{at} 秒的灯海进度");
            if (Shooting)
                yield return run.Shot("light" + seen.Count, "m_btnStarSkip");
        }
        string lit = string.Join("；", seen.Select(counts => string.Join("、", counts)));
        Assert.That(seen[0][0], Is.GreaterThan(100), $"0.5 秒近区已亮：{lit}");
        Assert.That(seen[0][2] + seen[1][2], Is.LessThan(20), $"1.2 秒前远区没亮：{lit}");
        Assert.That(seen[1][1], Is.GreaterThan(3 * seen[0][1] + 100), $"1.2 秒中区亮起：{lit}");
        Assert.That(seen[2][2], Is.GreaterThan(300), $"2.2 秒远区亮起：{lit}");
        Assert.That(Exists("m_rimgVocal"), Is.False, "还在点亮");

        while (!Exists("m_rimgVocal"))
        {
            Assert.That(Time.unscaledTime - start, Is.LessThan(6), "点亮后自动进副歌");
            yield return null;
        }
        start = Time.unscaledTime;
        yield return CoversScreen(run, "chorus", true);
        SpansScreen(run, "m_rimgVocal");
        string Clip(int id) => SoundConfigMgr.Instance.GetOrDefault(id).Location;
        var chorus = EncoreShot(MergeShotStage.Chorus);
        string cheer = Clip(chorus.Sound), confetti = "StarEncore_confetti", reach = "StarEncore_move2";
        var frames = new List<(float At, int Cell, string Line, string[] Sounds)>();
        var shots = new Queue<float>(new[] { .5f, 1.5f, 1.8f, 2.5f, 3.5f });
        while (Exists("m_rimgVocal"))
        {
            float at = Time.unscaledTime - start;
            Assert.That(at, Is.LessThan(6), "副歌演完自动取景");
            var center = DanceCell().center;
            frames.Add((at, (center.x > .5f ? 1 : 0) + (center.y < .5f ? 2 : 0), Exists("m_textSceneLine") ? Shown("m_textSceneLine") : "",
                Object.FindObjectsOfType<AudioSource>().Where(source => source.isPlaying && source.clip != null).Select(source => source.clip.name).ToArray()));
            if (Shooting && shots.Count > 0 && at >= shots.Peek())
                yield return run.Shot($"chorus{shots.Dequeue():0.0}", "m_btnStarSkip");
            yield return null;
        }
        Assert.That(frames.Last().At, Is.GreaterThan(4.7f), "副歌演满 5 秒");

        // 换格前后各留 0.05 秒，免得卡在换格那一帧。
        void Holds(float from, float to, int cell, int move)
        {
            var part = frames.Where(frame => frame.At > from + .05f && frame.At < to - .05f).ToArray();
            Assert.That(part, Is.Not.Empty, $"{from}～{to} 秒有画面");
            Assert.That(part.Select(frame => frame.Cell).Distinct(), Is.EqualTo(new[] { cell }), $"{from}～{to} 秒是第 {cell + 1} 格");
            string name = move < 0 ? "" : $"0{move + 1}   {G.R(chorus.StepTextIds[move])}";
            Assert.That(part.Select(frame => frame.Line).Distinct(), Is.EqualTo(new[] { name }), $"{from}～{to} 秒的动作名");
        }
        Holds(0, 1, 0, 0);
        Holds(1, 1.65f, 1, 1);
        Holds(1.65f, 2, 3, 1);
        Holds(2, 3, 2, 2);
        Holds(3, 4.7f, 2, -1);
        Assert.That(frames.First(frame => frame.Sounds.Contains(confetti)).At, Is.InRange(1.6f, 1.95f), "落彩带的声音");
        Assert.That(frames.Any(frame => new[] { cheer, confetti, reach }.All(frame.Sounds.Contains)), Is.True, "欢呼、彩带和第三个动作同时响");
        Assert.That(frames.Last(frame => frame.Sounds.Contains(cheer)).At, Is.GreaterThan(2.2f), "欢呼没有被后面的声音截断");
    }

    /// <summary>设计坐标 <paramref name="from"/>～<paramref name="to"/> 这一横带里接近 <paramref name="light"/> 的像素数，只用于 1080×2400。</summary>
    private static int LitPixels(Texture2D image, int from, int to, Color light) =>
        image.GetPixels(0, 2400 - to, 1080, to - from).Count(pixel => Vector4.Distance(pixel, light) < .12f);

    private static Rect SpansScreen(ScheduleRun run, string name)
    {
        var picture = ScreenRect(Find(name), Find(name).GetComponentInParent<GraphicRaycaster>().eventCamera);
        Assert.That(picture.xMin <= .5f && picture.xMax >= run.Target.width - .5f, Is.True, $"{run.Target.name}：{name} {picture} 盖住左右屏边");
        return picture;
    }

    private static Rect DanceCell() => Find("m_rimgVocal").GetComponent<RawImage>().uvRect;

    /// <summary>已点 <paramref name="done"/> 拍：只有下一拍能点；三拍点完才有前往侧台，跳过随之消失。</summary>
    private static void AssertBeats(MergeShotConfig shot, int done, bool open)
    {
        Assert.That(Shown("m_textSceneCaption"), Is.EqualTo(G.R(shot.CaptionTextId, done)), "排练进度");
        Assert.That(Shown("m_textSceneLine"), Is.EqualTo(G.R(!open ? shot.LineTextId : done < 3 ? shot.NoteTextId : shot.LaterTitleTextId)));
        for (int i = 0; i < 3; i++)
        {
            Assert.That(Exists(STAR_OPTION + i), Is.EqualTo(open), $"第 {i + 1} 拍");
            if (open)
                Assert.That(Find(STAR_OPTION + i).GetComponent<Button>().IsInteractable(), Is.EqualTo(i == done), $"点了 {done} 拍时第 {i + 1} 拍");
        }
        Assert.That(Exists("m_btnStarAction"), Is.EqualTo(done == 3), "三拍后才能前往侧台");
        Assert.That(Exists("m_btnStarSkip"), Is.EqualTo(done < 3), "三拍后不用再跳过");
    }

    internal static void AssertNoColor(string at)
    {
        Assert.That(Exists(STAR_OPTION + 0) && Exists("m_imgCast"), Is.True, $"{at}：在侧台");
        Assert.That(Exists("m_btnStarAction") || Exists("m_btnStarSkip"), Is.False, $"{at}：没选颜色不能点亮，也不能跳过");
        Assert.That(Shown("m_textSceneLine"), Is.EqualTo(G.R(EncoreShot(MergeShotStage.SideStage).LineTextId)), $"{at}：提示选色");
    }

    private static MergeShotConfig EncoreShot(MergeShotStage stage) => TbMergeShotConfig.DataList
        .Single(shot => shot.Stage == stage && TbMergeScheduleConfig.DataMap[shot.ScheduleId].Template == MergeScheduleTemplate.EncoreConcert);

    /// <summary>应援棒左侧尖角内侧一点的画面颜色：未选时是白色灯罩。取样点按原画位置换算，跟着人物图缩放。</summary>
    private static IEnumerator StickColor(ScheduleRun run, System.Action<Color> read)
    {
        yield return new WaitForEndOfFrame();
        var fan = ScreenRect(Find("m_imgCast"), Find("m_imgCast").GetComponentInParent<GraphicRaycaster>().eventCamera);
        var image = ReadTarget(run.Target);
        read(image.GetPixel(Mathf.RoundToInt(fan.xMin + fan.width * 540 / 944), Mathf.RoundToInt(fan.yMax - fan.height * 668 / 1672)));
        Object.Destroy(image);
        yield return null;
    }

    // 六天照片都在，第 6 格是演唱会合影；经营日停在第 6 天，这张照片仍带贴纸。
    private static IEnumerator EncoreClaimed(ScheduleRun run)
    {
        yield return OpenAlbum();
        yield return WaitFor(() => AlbumShows(6), "六张都已入册");
        Assert.That(AlbumImage(6), Is.EqualTo(run.Print), "第 6 格是演唱会合影");
        yield return PressAlbum(6);
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo("NO.006"));
        Assert.That(SignedImage(), Is.EqualTo(run.Print), "大图是同一张");
        yield return AssertLargeCard(run.Day, true);
        yield return CaptureSettled($"{run.Target.name}-album", target: run.Target);
        yield return PressStar("m_btnStarAction");
        Assert.That(File.ReadAllBytes(Directory.GetFiles(run.Export, "*.png").Single()), Is.EqualTo(run.Print), "导出的是同一张");
    }
}
