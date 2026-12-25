using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 粉丝见面会：递卡 → 在纪念卡上签名 → 取景。坐标和时刻取自策划版 performance.js 的 welcome、signing、camera。
    public partial class StarScheduleUI
    {
        private const int TEXT_OUTSIDE_CARD = 51000768;
        // 镜头表每个阶段只有一个音效，阶段内后来响起的写在这里。
        private const int SOUND_PAPER_B = 1100254;
        private const int SOUND_INK_FINISH = 1100255;
        private const int SOUND_POP = 1100280;
        private const int SOUND_GLITTER = 1100283;
        private const int SOUND_REWARD = 1100284;
        private const int SOUND_RETRY = 1100285;

        bool IsFanMeeting => m_row.Template == MergeScheduleTemplate.FanMeeting;
        // 第 5、6 天每帧自己铺背景、标题区和遮罩，不走前四天的布局。
        bool OwnsFrame => IsFanMeeting || IsEncore;
        StarLights.ShowFrame m_frame;
        // m_cuedTo：阶段内这一刻之前该响的都响过了，见 Cue。
        float m_hintStart, m_presetStart, m_presetDuration, m_cuedTo;
        bool m_paper;

        private partial void OnClickStarPresetBtn() => SignForMe();

        // 第 5、6 天共用的标题区、文字样式和次按钮位置。
        void PrepareFrame(bool skippable)
        {
            bool show = m_view == StarView.Show;
            m_frame = new StarLights.ShowFrame { Stage = m_stage.Value, Header = show ? 1 : 0 };
            m_btnStarSkip.gameObject.SetActive(skippable);
            if (m_stage != Stage.Selfie) ReleaseSelfie();
            m_imgScene.color = Color.white;
            // 相册页面会换到别的日程，文字样式回到窗口原样。
            m_textSceneTitle.color = m_textSceneCaption.color = m_textSceneLine.color = Color.white;
            m_textSceneNote.color = show ? new Color(1, .9f, .7f) : Color.white;
            m_textSceneNote.resizeTextMaxSize = show ? 41 : 48;
            m_textSceneTitle.resizeTextMaxSize = 82;
            m_textSceneCaption.resizeTextMaxSize = 43;
            StyleLine(55, false);
            if (!show) return;
            m_textSceneNote.text = G.R(TEXT_DAY, m_day);
            m_textSceneNote.rectTransform.anchoredPosition = Vector2.up * 1084;
            m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 971;
            m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * 850;
            PlaceAlt(0, 383);
            if (m_stage == Stage.Result) PrepareSettlement();
        }

        void PrepareFanMeeting()
        {
            PrepareFrame(m_stage == Stage.Welcome);
            m_presetStart = -1;
            if (m_view != StarView.Show) return;
            switch (m_stage)
            {
                case Stage.Welcome:
                    m_textSceneLine.text = "";
                    break;
                case Stage.Sign:
                    OpenPad(new Color32(230, 185, 149, 255), TEXT_OUTSIDE_CARD);
                    m_hintStart = 0;
                    m_pad.Show(m_ink);
                    CardSigned(m_ink);
                    break;
                case Stage.Selfie:
                    if (!FrameSelfie()) return;
                    Say(m_textSceneLine.text, 1621);
                    PlaceSelfie();
                    break;
            }
        }

        void PlaceSelfie()
        {
            m_rimgSelfie.rectTransform.anchoredPosition = Vector2.up * 194;
            m_btnShutter.transform.localPosition = Vector3.down * 604;
            m_btnStarAction.transform.localPosition = Vector3.down * 788;
            m_frame.Pills = new[] { (540f, 383f) };
        }

        void DrawFanMeeting(float t)
        {
            switch (m_stage)
            {
                case Stage.Welcome:
                    // 从露台招呼拉到完整递卡构图；屏幕更宽时放大到盖住左右屏边。
                    float open = StarLights.Ease(.22f, 2.65f, t), push = StarLights.Ease(3.65f, 6, t);
                    float x = 91 * (1 - open) - 36 * push, y = 1150 - 80 * push;
                    var size = m_imgCast.sprite.rect.size;
                    size *= Mathf.Max(1080 + 260 * (1 - open) + 88 * push, m_viewSize.x + 2 * Mathf.Abs(x)) / size.x;
                    m_imgCast.rectTransform.sizeDelta = size;
                    m_imgCast.rectTransform.anchoredPosition = new Vector2(x, 1200 - y);
                    m_frame.Top = y - size.y * .5f;
                    m_frame.Height = size.y;
                    FrameImage(m_imgScene, 540, 1200, 1080);
                    if (t < 2.7f) break;
                    if (m_cuedTo < 2.7f) Say(ShotText(m_current.LineTextId), 2045);
                    float fade = StarLights.Ease(2.7f, 3, t);
                    FadeLine(2010 + 35 * (1 - fade), fade);
                    Cue(2.91f, SOUND_POP);
                    break;
                case Stage.Sign:
                    CoverScene(1.04f);
                    RestoreHint();
                    if (m_presetStart >= 0)
                    {
                        float drawn = Mathf.Clamp01((t - m_presetStart) * 1000 / m_presetDuration);
                        m_pad.Reveal(Mathf.SmoothStep(0, 1, drawn));
                        if (drawn < 1) break;
                        m_presetStart = -1;
                        Sound(SOUND_INK_FINISH);
                    }
                    else if (m_ink == null) m_pad.Demo(t - m_hintStart);
                    break;
                case Stage.Selfie: DrawSelfie(t); break;
                case Stage.Result: DrawPrints(); break;
            }
            m_rig.gameObject.SetActive(true);
            m_rig.FanMeeting(m_frame, m_clock, false);
            m_audience.FanMeeting(m_frame, m_clock, true);
        }

        void DrawSelfie(float t)
        {
            CoverScene(1.08f);
            m_rimgSelfie.rectTransform.localScale = Vector3.one * (1030f / 1015 * (1.07f - .07f * StarLights.Ease(0, .7f, t)));
        }

        // 结算和相册页面共用取景的背景。
        void DrawPrints()
        {
            CoverScene(1.08f);
            if (Settling) DrawPolaroid();
        }

        // 背景铺满竖版构图后再放大的倍数。
        void CoverScene(float zoom)
        {
            var size = m_imgScene.sprite.rect.size;
            FrameImage(m_imgScene, 540, 1200, 2400 * zoom * size.x / size.y);
        }

        // 进入镜头后到点响一次，同一镜头可以有几个时刻。
        void Cue(float at, int sound)
        {
            if (m_cuedTo < at && m_seconds >= at) Overlay(sound);
        }

        void StyleLine(int size, bool bubble)
        {
            m_textSceneLine.resizeTextMaxSize = size;
            m_textSceneLine.GetComponent<Outline>().enabled = !bubble;
            m_textSceneLine.rectTransform.sizeDelta = new Vector2(bubble ? 800 : 975, 99);
        }

        /// <summary>对白放进奶油色对白框，框宽跟着文字。换对白时调一次，淡入和移动每帧用 <see cref="FadeLine"/>。</summary>
        void Say(string text, float y)
        {
            StyleLine(48, true);
            m_textSceneLine.text = text;
            // preferredWidth 按字号算，不看自适应后的 48。
            m_frame.LineWidth = Mathf.Clamp(m_textSceneLine.preferredWidth * 48 / m_textSceneLine.fontSize + 159, 538, 942);
            FadeLine(y, 1);
        }

        void FadeLine(float y, float alpha)
        {
            m_textSceneLine.color = new Color(.325f, .196f, .345f, alpha);
            m_textSceneLine.rectTransform.anchoredPosition = Vector2.up * (1200 - y);
            m_frame.LineY = y;
            m_frame.LineAlpha = alpha;
        }

        /// <summary>操作提示：描边白字，不带框。</summary>
        void Tell(string text, float y)
        {
            StyleLine(46, false);
            m_textSceneLine.text = text;
            m_textSceneLine.color = Color.white;
            m_textSceneLine.rectTransform.anchoredPosition = Vector2.up * (1200 - y);
            m_frame.LineWidth = 0;
        }

        // 次按钮的中心横坐标（相对画面中线）和底框宽度，点击范围比底框大一圈。
        void PlaceAlt(float x, float width)
        {
            var rect = (RectTransform)m_btnStarAlt.transform;
            rect.anchoredPosition = new Vector2(x, -1004);
            rect.sizeDelta = new Vector2(width + 20, 143);
        }

        // 没有签名时只能一键签名；有了就同时给一起合影、一键签名和重写。
        void CardSigned(ScheduleInk ink)
        {
            m_ink = ink;
            m_data.Draft.RememberInk(m_row.Choices[m_choice], ink, false);
            var shot = SignShot(ink);
            bool signed = ink != null;
            m_hintExpires = 0;
            m_textSceneCaption.text = ShotText(shot.CaptionTextId);
            if (signed) Say(ShotText(shot.LineTextId), 1658);
            else Tell(ShotText(shot.LineTextId), 1658);
            m_btnStarAction.gameObject.SetActive(true);
            m_btnStarAction.transform.localPosition = Vector3.down * (signed ? 788 : 920);
            m_textStarAction.text = ShotText(shot.ActionTextId);
            m_btnStarPreset.gameObject.SetActive(signed);
            m_textStarPreset.text = ShotText(Shot(Stage.Sign).ActionTextId);
            m_btnStarAlt.gameObject.SetActive(signed);
            m_textStarAlt.text = ShotText(shot.AltTextId);
            PlaceAlt(190, 334);
            m_frame.Pills = signed ? new[] { (350f, 334f), (730f, 334f) } : null;
        }

        void SignForMe()
        {
            if (m_pad.Writing) { SigningHint(StarSigningPad.TEXT_LIFT_PEN); return; }
            m_pad.Show(StarSigningPrint.Signature, 0);
            CardSigned(StarSigningPrint.Signature);
            var shot = Shot(Stage.Flower);
            m_presetStart = m_seconds;
            m_presetDuration = shot.Duration;
            Sound(shot.Sound);
        }

        // 每次落笔两种纸声交替；一键签名还在描时落笔，描笔到此为止。
        void PaperSound()
        {
            m_presetStart = -1;
            m_paper = !m_paper;
            Sound(m_paper ? Shot(Stage.Pen).Sound : SOUND_PAPER_B);
        }

        void RewriteCard()
        {
            m_pad.Show(null);
            CardSigned(null);
            m_presetStart = -1;
            m_hintStart = m_seconds;
        }
    }
}
