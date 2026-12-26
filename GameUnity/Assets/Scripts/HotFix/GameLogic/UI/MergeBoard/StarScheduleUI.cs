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

        /// <summary>演出、结算或相册开着：棋盘照常运行，但不出提示音、不震动，关窗后也不补。</summary>
        internal static bool Showing => GameModule.UIModule.GetWindow<StarScheduleUI>() != null;

        // 通用文字不随日程或镜头变化；随日程或镜头变化的文字在明星日程表与日程镜头表。
        private const int TEXT_SKIP = 51000604;
        internal const int TEXT_ALBUM = 51000613;
        private const int TEXT_BACK_TO_BOARD = 51000614;
        private const int TEXT_SYNCING = 51000616;
        private const int TEXT_SAVED = 51000622;
        private const int TEXT_SAVE_FAILED = 51000623;
        internal const int TEXT_COLLECTED = 51000624;
        private const int TEXT_ASSET_MISSING = 51000629;
        internal const int TEXT_DAY = 51000635;
        internal const int TEXT_BACK_TO_ALBUM = 51000636;
        private const int TEXT_BACK_TO_RESULT = 51000640;
        private const int SOUND_CHIME = 1100221;
        private const int SOUND_PAGE = 1100399;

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
        // 照片、试妆镜和水晶星都由它画，图也归它释放。
        Material m_photoArt;
        StarPhotoComposer m_composer;
        RenderTexture m_photo;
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
            m_photoArt = GameModule.ResourceModule.LoadAsset<Material>(StarPhotoComposer.ART);
            m_composer = new StarPhotoComposer(m_photoArt);
            m_prints = new StarPrints(m_composer);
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
            m_mist = m_rimgMist.gameObject.AddComponent<StarMist>();
            var plate = m_rectSkipPlate.gameObject.AddComponent<StarLights>();
            plate.raycastTarget = false;
            plate.Skip();
            // Prefab 上写的是策划版字号，要在记下原样之前换算。
            foreach (var label in gameObject.GetComponentsInChildren<Text>(true)) StarFont.Size(label, label.resizeTextMaxSize);
            InitializeTitles();
            InitializeCard();
            FitViewport();
            m_textStarExit.text = "×";
            m_textStarSkip.text = G.R(TEXT_SKIP);
            m_day = Session.State.Day;
            int last = Session.State.Photos.Count - 1;
            if (m_data.Album)
            {
                if (MergeGame.HasPendingPhoto(Session.State)) last--;
                if (last < 0) { Close(); return; }
                Load(Session.Rules.Schedules[Session.State.Photos[last].Day].Id);
                Grid(true);
                return;
            }
            if (!MergeGame.SchedulePrepared(Session.Rules, Session.State)) { Close(); return; }
            Load(Session.Rules.Schedules[m_day].Id);
            m_data.Draft.Bind(Session, m_row);
            if (MergeGame.HasPendingPhoto(Session.State))
                Result(Session.State.Photos[last], false);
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
            // 碰杯时垫的是虚化背景，按原比例盖满，不拉伸。
            m_imgStarCover.rectTransform.sizeDelta = new Vector2(1080, 2400) * Mathf.Max(m_windowSize.x / 1080f, m_windowSize.y / 2400f);
            m_imgStarFlash.rectTransform.sizeDelta = m_viewSize;
            m_rig.rectTransform.sizeDelta = m_audience.rectTransform.sizeDelta = m_rimgMist.rectTransform.sizeDelta = m_viewSize;
            m_album?.Fit(m_viewSize, scale);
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
            // 碰杯时原图淡淡叠在虚化图上，位置取自策划版。
            if (m_stage is Stage.Toast or Stage.Clink or Stage.Cheers) FrameImage(m_imgScene, 540, 1212, 1148);
            else FrameImage(m_imgScene, 540, 1200, 1080);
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
            // 第 1 天从点亮到合唱、第 6 天点亮和副歌合起来，都正好一遍配乐，不循环。
            if (m_music != null) m_music.IsLoop = m_stage is not (Stage.Ignite or Stage.LightUp or Stage.Chorus);
        }

        void StopMusic()
        {
            m_music?.Stop();
            m_musicId = 0;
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
            ResetBubbles();
            m_stage = stage;
            m_view = view;
            m_seconds = m_cuedTo = 0;
            var shot = m_current = Shot(stage);
            bool grid = view == StarView.Grid, album = view == StarView.Album;
            bool camera = stage == Stage.Camera, print = stage == Stage.Result;
            // 相册页面有自己的背景，盖住演出画面，下面的不用再画。
            m_rectAlbumPage.gameObject.SetActive(grid || album);
            m_imgScene.gameObject.SetActive(view == StarView.Show);
            m_audience.gameObject.SetActive(view == StarView.Show);
            // 演出、结算和相册都没有返回按钮；素材缺失、进行不下去时由 MissingArt 露出来。
            m_btnStarExit.gameObject.SetActive(false);
            // 第 1 天的配乐等转场演完再起，见 EndCrossing。
            // 它的取景和结算没有配乐；结算那一行填的是棋盘大厅曲，相册页面照放。
            if (IsConcert && view == StarView.Show && (camera || print)) StopMusic();
            else if (m_lead == 0) Music(shot.Music);
            m_syncing = false;
            if (OwnsFrame) StopOverlays();
            if (!sounded) Sound(album ? SOUND_PAGE : stage switch
            {
                // 登台、合唱、咖啡馆片名、第 3 天对白、签名页和第 4 天片名、试色的声音不在镜头开头，见 DrawConcert、DrawPicnic、DrawSigning、DrawCampaign。
                Stage.Result or Stage.Cheers or Stage.Intro or Stage.Live or Stage.Cafe or Stage.Fan or Stage.Reveal or Stage.Fitting => 0,
                Stage.Sign when IsSigning => 0,
                Stage.Choose => SOUND_CHIME,
                _ => shot.Sound
            });
            // 杯音的尾韵和快门叠播，快门不会截断碰杯。
            if (stage == Stage.Cheers) Overlay(shot.Sound);
            if (stage is Stage.Choose or Stage.Camera)
                m_data.Draft.Remember(m_row.Choices[m_choice], stage == Stage.Camera);
            bool backstage = stage == Stage.Backstage, choose = stage == Stage.Choose;
            bool wings = choose || stage == Stage.Ignite;
            bool settling = print && view == StarView.Show;
            bool concert = IsConcert && !wings && !backstage && !print && !camera;
            bool glasses = stage is Stage.Toast or Stage.Clink or Stage.Cheers;
            var bg = IsCampaign ? (stage is Stage.Bottle or Stage.Mist or Stage.Reveal ? shot : Shot(Stage.Shop)) :
                IsSigning ? (stage is Stage.Sign or Stage.Flower ? shot : Shot(Stage.Terrace)) :
                IsPicnic ? Shot(Stage.Cafe) :
                IsFanMeeting && stage == Stage.Sign || stage == Stage.Training ? shot :
                wings ? Shot(Stage.Choose) : Shot(Stage.Stage);
            m_imgScene.sprite = m_assets.Get(Framed || backstage || IsPicnic && print || IsSigning && stage == Stage.Selfie ? m_row.BlurBackdrop : bg.Image);
            m_imgStarCover.sprite = wings || backstage ? null : m_imgScene.sprite;
            m_imgStarCover.color = wings || backstage ? new Color(.07f, .045f, .16f) : new Color(.3f, .22f, .4f);
            m_imgCast.color = stage == Stage.Intro ? Color.clear : Color.white;
            m_rimgVocal.gameObject.SetActive(stage == Stage.Intro);
            m_rimgLeft.gameObject.SetActive(stage == Stage.Intro || glasses);
            m_rimgRight.gameObject.SetActive(stage == Stage.Intro || glasses);
            m_btnGlasses.gameObject.SetActive(stage == Stage.Toast);
            m_imgScene.color = print && !Framed ? new Color(.37f, .28f, .48f) : Color.white;
            m_imgScene.rectTransform.localScale = Vector3.one;
            m_rimgJewel.gameObject.SetActive(wings);
            m_imgCast.gameObject.SetActive(!IsCampaign && (IsSigning ? stage == Stage.Fan : IsPicnic ? stage == Stage.Chat :
                IsFanMeeting ? stage == Stage.Welcome : IsEncore ? stage is Stage.SideStage or Stage.LightUp : !wings && !print));
            if (m_imgCast.gameObject.activeSelf)
                m_imgCast.sprite = m_assets.Get(backstage ? Shot(Stage.Huddle).Image : shot.Image);
            if (view == StarView.Show && m_imgScene.sprite == null || m_imgCast.gameObject.activeSelf && m_imgCast.sprite == null)
            {
                MissingArt();
                return;
            }
            // 镜头表的文字先铺上，各模板再改位置、样式或换成日程表的文字。
            m_textSceneTitle.text = settling ? G.R(m_row.SuccessTextId) :
                stage == Stage.Intro ? G.R(m_row.TitleTextId) : ShotText(shot.TitleTextId);
            m_textSceneCaption.text = ShotText(shot.CaptionTextId);
            m_textSceneCaption.color = StarLights.Rgb(0xfff5e3);
            var (titleY, titleSize) = TitlePlace();
            Place(m_textSceneTitle, 540, titleY, titleSize);
            Place(m_textSceneCaption, 540, 360, CAPTION_SIZE);
            m_textSceneLine.text = settling ? G.R(m_row.PrizeTitleTextId) : ShotText(shot.LineTextId);
            Place(m_textSceneLine, 540, print ? 1520 : 2010, 55);
            m_textSceneNote.text = ShotText(shot.NoteTextId);
            m_textSceneNote.rectTransform.anchoredPosition = Vector2.down * 960;
            m_btnStarSkip.gameObject.SetActive(backstage || concert);
            m_btnStarAction.gameObject.SetActive(choose || camera || print);
            m_btnStarAction.transform.localPosition = Vector3.down * (print ? 720 : camera ? 818 : 896);
            m_textStarAction.text = settling ? G.R(m_row.CollectTextId) : print ? G.R(m_row.SaveTextId) : ShotText(shot.ActionTextId);
            m_btnStarAlt.gameObject.SetActive(camera || settling);
            m_textStarAlt.text = settling ? G.R(TEXT_ALBUM) : ShotText(shot.AltTextId);
            m_btnStarPreset.gameObject.SetActive(false);
            m_btnCrystal.gameObject.SetActive(choose);
            m_btnShutter.gameObject.SetActive(camera);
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
                    piece.rectTransform.anchoredPosition = new Vector2((i - (lookCount - 1) * .5f) * LOOK_GAP, 1200 - StarLights.LOOK_Y);
                    piece.rectTransform.sizeDelta = Vector2.one * (LOOK_SIZE * StarLights.LOOK_SCALE);
                    // 第一单的帽子排在最后。
                    piece.sprite = m_assets.Get(MergeIcons.Piece(MergeOrders.Needs(Session.Rules, Session.State, ids[(i + 1) % lookCount])[0].PieceId));
                }
            }
            StyleCard();
            ShowPrizes(settling);
            m_rectSigning.gameObject.SetActive(stage is Stage.Sign or Stage.Flower);
            m_rimgSelfie.gameObject.SetActive(stage is Stage.Selfie or Stage.Campaign);
            m_btnPump.gameObject.SetActive(stage == Stage.Bottle);
            m_rimgMist.gameObject.SetActive(stage == Stage.Mist);
            m_rimgMirror.gameObject.SetActive(stage == Stage.Fitting);
            if (IsConcert) PrepareConcert();
            if (IsCampaign) PrepareCampaign();
            if (IsSigning) PrepareSigning();
            if (IsFanMeeting) PrepareFanMeeting();
            if (IsEncore) PrepareEncore();
            if (IsPicnic && !print) PreparePicnic(shot, glasses);
            StyleTitles();
            if (m_stage == null) return;
            FitScene();
            StyleShot();
            if (Framed) PreparePrint();
            StyleAlbum();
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
                var look = ResultLook;
                count.rectTransform.anchoredPosition = new Vector2(x + 71, 1200 - look.CountY + StarFont.CountRise(look.CountSize));
            }
        }

        void Draw()
        {
            if (m_view != StarView.Show) { DrawAlbum(); return; }
            float t = m_seconds;
            var shot = m_current;
            var stage = m_stage.Value;
            float q = shot.Duration > 0 ? Mathf.SmoothStep(0, 1, t * 1000 / shot.Duration) : Mathf.Clamp01(t / .61f);
            if (!OwnsFrame) m_textSceneLine.color = Color.white;
            if (IsConcert) DrawConcert(t, q);
            else if (IsCampaign && stage != Stage.Result) DrawCampaign(t);
            else if (IsFanMeeting) DrawFanMeeting(t);
            else if (IsEncore) DrawEncore(t);
            else if (IsPicnic && stage != Stage.Result) DrawPicnic(t, q);
            else if (IsSigning && stage != Stage.Result) DrawSigning(t, q);
            else
            {
                m_rig.gameObject.SetActive(false);
                m_audience.Tick(m_clock);
            }
            if (Framed) DrawPrint(m_snapped ? t : float.MaxValue);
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
            m_composer.Restore();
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
            if (m_view != StarView.Show) m_album.Tick(m_clock);
        }

        private partial void OnClickStarExitBtn() => Close();
        private partial void OnClickTone0Btn() => Choose(0);
        private partial void OnClickTone1Btn() => Choose(1);
        private partial void OnClickTone2Btn() => Choose(2);
        private partial void OnClickCrystalBtn() => StartShow();
        private partial void OnClickShutterBtn() => Snap();
        StarPrints m_prints;
        StarAlbumPage m_album;

        RenderTexture GetPrint(SchedulePhoto record, MergeScheduleConfig row)
        {
            var image = m_prints.Of(record);
            if (image != null) return image;
            var plate = m_assets.Get(row.Photo);
            if (plate == null) return null;
            image = m_composer.Compose(plate, row, record);
            m_prints.Add(record, image);
            return image;
        }

        /// <param name="fromTop">刚打开相册从顶部看起，从大图返回停在原位。</param>
        void Grid(bool fromTop)
        {
            // 看过其他日的照片后，回到打开相册时的音乐。
            if (m_albumSchedule == 0) m_albumSchedule = m_row.Id;
            if (m_row.Id != m_albumSchedule)
            {
                Load(m_albumSchedule);
                m_choice = 0;
            }
            Enter(Stage.Result, StarView.Grid);
            // 滚远的成片会释放，大图不再占着刚看过的那张。
            m_rimgPhotograph.texture = m_photo = null;
            m_btnStarAction.interactable = true;
            m_textStarAction.text = G.R(m_data.Album ? TEXT_BACK_TO_BOARD : TEXT_BACK_TO_RESULT);
            m_album.ShowGrid(fromTop);
        }
        private partial void OnClickStarSkipBtn()
        {
            if (m_stage == Stage.Reveal)
            {
                StopOverlays();
                Enter(Stage.Fitting, forward: true);
            }
            else if (m_stage is Stage.Fan or Stage.Welcome)
            {
                StopOverlays();
                Enter(Stage.Sign, forward: true);
            }
            else if (m_stage is Stage.Cafe or Stage.Chat) Enter(Stage.Toast, forward: true);
            else if (m_stage == Stage.Training) Enter(Stage.SideStage);
            else if (m_stage is Stage.LightUp or Stage.Chorus) Enter(Stage.Selfie);
            // 台词演完才响 chime，跳过时不响。
            else if (m_stage == Stage.Backstage) Enter(Stage.Choose, forward: true, sounded: true);
            else if (m_stage is Stage.Intro or Stage.Solo or Stage.Duet or Stage.Live)
            {
                StopOverlays();
                Enter(Stage.Camera, forward: true);
            }
        }

        void Choose(int index)
        {
            if (!CanTap()) return;
            if (m_stage == Stage.Fitting) { SelectShade(index); return; }
            if (m_stage == Stage.Training) { HitBeat(index); return; }
            if (m_stage == Stage.SideStage) { PickColor(index); return; }
            if (m_stage != Stage.Choose) return;
            m_choice = index;
            m_colorTime = m_clock;
            PaintJewel();
            m_data.Draft.Remember(m_row.Choices[index], false);
            Sound(m_row.Tunes[index]);
            Draw();
        }

        void StartShow()
        {
            if (!CanTap()) return;
            if (m_stage == Stage.Choose) Enter(Stage.Ignite);
        }

        private partial void OnClickStarActionBtn()
        {
            if (!CanTap()) return;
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
            if (m_data.Board.ClaimSchedule())
            {
                // 没有未确认的操作才能领取，照片此时已经确认，草稿用不着了。
                m_data.Draft.Clear();
                Close();
            }
            else m_submitting = false;
        }

        private partial void OnClickStarAltBtn()
        {
            if (!CanTap() || Staying || Settling && m_develop) return;
            if (m_stage is Stage.Bottle or Stage.Campaign)
            {
                StopOverlays();
                Enter(Stage.Fitting);
                Sound(SOUND_RETRY);
            }
            else if (IsEncore && m_stage == Stage.Selfie)
            {
                Enter(Stage.SideStage);
                Overlay(SOUND_RETRY);
            }
            else if (m_stage is Stage.Sign or Stage.Selfie) ResetSignature();
            else if (m_stage == Stage.Camera)
            {
                Music(Shot(Stage.Backstage).Music);
                Enter(Stage.Choose, sounded: true);
                Sound(SOUND_RETRY);
            }
            else if (Settling) Grid(true);
        }

        void Snap()
        {
            if (!CanTap() || m_stage is not (Stage.Camera or Stage.Cheers or Stage.Selfie or Stage.Campaign) || m_submitting
                || m_row.RequiresInk && m_ink == null) return;
            m_submitting = true;
            if (m_data.Board.Photograph(m_day, m_row.Choices[m_choice], m_ink))
            {
                var photo = Session.State.Photos[Session.State.Photos.Count - 1];
                // 前四天按下就响快门，画面淡到白才换到结算。快门和碰杯叠播。
                if (!OwnsFrame) Overlay(Shot(Stage.Result).Sound);
                Leave(() => Result(photo, true));
            }
            else if (m_stage == Stage.Cheers) Enter(Stage.Toast);
            m_submitting = false;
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
            if (album) m_album.ShowLarge();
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
            // 入册贴纸在相册里只贴当天的照片。
            if (album && photo.Day == Session.State.Day) ShowDiaryPhotoStamp();
            if (!album) m_textSceneCaption.text = m_current.CaptionTextId != 0 ? ShotText(m_current.CaptionTextId) : G.R(m_row.NameTextIds[m_choice]);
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
                File.WriteAllBytes(Path.Combine(directory, file), StarPhotoComposer.Encode(m_photo));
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
            m_music?.Stop();
            m_sound?.Stop();
            StopOverlays();
            m_composer?.Dispose();
            if (m_photoArt != null) GameModule.ResourceModule.UnloadAsset(m_photoArt);
            m_assets.Dispose();
        }
    }
}
