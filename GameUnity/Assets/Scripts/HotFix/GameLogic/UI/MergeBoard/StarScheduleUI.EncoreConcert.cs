using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 人气爆棚演唱会：训练室跟三拍 → 侧台选应援棒颜色 → 点亮 → 副歌 → 取景。坐标和时刻取自策划版 performance.js 的 training、sideStage、lightShow、chorus。
    public partial class StarScheduleUI
    {
        internal const int BEATS = 3;
        // 三个动作的名字和声音，各自连号；三段灯海的进度从点亮镜头的说明起连号。都由 StarScheduleConfigTests 查齐。
        internal const int TEXT_MOVE = 51000755;
        internal const int SOUND_MOVE = 1100265;
        private const int SOUND_TICK = 1100264;
        private const int SOUND_PASS = 1100268;
        private const int SOUND_CONFETTI = 1100275;

        bool IsEncore => m_row.Template == MergeScheduleTemplate.EncoreConcert;
        StarLights.EncoreFrame m_encore;
        Color[] m_deeps;
        bool m_picked, m_passed;
        // m_step：点亮到了第几段、副歌到了第几个动作，变了才换文字。
        int m_ticks, m_step;
        float m_hitAt, m_encoreFlash;

        (Button Button, Text Label)[] Options => new[]
            { (m_btnTone0, m_textTone0), (m_btnTone1, m_textTone1), (m_btnTone2, m_textTone2) };

        void PrepareEncore()
        {
            PrepareFrame(m_stage is Stage.Training or Stage.LightUp or Stage.Chorus);
            m_encore = new StarLights.EncoreFrame { Tones = m_tones, Lights = m_lights, Deeps = m_deeps, Pick = m_picked ? m_choice : -1 };
            if (m_view != StarView.Show) return;
            switch (m_stage)
            {
                case Stage.Training:
                    if (!OpenGrid(Shot(Stage.Huddle))) return;
                    m_ticks = 0;
                    m_passed = false;
                    ShowBeats();
                    Say(ShotText(m_current.LineTextId), 1680);
                    break;
                case Stage.SideStage:
                    m_data.Draft.RememberWings(m_picked ? m_row.Choices[m_choice] : 0, false);
                    ShowColors();
                    break;
                case Stage.LightUp:
                    m_step = 0;
                    break;
                case Stage.Chorus:
                    if (!OpenGrid(m_current)) return;
                    m_step = -1;
                    Overlay(SOUND_MOVE);
                    break;
                case Stage.Selfie:
                    if (FrameSelfie()) PlaceSelfie();
                    break;
            }
        }

        void DrawEncore(float t)
        {
            switch (m_stage)
            {
                case Stage.Training: DrawTraining(t); break;
                case Stage.SideStage:
                    CoverScene(1.04f);
                    // 人物图从屏幕顶边铺起，比 1080 宽的屏幕上放大到盖住左右屏边。
                    var size = m_imgCast.sprite.rect.size;
                    m_encore.FanScale = Mathf.Max(1, m_viewSize.x / 1080);
                    m_encore.FanTop = Mathf.Min(0, 1200 - m_viewSize.y * .5f);
                    size *= 1920 * m_encore.FanScale / size.y;
                    m_imgCast.rectTransform.sizeDelta = size;
                    m_imgCast.rectTransform.anchoredPosition = Vector2.up * (1200 - m_encore.FanTop - size.y * .5f);
                    break;
                case Stage.LightUp: DrawLightUp(t); break;
                case Stage.Chorus: DrawChorus(t); break;
                case Stage.Selfie: DrawSelfie(t); break;
                case Stage.Result: DrawPrints(); break;
            }
            m_rig.gameObject.SetActive(true);
            m_rig.EncoreConcert(m_frame, m_encore, m_clock, false);
            m_audience.EncoreConcert(m_frame, m_encore, m_clock, true);
        }

        void DrawTraining(float t)
        {
            float pan = StarLights.Ease(0, 1.7f, t), zoom = 1.18f - .18f * pan;
            FrameImage(m_imgScene, 540, 1200 - 120 * (1 - pan) * zoom, 1351 * zoom);
            m_encore.Reveal = StarLights.Ease(.52f, 1.46f, t);
            m_encore.Phase = Mathf.Repeat(t, 1);
            float sinceHit = m_clock - m_hitAt;
            m_encore.Kick = m_encore.Beat > 0 ? 1 - Mathf.Clamp01(sinceHit / .3f) : 0;
            ShowCell(m_encore.Beat, 1080 + 36 * m_encore.Kick);
            m_rimgVocal.color = new Color(1, 1, 1, m_encore.Reveal);
            if (!m_encore.Open && t >= 3)
            {
                m_encore.Open = true;
                ShowBeats();
            }
            if (!m_encore.Open) FadeLine(1680, m_encore.Reveal);
            if (m_encore.Beat < BEATS)
            {
                // 每个整秒响一下，开场的 3 秒里也响。
                if ((int)t == m_ticks) return;
                m_ticks = (int)t;
                Overlay(SOUND_TICK);
            }
            else if (!m_passed && sinceHit >= .2f)
            {
                m_passed = true;
                Overlay(SOUND_PASS);
            }
        }

        // 灯海由近到远分三段亮起，三人随后从暗场进入追光；最后闪白接副歌。
        void DrawLightUp(float t)
        {
            CoverScene(1.05f);
            m_encore.Age = t;
            float lit = StarLights.Ease(1.43f, 2.29f, t), zoom = 1 + .08f * lit, bright = Mathf.Min(1, .15f + .95f * lit);
            Cast(540, 1188 - 238 * zoom, 1040 * zoom);
            m_imgCast.color = new Color(bright, bright, bright);
            // 三段的进度文字在文本表里连号。
            int zone = Mathf.Min(2, (int)(t / StarLights.ZONE_DELAY));
            if (zone != m_step)
            {
                m_step = zone;
                m_textSceneCaption.text = ShotText(m_current.CaptionTextId + zone);
            }
            Cue(.8f, m_row.Tunes[m_choice]);
            Cue(1.6f, m_row.Tunes[m_choice]);
            m_encoreFlash = .75f * StarLights.Ease(2.72f, 3, t);
        }

        // 三个动作按 0、1、2 秒换格，第三个动作前插入第 4 格的主唱特写。
        void DrawChorus(float t)
        {
            CoverScene(1.04f);
            m_encore.Age = t;
            if (t < 1) ShowCell(0, 1100 - 20 * StarLights.Ease(0, .85f, t));
            else if (t < 1.65f) ShowCell(1, 1100 - 20 * StarLights.Ease(1, 1.85f, t));
            else if (t < 2) ShowCell(3, 1110);
            else ShowCell(2, 1080 + 16 * StarLights.Ease(2.12f, 5, t));
            int move = Mathf.Min(BEATS, (int)t);
            if (move != m_step)
            {
                m_step = move;
                // 屏幕更宽时画面放大，动作名跟着画面下边走，不压在人物脚上。
                if (move < BEATS) Say($"0{move + 1}   {G.R(TEXT_MOVE + move)}", m_frame.Top + m_frame.Height + 160);
                else Tell("", 1680);
            }
            Cue(1, SOUND_MOVE + 1);
            Cue(StarLights.CONFETTI_START, SOUND_CONFETTI);
            Cue(2, SOUND_MOVE + 2);
            m_encoreFlash = .72f * Mathf.Max(0, 1 - 6 * t, 1 - 8 * Mathf.Abs(t - 2));
        }

        // 2×2 四格图铺成横贯屏幕的主画面。
        bool OpenGrid(MergeShotConfig shot)
        {
            var sprite = m_assets.Get(shot.Image);
            if (sprite == null)
            {
                MissingArt();
                return false;
            }
            m_rimgVocal.texture = sprite.texture;
            m_rimgVocal.color = Color.white;
            m_rimgVocal.gameObject.SetActive(true);
            return true;
        }

        /// <summary>显示四格图的第 <paramref name="cell"/> 格，先行后列；<paramref name="width"/> 超过 1080 时向格子中心放大。</summary>
        void ShowCell(int cell, float width)
        {
            // 原图 1254 见方，四边补到 1256；每格去掉外圈 4 像素，避开邻格。
            float side = 619 * 1080 / width, x = 1 + (cell % 2 + .5f) * 627, y = 1 + (cell / 2 + .5f) * 627;
            m_rimgVocal.uvRect = new Rect((x - side / 2) / 1256, 1 - (y + side / 2) / 1256, side / 1256, side / 1256);
            // 屏幕更宽时等比放大到左右屏边，上边不高过 380，不压到标题。
            float size = Mathf.Max(1080, m_viewSize.x);
            m_frame.Top = Mathf.Max(980 - size * .5f, 380);
            m_frame.Height = size;
            m_rimgVocal.rectTransform.sizeDelta = Vector2.one * size;
            m_rimgVocal.rectTransform.anchoredPosition = Vector2.up * (1200 - m_frame.Top - size * .5f);
        }

        // 训练进度、三个拍点和三拍之后的按钮。
        void ShowBeats()
        {
            int beat = m_encore.Beat;
            bool done = beat == BEATS;
            m_textSceneCaption.text = G.R(m_current.CaptionTextId, beat);
            var options = Options;
            for (int i = 0; i < BEATS; i++)
            {
                var (button, label) = options[i];
                button.gameObject.SetActive(m_encore.Open);
                label.gameObject.SetActive(m_encore.Open);
                button.interactable = i == beat;
                // 点过的拍点数字换成勾，见 StarLights.Beats。
                PlaceOption(button, label, new Rect(235 + i * 305, 1875, 265, 276), 1877,
                    $"<size={StarFont.Convert(60)}>{(i < beat ? " " : (i + 1).ToString())}</size>\n{G.R(TEXT_MOVE + i)}", 44,
                    i == beat ? new Color32(101, 52, 82, 255) : Color.white);
            }
            if (m_encore.Open) Tell(ShotText(done ? m_current.LaterTitleTextId : m_current.NoteTextId), TipY());
            m_btnStarSkip.gameObject.SetActive(!done);
            ShowNext(done);
        }

        // 提示的中心高度。画面更宽时四格图更高，提示让到人物鞋底下面，但不低过拍点上沿。
        float TipY()
        {
            // 四格里最低的鞋底在图高的 94.3% 处。文字半高约 27：38 让文字离鞋底约 11；1715 让文字离拍点描边上沿 1773（1875 − 99 − 3）约 31。
            float sole = m_frame.Top + .943f * m_frame.Height;
            return Mathf.Clamp(sole + 38, 1658, 1715);
        }

        void HitBeat(int index)
        {
            if (!m_encore.Open || index != m_encore.Beat) return;
            Overlay(SOUND_MOVE + index);
            m_encore.Beat++;
            m_hitAt = m_clock;
            ShowBeats();
            Draw();
        }

        void PickColor(int index)
        {
            m_choice = index;
            m_picked = true;
            m_data.Draft.RememberWings(m_row.Choices[index], false);
            Tune(m_row.Tunes[index]);
            ShowColors();
            Draw();
        }

        // 三个色球和选色后的点亮全场。没选颜色时只有提示。
        void ShowColors()
        {
            m_encore.Pick = m_picked ? m_choice : -1;
            var options = Options;
            for (int i = 0; i < options.Length; i++)
            {
                var (button, label) = options[i];
                button.gameObject.SetActive(true);
                label.gameObject.SetActive(true);
                button.interactable = true;
                PlaceOption(button, label, new Rect(221 + i * 319, 1803, 279, 342), 1925, G.R(m_row.NameTextIds[i]), 46,
                    i == m_encore.Pick ? m_lights[i] : Color.white);
            }
            Tell(m_picked ? "" : ShotText(m_current.LineTextId), 2120);
            ShowNext(m_picked);
        }

        // 单独一个主按钮，没有次按钮时放低一些。
        void ShowNext(bool visible)
        {
            m_btnStarAction.gameObject.SetActive(visible);
            m_btnStarAction.transform.localPosition = Vector3.down * 920;
        }

        // area 是点击范围的中心和宽高，labelY 是文字中心，都是设计坐标。
        static void PlaceOption(Button button, Text label, Rect area, float labelY, string text, int size, Color color)
        {
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = new Vector2(area.x - 540, 1200 - area.y);
            rect.sizeDelta = area.size;
            label.rectTransform.anchoredPosition = new Vector2(area.x - 540, 1200 - labelY);
            label.resizeTextForBestFit = false;
            label.supportRichText = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.lineSpacing = 1.38f;
            StarFont.Size(label, size);
            label.color = color;
            label.text = text;
            label.GetComponent<Outline>().enabled = false;
        }
    }
}
