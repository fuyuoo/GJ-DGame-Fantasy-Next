using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using UnityEngine;
using static GameLogic.MergeToolWindPlan;
using AudioType = DGame.AudioType;

namespace GameLogic
{
    // 星风造型机：单风、双风。画法照策划版 v3/motion.js 的 windStorm，时间都是风的内部时间。
    public partial class MergeToolShow
    {
        private const int SOUND_WIND = 1100300;
        private const int SOUND_TWIN_WIND = 1100301;

        // 工程的道具图案占画布的比例比策划版小，按图案大小对齐。
        private const float TOOL_ART = 1.13f;
        // 策划版飞行中的棋子宽，比格子里的小一圈。
        private const float FLYING = 129f / CELL;
        // 落地后的光留在格上的时长。
        private const float LANDED_SECONDS = 0.55f;

        private static readonly Color32 s_dawn = new(255, 246, 183, 255);
        private static readonly Color32 s_landed = new(255, 244, 136, 255);
        private static readonly Color32 s_frontGlow = new(255, 243, 179, 255);
        private static readonly Color32 s_backGlow = new(77, 247, 238, 255);
        private static readonly Color32 s_trailPink = new(255, 159, 213, 255);
        private static readonly Color32 s_trailCyan = new(104, 246, 231, 255);
        private static readonly Color32 s_trailGold = new(255, 239, 172, 255);
        private static readonly Color32 s_slipPink = new(255, 212, 244, 255);
        private static readonly Color32 s_slipCyan = new(177, 255, 255, 255);
        private static readonly Color32 s_linkPink = new(255, 143, 216, 255);
        private static readonly Color32 s_linkGold = new(255, 229, 143, 255);
        private static readonly Color32 s_linkCyan = new(149, 255, 255, 255);
        private static readonly Color32 s_clash = new(255, 241, 178, 255);
        private static readonly Color32 s_clashRing = new(255, 246, 204, 255);
        private static readonly Color32 s_bloom = new(119, 255, 244, 255);
        private static readonly Color32 s_bloomCore = new(255, 252, 202, 255);
        private static readonly Color32 s_returnGold = new(255, 212, 148, 255);
        private static readonly Color32 s_returnCyan = new(176, 255, 245, 255);
        private static readonly Color32 s_returnGlow = new(255, 253, 180, 255);

        private MergeToolWindPlan m_wind;
        private int m_windTool;
        private float m_windTime;
        private Action m_windReturning;
        private Action m_windCalm;
        private AudioSourceAgent m_sound;

        /// <summary>
        /// 播完整段风。<paramref name="show"/> 收到这一刻要改的格子：棋子离格时清空，飞回落地时换成新的；
        /// 道具所在的格子由调用方在起播前清空。
        /// </summary>
        /// <param name="tool">造型机的棋子编号。</param>
        /// <param name="returning">第一件从风口飞出时调一次。</param>
        /// <param name="calm">信息栏该恢复时调一次。</param>
        internal UniTask PlayWind(MergeToolWindPlan plan, int tool, Action<MergeStageCell[]> show, CancellationToken token,
            Action returning = null, Action calm = null)
        {
            Stop();
            m_wind = plan;
            m_windTool = tool;
            m_windTime = -1;
            m_windReturning = returning;
            m_windCalm = calm;
            foreach (var item in plan.Items)
            {
                if (item.From != 0)
                    m_steps.Add(new Step(item.Take, item.Cell, 0));
                if (item.To != 0)
                    m_steps.Add(new Step(item.Land, item.Cell, item.To));
            }
            m_steps.Sort((a, b) => a.Time.CompareTo(b.Time));
            m_sound = SoundConfigMgr.Instance.Play(plan.Dual ? SOUND_TWIN_WIND : SOUND_WIND, AudioType.UISound, false);
            return Run(plan.Seconds, DrawWind, show, token);
        }

        private void DrawWind(float seconds)
        {
            var plan = m_wind;
            float t = seconds * plan.Tempo, u = t - plan.Shift;
            AdvanceSteps(t);
            Burst(t);
            m_windTime = t;

            BeginFrame();
            m_under.WindArea(plan.Left, plan.Top, plan.Width, plan.Height, seconds);
            if (t < 0.49f)
                DrawArrival(Step(0, 0.49f, t));

            bool twins = plan.Dual && t < 2.52f, main = u > -0.12f && u < 3.23f;
            if (twins && t > 0.28f && u < 0)
                DrawLink(plan.Eye(-1, t), plan.Eye(1, t), Smooth(0.28f, 0.63f, t) * (1 - Smooth(-0.42f, 0, u)));
            // 三股风各用一组节点，画面靠下的盖在上面。
            DrawEye(0, -1, twins, t);
            DrawEye(1, 1, twins, t);
            DrawEye(2, 0, main, t);
            SortEyes();

            if (plan.Dual && u > -0.22f && u < 0.64f)
                DrawClash(Step(-0.22f, 0.64f, u), t);
            if (u > 2.74f && u < 3.58f)
            {
                float light = Mathf.Sin(Mathf.PI * Step(2.74f, 3.46f, u));
                m_glow.SoftGlow(plan.BloomX, plan.BloomY, 405, s_bloom, light);
                m_glow.SoftGlow(plan.BloomX, plan.BloomY, 235, s_bloomCore, light);
                m_glow.Twinkle(plan.BloomX, plan.BloomY, 2.91f, light, t * 2.6f);
            }
            for (int i = 0; i < plan.Items.Count; i++)
                DrawReturn(plan.Items[i], i, t);
            EndFrame();
        }

        // 到时的回调和粒子：起手、汇合、散开和每件落地。
        private void Burst(float t)
        {
            var plan = m_wind;
            bool Reached(float time) => m_windTime < time && t >= time;
            if (Reached(plan.Return))
                m_windReturning?.Invoke();
            if (Reached(plan.NoteEnd))
                m_windCalm?.Invoke();
            if (Reached(0))
                m_sparks.Flare(plan.X, plan.Y, 15, 202, 0.49f / plan.Tempo);
            if (plan.Dual && Reached(plan.Shift - 0.22f))
                m_sparks.Flare(plan.BloomX, plan.BloomY, 25, 362, 0.86f / plan.Tempo);
            if (Reached(plan.Shift + 2.9f))
                m_sparks.Flare(plan.BloomX, plan.BloomY, 21, 311, 0.68f / plan.Tempo);
            for (int i = 0; i < plan.Items.Count; i++)
            {
                var item = plan.Items[i];
                if (item.To != 0 && Reached(item.Land))
                    m_sparks.Flare(item.X, item.Y, 5, 97, LANDED_SECONDS / plan.Tempo);
            }
        }

        // 造型机转着缩小，风从原地起来。
        private void DrawArrival(float q)
        {
            m_under.SoftGlow(m_wind.X, m_wind.Y, 246, s_dawn, 1 - q);
            for (int sign = m_wind.Dual ? -1 : 0; sign <= 1; sign += 2)
            {
                m_arrival.Draw(sign, m_windTool, m_wind.X + sign * q * 108, m_wind.Y - q * 63,
                    150 / CELL * TOOL_ART * (1 - Smooth(0.11f, 0.78f, q)), q * 4.2f + sign * 0.36f, 1 - q);
            }
        }

        // 两股风之间牵着的两道弧线。
        private void DrawLink(MergeToolEye a, MergeToolEye b, float power)
        {
            const int steps = 18;
            for (int side = -1; side <= 1; side += 2)
            {
                float midX = (a.X + b.X) / 2 - side * (b.Y - a.Y) * 0.31f, midY = (a.Y + b.Y) / 2 + side * (b.X - a.X) * 0.31f;
                m_under.Lift();
                for (int i = 0; i <= steps; i++)
                {
                    float k = i / (float)steps, rest = 1 - k;
                    var color = k < 0.5f ? Color32.Lerp(s_linkPink, s_linkGold, k * 2) : Color32.Lerp(s_linkGold, s_linkCyan, k * 2 - 1);
                    m_under.LineTo(rest * rest * a.X + 2 * rest * k * midX + k * k * b.X, rest * rest * a.Y + 2 * rest * k * midY + k * k * b.Y,
                        5, color, power);
                }
            }
        }

        private void DrawEye(int index, int lane, bool shown, float t)
        {
            var plan = m_wind;
            var view = m_eyes[index];
            var eye = shown ? plan.Eye(lane, t) : default;
            if (!shown || eye.Size <= 0)
            {
                view.Hide();
                return;
            }
            DrawTrail(lane, eye, t);
            bool pink = lane < 0;
            // 风柱摆动保持稳定；缎带、风眼和底部涡流共享递增的自转角。
            float local = t + (pink ? 1.21f : 0);
            float spin = !plan.Dual ? local
                : lane != 0 ? Turns(t, 0.66f, 2.1f, TWIN_SECONDS) + (pink ? 1.21f : 0)
                : Turns(TWIN_SECONDS, 0.66f, 2.1f, TWIN_SECONDS) + Turns(t - plan.Shift, 1.2f, 2.42f, 2.82f);
            view.Begin(eye, local, spin, pink, plan.Dual ? -8 : 8);
            for (int i = 0; i < plan.Items.Count; i++)
            {
                var item = plan.Items[i];
                if (item.From != 0 && item.Lane == lane && t >= item.Take && t < item.Vanish)
                    DrawSwallowed(view, item, i, eye, local, t);
            }
            view.End();
        }

        // 靠上的先画。只有次序变了才改节点顺序。
        private void SortEyes()
        {
            for (int i = 1; i < m_eyeOrder.Count; i++)
            {
                for (int j = i; j > 0 && m_eyeOrder[j - 1].Y > m_eyeOrder[j].Y; j--)
                {
                    (m_eyeOrder[j - 1], m_eyeOrder[j]) = (m_eyeOrder[j], m_eyeOrder[j - 1]);
                    m_eyeOrder[j].transform.SetSiblingIndex(j);
                }
            }
        }

        private readonly struct Pose
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Depth;
            public readonly float Tilt;
            public readonly float Size;
            public readonly float Alpha;

            public Pose(float x, float y, float depth, float tilt, float size, float alpha)
            {
                X = x;
                Y = y;
                Depth = depth;
                Tilt = tilt;
                Size = size;
                Alpha = alpha;
            }
        }

        // 靠近风眼时加快绕转，同时缩短半径。上升和转角分开，末段不减速悬停。
        // radius、x、y 的系数与 MergeToolCyclone.shader 的 Funnel 相同，要一起改，否则棋子离开风柱。
        private Pose Inward(Item item, float time, MergeToolEye eye)
        {
            bool dual = m_wind.Dual;
            float q = Step(item.Take, item.Vanish, time), rise = q * q * (3 - 2 * q);
            float turn = (dual ? q * (0.37f + 0.63f * q) : rise) * TAU * ((dual ? 1.32f : 1.16f) + 0.21f * MergeToolWindPlan.Random(item.Cell));
            float angle = item.Angle - turn, u = 0.06f + 0.91f * rise;
            float radius = 26 + 103 * u + 132 * u * u + 120 * (1 - rise) + 6;
            float depth = Mathf.Sin(angle);
            float x = u * (39 * Mathf.Sin(4.2f * time - 3 * u) - 32 * u) + radius * Mathf.Cos(angle);
            float y = 46 - 505 * u + depth * 0.24f * radius + u * 12 * Mathf.Sin(2 * angle + time);
            float follow = Smooth(0, dual ? 0.47f : 0.53f, q);
            float size = Mix(1, Mathf.Min(0.82f, 0.54f * eye.Size + 0.16f), follow) * (1 + 0.16f * depth * follow);
            return new Pose(
                Mix(item.X, eye.X + x * eye.Size, follow) + 9 * Mathf.Sin(q * 13 * Mathf.PI) * (1 - follow),
                Mix(item.Y, eye.Y + y * eye.Height, follow) - Mathf.Sin(Mathf.PI * q) * 38,
                Mix(1, depth, follow),
                0.35f * (angle - item.Angle) + 0.19f * Mathf.Sin(q * 5 * Mathf.PI),
                size * (1 - Smooth(0.79f, 1, q)), 1 - Smooth(0.88f, 1, q));
        }

        private void DrawSwallowed(MergeToolEyeView view, Item item, int key, MergeToolEye eye, float local, float t)
        {
            var pose = Inward(item, t, eye);
            bool front = pose.Depth >= 0;
            var glow = front ? view.FrontGlow : view.BackGlow;
            if (m_wind.Dual && front)
                DrawSlipstream(glow, item, t, pose);
            glow.SoftGlow(pose.X, pose.Y, 84 * pose.Size, front ? s_frontGlow : s_backGlow, 0.55f * pose.Alpha);
            // 离格时与棋盘上一样大，卷起来后收到策划版的大小。
            float art = Mix(1, FLYING, Step(item.Take, item.Take + 0.2f, t));
            (front ? view.FrontPieces : view.BackPieces).Draw(key, item.From, pose.X, pose.Y, pose.Size * art, pose.Tilt, pose.Alpha);
            if (!front)
                return;
            float cos = Mathf.Cos(pose.Tilt) * pose.Size, sin = Mathf.Sin(pose.Tilt) * pose.Size;
            view.Sparkle.Twinkle(pose.X + 47 * cos + 28 * sin, pose.Y + 47 * sin - 28 * cos, 0.47f * pose.Size, 0.9f * pose.Alpha, pose.Tilt + t * 3);
        }

        // 沿棋子真正经过的位置画短弧，速度越高拖尾越长。
        private void DrawSlipstream(MergeToolPaint paint, Item item, float t, Pose pose)
        {
            float age = Step(item.Take, item.Vanish, t);
            if (age is < 0.14f or > 0.94f)
                return;
            var tint = item.Lane < 0 ? s_slipPink : s_slipCyan;
            float power = 0.58f * Mathf.Sin(Mathf.PI * age);
            paint.Lift();
            paint.LineTo(pose.X, pose.Y, 13, tint, power);
            for (int i = 1; i <= 6; i++)
            {
                float at = Mathf.Max(item.Take, t - i * 0.012f);
                var past = Inward(item, at, m_wind.Eye(item.Lane, at));
                paint.LineTo(past.X, past.Y, 3 + (6 - i) * 1.7f, tint, power * (1 - i / 7f));
            }
        }

        // 风眼走过的路：一条宽带和两侧的金线。
        private void DrawTrail(int lane, MergeToolEye eye, float t)
        {
            const int steps = 21;
            float start = lane != 0 ? 0 : m_wind.Shift;
            float history = m_wind.Dual ? 0.24f + 0.18f * Smooth(0, 1.84f, t - start) : 0.44f;
            float strength = 0.75f * Mathf.Min(1, eye.Size * 1.7f);
            for (int i = 0; i <= steps; i++)
            {
                float at = Mathf.Max(start, t - (1 - i / (float)steps) * history);
                var past = m_wind.Eye(lane, at);
                m_trail[i] = new Vector3(past.X, past.Y, at);
            }
            for (int side = -1; side <= 1; side++)
            {
                m_under.Lift();
                for (int i = 0; i <= steps; i++)
                {
                    float k = i / (float)steps;
                    var past = m_trail[i];
                    m_under.LineTo(past.x + 23 * side * Mathf.Cos(9 * past.z), past.y + 24 * side * Mathf.Sin(9 * past.z), (side == 0 ? 15 : 5) * k,
                        side != 0 ? s_trailGold : lane < 0 ? s_trailPink : s_trailCyan, k * strength);
                }
            }
        }

        // 两股风撞在一起：亮光、闪光和一圈光环。
        private void DrawClash(float hit, float t)
        {
            float x = m_wind.BloomX, y = m_wind.BloomY, light = Mathf.Sin(Mathf.PI * hit);
            m_top.SoftGlow(x, y, 439, s_clash, light * 0.87f);
            m_top.Twinkle(x, y, 2.76f, light, t * 3);
            m_top.Ring(x, y, 38 + 340 * Out(hit), (1 - hit) * 16, s_clashRing, light * 0.94f);
        }

        // 产物和没用上的原件从风口飞回格子，落地后光再留一会儿。
        private void DrawReturn(Item item, int key, float t)
        {
            if (item.To == 0 || t < item.Send)
                return;
            if (t >= item.Land)
            {
                float landed = t - item.Land;
                if (landed >= LANDED_SECONDS)
                    return;
                m_glow.SoftGlow(item.X, item.Y, 112, s_landed, 0.95f);
                m_pieces.Draw(key, item.To, item.X, item.Y, 1);
                return;
            }
            float q = Step(item.Send, item.Land, t), startX = m_wind.BloomX, startY = m_wind.BloomY;
            (float X, float Y) Point(float k)
            {
                float bend = Mathf.Sin(k * Mathf.PI);
                return (Mix(startX, item.X, Out(k)) + bend * (78 * Mathf.Sin(item.Angle) - 33),
                    Mix(startY, item.Y, k * k * (3 - 2 * k)) - 132 * bend);
            }
            for (int i = 6; i >= 1; i--)
            {
                var past = Point(Mathf.Max(0, q - i * 0.03f));
                m_glow.SoftGlow(past.X, past.Y, 46 - i * 3, i % 2 == 1 ? s_returnGold : s_returnCyan, 0.7f - i * 0.08f);
            }
            var at = Point(q);
            float size = 0.36f + 0.64f * Out(q) + 0.14f * Mathf.Sin(Mathf.PI * q), alpha = Smooth(0, 0.12f, q);
            float tilt = 0.32f * Mathf.Sin(q * TAU + item.Cell) * (1 - q);
            m_glow.SoftGlow(at.X, at.Y, 113 * size, s_returnGlow, 0.93f * alpha);
            // 落地时与棋盘上一样大。
            m_movers.Draw(key, item.To, at.X, at.Y, size * Mix(FLYING, 1, q), tilt, alpha);
            m_top.Twinkle(at.X + 53 * size, at.Y - 35 * size, 0.67f * size, 0.92f * alpha, q * 4);
        }

        // 风眼走过的位置与时刻，每帧重算。
        private readonly Vector3[] m_trail = new Vector3[22];
    }
}
