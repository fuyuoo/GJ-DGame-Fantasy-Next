using System.Collections;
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
                yield return WaitFor(() => Exists("m_btnTone0"), "第一拍");
                yield return run.Shot("beat0", "m_btnStarSkip", "m_btnTone0", "m_btnTone1", "m_btnTone2");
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
            yield return PressStar("m_btnTone" + i);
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
            Assert.That(Exists("m_btnTone0"), Is.True, "仍在侧台");
            Color kept = default;
            yield return StickColor(run, c => kept = c);
            Assert.That(Vector4.Distance(kept, sticks[color]), Is.LessThan(.15f), "重开后还是所选的颜色");
        }

        yield return PressStar("m_btnStarAction");
        yield return CoversScreen(run, "light", true);
        yield return Linger(1);
        yield return run.Shot("light", "m_btnStarSkip");
        if (run.Full)
        {
            string light = Shown("m_textSceneCaption");
            yield return WaitFor(() => Exists("m_btnStarSkip") && Shown("m_textSceneCaption") != light, "点亮后自动进副歌");
            Assert.That(Exists("m_rimgVocal"), Is.True, "副歌画面");
            yield return Linger(1);
            yield return run.Shot("chorus", "m_btnStarSkip");
        }
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnShutter"), "跳过演出进入取景");
        yield return CoversScreen(run, "camera", true);
        if (run.Full)
        {
            yield return ReenterSchedule("取景时");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开回到取景");
            yield return PressStar("m_btnStarAlt");
            Assert.That(Exists("m_btnTone0") && Exists("m_btnStarAction"), Is.True, "换色重演回到侧台，保留所选颜色");
            color = 1;
            yield return PressStar("m_btnTone1");
            yield return PressStar("m_btnStarAction");
            yield return PressStar("m_btnStarSkip");
            yield return WaitFor(() => Exists("m_btnShutter"), "换色后再次取景");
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

    private static IEnumerator TrainingBeats(ScheduleRun run)
    {
        var shot = EncoreShot(MergeShotStage.Training);
        float start = Time.unscaledTime;
        AssertBeats(shot, 0, false);
        yield return Linger(.8f);
        yield return run.Shot("train-open", "m_btnStarSkip");
        yield return Linger(1.3f);
        yield return run.Shot("train-talk", "m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnTone0"), "第一拍");
        // 进入训练室后等过几帧才开始计时，所以只会比 3 秒略短。
        Assert.That(Time.unscaledTime - start, Is.GreaterThan(Shooting ? 1f : 2.5f), "3 秒后才能点第一拍");
        AssertBeats(shot, 0, true);
        for (float wait = Time.unscaledTime + 1.5f; Time.unscaledTime < wait;)
        {
            yield return null;
            AssertBeats(shot, 0, true);
        }
        yield return run.Shot("beat0", "m_btnStarSkip", "m_btnTone0", "m_btnTone1", "m_btnTone2");
        var cells = new Rect[4];
        cells[0] = DanceCell();
        for (int beat = 0; beat < 3; beat++)
        {
            yield return PressStar("m_btnTone" + beat);
            AssertBeats(shot, beat + 1, true);
            yield return run.Shot("hit" + beat);
            yield return Linger(.6f);
            yield return WaitFor(() => Mathf.Approximately(DanceCell().width, cells[0].width), "点中的放大收回");
            cells[beat + 1] = DanceCell();
            yield return run.Shot("beat" + (beat + 1), "m_btnTone0", "m_btnTone1", "m_btnTone2");
        }
        Assert.That(cells.Select(cell => cell.center).Distinct().Count(), Is.EqualTo(4), "静立和三个动作各是一格");
        yield return PressStar("m_btnStarAction");
    }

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
            Assert.That(Exists("m_btnTone" + i), Is.EqualTo(open), $"第 {i + 1} 拍");
            if (open)
                Assert.That(Find("m_btnTone" + i).GetComponent<Button>().IsInteractable(), Is.EqualTo(i == done), $"点了 {done} 拍时第 {i + 1} 拍");
        }
        Assert.That(Exists("m_btnStarAction"), Is.EqualTo(done == 3), "三拍后才能前往侧台");
        Assert.That(Exists("m_btnStarSkip"), Is.EqualTo(done < 3), "三拍后不用再跳过");
    }

    private static void AssertNoColor(string at)
    {
        Assert.That(Exists("m_btnTone0") && Exists("m_imgCast"), Is.True, $"{at}：在侧台");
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

    // 六天照片都在，第 6 格是演唱会合影。
    private static IEnumerator EncoreClaimed(ScheduleRun run)
    {
        yield return OpenAlbum();
        yield return WaitFor(() => Exists("m_rimgThumb5"), "六张都已入册");
        Assert.That(SignedImage("m_rimgThumb5"), Is.EqualTo(run.Print), "第 6 格是演唱会合影");
        yield return PressStar("m_btnAlbumSlot5");
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo("NO.006"));
        yield return CaptureSettled($"{run.Target.name}-album", target: run.Target);
    }
}
