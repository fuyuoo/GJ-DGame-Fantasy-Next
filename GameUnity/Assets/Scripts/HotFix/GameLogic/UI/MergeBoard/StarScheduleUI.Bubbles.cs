using System.Collections.Generic;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 第 2～4 天共用的奶白圆角框。位置、大小和时刻在 StarShowSettings，一个框配一个文字节点：
    // 进镜头时用 SeatBubble 摆好文字，每帧先清 m_audience.Bubbles，再用 Speak（对白）或 ShowBubble（片名、说明）画。
    public partial class StarScheduleUI
    {
        // 当前镜头里放在框里的文字。
        readonly List<Text> m_seated = new();

        Color BubbleInk => StarLights.Rgb(m_row.Template switch
        {
            MergeScheduleTemplate.Toast => 0x355747,
            MergeScheduleTemplate.Signing => 0x673351,
            _ => 0x15464c
        });

        void SeatBubble(Text label, StarShowSettings.Bubble box, string text)
        {
            label.text = text;
            Place(label, box.At.x, box.At.y, box.TextSize);
            label.GetComponent<Outline>().enabled = false;
            m_seated.Add(label);
        }

        // 换镜头时收掉框，文字的缩放、描边和说明的样式还原。
        void ResetBubbles()
        {
            m_audience.Bubbles.Clear();
            foreach (var label in m_seated)
            {
                label.rectTransform.localScale = Vector3.one;
                label.GetComponent<Outline>().enabled = true;
            }
            if (m_seated.Contains(m_textSceneNote))
            {
                StarFont.Size(m_textSceneNote, 48);
                m_textSceneNote.color = StarLights.Rgb(0xfff5e3);
            }
            m_seated.Clear();
        }

        /// <summary>对白：从下方略小处淡入到位，淡出时原路退回。<paramref name="alpha"/> 是所在画面的不透明度。</summary>
        void Speak(Text label, StarShowSettings.Bubble box, float t, float alpha = 1)
        {
            float shown = box.Shown(t), away = 1 - shown;
            ShowBubble(label, box, m_show.BubbleDrop * away, alpha * shown, 1 - m_show.BubbleShrink * away);
        }

        /// <param name="drop">比停放位置低多少。</param>
        void ShowBubble(Text label, StarShowSettings.Bubble box, float drop, float alpha, float scale = 1)
        {
            var at = box.At + Vector2.up * drop;
            m_audience.Bubbles.Add(new StarLights.Bubble { At = at, Size = box.Size, Tail = box.Tail, Scale = scale, Alpha = alpha });
            var ink = BubbleInk;
            ink.a = alpha;
            label.color = ink;
            // 工程字体在行里偏低，上移后与策划版的字同高。
            label.rectTransform.anchoredPosition = new Vector2(at.x - 540, 1200 - at.y + 4 * scale);
            label.rectTransform.localScale = Vector3.one * scale;
        }
    }
}
