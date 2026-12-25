using System.Linq;
using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 1 天首演：后台 → 选色 → 点亮 → 登台、独唱、对唱、合唱 → 取景。坐标和颜色取自策划版 index.html 里的首演脚本，时刻和移动多少在 StarShowSettings。
    public partial class StarScheduleUI
    {
        // 点亮途中远处传来的欢呼。镜头表一个镜头只有一个音效，阶段内后来响起的写在这里。
        private const int SOUND_FAR_FANS = 1100370;
        // 后台三件道具的间隔、大小，和它们在订单里的先后：第二、三、一单。
        private const float LOOK_GAP = 169, LOOK_SIZE = 117;
        // 取景的“换色重演”。
        private const float REPLAY_Y = 2241, REPLAY_WIDTH = 302, REPLAY_HEIGHT = 84;

        bool IsConcert => m_row.Template == MergeScheduleTemplate.Concert;
        StarJewel m_jewel;
        // 当前镜头开始时，从点亮算起已经过了多少秒。灯光的节拍跨镜头连续。
        float m_showLead;

        void PrepareConcert()
        {
            m_textSceneTitle.color = m_textSceneLine.color = Color.white;
            StarFont.Size(m_textSceneNote, 48);
            m_textSceneNote.color = StarLights.Rgb(0xfff5e3);
            m_rig.transform.localScale = Vector3.one;
            m_rig.transform.localPosition = Vector3.zero;
            if (m_view != StarView.Show || m_stage == Stage.Result) return;
            int ignite = Shot(Stage.Ignite).Id;
            m_showLead = m_shots.Where(shot => shot.Id >= ignite && shot.Id < m_current.Id).Sum(shot => shot.Duration) * .001f;
            switch (m_stage)
            {
                case Stage.Backstage:
                    Place(m_textSceneCaption, 540, 168, 43);
                    // 没有描边，与框里的文字同样处理：StyleTitles 不给它描，换镜头时还原。
                    m_seated.Add(m_textSceneCaption);
                    Place(m_textSceneLine, 540, 2040, 56);
                    Place(m_textSceneNote, 540, 2182, 55);
                    break;
                case Stage.Choose:
                    m_colorTime = float.MinValue;
                    PaintJewel();
                    Place(m_textSceneNote, 540, 2281, 36);
                    break;
                case Stage.Ignite:
                    // 选色的文字和按钮跟着淡出，点不了。
                    var choose = Shot(Stage.Choose);
                    m_textSceneTitle.text = ShotText(choose.TitleTextId);
                    m_textSceneNote.text = ShotText(choose.NoteTextId);
                    Place(m_textSceneNote, 540, 2281, 36);
                    m_textStarAction.text = ShotText(choose.ActionTextId);
                    m_btnStarAction.gameObject.SetActive(true);
                    var options = Options;
                    for (int i = 0; i < options.Length; i++)
                    {
                        options[i].Label.gameObject.SetActive(true);
                        options[i].Label.text = G.R(m_row.NameTextIds[i]);
                    }
                    break;
                case Stage.Intro:
                    Place(m_textSceneCaption, 540, 143, 40);
                    break;
                case Stage.Camera:
                    var alt = (RectTransform)m_btnStarAlt.transform;
                    alt.anchoredPosition = Vector2.up * (1200 - REPLAY_Y);
                    alt.sizeDelta = new Vector2(REPLAY_WIDTH + 12, 119);
                    Caption(m_textStarAlt, m_textStarAlt.rectTransform.anchoredPosition, 37, Color.white);
                    break;
            }
        }

        // 星星按当前颜色着色，贴在后台原画上，跟着原画缩放。
        void PaintJewel()
        {
            m_jewel ??= new StarJewel(m_composer, m_imgScene.sprite, m_tones.Length);
            var rect = m_rimgJewel.rectTransform;
            rect.anchorMin = m_jewel.Anchor.min;
            rect.anchorMax = m_jewel.Anchor.max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            m_rimgJewel.texture = m_jewel.Face(m_choice, m_tones[m_choice], m_lights[m_choice], m_deeps[m_choice]);
        }

        // 前四天次按钮的圆角底框，画在按钮后面那一层。
        void ShowPill(float y, float width, float height, float thick, Color fill, Color edge, float alpha) => m_audience.Alt =
            new StarLights.Pill { Y = y, Width = width, Height = height, Thick = thick, Fill = fill, Edge = edge, Alpha = alpha };

        void DrawConcert(float t, float q)
        {
            float panel = Appear, show = m_showLead + t;
            var motion = m_show.Debut;
            Vector3 solo = q * motion.SoloMove, duet = q * motion.DuetMove;
            switch (m_stage)
            {
                case Stage.Backstage:
                    var back = q * motion.BackstageMove;
                    Cast(540 + back.x, 1167 + back.y, m_viewSize.x + back.z);
                    m_title.Fade = panel;
                    m_textSceneCaption.color = StarLights.Rgb(0xffdcaf, panel);
                    foreach (var piece in new[] { m_imgLook0, m_imgLook1, m_imgLook2, m_imgLook3 }) piece.color = new Color(1, 1, 1, .95f * panel);
                    RiseLine(m_textSceneLine, StarLights.Rgb(0xffe7cb), 2040, motion.FirstLine.Smooth(t));
                    RiseLine(m_textSceneNote, Color.white, 2182, motion.SecondLine.Smooth(t));
                    break;
                case Stage.Choose:
                case Stage.Ignite:
                    if (m_stage == Stage.Ignite) panel = 1 - motion.ChooseAway.Smooth(t);
                    DrawWings(t, panel);
                    break;
                case Stage.Intro:
                    DrawEntrance(show);
                    panel = motion.Title.Smooth(show) * (1 - motion.TitleAway.Smooth(show));
                    m_title.Fade = panel;
                    m_textSceneCaption.color = StarLights.Rgb(0xfff3cd, panel);
                    break;
                case Stage.Solo: FrameImage(m_imgCast, 458 + solo.x, 1260 + solo.y, 1353 + solo.z); break;
                case Stage.Duet: FrameImage(m_imgCast, 583 + duet.x, 1222 + duet.y, 1245 + duet.z); break;
                case Stage.Live:
                    var near = motion.LiveIn.Out(t) * motion.LiveMove;
                    Cast(540 + near.x + motion.Sway * Mathf.Sin(show * motion.SwaySpeed), 1300 + near.y, 1014 + near.z);
                    break;
                case Stage.Camera:
                    var settle = (m_fadesIn ? motion.Settle.Smooth(t) : 1) * motion.SettleMove;
                    Cast(540 + settle.x, 1086 + settle.y, m_viewSize.x + settle.z);
                    m_title.Fade = m_actionFade.alpha = m_altFade.alpha = panel;
                    ShowPill(REPLAY_Y, REPLAY_WIDTH, REPLAY_HEIGHT, 2, StarLights.Rgb(0x1d153d, .573f), StarLights.Rgb(0xfffde3, .667f), panel);
                    break;
            }
            // 舞台的背景缓缓推拉。
            if (m_stage is Stage.Intro or Stage.Solo or Stage.Duet or Stage.Live or Stage.Camera)
                m_imgScene.rectTransform.localScale = Vector3.one * (1.04f + .04f * Mathf.Sin(1.4f * (m_stage == Stage.Camera ? 7.4f + .22f * m_clock : show)));

            var shade = m_row.BackdropGradient;
            var frame = new StarLights.ConcertFrame
            {
                Stage = m_stage.Value, Age = t, Show = show, Panel = panel, Spread = m_clock - m_colorTime,
                Shut = m_stage == Stage.Camera && Leaving ? m_style.Hold - m_leaveLeft : -1,
                Pick = m_choice, Tones = m_tones, Lights = m_lights, Deeps = m_deeps,
                Top = StarPhotoComposer.Hue(shade.Top), Middle = StarPhotoComposer.Hue(shade.Middle), Bottom = StarPhotoComposer.Hue(shade.Bottom),
                LookGap = LOOK_GAP, Looks = Mathf.Min(4, Session.Rules.Days[m_day - 1].OrderIds.Count),
                Confetti = m_style?.Confetti ?? 0, ConfettiTime = t - (m_style?.ConfettiAt ?? 0), Style = motion
            };
            m_rig.gameObject.SetActive(true);
            m_rig.Concert(frame, m_clock, false);
            m_audience.Concert(frame, m_clock, true);

            // 登台镜头的音效是迸发，合唱镜头的是欢呼，都不在镜头开头响。
            if (m_stage == Stage.Ignite) Cue(motion.FarFansAt, SOUND_FAR_FANS);
            else if (m_stage == Stage.Intro) Cue(motion.BurstAt, m_current.Sound);
            else if (m_stage == Stage.Duet) Cue(motion.FansAt, Shot(Stage.Live).Sound);
        }

        // 台词从略低处淡入，y 是淡入前的高度。
        void RiseLine(Text label, Color color, float y, float shown)
        {
            color.a = shown;
            label.color = color;
            label.rectTransform.anchoredPosition = Vector2.up * (1200 - y + m_show.Debut.LineRise * shown);
        }

        // 点亮时镜头推向星星，看台灯和星光跟着原画走，选色的界面留在原位淡出。
        void DrawWings(float t, float panel)
        {
            var motion = m_show.Debut;
            float push = m_stage == Stage.Ignite ? motion.Push.Smooth(t) : 0, zoom = 1 + motion.PushZoom * push;
            var scene = m_imgScene.rectTransform;
            scene.localScale = Vector3.one * zoom;
            scene.anchoredPosition = m_sceneOrigin * zoom + Vector2.down * (motion.PushDrop * push);
            m_rig.transform.localScale = Vector3.one * (zoom * scene.sizeDelta.x / 1080);
            m_rig.transform.localPosition = scene.anchoredPosition;
            m_title.Fade = m_actionFade.alpha = panel;
            m_textSceneNote.color = StarLights.Rgb(0xe8ddff, panel);
            bool faded = m_stage == Stage.Ignite && panel <= 0;
            var options = Options;
            for (int i = 0; i < options.Length; i++)
            {
                var label = options[i].Label;
                bool on = i == m_choice;
                StarFont.Size(label, on ? 47 : 41);
                label.color = new Color(1, 1, 1, panel) * (on ? m_lights[i] : Color.white);
                label.gameObject.SetActive(!faded);
            }
            m_btnStarAction.gameObject.SetActive(!faded);
        }

        // 三人同底图的像素分区，分别入场，共享纹理。
        void DrawEntrance(float show)
        {
            void Member(RawImage actor, int index, float start, float width, float height)
            {
                var (foot, size, shown) = StarLights.Member(m_show.Debut, index, show);
                actor.texture = m_imgCast.sprite.texture;
                actor.uvRect = new Rect(start / 1536, 0, width / 1536, 1);
                actor.color = new Color(1, 1, 1, shown);
                actor.rectTransform.sizeDelta = new Vector2(width / 1024, 1) * (height * size);
                actor.rectTransform.anchoredPosition = new Vector2(foot.x - 540, 1200 - foot.y + height * size * .5f);
            }
            Member(m_rimgLeft, 0, 80, 399, 949);
            Member(m_rimgRight, 2, 1030, 464, 944);
            Member(m_rimgVocal, 1, 487, 528, 1148);
        }
    }
}
