using UnityEngine;
using static GameLogic.MergePartyEase;

namespace GameLogic
{
    // 棋盘一侧：压暗、声波、触发的棋子、被升级的棋子、话筒光束和彩带。时刻与颜色照策划版 src/v3/motion.js 的 drawParty、partyResponse、
    // partyWave、partyBeam、partyConfetti。
    public partial class MergePartyShow
    {
        // 声波后面跟着两圈余波，只表现声音。
        private const float ECHO_SECONDS = 0.154f;
        // 光束从话筒落到触发格的时长，落到时声波出发。
        private const float BEAM_SECONDS = 0.57f;

        private static readonly Color[] s_beamColors = { StarLights.Rgb(0x58faff), StarLights.Rgb(0xfff7bd), StarLights.Rgb(0xff89ee) };
        private static readonly Color[] s_confettiColors =
        {
            StarLights.Rgb(0xfff3a0), StarLights.Rgb(0xff7cc1), StarLights.Rgb(0x6ffff1), StarLights.Rgb(0xffd576), StarLights.Rgb(0xefb2ff)
        };
        private static readonly Color s_night = StarLights.Rgb(0x1d073e);
        private static readonly Color s_gold = StarLights.Rgb(0xffe698), s_cream = StarLights.Rgb(0xfffdeb);
        private static readonly Color s_tickA = StarLights.Rgb(0xaffcff), s_tickB = StarLights.Rgb(0xfff8cb);
        private static readonly Color s_ice = StarLights.Rgb(0x75fcff), s_tile = StarLights.Rgb(0xfff9af, 0.282f);
        private static readonly Color s_tileEdge = StarLights.Rgb(0xfff8b1), s_burst = StarLights.Rgb(0xffe874);
        private static readonly Color s_shadow = StarLights.Rgb(0x381138, 0.73f);
        private static readonly Color s_beamHead = StarLights.Rgb(0xffb4ff), s_beamCore = StarLights.Rgb(0xffffdd);

        private void DrawBoard(float t, float focus, float bank)
        {
            var veil = s_night;
            veil.a = m_settings.Veil(t, bank, m_plan.Times) * focus;
            m_imgPartyVeil.color = veil;

            m_wave.Begin();
            DrawWave(t);
            m_wave.End();

            m_under.Begin();
            m_over.Begin();
            DrawTrigger(t, focus);
            for (int i = 0; i < m_plan.Responses.Count; i++)
            {
                var response = m_plan.Responses[i];
                float age = t - response.Arrival;
                m_pieces[i].Pose(response, age, m_plan.Times.SwapDelay);
                if (age >= 0 && age <= m_settings.ResponseSeconds)
                    DrawResponse(response, age);
            }
            m_under.End();
            m_over.End();
        }

        // 触发的棋子放大发光，光束落下时再顶一下。
        private void DrawTrigger(float t, float focus)
        {
            float start = m_plan.Times.WaveStart, left = m_settings.Trigger(t, m_plan.Times);
            m_imgPartyTrigger.gameObject.SetActive(left > 0);
            if (left > 0)
            {
                float alpha = focus * left;
                float scale = 1 + 0.23f * alpha + 0.16f * Pulse(Step(start - 0.18f, start + 0.26f, t));
                var under = m_under.Push(m_plan.X, m_plan.Y, scale, scale, alpha);
                m_under.Glow(0, 0, 154, s_gold, 0.86f);
                m_under.Glow(0, 0, 89, s_cream, 0.9f);
                m_under.Pop(under);
                m_imgPartyTrigger.rectTransform.anchoredPosition = new Vector2(m_plan.X, -m_plan.Y);
                m_imgPartyTrigger.rectTransform.localScale = new Vector3(scale, scale, 1);
                m_imgPartyTrigger.color = new Color(1, 1, 1, alpha);
                var over = m_over.Push(m_plan.X, m_plan.Y, scale, scale, alpha);
                for (int i = 0; i < 5; i++)
                {
                    float angle = i * 2 * Mathf.PI / 5 + t * 1.12f;
                    m_over.Twinkle(70 * Mathf.Cos(angle), 70 * Mathf.Sin(angle), 0.45f + 0.19f * Mathf.Sin(5 * t + i), 0.92f, angle);
                }
                m_over.Pop(over);
            }
            Flare(m_over, m_plan.X, m_plan.Y, Step(start - 0.04f, start + 0.72f, t), 24, 251);
        }

        private void DrawResponse(MergePartyPlan.Response response, float age)
        {
            var pose = new MergePartyPose(age, 1, m_settings);
            var old = m_under.Push(response.X, response.Y, alpha: pose.Fade);
            m_under.Glow(0, 0, 119, s_ice, 0.65f);
            m_under.Panel(-66, -66, 132, 132, 23, s_tile, s_tile, s_tileEdge, 5);
            m_under.Glow(0, -15, 136, s_burst, pose.Hit);
            m_under.Shadow(0, 48, 53, 14, s_shadow, 0.47f * pose.Rise);
            m_under.Pop(old);
            Flare(m_over, response.X, response.Y + pose.Lift, (age - m_plan.Times.SwapDelay) / 0.53f, 6, 96);
        }

        private void DrawWave(float t)
        {
            var times = m_plan.Times;
            float reach = m_plan.Radius + 88, speed = m_plan.Radius / times.Wave, x = m_plan.X, y = m_plan.Y;
            for (int j = 2; j >= 0; j--)
            {
                float r = speed * (t - times.WaveStart - ECHO_SECONDS * j);
                if (r <= 0 || r > reach)
                    continue;
                bool front = j == 0;
                var old = m_wave.Push(0, 0, alpha: (1 - Smooth(m_plan.Radius * 0.89f, reach, r)) * (front ? 0.99f : 0.58f));
                m_wave.Wave(x, y, r, j);
                if (front)
                    DrawWaveCrest(t, r, x, y);
                m_wave.Pop(old);
            }
        }

        // 波峰外侧随节拍伸缩的短线，内侧的星点与音符沿切线漂移。
        private void DrawWaveCrest(float t, float r, float x, float y)
        {
            int count = Mathf.Max(36, Mathf.FloorToInt(r * 0.40f));
            for (int i = 0; i < count; i++)
            {
                float angle = 2 * Mathf.PI * i / count;
                float fromX = x + (r + 10) * Mathf.Cos(angle), fromY = y + (r + 10) * Mathf.Sin(angle);
                if (!OnBoard(fromX, fromY, 0))
                    continue;
                float length = 6 + 30 * (0.5f + 0.5f * Mathf.Sin(8 * angle - 11 * t)) * (0.2f + 0.8f * Noise((i + 19) % 256));
                m_wave.Dash(fromX, fromY, angle, length, 4.8f, i % 2 == 0 ? s_tickA : s_tickB);
            }
            if (r <= 125)
                return;
            for (int i = 0; i < 21; i++)
            {
                float angle = Mathf.PI * 2 * i / 21 + 0.23f * t;
                float px = x + (r - 39) * Mathf.Cos(angle), py = y + (r - 39) * Mathf.Sin(angle);
                if (!OnBoard(px, py, 40))
                    continue;
                if (i % 3 != 0)
                {
                    m_wave.Twinkle(px, py, 0.36f + 0.22f * Noise(i), 0.97f, angle);
                    continue;
                }
                var old = m_wave.Push(px, py, 0.53f, 0.53f, 0.95f, 0.27f * Mathf.Sin(i + 5 * t));
                m_wave.Note(i % 5, i % 2 == 1);
                m_wave.Pop(old);
            }
        }

        // 落在棋盘格区域外扩 margin 之内；声波走远后大半在屏幕外，不必画。棋盘边框占 12 像素。
        private bool OnBoard(float x, float y, float margin) =>
            x > MergePartyPlan.BOARD_LEFT - 12 - margin && x < m_plan.BoardRight + 12 + margin &&
            y > MergePartyPlan.BOARD_TOP - 12 - margin && y < m_plan.BoardBottom + 12 + margin;

        // 光束与彩带盖在横幅上面。
        private void DrawSky(float t, float focus)
        {
            m_sky.Begin();
            if (t > m_plan.Times.WaveStart - BEAM_SECONDS && t < m_plan.Times.WaveStart + 0.28f)
                DrawBeam(t);
            DrawConfetti(t, focus);
            m_sky.End();
        }

        // 三股光从话筒拧着落到触发格。
        private void DrawBeam(float t)
        {
            float head = Step(m_plan.Times.WaveStart - BEAM_SECONDS, m_plan.Times.WaveStart, t), tail = Mathf.Max(0, head - 0.46f);
            var from = Microphone;
            Vector2 At(float k, int i)
            {
                float bend = Mathf.Sin(k * Mathf.PI);
                return new Vector2(Mix(from.x, m_plan.X, k) - 216 * bend + (i - 1) * 33 * bend * Mathf.Sin(8 * k + t * 6),
                    Mix(from.y, m_plan.Y, k) - 70 * Mathf.Sin(k * Mathf.PI * 2));
            }
            var old = m_sky.Push(0, 0, alpha: 1 - Smooth(m_plan.Times.WaveStart - 0.03f, m_plan.Times.WaveStart + 0.26f, t));
            for (int i = 0; i < 3; i++)
            {
                float width = i == 1 ? 16 : 8;
                var last = At(tail, i);
                for (int j = 1; j <= 16; j++)
                {
                    var next = At(Mix(tail, head, j / 16f), i);
                    m_sky.Taper(last.x, last.y, width * (j - 1) / 16f, next.x, next.y, width * j / 16f, s_beamColors[i]);
                    last = next;
                }
            }
            m_sky.Pop(old);
            var tip = At(head, 1);
            m_sky.Glow(tip.x, tip.y, 137, s_beamHead, 0.9f);
            m_sky.Glow(tip.x, tip.y, 71, s_beamCore);
            m_sky.Twinkle(tip.x, tip.y, 1.38f, 1, t * 3);
        }

        private void DrawConfetti(float t, float focus)
        {
            for (int i = 0; i < 56; i++)
            {
                bool opening = i < 30;
                float birth = opening ? 0.22f : m_plan.Times.WaveStart + 0.02f;
                float u = Step(birth + Noise(i) * 0.26f, birth + 2.42f + Noise(i + 71), t);
                if (u <= 0 || u >= 1)
                    continue;
                float x = Noise(i + 81) * 1080 + 57 * Mathf.Sin(8 * u + i);
                float y = (opening ? 180 : 675) + u * u * 1580 - 146 * Mathf.Sin(u * Mathf.PI) + Noise(i + 13) * 374;
                float scale = 0.6f + 0.68f * Noise(i + 42);
                var old = m_sky.Push(x, y, scale * (0.23f + 0.77f * Mathf.Abs(Mathf.Cos(12 * u + i))), scale,
                    0.91f * focus * (1 - Smooth(0.62f, 1, u)), u * 8 + i);
                m_sky.Chip(s_confettiColors[i % 5]);
                m_sky.Pop(old);
            }
        }

        // 从中心散开的一把星光。
        private static void Flare(MergePartyPaint paint, float x, float y, float t, int count, float distance)
        {
            if (t <= 0 || t >= 1)
                return;
            for (int j = 0; j < count; j++)
            {
                float angle = j * 2.4f + 0.43f, r = Out(t) * distance * (0.48f + 0.7f * Noise(j + 14));
                paint.Twinkle(x + Mathf.Cos(angle) * r, y + Mathf.Sin(angle) * r * 0.77f + 37 * t * t,
                    (0.26f + Noise(j + 90) * 0.54f) * Mathf.Pow(Pulse(t), 0.55f), 1 - t * t, t * 1.6f + j);
            }
        }
    }
}
