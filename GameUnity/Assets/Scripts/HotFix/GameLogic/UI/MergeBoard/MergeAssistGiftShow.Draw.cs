using UnityEngine;
using UnityEngine.UI;
using static GameLogic.PlannerMotion;

namespace GameLogic
{
    // 画法，函数与策划版 support-motion.js 对应：DrawReveal 是 drawGiftReveal，DrawFlight 是 drawGiftFlight，DrawLanding 是 drawGiftLanding，
    // DrawToolFlash 是 drawDryerFlash。时刻取排期和动效参数，装饰的数量、颜色和摆放照抄策划版。
    public partial class MergeAssistGiftShow
    {
        // 礼盒打开的位置。
        private const float CENTER_X = 540f, CENTER_Y = 1150f;
        // 礼盒节点按宽 100 摆好，整体缩放到要画的宽度。
        private const float BOX_WIDTH = 100f;
        // 飞行图标起飞时的大小，相对 128 的棋子。
        private const float FLY_FROM = 48f / 128f;
        private const float PIECE = 128f;
        // 每次开盒向在场订单各飞一颗星，最多看这么多张卡。
        private const int ORDER_STARS = 5;

        private static readonly Color s_night = StarLights.Rgb(0x180e36), s_amber = StarLights.Rgb(0xffc453);
        private static readonly Color s_ray = StarLights.Rgb(0xffeaa0), s_rayEnd = StarLights.Rgb(0xffce6b, 0);
        private static readonly Color s_pink = StarLights.Rgb(0xffabdd), s_ice = StarLights.Rgb(0xa3f9ff);
        private static readonly Color s_gold = StarLights.Rgb(0xffde75), s_cream = StarLights.Rgb(0xfff4b5);
        private static readonly Color s_strip = StarLights.Rgb(0x50245f, 0.855f), s_stripEnd = StarLights.Rgb(0x50245f, 0);
        private static readonly Color s_trailMiddle = StarLights.Rgb(0xffe490, 0.937f), s_trailHead = StarLights.Rgb(0xffffef);
        private static readonly Color s_flight = StarLights.Rgb(0xfff3a1);
        private static readonly Color s_flash = StarLights.Rgb(0xffce51), s_flashCore = StarLights.Rgb(0xfffada);
        private static readonly Color s_flashRing = StarLights.Rgb(0xfff3aa), s_flashRay = StarLights.Rgb(0xfff9d6);

        private void Draw(float t)
        {
            BeginLayers();
            Vector2 home = ToStage(m_scene.Home.TransformPoint(m_scene.Home.rect.center));
            DrawReveal(t, home);
            for (int i = 0; i < m_launched; i++)
            {
                var gift = m_plan.Gifts[i];
                if (i >= m_landed)
                    DrawFlight(m_icons[i], gift, home, TargetOf(gift), t);
                else if (gift.Cell >= 0)
                    DrawLanding(gift, t - gift.Land);
            }
            DrawTakes();
            EndLayers();
        }

        private void BeginLayers()
        {
            m_under.Begin();
            m_over.Begin();
            m_trail.Begin();
            m_spark.Begin();
        }

        private void EndLayers()
        {
            m_under.End();
            m_over.End();
            m_trail.End();
            m_spark.End();
        }

        private void Veil(Color night)
        {
            if (night.a <= 0)
                return;
            // 舞台随棋盘缩放，遮罩按整页铺满。
            var page = ((RectTransform)rectTransform.parent).rect;
            float reach = Mathf.Max(page.width, page.height) / m_rectGiftStage.localScale.x + CENTER_Y;
            m_under.Slope(CENTER_X - reach, CENTER_X + reach, CENTER_Y - reach, CENTER_Y + reach, night, night);
        }

        private void DrawReveal(float t, Vector2 home)
        {
            var times = m_plan.Times;
            var night = s_night;
            float unveil = Mathf.Max(0, times.Open - m_settings.VeilLead);
            night.a = (1 - Smooth(unveil, unveil + m_settings.VeilSeconds, t)) * m_settings.GiftVeil;
            Veil(night);

            float enter = Spring(Step(0, m_settings.GiftEnterSeconds, t));
            float open = Smooth(times.Open, times.Open + m_settings.LidSeconds, t);
            float back = Smooth(times.Dock - times.Return, times.Dock, t);
            float pulse = 0;
            // 按下标取：Gifts 是接口，foreach 每帧会分配一个枚举器。
            for (int i = 0; i < m_plan.Gifts.Count; i++)
                pulse = Mathf.Max(pulse, 1 - Mathf.Clamp01(Mathf.Abs(m_plan.Gifts[i].Launch - t) / m_settings.PulseSeconds));
            var last = m_plan.Gifts[^1];
            float close = Smooth(last.Launch + m_settings.CloseDelay, last.Land, t);
            float swing = Mathf.Sin(Mathf.PI * back);
            float x = Mathf.Lerp(CENTER_X, home.x, back) - 62 * swing, y = Mathf.Lerp(CENTER_Y, home.y, back) - 108 * swing;
            GiftCenter = new Vector2(x, y);
            float homeWidth = m_scene.Home.rect.width * m_scene.Home.lossyScale.x / m_rectGiftStage.lossyScale.x;
            float width = Mathf.LerpUnclamped(m_settings.GiftWidth * enter, homeWidth * (1 + 14f / 108 * pulse), back);
            if (back < 1)
                DrawGlory(t, x, y, enter, 1 - back);

            float turn = 0.07f * Mathf.Sin(5 * t) * (1 - back) - 0.18f * swing;
            m_rectGiftBox.anchoredPosition = new Vector2(x, -y);
            m_rectGiftBox.localScale = Vector3.one * (width / BOX_WIDTH);
            m_rectGiftBox.localRotation = Clockwise(turn);
            Show(m_imgGiftStar, 1 - open);
            Show(m_imgGiftSmall, 1 - open);
            Show(m_imgGiftOpen, open * (1 - close));
            Show(m_imgGiftClosed, close);
            m_over.Place(x, y, 1, 1, turn);
            m_over.Twinkle(-width * 0.29f, -width * 0.19f, 0.94f, 1 - open, t);
            m_over.Glow(0, 0, width * 0.88f, s_cream, Mathf.Sin(Mathf.PI * open) + 0.85f * pulse);
            m_over.Home();
            Flare(m_over, x, y, Step(times.Open, times.Open + m_settings.OpenSparkSeconds, t), 17, 334);

            float caption = m_settings.CaptionDelay, leave = times.Dock - times.Return;
            float label = Smooth(caption, caption + m_settings.CaptionFadeInSeconds, t) *
                (1 - Smooth(leave, leave + m_settings.CaptionFadeOutSeconds, t));
            var ink = m_textGiftCaption.color;
            ink.a = label;
            m_textGiftCaption.color = ink;
            if (label <= 0)
                return;
            const float middle = CENTER_Y + 252, half = 56;
            m_over.Place(CENTER_X, middle, 1, label);
            m_over.Slope(-500, -200, -half, half, s_stripEnd, s_strip);
            m_over.Slope(-200, 200, -half, half, s_strip, s_strip);
            m_over.Slope(200, 500, -half, half, s_strip, s_stripEnd);
            m_over.Home();
        }

        // 礼盒在中央时背后的光：柔光、旋转的光束、光圈、星点、彩纸，以及飞向各订单卡的星。
        private void DrawGlory(float t, float x, float y, float enter, float strength)
        {
            m_under.Glow(x, y, 520 * enter, s_amber, 0.88f * strength);
            for (int i = 0; i < 14; i++)
            {
                m_under.Place(x, y, enter, 0.5f * strength, 0.29f * t + i * 2 * Mathf.PI / 14);
                m_under.Triangle(Vector2.zero, new Vector2(-48, -460), new Vector2(48, -460), s_ray, s_rayEnd, s_rayEnd);
            }
            m_under.Home();
            // 光圈、星点和彩纸随礼盒弹出，从领取算起，与打开的时刻无关；归位时还没播完就跟着淡掉。
            float ring = m_settings.EnterRingDelay, ringEnd = ring + m_settings.EnterRingSeconds, spark = m_settings.EnterSparkDelay;
            m_under.Ring(x, y, 260 + 640 * OutCubic(Step(ring, ringEnd, t)),
                strength * (1 - Smooth(ring + m_settings.EnterRingFadeDelay, ringEnd, t)));
            Flare(m_under, x, y, Step(spark, spark + m_settings.EnterSparkSeconds, t), 24, 510, strength);
            for (int i = 0; i < 16; i++)
            {
                float q = Step(m_settings.ConfettiDelay + m_settings.ConfettiDelaySpread * Noise(i),
                    m_settings.ConfettiEnd + m_settings.ConfettiEndSpread * Noise(i + 7), t);
                if (q is 0 or 1)
                    continue;
                float angle = i * 2.4f, r = (220 + 250 * Noise(i + 2)) * OutQuad(q);
                m_under.Place(x + Mathf.Cos(angle) * r, y + Mathf.Sin(angle) * r - 90 * Mathf.Sin(Mathf.PI * q) + 201 * q * q,
                    Mathf.Sqrt(Mathf.Sin(Mathf.PI * q)), strength * (1 - Smooth(0.68f, 1, q)), angle + q * 6);
                if (i % 3 == 0)
                    m_under.Star(0, 0, 42);
                else
                    m_under.Chip(16, 36, 4, i % 2 != 0 ? s_pink : s_ice);
            }
            m_under.Home();
            float first = Mathf.Max(0, m_plan.Times.Open - m_settings.OrderStarLead);
            for (int i = 0; i < ORDER_STARS; i++)
            {
                float start = first + m_settings.OrderStarInterval * i;
                float q = Step(start, start + m_settings.OrderStarSeconds, t);
                if (q is 0 or 1 || !m_scene.OrderStar(i, out var star))
                    continue;
                var to = ToStage(star);
                float a = OutQuad(q), sx = Mathf.Lerp(x, to.x, a), sy = Mathf.Lerp(y, to.y, a), fade = 1 - q * q;
                Trail(m_under, x, y, sx, sy, fade);
                m_under.Glow(sx, sy, 98, s_gold, fade);
                m_under.Star(sx, sy, 68 * fade);
                m_under.Twinkle(sx, sy, 1.05f, Mathf.Sin(Mathf.PI * q));
                Flare(m_under, to.x, to.y, Step(0.63f, 1, q), 6, 120);
            }
        }

        // 沿抛物线飞向目标，后面拖着光带。
        private void DrawFlight(Image icon, in MergeAssistGiftPlan.Gift gift, Vector2 from, Vector2 to, float t)
        {
            float q = Step(gift.Launch, gift.Land, t);
            float rise = gift.Cell < 0 ? m_settings.FlightDepotRise : Mathf.Min(m_settings.FlightRise, (to.y - from.y) * 0.19f);
            Vector2 now = Arc(from, to, rise, q), before = Arc(from, to, rise, Mathf.Max(0, q - 0.38f));
            Trail(m_trail, before.x, before.y, now.x, now.y, 1);
            m_trail.Glow(now.x, now.y, 114, s_flight, 0.85f);
            float size = PIECE * Mathf.Lerp(FLY_FROM, 1, OutQuad(Step(0, 0.36f, q))) + m_settings.FlightGrow * Mathf.Sin(q * Mathf.PI);
            var rect = icon.rectTransform;
            rect.anchoredPosition = new Vector2(now.x, -now.y);
            rect.localScale = Vector3.one * (size / rect.rect.width);
            rect.localRotation = Clockwise(-0.16f * Mathf.Sin(2 * Mathf.PI * q));
            if (!icon.gameObject.activeSelf)
                icon.gameObject.SetActive(true);
            m_spark.Twinkle(now.x + size * 0.3f, now.y - size * 0.28f, 0.55f, 0.94f, q * Mathf.PI);
        }

        private void DrawLanding(in MergeAssistGiftPlan.Gift gift, float age)
        {
            var item = m_scene.Cell(gift.Cell).Item;
            float grow = gift.Tool ? m_settings.ToolLandGrow : m_settings.LandGrow;
            item.localScale = Vector3.one * LandScale(grow, age);
            DrawLandEffects(gift, TargetOf(gift), age);
        }

        // 落地后棋子放大一下。
        private float LandScale(float grow, float age) => 1 + grow * Mathf.Sin(Mathf.PI * Step(0, m_settings.LandSeconds, age));

        // 落地的光圈，道具另有闪光。
        private void DrawLandEffects(in MergeAssistGiftPlan.Gift gift, Vector2 at, float age)
        {
            float ring = m_settings.LandRingSeconds;
            if (age < ring)
                m_trail.Ring(at.x, at.y, 124 + 62 * OutCubic(Step(0, ring, age)), 1 - Smooth(ring / 6, ring, age));
            if (gift.Tool && age < m_settings.ToolSettleSeconds)
                DrawToolFlash(at.x, at.y, age);
        }

        private void DrawToolFlash(float x, float y, float age)
        {
            float flash = 1 - Smooth(0.035f, m_settings.ToolFlashSeconds, age), ring = OutQuad(Step(0, m_settings.ToolRingSeconds, age));
            m_spark.Glow(x, y, 202, s_flash, flash);
            m_spark.Glow(x, y, 119, s_flashCore, flash);
            m_spark.Ring(x, y, 126 + 162 * ring, 1 - ring * ring);
            float fade = 1 - Smooth(0.05f, m_settings.ToolRaySeconds, age), radius = 55 + 82 * ring;
            if (fade > 0)
            {
                m_spark.Place(x, y, 1, fade);
                m_spark.Circle(32 + 94 * ring, 9 * (1 - ring) + 1, s_flashRing);
                for (int i = 0; i < 8; i++)
                {
                    m_spark.Place(x, y, 1, fade, (i + 1) * Mathf.PI / 4);
                    m_spark.Triangle(new Vector2(-6, -radius), new Vector2(0, -radius - 40), new Vector2(6, -radius), s_flashRay, s_flashRay,
                        s_flashRay);
                }
                m_spark.Home();
            }
            Flare(m_spark, x, y, Step(0, m_settings.ToolSparkSeconds, age), 13, 164);
            float glint = Step(m_settings.ToolGlintDelay, m_settings.ToolGlintDelay + m_settings.ToolGlintSeconds, age);
            m_spark.Twinkle(x - 55 + 113 * glint, y + 34 - 94 * glint, 1.5f * Mathf.Sin(Mathf.PI * glint), 0.98f, glint * Mathf.PI * 0.55f);
        }

        // 落地后放大的棋子回到原大小。
        private void ResetLanded()
        {
            for (int i = 0; i < m_landed; i++)
            {
                if (m_plan.Gifts[i].Cell >= 0)
                    m_scene.Cell(m_plan.Gifts[i].Cell).Item.localScale = Vector3.one;
            }
        }

        // 目标格或临时奖励仓的中心。
        private Vector2 TargetOf(in MergeAssistGiftPlan.Gift gift) =>
            ToStage(gift.Cell >= 0 ? m_scene.Cell(gift.Cell).RestPosition : m_scene.Depot.position);

        private static Vector2 Arc(Vector2 from, Vector2 to, float rise, float t)
        {
            var point = Vector2.Lerp(from, to, t);
            point.y -= rise * 4 * t * (1 - t);
            return point;
        }

        private static void Trail(MergeAssistPaint paint, float x, float y, float toX, float toY, float alpha)
        {
            paint.Streak(x, y, toX, toY, 26, s_trailMiddle, s_trailHead, 0.28f * alpha);
            paint.Streak(x, y, toX, toY, 10, s_trailMiddle, s_trailHead, alpha);
        }

        private static void Flare(MergeAssistPaint paint, float x, float y, float t, int count, float distance,
            float alpha = 1)
        {
            if (t is <= 0 or >= 1)
                return;
            for (int i = 0; i < count; i++)
            {
                var spark = SparkAt(i, t, distance);
                paint.Twinkle(x + spark.Position.x, y + spark.Position.y, spark.Scale, alpha * spark.Alpha, spark.Angle);
            }
        }

        // 只改渲染器的不透明度，不重建网格。
        private static void Show(Image image, float alpha)
        {
            bool shown = alpha > 0;
            if (image.gameObject.activeSelf != shown)
                image.gameObject.SetActive(shown);
            if (shown)
                image.canvasRenderer.SetAlpha(alpha);
        }
    }
}
