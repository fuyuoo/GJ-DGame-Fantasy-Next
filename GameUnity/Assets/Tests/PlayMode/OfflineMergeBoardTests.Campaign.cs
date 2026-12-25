using System;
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

    // 试色镜中唇色取样点：试妆图 887 × 1774，左上为原点的像素坐标。
    private static readonly Vector2 s_lipSample = new(520, 795);

    /// <summary>试妆图上的一点落在目标纹理的哪个像素，左下为原点。</summary>
    private static Vector2Int MirrorPoint(Vector2 pixel)
    {
        var mirror = (RectTransform)Find("m_rimgMirror").transform;
        var local = mirror.rect.min + new Vector2(pixel.x / 887, 1 - pixel.y / 1774) * mirror.rect.size;
        return Vector2Int.FloorToInt(mirror.GetComponentInParent<GraphicRaycaster>().eventCamera.WorldToScreenPoint(mirror.TransformPoint(local)));
    }

    /// <summary>唇色抹到哪里，试妆图的横坐标，从 425 到 590。</summary>
    private static float LipEdge() => ((RectTransform)Find("m_rimgLip").transform).anchorMax.x * 887;

    /// <summary>等唇色抹完、换色的闪星收掉、镜头停稳，从画面上取唇色。</summary>
    private static IEnumerator ReadLip(RenderTexture target, Action<Color32> read)
    {
        // 点下颜色那一帧唇色已经收回到没涂，读到“抹到最右”就是新颜色。
        float last = 0;
        yield return WaitFor(() =>
        {
            float zoom = Find("m_rimgMirror").transform.localScale.x;
            bool still = zoom == last;
            last = zoom;
            return still && Exists("m_rimgLip") && LipEdge() > 589.5f && SparkCount("m_goAudience", 0xfffae0) == 0;
        }, "唇色抹完、镜头停稳");
        yield return new WaitForEndOfFrame();
        var image = ReadTarget(target);
        var at = MirrorPoint(s_lipSample);
        read(image.GetPixel(at.x, at.y));
        UnityEngine.Object.Destroy(image);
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
            int shade = i;
            yield return PressStar("m_btnTone" + i);
            yield return ReadLip(run.Target, color => lips[shade] = color);
        }
        Assert.That(lips.Distinct().Count(), Is.EqualTo(count), "每个色号的镜中唇色不同");
        yield return run.Shot("choose", Tones(run).Append("m_btnStarAction").ToArray());
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnPump"), "试香台");
        yield return CoversScreen(run, "bottle", false);
        byte[] first = null;
        if (run.Full)
        {
            yield return Spray(run, "m_btnStarAction");
            first = SignedImage("m_rimgSelfie");
            selected = 0;
            yield return PressStar("m_btnStarAlt");
            yield return PressStar("m_btnTone" + selected);
            Color32 again = default;
            yield return ReadLip(run.Target, color => again = color);
            Assert.That(again, Is.EqualTo(lips[selected]), "回到试色后换成所选色号");
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnPump"), "改色后回到试香台");
            Assert.That(Exists("m_btnShutter"), Is.False, "改色后必须重新喷");
            yield return ReenterSchedule("试香台");
            yield return WaitFor(() => Exists("m_btnPump"), "重开回到试香台");
        }
        yield return Spray(run, "m_btnPump");
        var preview = SignedImage("m_rimgSelfie");
        if (run.Full)
        {
            Assert.That(preview, Is.Not.EqualTo(first), "改色反映到成片");
            yield return ReenterSchedule("取景时");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开回到取景");
            Assert.That(SignedImage("m_rimgSelfie"), Is.EqualTo(preview), "重开后大片不变");
        }
        yield return WaitFor(() => Exists("m_btnStarAlt"), "取景画面显出来以后才有重新试色", 1);
        yield return Linger(.7f);
        yield return run.Shot("photo", "m_btnShutter", "m_btnStarAction", "m_btnStarAlt");
        var shutter = Find("m_btnShutter").GetComponent<Button>();
        yield return PressStar(run.Full ? "m_btnStarAction" : "m_btnShutter");
        shutter.onClick.Invoke();
        Assert.That(session.State.Photos.Count, Is.EqualTo(run.Day), "连点只拍一张");
        Assert.That(session.State.Photos.Last().Choice, Is.EqualTo(run.Choice(selected)), "照片记下所选色号");
        yield return WaitFor(() => Exists("m_rimgPhotograph"), "淡白后换到结算");
        Assert.That(SignedImage(), Is.EqualTo(preview), "成片就是取景时的大片");
        run.Print = preview;
    }

    /// <summary>
    /// 按 <paramref name="button"/> 喷雾：主按钮淡出时逐帧连点也不会重来，淡完就收掉；香雾散开后进入取景；香雾和取景画面都铺满整屏。
    /// </summary>
    private static IEnumerator Spray(ScheduleRun run, string button)
    {
        var action = Find("m_btnStarAction").GetComponent<Button>();
        yield return PressStar(button);
        float pressed = Time.unscaledTime - Time.unscaledDeltaTime;
        Assert.That(Exists("m_btnPump") || Exists("m_btnStarAlt") || Exists("m_btnShutter"), Is.False, "喷雾时没有别的入口");
        yield return CoversScreen(run, "mist", true, shader: "m_rimgMist");
        yield return EachFrame(WaitFor(() => !Exists("m_btnStarAction"), "主按钮淡出后收掉", 1), action.onClick.Invoke);
        yield return WaitFor(() => Exists("m_btnShutter"), "香雾散开后取景");
        Assert.That(Time.unscaledTime - pressed, Is.EqualTo(1.54f).Within(.1f + Time.unscaledDeltaTime), "连点没有让喷雾重来");
        yield return CoversScreen(run, "campaign", false);
    }

    // 相册四张都在、按经营日排列，第 4 格与导出的图是品牌大片。
    private static IEnumerator CampaignClaimed(ScheduleRun run)
    {
        Assert.That(run.Session.State.Photos.Select(photo => photo.Day), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        yield return OpenAlbum();
        yield return WaitFor(() => AlbumShows(1, 2, 3, 4), "四张都已入册");
        Assert.That(AlbumImage(4), Is.EqualTo(run.Print), "第 4 格是品牌大片");
        yield return PressAlbum(4);
        Assert.That(SignedImage(), Is.EqualTo(run.Print));
        yield return CaptureSettled($"{run.Target.name}-album", target: run.Target);
        yield return PressStar("m_btnStarAction");
        Assert.That(File.ReadAllBytes(Directory.GetFiles(run.Export, "*.png").Single()), Is.EqualTo(run.Print), "导出的图是品牌大片");
    }
}
