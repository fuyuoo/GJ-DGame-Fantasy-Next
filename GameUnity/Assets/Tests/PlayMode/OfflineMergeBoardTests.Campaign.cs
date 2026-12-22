using System.Collections;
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
    /// <summary>试色喷雾（第 4 天）：快闪店 → 跳过到试色 → 选色 → 试香台喷雾 → 品牌大片取景 → 快门。</summary>
    [UnityTest]
    public IEnumerator StarScheduleCampaignSpray() => Run(ScheduleDay(4, CampaignSteps, CampaignClaimed));

    // 试色镜中唇色取样点（镜像图左上为原点的像素坐标）。
    private static readonly Vector2Int s_lipSample = new(520, 795);

    private static Color32 MirrorLip()
    {
        var mirror = (Texture2D)Find("m_rimgMirror").GetComponent<RawImage>().texture;
        return mirror.GetPixel(s_lipSample.x, mirror.height - 1 - s_lipSample.y);
    }

    // 整局那档：三个色号的镜中唇色各不相同；试香后回去改色必须重新喷；退出再进恢复到试香台与取景；
    // 改色反映到成片；快门与“拍摄”同帧连点只拍一张。另两档选末一色直接喷、拍。
    private static IEnumerator CampaignSteps(ScheduleRun run)
    {
        var session = run.Session;
        yield return TalkCoversScreen(run, MergeShotStage.Reveal, false, null);
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnTone0"), "跳过到试色");
        yield return CoversScreen(run, "mirror", true, "m_rimgMirror");
        int count = run.Row.Choices.Count, selected = count - 1;
        var lips = new Color32[count];
        for (int i = 0; i < count; i++)
        {
            yield return PressStar("m_btnTone" + i);
            lips[i] = MirrorLip();
        }
        Assert.That(lips.Distinct().Count(), Is.EqualTo(count), "每个色号的镜中唇色不同");
        yield return run.Shot("choose", Tones(run).Concat(new[] { "m_btnStarAction", "m_btnStarExit" }).ToArray());
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnPump"), "试香台");
        yield return CoversScreen(run, "bottle", true);
        byte[] first = null;
        if (run.Full)
        {
            yield return Spray(run, "m_btnStarAction");
            first = SignedImage("m_rimgSelfie");
            selected = 0;
            yield return PressStar("m_btnStarAlt");
            yield return PressStar("m_btnTone" + selected);
            Assert.That(MirrorLip(), Is.EqualTo(lips[selected]), "回到试色后换成所选色号");
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnPump"), "改色后回到试香台");
            Assert.That(Exists("m_btnShutter"), Is.False, "改色后必须重新喷");
            yield return PressStar("m_btnStarExit");
            yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "试香台退出");
            yield return PressStar("m_btnStarEntry");
            yield return WaitFor(() => Exists("m_btnPump"), "重开回到试香台");
        }
        yield return Spray(run, "m_btnPump");
        var preview = SignedImage("m_rimgSelfie");
        if (run.Full)
        {
            Assert.That(preview, Is.Not.EqualTo(first), "改色反映到成片");
            yield return PressStar("m_btnStarExit");
            yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "取景时退出");
            yield return PressStar("m_btnStarEntry");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开回到取景");
            Assert.That(SignedImage("m_rimgSelfie"), Is.EqualTo(preview), "重开后大片不变");
        }
        yield return Linger(.7f);
        yield return run.Shot("photo", "m_btnShutter", "m_btnStarAction", "m_btnStarAlt", "m_btnStarExit");
        var shutter = Find("m_btnShutter").GetComponent<Button>();
        yield return PressStar(run.Full ? "m_btnStarAction" : "m_btnShutter");
        shutter.onClick.Invoke();
        Assert.That(session.State.Photos.Count, Is.EqualTo(run.Day), "连点只拍一张");
        Assert.That(session.State.Photos.Last().Choice, Is.EqualTo(run.Choice(selected)), "照片记下所选色号");
        Assert.That(SignedImage(), Is.EqualTo(preview), "成片就是取景时的大片");
        run.Print = preview;
    }

    /// <summary>按 <paramref name="button"/> 喷雾：喷雾时没有可点的入口，香雾散开后进入取景；香雾和取景画面都铺满整屏。</summary>
    private static IEnumerator Spray(ScheduleRun run, string button)
    {
        yield return PressStar(button);
        Assert.That(Exists("m_btnPump") || Exists("m_btnStarAction") || Exists("m_btnShutter"), Is.False, "喷雾时没有可点的入口");
        yield return CoversScreen(run, "mist", true);
        yield return WaitFor(() => Exists("m_btnShutter"), "香雾散开后取景");
        yield return CoversScreen(run, "campaign", true);
    }

    // 相册四张都在、按经营日排列，第 4 格与导出的图是品牌大片。
    private static IEnumerator CampaignClaimed(ScheduleRun run)
    {
        Assert.That(run.Session.State.Photos.Select(photo => photo.Day), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        yield return OpenAlbum();
        yield return WaitFor(() => Exists("m_rimgThumb3"), "四张都已入册");
        Assert.That(Enumerable.Range(0, 4).All(i => Exists("m_rimgThumb" + i)), Is.True, "前四格都有照片");
        Assert.That(SignedImage("m_rimgThumb3"), Is.EqualTo(run.Print), "第 4 格是品牌大片");
        yield return PressStar("m_btnAlbumSlot3");
        Assert.That(SignedImage(), Is.EqualTo(run.Print));
        yield return CaptureSettled($"{run.Target.name}-album", target: run.Target);
        yield return PressStar("m_btnStarAction");
        Assert.That(File.ReadAllBytes(Directory.GetFiles(run.Export, "*.png").Single()), Is.EqualTo(run.Print), "导出的图是品牌大片");
    }
}
