using UnityEngine;
using static GameLogic.PlannerMotion;

namespace GameLogic
{
    // 应援解锁演出（策划版 fan-guide.js 的 drawFanReveal）与第二句里第一张订单的星标闪动，借用发奖画面的节点和画法。
    // 时刻由界面逻辑的进度给出，这里只照着画；装饰的数量、颜色和摆放照抄策划版。
    public partial class MergeAssistGiftShow
    {
        private const int TEXT_UNLOCKED = 51000893;
        private const int TEXT_COLLECT = 51000894;
        private const float UNLOCK_Y = 1160f, UNLOCK_CAPTION_Y = 1452f;
        // 转成礼盒后的宽度，缩小到入口大小时按它算。
        private const float UNLOCK_GIFT_WIDTH = 385f;
        // 字幕比发奖的大一点（策划版 62 比 60）。
        private const float UNLOCK_CAPTION_SCALE = 62f / 60f;

        private static readonly Color s_unlockNight = StarLights.Rgb(0x1e103c), s_unlockGlow = StarLights.Rgb(0xffb545);
        private static readonly Color s_unlockRay = StarLights.Rgb(0xfff6bc), s_unlockRayEnd = StarLights.Rgb(0xffcc36, 0);
        private static readonly Color s_unlockStar = StarLights.Rgb(0xfff6a4), s_unlockMark = StarLights.Rgb(0xffe282);
        private static readonly Color s_unlockStripEnd = StarLights.Rgb(0x703351, 0), s_unlockStrip = StarLights.Rgb(0x8b3a6a, 0.91f);
        private static readonly Color s_unlockStripMiddle = StarLights.Rgb(0x612957, 0.98f), s_unlockLine = StarLights.Rgb(0xffe5a3);
        private static readonly Color s_unlockInk = StarLights.Rgb(0xfff5be);

        private MergeAssistGiftScene.OrderStarAt m_unlockStars;
        private RectTransform m_unlockHome;
        // 字幕现在写的是哪一句，0 为还没写。
        private int m_unlockCaption;
        // 各层已经清空、没有要画的，不用每帧重建。
        private bool m_unlockBlank;
        // 借用的节点原来的样子，收起时放回去。
        private (Vector2 Star, Vector2 Gift, Vector2 Caption, Color Ink) m_unlockRest;

        /// <summary>正在画解锁演出或教学。</summary>
        internal bool Unlocking => m_unlockHome != null;

        /// <summary>开始画，先 <see cref="Align"/>。</summary>
        /// <param name="home">右上角入口里的礼盒图，礼盒飞到它的位置和大小。</param>
        /// <param name="stars">各订单卡星标的位置，离屏的也给。</param>
        internal void BeginUnlock(RectTransform home, MergeAssistGiftScene.OrderStarAt stars)
        {
            m_unlockHome = home;
            m_unlockStars = stars;
            m_unlockRest = (m_imgGiftStar.rectTransform.anchoredPosition, m_imgGiftSmall.rectTransform.anchoredPosition,
                m_textGiftCaption.rectTransform.anchoredPosition, m_textGiftCaption.color);
            m_textGiftCaption.rectTransform.anchoredPosition = new Vector2(CENTER_X, -UNLOCK_CAPTION_Y);
            m_textGiftCaption.rectTransform.localScale = Vector3.one * UNLOCK_CAPTION_SCALE;
            gameObject.SetActive(true);
            m_unlockCaption = 0;
            m_unlockBlank = false;
            Blank();
        }

        /// <summary>画演出的第 <paramref name="t"/> 秒。</summary>
        /// <param name="target">字幕里写的目标星数。</param>
        internal void DrawUnlock(MergeAssistRevealPlan plan, float t, int target)
        {
            m_unlockBlank = false;
            BeginLayers();
            var times = plan.Times;
            float opacity = 1 - Smooth(times.FadeFrom, times.FadeTo, t);
            float turn = Smooth(times.TurnFrom, times.TurnTo, t), dock = Smooth(times.DockFrom, times.DockTo, t);
            var night = s_unlockNight;
            night.a = Smooth(0, 0.22f, t) * (0.6f - 0.31f * Smooth(0.82f, 1.43f, t)) * opacity;
            Veil(night);
            DrawUnlockGift(t, turn, dock, opacity);
            DrawUnlockStars(plan, t);
            DrawUnlockCaption(plan, t, target, opacity);
            DrawTakes();
            EndLayers();
        }

        /// <summary>演出之外：<paramref name="flashing"/> 时让第一张订单的星标放大闪动，否则演出的内容什么也不画。</summary>
        internal void DrawFirstStar(float t, bool flashing)
        {
            bool blank = !flashing && !m_takes.Active;
            if (blank && m_unlockBlank)
                return;
            m_unlockBlank = blank;
            Blank();
            BeginLayers();
            DrawTakes();
            if (flashing && m_unlockStars(0, out var world))
            {
                var at = ToStage(world);
                m_over.Glow(at.x, at.y, 82, s_unlockMark, 0.75f);
                m_over.Star(at.x, at.y, 68 + 8 * Mathf.Sin(t * 5));
                m_over.Twinkle(at.x - 32, at.y - 19, 0.52f, 0.7f, t);
            }
            EndLayers();
        }

        /// <summary>收起。<paramref name="cut"/> 为中途打断，连还在播的声音一起停，画面还没备好时也停。重复调用无效。</summary>
        internal void EndUnlock(bool cut)
        {
            if (IsDestroyed)
                return;
            if (cut)
                StopSounds();
            if (!Unlocking)
                return;
            m_unlockHome = null;
            m_unlockStars = null;
            m_imgGiftStar.rectTransform.anchoredPosition = m_unlockRest.Star;
            m_imgGiftSmall.rectTransform.anchoredPosition = m_unlockRest.Gift;
            m_imgGiftStar.rectTransform.localScale = m_imgGiftSmall.rectTransform.localScale = Vector3.one;
            m_textGiftCaption.rectTransform.anchoredPosition = m_unlockRest.Caption;
            m_textGiftCaption.rectTransform.localScale = Vector3.one;
            m_textGiftCaption.color = m_unlockRest.Ink;
            gameObject.SetActive(false);
        }

        /// <summary>播应援教学的一处声音，<paramref name="volume"/> 是策划版的绝对音量，按音效表的音量折算。</summary>
        internal void PlayUnlockSound(int sound, float volume) => PlaySound(sound, volume);

        // 大星和礼盒：先是大星在中央，转成礼盒，最后缩小飞到入口；背后有柔光、光束、光圈和星点。
        private void DrawUnlockGift(float t, float turn, float dock, float opacity)
        {
            var home = ToStage(m_unlockHome.TransformPoint(m_unlockHome.rect.center));
            float homeWidth = m_unlockHome.rect.width * m_unlockHome.lossyScale.x / m_rectGiftStage.lossyScale.x;
            float enter = Spring(Step(0.01f, 0.46f, t)), swing = Mathf.Sin(Mathf.PI * dock);
            float x = Mathf.Lerp(CENTER_X, home.x, dock) - 88 * swing, y = Mathf.Lerp(UNLOCK_Y, home.y, dock) - 87 * swing;
            float scale = enter * Mathf.Lerp(1, homeWidth / UNLOCK_GIFT_WIDTH, dock), tilt = -0.045f * Mathf.Sin(t * 5);
            GiftCenter = new Vector2(x, y);

            m_under.Place(x, y, scale, 1, tilt);
            m_under.Glow(0, 0, 526, s_unlockGlow, 0.82f * opacity);
            for (int i = 0; i < 14; i++)
            {
                m_under.Place(x, y, scale, 0.55f * opacity, tilt + t * 0.38f + i * Mathf.PI / 7);
                m_under.Triangle(Vector2.zero, new Vector2(-74, -490), new Vector2(74, -490), s_unlockRay, s_unlockRayEnd, s_unlockRayEnd);
            }
            m_under.Place(x, y, scale, 1, tilt);
            m_under.Ring(0, 0, 250 + 530 * OutCubic(Step(0.05f, 0.75f, t)), 1 - Smooth(0.2f, 0.75f, t));
            for (int i = 0; i < 10; i++)
            {
                float angle = i * 0.628f + t * 0.34f, r = 267 + 105 * Noise(i + 10);
                m_under.Twinkle(r * Mathf.Cos(angle), r * Mathf.Sin(angle), 0.58f + 0.28f * Mathf.Sin(t * 6 + i), 0.96f * opacity, angle);
            }
            m_under.Home();

            float beat = 1 + 0.045f * Mathf.Sin(t * 5);
            m_rectGiftBox.anchoredPosition = new Vector2(x, -y);
            m_rectGiftBox.localScale = Vector3.one * scale;
            m_rectGiftBox.localRotation = Clockwise(tilt);
            Put(m_imgGiftStar.rectTransform, -44 - 105 * turn, -19, 388 * beat * (1 - 0.48f * turn));
            Put(m_imgGiftSmall.rectTransform, 135 * (1 - turn), 96 * (1 - turn), Mathf.Lerp(187, UNLOCK_GIFT_WIDTH, turn) * beat);
            Show(m_imgGiftStar, 1 - turn);
            Show(m_imgGiftSmall, 1);
            Flare(m_over, CENTER_X, UNLOCK_Y, Step(0.02f, 1.25f, t), 21, 513);

            static void Put(RectTransform rect, float left, float down, float width)
            {
                rect.anchoredPosition = new Vector2(left, -down);
                rect.localScale = Vector3.one * (width / rect.rect.width);
            }
        }

        // 星星从中央落到每张订单卡的星标上，离屏的卡不飞；落下时一圈光。
        private void DrawUnlockStars(MergeAssistRevealPlan plan, float t)
        {
            var page = ((RectTransform)rectTransform.parent);
            for (int i = 0; m_unlockStars(i, out var world); i++)
            {
                if (!MergeAssistRevealPlan.Flies(page.InverseTransformPoint(world).x - page.rect.xMin, page.rect.width))
                    continue;
                var to = ToStage(world);
                float land = plan.Lands(i), q = Step(land - plan.Times.StarFlight, land, t);
                if (q is > 0 and < 1)
                {
                    Vector2 now = Point(q), before = Point(Mathf.Max(q - 0.26f, 0));
                    Trail(m_over, before.x, before.y, now.x, now.y, 1);
                    m_over.Glow(now.x, now.y, 128, s_unlockStar, 0.85f);
                    m_over.Star(now.x, now.y, 97 - 37 * q);
                }
                float hit = Step(land, land + plan.Times.StarBurst, t);
                if (hit is > 0 and < 1)
                {
                    m_over.Ring(to.x, to.y, 58 + 190 * OutCubic(hit), 1 - hit);
                    Flare(m_over, to.x, to.y, hit, 9, 145);
                    m_over.Star(to.x, to.y, 57 + 48 * Mathf.Sin(Mathf.PI * hit));
                }

                Vector2 Point(float z) => new(Mathf.Lerp(CENTER_X, to.x, z) - 136 * Mathf.Sin(z * Mathf.PI), Mathf.Lerp(UNLOCK_Y, to.y, z));
            }
        }

        private void DrawUnlockCaption(MergeAssistRevealPlan plan, float t, int target, float opacity)
        {
            float label = Smooth(0.16f, 0.39f, t) * opacity;
            int caption = t < plan.Times.CaptionSwap ? TEXT_UNLOCKED : TEXT_COLLECT;
            if (m_unlockCaption != caption)
            {
                m_unlockCaption = caption;
                m_textGiftCaption.text = caption == TEXT_UNLOCKED ? G.R(caption) : G.R(caption, target);
            }
            var ink = s_unlockInk;
            ink.a = label;
            m_textGiftCaption.color = ink;
            if (label <= 0)
                return;
            m_over.Place(CENTER_X, UNLOCK_CAPTION_Y, 1, label);
            m_over.Slope(-540, -281, -77, 77, s_unlockStripEnd, s_unlockStrip);
            m_over.Slope(-281, 0, -77, 77, s_unlockStrip, s_unlockStripMiddle);
            m_over.Slope(0, 281, -77, 77, s_unlockStripMiddle, s_unlockStrip);
            m_over.Slope(281, 540, -77, 77, s_unlockStrip, s_unlockStripEnd);
            m_over.Slope(-444, 444, -77, -73, s_unlockLine, s_unlockLine);
            m_over.Slope(-444, 444, 77, 81, s_unlockLine, s_unlockLine);
            m_over.Home();
        }
    }
}
