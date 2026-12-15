using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    const string CampaignFolder = StarCapture.Folder + ".Day04";

    [UnityTest]
    public IEnumerator CampaignThroughRealBoard() => Run(CampaignSteps(1080,2400,1));

    [UnityTest]
    public IEnumerator CampaignShortScreen() => Run(CampaignSteps(1080,1920,0));

    [UnityTest]
    public IEnumerator CampaignTallScreen() => Run(CampaignSteps(1220,2656,2));

    // 离线录制、联机回归都走真实界面。预备阶段的签名使用与第三日相同的自绘三笔。
    internal sealed class CampaignRoute
    {
        public IMergeBoardSession Session;
        public StarCapture Capture;
        public Func<int,IEnumerator> SaveFrame;
        public SchedulePhoto[] Previous;
        public byte[][] Earlier = new byte[3][];
        public int BeforeDiamonds;
        public int[] BeforeDepot;
        public int FreeClaims;

        public IEnumerator Press(string name)
        {
            yield return WaitFor(() => Exists(name), name, 30);
            yield return null;
            var node = Find(name);
            var center = ScreenCenter(node);
            Capture?.Touch(center);
            ScreenPointer.Press(center, node).Release();
            yield return null;
        }

        public IEnumerator Frame(int n)
        {
            if (SaveFrame != null) yield return SaveFrame(n);
        }

        public IEnumerator ReachFourth()
        {
            for (int i = 0; Session.State.Day < 4; i++)
            {
                Assert.Less(i, 500);
                int day = Session.State.Day;
                var next = ProductionStepPicker.Next(Session.Rules, Session.Project());
                Assert.IsTrue(next.HasValue);
                var step = next.Value;
                Assert.IsFalse(step.IsGm);
                if (step.Kind == MergeCommandType.RecordSchedulePhoto && day == 1)
                    step = MergeCommand.RecordSchedulePhoto(day, step.B, Session.Rules.Schedules[day].Choices.Last());
                if (step.Kind == MergeCommandType.RecordSchedulePhoto && day == 3)
                {
                    yield return Press("m_btnStarEntry");
                    yield return Press("m_btnStarSkip");
                    yield return WaitFor(() => Exists("m_rectSigning"), "签名区");
                    yield return null;
                    for (int line = 0; line < 3; line++) yield return DrawSigningMark(line);
                    yield return Press("m_btnStarAction");
                    yield return Press("m_btnShutter");
                    Assert.IsFalse(Session.State.Photos[2].Ink.IsFlower);
                }
                else yield return PlayStep(Session,step);
                if (step.Kind == MergeCommandType.RecordSchedulePhoto)
                    Earlier[day-1] = SignedImage();
            }
            yield return WaitForIdle();
            yield return WaitForVisibleOrderRoles("品牌快闪订单");
            Previous = Session.State.Photos.ToArray();
            Assert.AreEqual(3,Previous.Length);
            Assert.AreEqual(Session.Rules.Schedules[1].Choices.Last(), Previous[0].Choice);
            CollectionAssert.AreEqual(new[] {0,0,1},Previous[2].Ink.Unpack().Select(s => s.Side));
        }

        IEnumerator FreeStamina()
        {
            var state = Session.Project();
            var offer = MergeGame.StaminaOffer(Session.Rules,state);
            Assert.IsTrue(offer.Free && offer.Price == 0, "仅允许走免费报价");
            Assert.AreEqual(0,FreeClaims);
            int emitter = ProductionStepPicker.FirstManualEmitter(Session.Rules,state);
            Assert.GreaterOrEqual(emitter,0);
            Capture?.Touch(CellCenter(emitter));
            yield return Tap(emitter);
            if (!Exists("m_btnBuyStamina")) yield return Tap(emitter);
            yield return WaitFor(() => Exists("m_btnBuyStamina") && PlayingAnimations().Length == 0, "免费体力入口");
            Assert.IsTrue(MergeGame.StaminaOffer(Session.Rules,Session.Project()).Free);
            yield return Frame(14);
            yield return Press("m_btnBuyStamina");
            yield return WaitForPresentation(Session);
            yield return WaitForIdle();
            Assert.AreEqual(state.Diamond,Session.State.Diamond);
            Assert.AreEqual(state.StaminaFreeUsed+1,Session.State.StaminaFreeUsed);
            FreeClaims++;
        }

        public IEnumerator Orders()
        {
            yield return new WaitForSecondsRealtime(.9f);
            yield return Frame(1);
            var rules = Session.Rules;
            var ids = rules.Days[3].OrderIds;
            int earned = 0, deliveries = 0;
            for (int i = 0; !MergeGame.SchedulePrepared(rules,Session.State); i++)
            {
                Assert.Less(i,300);
                var state = Session.Project();
                var next = ProductionStepPicker.Next(rules,state);
                if (!next.HasValue && state.Stamina < rules.Settings.EmitterStaminaCost)
                {
                    yield return FreeStamina();
                    continue;
                }
                Assert.IsTrue(next.HasValue, "第四日没有可用的正式生产操作");
                var step = next.Value;
                Assert.IsFalse(step.IsGm);
                if (step.Kind is MergeCommandType.Drag or MergeCommandType.TapEmitter or MergeCommandType.CollectResource)
                    Capture?.Touch(CellCenter(step.A));
                int gold = state.Gold;
                if (step.Kind == MergeCommandType.DeliverOrder)
                {
                    int index = ids.ToList().IndexOf(step.A);
                    if (index == 2)
                    {
                        yield return new WaitForSecondsRealtime(.5f);
                        yield return Frame(2);
                    }
                    var button = Find(Find($"MergeOrder{index}"), "m_btnDeliver");
                    if (Capture != null) Capture.Touch(ScreenCenter(button));
                    deliveries++;
                }
                yield return PlayStep(Session,step);
                if (step.Kind == MergeCommandType.DeliverOrder) earned += Session.State.Gold - gold;
            }
            Assert.AreEqual(ids.Count,deliveries);
            Assert.AreEqual(ids.Sum(id => rules.Orders[id].Rewards.Where(r => r.Type == RewardType.Gold).Sum(r => r.Count)),earned);
            Assert.AreEqual(1,FreeClaims);
            Assert.IsFalse(Session.State.DayRewardReady);
            BeforeDiamonds = Session.State.Diamond;
            BeforeDepot = Session.State.RewardDepot.ToArray();
            yield return WaitFor(() => Exists("m_btnStarEntry"),"新品准备就绪");
            for (int i = 0; i < ids.Count; i++)
            {
                int id = rules.Orders[ids[i]].Requirements[0].PieceId;
                Assert.AreEqual(TbMergePieceConfig.DataMap[id].Icon,Find("m_imgPrepared"+i).GetComponent<Image>().sprite.name);
            }
            yield return new WaitForSecondsRealtime(.85f);
            yield return Frame(3);
        }

        public IEnumerator Start(bool full)
        {
            yield return Press("m_btnStarEntry");
            yield return WaitFor(() => Exists("m_btnStarSkip"),"快闪店");
            if (full)
            {
                yield return new WaitForSecondsRealtime(1.3f);
                yield return Frame(4);
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Frame(15);
            }
            else yield return Press("m_btnStarSkip");
            yield return WaitFor(() => Exists("m_btnTone0"),"进入试色");
            yield return new WaitForSecondsRealtime(.75f);
        }

        public IEnumerator Spray(bool pump)
        {
            yield return WaitFor(() => Exists("m_btnPump"),"喷头可点");
            yield return Press(pump ? "m_btnPump" : "m_btnStarAction");
            Assert.IsFalse(Exists("m_btnPump") || Exists("m_btnStarAction") || Exists("m_btnShutter"));
            yield return new WaitForSecondsRealtime(.53f);
            yield return Frame(7);
            yield return WaitFor(() => Exists("m_btnShutter"),"香雾散开后取景");
            yield return new WaitForSecondsRealtime(.7f);
        }

        public IEnumerator Retest(int shade)
        {
            yield return Press("m_btnStarAlt");
            yield return Press("m_btnTone"+shade);
            yield return new WaitForSecondsRealtime(.45f);
            yield return Press("m_btnStarAction");
            Assert.IsTrue(Exists("m_btnPump"));
            Assert.IsFalse(Exists("m_btnShutter"));
        }

        public void CheckRewards()
        {
            Assert.AreEqual(5,Session.State.Day);
            var rewards = Session.Rules.Days[3].Rewards;
            Assert.AreEqual(BeforeDiamonds+rewards.Single(r => r.Type == RewardType.Diamond).Count,Session.State.Diamond);
            var pieces = rewards.Where(r=>r.Type==RewardType.Piece).SelectMany(r=>Enumerable.Repeat(r.PieceId,r.Count));
            CollectionAssert.AreEqual(BeforeDepot.Concat(pieces),Session.State.RewardDepot);
            Assert.AreEqual(4,Session.State.Photos.Count);
            Assert.IsFalse(MergeGame.HasPendingPhoto(Session.State));
            CollectionAssert.AreEqual(Previous,Session.State.Photos.Take(3));
            AssertOrderBar(Session);
        }

        public IEnumerator Album(byte[] preview)
        {
            yield return Press("m_btnDay");
            yield return new WaitForSecondsRealtime(.65f);
            yield return Press("m_btnStarAlbum");
            yield return WaitFor(() => Exists("m_rimgThumb3"),"四日相册");
            yield return new WaitForSecondsRealtime(.85f);
            yield return Frame(11);
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(Earlier[i].SequenceEqual(SignedImage("m_rimgThumb"+i)), $"NO.00{i+1} 缩略图未改变");
            Assert.IsTrue(preview.SequenceEqual(SignedImage("m_rimgThumb3")));
            foreach (int i in new[]{0,2})
            {
                yield return Press("m_btnAlbumSlot"+i);
                Assert.IsTrue(Earlier[i].SequenceEqual(SignedImage()));
                yield return new WaitForSecondsRealtime(.75f);
                yield return Frame(i == 0 ? 16 : 17);
                yield return Press("m_btnStarAlt");
            }
            yield return Press("m_btnAlbumSlot3");
            Assert.IsTrue(preview.SequenceEqual(SignedImage()));
            yield return new WaitForSecondsRealtime(.8f);
            yield return Frame(12);
        }
    }

    [UnityTest, Explicit("不录屏，采集四日连续生产和相册反复开关的帧耗与资源占用")]
    public IEnumerator FourDayAlbumPerformance() => Run(CampaignSteps(1080,2400,1,true));

    // 每个渲染帧只记一次。按阶段输出，避免相册导出 PNG 的验证开销混入计时。
    sealed class ScheduleSample
    {
        readonly System.Collections.Generic.List<float> frames = new(2048);
        readonly System.Collections.Generic.List<string> rows = new();
        int last, collections;
        long peak;
        double start;
        string phase;

        public void Frame()
        {
            if (phase == null || last == Time.frameCount) return;
            last = Time.frameCount;
            frames.Add(Time.unscaledDeltaTime * 1000);
            peak = Math.Max(peak, Profiler.GetTotalAllocatedMemoryLong());
        }

        public void Mark(string next = null)
        {
            if (phase != null)
            {
                var elapsed = (Time.realtimeSinceStartupAsDouble - start) * 1000;
                int gc = GC.CollectionCount(0) - collections;
                frames.Sort();
                Assert.IsNotEmpty(frames, phase);
                int audio = UnityEngine.Object.FindObjectsOfType<AudioSource>().Count(a => a.isPlaying);
                rows.Add(FormattableString.Invariant($"{phase},{frames.Count},{elapsed:F1},{frames.Average():F2},{frames[(frames.Count-1)*95/100]:F2},{frames.Last():F2},{peak},{Profiler.GetTotalAllocatedMemoryLong()},{Profiler.GetMonoUsedSizeLong()},{gc},{Texture.currentTextureMemory},{SceneOrderRoles().Length},{audio}"));
            }
            phase = next;
            frames.Clear();
            peak = 0;
            collections = GC.CollectionCount(0);
            start = Time.realtimeSinceStartupAsDouble;
        }

        public void Save()
        {
            rows.Insert(0,"phase,frames,elapsedMs,meanMs,p95Ms,maxMs,peakBytes,allocatedBytes,monoBytes,gc0,textureBytes,roles,playingAudio");
            File.WriteAllLines("Library/StarSchedulePerformance.csv", rows);
        }
    }

    static IEnumerator RepeatAlbum(CampaignRoute route, ScheduleSample sample)
    {
        for (int r = 1; r <= 3; r++)
        {
            yield return route.Press("m_btnDay");
            yield return new WaitForSecondsRealtime(.65f);
            sample.Mark($"open-{r}");
            yield return route.Press("m_btnStarAlbum");
            yield return WaitFor(() => Exists("m_rimgThumb3"),"四张已入册");
            yield return null;
            sample.Mark($"grid-{r}");
            yield return new WaitForSecondsRealtime(1);
            sample.Mark($"zoom-{r}");
            yield return route.Press("m_btnAlbumSlot0");
            yield return null;
            sample.Mark($"back-{r}");
            yield return route.Press("m_btnStarAlt");
            yield return null;
            sample.Mark($"page-{r}");
            yield return route.Press("m_btnStarNext");
            Assert.IsTrue(Exists("m_imgStarLock0"));
            yield return route.Press("m_btnStarPrev");
            yield return null;
            sample.Mark();
            var textures = Enumerable.Range(0,4).Select(i => Find("m_rimgThumb"+i).GetComponent<RawImage>().texture).ToArray();
            Assert.IsTrue(textures.All(t => t != null));
            Assert.IsTrue(route.Earlier[0].SequenceEqual(SignedImage("m_rimgThumb0")));
            Assert.IsTrue(route.Earlier[2].SequenceEqual(SignedImage("m_rimgThumb2")));
            yield return route.Press("m_btnStarAction");
            yield return WaitFor(() => !Exists("m_btnStarExit"),"关闭相册");
            yield return new WaitForSecondsRealtime(.65f);
            Assert.IsTrue(textures.All(t => t == null),"关窗后相册纹理应销毁");
            sample.Mark($"closed-{r}");
            yield return new WaitForSecondsRealtime(1);
            sample.Mark();
            route.CheckRewards();
        }
    }

    static IEnumerator CampaignSteps(int width, int height, int selected, bool measure = false)
    {
        bool full = width == 1080 && height == 2400;
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        string slot = Path.Combine(Application.temporaryCachePath,$"campaign-{Guid.NewGuid():N}.save");
        string export = slot+".photos";
        var target = new RenderTexture(width,height,24);
        var cameras = Camera.allCameras;
        var originals = cameras.Select(c=>c.targetTexture).ToArray();
        float scale = Time.timeScale;
        var route = new CampaignRoute();
        var sample = measure ? new ScheduleSample() : null;
        try
        {
            if (measure)
            {
                Assert.IsFalse(Directory.Exists(CampaignFolder),"性能采样不可同时录屏");
                Canvas.willRenderCanvases += sample.Frame;
            }
            StarScheduleUI.ExportDirectoryForTests = export;
            foreach (var camera in cameras) camera.targetTexture = target;
            yield return null;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType,slot,null);
            s_sessionField.SetValue(null,session);
            route.Session = session;
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            if (measure)
            {
                yield return WaitForIdle();
                sample.Mark("initial");
                yield return new WaitForSecondsRealtime(3);
                sample.Mark();
            }
            Time.timeScale = 4;
            yield return route.ReachFourth();
            if (full) Time.timeScale = scale;
            if (full && Directory.Exists(CampaignFolder))
            {
                var listener = UnityEngine.Object.FindObjectsOfType<AudioListener>().First(l=>l.isActiveAndEnabled);
                route.Capture = listener.gameObject.AddComponent<StarCapture>();
                route.Capture.Begin(target,CampaignFolder);
            }
            IEnumerator Frame(int n)
            {
                yield return new WaitForEndOfFrame();
                if (!Directory.Exists(CampaignFolder)) yield break;
                var texture = ReadTarget(target);
                File.WriteAllBytes($"{CampaignFolder}/{width}x{height}-{n:00}.png",texture.EncodeToPNG());
                UnityEngine.Object.Destroy(texture);
            }
            route.SaveFrame = Frame;
            yield return route.Orders();
            sample?.Mark("show");
            yield return route.Start(full);
            var swatches = new Color32[3];
            for (int i=0;i<3;i++)
            {
                yield return route.Press("m_btnTone"+i);
                yield return new WaitForSecondsRealtime(.48f);
                var mirror = (Texture2D)Find("m_rimgMirror").GetComponent<RawImage>().texture;
                swatches[i] = mirror.GetPixel(520,mirror.height-1-795);
                yield return Frame(18+i);
            }
            Assert.AreEqual(3,swatches.Distinct().Count());
            yield return route.Press("m_btnStarAction");
            yield return route.Retest((selected+1)%3);
            yield return route.Spray(false);
            sample?.Mark();
            var first = SignedImage("m_rimgSelfie");
            yield return route.Press("m_btnStarAlt");
            yield return route.Press("m_btnTone"+selected);
            yield return new WaitForSecondsRealtime(.7f);
            var final = (Texture2D)Find("m_rimgMirror").GetComponent<RawImage>().texture;
            Assert.AreEqual(swatches[selected], (Color32)final.GetPixel(520,final.height-1-795));
            yield return Frame(5);
            yield return route.Press("m_btnStarAction");
            Assert.IsFalse(Exists("m_btnShutter"),"改色后必须重新试香");
            if (!full)
            {
                yield return route.Press("m_btnStarExit");
                yield return WaitFor(()=>!Exists("m_btnStarExit"),"退出试香台");
                yield return route.Press("m_btnStarEntry");
                yield return WaitFor(()=>Exists("m_btnPump"),"恢复试香台");
            }
            yield return new WaitForSecondsRealtime(.75f);
            yield return Frame(6);
            yield return route.Spray(true);
            var preview = SignedImage("m_rimgSelfie");
            Assert.IsFalse(first.SequenceEqual(preview),"改色已反映到成片");
            yield return Frame(8);
            if (!full)
            {
                yield return route.Press("m_btnStarExit");
                yield return WaitFor(()=>!Exists("m_btnStarExit"),"退出取景");
                yield return route.Press("m_btnStarEntry");
                yield return WaitFor(()=>Exists("m_btnShutter"),"恢复取景");
                Assert.IsTrue(preview.SequenceEqual(SignedImage("m_rimgSelfie")));
            }
            var rule = session.Rules.Schedules[4];
            var doubleTap = Find("m_btnShutter").GetComponent<Button>();
            yield return route.Press(full ? "m_btnStarAction" : "m_btnShutter");
            doubleTap.onClick.Invoke();
            Assert.AreEqual(4,session.State.Day);
            Assert.AreEqual(4,session.State.Photos.Count);
            Assert.IsTrue(MergeGame.HasPendingPhoto(session.State));
            Assert.AreEqual(rule.Choices[selected],session.State.Photos[3].Choice);
            Assert.AreEqual(route.BeforeDiamonds,session.State.Diamond);
            Assert.IsTrue(preview.SequenceEqual(SignedImage()));
            yield return new WaitForSecondsRealtime(.49f);
            yield return Frame(9);
            yield return new WaitForSecondsRealtime(.95f);
            yield return Frame(10);
            yield return route.Press("m_btnStarAction");
            yield return WaitFor(()=>session.State.Day==5,"进入第五日");
            yield return WaitForIdle();
            yield return WaitForVisibleOrderRoles("第五日订单");
            yield return new WaitForSecondsRealtime(.85f);
            route.CheckRewards();
            yield return Frame(13);
            if (measure) yield return RepeatAlbum(route,sample);
            yield return route.Album(preview);
            yield return route.Press("m_btnStarAction");
            var saved = File.ReadAllBytes(Directory.GetFiles(export,"*.png").Single());
            Assert.IsTrue(preview.SequenceEqual(saved));
            if (Directory.Exists(CampaignFolder))
                File.WriteAllBytes($"{CampaignFolder}/{width}x{height}-21.png",saved);
            yield return new WaitForSecondsRealtime(.75f);
            yield return route.Press("m_btnStarAlt");
            yield return route.Press("m_btnStarAction");
            yield return new WaitForSecondsRealtime(.65f);
            route.CheckRewards();
        }
        finally
        {
            if (measure)
            {
                Canvas.willRenderCanvases -= sample.Frame;
                sample.Save();
            }
            StarScheduleUI.ExportDirectoryForTests = null;
            if (route.Capture != null) route.Capture.Finish();
            Time.timeScale = scale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null,previous);
            if (File.Exists(slot)) File.Delete(slot);
            if (Directory.Exists(export))
            {
                foreach (var file in Directory.GetFiles(export,"*.png")) File.Delete(file);
                Directory.Delete(export);
            }
            for(int i=0;i<cameras.Length;i++) if(cameras[i]!=null) cameras[i].targetTexture=originals[i];
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
    }
}
