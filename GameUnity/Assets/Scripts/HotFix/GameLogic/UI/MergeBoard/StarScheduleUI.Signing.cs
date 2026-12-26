using System;
using System.Linq;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 3 天：对白 → 签名 → 合影取景。坐标取自策划版 index.html 里第 3 天的演出脚本，时刻在 StarShowSettings。
    public partial class StarScheduleUI
    {
        private const int TEXT_OUTSIDE_POCKET = 51000678;
        // 转场里响起对白的提示音；对白快完时翻到签名页；一键签名描到爱心、描完。都从各自镜头开始算起。
        private const float TALK_CHIME = .55f, PAGE_FLIP = 4.16f, HEART_CLOTH = 1.29f, INK_DONE = 2.04f;
        // 对白时左上角那张昨天的照片。
        private const float YESTERDAY_SCALE = .245f;

        /// <summary>签名页的样子：没落笔，正在写或正在描，写好了。</summary>
        enum Page { Blank, Marking, Signed }

        bool IsSigning => m_row.Template == MergeScheduleTemplate.Signing;
        ScheduleInk m_ink;
        StarSigningPad m_pad;
        RenderTexture m_preview;
        float m_hintExpires;
        Page m_page;

        // 签名镜头的文字分两组：未落笔取签名镜头，落笔后取落笔镜头。
        MergeShotConfig SignShot(ScheduleInk ink) => Shot(ink == null ? Stage.Sign : Stage.Pen);

        internal void PrepareSigning()
        {
            m_btnStarSkip.gameObject.SetActive(m_stage is Stage.Terrace or Stage.Fan);
            if (m_stage != Stage.Selfie) ReleaseSelfie();
            m_textSceneTitle.color = m_textSceneCaption.color = new Color(1, .98f, .88f);
            switch (m_stage)
            {
                case Stage.Fan:
                    m_lines = m_show.BubblesOf(m_row.Template, Stage.Fan);
                    SeatBubble(m_textSceneTitle, m_lines[0], ShotText(m_current.TitleTextId));
                    SeatBubble(m_textSceneCaption, m_lines[1], ShotText(m_current.LaterTitleTextId));
                    SeatBubble(m_textSceneLine, m_lines[2], ShotText(m_current.LaterCaptionTextId));
                    ShowYesterday();
                    break;
                case Stage.Sign:
                case Stage.Flower:
                    OpenPad(StarLights.Rgb(0xfff9d2, .86f), TEXT_OUTSIDE_POCKET, false, SignatureChanged);
                    m_hintExpires = 0;
                    // 顺着演出进来的，等画面淡入完再示范。
                    m_hintStart = m_fadesIn ? m_show.Signing.DemoAt : 0;
                    if (m_stage == Stage.Flower)
                    {
                        m_pad.Show(ScheduleInk.Flower, 0);
                        ShowPage();
                    }
                    else
                    {
                        m_pad.Show(m_ink);
                        SignatureChanged(m_ink);
                    }
                    break;
                case Stage.Selfie:
                    if (!FrameSelfie()) return;
                    m_btnShutter.transform.localPosition = Vector3.up * (1200 - 1866);
                    m_btnStarAction.transform.localPosition = Vector3.up * (1200 - 2105);
                    Place(m_textSceneCaption, 540, 1654, 52);
                    break;
            }
        }

        /// <param name="onCard">签在纪念卡上：笔迹边缘平滑，写到签名区外就抬笔；为假时签在布上。</param>
        void OpenPad(Color32 guide, int outsideText, bool onCard, Action<ScheduleInk> changed)
        {
            if (m_pad != null) return;
            m_pad = m_rectSigning.gameObject.AddComponent<StarSigningPad>();
            m_pad.Areas = StarSigningPrint.Areas(m_row.InkAreas);
            m_pad.Tones = m_row.InkTones.Select(tone => (Color32)StarPhotoComposer.Hue(tone)).ToArray();
            m_pad.Widths = m_row.InkWidths;
            m_pad.Smooth = m_pad.LiftsPen = m_pad.OnPaper = onCard;
            m_pad.Guide = guide;
            m_pad.OutsideText = outsideText;
            m_pad.Changed = changed;
            m_pad.Hint = SigningHint;
            m_pad.PenSound = PenSound;
            m_pad.CanWrite = CanTap;
        }

        // 每次落笔两种笔触声交替；第 5 天一键签名还在描时落笔，描笔到此为止。
        void PenSound()
        {
            m_presetStart = -1;
            m_oddStroke = !m_oddStroke;
            var pen = Shot(Stage.Pen);
            Sound(m_oddStroke ? pen.Sound : pen.LaterSounds[0]);
        }

        // 合影取景，和成片用同一张合成图。没有底片、签名日没有签名时进行不下去。
        bool FrameSelfie()
        {
            var plate = Art(m_row.Photo);
            if (plate == null || m_row.RequiresInk && m_ink == null)
            {
                MissingArt();
                return false;
            }
            if (IsEncore) m_data.Draft.RememberWings(m_row.Choices[m_choice], true);
            else m_data.Draft.RememberInk(m_row.Choices[m_choice], m_ink, true);
            m_preview = m_composer.Compose(plate, m_row, m_row.Choices[m_choice], m_ink);
            m_rimgSelfie.texture = m_preview;
            m_btnShutter.gameObject.SetActive(true);
            m_btnStarAction.gameObject.SetActive(true);
            m_btnStarAlt.gameObject.SetActive(m_current.AltTextId != 0);
            return true;
        }

        void ShowYesterday()
        {
            foreach (var photo in Session.State.Photos)
            {
                if (photo.Day != m_day - 1) continue;
                var row = StarScheduleBook.OnDay(Session, photo.Day);
                m_photo = GetPrint(photo, row);
                if (m_photo == null) return;
                m_rimgPhotograph.texture = m_photo;
                m_textPhotoNumber.text = $"NO.{photo.Day:000}";
                m_textPhotoTitle.text = G.R(row.PhotoTitleTextId);
                StampCard(m_stamp, m_textStamp, row, 1);
                var card = m_imgPrint.rectTransform;
                card.anchoredPosition = new Vector2(-381, 866);
                card.localScale = Vector3.one * YESTERDAY_SCALE;
                card.localRotation = Quaternion.Euler(0, 0, 6);
                m_imgPrint.gameObject.SetActive(true);
                return;
            }
        }

        internal void DrawSigning(float t, float q)
        {
            var motion = m_show.Signing;
            var frame = new StarLights.SigningFrame { Stage = m_stage.Value };
            // 从点下一起合影或快门算起的秒数，没点时为负。
            float left = Leaving ? m_style.Hold - m_leaveLeft : -1;
            m_audience.Bubbles.Clear();
            switch (m_stage)
            {
                case Stage.Terrace: Cue(TALK_CHIME, Shot(Stage.Fan).Sound); break;
                case Stage.Fan:
                    FrameImage(m_imgCast, 540 - 7*q, 1222 + 57*q, 1228 + 37*q);
                    m_cardFade.alpha = motion.Yesterday.Smooth(t) * (1 - motion.YesterdayAway.Smooth(t));
                    Speak(m_textSceneTitle, m_lines[0], t);
                    Speak(m_textSceneCaption, m_lines[1], t);
                    Speak(m_textSceneLine, m_lines[2], t);
                    Cue(PAGE_FLIP, Shot(Stage.Sign).Sound);
                    break;
                case Stage.Sign:
                case Stage.Flower: DrawPage(t, q, left, ref frame); break;
                case Stage.Selfie:
                    float width = 1 + motion.SettleZoom * (1 - motion.Settle.Smooth(t)) + motion.FlashZoom * (Leaving ? motion.Flash.Smooth(left) : 0);
                    m_rimgSelfie.rectTransform.localScale = Vector3.one * (.98f * width);
                    frame.Viewfinder = 1 - motion.ViewfinderShrink * (Leaving ? motion.Viewfinder.Smooth(left) : 0);
                    var shade = m_row.BackdropGradient;
                    (frame.Top, frame.Middle, frame.Bottom) =
                        (StarPhotoComposer.Hue(shade.Top), StarPhotoComposer.Hue(shade.Middle), StarPhotoComposer.Hue(shade.Bottom));
                    m_rig.Signing(frame, m_clock, false);
                    break;
            }
            m_rig.gameObject.SetActive(m_stage == Stage.Selfie);
            m_audience.Signing(frame, m_clock, true);
        }

        // 镜头推拉时口袋上的虚线框、笔迹和落笔范围跟着原画一起缩放；标题和按钮留在原位。
        void DrawPage(float t, float q, float left, ref StarLights.SigningFrame frame)
        {
            var motion = m_show.Signing;
            float zoom = 1 + (m_fadesIn ? motion.OpenZoom * (1 - motion.Open.Smooth(t)) : 0) + (Leaving ? motion.PushZoom * motion.Push.Smooth(left) : 0);
            var scene = m_imgScene.rectTransform;
            scene.localScale = Vector3.one * zoom;
            zoom *= scene.sizeDelta.x / 1080;
            m_rectSigning.localScale = new Vector3(zoom, zoom, 1);

            var page = PageNow;
            if (page != m_page)
            {
                // 落笔就收掉提示；轻点作废时提示留着，示范从头来。
                if (page == Page.Marking) m_hintExpires = 0;
                else if (page == Page.Blank) m_hintStart = t;
                ShowPage();
            }
            RestoreHint();
            if (m_stage == Stage.Flower)
            {
                m_pad.Reveal(q);
                Cue(HEART_CLOTH, m_current.LaterSounds[0]);
                Cue(INK_DONE, m_current.LaterSounds[1]);
            }
            else if (page == Page.Blank) m_pad.Demo(t - m_hintStart, m_clock);
            else if (page == Page.Signed) frame.Sparkles = motion.Sparkles;
            if (m_pad.Nib is { } nib) frame.Nib = new Vector2(540, 1200) + (nib - new Vector2(540, 1200)) * zoom;

            float header = Leaving ? 1 - motion.HeaderAway.Smooth(left) : 1, buttons = Leaving ? 1 - motion.ButtonsAway.Smooth(left) : 1;
            m_title.Fade = header;
            ShowBubble(m_textSceneCaption, m_lines[0], 0, header);
            m_actionFade.alpha = buttons;
            // 点下一起合影，重签立刻收掉。
            if (Leaving) m_btnStarAlt.gameObject.SetActive(false);
            if (m_btnStarAlt.gameObject.activeSelf) ShowPill(2208, 358, 98, 2, StarLights.Rgb(0x502535, .69f), StarLights.Rgb(0xfff6cd, .796f), 1);
            else m_audience.Alt = null;
        }

        Page PageNow => m_stage == Stage.Flower || m_pad.Writing ? Page.Marking : m_ink == null ? Page.Blank : Page.Signed;

        // 标题、说明框和按钮按签名页现在的样子摆。
        void ShowPage()
        {
            m_page = PageNow;
            bool signed = m_page == Page.Signed, written = signed || m_pad.Writing;
            m_lines = m_show.BubblesOf(m_row.Template, signed ? Stage.Pen : Stage.Sign);
            m_textSceneTitle.text = signed ? ShotText(Shot(Stage.Pen).TitleTextId) : G.R(m_row.TitleTextId);
            m_seated.Remove(m_textSceneCaption);
            SeatBubble(m_textSceneCaption, m_lines[0], m_hintExpires == 0 ? PageCaption : m_textSceneCaption.text);
            // 描笔时没有按钮。
            m_btnStarAction.gameObject.SetActive(m_stage != Stage.Flower);
            m_btnStarAction.transform.localPosition = Vector3.up * (1200 - (written ? 2030 : 2078));
            m_textStarAction.text = ShotText(Shot(written ? Stage.Pen : Stage.Sign).ActionTextId);
            m_btnStarAlt.gameObject.SetActive(written);
            m_textStarAlt.text = ShotText(Shot(Stage.Pen).AltTextId);
            var alt = (RectTransform)m_btnStarAlt.transform;
            alt.anchoredPosition = Vector2.up * (1200 - 2206);
            alt.sizeDelta = new Vector2(370, 117);
            Caption(m_textStarAlt, m_textStarAlt.rectTransform.anchoredPosition, 41, Color.white);
            StyleShot();
        }

        string PageCaption => ShotText(Shot(m_page switch { Page.Blank => Stage.Sign, Page.Marking => Stage.Flower, _ => Stage.Pen }).CaptionTextId);

        void SigningHint(int text)
        {
            m_textSceneCaption.text = G.R(text);
            m_hintExpires = m_clock + 1.6f;
        }

        void RestoreHint()
        {
            if (m_hintExpires == 0 || m_clock < m_hintExpires) return;
            m_hintExpires = 0;
            m_textSceneCaption.text = IsSigning ? PageCaption : ShotText(SignShot(m_ink).CaptionTextId);
        }

        void SignatureChanged(ScheduleInk ink)
        {
            m_ink = ink;
            m_data.Draft.RememberInk(m_row.Choices[m_choice], ink, false);
            ShowPage();
        }

        void SignOrPose()
        {
            if (m_pad.Writing) { SigningHint(StarSigningPad.TEXT_LIFT_PEN); return; }
            if (m_ink != null) LeaveTo(Stage.Selfie);
            else if (IsFanMeeting) SignForMe();
            else Enter(Stage.Flower);
        }

        void FinishFlower()
        {
            // 掉帧时描完的声音可能还没响。
            Cue(INK_DONE, m_current.LaterSounds[1]);
            m_ink = ScheduleInk.Flower;
            Enter(Stage.Sign);
        }

        void ResetSignature()
        {
            if (m_pad != null && m_pad.Writing) { SigningHint(StarSigningPad.TEXT_LIFT_PEN); return; }
            // 第 5 天签名页是重写，从取景回来则保留原笔迹。
            if (IsFanMeeting && m_stage == Stage.Sign) RewriteCard();
            else
            {
                if (IsSigning) m_ink = null;
                Enter(Stage.Sign);
            }
            Sound(MergeSounds.Retry);
        }

        void ReleaseSelfie()
        {
            if (m_preview == null) return;
            m_rimgSelfie.texture = null;
            m_composer.Release(m_preview);
            m_preview = null;
        }
    }
}
