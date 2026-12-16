using System;
using System.IO;
using System.Linq;
using System.Threading;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    internal sealed class StarScheduleData
    {
        public MergeBoardViewLogic Board;
        public bool Album;
        public StarScheduleDraft Draft;
        public Action<Vector3[]> Origins;
        public CancellationToken Life;
    }

    public partial class StarScheduleUI
    {
        readonly MergeIconCache m_assets = new();
        StarScheduleData m_data;
        IMergeBoardSession Session => m_data.Board.Session;
        MergeScheduleConfig m_row;
        MergeShotConfig[] m_shots;
        StarLights m_rig, m_audience;
        // 画面实际可见范围，单位为 1080 × 2400 设计坐标。按钮仍在安全构图内。
        Vector2 m_windowSize, m_viewSize, m_sceneOrigin;
        Color[] m_tones, m_lights;
        AudioSourceAgent m_music, m_sound, m_clink;
        int m_musicId;
        Texture2D m_photo;
        int m_choice, m_albumSchedule;
        string m_stage;
        MergeShotConfig m_current;
        bool m_shimmer;
        float m_seconds, m_clock, m_flash;
        bool m_closed, m_submitting;
        int m_day;
        bool Pending => Session.PendingCount != 0;
        MergeShotConfig Shot(string stage) => m_shots.First(s => s.Stage == stage);

        protected override bool NeedTweenPop => false;
        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            m_data = (StarScheduleData)UserData;
            if (m_data.Life.IsCancellationRequested) { Close(); return; }
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = rectTransform.offsetMax = Vector2.zero;
            var area = Screen.safeArea;
            m_btnStarExit.transform.localPosition += Vector3.down * Mathf.Max(0, (Screen.height - area.yMax) * 2400 / Screen.height - 54);
            m_btnStarSkip.transform.localPosition = new Vector3(412, m_btnStarExit.transform.localPosition.y);
            m_rig = m_goLightRig.AddComponent<StarLights>();
            m_audience = m_goAudience.AddComponent<StarLights>();
            m_rig.raycastTarget = m_audience.raycastTarget = false;
            FitViewport();
            m_textStarExit.text = "×";
            m_textStarSkip.text = G.R(51000604);
            m_textStarPrev.text = G.R(51000625);
            m_textStarNext.text = G.R(51000626);
            m_textStamp.transform.localRotation = Quaternion.Euler(0, 0, 10);
            m_day = Session.State.Day;
            int last = Session.State.Photos.Count - 1;
            if (m_data.Album)
            {
                if (MergeGame.HasPendingPhoto(Session.State)) last--;
                if (last < 0) { Close(); return; }
                Load(Session.State.Photos[last].ScheduleId);
                Grid((Session.State.Photos[last].Day - 1) / PageSize);
                return;
            }
            if (!MergeGame.SchedulePrepared(Session.Rules, Session.State)) { Close(); return; }
            Load(Session.Rules.Schedules[m_day].Id);
            m_data.Draft.Bind(Session, m_row);
            if (MergeGame.HasPendingPhoto(Session.State))
            {
                m_data.Draft.Clear();
                Result(Session.State.Photos[last], false);
            }
            else if (m_data.Draft.Resume(m_row, out m_choice, out var camera))
            {
                Music(m_shots[0].Music);
                m_ink = m_data.Draft.Ink;
                Enter(m_row.Template switch
                {
                    "Signing" => camera && m_ink != null ? "Selfie" : "Sign",
                    "Toast" => "Toast",
                    "Campaign" => camera ? "Campaign" : m_data.Draft.AtBottle ? "Bottle" : "Fitting",
                    _ => camera ? "Camera" : "Choose"
                });
            }
            else
                Enter(m_shots[0].Stage);
        }

        void FitViewport()
        {
            m_windowSize = rectTransform.rect.size;
            float scale = Mathf.Min(m_windowSize.x / 1080f, m_windowSize.y / 2400f);
            m_rectStarFrame.localScale = new Vector3(scale, scale, 1);
            m_viewSize = m_windowSize / scale;
            m_imgStarCover.rectTransform.sizeDelta = m_windowSize;
            m_imgStarFlash.rectTransform.sizeDelta = m_viewSize;
            m_audience.rectTransform.sizeDelta = m_viewSize;
        }

        // 角色对话和全屏背景在运镜中也要盖住最远的屏边。保留原比例，不拉伸人物。
        void FrameImage(Image image, float x, float y, float width)
        {
            var offset = new Vector2(x - 540, 1200 - y);
            var size = image.sprite.rect.size;
            var ratio = Mathf.Max((m_viewSize.x + 2 * Mathf.Abs(offset.x)) / size.x,
                (m_viewSize.y + 2 * Mathf.Abs(offset.y)) / size.y);
            image.rectTransform.sizeDelta = size * Mathf.Max(width / size.x, ratio);
            image.rectTransform.anchoredPosition = offset;
        }

        // 道具按设计坐标放置。绕星星或喷头放大，让点击点与叠加光效仍对准原画。
        void FitScene()
        {
            if (m_stage is "Choose" or "Ignite" or "Sign" or "Flower" or "Bottle" or "Mist")
            {
                Vector2 focus = m_stage switch
                {
                    "Choose" or "Ignite" => new Vector2(0, 647),
                    "Bottle" or "Mist" => new Vector2(-42, 213),
                    _ => Vector2.zero
                };
                var margin = new Vector2(Mathf.Abs(focus.x), Mathf.Abs(focus.y));
                var design = new Vector2(1080, 2400);
                float shake = m_stage is "Bottle" or "Mist" ? 6f : 0f;
                float zoom = Mathf.Max((m_viewSize.x - 2 * margin.x) / (design.x - 2 * margin.x),
                    (m_viewSize.y + 2 * shake - 2 * margin.y) / (design.y - 2 * margin.y));
                m_imgScene.rectTransform.sizeDelta = design * zoom;
                m_sceneOrigin = focus * (1 - zoom);
                m_imgScene.rectTransform.anchoredPosition = m_sceneOrigin;
                if (m_stage is "Sign" or "Flower")
                    m_rectSigning.localScale = new Vector3(zoom, zoom, 1);
                return;
            }
            FrameImage(m_imgScene, 540, 1200, 1080);
        }

        void Load(int id)
        {
            m_row = TbMergeScheduleConfig.DataMap[id];
            m_textStamp.text = G.R(m_row.Stamp);
            m_shots = TbMergeShotConfig.DataList.Where(s => s.ScheduleId == id).OrderBy(s => s.Id).ToArray();
            m_tones = m_row.Tones.Select(StarPhotoComposer.Hue).ToArray();
            m_lights = m_row.Lights.Select(StarPhotoComposer.Hue).ToArray();
        }

        void Music(int id)
        {
            if (id == 0 || id == m_musicId) return;
            m_music?.Stop();
            m_musicId = id;
            m_music = SoundConfigMgr.Instance.Play(id, DGame.AudioType.Music, false, false);
            if (m_music != null) m_music.IsLoop = true;
        }

        void Sound(int id)
        {
            m_sound?.Stop();
            m_sound = id == 0 ? null : SoundConfigMgr.Instance.Play(id, DGame.AudioType.UISound, false, false);
        }

        void Enter(string stage)
        {
            m_imgDiaryCollected.rectTransform.DOKill();
            m_imgDiaryCollected.gameObject.SetActive(false);
            m_stage = stage;
            m_seconds = 0;
            var shot = m_current = Shot(stage is "Album" or "Grid" ? "Result" : stage);
            m_goStarGrid.SetActive(stage == "Grid");
            Music(stage == "Camera" ? Shot("Result").Music : shot.Music);
            m_shimmer = false;
            Sound(stage switch
            {
                "Grid" => 1100062,
                "Album" => 1100208,
                "Result" => 0,
                "Cheers" => 0,
                "Choose" => 1100209,
                _ => shot.Sound
            });
            if (stage == "Cheers")
            {
                // 杯音的尾韵和快门叠播，快门不会截断碰杯。
                m_clink?.Stop();
                m_clink = SoundConfigMgr.Instance.Play(shot.Sound, DGame.AudioType.UISound, false, false);
            }
            if (stage is "Choose" or "Camera")
                m_data.Draft.Remember(m_row.Choices[m_choice], stage == "Camera");
            bool backstage = stage == "Backstage", choose = stage == "Choose", camera = stage == "Camera";
            bool wings = choose || stage == "Ignite", print = stage is "Album" or "Result" or "Grid";
            bool concert = m_row.Template == "Concert" && !wings && !backstage && !print && !camera;
            bool glasses = stage is "Toast" or "Clink" or "Cheers";
            var bg = IsCampaign ? (stage is "Bottle" or "Mist" or "Reveal" ? shot : Shot("Shop")) :
                IsSigning ? (stage is "Sign" or "Flower" ? shot : Shot("Terrace")) :
                IsPicnic ? (stage == "Closet" ? shot : Shot("Cafe")) :
                backstage ? shot : wings ? Shot("Choose") : Shot("Stage");
            m_imgScene.sprite = m_assets.Get(bg.Image);
            m_imgStarCover.sprite = wings || backstage ? null : m_imgScene.sprite;
            m_imgStarCover.color = wings || backstage ? new Color(.07f, .045f, .16f) : new Color(.3f, .22f, .4f);
            m_imgCast.color = stage == "Intro" ? Color.clear : Color.white;
            m_rimgVocal.gameObject.SetActive(stage == "Intro");
            m_rimgLeft.gameObject.SetActive(stage == "Intro" || glasses);
            m_rimgRight.gameObject.SetActive(stage == "Intro" || glasses);
            m_btnGlasses.gameObject.SetActive(stage == "Toast");
            m_imgScene.color = print ? new Color(.37f, .28f, .48f) : Color.white;
            m_imgScene.rectTransform.localScale = Vector3.one;
            m_imgCast.gameObject.SetActive(!IsCampaign && (IsSigning ? stage == "Fan" : IsPicnic ? stage == "Chat" : !wings && !print));
            if (m_imgCast.gameObject.activeSelf)
                m_imgCast.sprite = m_assets.Get(backstage ? Shot("Huddle").Image : shot.Image);
            if (m_imgScene.sprite == null || m_imgCast.gameObject.activeSelf && m_imgCast.sprite == null)
            {
                m_textSceneTitle.text = G.R(51000629);
                m_stage = null;
                return;
            }
            m_textSceneTitle.text = stage switch
            {
                "Backstage" => G.R(51000619),
                "Choose" => G.R(51000605),
                "Intro" => G.R(m_row.Title),
                "Camera" => G.R(51000608),
                "Album" => G.R(51000613),
                "Result" => G.R(m_row.Success),
                _ => ""
            };
            m_textSceneCaption.text = backstage ? G.R(51000630) : stage == "Intro" ? G.R(51000631) : "";
            m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * (backstage || stage == "Intro" ? 1050 : 840);
            m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * (choose ? 1060 : 925);
            m_textSceneLine.text = backstage ? G.R(51000617) : stage == "Result" ? G.R(m_row.PrizeTitle) : "";
            m_textSceneLine.rectTransform.anchoredPosition = Vector2.down * (print ? 320 : 810);
            m_textSceneNote.text = choose ? G.R(51000607) : "";
            m_textSceneNote.rectTransform.anchoredPosition = Vector2.down * (choose ? 1070 : 960);
            m_btnStarSkip.gameObject.SetActive(backstage || concert);
            m_btnStarAction.gameObject.SetActive(choose || camera || print);
            m_btnStarAction.transform.localPosition = Vector3.down * (print ? 720 : camera ? 818 : 896);
            m_textStarAction.text = G.R(choose ? 51000606 : camera ? 51000609 : stage == "Result" ? m_row.Collect : 51000615);
            m_btnStarAlt.gameObject.SetActive((camera || print) && stage != "Grid");
            m_textStarAlt.text = G.R(camera ? 51000610 : stage == "Result" ? 51000613 : 51000614);
            m_btnCrystal.gameObject.SetActive(choose);
            m_btnShutter.gameObject.SetActive(camera);
            m_btnStarPrev.gameObject.SetActive(false);
            m_btnStarNext.gameObject.SetActive(false);
            m_imgPrint.gameObject.SetActive(print && stage != "Grid");
            void Option(Button button, Text label, int i)
            {
                bool visible = choose || stage == "Fitting";
                button.gameObject.SetActive(visible);
                label.gameObject.SetActive(visible);
                if (visible) label.text = G.R(m_row.Names[i]);
            }
            Option(m_btnTone0, m_textTone0, 0);
            Option(m_btnTone1, m_textTone1, 1);
            Option(m_btnTone2, m_textTone2, 2);
            var ids = Session.Rules.Days[m_day - 1].OrderIds;
            var looks = new[] { m_imgLook0, m_imgLook1, m_imgLook2, m_imgLook3 };
            for (int i = 0; i < looks.Length; i++)
            {
                var piece = looks[i];
                piece.gameObject.SetActive((backstage || stage is "Closet" or "Shop") && i < ids.Count);
                if (piece.gameObject.activeSelf)
                {
                    piece.rectTransform.anchoredPosition = new Vector2((i - (ids.Count - 1) * .5f) * 165, -630);
                    piece.sprite = m_assets.Get(MergeIcons.Piece(Session.Rules.Orders[ids[i]].Requirements[0].PieceId));
                }
            }
            void Prize(Image icon, Text count, int i)
            {
                var rewards = Session.Rules.Days[m_day - 1].Rewards;
                bool show = stage == "Result" && i < rewards.Count;
                icon.gameObject.SetActive(show);
                count.gameObject.SetActive(show);
                if (!show) return;
                icon.sprite = m_assets.Get(MergeIcons.Of(rewards[i]));
                count.text = "×" + rewards[i].Count;
            }
            Prize(m_imgPrize0, m_textPrize0, 0);
            Prize(m_imgPrize1, m_textPrize1, 1);
            m_rectSigning.gameObject.SetActive(stage is "Sign" or "Flower");
            m_rimgSelfie.gameObject.SetActive(stage is "Selfie" or "Campaign");
            m_btnPump.gameObject.SetActive(stage == "Bottle");
            m_rimgMirror.gameObject.SetActive(stage == "Fitting");
            if (IsCampaign) PrepareCampaign();
            if (IsSigning) PrepareSigning();
            if (IsPicnic && !print) PreparePicnic(shot, glasses);
            if (stage == "Chat") m_chatLead = bg.Duration * .001f;
            m_textSceneTitle.GetComponent<Outline>().enabled = stage is not ("Chat" or "Fan" or "Reveal");
            m_textSceneCaption.GetComponent<Outline>().enabled = stage is not ("Chat" or "Fan" or "Reveal");
            if (IsPicnic && (glasses || print)) DefocusCafe(print);
            if (m_stage == null) return;
            FitScene();
            if (stage is "Intro" or "Solo" or "Duet" or "Live" or "Camera") m_flash = .11f;
            Draw();
        }

        void Draw()
        {
            float t = m_seconds;
            var shot = m_current;
            float q = shot.Duration > 0 ? Mathf.SmoothStep(0, 1, t * 1000 / shot.Duration) : Mathf.Clamp01(t / .61f);
            float z = m_stage == "Ignite" ? q * .52f : 0;
            m_imgScene.rectTransform.localScale = Vector3.one * (1 + z);
            if (m_stage == "Ignite")
                m_imgScene.rectTransform.anchoredPosition = m_sceneOrigin * (1 + z) + Vector2.down * (q * 370);
            m_goAudience.transform.localScale = Vector3.one * (1 + z);
            m_goAudience.transform.localPosition = m_stage == "Ignite" ? Vector3.down * (q * 370) : Vector3.zero;
            if (IsCampaign)
            {
                m_rig.gameObject.SetActive(false);
                DrawCampaign(t, q);
                m_audience.Campaign(m_stage, m_clock, t, m_choice, m_tones, m_colorTime);
            }
            else if (IsPicnic || IsSigning)
            {
                m_rig.gameObject.SetActive(false);
                if (IsSigning) DrawSigning(t, q);
                else DrawPicnic(t, q);
                m_audience.Sunlight(m_stage, m_clock, q, m_textSceneTitle.color.a, m_textSceneCaption.color.a);
            }
            else
            {
                m_rig.gameObject.SetActive(true);
                m_rig.Draw(m_stage, m_clock, m_tones, m_lights[m_choice], m_choice, false);
                m_audience.Draw(m_stage, m_stage == "Ignite" ? t : m_clock, m_tones, m_lights[m_choice], m_choice, true);
            }
            if (m_stage == "Backstage")
            {
                m_textSceneLine.color = new Color(1, .91f, .78f, Mathf.Clamp01((t - .3f) * 3));
                m_textSceneNote.text = t > 1.77f ? G.R(51000618) : "";
            }
            else m_textSceneLine.color = Color.white;
            void Cast(float x, float y, float width)
            {
                var rect = m_imgCast.rectTransform;
                var size = m_imgCast.sprite.rect.size;
                rect.sizeDelta = new Vector2(width, width * size.y / size.x);
                rect.anchoredPosition = new Vector2(x - 540, 1200 - y);
            }
            switch (m_stage)
            {
                case "Backstage": Cast(540, 1167, m_viewSize.x + 38 * q); break;
                case "Intro":
                    // 三人同底图的像素分区，按原镜头分别入场，共享纹理。
                    void Member(RawImage actor, float start, float width, float x, float foot, float height, float delay, float offset)
                    {
                        float f = Mathf.SmoothStep(0, 1, (t - delay) / .4f);
                        float size = height * (.92f + q * .05f);
                        actor.texture = m_imgCast.sprite.texture;
                        actor.uvRect = new Rect(start / 1536, 0, width / 1536, 1);
                        actor.color = new Color(1, 1, 1, f);
                        actor.rectTransform.sizeDelta = new Vector2(size * width / 1024, size);
                        actor.rectTransform.anchoredPosition = new Vector2(x - 540 + (1 - f) * offset, 1200 - foot + size * .5f - 60 * (1 - f));
                    }
                    Member(m_rimgLeft, 80, 399, 204, 1340, 949, .48f, -160);
                    Member(m_rimgRight, 1030, 464, 854, 1330, 944, .65f, 160);
                    Member(m_rimgVocal, 487, 528, 540, 1450, 1148, .04f, 0);
                    break;
                case "Solo": FrameImage(m_imgCast, 458 + 87 * q, 1260, 1353 + 118 * q); break;
                case "Duet": FrameImage(m_imgCast, 583 - 97 * q, 1222 + 45 * q, 1245 + 65 * q); break;
                case "Live": Cast(540, 1300 + 97 * q, 1014 + 218 * q); break;
                case "Camera": Cast(540, 1086 + 41 * q, m_viewSize.x + 49 * q); break;
                case "Result":
                case "Album":
                    if (m_develop) { DevelopPicnic(t); break; }
                    m_imgPrint.rectTransform.anchoredPosition = Vector2.up * 278;
                    m_imgPrint.rectTransform.localScale = Vector3.one * (.76f + .24f * q);
                    m_imgPrint.rectTransform.localRotation = Quaternion.Euler(0, 0, 2 + 7 * (1 - q));
                    break;
            }
            m_imgStarFlash.color = new Color(1, .97f, 1, Mathf.Clamp01(m_flash * 8));
        }

        protected override void OnUpdate()
        {
            if (m_closed) return;
            if (m_data.Life.IsCancellationRequested || Session.State?.Day != m_day) { Close(); return; }
            if (!m_data.Album && (m_stage is "Result" or "Grid" or "Album") && !MergeGame.HasPendingPhoto(Session.State))
            {
                Close();
                return;
            }
            if (m_stage == null) return;
            if (m_windowSize != rectTransform.rect.size)
            {
                FitViewport();
                FitScene();
            }
            m_seconds += Time.unscaledDeltaTime;
            m_clock += Time.unscaledDeltaTime;
            m_flash = Mathf.Max(0, m_flash - Time.unscaledDeltaTime);
            if (m_stage == "Result")
            {
                m_btnStarAction.interactable = !m_develop && m_photo != null && !Pending && !m_submitting && m_seconds > .6f;
                if (!m_develop && m_photo != null && m_seconds > .45f && !m_imgDiaryCollected.gameObject.activeSelf)
                    ShowDiaryPhotoStamp(true);
                if (!m_shimmer && m_seconds > .45f)
                {
                    m_shimmer = true;
                    Sound(1100207);
                }
                m_textStarAction.text = G.R(Pending ? 51000616 : m_row.Collect);
            }
            var current = m_current;
            if (current.Duration > 0 && m_seconds * 1000 >= current.Duration)
            {
                if (m_stage == "Flower") FinishFlower();
                else if (m_stage == "Cheers") Snap();
                else if (m_stage == "Backstage") Enter("Choose");
                else if (m_stage == "Ignite") Enter("Intro");
                else Enter(m_shots.First(s => s.Id > current.Id && s.Stage != "Stage").Stage);
            }
            else Draw();
        }

        private partial void OnClickStarExitBtn() => Close();
        private partial void OnClickTone0Btn() => Choose(0);
        private partial void OnClickTone1Btn() => Choose(1);
        private partial void OnClickTone2Btn() => Choose(2);
        private partial void OnClickCrystalBtn() => StartShow();
        private partial void OnClickShutterBtn() => Snap();
        int m_gridPage;
        const int PageSize = 6;
        // 缩略图、大图和导出共用同一份成片。每个槽只持有最近一次有照片的记录，翻到空页不重复合成。
        readonly (SchedulePhoto Record, Texture2D Image)[] m_prints = new (SchedulePhoto, Texture2D)[PageSize];

        Texture2D GetPrint(SchedulePhoto record, MergeScheduleConfig row)
        {
            ref var slot = ref m_prints[(record.Day - 1) % PageSize];
            if (slot.Image != null && slot.Record.Equals(record)) return slot.Image;
            var plate = m_assets.Get(row.Photo);
            if (plate == null) return null;
            var image = StarPhotoComposer.Compose(plate, row, record);
            if (slot.Image != null) UnityEngine.Object.Destroy(slot.Image);
            slot = (record, image);
            return image;
        }

        private partial void OnClickAlbumSlot0Btn() => SelectCard(0);
        private partial void OnClickAlbumSlot1Btn() => SelectCard(1);
        private partial void OnClickAlbumSlot2Btn() => SelectCard(2);
        private partial void OnClickAlbumSlot3Btn() => SelectCard(3);
        private partial void OnClickAlbumSlot4Btn() => SelectCard(4);
        private partial void OnClickAlbumSlot5Btn() => SelectCard(5);
        private partial void OnClickStarPrevBtn() => Grid(m_gridPage - 1);
        private partial void OnClickStarNextBtn() => Grid(m_gridPage + 1);

        int PhotoIndex(int slot)
        {
            int day = m_gridPage * PageSize + slot + 1;
            for (int i = 0; i < Session.State.Photos.Count; i++)
                if (Session.State.Photos[i].Day == day) return i;
            return -1;
        }

        void SelectCard(int slot)
        {
            int index = PhotoIndex(slot);
            if (index >= 0) Album(index);
        }

        void Grid(int page)
        {
            int capacity = Session.Rules.Days.Count;
            if (page < 0 || page * PageSize >= capacity) return;
            m_gridPage = page;
            // 看过其他日的照片后，回到打开相册时的日程背景和音乐。
            if (m_albumSchedule == 0) m_albumSchedule = m_row.Id;
            if (m_row.Id != m_albumSchedule)
            {
                Load(m_albumSchedule);
                m_choice = 0;
            }
            Enter("Grid");
            m_btnStarPrev.gameObject.SetActive(page > 0);
            m_btnStarNext.gameObject.SetActive((page + 1) * PageSize < capacity);
            m_btnStarPrev.transform.localPosition = new Vector3(-300, -710);
            m_btnStarNext.transform.localPosition = new Vector3(300, -710);
            m_textAlbumPage.text = $"{page + 1} / {(capacity + PageSize - 1) / PageSize}";
            m_textSceneTitle.text = G.R(51000613);
            m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 1005;
            m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * 855;
            int count = Session.State.Photos.Count - (MergeGame.HasPendingPhoto(Session.State) ? 1 : 0);
            m_textSceneCaption.text = G.R(51000624) + "   " + count + " / " + capacity;
            m_btnStarAction.gameObject.SetActive(true);
            m_btnStarAction.interactable = true;
            m_btnStarAction.transform.localPosition = Vector3.down * 937;
            m_textStarAction.text = G.R(m_data.Album ? 51000614 : 51000640);
            void Card(int slot, Button button, Image padlock, Text title, RawImage thumb)
            {
                thumb.texture = null;
                int day = page * PageSize + slot + 1;
                button.gameObject.SetActive(day <= capacity);
                if (day > capacity) return;
                int index = PhotoIndex(slot);
                bool locked = index < 0;
                button.interactable = !locked;
                button.image.color = locked ? new Color(.92f, .9f, 1, .23f) : new Color(1, .96f, .88f);
                button.transform.localRotation = Quaternion.Euler(0, 0, locked ? 0 : 3);
                padlock.gameObject.SetActive(locked);
                title.gameObject.SetActive(locked);
                thumb.gameObject.SetActive(!locked);
                if (locked)
                {
                    padlock.sprite = m_assets.Get("ci_s_lock");
                    title.rectTransform.anchoredPosition = Vector2.down * 100;
                    title.color = Color.white;
                    title.fontSize = title.resizeTextMaxSize = 40;
                    title.GetComponent<Outline>().enabled = true;
                    int text = TbMergeDayRewardConfig.DataMap[day].AlbumTitle;
                    title.text = text > 0 ? G.R(text) : G.R(51000635, day);
                    return;
                }
                var record = Session.State.Photos[index];
                var row = TbMergeScheduleConfig.DataMap[record.ScheduleId];
                var photo = GetPrint(record, row);
                if (photo == null) return;
                thumb.texture = photo;
                title.gameObject.SetActive(true);
                title.rectTransform.anchoredPosition = Vector2.down * 177;
                title.text = record.Day == Session.State.Day ? G.R(51000641) : $"NO.{record.AlbumId:000}";
                title.fontSize = title.resizeTextMaxSize = 31;
                title.color = new Color(.25f, .12f, .32f);
                title.GetComponent<Outline>().enabled = false;
            }
            Card(0, m_btnAlbumSlot0, m_imgStarLock0, m_textAlbumDay0, m_rimgThumb0);
            Card(1, m_btnAlbumSlot1, m_imgStarLock1, m_textAlbumDay1, m_rimgThumb1);
            Card(2, m_btnAlbumSlot2, m_imgStarLock2, m_textAlbumDay2, m_rimgThumb2);
            Card(3, m_btnAlbumSlot3, m_imgStarLock3, m_textAlbumDay3, m_rimgThumb3);
            Card(4, m_btnAlbumSlot4, m_imgStarLock4, m_textAlbumDay4, m_rimgThumb4);
            Card(5, m_btnAlbumSlot5, m_imgStarLock5, m_textAlbumDay5, m_rimgThumb5);
        }
        private partial void OnClickStarSkipBtn()
        {
            if (m_stage is "Shop" or "Reveal") Enter("Fitting");
            else if (m_stage is "Fan" or "Terrace") Enter("Sign");
            else if (m_stage is "Closet" or "Cafe" or "Chat") Enter("Toast");
            else if (m_stage == "Backstage") Enter("Choose");
            else if (m_stage is "Intro" or "Solo" or "Duet" or "Live")
            {
                m_music?.Stop();
                m_musicId = 0;
                Enter("Camera");
            }
        }

        void Choose(int index)
        {
            if (m_stage == "Fitting") { SelectShade(index); return; }
            if (m_stage != "Choose") return;
            m_choice = index;
            m_data.Draft.Remember(m_row.Choices[index], false);
            Sound(m_row.Tunes[index]);
            Draw();
        }

        void StartShow()
        {
            if (m_stage == "Choose") Enter("Ignite");
        }

        private partial void OnClickStarActionBtn()
        {
            switch (m_stage)
            {
                case "Toast": Clink(); break;
                case "Sign": SignOrPose(); break;
                case "Selfie": Snap(); break;
                case "Fitting": Enter("Bottle"); break;
                case "Bottle": Spray(); break;
                case "Campaign": Snap(); break;
                case "Choose": StartShow(); break;
                case "Camera": Snap(); break;
                case "Album": SavePhoto(); break;
                case "Grid":
                    if (m_data.Album) Close();
                    else Result(Session.State.Photos[Session.State.Photos.Count - 1], false);
                    break;
                case "Result":
                    if (m_submitting || Pending || m_seconds <= .6f) return;
                    m_submitting = true;
                    m_data.Origins(new[] { m_imgPrize0.transform.position, m_imgPrize1.transform.position });
                    if (m_data.Board.ClaimSchedule(m_day, m_row.Id)) Close();
                    else m_submitting = false;
                    break;
            }
        }

        private partial void OnClickStarAltBtn()
        {
            if (m_stage is "Bottle" or "Campaign") Enter("Fitting");
            else if (m_stage is "Sign" or "Selfie") ResetSignature();
            else if (m_stage == "Camera") { Music(Shot("Backstage").Music); Enter("Choose"); }
            else if (m_stage == "Result") Grid((m_day - 1) / PageSize);
            else if (m_stage == "Album") Grid(m_gridPage);
        }

        void Snap()
        {
            if (m_stage is not ("Camera" or "Cheers" or "Selfie" or "Campaign") || m_submitting || IsSigning && m_ink == null) return;
            m_submitting = true;
            if (m_data.Board.Photograph(m_day, m_row.Id, m_row.Choices[m_choice], m_ink))
            {
                m_data.Draft.Clear();
                m_flash = .32f;
                Result(Session.State.Photos[Session.State.Photos.Count - 1], true);
            }
            else if (m_stage == "Cheers") Enter("Toast");
            m_submitting = false;
        }

        void Album(int index)
        {
            if (index < 0 || index >= Session.State.Photos.Count) return;
            Print(Session.State.Photos[index], true);
            m_textStarAlt.text = G.R(51000636);
        }

        void Result(SchedulePhoto photo, bool snap)
        {
            Print(photo, false);
            if (!snap && m_photo != null)
                ShowDiaryPhotoStamp(false);
            if (snap && (IsPicnic || IsSigning || IsCampaign))
            {
                m_develop = true;
                SetRewardVisible(false);
                DevelopPicnic(0);
            }
            if (snap) Sound(Shot("Result").Sound);
        }

        void Print(SchedulePhoto photo, bool album)
        {
            if (m_row?.Id != photo.ScheduleId) Load(photo.ScheduleId);
            m_choice = m_row.Choices.IndexOf(photo.Choice);
            Enter(album ? "Album" : "Result");
            m_photo = GetPrint(photo, m_row);
            m_rimgPhotograph.texture = m_photo;
            if (m_photo == null)
            {
                m_textSceneCaption.text = G.R(51000629);
                return;
            }
            m_textPhotoTitle.text = G.R(m_row.Title);
            m_textStamp.text = G.R(m_row.Stamp);
            m_textPhotoNumber.text = $"NO.{photo.AlbumId:000}";
            m_textSceneCaption.text = G.R(m_row.Names[m_choice]);
            if (album)
            {
                ShowDiaryPhotoStamp(false);
                int count = Session.State.Photos.Count - (MergeGame.HasPendingPhoto(Session.State) ? 1 : 0);
                m_textSceneLine.text = G.R(51000624) + "   " + count + " / " + Session.Rules.Days.Count;
            }
            m_btnStarAction.interactable = album && !Pending;
        }

        private void ShowDiaryPhotoStamp(bool animate)
        {
            var stamp = m_imgDiaryCollected.rectTransform;
            stamp.localScale = animate ? Vector3.one * .66f : Vector3.one;
            stamp.gameObject.SetActive(true);
            if (animate)
                stamp.DOScale(1, .26f).SetEase(Ease.OutBack).SetLink(gameObject);
        }

        void SavePhoto()
        {
            if (Pending || m_photo == null) return;
            try
            {
                string directory = ExportDirectoryForTests ?? Path.Combine(Application.persistentDataPath, "StarAlbum");
                Directory.CreateDirectory(directory);
                string file = $"NO.{m_row.AlbumId:000}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.png";
                File.WriteAllBytes(Path.Combine(directory, file), m_photo.EncodeToPNG());
                m_textSceneNote.text = G.R(51000622);
                Debug.Log("StarAlbum: " + Path.Combine(directory, file));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                m_textSceneNote.text = G.R(51000623);
            }
        }

        internal static string ExportDirectoryForTests;

        protected override void OnDestroy()
        {
            m_closed = true;
            ReleaseSelfie();
            ReleaseMirror();
            m_music?.Stop();
            m_sound?.Stop();
            m_clink?.Stop();
            if (m_cafe != null)
            {
                UnityEngine.Object.Destroy(m_cafe.texture);
                UnityEngine.Object.Destroy(m_cafe);
            }
            foreach (var slot in m_prints) if (slot.Image != null) UnityEngine.Object.Destroy(slot.Image);
            m_assets.Dispose();
        }
    }
}
