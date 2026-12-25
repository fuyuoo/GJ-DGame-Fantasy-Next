using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    internal sealed class StarScheduleData
    {
        public MergeBoardViewLogic Board;
        public bool Album;
        public StarScheduleDraft Draft;
        public Action<Vector3[]> Origins;
        public StarBoardParts BoardParts;
        public CancellationToken Life;
    }

    public partial class StarScheduleUI
    {
        /// <summary>窗口内部页面。相册网格和相册里的单张照片都停在结算镜头上，只换页面。</summary>
        enum StarView { Show, Grid, Album }

        // 通用文字不随日程或镜头变化；随日程或镜头变化的文字在明星日程表与日程镜头表。
        private const int TEXT_SKIP = 51000604;
        private const int TEXT_PREV = 51000625;
        private const int TEXT_NEXT = 51000626;
        private const int TEXT_ALBUM = 51000613;
        private const int TEXT_BACK_TO_BOARD = 51000614;
        private const int TEXT_SYNCING = 51000616;
        private const int TEXT_SAVED = 51000622;
        private const int TEXT_SAVE_FAILED = 51000623;
        private const int TEXT_COLLECTED = 51000624;
        private const int TEXT_ASSET_MISSING = 51000629;
        internal const int TEXT_DAY = 51000635;
        private const int TEXT_BACK_TO_ALBUM = 51000636;
        private const int TEXT_BACK_TO_RESULT = 51000640;
        private const int TEXT_PREVIEW = 51000641;
        private const int SOUND_CHIME = 1100221;

        readonly MergeIconCache m_assets = new();
        StarScheduleData m_data;
        IMergeBoardSession Session => m_data.Board.Session;
        MergeScheduleConfig m_row;
        MergeShotConfig[] m_shots;
        StarLights m_rig, m_audience;
        // 画面实际可见范围，单位为 1080 × 2400 设计坐标。按钮仍在安全构图内。
        Vector2 m_windowSize, m_viewSize, m_sceneOrigin;
        Color[] m_tones, m_lights;
        AudioSourceAgent m_music, m_sound, m_tune;
        readonly List<AudioSourceAgent> m_overlays = new();
        int m_musicId;
        Texture2D m_photo;
        int m_choice, m_albumSchedule;
        // 资源缺失时置空，窗口停在当前画面。
        Stage? m_stage;
        StarView m_view;
        MergeShotConfig m_current;
        // m_syncing：结算的主按钮正写着“正在同步…”。
        bool m_syncing;
        float m_seconds, m_clock;
        bool m_closed, m_submitting;
        int m_day;
        bool Pending => Session.PendingCount != 0;
        MergeShotConfig Shot(Stage stage) => m_shots.First(s => s.Stage == stage);
        bool Settling => m_stage == Stage.Result && m_view == StarView.Show;
        bool InGrid => m_stage == Stage.Result && m_view == StarView.Grid;
        bool InAlbum => m_stage == Stage.Result && m_view == StarView.Album;

        // 镜头文本：0 为空；带参数时填当前选项名（如品牌大片的“香氛系列 / {0}”）。
        string ShotText(int id)
        {
            if (id == 0) return "";
            return TextConfigMgr.Instance.GetTextConfig(id)?.ArgNum > 0 ? G.R(id, G.R(m_row.NameTextIds[m_choice])) : G.R(id);
        }

        protected override bool NeedTweenPop => false;
        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            m_data = (StarScheduleData)UserData;
            if (m_data.Life.IsCancellationRequested) { Close(); return; }
            m_show = GameModule.ResourceModule.LoadAsset<StarShowSettings>(nameof(StarShowSettings));
            m_actionSize = ((RectTransform)m_btnStarAction.transform).sizeDelta;
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = rectTransform.offsetMax = Vector2.zero;
            var area = Screen.safeArea;
            m_btnStarExit.transform.localPosition += Vector3.down * Mathf.Max(0, (Screen.height - area.yMax) * 2400 / Screen.height - 54);
            // 跳过和返回一样避开屏幕顶部的安全区。
            m_btnStarSkip.transform.localPosition = new Vector3(375, m_btnStarExit.transform.localPosition.y - 1);
            m_rig = m_goLightRig.AddComponent<StarLights>();
            m_audience = m_goAudience.AddComponent<StarLights>();
            m_rig.raycastTarget = m_audience.raycastTarget = false;
            var plate = m_rectSkipPlate.gameObject.AddComponent<StarLights>();
            plate.raycastTarget = false;
            plate.Skip();
            // Prefab 上写的是策划版字号，要在记下原样之前换算。
            foreach (var label in gameObject.GetComponentsInChildren<Text>(true)) StarFont.Size(label, label.resizeTextMaxSize);
            InitializeTitles();
            InitializeCard();
            InitializeSlots();
            FitViewport();
            m_textStarExit.text = "×";
            m_textStarSkip.text = G.R(TEXT_SKIP);
            m_textStarPrev.text = G.R(TEXT_PREV);
            m_textStarNext.text = G.R(TEXT_NEXT);
            m_day = Session.State.Day;
            int last = Session.State.Photos.Count - 1;
            if (m_data.Album)
            {
                if (MergeGame.HasPendingPhoto(Session.State)) last--;
                if (last < 0) { Close(); return; }
                Load(Session.Rules.Schedules[Session.State.Photos[last].Day].Id);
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
            else if ((m_picked = m_data.Draft.Resume(m_row, out m_choice, out var camera)) || m_data.Draft.AtWings)
            {
                m_ink = m_data.Draft.Ink;
                var stage = m_row.Template switch
                {
                    MergeScheduleTemplate.EncoreConcert => camera ? Stage.Selfie : Stage.SideStage,
                    MergeScheduleTemplate.Signing or MergeScheduleTemplate.FanMeeting => camera && m_ink != null ? Stage.Selfie : Stage.Sign,
                    MergeScheduleTemplate.Toast => Stage.Toast,
                    MergeScheduleTemplate.Campaign => camera ? Stage.Campaign : m_data.Draft.AtBottle ? Stage.Bottle : Stage.Fitting,
                    _ => camera ? Stage.Camera : Stage.Choose
                };
                // 没有自己配乐的镜头接着放开场那首。
                if (Shot(stage).Music == 0) Music(m_shots[0].Music);
                Enter(stage);
            }
            else
                Open();
        }

        void FitViewport()
        {
            m_windowSize = rectTransform.rect.size;
            float scale = Mathf.Min(m_windowSize.x / 1080f, m_windowSize.y / 2400f);
            m_rectStarFrame.localScale = new Vector3(scale, scale, 1);
            m_viewSize = m_windowSize / scale;
            m_imgStarCover.rectTransform.sizeDelta = m_windowSize;
            m_imgStarFlash.rectTransform.sizeDelta = m_viewSize;
            m_rig.rectTransform.sizeDelta = m_audience.rectTransform.sizeDelta = m_viewSize;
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
            if (OwnsFrame) return; // 每帧自己铺背景，见 DrawFanMeeting、DrawEncore。
            if (m_stage is Stage.Choose or Stage.Ignite or Stage.Sign or Stage.Flower or Stage.Bottle or Stage.Mist)
            {
                Vector2 focus = m_stage switch
                {
                    Stage.Choose or Stage.Ignite => new Vector2(0, 647),
                    Stage.Bottle or Stage.Mist => new Vector2(-42, 213),
                    _ => Vector2.zero
                };
                var margin = new Vector2(Mathf.Abs(focus.x), Mathf.Abs(focus.y));
                var design = new Vector2(1080, 2400);
                float shake = m_stage is Stage.Bottle or Stage.Mist ? 6f : 0f;
                float zoom = Mathf.Max((m_viewSize.x - 2 * margin.x) / (design.x - 2 * margin.x),
                    (m_viewSize.y + 2 * shake - 2 * margin.y) / (design.y - 2 * margin.y));
                m_imgScene.rectTransform.sizeDelta = design * zoom;
                m_sceneOrigin = focus * (1 - zoom);
                m_imgScene.rectTransform.anchoredPosition = m_sceneOrigin;
                if (m_stage is Stage.Sign or Stage.Flower)
                    m_rectSigning.localScale = new Vector3(zoom, zoom, 1);
                return;
            }
            FrameImage(m_imgScene, 540, 1200, 1080);
        }

        void Load(int id)
        {
            m_row = TbMergeScheduleConfig.DataMap[id];
            m_shots = TbMergeShotConfig.DataList.Where(s => s.ScheduleId == id).OrderBy(s => s.Id).ToArray();
            m_tones = m_row.Tones.Select(StarPhotoComposer.Hue).ToArray();
            m_lights = m_row.Lights.Select(StarPhotoComposer.Hue).ToArray();
            m_deeps = m_row.Deeps.Select(StarPhotoComposer.Hue).ToArray();
        }

        void Music(int id)
        {
            if (id == 0 || id == m_musicId) return;
            m_music?.Stop();
            m_musicId = id;
            m_music = SoundConfigMgr.Instance.Play(id, DGame.AudioType.Music, false, false);
            // 点亮和副歌合起来正好一遍配乐，不循环。
            if (m_music != null) m_music.IsLoop = m_stage is not (Stage.LightUp or Stage.Chorus);
        }

        void Sound(int id)
        {
            m_sound?.Stop();
            m_sound = null;
            if (id != 0) m_sound = Effect(id);
        }

        // 和其他音效叠播，互不截断。
        AudioSourceAgent Overlay(int id)
        {
            var agent = Effect(id);
            if (agent != null) m_overlays.Add(agent);
            return agent;
        }

        // 第 6 天的选色声共用一路，后一声停掉前一声，不影响其他叠播的声音。
        void Tune(int id)
        {
            m_tune?.Stop();
            m_tune = Overlay(id);
        }

        AudioSourceAgent Effect(int id)
        {
            var agent = SoundConfigMgr.Instance.Play(id, DGame.AudioType.UISound, false, false);
            // 声道播完会接着给别的音效用，之前的登记随之作废，免得停旧的时候停掉新的。
            if (agent == m_sound) m_sound = null;
            if (agent == m_tune) m_tune = null;
            m_overlays.Remove(agent);
            return agent;
        }

        void StopOverlays()
        {
            foreach (var agent in m_overlays) agent.Stop();
            m_overlays.Clear();
            m_tune = null;
        }

        // forward：顺着演出往下走，新镜头要淡入。sounded：镜头的音效已经在点按钮时响过。
        void Enter(Stage stage, StarView view = StarView.Show, bool forward = false, bool sounded = false)
        {
            EndCrossing();
            m_leave = null;
            m_fadesIn = forward;
            m_imgDiaryCollected.gameObject.SetActive(false);
            m_stage = stage;
            m_view = view;
            m_seconds = m_cuedTo = 0;
            var shot = m_current = Shot(stage);
            bool grid = view == StarView.Grid, album = view == StarView.Album;
            m_goStarGrid.SetActive(grid);
            // 演出和结算没有返回按钮，相册页面有；素材缺失、进行不下去时由 MissingArt 露出来。
            m_btnStarExit.gameObject.SetActive(view != StarView.Show);
            // 第 1 天的配乐等转场演完再起，见 EndCrossing。
            if (m_lead == 0) Music(stage == Stage.Camera ? Shot(Stage.Result).Music : shot.Music);
            m_syncing = false;
            if (OwnsFrame) StopOverlays();
            if (!sounded) Sound(grid ? 1100062 : album ? SOUND_POP : stage switch
            {
                Stage.Result => 0,
                Stage.Cheers => 0,
                Stage.Choose => SOUND_CHIME,
                _ => shot.Sound
            });
            // 杯音的尾韵和快门叠播，快门不会截断碰杯。
            if (stage == Stage.Cheers) Overlay(shot.Sound);
            if (stage is Stage.Choose or Stage.Camera)
                m_data.Draft.Remember(m_row.Choices[m_choice], stage == Stage.Camera);
            bool backstage = stage == Stage.Backstage, choose = stage == Stage.Choose, camera = stage == Stage.Camera;
            bool wings = choose || stage == Stage.Ignite, print = stage == Stage.Result;
            bool settling = print && view == StarView.Show;
            bool concert = m_row.Template == MergeScheduleTemplate.Concert && !wings && !backstage && !print && !camera;
            bool glasses = stage is Stage.Toast or Stage.Clink or Stage.Cheers;
            var bg = IsCampaign ? (stage is Stage.Bottle or Stage.Mist or Stage.Reveal ? shot : Shot(Stage.Shop)) :
                IsSigning ? (stage is Stage.Sign or Stage.Flower ? shot : Shot(Stage.Terrace)) :
                IsPicnic ? Shot(Stage.Cafe) :
                IsFanMeeting && stage == Stage.Sign || stage == Stage.Training ? shot :
                backstage ? shot : wings ? Shot(Stage.Choose) : Shot(Stage.Stage);
            m_imgScene.sprite = m_assets.Get(Framed ? m_row.BlurBackdrop : bg.Image);
            m_imgStarCover.sprite = wings || backstage ? null : m_imgScene.sprite;
            m_imgStarCover.color = wings || backstage ? new Color(.07f, .045f, .16f) : new Color(.3f, .22f, .4f);
            m_imgCast.color = stage == Stage.Intro ? Color.clear : Color.white;
            m_rimgVocal.gameObject.SetActive(stage == Stage.Intro);
            m_rimgLeft.gameObject.SetActive(stage == Stage.Intro || glasses);
            m_rimgRight.gameObject.SetActive(stage == Stage.Intro || glasses);
            m_btnGlasses.gameObject.SetActive(stage == Stage.Toast);
            m_imgScene.color = print && !Framed ? new Color(.37f, .28f, .48f) : Color.white;
            m_imgScene.rectTransform.localScale = Vector3.one;
            m_imgCast.gameObject.SetActive(!IsCampaign && (IsSigning ? stage == Stage.Fan : IsPicnic ? stage == Stage.Chat :
                IsFanMeeting ? stage == Stage.Welcome : IsEncore ? stage is Stage.SideStage or Stage.LightUp : !wings && !print));
            if (m_imgCast.gameObject.activeSelf)
                m_imgCast.sprite = m_assets.Get(backstage ? Shot(Stage.Huddle).Image : shot.Image);
            if (m_imgScene.sprite == null || m_imgCast.gameObject.activeSelf && m_imgCast.sprite == null)
            {
                MissingArt();
                return;
            }
            // 镜头表的文字先铺上，各模板再改位置、样式或换成日程表的文字。
            m_textSceneTitle.text = album ? G.R(TEXT_ALBUM) : settling ? G.R(m_row.SuccessTextId) :
                stage == Stage.Intro ? G.R(m_row.TitleTextId) : ShotText(shot.TitleTextId);
            m_textSceneCaption.text = ShotText(shot.CaptionTextId);
            m_textSceneCaption.color = StarLights.Rgb(0xfff5e3);
            var (titleY, titleSize) = TitlePlace();
            Place(m_textSceneTitle, 540, titleY, titleSize);
            Place(m_textSceneCaption, 540, backstage || stage == Stage.Intro ? 150 : 360, CAPTION_SIZE);
            m_textSceneLine.text = settling ? G.R(m_row.PrizeTitleTextId) : ShotText(shot.LineTextId);
            Place(m_textSceneLine, 540, print ? 1520 : 2010, 55);
            // 后台镜头的提示等台词说完才出现，见 Draw。
            m_textSceneNote.text = backstage ? "" : ShotText(shot.NoteTextId);
            m_textSceneNote.rectTransform.anchoredPosition = Vector2.down * (choose ? 1070 : 960);
            m_btnStarSkip.gameObject.SetActive(backstage || concert);
            m_btnStarAction.gameObject.SetActive(choose || camera || print);
            m_btnStarAction.transform.localPosition = Vector3.down * (print ? 720 : camera ? 818 : 896);
            m_textStarAction.text = settling ? G.R(m_row.CollectTextId) : print ? G.R(m_row.SaveTextId) : ShotText(shot.ActionTextId);
            m_btnStarAlt.gameObject.SetActive((camera || print) && !grid);
            m_textStarAlt.text = settling ? G.R(TEXT_ALBUM) : print ? G.R(TEXT_BACK_TO_BOARD) : ShotText(shot.AltTextId);
            m_btnStarPreset.gameObject.SetActive(false);
            m_btnCrystal.gameObject.SetActive(choose);
            m_btnShutter.gameObject.SetActive(camera);
            m_btnStarPrev.gameObject.SetActive(false);
            m_btnStarNext.gameObject.SetActive(false);
            m_imgPrint.gameObject.SetActive(print && !grid);
            void Option(Button button, Text label, int i)
            {
                bool visible = choose || stage == Stage.Fitting;
                button.gameObject.SetActive(visible);
                label.gameObject.SetActive(visible);
                if (visible) label.text = G.R(m_row.NameTextIds[i]);
            }
            Option(m_btnTone0, m_textTone0, 0);
            Option(m_btnTone1, m_textTone1, 1);
            Option(m_btnTone2, m_textTone2, 2);
            var ids = Session.Rules.Days[m_day - 1].OrderIds;
            var looks = new[] { m_imgLook0, m_imgLook1, m_imgLook2, m_imgLook3 };
            int lookCount = Math.Min(looks.Length, ids.Count);
            for (int i = 0; i < looks.Length; i++)
            {
                var piece = looks[i];
                piece.gameObject.SetActive(backstage && i < lookCount);
                if (piece.gameObject.activeSelf)
                {
                    piece.rectTransform.anchoredPosition = new Vector2((i - (lookCount - 1) * .5f) * 165, -630);
                    piece.sprite = m_assets.Get(MergeIcons.Piece(MergeOrders.Needs(Session.Rules, Session.State, ids[i])[0].PieceId));
                }
            }
            StyleCard();
            ShowPrizes(settling);
            m_rectSigning.gameObject.SetActive(stage is Stage.Sign or Stage.Flower);
            m_rimgSelfie.gameObject.SetActive(stage is Stage.Selfie or Stage.Campaign);
            m_btnPump.gameObject.SetActive(stage == Stage.Bottle);
            m_rimgMirror.gameObject.SetActive(stage == Stage.Fitting);
            if (IsCampaign) PrepareCampaign();
            if (IsSigning) PrepareSigning();
            if (IsFanMeeting) PrepareFanMeeting();
            if (IsEncore) PrepareEncore();
            if (IsPicnic && !print) PreparePicnic(shot, glasses);
            if (stage == Stage.Chat) m_chatLead = bg.Duration * .001f;
            StyleTitles();
            if (IsPicnic && (glasses || print && !Framed)) DefocusCafe(print);
            if (m_stage == null) return;
            FitScene();
            StyleShot();
            if (Framed) PreparePrint();
            Draw();
        }

        // 素材缺失：停在当前画面，只留返回按钮。
        void MissingArt()
        {
            m_textSceneTitle.text = G.R(TEXT_ASSET_MISSING);
            m_textSceneCaption.text = "";
            m_btnStarSkip.gameObject.SetActive(false);
            m_btnStarAction.gameObject.SetActive(false);
            m_btnStarAlt.gameObject.SetActive(false);
            m_btnStarPreset.gameObject.SetActive(false);
            m_btnStarExit.gameObject.SetActive(true);
            m_stage = null;
            m_lead = 0;
        }

        (Image Icon, Text Count)[] Prizes => new[]
            { (m_imgPrize0, m_textPrize0), (m_imgPrize1, m_textPrize1), (m_imgPrize2, m_textPrize2) };

        // 当天的奖励，图标在左、数量在右为一组，按实际项数整排居中。第 5、6 天另有名称，摆法见 PlacePolaroidPrize。
        void ShowPrizes(bool visible)
        {
            var rewards = Session.Rules.Days[m_day - 1].Rewards;
            var prizes = Prizes;
            var names = PrizeNames;
            for (int i = 0; i < prizes.Length; i++)
            {
                var (icon, count) = prizes[i];
                bool show = visible && i < rewards.Count;
                icon.gameObject.SetActive(show);
                count.gameObject.SetActive(show);
                names[i].gameObject.SetActive(show && Polaroid);
                if (!show) continue;
                icon.sprite = m_assets.Get(MergeIcons.Of(rewards[i]));
                count.text = "×" + rewards[i].Count;
                float slot = i - (rewards.Count - 1) * .5f;
                if (Polaroid)
                {
                    PlacePolaroidPrize(icon, count, names[i], slot * 320, rewards[i]);
                    continue;
                }
                float x = slot * 295;
                icon.rectTransform.anchoredPosition = new Vector2(x - 71, -455);
                count.rectTransform.anchoredPosition = new Vector2(x + 71, -455);
            }
        }

        void Draw()
        {
            float t = m_seconds;
            var shot = m_current;
            var stage = m_stage.Value;
            float q = shot.Duration > 0 ? Mathf.SmoothStep(0, 1, t * 1000 / shot.Duration) : Mathf.Clamp01(t / .61f);
            float z = stage == Stage.Ignite ? q * .52f : 0;
            m_imgScene.rectTransform.localScale = Vector3.one * (1 + z);
            if (stage == Stage.Ignite)
                m_imgScene.rectTransform.anchoredPosition = m_sceneOrigin * (1 + z) + Vector2.down * (q * 370);
            m_goAudience.transform.localScale = Vector3.one * (1 + z);
            m_goAudience.transform.localPosition = stage == Stage.Ignite ? Vector3.down * (q * 370) : Vector3.zero;
            if (IsCampaign)
            {
                m_rig.gameObject.SetActive(false);
                DrawCampaign(t, q);
                m_audience.Campaign(stage, m_clock, t, m_choice, m_tones, m_colorTime, Appear);
            }
            else if (IsFanMeeting) DrawFanMeeting(t);
            else if (IsEncore) DrawEncore(t);
            else if (IsPicnic || IsSigning)
            {
                m_rig.gameObject.SetActive(m_rig.Floats != null);
                m_rig.Drift(m_clock);
                if (IsSigning) DrawSigning(t, q);
                else DrawPicnic(t, q);
                m_audience.Sunlight(stage, m_clock, q, m_textSceneTitle.color.a, m_textSceneCaption.color.a);
            }
            else
            {
                m_rig.gameObject.SetActive(true);
                m_rig.Draw(stage, m_clock, m_tones, m_lights[m_choice], m_choice, false);
                m_audience.Draw(stage, stage == Stage.Ignite ? t : m_clock, m_tones, m_lights[m_choice], m_choice, true);
            }
            if (stage == Stage.Backstage)
            {
                m_title.Fade = Appear;
                m_textSceneCaption.color = StarLights.Rgb(0xfff5e3, Appear);
                foreach (var piece in new[] { m_imgLook0, m_imgLook1, m_imgLook2, m_imgLook3 }) piece.color = new Color(1, 1, 1, Appear);
                m_textSceneLine.color = new Color(1, .91f, .78f, Mathf.Clamp01((t - .3f) * 3));
                m_textSceneNote.text = t > 1.77f ? ShotText(shot.NoteTextId) : "";
            }
            else if (!OwnsFrame) m_textSceneLine.color = Color.white;
            switch (stage)
            {
                case Stage.Backstage: Cast(540, 1167, m_viewSize.x + 38 * q); break;
                case Stage.Intro:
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
                case Stage.Solo: FrameImage(m_imgCast, 458 + 87 * q, 1260, 1353 + 118 * q); break;
                case Stage.Duet: FrameImage(m_imgCast, 583 - 97 * q, 1222 + 45 * q, 1245 + 65 * q); break;
                case Stage.Live: Cast(540, 1300 + 97 * q, 1014 + 218 * q); break;
                case Stage.Camera: Cast(540, 1086 + 41 * q, m_viewSize.x + 49 * q); break;
                case Stage.Result when Framed: DrawPrint(m_snapped ? t : float.MaxValue); break;
                case Stage.Result when InAlbum: // 第 5、6 天的结算见 DrawPolaroid。
                    var pose = Pose;
                    m_imgPrint.rectTransform.anchoredPosition = Vector2.up * pose.Up;
                    m_imgPrint.rectTransform.localScale = Vector3.one * (pose.Scale * (.76f + .24f * q));
                    m_imgPrint.rectTransform.localRotation = Quaternion.Euler(0, 0, pose.Tilt + 7 * (1 - q));
                    break;
            }
            // 见面会和演唱会开场从暖白里露出来。
            m_imgStarFlash.color = stage is Stage.Welcome or Stage.Training ? new Color(1, .96f, .875f, 1 - Mathf.SmoothStep(0, 1, t / .36f))
                : stage is Stage.LightUp or Stage.Chorus ? new Color(1, 1, 1, m_encoreFlash)
                : Polaroid ? new Color(1, 1, 1, m_snapped ? 1 - StarLights.Ease(.04f, .43f, t) : 0)
                : Staying ? Whiten() : Veil();
            if (m_crossing) DrawCrossing();
            PulseAction();
            m_cuedTo = t;
        }

        // 演员图按设计坐标的中心和宽度放，不铺屏。
        void Cast(float x, float y, float width)
        {
            var rect = m_imgCast.rectTransform;
            var size = m_imgCast.sprite.rect.size;
            rect.sizeDelta = new Vector2(width, width * size.y / size.x);
            rect.anchoredPosition = new Vector2(x - 540, 1200 - y);
        }

        protected override void OnUpdate()
        {
            if (m_closed) return;
            if (m_data.Life.IsCancellationRequested || Session.State?.Day != m_day) { Close(); return; }
            if (!m_data.Album && m_stage == Stage.Result && !MergeGame.HasPendingPhoto(Session.State))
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
            // 开窗那一帧要加载素材、截棋盘，耗时不算进演出，不然转场一出来就跳过开头。
            if (Time.frameCount <= m_openFrame + 1) return;
            m_seconds += Time.unscaledDeltaTime;
            m_clock += Time.unscaledDeltaTime;
            if (DrawLeaving()) return;
            if (Staying && EndStay()) return;
            if (m_lead > 0 && m_seconds >= 0) EndCrossing();
            if (Settling)
            {
                TintAction();
                m_btnStarAction.interactable = !m_develop && m_photo != null && !Pending && !m_submitting && !Staying && m_seconds > .6f;
                if (Pending != m_syncing)
                {
                    m_syncing = Pending;
                    m_textStarAction.text = G.R(m_syncing ? TEXT_SYNCING : m_row.CollectTextId);
                }
            }
            // 最后一天领完自动打开相册时，领取可能还没被服务器确认；确认后保存按钮要能点。
            if (InAlbum) m_btnStarAction.interactable = m_photo != null && !Pending;
            if (m_current.Duration > 0 && m_seconds * 1000 >= m_current.Duration)
            {
                if (m_stage == Stage.Flower) FinishFlower();
                else if (m_stage == Stage.Cheers) Snap();
                else if (m_stage == Stage.Backstage) Enter(Stage.Choose, forward: true);
                else if (m_stage == Stage.Ignite) Enter(Stage.Intro, forward: true);
                else Enter(m_shots.First(s => s.Id > m_current.Id && s.Stage != Stage.Stage).Stage, forward: true);
            }
            else Draw();
            if (InGrid && m_unprinted.TryDequeue(out var next)) ShowThumb(next.Thumb, GetPrint(next.Record, next.Row));
        }

        private partial void OnClickStarExitBtn() => Close();
        private partial void OnClickTone0Btn() => Choose(0);
        private partial void OnClickTone1Btn() => Choose(1);
        private partial void OnClickTone2Btn() => Choose(2);
        private partial void OnClickCrystalBtn() => StartShow();
        private partial void OnClickShutterBtn() => Snap();
        int m_gridPage;
        internal const int PageSize = 6;
        // 缩略图、大图和导出共用同一份成片。每个槽只持有最近一次有照片的记录，翻到空页不重复合成。
        readonly (SchedulePhoto Record, Texture2D Image)[] m_prints = new (SchedulePhoto, Texture2D)[PageSize];
        // 当前页还没合成的照片，停在网格时每帧合成一张；翻页或回到网格时重排。
        readonly Queue<(SchedulePhoto Record, MergeScheduleConfig Row, RawImage Thumb)> m_unprinted = new();

        Texture2D CachedPrint(SchedulePhoto record)
        {
            var slot = m_prints[(record.Day - 1) % PageSize];
            return slot.Image != null && slot.Record.Equals(record) ? slot.Image : null;
        }

        Texture2D GetPrint(SchedulePhoto record, MergeScheduleConfig row)
        {
            var image = CachedPrint(record);
            if (image != null) return image;
            var plate = m_assets.Get(row.Photo);
            if (plate == null) return null;
            image = StarPhotoComposer.Compose(plate, row, record);
            ref var slot = ref m_prints[(record.Day - 1) % PageSize];
            if (slot.Image != null) UnityEngine.Object.Destroy(slot.Image);
            slot = (record, image);
            return image;
        }

        // 没有成片时藏起缩略图，露出空相框。
        static void ShowThumb(RawImage thumb, Texture2D photo)
        {
            thumb.texture = photo;
            thumb.gameObject.SetActive(photo != null);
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
            Enter(Stage.Result, StarView.Grid);
            m_btnStarPrev.gameObject.SetActive(page > 0);
            m_btnStarNext.gameObject.SetActive((page + 1) * PageSize < capacity);
            m_btnStarPrev.transform.localPosition = new Vector3(-300, -710);
            m_btnStarNext.transform.localPosition = new Vector3(300, -710);
            m_textAlbumPage.text = $"{page + 1} / {(capacity + PageSize - 1) / PageSize}";
            m_textSceneTitle.text = G.R(TEXT_ALBUM);
            m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 1005;
            m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * 855;
            int count = Session.State.Photos.Count - (MergeGame.HasPendingPhoto(Session.State) ? 1 : 0);
            m_textSceneCaption.text = G.R(TEXT_COLLECTED) + "   " + count + " / " + capacity;
            m_btnStarAction.gameObject.SetActive(true);
            m_btnStarAction.interactable = true;
            m_btnStarAction.transform.localPosition = Vector3.down * 937;
            m_textStarAction.text = G.R(m_data.Album ? TEXT_BACK_TO_BOARD : TEXT_BACK_TO_RESULT);
            m_unprinted.Clear();
            for (int i = 0; i < PageSize; i++) ShowSlot(i, page * PageSize + i + 1, capacity);
        }
        private partial void OnClickStarSkipBtn()
        {
            if (m_stage == Stage.Reveal) Enter(Stage.Fitting, forward: true);
            else if (m_stage is Stage.Fan or Stage.Welcome) Enter(Stage.Sign, forward: true);
            else if (m_stage is Stage.Cafe or Stage.Chat) Enter(Stage.Toast, forward: true);
            else if (m_stage == Stage.Training) Enter(Stage.SideStage);
            else if (m_stage is Stage.LightUp or Stage.Chorus) Enter(Stage.Selfie);
            else if (m_stage == Stage.Backstage) Enter(Stage.Choose, forward: true);
            else if (m_stage is Stage.Intro or Stage.Solo or Stage.Duet or Stage.Live)
            {
                m_music?.Stop();
                m_musicId = 0;
                Enter(Stage.Camera, forward: true);
            }
        }

        void Choose(int index)
        {
            if (Leaving) return;
            if (m_stage == Stage.Fitting) { SelectShade(index); return; }
            if (m_stage == Stage.Training) { HitBeat(index); return; }
            if (m_stage == Stage.SideStage) { PickColor(index); return; }
            if (m_stage != Stage.Choose) return;
            m_choice = index;
            m_data.Draft.Remember(m_row.Choices[index], false);
            Sound(m_row.Tunes[index]);
            Draw();
        }

        void StartShow()
        {
            if (m_stage == Stage.Choose) Enter(Stage.Ignite);
        }

        private partial void OnClickStarActionBtn()
        {
            if (Leaving) return;
            if (InAlbum)
            {
                SavePhoto();
                return;
            }
            if (InGrid)
            {
                if (m_data.Album) Close();
                else Result(Session.State.Photos[Session.State.Photos.Count - 1], false);
                return;
            }
            switch (m_stage)
            {
                case Stage.Toast: Clink(); break;
                case Stage.Sign: SignOrPose(); break;
                case Stage.Selfie: Snap(); break;
                case Stage.Training: Enter(Stage.SideStage); break;
                case Stage.SideStage: Enter(Stage.LightUp); break;
                case Stage.Fitting: LeaveTo(Stage.Bottle); break;
                case Stage.Bottle: Spray(); break;
                case Stage.Campaign: Snap(); break;
                case Stage.Choose: StartShow(); break;
                case Stage.Camera: Snap(); break;
                case Stage.Result:
                    if (m_submitting || Pending || Staying || m_develop || m_seconds <= .6f) return;
                    m_data.Origins(Prizes.Select(prize => prize.Icon.transform.position).ToArray());
                    Stay();
                    break;
            }
        }

        void Claim()
        {
            m_submitting = true;
            // 领取音效由棋盘在 ClaimSchedule 里起播，可能接着用本窗口刚用过的声道：先交还，关窗时才不会把它停掉。
            Sound(0);
            StopOverlays();
            if (m_data.Board.ClaimSchedule()) Close();
            else m_submitting = false;
        }

        private partial void OnClickStarAltBtn()
        {
            if (Leaving || Staying || Settling && m_develop) return;
            if (m_stage is Stage.Bottle or Stage.Campaign) Enter(Stage.Fitting);
            else if (IsEncore && m_stage == Stage.Selfie)
            {
                Enter(Stage.SideStage);
                Overlay(SOUND_RETRY);
            }
            else if (m_stage is Stage.Sign or Stage.Selfie) ResetSignature();
            else if (m_stage == Stage.Camera) { Music(Shot(Stage.Backstage).Music); Enter(Stage.Choose); }
            else if (Settling) Grid((m_day - 1) / PageSize);
            else if (InAlbum) Grid(m_gridPage);
        }

        void Snap()
        {
            if (Leaving || m_stage is not (Stage.Camera or Stage.Cheers or Stage.Selfie or Stage.Campaign) || m_submitting
                || m_row.RequiresInk && m_ink == null) return;
            m_submitting = true;
            if (m_data.Board.Photograph(m_day, m_row.Choices[m_choice], m_ink))
            {
                m_data.Draft.Clear();
                var photo = Session.State.Photos[Session.State.Photos.Count - 1];
                // 前四天按下就响快门，画面淡到白才换到结算。快门和碰杯叠播。
                if (!OwnsFrame) Overlay(Shot(Stage.Result).Sound);
                Leave(() => Result(photo, true));
            }
            else if (m_stage == Stage.Cheers) Enter(Stage.Toast);
            m_submitting = false;
        }

        void Album(int index)
        {
            if (index < 0 || index >= Session.State.Photos.Count) return;
            Print(Session.State.Photos[index], true);
            m_textStarAlt.text = G.R(TEXT_BACK_TO_ALBUM);
        }

        void Result(SchedulePhoto photo, bool snap)
        {
            m_snapped = m_develop = snap;
            float before = Time.realtimeSinceStartup;
            Print(photo, false, snap);
            // 合成照片要占掉一帧里的一大段，不从相纸升起的时间里扣。
            if (snap && Framed) m_seconds -= Time.realtimeSinceStartup - before;
            if (!snap && !OwnsFrame && m_photo != null)
                ShowDiaryPhotoStamp();
            if (!snap || !OwnsFrame) return;
            SetRewardVisible(false);
            Sound(Shot(Stage.Result).Sound);
        }

        void Print(SchedulePhoto photo, bool album, bool forward = false)
        {
            int schedule = Session.Rules.Schedules[photo.Day].Id;
            if (m_row?.Id != schedule) Load(schedule);
            m_choice = m_row.Choices.IndexOf(photo.Choice);
            Enter(Stage.Result, album ? StarView.Album : StarView.Show, forward);
            m_photo = GetPrint(photo, m_row);
            m_rimgPhotograph.texture = m_photo;
            if (m_photo == null)
            {
                // 没有成片就不能领取，也要能离开。
                m_textSceneCaption.text = G.R(TEXT_ASSET_MISSING);
                m_btnStarExit.gameObject.SetActive(true);
                return;
            }
            m_textPhotoTitle.text = G.R(m_row.PhotoTitleTextId);
            StampCard(m_stamp, m_textStamp, m_row, 1);
            m_textPhotoNumber.text = $"NO.{photo.Day:000}";
            // 前四天的“已入册”只在结算显示，相册里仍写选项名。
            m_textSceneCaption.text = m_current.CaptionTextId != 0 && (OwnsFrame || !album)
                ? ShotText(m_current.CaptionTextId) : G.R(m_row.NameTextIds[m_choice]);
            if (album)
            {
                // 入册贴纸只贴在当天的照片上。
                if (photo.Day == Session.State.Day) ShowDiaryPhotoStamp();
                int count = Session.State.Photos.Count - (MergeGame.HasPendingPhoto(Session.State) ? 1 : 0);
                m_textSceneLine.text = G.R(TEXT_COLLECTED) + "   " + count + " / " + Session.Rules.Days.Count;
                // 标题和收录数与网格同高，相纸占满中间。
                Place(m_textSceneTitle, 540, 195, TITLE_SIZE);
                Place(m_textSceneLine, 540, 345, CAPTION_SIZE);
                Place(m_textSceneCaption, 540, 440, CAPTION_SIZE);
            }
            m_btnStarAction.interactable = album && !Pending;
        }

        private void ShowDiaryPhotoStamp()
        {
            m_imgDiaryCollected.gameObject.SetActive(true);
            DrawSticker(1, 1);
        }

        void SavePhoto()
        {
            if (Pending || m_photo == null) return;
            try
            {
                string directory = ExportDirectoryForTests ?? Path.Combine(Application.persistentDataPath, "StarAlbum");
                Directory.CreateDirectory(directory);
                string file = $"NO.{m_row.Day:000}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.png";
                File.WriteAllBytes(Path.Combine(directory, file), m_photo.EncodeToPNG());
                m_textSceneNote.text = G.R(TEXT_SAVED);
                Debug.Log("StarAlbum: " + Path.Combine(directory, file));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                m_textSceneNote.text = G.R(TEXT_SAVE_FAILED);
            }
        }

        internal static string ExportDirectoryForTests;

        protected override void OnDestroy()
        {
            m_closed = true;
            ReleaseBoardShot();
            if (m_show != null) GameModule.ResourceModule.UnloadAsset(m_show);
            ReleaseSelfie();
            ReleaseMirror();
            m_music?.Stop();
            m_sound?.Stop();
            StopOverlays();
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
