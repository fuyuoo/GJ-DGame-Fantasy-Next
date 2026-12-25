using UnityEngine;
using UnityEngine.UI;
using static GameLogic.MergePartyEase;

namespace GameLogic
{
    // 舞台横幅，照策划版 src/v3/motion.js 的 partyBanner。横幅节点以自身中心为原点，设计尺寸 1080 × 800；
    // 下面注释里的坐标与策划版相同（左上角为原点），画的时候整体移到中心。
    public partial class MergePartyShow
    {
        private const int TEXT_TITLE = 51000851;
        private const int TEXT_RISE = 51000852;
        private const int TEXT_WAVE = 51000853;
        private const int TEXT_UPGRADING = 51000854;
        private const int TEXT_UPGRADED = 51000855;
        private const int TEXT_UNIT = 51000856;
        private const int TEXT_FIRST = 51000857;
        private const int TEXT_RIBBON = 51000858;

        private const float WIDTH = 1080f, HALF = 400f;
        // 横幅停在订单区时的下缘，到棋盘格的上缘留 25 像素给棋盘边框。
        private const float BANNER_BOTTOM = MergePartyPlan.BOARD_TOP - 25f;
        // 横幅最先横切在屏幕中间。
        private const float ENTRY_CENTER = 1030f;

        private static readonly StarTitle.Style s_countStyle = new(0xfff292, 0xac4073, 7f / 72);
        private static readonly StarTitle.Style s_firstStyle = new(0xfffbf0, 0x582365, 6f / 39);
        private static readonly Color[] s_beamTops = { StarLights.Rgb(0xa8dbff, 0.651f), StarLights.Rgb(0xff9ded, 0.663f) };
        private static readonly Color s_beamMiddle = StarLights.Rgb(0xe9cbff, 0.063f), s_beamEnd = StarLights.Rgb(0xef9aff, 0);
        private static readonly Color s_lampColor = StarLights.Rgb(0xfffdf3);
        private static readonly Color s_barPink = StarLights.Rgb(0xff9bec, 0.741f), s_barBlue = StarLights.Rgb(0x8df9ff, 0.78f);
        private static readonly Color s_barEnd = StarLights.Rgb(0xaf88fa, 0.212f);
        private static readonly Color s_starEdge = StarLights.Rgb(0xfffdeb);

        // 横幅相对舞台坐标的缩放。
        private float m_bannerScale = 1;
        // 横幅窗口的宽（横幅坐标）：缩小时加宽，始终铺满屏幕。
        private float m_bannerWidth = WIDTH;
        private string m_riseLine;
        // 横幅底行两侧的星离中线的距离。
        private float m_captionSide;
        // 横幅上正写着的件数，还没写过为 -1。
        private int m_shownCount;

        private float BannerCenter => BANNER_BOTTOM - HALF * m_bannerScale;

        // 停在订单区时话筒头的位置（舞台坐标）。
        private Vector2 Microphone => new(WIDTH / 2 + (437 - 540) * m_bannerScale, BannerCenter + (269 - 401) * m_bannerScale);

        // 横幅铺满屏宽；棋盘上方放不下 800 高时整体缩小，背景加宽补满两侧。
        private void FitBanner(Rect screen, float stageScale)
        {
            float width = screen.width / stageScale;
            float top = -(screen.yMax - m_rectPartyStage.localPosition.y) / stageScale;
            m_bannerScale = Mathf.Min(width / WIDTH, (BANNER_BOTTOM - top) / (HALF * 2));
            m_bannerWidth = width / m_bannerScale;
            var arena = m_rimgPartyArena.rectTransform;
            arena.sizeDelta = new Vector2(m_bannerWidth, HALF * 2 * m_bannerWidth / WIDTH);
            m_imgPartyFloor.rectTransform.sizeDelta = new Vector2(m_bannerWidth, HALF * 2);
        }

        // 整段不变的内容。
        private void ShowScene()
        {
            m_shownCount = -1;
            m_imgPartyTrigger.sprite = m_scene.Icon;
            m_textPartyTitle.text = G.R(TEXT_TITLE);
            m_textPartyRibbon.text = G.R(TEXT_RIBBON);
            m_textPartyUnit.text = G.R(TEXT_UNIT);
            m_textPartyFirst.text = G.R(TEXT_FIRST, m_scene.Name, m_scene.Level);
            m_first.Show(s_firstStyle);
            m_counter.Show(s_countStyle);
            m_riseLine = G.R(TEXT_RISE, m_scene.TargetLevel);
            // 策划版写死 ±295，名字更长时再往外让。
            float half = Mathf.Min(m_textPartyFirst.preferredWidth, m_textPartyFirst.rectTransform.rect.width) / 2;
            m_captionSide = Mathf.Max(295, half + 28);
        }

        // 整段会用到的字先放进动态字体图集：图集重建会让全部文字重新排版，不能落在起播和换图那几帧。
        private void WarmTexts()
        {
            Warm(m_textPartyTitle, m_textPartyTitle.text);
            Warm(m_textPartyRibbon, m_textPartyRibbon.text);
            Warm(m_textPartyUnit, m_textPartyUnit.text);
            Warm(m_textPartyFirst, m_textPartyFirst.text);
            Warm(m_textPartyLine, m_riseLine);
            Warm(m_textPartyLine, G.R(TEXT_WAVE));
            Warm(m_textPartyState, G.R(TEXT_UPGRADING));
            Warm(m_textPartyState, G.R(TEXT_UPGRADED));
            Warm(m_textPartyCount, "0123456789");
            foreach (var piece in m_pieces)
                piece.WarmText();
        }

        internal static void Warm(Text text, string content) =>
            text.cachedTextGenerator.Populate(content, text.GetGenerationSettings(text.rectTransform.rect.size));

        private void DrawBanner(float t, float focus, float bank)
        {
            m_canvasGroupPartyBanner.alpha = focus;
            float rise = m_settings.Rise(t), beat = Mathf.Sin(2 * Mathf.PI * t * 2);
            var banner = (RectTransform)m_canvasGroupPartyBanner.transform;
            banner.anchoredPosition = new Vector2(WIDTH / 2,
                m_settings.BannerShift(t, m_plan.Times) - Mix(ENTRY_CENTER, BannerCenter, bank));
            banner.localScale = new Vector3(m_bannerScale, m_bannerScale, 1);
            // 从一条缝张开到全高。
            float half = HALF * (0.31f + 0.69f * rise);
            m_rectPartyWindow.sizeDelta = new Vector2(m_bannerWidth, half * 2);

            DrawBackdrop(t, beat);
            DrawSinger(t, rise, bank);
            DrawCaption(t, beat);
            DrawEdge(half, beat);
        }

        private void DrawBackdrop(float t, float beat)
        {
            var paint = m_bannerBack;
            paint.Begin();
            float left = -m_bannerWidth / 2;
            Color violet = StarLights.Rgb(0x352379, 0.333f), plum = StarLights.Rgb(0x81248a, 0.259f), deep = StarLights.Rgb(0x360e62, 0.788f);
            paint.Block(left, -HALF, m_bannerWidth, 405, violet, plum);
            paint.Block(left, 5, m_bannerWidth, 395, plum, deep);
            paint.Glow(251 - 540, 402 - HALF, 500, StarLights.Rgb(0xff85ca), 0.72f);
            paint.Glow(411 - 540, 266 - HALF, 306, StarLights.Rgb(0xad67ff), 0.73f);
            for (int i = 0; i < 6; i++)
            {
                float x = 55 + i * 191 - 540;
                var old = paint.Push(x, -20 - HALF, alpha: 0.85f, angle: 0.29f * Mathf.Sin(t * 2.4f + i) + x * 0.0006f);
                paint.Slope(-13, 13, 0, -85.4f, 85.4f, 445, s_beamTops[i % 2], s_beamMiddle);
                paint.Slope(-85.4f, 85.4f, 445, -153, 153, 860, s_beamMiddle, s_beamEnd);
                paint.Glow(0, 41, 57, s_lampColor);
                paint.Pop(old);
            }
            // 随节拍起伏的频谱在立绘后面。
            int bars = Mathf.CeilToInt(m_bannerWidth / 18) + 2;
            for (int i = 0; i < bars; i++)
            {
                float height = 26 + (0.5f + 0.5f * Mathf.Cos(i * 0.35f + beat * 1.65f)) * 88 + Noise(i % 62 + 55) * 84;
                paint.Bar(left + i * 18, 360 - height, 10, height, i % 3 != 0 ? s_barPink : s_barBlue, s_barEnd);
            }
            for (int i = 0; i < 34; i++)
                paint.Twinkle(Noise(i + 53) * m_bannerWidth + left, 40 - HALF + Noise(i + 1) * 710, 0.19f + 0.5f * Noise(i),
                    0.55f + 0.4f * Mathf.Sin(i + t * 5), t + i);
            paint.End();
        }

        private void DrawSinger(float t, float rise, float bank)
        {
            float drift = Mathf.Sin(2.8f * t);
            var singer = m_rimgPartySinger.rectTransform;
            singer.anchoredPosition = new Vector2(221 - 540 - 375 * (1 - rise) + drift * 5, HALF - 459 - drift * 5);
            singer.localScale = Vector3.one * (1.25f + 0.06f * (1 - bank) + 0.012f * drift);
            singer.localEulerAngles = new Vector3(0, 0, -0.012f * drift * Mathf.Rad2Deg);
        }

        private void DrawCaption(float t, float beat)
        {
            float titleIn = m_settings.Title(t);
            var title = (RectTransform)m_canvasGroupPartyTitle.transform;
            title.anchoredPosition = new Vector2(742 - 540 + 340 * (1 - titleIn), HALF - 367);
            title.localScale = Vector3.one * Mathf.Max(0.1f, titleIn);
            m_canvasGroupPartyTitle.alpha = Mathf.Clamp01(titleIn);
            m_title.Opacity = m_canvasGroupPartyTitle.alpha * m_canvasGroupPartyBanner.alpha;
            float show = m_settings.Info(t);
            m_canvasGroupPartyInfo.alpha = show;
            m_first.GroupFade = m_counter.GroupFade = show * m_canvasGroupPartyBanner.alpha;
            ((RectTransform)m_canvasGroupPartyInfo.transform).anchoredPosition = new Vector2(0, -30 * (1 - show));
            ShowProgress(t);

            var paint = m_bannerFront;
            paint.Begin();
            float left = -m_bannerWidth / 2;
            Color wine = StarLights.Rgb(0x39105a, 0.541f);
            paint.Block(left, 615 - HALF, m_bannerWidth, 92.5f, StarLights.Rgb(0x4d145c, 0), wine);
            paint.Block(left, 707.5f - HALF, m_bannerWidth, 92.5f, wine, StarLights.Rgb(0x220c4f, 0.925f));
            paint.Glow(741 - 540, 376 - HALF, 408, StarLights.Rgb(0x380860), 0.88f);
            var old = paint.Push(title.anchoredPosition.x, -title.anchoredPosition.y, title.localScale.x, title.localScale.x,
                m_canvasGroupPartyTitle.alpha, -0.07f);
            paint.Panel(-162, -193, 324, 62, 31, StarLights.Rgb(0xff72bd), StarLights.Rgb(0xd52483), StarLights.Rgb(0xffecf6), 4);
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 5; i++)
                {
                    float height = 13 + (0.5f + 0.5f * Mathf.Cos(1.4f * i + beat * 2)) * (47 - i * 5);
                    paint.Dash(side * (185 + 14 * i), -158 - height / 2, Mathf.PI / 2, height - 8, 8, s_tickB);
                }
            paint.Pop(old);
            old = paint.Push(737 - 540, 571 - HALF + 30 * (1 - show), alpha: show);
            paint.Panel(-290, -46, 580, 92, 46, StarLights.Rgb(0x321554, 0.875f), StarLights.Rgb(0x321554, 0.875f), StarLights.Rgb(0xffdb94), 4);
            paint.Pop(old);
            old = paint.Push(527 - 540, 713 - HALF, alpha: show);
            float beside = m_captionSide;
            for (int side = -1; side <= 1; side += 2)
            {
                paint.Star(side * beside, 0, 15, 0.12f, StarLights.Rgb(0xfff5a5), s_starEdge);
                paint.Panel(side < 0 ? -beside - 128 : beside + 29, -2, 99, 4, 2, StarLights.Rgb(0xfff3cf, 0.722f), StarLights.Rgb(0xfff3cf, 0.722f));
            }
            paint.Pop(old);
            paint.End();
            DrawTitleTop(t);
        }

        // 盖在大标题上的飘带、星和闪光，跟着标题一起缩放。
        private void DrawTitleTop(float t)
        {
            var paint = m_bannerTop;
            float beat = Mathf.Sin(t * 10);
            paint.Begin();
            paint.Clear();
            Curve(-212, 92, 109, 78, 244, 121);
            Curve(244, 121, -18, 73, -254, 113);
            paint.Shape(StarLights.Rgb(0xffda66));
            paint.Star(195, -95, 36 + 2 * beat, 0.27f, StarLights.Rgb(0xfff5a5), s_starEdge);
            paint.Star(-241, -101, 25, -0.25f, StarLights.Rgb(0xff9ccf), s_starEdge);
            paint.Twinkle(245, 48, 1.12f, 0.85f + 0.15f * beat, t);
            paint.Twinkle(-128, -59, 0.84f, 0.88f, t);
            paint.End();

            void Curve(float x, float y, float bendX, float bendY, float toX, float toY)
            {
                for (int i = 0; i < 16; i++)
                {
                    float k = i / 16f, u = 1 - k;
                    paint.Point(u * u * x + 2 * u * k * bendX + k * k * toX, u * u * y + 2 * u * k * bendY + k * k * toY);
                }
            }
        }

        // 声波出发前说明升到几级，出发后先写“声波扩散中”，有棋子升级了再报件数。
        private void ShowProgress(float t)
        {
            int total = m_plan.Responses.Count;
            bool waiting = t < m_plan.Times.WaveStart || m_count == 0 && total > 0;
            m_textPartyLine.gameObject.SetActive(waiting);
            m_goPartyCounter.SetActive(!waiting);
            if (waiting)
            {
                m_textPartyLine.text = t < m_plan.Times.WaveStart ? m_riseLine : G.R(TEXT_WAVE);
                return;
            }
            if (m_count != m_shownCount)
            {
                m_shownCount = m_count;
                m_textPartyState.text = G.R(m_count == total ? TEXT_UPGRADED : TEXT_UPGRADING);
                m_textPartyCount.text = m_count.ToString();
            }
            float pop = m_count == 0 ? 0 : Pulse(Step(0, 0.18f, t - m_plan.Responses[m_count - 1].Arrival - m_plan.Times.SwapDelay));
            m_textPartyCount.rectTransform.localScale = Vector3.one * (1 + 0.13f * pop);
        }

        // 上下两条灯带跟着窗口张开，不受窗口裁切。
        private void DrawEdge(float half, float beat)
        {
            var paint = m_bannerEdge;
            paint.Begin();
            float left = -m_bannerWidth / 2;
            Color pink = StarLights.Rgb(0xee70cf), cream = StarLights.Rgb(0xfff6ca), cyan = StarLights.Rgb(0xacfbff), lamp = StarLights.Rgb(0xffe7a4);
            int lamps = Mathf.CeilToInt(m_bannerWidth / 2 / 82);
            for (int side = -1; side <= 1; side += 2)
            {
                float y = side * (half - 7);
                paint.Block(left, y - 7, m_bannerWidth, 14, pink, pink);
                paint.Block(left, y - 3, m_bannerWidth, 6, cream, cream);
                paint.Block(left, y - side * 14 - 2, m_bannerWidth, 4, cyan, cyan);
                for (int i = -lamps; i <= lamps; i++)
                    paint.Glow(i * 82, y, 20, lamp, 0.8f + 0.2f * Mathf.Cos(i + beat * 3));
            }
            paint.End();
        }
    }
}
