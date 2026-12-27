using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 2 天：衣帽间（转场）→ 片名 → 对白 → 碰杯。坐标取自策划版 index.html 里第 2 天的演出脚本，时刻在 StarShowSettings。
    public partial class StarScheduleUI
    {
        StarShowSettings.Bubble m_subtitle;
        StarShowSettings.Bubble[] m_lines;

        private partial void OnClickGlassesBtn() => Clink();

        // 两个入口只开启同一段镜头。进入 Clink 后两处都不再接受点击，杯响后才触发一次快门。
        void Clink()
        {
            if (!CanTap()) return;
            if (m_stage == Stage.Toast && !m_submitting) Enter(Stage.Clink);
        }

        internal void PreparePicnic()
        {
            if (m_stage == Stage.Result) return;
            bool glasses = m_stage is Stage.Toast or Stage.Clink or Stage.Cheers;
            m_btnStarSkip.gameObject.SetActive(!glasses);
            m_btnStarAction.gameObject.SetActive(m_stage is Stage.Toast or Stage.Clink);
            m_btnStarAction.transform.localPosition = Vector3.down * 810;
            m_textSceneTitle.color = Color.white;
            if (m_stage == Stage.Toast) m_data.Draft.Remember(m_row.Choices[m_choice], true);
            if (glasses)
            {
                var pair = Art(m_current.Image);
                var backdrop = Art(m_row.BlurBackdrop);
                if (pair == null || backdrop == null)
                {
                    m_btnGlasses.gameObject.SetActive(false);
                    MissingArt();
                    return;
                }
                // 虚化图上叠一层很淡的原图。
                m_imgStarCover.sprite = backdrop;
                m_imgStarCover.color = Color.white;
                m_imgScene.color = new Color(1, 1, 1, .21f);
                m_rimgLeft.texture = m_rimgRight.texture = pair.texture;
                m_rimgLeft.uvRect = new Rect(0, 0, .5f, 1);
                m_rimgRight.uvRect = new Rect(.5f, 0, .5f, 1);
            }
            switch (m_stage)
            {
                case Stage.Cafe:
                case Stage.Chat:
                    // 片名在对白画面淡入时才淡完，两个镜头都摆。
                    m_subtitle = m_show.BubblesOf(m_row.Template, Stage.Cafe)[0];
                    m_textSceneTitle.text = G.R(m_row.TitleTextId);
                    SeatBubble(m_textSceneCaption, m_subtitle, ShotText(Shot(Stage.Cafe).CaptionTextId));
                    if (m_stage == Stage.Cafe) break;
                    m_lines = m_show.BubblesOf(m_row.Template, Stage.Chat);
                    SeatBubble(m_textSceneLine, m_lines[0], ShotText(m_current.TitleTextId));
                    SeatBubble(m_textSceneNote, m_lines[1], ShotText(m_current.CaptionTextId));
                    break;
                case Stage.Toast:
                case Stage.Clink:
                    // 点下碰杯后标题和按钮跟着淡出，点不了。
                    var toast = Shot(Stage.Toast);
                    m_textSceneTitle.text = ShotText(toast.TitleTextId);
                    m_textSceneCaption.text = ShotText(toast.CaptionTextId);
                    m_textStarAction.text = ShotText(toast.ActionTextId);
                    Place(m_textSceneCaption, 540, 546, 112);
                    break;
            }
        }

        internal void DrawPicnic(float t, float q)
        {
            var frame = new StarLights.PicnicFrame { Stage = m_stage.Value };
            m_audience.Bubbles.Clear();
            // 片名的声音在转场里就响，比片名出现早一点。
            if (m_stage == Stage.Closet) Cue(m_show.Cafe.ChimeAt, Shot(Stage.Cafe).Sound);
            else if (m_stage is Stage.Cafe or Stage.Chat) DrawTalk(t, ref frame);
            else DrawToast(t, q, ref frame);
            m_rig.gameObject.SetActive(m_rig.Floats != null);
            m_rig.Picnic(frame, m_clock, false);
            m_audience.Picnic(frame, m_clock, true);
        }

        void DrawTalk(float t, ref StarLights.PicnicFrame frame)
        {
            var motion = m_show.Cafe;
            bool chat = m_stage == Stage.Chat;
            float run = t + (chat ? Shot(Stage.Cafe).Duration * .001f : 0), z = motion.Pan.Smooth(run);
            float talk = frame.Talk = chat ? motion.Talk.Smooth(t) : 0;
            var pan = z * motion.PanMove;
            FrameImage(m_imgScene, 540 + pan.x, 1246 + pan.y, 1110 + pan.z);
            // 片名随镜头上移，被淡入的对白画面盖住。
            float title = m_subtitle.Appear.Smooth(run) * (1 - m_subtitle.Vanish.Smooth(run)) * (1 - talk), up = motion.TitleRise * z;
            m_title.Fade = title;
            m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * (1200 - TitlePlace().Y + up);
            ShowBubble(m_textSceneCaption, m_subtitle, -up, title);
            if (!chat) return;
            var push = motion.ChatPush.Linear(t) * motion.ChatMove;
            FrameImage(m_imgCast, 500 + push.x, 1265 + push.y, 1264 + push.z);
            m_imgCast.color = new Color(1, 1, 1, talk);
            Speak(m_textSceneLine, m_lines[0], t, talk);
            Speak(m_textSceneNote, m_lines[1], t, talk);
        }

        void DrawToast(float t, float q, ref StarLights.PicnicFrame frame)
        {
            var motion = m_show.Cafe;
            bool waiting = m_stage == Stage.Toast;
            // 从点下碰杯算起的秒数，举杯时为负。
            float since = waiting ? -1 : m_stage == Stage.Clink ? t : t + Shot(Stage.Clink).Duration * .001f;
            float up = waiting ? motion.Raise.Out(t) : 1, stay = 1 - motion.Leave.Smooth(since);
            float contact = waiting ? 0 : m_stage == Stage.Clink ? q : 1, recoil = motion.Recoil.Smooth(since);
            m_title.Fade = m_toast.Fade = frame.Viewfinder = stay;
            m_actionFade.alpha = up * stay;
            if (stay <= 0) m_btnStarAction.gameObject.SetActive(false);
            frame.Zoom = 1 - motion.Shrink * contact;
            frame.Flash = motion.Flash.Smooth(since);
            m_actionSpark.ButtonSparks(m_clock);

            // x 是离相碰处还有多远，y 是杯沿的高度。
            float spread = (1 - contact) * motion.ClinkMove.x + (1 - up) * motion.RaiseMove.x + recoil * motion.RecoilMove.x;
            float baseline = 1269 - up * motion.RaiseMove.y - contact * motion.ClinkMove.y + recoil * motion.RecoilMove.y;
            void Glass(RawImage image, int side)
            {
                // V2 原画左右各 768×1024，以各自杯沿为旋转参照。
                float k = 1.15f + contact * .045f;
                var angle = Quaternion.Euler(0, 0, side * (.035f + .09f * contact - .045f * recoil) * Mathf.Rad2Deg);
                float bob = 7 * Mathf.Sin(2.5f * m_clock + (side > 0 ? 2 : 0)) * stay;
                var pivot = new Vector3(side * (spread + 194), 1200 - baseline - bob);
                image.rectTransform.sizeDelta = new Vector2(768, 1024) * k;
                image.rectTransform.localRotation = angle;
                image.rectTransform.localPosition = pivot + angle * new Vector3(side < 0 ? -77 : 102, -153) * k;
            }
            Glass(m_rimgLeft, -1);
            Glass(m_rimgRight, 1);
        }
    }
}
