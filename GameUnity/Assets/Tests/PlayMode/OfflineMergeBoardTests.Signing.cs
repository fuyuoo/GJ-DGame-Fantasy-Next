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
        var pointer = ScreenPointer.Press(InkScreenPoint(mark[0].x, mark[0].y), Find("m_rectSigning"), 21);
        for (int i = 1; i < mark.Length; i++)
        {
            int segments = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(mark[i-1], mark[i]) / 15));
            for (int j = 1; j <= segments; j++)
            {
                Vector2 p = Vector2.Lerp(mark[i-1], mark[i], j / (float)segments);
                pointer.MoveTo(InkScreenPoint(p.x, p.y));
            }
        }
        pointer.Release();
        yield return null;
    }

    internal static byte[] SignedImage(string name = "m_rimgPhotograph") =>
        ((Texture2D)Find(name).GetComponent<RawImage>().texture).EncodeToPNG();

    /// <summary>手写签名（第 3 天）：街区 → 跳过到签名板 → 签名 → 合影取景 → 快门。</summary>
    [UnityTest]
    public IEnumerator StarScheduleHandwrittenSigning() => Run(ScheduleDay(3, SigningSteps, SigningClaimed));

    // 整局那档：空签名拍照被拒；轻点、被切后台打断的一笔、另一指的笔画都不算落笔；单侧笔迹可取景，重签后自绘三笔，
    // 退出再进合影不变，照片记下两笔在左袋、一笔在右袋。另两档用一键花签。
    private static IEnumerator SigningSteps(ScheduleRun run)
    {
        var session = run.Session;
        yield return TalkCoversScreen(run, MergeShotStage.Fan, true, "m_imgCast");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_rectSigning"), "跳过到签名板");
        yield return CoversScreen(run, "sign", true);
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
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_rimgSelfie"), "单侧笔迹可取景");
            yield return PressStar("m_btnStarAlt");
            Assert.That(Exists("m_btnStarAlt"), Is.False, "重签清空笔迹");
            for (int stroke = 0; stroke < 3; stroke++)
                yield return DrawSigningMark(stroke);
        }
        else
        {
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnStarAlt"), "一键花签完成");
        }
        yield return run.Shot("choose", "m_btnStarAction", "m_btnStarAlt", "m_btnStarExit");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnShutter"), "带签名取景");
        var preview = SignedImage("m_rimgSelfie");
        if (run.Full)
        {
            yield return PressStar("m_btnStarExit");
            yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "取景时退出");
            yield return PressStar("m_btnStarEntry");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开回到取景");
            Assert.That(SignedImage("m_rimgSelfie"), Is.EqualTo(preview), "重开后合影不变");
        }
        yield return Linger(.75f);
        yield return run.Shot("photo", "m_btnShutter", "m_btnStarAlt", "m_btnStarExit");
        yield return PressStar("m_btnShutter");
        var ink = session.State.Photos.Last().Ink;
        Assert.That(ink.IsFlower, Is.EqualTo(!run.Full), "整局那档自绘，另两档一键花签");
        if (run.Full)
            Assert.That(ink.Unpack().Select(stroke => stroke.Side), Is.EqualTo(new[] { 0, 0, 1 }), "两笔在左袋、一笔在右袋");
        Assert.That(SignedImage(), Is.EqualTo(preview), "成片就是取景时的合影");
        run.Print = preview;
    }

    // 同一天不能再领；相册第 3 格与导出的图都是签名合影。
    private static IEnumerator SigningClaimed(ScheduleRun run)
    {
        Assert.That(run.Session.TrySubmit(MergeCommand.ClaimDayReward(), out var again), Is.True);
        Assert.That(again, Is.EqualTo(MergeRejection.DayRewardNotReady), "同一天不能再领");
        yield return OpenAlbum();
        yield return WaitFor(() => Exists($"m_rimgThumb{run.Day - 1}"), "第 3 张照片");
        Assert.That(SignedImage($"m_rimgThumb{run.Day - 1}"), Is.EqualTo(run.Print), "缩略图是签名合影");
        yield return PressStar($"m_btnAlbumSlot{run.Day - 1}");
        Assert.That(SignedImage(), Is.EqualTo(run.Print), "大图是签名合影");
        yield return CaptureSettled($"{run.Target.name}-album", target: run.Target);
        yield return PressStar("m_btnStarAction");
        Assert.That(File.ReadAllBytes(Directory.GetFiles(run.Export, "*.png").Single()), Is.EqualTo(run.Print), "导出的图是签名合影");
    }
}
