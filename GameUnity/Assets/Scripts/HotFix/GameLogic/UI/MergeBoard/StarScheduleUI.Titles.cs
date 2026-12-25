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
        private const int TITLE_SIZE = 79, CAPTION_SIZE = 46;

        // 第二行只有碰杯时的“干杯！”、第 3 天合影的台词和第 4 天试香的说明照标题描边。
        StarTitle m_title, m_toast;

        void InitializeTitles()
        {
            m_title = m_textSceneTitle.gameObject.AddComponent<StarTitle>();
            m_toast = m_textSceneCaption.gameObject.AddComponent<StarTitle>();
            m_title.enabled = m_toast.enabled = false;
        }

        // 前四天标题的中心高度和字号，取自各天的演出脚本。策划版没有标题的镜头用窗口原来的摆法；对白和第 5、6 天由各自的 Prepare 摆。
        (float Y, int Size) TitlePlace() => m_view != StarView.Show ? (275, TITLE_SIZE) : (m_row.Template, m_stage) switch
        {
            (MergeScheduleTemplate.Concert, Stage.Backstage) => (309, 80),
            (MergeScheduleTemplate.Concert, Stage.Choose or Stage.Ignite) => (121, 69),
            (MergeScheduleTemplate.Concert, Stage.Intro) => (239, 111),
            (MergeScheduleTemplate.Concert, Stage.Camera) => (213, 57),
            (MergeScheduleTemplate.Concert, Stage.Result) => (235, 106),
            (MergeScheduleTemplate.Toast, Stage.Cafe or Stage.Chat) => (619, 119),
            (MergeScheduleTemplate.Toast, Stage.Toast or Stage.Clink) => (424, 65),
            (MergeScheduleTemplate.Toast, Stage.Result) => (246, 90),
            (MergeScheduleTemplate.Signing, Stage.Sign or Stage.Flower) => (193, 92),
            (MergeScheduleTemplate.Signing, Stage.Selfie) => (270, 72),
            (MergeScheduleTemplate.Signing, Stage.Result) => (236, 88),
            (MergeScheduleTemplate.Campaign, Stage.Reveal) => (232, 117),
            (MergeScheduleTemplate.Campaign, Stage.Fitting) => (166, 67),
            (MergeScheduleTemplate.Campaign, Stage.Bottle or Stage.Mist) => (337, 108),
            (MergeScheduleTemplate.Campaign, Stage.Campaign) => (217, 97),
            (MergeScheduleTemplate.Campaign, Stage.Result) => (238, 84),
            _ => (275, TITLE_SIZE)
        };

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
            bool toast = m_stage is Stage.Toast or Stage.Clink or Stage.Cheers, selfie = IsSigning && m_stage == Stage.Selfie;
            bool perfume = m_stage is Stage.Bottle or Stage.Mist;
            bool line = m_seated.Contains(m_textSceneTitle);
            Apply(m_title, m_view == StarView.Show && !line, line, TitleStyle());
            Apply(m_toast, toast || selfie || perfume, m_seated.Contains(m_textSceneCaption),
                selfie ? new Style(0xfff8e6, 0x532740, 6 / 52f) : perfume ? new Style(0xffffff, 0x174c53, 6 / 48f) : new Style(0xfff5cc, 0x744129, 12 / 112f));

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
