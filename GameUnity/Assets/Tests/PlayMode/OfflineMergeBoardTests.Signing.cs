using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    const string SigningFolder = StarCapture.Folder + ".Day03";

    [UnityTest]
    public IEnumerator SigningThroughRealBoard() => Run(SigningSteps(1080, 2400, true));

    [UnityTest]
    public IEnumerator SigningShortScreen() => Run(SigningSteps(1080, 1920, false));

    [UnityTest]
    public IEnumerator SigningTallScreen() => Run(SigningSteps(1220, 2656, false));

    internal static Vector2 InkScreenPoint(float x, float y)
    {
        var pad = Find("m_rectSigning");
        var cam = pad.GetComponentInParent<GraphicRaycaster>().eventCamera;
        return RectTransformUtility.WorldToScreenPoint(cam, pad.transform.TransformPoint(new Vector3(x-540, 1200-y)));
    }

    // 自绘折线与爱心，不读取玩家输入或样片签名成品。
    internal static IEnumerator DrawSigningMark(int stroke, StarCapture capture = null)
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
        var start = InkScreenPoint(mark[0].x, mark[0].y);
        var pointer = ScreenPointer.Press(start, Find("m_rectSigning"), 21);
        capture?.Touch(start);
        for (int i = 1; i < mark.Length; i++)
        {
            int segments = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(mark[i-1], mark[i]) / 15));
            for (int j = 1; j <= segments; j++)
            {
                Vector2 p = Vector2.Lerp(mark[i-1], mark[i], j / (float)segments);
                var pos = InkScreenPoint(p.x, p.y);
                pointer.MoveTo(pos);
                capture?.Touch(pos);
                if (capture != null) yield return new WaitForSecondsRealtime(.012f);
            }
        }
        pointer.Release();
        yield return null;
    }

    internal static byte[] SignedImage(string name = "m_rimgPhotograph") =>
        ((Texture2D)Find(name).GetComponent<RawImage>().texture).EncodeToPNG();

    internal static IEnumerator ProductionUntil(IMergeBoardSession session, int day)
    {
        for (int i = 0; session.State.Day < day; i++)
        {
            Assert.Less(i, 500);
            var step = ProductionStepPicker.Next(session.Rules, session.Project());
            Assert.IsTrue(step.HasValue);
            Assert.IsFalse(step.Value.IsGm);
            yield return PlayStep(session, step.Value);
        }
        Assert.AreEqual(day, session.State.Day);
        yield return WaitForIdle();
        yield return WaitForVisibleOrderRoles("签售委托");
    }

    static IEnumerator SigningSteps(int width, int height, bool full)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        string slot = Path.Combine(Application.temporaryCachePath, $"sign-{Guid.NewGuid():N}.save");
        string export = slot + ".photos";
        var target = new RenderTexture(width, height, 24);
        var cameras = Camera.allCameras;
        var originals = cameras.Select(c => c.targetTexture).ToArray();
        float scale = Time.timeScale;
        StarCapture capture = null;
        try
        {
            StarScheduleUI.ExportDirectoryForTests = export;
            foreach (var camera in cameras) camera.targetTexture = target;
            yield return null;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Time.timeScale = 4;
            yield return ProductionUntil(session, 3);
            var previousCards = session.State.Photos.ToArray();
            Assert.AreEqual(2, previousCards.Length);
            if (full) Time.timeScale = scale;
            if (full && Directory.Exists(SigningFolder))
            {
                var listener = UnityEngine.Object.FindObjectsOfType<AudioListener>().First(l => l.isActiveAndEnabled);
                capture = listener.gameObject.AddComponent<StarCapture>();
                capture.Begin(target, SigningFolder);
            }
            IEnumerator Frame(int number)
            {
                yield return new WaitForEndOfFrame();
                if (!Directory.Exists(SigningFolder)) yield break;
                var texture = ReadTarget(target);
                File.WriteAllBytes($"{SigningFolder}/{width}x{height}-{number:00}.png", texture.EncodeToPNG());
                UnityEngine.Object.Destroy(texture);
            }
            IEnumerator Press(string name)
            {
                yield return WaitFor(() => Exists(name), name, 20);
                yield return null;
                var node = Find(name);
                var pos = ScreenCenter(node);
                capture?.Touch(pos);
                ScreenPointer.Press(pos, node).Release();
                yield return null;
            }
            yield return new WaitForSecondsRealtime(1);
            yield return Frame(1);
            bool top = false;
            for (int i = 0; !MergeGame.SchedulePrepared(session.Rules, session.State); i++)
            {
                Assert.Less(i, 250);
                var next = ProductionStepPicker.Next(session.Rules, session.Project());
                Assert.IsTrue(next.HasValue);
                var step = next.Value;
                Assert.IsFalse(step.IsGm);
                if (step.Kind is MergeCommandType.Drag or MergeCommandType.TapEmitter or MergeCommandType.CollectResource)
                    capture?.Touch(CellCenter(step.A));
                if (step.Kind == MergeCommandType.DeliverOrder)
                {
                    int index = session.Rules.Days[2].OrderIds.ToList().IndexOf(step.A);
                    if (index == 0) { top = true; yield return Frame(2); }
                    capture?.Touch(ScreenCenter(Find(Find($"MergeOrder{index}"), "m_btnDeliver")));
                }
                yield return PlayStep(session, step);
            }
            Assert.IsTrue(top);
            int diamonds = session.State.Diamond;
            var depot = session.State.RewardDepot.ToArray();
            var rule = session.Rules.Schedules[3];
            Assert.IsTrue(rule.RequiresInk);
            yield return WaitFor(() => Exists("m_btnStarEntry"), "签售准备就绪");
            yield return new WaitForSecondsRealtime(.8f);
            yield return Frame(3);
            yield return Press("m_btnStarEntry");
            yield return WaitFor(() => Exists("m_btnStarSkip"), "签售街区");
            if (full)
            {
                yield return new WaitForSecondsRealtime(1.3f);
                yield return Frame(4);
                yield return new WaitForSecondsRealtime(2.65f);
                yield return Frame(5);
            }
            else yield return Press("m_btnStarSkip");
            yield return WaitFor(() => Exists("m_rectSigning"), "落笔");
            yield return new WaitForSecondsRealtime(.7f);
            yield return Frame(6);
            Assert.IsFalse(Exists("m_btnShutter"));
            if (!full)
            {
                Assert.IsTrue(session.TrySubmit(MergeCommand.RecordSchedulePhoto(3, rule.Id, rule.Choices[0]), out var blank));
                Assert.AreEqual(MergeRejection.InvalidPhotoChoice, blank);
                ScreenPointer.Press(InkScreenPoint(540,1460)).Release();
                Assert.IsFalse(Exists("m_btnStarAlt"));
                var interrupted = ScreenPointer.Press(InkScreenPoint(200,1460));
                interrupted.MoveTo(InkScreenPoint(310,1540));
                Find("m_rectSigning").SendMessage("OnApplicationPause", true);
                interrupted.Release();
                Assert.IsFalse(Exists("m_btnStarAlt"));
                var pen = ScreenPointer.Press(InkScreenPoint(170,1410), null, 11);
                var second = ScreenPointer.Press(InkScreenPoint(740,1410), null, 12);
                second.MoveTo(InkScreenPoint(850,1560));
                second.Release();
                Assert.IsFalse(Exists("m_btnStarAlt"));
                pen.MoveTo(InkScreenPoint(850,1560));
                pen.Release();
                yield return Press("m_btnStarAction");
                yield return WaitFor(() => Exists("m_rimgSelfie"), "单侧笔迹可取景");
                yield return Press("m_btnStarAlt");
                Assert.IsFalse(Exists("m_btnStarAlt"));
                yield return Press("m_btnStarAction");
                yield return WaitFor(() => Exists("m_btnStarAlt"), "一键花签完成");
                if (height != 1920) yield return Press("m_btnStarAlt");
            }
            if (height != 1920)
            {
                yield return DrawSigningMark(0, capture);
                yield return DrawSigningMark(1, capture);
                yield return Frame(7);
                yield return DrawSigningMark(2, capture);
            }
            else yield return Frame(7);
            yield return new WaitForSecondsRealtime(.5f);
            yield return Frame(8);
            yield return Press("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnShutter"), "带签名取景");
            yield return new WaitForSecondsRealtime(.75f);
            var preview = SignedImage("m_rimgSelfie");
            yield return Frame(9);
            if (!full)
            {
                yield return Press("m_btnStarExit");
                yield return WaitFor(() => !Exists("m_btnStarExit"), "取景退出");
                yield return Press("m_btnStarEntry");
                yield return WaitFor(() => Exists("m_btnShutter"), "取景重开");
                Assert.IsTrue(preview.SequenceEqual(SignedImage("m_rimgSelfie")));
            }
            yield return Press(full ? "m_btnStarAction" : "m_btnShutter");
            Assert.IsTrue(MergeGame.HasPendingPhoto(session.State));
            Assert.AreEqual(diamonds, session.State.Diamond);
            Assert.IsTrue(preview.SequenceEqual(SignedImage()));
            var ink = session.State.Photos[2].Ink;
            Assert.AreEqual(height == 1920, ink.IsFlower);
            if (!ink.IsFlower) CollectionAssert.AreEqual(new[]{0,0,1}, ink.Unpack().Select(s => s.Side));
            yield return new WaitForSecondsRealtime(1.45f);
            yield return Frame(10);
            yield return Press("m_btnStarAction");
            yield return WaitFor(() => session.State.Day == 4, "进入第四天");
            yield return WaitForIdle();
            yield return WaitForVisibleOrderRoles("第四天");
            yield return new WaitForSecondsRealtime(1);
            yield return Frame(13);
            Assert.AreEqual(diamonds + session.Rules.Days[2].Rewards.Single(r => r.Type == RewardType.Diamond).Count, session.State.Diamond);
            CollectionAssert.AreEqual(depot, session.State.RewardDepot);
            Assert.IsFalse(MergeGame.HasPendingPhoto(session.State));
            CollectionAssert.AreEqual(previousCards,session.State.Photos.Take(2));
            if (!full)
            {
                Assert.IsTrue(session.TrySubmit(MergeCommand.ClaimScheduleReward(3, rule.Id),out var duplicate));
                Assert.AreEqual(MergeRejection.DayRewardNotReady,duplicate);
            }
            yield return Press("m_btnDay");
            yield return new WaitForSecondsRealtime(.65f);
            yield return Press("m_btnStarAlbum");
            yield return WaitFor(() => Exists("m_rimgThumb2"), "第三张照片");
            Assert.IsTrue(preview.SequenceEqual(SignedImage("m_rimgThumb2")));
            yield return new WaitForSecondsRealtime(.85f);
            yield return Frame(11);
            yield return Press("m_btnAlbumSlot2");
            Assert.IsTrue(preview.SequenceEqual(SignedImage()));
            yield return new WaitForSecondsRealtime(.8f);
            yield return Frame(12);
            yield return Press("m_btnStarAction");
            var png = File.ReadAllBytes(Directory.GetFiles(export, "*.png").Single());
            Assert.IsTrue(preview.SequenceEqual(png));
            if (Directory.Exists(SigningFolder)) File.WriteAllBytes($"{SigningFolder}/{width}x{height}-14.png",png);
            yield return new WaitForSecondsRealtime(.8f);
            yield return Press("m_btnStarAlt");
            yield return Press("m_btnStarAction");
            yield return new WaitForSecondsRealtime(.7f);
        }
        finally
        {
            StarScheduleUI.ExportDirectoryForTests = null;
            if (capture != null) capture.Finish();
            Time.timeScale = scale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            if (File.Exists(slot)) File.Delete(slot);
            if (Directory.Exists(export))
            {
                foreach (var file in Directory.GetFiles(export,"*.png")) File.Delete(file);
                Directory.Delete(export);
            }
            for (int i = 0; i < cameras.Length; i++) if (cameras[i] != null) cameras[i].targetTexture = originals[i];
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
    }
}
