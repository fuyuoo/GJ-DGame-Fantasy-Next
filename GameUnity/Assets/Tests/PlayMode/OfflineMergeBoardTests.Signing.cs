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
    internal static Vector2 InkScreenPoint(float x, float y)
    {
        var pad = Find("m_rectSigning");
        var cam = pad.GetComponentInParent<GraphicRaycaster>().eventCamera;
        return RectTransformUtility.WorldToScreenPoint(cam, pad.transform.TransformPoint(new Vector3(x-540, 1200-y)));
    }

    // 自绘折线与爱心，不读取玩家输入或样片签名成品。
    internal static IEnumerator DrawSigningMark(int stroke)
    {
        Vector2[] mark = stroke switch
        {
            0 => new Vector2[] { new(135,1543), new(196,1390), new(231,1537), new(334,1394), new(291,1530),
                new(315,1551), new(372,1498), new(402,1550), new(464,1488) },
            1 => new Vector2[] { new(145,1611), new(202,1594), new(333,1581), new(458,1587) },
            _ => Enumerable.Range(0, 49).Select(i =>
            {
                float t = i * Mathf.PI / 24;
                return new Vector2(775 + 139 * Mathf.Pow(Mathf.Sin(t), 3),
                    1491 - 7.8f * (13*Mathf.Cos(t)-5*Mathf.Cos(2*t)-2*Mathf.Cos(3*t)-Mathf.Cos(4*t)));
            }).ToArray()
        };
        return DrawStroke(mark);
    }

    /// <summary>节点上画在显存里的图。整张比较用 <see cref="ImageBytes"/>，看单个像素用 <see cref="ReadTarget"/> 读回。</summary>
    internal static RenderTexture PaintedImage(GameObject node) => (RenderTexture)node.GetComponent<RawImage>().texture;

    internal static byte[] ImageBytes(GameObject node) => StarPhotoComposer.Encode(PaintedImage(node));

    internal static byte[] SignedImage(string name = "m_rimgPhotograph") => ImageBytes(Find(name));

    /// <summary>手写签名（第 3 天）：街区 → 跳过到签名板 → 签名 → 合影取景 → 快门。</summary>
    [UnityTest]
    public IEnumerator StarScheduleHandwrittenSigning() => Run(ScheduleDay(3, SigningSteps, SigningClaimed));

    // 整局那档：气泡盖住跳过时照样点得到；空签名拍照被拒；轻点、被切后台打断的一笔、另一指的笔画都不算落笔；镜头推拉时落笔、
    // 签名页重签都正常，再自绘三笔，取景没有重签，退出再进合影不变，照片记下两笔在左袋、一笔在右袋。另两档用一键花签。
    private static IEnumerator SigningSteps(ScheduleRun run)
    {
        var session = run.Session;
        yield return TalkCoversScreen(run, MergeShotStage.Fan, false, "m_imgCast");
        if (run.Full)
            yield return WaitFor(() => Alpha("m_textSceneTitle") == 1, "气泡停好");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_rectSigning"), "跳过到签名板");
        if (run.Full)
            yield return InkFollowsTheCamera();
        yield return CoversScreen(run, "sign", false);
        Assert.That(Exists("m_btnShutter"), Is.False, "落笔前不能拍");
        if (run.Full)
        {
            Assert.That(session.TrySubmit(MergeCommand.RecordSchedulePhoto(run.Day, run.Choice(0)), out var blank), Is.True);
            Assert.That(blank, Is.EqualTo(MergeRejection.InvalidPhotoChoice), "签名日不带笔迹拍照被拒");
            ScreenPointer.Press(InkScreenPoint(540, 1460)).Release();
            Assert.That(Exists("m_btnStarAlt"), Is.False, "轻点不算落笔");
            var interrupted = ScreenPointer.Press(InkScreenPoint(200, 1460));
            interrupted.MoveTo(InkScreenPoint(310, 1540));
            Find("m_rectSigning").SendMessage("OnApplicationPause", true);
            interrupted.Release();
            Assert.That(Exists("m_btnStarAlt"), Is.False, "切后台打断的一笔作废");
            var pen = ScreenPointer.Press(InkScreenPoint(170, 1410), null, 11);
            var second = ScreenPointer.Press(InkScreenPoint(740, 1410), null, 12);
            second.MoveTo(InkScreenPoint(850, 1560));
            second.Release();
            Assert.That(Exists("m_btnStarAlt"), Is.False, "另一指的笔画不算");
            pen.MoveTo(InkScreenPoint(850, 1560));
            pen.Release();
            yield return PressStar("m_btnStarAlt");
            Assert.That(Exists("m_btnStarAlt"), Is.False, "重签清空笔迹");
            for (int stroke = 0; stroke < 3; stroke++)
                yield return DrawSigningMark(stroke);
        }
        else
        {
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnStarAlt"), "一键花签完成");
            // 钢笔下一帧才收起。
            yield return null;
        }
        Assert.That(Find("m_rectSigning").GetComponent<CanvasRenderer>().GetMesh().colors32.All(color => color.a == 255), Is.True,
            "平滑边缘只给第 5 天，签售的笔迹画法不变");
        yield return run.Shot("choose", "m_btnStarAction", "m_btnStarAlt");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnShutter"), "带签名取景");
        var preview = SignedImage("m_rimgSelfie");
        if (run.Full)
        {
            yield return ReenterSchedule("取景时");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开回到取景");
            Assert.That(SignedImage("m_rimgSelfie"), Is.EqualTo(preview), "重开后合影不变");
        }
        yield return Linger(.75f);
        Assert.That(Exists("m_btnStarAlt"), Is.False, "取景没有重签");
        yield return run.Shot("photo", "m_btnShutter", "m_btnStarAction");
        yield return PressStar("m_btnShutter");
        var ink = session.State.Photos.Last().Ink;
        Assert.That(ink.IsFlower, Is.EqualTo(!run.Full), "整局那档自绘，另两档一键花签");
        if (run.Full)
            Assert.That(ink.Unpack().Select(stroke => stroke.Side), Is.EqualTo(new[] { 0, 0, 1 }), "两笔在左袋、一笔在右袋");
        yield return WaitFor(() => Exists("m_rimgPhotograph"), "淡白后换到结算");
        Assert.That(SignedImage(), Is.EqualTo(preview), "成片就是取景时的合影");
        run.Print = preview;
    }

    /// <summary>第 3 天写满笔迹上限时也留下已写的部分再提示，照样能合影（#562 评审 c5）。</summary>
    [UnityTest]
    public IEnumerator StarScheduleSigningKeepsInkWhenFull() => Run(OnSignPage(PocketFullSteps, 3));

    private static IEnumerator PocketFullSteps(IMergeBoardSession session)
    {
        // 在左袋里来回横扫，取样点比上限多。
        yield return DrawStroke(Enumerable.Range(0, 120).Select(i => new Vector2((i + 1) / 2 % 2 == 0 ? 140 : 460, 1400 + i / 2 * 4)).ToArray());
        Assert.That(Shown("m_textSceneCaption"), Is.EqualTo(G.R(51000679)), "提示写满了");
        Assert.That(Exists("m_btnStarAlt"), Is.True, "已落笔，可以重签");
        yield return TakeSigned();
        var stroke = session.State.Photos.Last().Ink.Unpack().Single();
        Assert.That(stroke.Points, Has.Count.EqualTo(ScheduleInk.MaxPoints), "已写的部分都在");
    }

    // 同一天不能再领；相册第 3 格与导出的图都是签名合影。
    private static IEnumerator SigningClaimed(ScheduleRun run)
    {
        Assert.That(run.Session.TrySubmit(MergeCommand.ClaimDayReward(), out var again), Is.True);
        Assert.That(again, Is.EqualTo(MergeRejection.DayRewardNotReady), "同一天不能再领");
        yield return OpenAlbum();
        yield return WaitFor(() => AlbumShows(run.Day), "第 3 张照片");
        Assert.That(AlbumImage(run.Day), Is.EqualTo(run.Print), "缩略图是签名合影");
        yield return CaptureSettled($"{run.Target.name}-grid", target: run.Target);
        yield return PressAlbum(run.Day);
        Assert.That(SignedImage(), Is.EqualTo(run.Print), "大图是签名合影");
        yield return AssertLargeCard(run.Day, false);
        yield return CaptureSettled($"{run.Target.name}-album", target: run.Target);
        yield return PressStar("m_btnStarAction");
        Assert.That(File.ReadAllBytes(Directory.GetFiles(run.Export, "*.png").Single()), Is.EqualTo(run.Print), "导出的图是签名合影");
    }
}
