using UnityEngine;
using static GameLogic.MergeToolWindPlan;

namespace GameLogic
{
    // 磁力龙卷：吸合一轮之后的卷入、散开和飞回。画法照策划版 magnet-motion.js 的 tornado，时间都是排期时刻。
    public partial class MergeToolShow
    {
        private const int SOUND_STORM_SPIN = 1100316;
        private const int SOUND_STORM_BLAST = 1100317;
        private const int SOUND_STORM_TICK = 1100318;
        private const int TEXT_STORM_LABEL = 51000818;

        // 落地后的光多久散完。
        private const float RETURNED_SECONDS = 0.78f;

        private static readonly Color32 s_stormGlow = new(72, 234, 255, 255);
        private static readonly Color32 s_stormRay = new(140, 250, 255, 255);
        private static readonly Color32 s_stormRing = new(255, 245, 170, 255);
        private static readonly Color32 s_stormDeep = new(10, 115, 234, 255);
        private static readonly Color32 s_stormCyan = new(99, 255, 255, 255);
        private static readonly Color32 s_stormLight = new(252, 255, 255, 255);
        private static readonly Color32 s_stormWarm = new(255, 242, 144, 255);
        private static readonly Color32 s_stormEdge = new(184, 255, 255, 255);
        private static readonly Color32 s_stormStar = new(255, 222, 65, 255);
        private static readonly Color32 s_stormTail = new(105, 233, 255, 255);
        private static readonly Color32 s_blastFlash = new(255, 254, 227, 255);
        private static readonly Color32 s_blastRay = new(255, 244, 134, 255);

        // 棋盘中心格，龙卷总在这里；与规则里龙卷的中心（MergeTools.PlanMagnet）取法相同。
        private Vector2 Middle => Center(m_columns * m_rows / 2);

        // 两件道具里的造型机。
        private int StormStyler => m_dragged == m_magnetTool ? m_dropped : m_dragged;

        private void AddStormSteps()
        {
            var plan = m_magnet;
            foreach (var piece in plan.Storm.Taken)
                m_steps.Add(new Step(plan.StormBegin, piece.Cell, 0));
            for (int i = 0; i < plan.Storm.Arrivals.Count; i++)
                m_steps.Add(new Step(plan.LandAt(i), plan.Storm.Arrivals[i].Cell, plan.Storm.Arrivals[i].Piece));
        }

        private void DrawStorm(float t)
        {
            var plan = m_magnet;
            if (MagnetReached(plan.StormBegin, t))
            {
                // 吸合留下的光和连击数到这里为止。
                m_sparks.Clear();
                m_textToolCombo.gameObject.SetActive(false);
                m_combo = 0;
                m_stormBegan?.Invoke();
            }
            if (MagnetReached(plan.StormBlast, t))
            {
                m_sparks.Burst(Middle.x, Middle.y, s_gold, true, 0, plan.StormSpeed);
                m_stormBlasted?.Invoke();
            }

            float age = t - plan.StormBegin;
            DrawShade(0.46f * Step(0, 0.24f, age) * (1 - Step(1.2f, 1.66f, age)));
            float scale = Out(Step(0, 0.31f, Step(0, MergeToolMagnetPlan.STORM_SECONDS, age))) * (1 - Step(1.18f, 1.36f, age));
            if (scale > 0)
                DrawFunnel(t * 13, Step(0, MergeToolMagnetPlan.STORM_SECONDS, age), scale);
            for (int i = 0; i < plan.Storm.Taken.Count; i++)
                DrawTaken(plan.Storm.Taken[i], i, Smooth(plan.TakeAt(i), plan.TakeAt(i) + MergeToolMagnetPlan.TAKE_SECONDS, t));
            if (scale > 0)
                DrawStormTools(t * 13, scale);
            if (t >= plan.StormBlast)
            {
                DrawBlast(t - plan.StormBlast);
                for (int i = 0; i < plan.Storm.Arrivals.Count; i++)
                    DrawReturned(plan.Storm.Arrivals[i], i, t);
            }
            if (t >= plan.Finish)
            {
                DrawFinishStars(t - plan.Finish);
                DrawLabel(TEXT_STORM_LABEL, plan.Storm.Goods, t - plan.Finish, Middle / CELL + new Vector2(0, -1.33f), 0.54f, s_gold);
            }
        }

        // 上大下小的一摞光圈，边转边左右摆，四周绕着星光。
        private void DrawFunnel(float spin, float u, float scale)
        {
            const int rings = 22, stars = 35;
            var middle = Middle;
            m_glow.Glow(middle.x, middle.y, 4 * scale * CELL, s_stormGlow, 0.6f);
            m_glow.Rays(middle.x, middle.y, 4.5f * scale * CELL, 18, spin * 0.08f, s_stormRay, 0.24f);
            m_glow.Ring(middle.x, middle.y, 4.8f * Out(u) * CELL, 0.083f * CELL, s_stormRing, 1 - u);
            for (int i = 0; i < rings; i++)
            {
                float f = i / (float)rings, radius = (0.26f + f * f * 2.17f) * scale * CELL, turn = spin - f * 5;
                float x = middle.x + Mathf.Sin(spin * 0.53f - f * 4) * 0.25f * CELL, y = middle.y + (1.72f - f * 3.6f) * scale * CELL;
                float tilt = 0.1f * Mathf.Cos(f * 3);
                m_glow.Band(x, y, radius, 0.295f * CELL, 0.29f, tilt, i % 2 == 0 ? s_stormCyan : s_stormDeep, 0.54f);
                m_glow.Band(x, y, radius, 0.105f * CELL, 0.29f, tilt, i % 3 == 0 ? s_stormWarm : s_stormLight, 0.9f, turn, 2.8f);
                m_glow.Band(x, y, radius + 0.17f * CELL, 0.064f * CELL, 0.29f, tilt, s_stormEdge, 0.8f, turn + 3.2f, 1.3f);
            }
            for (int i = 0; i < stars; i++)
            {
                float f = i / (float)stars, turn = spin + i * 3.744f, reach = (0.71f + f * 2.1f) * scale * CELL;
                m_glow.Star(middle.x + Mathf.Cos(turn) * reach, middle.y + Mathf.Sin(turn) * reach * 0.4f + (0.5f - f) * 3.2f * scale * CELL,
                    (0.04f + 0.065f * f) * CELL, i % 3 == 0 ? s_stormStar : s_white, 0.98f, spin);
            }
        }

        // 没轮到的停在原格；离格后绕着中心卷进去，身后拖一道光。
        private void DrawTaken(MergeToolPiece piece, int key, float k)
        {
            if (k >= 1)
                return;
            Vector2 middle = Middle, way = Center(piece.Cell) - middle;
            float angle = Mathf.Atan2(way.y, way.x) + k * 5.8f, distance = way.magnitude, lift = Mathf.Sin(k * Mathf.PI) * 1.17f * CELL;
            Vector2 Point(float turn, float reach) =>
                new(middle.x + Mathf.Cos(turn) * reach, middle.y + Mathf.Sin(turn) * reach - lift);
            var at = Point(angle, distance * (1 - k));
            if (k > 0)
            {
                var tail = Point(angle - 0.24f, distance * (1.033f - k));
                m_glow.Glow(at.x, at.y, 0.61f * CELL, s_blue, 0.8f);
                m_glow.Line(tail.x, tail.y, at.x, at.y, 0.095f * CELL, s_stormTail, 0.59f);
                m_glow.Line(tail.x, tail.y, at.x, at.y, 0.029f * CELL, s_white, 0.82f);
            }
            m_pieces.Draw(key, piece.Piece, at.x, at.y, 1 - k * 0.69f, k * 5.6f, 1 - Step(0.85f, 1, k));
        }

        // 磁铁和造型机隔着中心绕转，中间牵着电弧。
        private void DrawStormTools(float spin, float scale)
        {
            float turn = spin * 0.54f;
            var offset = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn) * 0.6f) * (1.22f * scale * CELL);
            Vector2 magnet = Middle + offset, styler = Middle - offset;
            DrawArc(magnet, styler, s_gold, spin * 2, 1);
            m_movers.Draw(-1, m_magnetTool, magnet.x, magnet.y, scale * 1.28f * TOOL_ART, -0.37f);
            m_movers.Draw(-2, StormStyler, styler.x, styler.y, scale * 1.28f * TOOL_ART, 0.27f);
        }

        private void DrawBlast(float age)
        {
            var middle = Middle;
            float ring = Step(0, 0.45f, age);
            m_top.Glow(middle.x, middle.y, 4.7f * CELL, s_blastFlash, 1 - Step(0, 0.39f, age));
            m_top.Ring(middle.x, middle.y, 5.5f * Out(ring) * CELL, 0.14f * CELL, s_white, 1 - ring);
            m_top.Rays(middle.x, middle.y, 4.5f * CELL, 19, age, s_blastRay, 0.8f * (1 - Step(0, 0.51f, age)));
        }

        // 产物和没用上的原件从中心抛回格子，落地迸发，光再留一会儿。飞行时盖过散开的光，落地后回到棋盘上那一层。
        private void DrawReturned(MergeToolPiece piece, int key, float t)
        {
            float land = m_magnet.LandAt(key), k = Step(land - MergeToolMagnetPlan.RETURN_SECONDS, land, t);
            if (k <= 0 || t - land >= RETURNED_SECONDS)
                return;
            var to = Center(piece.Cell);
            if (k >= 1)
            {
                if (MagnetReached(land, t))
                    m_sparks.Burst(to.x, to.y, s_gold, false, key, m_magnet.StormSpeed);
                m_glow.Glow(to.x, to.y, 0.95f * CELL, s_gold, 1 - Step(land + 0.16f, land + RETURNED_SECONDS, t));
                m_pieces.Draw(key, piece.Piece, to.x, to.y, 1);
                return;
            }
            float bend = Mathf.Sin(k * Mathf.PI);
            var at = Vector2.Lerp(Middle, to, k) + new Vector2(0.76f * Mathf.Cos(key * 2.4f), -1.45f) * (bend * CELL);
            m_top.Glow(at.x, at.y, 0.95f * CELL, s_gold, 1);
            m_finish.Draw(key, piece.Piece, at.x, at.y, 0.48f + 0.52f * k + bend * 0.5f, (1 - k) * 1.3f);
        }
    }
}
