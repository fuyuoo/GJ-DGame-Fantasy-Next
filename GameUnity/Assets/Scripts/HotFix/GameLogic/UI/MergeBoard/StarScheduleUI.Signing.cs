using System.Linq;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    public partial class StarScheduleUI
    {
        private const int TEXT_OUTSIDE_POCKET = 51000678;

        bool IsSigning => m_row.Template == MergeScheduleTemplate.Signing;
        ScheduleInk m_ink;
        StarSigningPad m_pad;
        Texture2D m_preview;
        float m_hintExpires;

        // 签名镜头的文字分两组：未落笔取签名镜头，落笔后取落笔镜头。
        MergeShotConfig SignShot(ScheduleInk ink) => Shot(ink == null ? Stage.Sign : Stage.Pen);

        void PrepareSigning()
        {
            m_btnStarSkip.gameObject.SetActive(m_stage is Stage.Terrace or Stage.Fan);
            if (m_stage != Stage.Selfie) ReleaseSelfie();
            m_textSceneTitle.color = m_textSceneCaption.color = new Color(1, .98f, .88f);
            m_textSceneTitle.resizeTextMaxSize = 79;
            m_textSceneCaption.resizeTextMaxSize = 46;
            switch (m_stage)
            {
                case Stage.Terrace:
                    m_textSceneTitle.text = G.R(m_row.TitleTextId);
                    m_textSceneCaption.text = G.R(m_row.PreparedTextId);
                    break;
                case Stage.Fan:
                    m_flash = .16f;
                    m_textSceneTitle.resizeTextMaxSize = 49;
                    m_textSceneTitle.rectTransform.anchoredPosition = new Vector2(100, 949);
                    m_textSceneCaption.rectTransform.anchoredPosition = new Vector2(-115, 764);
                    ShowYesterday();
                    break;
                case Stage.Sign:
                case Stage.Flower:
                    OpenPad(Color.white, TEXT_OUTSIDE_POCKET);
                    m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 1007;
                    m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * 874;
                    m_hintExpires = 0;
                    if (m_stage == Stage.Flower)
                    {
                        m_pad.Show(ScheduleInk.Flower, 0);
                        m_textSceneTitle.text = G.R(m_row.TitleTextId);
                    }
                    else
                    {
                        m_pad.Show(m_ink);
                        SignatureChanged(m_ink);
                    }
                    break;
                case Stage.Selfie:
                    if (!FrameSelfie()) return;
                    m_btnStarAction.transform.localPosition = Vector3.down * 870;
                    m_textSceneCaption.rectTransform.anchoredPosition = Vector2.down * 420;
                    break;
            }
        }

        void OpenPad(Color32 guide, int outsideText)
        {
            if (m_pad != null) return;
            m_pad = m_rectSigning.gameObject.AddComponent<StarSigningPad>();
            m_pad.Areas = StarSigningPrint.Areas(m_row.InkAreas);
            m_pad.Tones = m_row.InkTones.Select(tone => (Color32)StarPhotoComposer.Hue(tone)).ToArray();
            m_pad.Widths = m_row.InkWidths;
            m_pad.Guide = guide;
            m_pad.OutsideText = outsideText;
            m_pad.Changed = IsFanMeeting ? CardSigned : SignatureChanged;
            m_pad.Hint = SigningHint;
            m_pad.PenSound = IsFanMeeting ? PaperSound : () => Sound(Shot(Stage.Pen).Sound);
        }

        // 合影取景，和成片用同一张合成图。没有底片、签名日没有签名时进行不下去。
        bool FrameSelfie()
        {
            var plate = m_assets.Get(m_row.Photo);
            if (plate == null || m_row.RequiresInk && m_ink == null)
            {
                MissingArt();
                return false;
            }
            if (IsEncore) m_data.Draft.RememberWings(m_row.Choices[m_choice], true);
            else m_data.Draft.RememberInk(m_row.Choices[m_choice], m_ink, true);
            m_preview = StarPhotoComposer.Compose(plate, m_row, m_row.Choices[m_choice], m_ink);
            m_rimgSelfie.texture = m_preview;
            m_btnShutter.gameObject.SetActive(true);
            m_btnStarAction.gameObject.SetActive(true);
            m_btnStarAlt.gameObject.SetActive(true);
            return true;
        }

        void ShowYesterday()
        {
            foreach (var photo in Session.State.Photos)
            {
                if (photo.Day != m_day - 1) continue;
                var row = TbMergeScheduleConfig.DataMap[Session.Rules.Schedules[photo.Day].Id];
                m_photo = GetPrint(photo, row);
                if (m_photo == null) return;
                m_rimgPhotograph.texture = m_photo;
                m_textPhotoNumber.text = $"NO.{photo.Day:000}";
                m_textPhotoTitle.text = G.R(row.PhotoTitleTextId);
                m_textStamp.text = G.R(row.StampTextId);
                var card = m_imgPrint.rectTransform;
                card.anchoredPosition = new Vector2(-388, 853);
                card.localScale = Vector3.one * .245f;
                card.localRotation = Quaternion.Euler(0, 0, 6);
                m_imgPrint.gameObject.SetActive(true);
                return;
            }
        }

        void DrawSigning(float t, float q)
        {
            switch (m_stage)
            {
                case Stage.Terrace:
                    FrameImage(m_imgScene, 540, 1200, 4860 + 240 * q);
                    break;
                case Stage.Fan:
                    FrameImage(m_imgCast, 540 - 7*q, 1222 + 57*q, 1228 + 37*q);
                    if (t > 1.55f && m_imgPrint.gameObject.activeSelf) m_imgPrint.gameObject.SetActive(false);
                    m_textSceneTitle.color = new Color(.31f, .12f, .19f, Mathf.SmoothStep(0,1,t/.25f));
                    m_textSceneCaption.color = new Color(.31f, .12f, .19f, Mathf.SmoothStep(0,1,(t-2.74f)/.24f));
                    m_textSceneTitle.text = ShotText(t < 1.49f ? m_current.TitleTextId : m_current.LaterTitleTextId);
                    m_textSceneCaption.text = t > 2.74f ? ShotText(m_current.LaterCaptionTextId) : "";
                    break;
                case Stage.Sign: RestoreHint(); break;
                case Stage.Flower: m_pad.Reveal(q); break;
                case Stage.Selfie:
                    m_rimgSelfie.rectTransform.localScale = Vector3.one * (1.08f - .08f*q);
                    break;
            }
        }

        void SigningHint(int text)
        {
            m_textSceneCaption.text = G.R(text);
            m_hintExpires = m_clock + 1.6f;
        }

        void RestoreHint()
        {
            if (m_hintExpires == 0 || m_clock < m_hintExpires) return;
            m_hintExpires = 0;
            m_textSceneCaption.text = ShotText(SignShot(m_ink).CaptionTextId);
        }

        void SignatureChanged(ScheduleInk ink)
        {
            m_ink = ink;
            m_data.Draft.RememberInk(m_row.Choices[m_choice], ink, false);
            var shot = SignShot(ink);
            m_textSceneTitle.text = ink == null ? G.R(m_row.TitleTextId) : ShotText(shot.TitleTextId);
            m_textSceneCaption.text = ShotText(shot.CaptionTextId);
            m_btnStarAction.gameObject.SetActive(true);
            m_btnStarAction.transform.localPosition = Vector3.down * 856;
            m_textStarAction.text = ShotText(shot.ActionTextId);
            m_btnStarAlt.gameObject.SetActive(ink != null);
            m_textStarAlt.text = ShotText(shot.AltTextId);
        }

        void SignOrPose()
        {
            if (m_pad.Writing) { SigningHint(StarSigningPad.TEXT_LIFT_PEN); return; }
            if (m_ink != null) Enter(Stage.Selfie);
            else if (IsFanMeeting) SignForMe();
            else Enter(Stage.Flower);
        }

        void FinishFlower()
        {
            m_ink = ScheduleInk.Flower;
            Enter(Stage.Sign);
            Sound(1100207);
        }

        void ResetSignature()
        {
            if (m_pad != null && m_pad.Writing) { SigningHint(StarSigningPad.TEXT_LIFT_PEN); return; }
            if (IsFanMeeting)
            {
                // 签名页是重写，从取景回来则保留原笔迹。
                if (m_stage == Stage.Sign) RewriteCard();
                else Enter(Stage.Sign);
                Sound(SOUND_RETRY);
                return;
            }
            m_ink = null;
            Enter(Stage.Sign);
        }

        void ReleaseSelfie()
        {
            if (m_preview == null) return;
            m_rimgSelfie.texture = null;
            UnityEngine.Object.Destroy(m_preview);
            m_preview = null;
        }
    }
}
