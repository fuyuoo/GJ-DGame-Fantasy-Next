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
    [UnityTest]
    public IEnumerator StarScheduleDebutThroughRealBoard() => Run(DebutSteps(1080, 2400, true));

    [UnityTest]
    public IEnumerator StarScheduleShortScreenReplay() => Run(DebutSteps(1080, 1920, false));

    [UnityTest]
    public IEnumerator StarScheduleTallScreenReplay() => Run(DebutSteps(1220, 2656, false));

    [UnityTest]
    public IEnumerator PicnicThroughRealBoard() => Run(DebutSteps(1080, 2400, true, true));

    [UnityTest]
    public IEnumerator PicnicShortScreenReload() => Run(DebutSteps(1080, 1920, false, true));

    [UnityTest]
    public IEnumerator PicnicTallScreenReload() => Run(DebutSteps(1220, 2656, false, true));

    static IEnumerator DebutSteps(int width, int height, bool full, bool picnic = false)
    {
        string folder = picnic ? StarCapture.Folder + ".Day02" : StarCapture.Folder;
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        string slot = Path.Combine(Application.temporaryCachePath, $"star-{Guid.NewGuid():N}.save");
        var target = new RenderTexture(width, height, 24);
        var cameras = Camera.allCameras;
        var originals = cameras.Select(c => c.targetTexture).ToArray();
        StarCapture capture = null;
        try
        {
            foreach (var camera in cameras) camera.targetTexture = target;
            yield return null;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            if (full && Directory.Exists(folder))
            {
                var listener = UnityEngine.Object.FindObjectsOfType<AudioListener>().First(l => l.isActiveAndEnabled);
                capture = listener.gameObject.AddComponent<StarCapture>();
                capture.Begin(target, folder);
            }
            bool secondDay = false;
            IEnumerator Frame(int number)
            {
                yield return new WaitForEndOfFrame();
                if ((picnic && !secondDay) || !Directory.Exists(folder)) yield break;
                var texture = ReadTarget(target);
                File.WriteAllBytes($"{folder}/{width}x{height}-{number:00}.png", texture.EncodeToPNG());
                UnityEngine.Object.Destroy(texture);
            }
            IEnumerator Press(string name)
            {
                yield return WaitFor(() => Exists(name), name, 20);
                yield return null;
                var node = Find(name);
                var rect = (RectTransform)node.transform;
                Vector2 point = RectTransformUtility.WorldToScreenPoint(node.GetComponentInParent<GraphicRaycaster>().eventCamera,
                    rect.TransformPoint(rect.rect.center));
                capture?.Touch(point);
                ScreenPointer.Press(point, node).Release();
                yield return null;
            }
            yield return new WaitForSecondsRealtime(.8f);
            yield return Frame(1);
            for (int i = 0; !MergeGame.SchedulePrepared(session.Rules, session.State); i++)
            {
                Assert.Less(i, 200, "首日纯生产未能完成订单");
                var next = ProductionStepPicker.Next(session.Rules, session.State);
                Assert.IsTrue(next.HasValue, "没有可用生产操作");
                var step = next.Value;
                Assert.IsFalse(step.IsGm);
                if (step.Kind is MergeCommandType.Drag or MergeCommandType.TapEmitter or MergeCommandType.CollectResource)
                    capture?.Touch(CellCenter(step.A));
                yield return PlayStep(session, step);
            }
            Assert.IsFalse(session.State.DayRewardReady);
            int diamonds = session.State.Diamond;
            yield return WaitFor(() => Exists("m_btnStarEntry"), "筹备完成");
            yield return Frame(2);
            yield return new WaitForSecondsRealtime(.9f);
            yield return Press("m_btnStarEntry");
            yield return WaitFor(() => Exists("m_btnStarSkip"), "后台");
            if (full) yield return new WaitForSecondsRealtime(2.5f);
            yield return Frame(3);
            if (!full) yield return Press("m_btnStarSkip");
            yield return Press("m_btnTone1");
            yield return Frame(4);
            if (!full)
            {
                yield return Press("m_btnCrystal");
                yield return Press("m_btnStarSkip");
                yield return Press("m_btnStarExit");
                yield return WaitFor(() => !Exists("m_btnStarExit"), "退出取景");
                yield return Press("m_btnStarEntry");
                yield return WaitFor(() => Exists("m_btnShutter"), "快门前重开恢复取景");
                yield return Press("m_btnStarAlt");
            }
            int color = full ? 2 : height == 1920 ? 1 : 0;
            yield return Press("m_btnTone" + color);
            yield return new WaitForSecondsRealtime(.42f);
            yield return Press("m_btnStarAction");
            if (full)
            {
                yield return new WaitForSecondsRealtime(.72f);
                yield return Frame(5);
                int frame = 6;
                foreach (string shot in new[] { "intro", "solo", "duet", "live" })
                {
                    yield return WaitFor(() => Exists("m_imgCast") && Find("m_imgCast").GetComponent<Image>().sprite.name == "StarDebut_" + shot, shot);
                    yield return new WaitForSecondsRealtime(shot == "intro" ? 1.25f : .35f);
                    yield return Frame(frame++);
                }
            }
            else yield return Press("m_btnStarSkip");
            yield return WaitFor(() => Exists("m_btnShutter"), "取景");
            yield return new WaitForSecondsRealtime(.8f);
            yield return Frame(10);
            yield return Press("m_btnShutter");
            Assert.IsTrue(session.State.DayRewardReady);
            Assert.AreEqual(1, session.State.Day);
            Assert.AreEqual(diamonds, session.State.Diamond);
            var photo = session.State.Photos.Single();
            Assert.AreEqual(session.Rules.Schedules[1].Choices[color], photo.Choice);
            yield return new WaitForSecondsRealtime(.95f);
            yield return Frame(11);
            byte[] Photo() => ((Texture2D)Find("m_rimgPhotograph").GetComponent<RawImage>().texture).EncodeToPNG();
            byte[] original = Photo();
            if (!full)
            {
                yield return Press("m_btnStarExit");
                yield return WaitFor(() => !Exists("m_btnStarExit"), "关闭成片");
                yield return Reload();
                yield return WaitFor(() => Exists("m_rimgPhotograph"), "从未领取的照片恢复");
                Assert.IsTrue(original.SequenceEqual(Photo()));
            }
            yield return WaitFor(() => Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "显影完成");
            yield return Press("m_btnStarAction");
            yield return WaitFor(() => session.State.Day == 2, "第二天");
            yield return WaitForIdle();
            Assert.AreEqual(diamonds + session.Rules.Days[0].Rewards.Single(r => r.Type == RewardType.Diamond).Count, session.State.Diamond);
            Assert.AreEqual(photo, session.State.Photos.Single());
            Assert.IsFalse(MergeGame.HasPendingPhoto(session.State));
            AssertTopBar(session.State);
            if (picnic)
            {
                yield return Picnic();
                yield break;
            }
            yield return Frame(13);
            yield return Press("m_btnDay");
            yield return new WaitForSecondsRealtime(.7f);
            yield return Press("m_btnStarAlbum");
            yield return WaitFor(() => Exists("m_rimgThumb0"), "相册回看");
            yield return new WaitForSecondsRealtime(1);
            yield return Frame(12);
            Assert.IsTrue(Exists("m_imgStarLock1"));
            // 未到的日子有日程就显示明星日程表的标题，没有日程显示第几天（#436 删除日奖励表 AlbumTitle）。
            Assert.AreEqual(G.R(TbMergeScheduleConfig.DataMap[session.Rules.Schedules[2].Id].TitleTextId), Shown("m_textAlbumDay1"));
            yield return Press("m_btnStarNext");
            Assert.IsTrue(Exists("m_imgStarLock0"));
            Assert.IsFalse(session.Rules.Schedules.ContainsKey(7), "第 7 天没有日程");
            Assert.AreEqual(G.R(51000635, 7), Shown("m_textAlbumDay0"));
            yield return Press("m_btnStarPrev");
            yield return Press("m_btnAlbumSlot0");
            Assert.IsTrue(original.SequenceEqual(Photo()));
            yield return new WaitForSecondsRealtime(.75f);
            yield return Frame(14);
            yield return Press("m_btnStarAlt");
            yield return Press("m_btnStarAction");
            yield return new WaitForSecondsRealtime(.65f);

            IEnumerator Picnic()
            {
                var rule = session.Rules.Schedules[2];
                secondDay = true;
                yield return WaitForVisibleOrderRoles("第二日穿搭委托");
                yield return new WaitForSecondsRealtime(.95f);
                AssertOrderRoleIdentity(session, "第二日穿搭委托");
                yield return Frame(1);
                bool bag = false, top = false;
                for (int i = 0; !MergeGame.SchedulePrepared(session.Rules, session.State); i++)
                {
                    Assert.Less(i, 200, "第二日生产未完成");
                    var next = ProductionStepPicker.Next(session.Rules, session.State);
                    Assert.IsTrue(next.HasValue);
                    var step = next.Value;
                    Assert.IsFalse(step.IsGm);
                    if (step.Kind is MergeCommandType.Drag or MergeCommandType.TapEmitter or MergeCommandType.CollectResource)
                        capture?.Touch(CellCenter(step.A));
                    if (step.Kind == MergeCommandType.DeliverOrder)
                    {
                        int index = session.Rules.Days[1].OrderIds.ToList().IndexOf(step.A);
                        if (index == 0) { bag = true; yield return Frame(2); }
                        else { top = true; yield return Frame(3); }
                        capture?.Touch(ScreenCenter(Find(Find($"MergeOrder{index}"), "m_btnDeliver")));
                    }
                    yield return PlayStep(session, step);
                }
                Assert.IsTrue(bag && top);
                int gems = session.State.Diamond;
                var depot = session.State.RewardDepot.ToList();
                var rewards = session.Rules.Days[1].Rewards;
                foreach (var prize in rewards.Where(r => r.Type == RewardType.Piece))
                    depot.AddRange(Enumerable.Repeat(prize.PieceId, prize.Count));
                Assert.IsFalse(session.State.DayRewardReady);
                yield return WaitFor(() => Exists("m_btnStarEntry"), "穿搭齐备");
                yield return new WaitForSecondsRealtime(.8f);
                yield return Frame(4);
                yield return Press("m_btnStarEntry");
                yield return WaitFor(() => Exists("m_btnStarSkip"), "出门散心");
                if (full)
                {
                    yield return new WaitForSecondsRealtime(1.25f);
                    yield return Frame(5);
                    yield return new WaitForSecondsRealtime(3.35f);
                    yield return Frame(6);
                }
                else yield return Press("m_btnStarSkip");
                yield return WaitFor(() => Exists("m_btnGlasses"), "跳过只能到碰杯");
                if (!full)
                {
                    yield return Press("m_btnStarExit");
                    yield return WaitFor(() => !Exists("m_btnStarExit"), "离开取景");
                    yield return Press("m_btnStarEntry");
                    yield return WaitFor(() => Exists("m_btnGlasses"), "重开停在碰杯");
                }
                yield return new WaitForSecondsRealtime(1.25f);
                yield return Frame(7);
                string hit = full ? "m_btnStarAction" : "m_btnGlasses";
                var other = Find(full ? "m_btnGlasses" : "m_btnStarAction").GetComponent<Button>();
                yield return Press(hit);
                Assert.IsFalse(other.gameObject.activeInHierarchy, "同一帧关闭另一个入口");
                if (!full) other.onClick.Invoke();
                yield return new WaitForSecondsRealtime(.48f);
                yield return Frame(8);
                yield return WaitFor(() => MergeGame.HasPendingPhoto(session.State), "碰杯完成");
                Assert.AreEqual(2, session.State.Day);
                Assert.AreEqual(2, session.State.Photos.Count);
                Assert.AreEqual(rule.Choices.Single(), session.State.Photos[1].Choice);
                Assert.AreEqual(gems, session.State.Diamond);
                yield return new WaitForSecondsRealtime(.45f);
                yield return Frame(9);
                var picnicPhoto = Photo();
                yield return new WaitForSecondsRealtime(.92f);
                yield return Frame(10);
                if (!full)
                {
                    yield return Press("m_btnStarExit");
                    yield return WaitFor(() => !Exists("m_btnStarExit"), "离开待领");
                    yield return Reload();
                    yield return WaitFor(() => Exists("m_rimgPhotograph"), "重登恢复待领");
                    Assert.IsTrue(picnicPhoto.SequenceEqual(Photo()));
                }
                yield return Press("m_btnStarAlt");
                yield return WaitFor(() => Exists("m_rimgThumb1"), "预览生活照");
                yield return new WaitForSecondsRealtime(.8f);
                yield return Frame(11);
                yield return Press("m_btnAlbumSlot0");
                Assert.IsTrue(original.SequenceEqual(Photo()), "首日应援色一致");
                yield return new WaitForSecondsRealtime(.75f);
                yield return Frame(14);
                yield return Press("m_btnStarAlt");
                yield return Press("m_btnStarAction");
                Assert.IsTrue(picnicPhoto.SequenceEqual(Photo()), "从首演返回生活照");
                yield return WaitFor(() => Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "可以领取");
                yield return Press("m_btnStarAction");
                yield return WaitFor(() => session.State.Day == 3, "正式进入第三日");
                yield return WaitForIdle();
                yield return WaitForVisibleOrderRoles("第三日订单");
                yield return new WaitForSecondsRealtime(1.1f);
                AssertOrderRoleIdentity(session, "第三日订单");
                yield return Frame(12);
                if (!full)
                {
                    yield return Reload();
                    yield return WaitForIdle();
                    Assert.IsTrue(session.TrySubmit(MergeCommand.ClaimScheduleReward(2, rule.Id), out var rejection));
                    Assert.AreEqual(MergeRejection.DayRewardNotReady, rejection);
                }
                Assert.AreEqual(gems + rewards.Single(r => r.Type == RewardType.Diamond).Count, session.State.Diamond);
                CollectionAssert.AreEqual(depot, session.State.RewardDepot);
                Assert.AreEqual(3, session.State.Day);
                Assert.IsFalse(MergeGame.HasPendingPhoto(session.State));
                AssertOrderBar(session);
                yield return Press("m_btnDay");
                yield return new WaitForSecondsRealtime(.7f);
                yield return Press("m_btnStarAlbum");
                yield return WaitFor(() => Exists("m_rimgThumb1"), "已领取的两张照片");
                yield return new WaitForSecondsRealtime(.8f);
                yield return Frame(13);
                yield return Press("m_btnAlbumSlot1");
                Assert.IsTrue(picnicPhoto.SequenceEqual(Photo()));
                yield return new WaitForSecondsRealtime(.85f);
                yield return Frame(15);
                yield return Press("m_btnStarAlt");
                yield return Press("m_btnStarAction");
                yield return new WaitForSecondsRealtime(.85f);
                CollectionAssert.AreEqual(depot, session.State.RewardDepot);
            }

            IEnumerator Reload()
            {
                yield return Click(Find("m_btnSave"));
                yield return WaitFor(() => File.Exists(slot), "独立存档");
                GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
                yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘");
                session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
                s_sessionField.SetValue(null, session);
                s_sessionType.GetMethod("Load").Invoke(session, null);
                GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                yield return WaitFor(() => Exists("MergeCell0"), "真实存档重新打开");
            }
        }
        finally
        {
            if (capture != null) capture.Finish();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            if (File.Exists(slot)) File.Delete(slot);
            for (int i = 0; i < cameras.Length; i++) if (cameras[i] != null) cameras[i].targetTexture = originals[i];
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
    }
}
