using System.Linq;
using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 4 天：快闪店（转场）→ 片名和对白 → 试色 → 试香 → 喷雾 → 取景。坐标取自策划版 index.html 里第 4 天的演出脚本，时刻在 StarShowSettings。
    public partial class StarScheduleUI
    {
        private const int SOUND_MIST = 1100376;
        // 转场里响起片名的提示音；对白快完时翻到试色；喷洒后水雾散开。都从各自镜头开始算起。
        private const float SHOP_CHIME = .61f, FITTING_FLIP = 3.59f, MIST_AT = .68f;
        private const int MIRROR_WIDTH = StarLipColor.MIRROR_WIDTH, MIRROR_HEIGHT = StarLipColor.MIRROR_HEIGHT;

        bool IsCampaign => m_row.Template == MergeScheduleTemplate.Campaign;
        // 涂好的试妆图和它的色号，换色时画在同一张上，留到结算。
        RenderTexture m_lips;
        int m_lipShade;
        Color[] m_shadeTops, m_shadeMiddles, m_shadeBottoms;
        float m_colorTime = -1;

        private partial void OnClickPumpBtn() => Spray();

        void Spray()
        {
            // 两个入口只开启一次喷雾。回到试色后必须再次确认并重新喷洒。
            if (m_stage == Stage.Bottle && !m_submitting) Enter(Stage.Mist);
        }

        void PrepareCampaign()
        {
            m_btnStarSkip.gameObject.SetActive(m_stage == Stage.Reveal);
            m_textSceneTitle.color = m_textSceneCaption.color = Color.white;
            if (m_stage != Stage.Campaign) ReleaseSelfie();
            if (m_stage == Stage.Result) ReleaseLips();
            if (m_stage is Stage.Fitting or Stage.Bottle or Stage.Campaign)
                m_data.Draft.RememberShade(m_row.Choices[m_choice], m_stage.Value);
            switch (m_stage)
            {
                case Stage.Reveal:
                    // 片名淡出时第一句对白已经在淡入，各用各的文字节点。
                    m_subtitle = m_show.BubblesOf(m_row.Template, Stage.Reveal)[0];
                    m_lines = m_show.BubblesOf(m_row.Template, Stage.Reveal).Skip(1).ToArray();
                    m_textSceneTitle.text = G.R(m_row.TitleTextId);
                    SeatBubble(m_textSceneCaption, m_subtitle, ShotText(m_current.CaptionTextId));
                    SeatBubble(m_textSceneLine, m_lines[0], ShotText(m_current.LaterTitleTextId));
                    SeatBubble(m_textSceneNote, m_lines[1], ShotText(m_current.LaterCaptionTextId));
                    break;
                case Stage.Fitting: PrepareFitting(); break;
                case Stage.Bottle:
                case Stage.Mist:
                    // 点下喷洒后标题和按钮跟着淡出，点不了。
                    var bottle = Shot(Stage.Bottle);
                    m_textSceneTitle.text = G.R(m_row.TitleTextId);
                    m_textSceneCaption.text = ShotText(bottle.CaptionTextId);
                    Place(m_textSceneCaption, 540, 494, 48);
                    ShowAction(2050, ShotText(bottle.ActionTextId));
                    if (m_stage == Stage.Bottle) ShowRetry(2241, 345);
                    break;
                case Stage.Campaign:
                    var plate = m_assets.Get(m_row.Photo);
                    var backdrop = m_assets.Get(m_row.BlurBackdrop);
                    if (plate == null || backdrop == null) { MissingArt(); return; }
                    m_imgScene.sprite = m_imgStarCover.sprite = backdrop;
                    m_preview = m_composer.Compose(plate, m_row, m_row.Choices[m_choice], null);
                    m_rimgSelfie.texture = m_preview;
                    m_rimgSelfie.rectTransform.anchoredPosition = Vector2.up * (1200 - StarLights.PHOTO_Y);
                    m_textSceneTitle.text = G.R(m_row.TitleTextId);
                    Place(m_textSceneCaption, 540, 366, 43);
                    // 没有描边，与框里的文字同样处理。
                    m_seated.Add(m_textSceneCaption);
                    m_btnShutter.gameObject.SetActive(true);
                    m_btnShutter.transform.localPosition = Vector3.up * (1200 - StarLights.SHUTTER_Y);
                    ShowAction(1973, ShotText(m_current.ActionTextId));
                    ShowRetry(2187, 322);
                    break;
            }
        }

        void ShowAction(float y, string text)
        {
            m_btnStarAction.gameObject.SetActive(true);
            m_btnStarAction.transform.localPosition = Vector3.up * (1200 - y);
            m_textStarAction.text = text;
        }

        // “重新试色”，底框见 DrawRetry，点击范围比底框大一圈。
        void ShowRetry(float y, float width)
        {
            m_btnStarAlt.gameObject.SetActive(true);
            var alt = (RectTransform)m_btnStarAlt.transform;
            alt.anchoredPosition = Vector2.up * (1200 - y);
            alt.sizeDelta = new Vector2(width, 110);
            Caption(m_textStarAlt, m_textStarAlt.rectTransform.anchoredPosition, 39, Color.white);
        }

        // 顺着演出进来时，画面显出来以后才有“重新试色”。
        void DrawRetry(bool shown, float y, float width)
        {
            m_btnStarAlt.gameObject.SetActive(shown);
            if (shown) ShowPill(y, width, 88, 2, StarLights.Rgb(0x113737, .549f), StarLights.Rgb(0xfffce2, .812f), 1);
            else m_audience.Alt = null;
        }

        void PrepareFitting()
        {
            if (m_assets.Get(m_current.Image) == null) { MissingArt(); return; }
            m_shadeTops ??= m_row.SwatchGradients.Select(shade => StarPhotoComposer.Hue(shade.Top)).ToArray();
            m_shadeMiddles ??= m_row.SwatchGradients.Select(shade => StarPhotoComposer.Hue(shade.Middle)).ToArray();
            m_shadeBottoms ??= m_row.SwatchGradients.Select(shade => StarPhotoComposer.Hue(shade.Bottom)).ToArray();
            ShowAction(2129, ShotText(m_current.ActionTextId));
            var options = Options;
            for (int i = 0; i < options.Length; i++)
            {
                var (button, label) = (options[i].Button, options[i].Label);
                float x = (i - 1) * StarLights.SHADE_GAP;
                var hit = (RectTransform)button.transform;
                hit.anchoredPosition = new Vector2(x, 1200 - 1794);
                hit.sizeDelta = new Vector2(234, 313);
                label.rectTransform.anchoredPosition = new Vector2(x, 1200 - 1898);
                var edge = label.GetComponent<Outline>();
                edge.effectColor = StarLights.Rgb(0x492235);
                edge.effectDistance = new Vector2(2.5f, -2.5f);
            }
        }

        void SelectShade(int i)
        {
            m_choice = i;
            m_colorTime = m_clock;
            m_data.Draft.RememberShade(m_row.Choices[i], Stage.Fitting);
            Sound(m_row.Tunes[i]);
            Draw();
        }

        void DrawCampaign(float t)
        {
            var style = m_show.PopUp;
            var frame = new StarLights.CampaignFrame { Stage = m_stage.Value, Age = t, Panel = Appear, Pick = m_choice, Style = style };
            // 从点下“就用这一色”或快门算起的秒数，没点时为负。
            float left = Leaving ? m_style.Hold - m_leaveLeft : -1;
            m_audience.Bubbles.Clear();
            switch (m_stage)
            {
                case Stage.Shop: Cue(SHOP_CHIME, Shot(Stage.Reveal).Sound); break;
                case Stage.Reveal:
                    float push = Mathf.SmoothStep(0, 1, t / 3.75f);
                    FrameImage(m_imgScene, 546 - 16 * push, 1194 + 53 * push, 1096 + 78 * push);
                    float title = m_subtitle.Appear.Smooth(t) * (1 - m_subtitle.Vanish.Smooth(t));
                    m_title.Fade = title;
                    ShowBubble(m_textSceneCaption, m_subtitle, 0, title);
                    Speak(m_textSceneLine, m_lines[0], t);
                    Speak(m_textSceneNote, m_lines[1], t);
                    m_btnStarSkip.gameObject.SetActive(t < style.SkipUntil);
                    Cue(FITTING_FLIP, Shot(Stage.Fitting).Sound);
                    break;
                case Stage.Fitting:
                    if (Leaving) frame.Panel = 1 - style.FittingAway.Smooth(left);
                    DrawFitting(t, ref frame);
                    break;
                case Stage.Bottle:
                    m_title.Fade = m_toast.Fade = m_actionFade.alpha = frame.Panel;
                    DrawRetry(!m_fadesIn || t >= style.BottleRetryAt, 2241, 329);
                    break;
                case Stage.Mist:
                    m_title.Fade = m_toast.Fade = m_actionFade.alpha = frame.Panel = 1 - style.BottleAway.Smooth(t);
                    if (frame.Panel <= 0) m_btnStarAction.gameObject.SetActive(false);
                    float pressed = style.Press.Smooth(t) * (1 - style.Release.Smooth(t));
                    m_imgScene.rectTransform.anchoredPosition = m_sceneOrigin + Vector2.down * (style.PressDepth * pressed);
                    Cue(MIST_AT, SOUND_MIST);
                    break;
                case Stage.Campaign:
                    float width = 1 + (m_fadesIn ? style.SettleZoom * (1 - style.Settle.Out(t)) : 0);
                    float flash = Leaving ? style.Flash.Smooth(left) : 0;
                    m_rimgSelfie.rectTransform.localScale = Vector3.one * ((width + style.FlashZoom * flash) * 1014 / 1015);
                    frame.Viewfinder = 1 - style.ViewfinderShrink * flash;
                    // 按下快门，“重新试色”立刻收掉。
                    DrawRetry(!Leaving && (!m_fadesIn || t >= style.PhotoRetryAt), 2187, 306);
                    var shade = m_row.BackdropGradient;
                    (frame.Top, frame.Middle, frame.Bottom) =
                        (StarPhotoComposer.Hue(shade.Top), StarPhotoComposer.Hue(shade.Middle), StarPhotoComposer.Hue(shade.Bottom));
                    m_rig.Campaign(frame, m_clock, false);
                    break;
            }
            m_rig.gameObject.SetActive(m_stage == Stage.Campaign);
            m_audience.Campaign(frame, m_clock, true);
        }

        void DrawFitting(float t, ref StarLights.CampaignFrame frame)
        {
            var style = m_show.PopUp;
            var size = m_rimgMirror.rectTransform.rect.size;
            float zoom = Mathf.Max(m_viewSize.x / size.x, m_viewSize.y / size.y) * (1 + (m_fadesIn ? style.OpenZoom * (1 - style.Open.Smooth(t)) : 0));
            m_rimgMirror.rectTransform.localScale = Vector3.one * zoom;

            // 换色先回到没涂的原唇，再从左往右抹上新颜色。
            float since = m_clock - m_colorTime;
            PaintLips(m_choice, style.Wipe.Out(since));

            float pixel = size.y / MIRROR_HEIGHT * zoom, stroke = style.Stroke.Linear(since);
            frame.Brush = new Vector2(540 + (433 + 145 * stroke - MIRROR_WIDTH * .5f) * pixel, 1200 + (796 - 22 * stroke - MIRROR_HEIGHT * .5f) * pixel);
            frame.BrushSize = .77f * pixel;
            frame.BrushAlpha = frame.Pulse = Mathf.Sin(Mathf.PI * style.Beat.Linear(since));
            (frame.Tops, frame.Middles, frame.Bottoms) = (m_shadeTops, m_shadeMiddles, m_shadeBottoms);

            m_title.Fade = m_actionFade.alpha = frame.Panel;
            var options = Options;
            for (int i = 0; i < options.Length; i++)
            {
                bool on = i == m_choice;
                StarFont.Size(options[i].Label, on ? 47 : 41);
                options[i].Label.color = StarLights.Rgb(on ? 0xffeebc : 0xfffbfc, frame.Panel);
            }
        }

        /// <summary>更新镜中的唇色：<paramref name="shade"/> 从左往右抹在没涂的原唇上，<paramref name="progress"/> 从 0 到 1。</summary>
        void PaintLips(int shade, float progress)
        {
            var bare = m_assets.Get(m_current.Image);
            if (m_lips == null || m_lipShade != shade)
            {
                m_lips = m_composer.Mirror(bare, m_row, shade, shade, 1, m_lips);
                m_lipShade = shade;
            }
            m_rimgMirror.texture = bare.texture;
            m_rimgLip.texture = m_lips;
            m_rimgLip.gameObject.SetActive(progress > 0);
            var area = StarLipColor.MirrorArea;
            float left = (float)area.xMin / MIRROR_WIDTH, width = (float)area.width / MIRROR_WIDTH * progress;
            float bottom = 1 - (float)area.yMax / MIRROR_HEIGHT, height = (float)area.height / MIRROR_HEIGHT;
            m_rimgLip.uvRect = new Rect(left, bottom, width, height);
            m_rimgLip.rectTransform.anchorMin = new Vector2(left, bottom);
            m_rimgLip.rectTransform.anchorMax = new Vector2(left + width, bottom + height);
        }

        void ReleaseLips()
        {
            if (m_lips == null) return;
            m_rimgMirror.texture = m_rimgLip.texture = null;
            m_composer.Release(m_lips);
            m_lips = null;
        }
    }
}
