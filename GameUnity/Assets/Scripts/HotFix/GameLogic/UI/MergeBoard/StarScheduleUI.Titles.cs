using UnityEngine;
using UnityEngine.UI;
using Style = GameLogic.StarTitle.Style;

namespace GameLogic
{
    // 演出和结算的标题，位置和样式在 StarTemplate。
    public partial class StarScheduleUI
    {
        private const int CAPTION_SIZE = 46;

        // 第二行只有碰杯时的“干杯！”、第 3 天合影的台词和第 4 天试香的说明照标题描边。
        StarTitle m_title, m_toast;

        void InitializeTitles()
        {
            m_title = m_textSceneTitle.gameObject.AddComponent<StarTitle>();
            m_toast = m_textSceneCaption.gameObject.AddComponent<StarTitle>();
            m_title.enabled = m_toast.enabled = false;
        }

        (float Y, int Size) TitlePlace() => m_view != StarView.Show ? StarTemplate.DefaultTitle : m_template.Title(m_stage.Value);

        // 文字中心放在设计坐标 (x, y)，size 是策划版字号，放不下时自动缩小。
        static void Place(Text label, float x, float y, int size)
        {
            label.rectTransform.anchoredPosition = new Vector2(x - 540, 1200 - y);
            label.rectTransform.sizeDelta = new Vector2(label.rectTransform.sizeDelta.x, size * 1.8f);
            StarFont.Size(label, size);
        }

        // 框里的文字没有描边；相册页面用窗口原来的描边。
        void StyleTitles()
        {
            // Prepare 里发现素材缺失时没有镜头，标题用模板里没有另写的那种样式。
            var stage = m_stage.GetValueOrDefault();
            bool line = m_seated.Contains(m_textSceneTitle);
            var caption = m_template.CaptionStyle(stage);
            Apply(m_title, m_view == StarView.Show && !line, line, m_template.TitleStyle(stage));
            Apply(m_toast, caption.HasValue, m_seated.Contains(m_textSceneCaption), caption.GetValueOrDefault());

            static void Apply(StarTitle title, bool styled, bool bubble, in Style style)
            {
                title.GetComponent<Outline>().enabled = !styled && !bubble;
                if (styled) title.Show(style);
                else title.enabled = false;
            }
        }
    }
}
