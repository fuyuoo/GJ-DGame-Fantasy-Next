using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;
using Style = GameLogic.StarTitle.Style;

namespace GameLogic
{
    // 演出和结算的标题样式。颜色和描边粗细取自策划版：前四天在 index.html 里各天的演出脚本，第 5、6 天在 performance.js 的 header。
    public partial class StarScheduleUI
    {
        // 第二行只有碰杯时的“干杯！”算标题。
        StarTitle m_title, m_toast;

        void InitializeTitles()
        {
            m_title = m_textSceneTitle.gameObject.AddComponent<StarTitle>();
            m_toast = m_textSceneCaption.gameObject.AddComponent<StarTitle>();
            m_title.enabled = m_toast.enabled = false;
        }

        // 气泡里的对白没有描边；相册页面用窗口原来的描边。
        void StyleTitles()
        {
            bool bubble = m_stage is Stage.Chat or Stage.Fan or Stage.Reveal;
            bool toast = m_stage is Stage.Toast or Stage.Clink or Stage.Cheers;
            // 快闪店先出片名，再开始对白。
            bool line = bubble && (m_stage != Stage.Reveal || m_seconds >= StarLights.REVEAL_TALK);
            Apply(m_title, m_view == StarView.Show && !line, line, TitleStyle());
            Apply(m_toast, toast, bubble, new Style(0xfff5cc, 0x744129, 12 / 112f));

            static void Apply(StarTitle title, bool styled, bool bubble, in Style style)
            {
                title.GetComponent<Outline>().enabled = !styled && !bubble;
                if (styled) title.Show(style);
                else title.enabled = false;
            }
        }

        Style TitleStyle() => m_row.Template switch
        {
            MergeScheduleTemplate.Concert => m_stage == Stage.Intro ? new Style(0xffffff, 0xffedcf, 0xffc4fd, 0x542c92, 14 / 132f)
                : new Style(0xfff7df, 0x361448, .122f),
            MergeScheduleTemplate.Toast => m_stage switch
            {
                Stage.Result => new Style(0xffffff, 0xfff5dc, 0xffeab8, 0x3e503c, 11 / 90f),
                Stage.Toast or Stage.Clink or Stage.Cheers => new Style(0xfff9e4, 0x71432c, 10 / 65f),
                _ => new Style(0xfff9da, 0x71412e, 14 / 119f)
            },
            MergeScheduleTemplate.Signing => m_stage switch
            {
                Stage.Result => new Style(0xfff4ce, 0x70234e, 11 / 88f),
                Stage.Selfie => new Style(0xfff9da, 0x6f3553, 11 / 72f),
                _ => new Style(0xfff8d5, 0x6e314c, 12 / 92f)
            },
            MergeScheduleTemplate.Campaign => m_stage switch
            {
                Stage.Result => new Style(0xfff6d8, 0x123942, 10 / 84f),
                Stage.Bottle or Stage.Mist => new Style(0xfff7dc, 0x17515f, 9 / 108f),
                Stage.Campaign => new Style(0xfff4d3, 0x103941, 9 / 97f),
                _ => new Style(0xfff8de, 0x154652, .125f)
            },
            _ => new Style(0xffffff, 0xfff6e6, 0xffd5a6, 0x482043, 8 / 82f, true)
        };
    }
}
