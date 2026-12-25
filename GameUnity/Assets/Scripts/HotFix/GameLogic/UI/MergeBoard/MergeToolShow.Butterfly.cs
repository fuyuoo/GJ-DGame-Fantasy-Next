using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using static GameLogic.MergeToolWindPlan;

namespace GameLogic
{
    // 蝴蝶发夹：单蝶、双蝶、蝶加磁铁和蝶加造型机。画法照策划版 butterfly-motion.js 的 drawRun；订单聚焦在 MergeToolShow.Focus.cs，
    // 旋风那一段在 MergeToolShow.Cyclone.cs。
    // 位置先按格算，画的时候乘一格的像素。
    public partial class MergeToolShow
    {
        private const int SOUND_BUTTERFLY_START = 1100340;
        private const int SOUND_BUTTERFLY_TAKE_OFF = 1100341;
        private const int SOUND_BUTTERFLY_AIM = 1100342;
        private const int SOUND_BUTTERFLY_DIVE = 1100345;
        private const int SOUND_BUTTERFLY_FILL = 1100346;
        private const int SOUND_BUTTERFLY_WIND_FILL = 1100349;
        private const int SOUND_BUTTERFLY_WIND = 1100352;
        private const int SOUND_BUTTERFLY_WIND_BLAST = 1100353;
        // 从起手到旋风收掉，编号连着。
        private const int SOUND_BUTTERFLY_COUNT = 14;
        private const int TEXT_FILLED = 51000869;

        // 撞击的光圈、光柱和花瓣多久散完，订单卡上的光环多久散完。
        private const float RING_SECONDS = 0.366f;
        private const float IMPACT_SECONDS = 0.85f;
        private const float ARRIVED_SECONDS = 0.49f;
        private const int TRAIL_STEPS = 22;

        private static readonly Color32 s_tokenRing = new(255, 152, 48, 255);
        private static readonly Color32 s_tokenInner = new(255, 246, 170, 255);
        private static readonly Color32 s_tokenSweep = new(255, 251, 225, 255);
        private static readonly Color32 s_tokenStar = new(255, 251, 209, 255);
        private static readonly Color32 s_launchRay = new(255, 249, 174, 255);
        private static readonly Color32 s_joinFlash = new(255, 243, 248, 255);
        private static readonly Color32 s_joinHit = new(255, 183, 77, 255);
        private static readonly Color32 s_joinStar = new(255, 252, 161, 255);
        private static readonly Color32 s_markRing = new(255, 255, 205, 255);
        private static readonly Color32 s_scanStar = new(255, 248, 229, 255);
        private static readonly Color32 s_trailCore = new(255, 253, 243, 255);
        private static readonly Color32 s_trailStar = new(255, 255, 234, 255);
        private static readonly Color32 s_arrivedStar = new(255, 243, 174, 255);
        private static readonly Color32[] s_petals = { default, new(255, 154, 218, 255), new(255, 243, 206, 255), new(239, 177, 255, 255) };
        // 每只蝴蝶一种颜色，超出时循环。
        private static readonly Color32[] s_butterflyColors =
        {
            new(255, 96, 171, 255), new(72, 219, 255, 255), new(201, 139, 255, 255), new(255, 188, 67, 255), new(100, 237, 191, 255)
        };

        // 每件补上的棋子各一条飘字，从连击数的文字克隆。
        private readonly List<Text> m_fillLabels = new();
        // 磁铁吸合中，还停在格子里的棋子。
        private readonly Dictionary<int, int> m_held = new();
        // 每件缺件在订单卡上的位置（格），每帧重算，跟着订单栏移动。
        private readonly List<Vector2> m_orderPoints = new();
        private readonly Vector2[] m_trailPoints = new Vector2[TRAIL_STEPS + 1];
        private MergeToolButterflyPlan m_butterfly;
        private MergeButterflyShowSettings m_butterflySettings;
        private int m_butterflyTool;
        private float m_butterflyTime;
        private int m_nextNote;
        private Action<MergeToolButterflyPlan.Step> m_noted;
        private Action<int> m_receipted;

        /// <summary>
        /// 播完蝴蝶发夹的一种用法，期间压暗棋盘上方、把目标订单卡提到压暗之上。<paramref name="show"/> 收到这一刻要改的格子：
        /// 材料由表现层画时清空，补上的棋子到结束时才放回格子。道具所在的格子由调用方在起播前清空。
        /// </summary>
        /// <param name="butterfly">蝴蝶发夹的棋子编号。</param>
        /// <param name="orders">订单栏：目标订单卡在这里。</param>
        /// <param name="receipted">第几件的星光到达订单卡时调一次；订单卡的已有数量这时才该加上。</param>
        /// <param name="noted">信息栏该换成这一步的说明时调一次。</param>
        internal UniTask PlayButterfly(MergeToolButterflyPlan plan, int butterfly, MergeOrderBar orders, Action<MergeStageCell[]> show,
            CancellationToken token, Action<int> receipted = null, Action<MergeToolButterflyPlan.Step> noted = null)
        {
            Stop();
            token.ThrowIfCancellationRequested();
            PrepareButterfly(plan, butterfly);
            m_noted = noted;
            m_receipted = receipted;
            if (plan.Wind != null)
            {
                AddCycloneSteps(plan);
            }
            else if (plan.Pulls.Count == 0)
            {
                foreach (var fill in plan.Fills)
                    m_steps.Add(new Step(0, fill.Cell, 0));
            }
            foreach (var pull in plan.Pulls)
            {
                m_steps.Add(new Step(plan.PullStart - MergeToolButterflyPlan.GATHER_LEAD, pull.Pair.Source, 0));
                m_steps.Add(new Step(plan.PullStart - MergeToolButterflyPlan.GATHER_LEAD, pull.Pair.Target, 0));
            }
            foreach (var fill in plan.Fills)
            {
                // 进临时奖励仓的不在格子里。
                if (fill.Cell >= 0)
                    m_steps.Add(new Step(plan.Seconds, fill.Cell, fill.Piece));
            }
            // 空着的临时奖励仓这时就让入口出现，订单栏按右移后的位置滑；等棋子飞到再出现，会把聚焦的订单卡推出屏幕。
            if (plan.Fills.Any(fill => fill.Cell < 0))
                orders.ShowDepotIncoming();
            BeginFocus(orders, plan.Fills.Select(fill => fill.OrderId).Distinct().ToArray());
            return Run(plan.Seconds, DrawButterfly, show, token);
        }

        private void PrepareButterfly(MergeToolButterflyPlan plan, int butterfly)
        {
            m_butterfly = plan;
            m_butterflyTool = butterfly;
            m_butterflyTime = -1;
            m_nextCue = m_nextNote = 0;
            m_noted = null;
            m_receipted = null;
            m_wings.Show(m_icons.Get(MergeIcons.Piece(butterfly)));
            while (m_fillLabels.Count < plan.Fills.Count)
            {
                var label = UnityEngine.Object.Instantiate(m_textToolCombo, m_rectToolStage, false);
                label.GetComponent<Outline>().effectColor = s_gold;
                m_fillLabels.Add(label);
            }
            foreach (var label in m_fillLabels)
                label.text = G.R(plan.Wind != null ? TEXT_WIND_FILLED : TEXT_FILLED);
            m_orderPoints.Clear();
            foreach (var _ in plan.Fills)
                m_orderPoints.Add(new Vector2(m_columns / 2f, -1.3f));
        }

        private void DrawButterfly(float t)
        {
            var plan = m_butterfly;
            AdvanceSteps(t);
            if (!m_warming)
                PlayCues(plan.Cues, t);
            for (; m_nextNote < plan.Notes.Count && plan.Notes[m_nextNote].Time <= t; m_nextNote++)
                m_noted?.Invoke(plan.Notes[m_nextNote].Step);
            BeginFrame();
            float age = ButterflyAge(t), focus = m_butterflySettings.Focus(age, ButterflyAge(plan.Seconds));
            DrawShade(m_butterflySettings.ShadeAlpha * focus);
            DrawFocus(focus);

            float shake = 0;
            for (int i = 0; i < plan.Impacts.Count; i++)
            {
                var impact = plan.Impacts[i];
                if (t < impact.Time)
                    continue;
                float since = ButterflyAge(impact.Time, t);
                shake = Mathf.Max(shake, m_butterflySettings.Shake * impact.Power * Mathf.Exp(-21 * since));
                // 力度超过 1 的是补件和收风，迸发大一号，另有光柱和花瓣。
                bool strong = impact.Power > 1;
                var center = FillPoint(impact.Cell);
                if (ButterflyReached(impact.Time, t))
                    m_sparks.Burst(center.x, center.y, ImpactColor(impact), strong, i, impact.Time < plan.Launch ? 1 : plan.Speed, false);
                float ring = Step(0, RING_SECONDS, since), unit = (strong ? 1.95f : 1) * CELL, thin = 1 - 0.6f * ring;
                m_top.Ring(center.x, center.y, (0.15f + Out(ring) * 0.77f) * unit, 0.11f * thin * CELL, ImpactColor(impact), 1 - ring);
                m_top.Ring(center.x, center.y, (0.16f + Out(ring) * 0.73f) * unit, 0.055f * thin * CELL, s_white, 1 - ring);
                if (strong)
                    DrawStrongImpact(impact, center, since, age);
            }
            m_rectToolStage.anchoredPosition = m_stageHome +
                new Vector2(Mathf.Sin(age * 135), -Mathf.Cos(age * 97)) * (shake * CELL * m_rectToolStage.localScale.x);

            if (plan.Wind != null)
                DrawCyclone(t);
            else if (plan.Pulls.Count > 0)
                DrawPulls(t);
            else
                DrawMaterials(t);
            // 合体后到起飞前，带着的道具画在蝴蝶前面；飞起来以后在后面。
            CarryInFront(CarriedTool != 0 && t >= plan.Charge + MergeToolButterflyPlan.JOIN_SECONDS && t < plan.Launch);
            if (t < plan.Launch)
                DrawLaunch(t);
            for (int i = 0; i < plan.Flights.Count; i++)
                DrawFlight(i, t);
            for (int i = 0; i < plan.Fills.Count; i++)
                DrawFill(i, t);
            m_butterflyTime = t;
            EndFrame();
        }

        // 飞行的棋子和蝴蝶是相邻的两层，换一下先后。
        private void CarryInFront(bool front)
        {
            int movers = m_rectToolMovers.GetSiblingIndex(), wings = m_rectToolWings.GetSiblingIndex();
            if (movers > wings != front)
                m_rectToolMovers.SetSiblingIndex(wings);
        }

        // 这一帧刚走到 time。
        private bool ButterflyReached(float time, float t) => m_butterflyTime < time && t >= time;

        private static Color32 FillColor(int index) => s_butterflyColors[index % s_butterflyColors.Length];

        private Color32 ImpactColor(MergeToolButterflyPlan.Impact impact) => impact.Fill >= 0 ? FillColor(impact.Fill)
            : impact.Time < m_butterfly.Launch ? s_joinHit : m_butterfly.Wind != null ? s_blue : s_pink;

        // 叠放在一起的两件里不是蝴蝶的那件，双蝶和单蝶没有。
        private int CarriedTool => m_butterfly.Pulls.Count == 0 && m_butterfly.Wind == null ? 0
            : m_butterfly.Dragged == m_butterflyTool ? m_butterfly.Dropped : m_butterfly.Dragged;

        // 单蝶、双蝶的材料：蝴蝶快到时亮起标记，命中前一瞬抖动。
        private void DrawMaterials(float t)
        {
            for (int i = 0; i < m_butterfly.Fills.Count; i++)
            {
                var fill = m_butterfly.Fills[i];
                if (t >= fill.When)
                    continue;
                var center = Center(fill.Cell);
                float k = Step(fill.When - 0.91f, fill.When - 0.38f, t);
                DrawMark(center, FillColor(i), k, t);
                m_pieces.Draw(fill.Cell, fill.From, center.x, center.y, 1 + 0.08f * k, t > fill.When - 0.21f ? 0.09f * Mathf.Sin(t * 62) : 0);
            }
        }

        // 被选中的格子：柔光、四段转动的弧和四颗星。
        private void DrawMark(Vector2 center, Color32 color, float alpha, float t)
        {
            m_glow.Glow(center.x, center.y, 0.8f * CELL, color, 0.71f * alpha);
            for (int i = 0; i < 4; i++)
            {
                float angle = i * TAU / 4 + t * 2;
                m_glow.Ring(center.x, center.y, 0.55f * CELL, 0.074f * CELL, color, alpha, angle, 0.93f);
                m_glow.Ring(center.x, center.y, 0.54f * CELL, 0.036f * CELL, s_markRing, alpha, angle, 0.9f);
                m_glow.Star(center.x + Mathf.Cos(angle) * 0.54f * CELL, center.y + Mathf.Sin(angle) * 0.54f * CELL, 0.082f * CELL, s_white, alpha);
            }
        }

        // 单蝶原地振翅；叠放的两件绕开、相吸、合成一只，带上另一件道具。
        private void DrawLaunch(float t)
        {
            var plan = m_butterfly;
            var center = Center(plan.Target);
            var color = plan.Wind != null ? s_blue : plan.Pulls.Count > 0 ? s_pink : s_purple;
            if (!plan.Joined)
            {
                float grow = Step(0, plan.Launch, t);
                m_glow.Glow(center.x, center.y, 1.32f * CELL, s_purple, 1);
                m_glow.Rays(center.x, center.y, 1.76f * CELL, 14, t * 2, s_launchRay, grow * 0.59f);
                m_glow.Ring(center.x, center.y, (0.6f + Out(grow) * 0.65f) * CELL, 0.055f * CELL, s_gold, 1 - grow);
                m_wings.Draw(center.x, center.y, 1.05f + 0.52f * Mathf.Sin(grow * Mathf.PI) - 0.2f * Mathf.Sin(grow * TAU), -0.17f + 0.28f * grow, t, 1, 0.59f);
                return;
            }
            float u = t - plan.Charge;
            if (u < 0)
            {
                float f = Smooth(0, plan.Charge, t), rise = Mathf.Sin(f * Mathf.PI);
                var moved = Vector2.Lerp(Center(plan.Source), center, f) + Vector2.down * (0.72f * CELL * rise);
                DrawToken(-2, plan.Dropped, center, 1, t);
                DrawToken(-1, plan.Dragged, moved, 1 + 0.2f * rise, t);
                return;
            }
            float k = Step(0, MergeToolButterflyPlan.JOIN_SECONDS, u);
            if (k < 1)
            {
                float turn = k * 2.9f - 0.9f, spread = Mathf.Sin(k * Mathf.PI), gap = 1.36f * spread * CELL;
                var inner = new Vector2(Mathf.Clamp(center.x, 1.8f * CELL, (m_columns - 1.8f) * CELL),
                    Mathf.Clamp(center.y, 1.82f * CELL, (m_rows - 1.82f) * CELL));
                var hub = Vector2.Lerp(center, inner, spread);
                var offset = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)) * gap;
                for (int i = 0; i < 2; i++)
                    m_glow.Ring(hub.x, hub.y, gap, 0.105f * CELL, color, 0.72f, turn + i * Mathf.PI - 2, 1.9f);
                if (plan.Pulls.Count > 0)
                {
                    DrawArc(hub + offset, hub - offset, s_pink, t * 23, 1);
                }
                else if (plan.Wind == null)
                {
                    for (int i = 0; i < 12; i++)
                    {
                        float angle = turn + i * TAU / 12, reach = gap + 0.4f * CELL;
                        m_glow.Star(hub.x + Mathf.Cos(angle) * reach, hub.y + Mathf.Sin(angle) * reach, 0.096f * CELL,
                            i % 2 == 1 ? s_joinStar : s_white, 0.91f, i + t * 5);
                    }
                }
                DrawToken(-1, plan.Dragged, hub + offset, 1.03f + 0.18f * k, t);
                DrawToken(-2, plan.Dropped, hub - offset, 1.03f + 0.18f * k, t);
                return;
            }
            float z = Step(MergeToolButterflyPlan.JOIN_SECONDS, plan.Launch - plan.Charge, u);
            m_glow.Rays(center.x, center.y, 3.2f * CELL, 16, t, color, 0.45f * (1 - z));
            m_glow.Glow(center.x, center.y, 2.2f * CELL, s_joinFlash, 1 - z);
            m_glow.Ring(center.x, center.y, 2.6f * Out(z) * CELL, 0.12f * (1 - z) * CELL, s_gold, 1 - z);
            m_wings.Draw(center.x, center.y, 1.16f + 0.45f * Mathf.Sin(z * Mathf.PI), -0.12f, t);
            if (CarriedTool != 0)
                m_movers.Draw(-1, CarriedTool, center.x + 0.22f * CELL, center.y + 0.45f * CELL, 0.75f * TOOL_ART, 0.24f);
        }

        // 道具发光的样子：光晕、双环、转动的高光和三颗绕行的星，蝴蝶轻轻扇翅。
        private void DrawToken(int key, int tool, Vector2 at, float size, float t)
        {
            float unit = size * CELL;
            m_glow.Glow(at.x, at.y, 0.82f * unit, s_gold, 0.92f);
            m_glow.Ring(at.x, at.y, 0.52f * unit, 0.062f * unit, s_tokenRing, 1);
            m_glow.Ring(at.x, at.y, 0.514f * unit, 0.043f * unit, s_tokenInner, 1);
            for (int i = 0; i < 3; i++)
            {
                float angle = t * 2 + i * TAU / 3;
                m_glow.Ring(at.x, at.y, 0.55f * unit, 0.033f * unit, s_tokenSweep, 0.94f, angle, 0.67f);
                m_top.Star(at.x + Mathf.Cos(angle) * 0.546f * unit, at.y + Mathf.Sin(angle) * 0.546f * unit,
                    (0.087f + 0.025f * Mathf.Cos(t * 6 + i)) * unit, s_tokenStar, 1);
            }
            if (tool == m_butterflyTool)
                m_wings.Draw(at.x, at.y, 1.06f * size, -0.1f + 0.065f * Mathf.Sin(t * 4), t * 0.48f, 1, 0.38f);
            else
                m_movers.Draw(key, tool, at.x, at.y, (0.94f + 0.04f * Mathf.Sin(t * 5)) * size * TOOL_ART, -0.11f + 0.056f * Mathf.Cos(t * 4));
        }

        // 一只蝴蝶从合体处飞到棋盘上沿、对着订单卡停一下，再俯冲到材料上。
        private void DrawFlight(int index, float t)
        {
            var flight = m_butterfly.Flights[index];
            if (t < flight.Begin || t > flight.End)
                return;
            var color = FillColor(index);
            Vector2 from = Center(m_butterfly.Target) / CELL, to = Center(flight.Cell) / CELL, order = m_orderPoints[index];
            float sign = OrderSide(order), right = m_columns - 0.52f, x = Mathf.Clamp(order.x, 0.52f, right);
            // 几只停得比一个翼展还近时错开。策划版是 1.05，工程的需求图标位置略有出入，照搬会差一点不错开。
            int lane = 0;
            for (int i = 0; i < index; i++)
            {
                if (Mathf.Abs(Mathf.Clamp(m_orderPoints[i].x, 0.52f, right) - x) < 1.2f)
                    lane++;
            }
            var stop = new Vector2(x + sign * lane * 0.36f, -0.42f + lane * 1.12f);
            // 双蝶同时放出几只，各甩向一边。
            float spread = CarriedTool == 0 && m_butterfly.Joined ? (index - 1) * 2.25f : sign * 1.14f;
            var path = new FlightPath(flight, from, stop, to, spread, sign, m_columns);
            var at = path.At(t);
            float bank = MergeToolWindPlan.Clamp(0.5f + (at.x - path.At(Mathf.Max(flight.Begin, t - 0.022f)).x) / CELL * 0.98f) * 2 - 1;
            DrawWingTrail(m_glow, path, t, flight.Begin, color, 1);
            float near = 1 - Mathf.Abs(t - flight.Scan) * 4;
            if (near > 0)
            {
                m_glow.Glow(stop.x * CELL, stop.y * CELL, 1.13f * CELL, s_gold, near);
                m_glow.Star((stop.x + Mathf.Cos(t * 7) * 0.53f) * CELL, (stop.y + Mathf.Sin(t * 7) * 0.53f) * CELL, 0.18f * CELL, s_scanStar, near);
            }
            float dive = Step(flight.End - 0.19f, flight.End, t);
            float size = (m_butterflySettings.FlightSize + m_butterflySettings.FlightSwell * Mathf.Sin(Step(flight.Begin, flight.End, t) * Mathf.PI)) *
                         (1 - 0.59f * dive * dive * dive * dive);
            m_glow.Glow(at.x, at.y, size * 0.88f * CELL, color, 0.84f);
            for (int i = 0; i < 10; i++)
            {
                float age = 0.046f * i + 0.025f, rest = 1 - i / 10f;
                if (t - flight.Begin < age)
                    break;
                var past = path.At(t - age);
                float turn = i * 2.4f + t * 4, reach = (0.14f + 0.32f * (1 - rest)) * CELL;
                m_glow.Star(past.x + Mathf.Cos(turn) * reach, past.y + Mathf.Sin(turn) * reach,
                    (0.06f + 0.074f * Mathf.Abs(Mathf.Sin(t * 15 + i * 2))) * rest * CELL, i % 2 == 1 ? s_gold : s_white, 0.97f * rest, t * 2);
            }
            if (CarriedTool != 0)
            {
                float carriedX = at.x - 0.18f * bank * CELL, carriedY = at.y + size * 0.39f * CELL;
                m_movers.Draw(-1, CarriedTool, carriedX, carriedY, size * 0.74f * TOOL_ART, 0.18f + bank * 0.32f);
                if (m_butterfly.Wind == null)
                    m_glow.Ring(carriedX, carriedY, size * 0.38f * CELL, 0.024f * CELL, s_gold, 0.92f, t * 8, 4.4f);
            }
            m_wings.Draw(at.x, at.y, size, 0.68f * bank - 0.16f * Mathf.Sin(t * 6), t - flight.Begin, 1, 1, bank);
        }

        // 订单在右半边时从左侧绕过去，反过来也是。
        private float OrderSide(Vector2 order) => order.x > (m_columns + 1) / 2f ? -1 : 1;

        // 拖尾沿着的一条路，按时刻给出位置。写成结构：每帧要新建，用委托会产生垃圾。
        private interface ITrailPath
        {
            Vector2 At(float s);
        }

        // 蝴蝶：从合体处到订单前停一下，再到材料。from、stop、to 的单位是格。
        private readonly struct FlightPath : ITrailPath
        {
            private readonly MergeToolButterflyPlan.Flight m_flight;
            private readonly Vector2 m_from, m_stop, m_to;
            private readonly float m_spread, m_sign, m_columns;

            public FlightPath(MergeToolButterflyPlan.Flight flight, Vector2 from, Vector2 stop, Vector2 to, float spread, float sign, float columns)
            {
                m_flight = flight;
                m_from = from;
                m_stop = stop;
                m_to = to;
                m_spread = spread;
                m_sign = sign;
                m_columns = columns;
            }

            public Vector2 At(float s)
            {
                if (s <= m_flight.Scan)
                {
                    return MergeToolPaint.Curve(m_from, new Vector2(m_from.x + m_spread, m_from.y - 1.68f),
                        new Vector2(m_stop.x - m_sign * 1.12f, m_stop.y + 1.16f), m_stop,
                        Out(Step(m_flight.Begin, m_flight.Scan, s) * 0.65f) / Out(0.65f)) * CELL;
                }
                float k = Step(m_flight.Scan, m_flight.End, s);
                return MergeToolPaint.Curve(m_stop, new Vector2(Mathf.Clamp(m_stop.x - m_sign * 1.47f, 0.36f, m_columns - 0.4f), m_stop.y - 0.24f),
                    new Vector2(Mathf.Clamp(m_to.x + m_sign * 2.36f, 0.47f, m_columns - 0.47f), m_to.y - 1.68f), m_to,
                    0.26f * k + 0.74f * k * k) * CELL;
            }
        }

        // 蝶加磁铁：蝴蝶绕着磁铁等吸合，再俯冲到结果上。
        private readonly struct DivePath : ITrailPath
        {
            private readonly Vector2 m_anchor;
            private readonly float m_start, m_across, m_side;

            /// <param name="start">开始吸合的时刻。</param>
            public DivePath(Vector2 anchor, float start, float across, float side)
            {
                m_anchor = anchor;
                m_start = start;
                m_across = across;
                m_side = side;
            }

            public float Begin => m_start + MergeToolButterflyPlan.DIVE_BEGIN;

            public Vector2 At(float s)
            {
                float f = Step(Begin, m_start + MergeToolButterflyPlan.DIVE_END, s), sway = (s - m_start) * 5, bend = Mathf.Sin(f * Mathf.PI);
                return m_anchor + new Vector2(m_across * ((1 + 0.25f * Mathf.Sin(sway)) * (1 - f) + bend * 0.8f),
                    m_side * ((0.84f + 0.36f * Mathf.Cos(sway)) * (1 - f) + 1.18f * bend)) * CELL;
            }
        }

        // 蝶加磁铁：被吸的一件先往后一缩，再沿弧线飞向目标。
        private readonly struct PullPath : ITrailPath
        {
            private readonly Vector2 m_from, m_to;
            private readonly float m_begin, m_end;

            public PullPath(Vector2 from, Vector2 to, float begin, float end)
            {
                m_from = from;
                m_to = to;
                m_begin = begin;
                m_end = end;
            }

            public Vector2 At(float s)
            {
                float z = Step(m_begin, m_end, s), f = Mathf.Pow(Step(0.23f, 1, z), 2.15f);
                return Vector2.LerpUnclamped(m_from, m_to, f - 0.037f * Mathf.Sin(Mathf.PI * Step(0, 0.32f, z))) +
                    Vector2.down * (0.68f * CELL * Mathf.Sin(f * Mathf.PI));
            }
        }

        // 星光从补上的棋子飞回订单卡。
        private readonly struct ReceiptPath : ITrailPath
        {
            private readonly Vector2 m_from, m_to;
            private readonly float m_begin, m_end;

            public ReceiptPath(Vector2 from, Vector2 to, float begin, float end)
            {
                m_from = from;
                m_to = to;
                m_begin = begin;
                m_end = end;
            }

            public Vector2 At(float s)
            {
                float h = Step(m_begin, m_end, s);
                return Vector2.Lerp(m_from, m_to, h * h) + Vector2.right * (0.5f * CELL * Mathf.Sin(Mathf.PI * h));
            }
        }

        // 一头粗一头细的光带，沿途撒星。
        private void DrawWingTrail<TPath>(MergeToolPaint paint, TPath path, float t, float start, Color32 color, float width)
            where TPath : struct, ITrailPath
        {
            if (t <= start)
                return;
            const float step = 0.012f;
            int count = Mathf.Min(TRAIL_STEPS, Mathf.FloorToInt((t - start) / step));
            for (int i = 0; i <= count; i++)
                m_trailPoints[i] = path.At(t - i * step);
            Stroke(0.43f, color, 0.2f);
            Stroke(0.198f, color, 0.79f);
            Stroke(0.07f, s_trailCore, 0.96f);
            for (int i = 1; i <= count; i += 3)
            {
                float rest = 1 - i / (float)TRAIL_STEPS, turn = i * 1.61f + t * 4, reach = (0.1f + (1 - rest) * 0.29f) * CELL;
                float x = m_trailPoints[i].x + Mathf.Cos(turn) * reach, y = m_trailPoints[i].y + Mathf.Sin(turn) * reach;
                paint.Glow(x, y, 0.128f * CELL, color, rest);
                paint.Star(x, y, (0.037f + 0.07f * Mathf.Abs(Mathf.Cos(i * 3 + t * 7))) * rest * CELL, i % 2 == 1 ? s_trailStar : s_gold, rest, t * 3);
            }

            void Stroke(float thickness, Color32 tint, float alpha)
            {
                paint.Lift();
                for (int i = 0; i <= count; i++)
                {
                    float rest = 1 - i / (float)TRAIL_STEPS;
                    paint.LineTo(m_trailPoints[i].x, m_trailPoints[i].y, thickness * width * rest * CELL, tint, alpha * rest);
                }
            }
        }

        // 磁铁把四件同款连合两级：吸合前先标出来，磁铁停在第一件旁边牵着电弧，合完消失，蝴蝶俯冲。
        private void DrawPulls(float t)
        {
            var plan = m_butterfly;
            float u = t - plan.PullStart;
            if (u < -MergeToolButterflyPlan.GATHER_LEAD || t >= plan.Fills[0].When)
                return;
            m_held.Clear();
            // Pulls 是接口，foreach 每次会分配一个枚举器，下面都按下标取。
            for (int i = 0; i < plan.Pulls.Count; i++)
            {
                var pull = plan.Pulls[i];
                // 后几轮的两格是前面的结果，先出现的才是原来的棋子。
                m_held.TryAdd(pull.Pair.Source, pull.Pair.Piece);
                m_held.TryAdd(pull.Pair.Target, pull.Pair.Piece);
            }
            var anchor = Center(plan.Fills[0].Cell);
            if (u < 0)
            {
                foreach (var pair in m_held)
                {
                    var center = Center(pair.Key);
                    DrawMark(center, s_pink, 0.9f, t);
                    m_pieces.Draw(pair.Key, pair.Value, center.x, center.y, 1);
                }
                return;
            }
            for (int i = 0; i < plan.Pulls.Count; i++)
            {
                var pull = plan.Pulls[i];
                if (t < pull.Begin)
                    continue;
                m_held.Remove(pull.Pair.Source);
                if (t >= pull.End)
                    m_held[pull.Pair.Target] = pull.Pair.Result;
                else
                    DrawPulled(pull, t);
            }
            foreach (var pair in m_held)
            {
                var center = Center(pair.Key);
                if (u < 0.32f && center != anchor)
                    DrawArc(anchor, center, s_pink, Mathf.FloorToInt(t * 28), 0.83f);
                float hit = -1;
                for (int i = 0; i < plan.Pulls.Count; i++)
                {
                    var pull = plan.Pulls[i];
                    if (pull.Pair.Target == pair.Key && pull.End < t)
                        hit = pull.End;
                }
                m_glow.Glow(center.x, center.y, 0.75f * CELL, s_pink, 0.85f);
                m_pieces.Draw(pair.Key, pair.Value, center.x, center.y, 1 + (hit > 0 ? 0.26f * Mathf.Sin(Step(hit, hit + 0.27f, t) * Mathf.PI) : 0));
            }

            float side = anchor.y > 1.6f * CELL ? -1 : 1;
            if (u < 1.66f)
            {
                float x = anchor.x + 0.32f * Mathf.Sin(u * 5) * CELL, y = anchor.y + side * 0.94f * CELL;
                m_glow.Glow(x, y, 1.05f * CELL, s_pink, 1);
                m_movers.Draw(-1, CarriedTool, x, y, (1 + 0.12f * Mathf.Sin(t * 16)) * (1 - Step(1.34f, 1.66f, u)) * TOOL_ART, 0.2f * Mathf.Sin(t * 11));
            }
            var path = new DivePath(anchor, plan.PullStart, anchor.x < m_columns * CELL / 2 ? 1 : -1, side);
            float z = Step(MergeToolButterflyPlan.DIVE_BEGIN, MergeToolButterflyPlan.DIVE_END, u);
            DrawWingTrail(m_glow, path, t, path.Begin, s_pink, 1);
            var at = path.At(t);
            m_wings.Draw(at.x, at.y, 1.24f - 0.66f * z * z * z * z, 0.32f * Mathf.Sin(t * 5), t);
        }

        // 先往后一缩，再沿弧线飞向目标，电弧牵着。
        private void DrawPulled(MergeToolButterflyPlan.Pull pull, float t)
        {
            Vector2 a = Center(pull.Pair.Source), b = Center(pull.Pair.Target);
            var path = new PullPath(a, b, pull.Begin, pull.End);
            float k = Step(pull.Begin, pull.End, t);
            var at = path.At(t);
            DrawArc(at, b, s_pink, Mathf.FloorToInt(t * 27) + pull.Pair.Source, 1 - Mathf.Pow(Step(0.23f, 1, k), 2.15f));
            m_glow.Glow(at.x, at.y, 0.7f * CELL, s_pink, 0.8f);
            DrawWingTrail(m_glow, path, t, pull.Begin, s_gold, 0.75f);
            // 飞着的盖在停着的上面。
            m_pieces.Draw(m_columns * m_rows + pull.Pair.Source, pull.Pair.Piece, at.x, at.y, 1.04f + 0.14f * Mathf.Sin(k * 3), 0.21f * Mathf.Sin(k * 6));
        }

        // 补件的命中和收风另有一圈光柱和飘散的花瓣；age 是撞击后多久，turned 是光柱转到哪里。
        private void DrawStrongImpact(MergeToolButterflyPlan.Impact impact, Vector2 center, float age, float turned)
        {
            if (age > IMPACT_SECONDS)
                return;
            float rest = 1 - age / IMPACT_SECONDS;
            var color = ImpactColor(impact);
            m_top.Rays(center.x, center.y, 2.1f * Out(age / IMPACT_SECONDS) * CELL, 13, turned, color, 0.41f * rest);
            float u = age / 0.83f, left = 1 - u;
            for (int i = 0; i < 16 && left > 0; i++)
            {
                float turn = i * 2.39996f + 0.8f * u, reach = impact.Power * (0.22f + Out(u) * (0.89f + i * 23 % 13 / 14f)) * CELL;
                m_top.Petal(center.x + Mathf.Cos(turn) * reach, center.y + Mathf.Sin(turn) * reach + u * u * 0.94f * CELL,
                    0.19f * impact.Power * left * (0.8f + i % 5 * 0.11f) * CELL, turn + u * 5, i % 4 == 0 ? color : s_petals[i % 4], left);
            }
        }

        // 补上的棋子弹起、飘字，星光飞回订单卡。
        private void DrawFill(int index, float t)
        {
            var fill = m_butterfly.Fills[index];
            float age = ButterflyAge(fill.When, t);
            var label = m_fillLabels[index];
            FloatLabel(label, fill.Captioned ? age : -1, new Vector2(fill.CaptionX, fill.CaptionY), m_butterflySettings.LabelSize);
            if (age < 0)
                return;
            if (ButterflyReached(fill.ReceiptEnd, t))
                m_receipted?.Invoke(index);

            var center = FillPoint(fill.Cell);
            if (!m_butterfly.Replaced(index, t))
            {
                float k = Step(0.036f, 0.36f, age);
                m_halo.Glow(center.x, center.y, 1.1f * CELL, s_gold, 0.92f * (1 - Step(0.1f, 0.76f, age)));
                m_halo.Ring(center.x, center.y, 0.516f * CELL, 0.044f * CELL, s_gold, 0.95f, age * 4, 5.51f);
                m_finish.Draw(index, fill.Piece, center.x, center.y, FillSize(fill.Cell) * (1 + Mathf.Sin(k * Mathf.PI) * m_butterflySettings.Bounce),
                    0.14f * Mathf.Sin(k * TAU), 0.63f + 0.37f * Step(0.02f, 0.12f, age));
            }

            var order = m_orderPoints[index] * CELL;
            // 飞行和拖尾都按动画速度算。
            float now = ButterflyAge(t), begin = ButterflyAge(fill.ReceiptBegin), end = ButterflyAge(fill.ReceiptEnd);
            if (now > begin && now < end)
            {
                var path = new ReceiptPath(center, order, begin, end);
                var at = path.At(now);
                DrawWingTrail(m_stars, path, now, begin, s_gold, 0.59f);
                m_stars.Glow(at.x, at.y, 0.54f * CELL, s_gold, 1);
                m_stars.Star(at.x, at.y, 0.29f * CELL, s_white, 1, now * 3);
            }
            float ring = (now - end) / ARRIVED_SECONDS;
            if (ring is <= 0 or >= 1)
                return;
            m_stars.Ring(order.x, order.y, 0.82f * Out(ring) * CELL, 0.062f * CELL, s_gold, 1 - ring);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * TAU / 8 + ring, reach = (0.3f + 0.62f * Out(ring)) * CELL;
                m_stars.Star(order.x + Mathf.Cos(angle) * reach, order.y + Mathf.Sin(angle) * reach, 0.17f * (1 - ring) * CELL, s_arrivedStar, 1);
            }
        }
    }
}
