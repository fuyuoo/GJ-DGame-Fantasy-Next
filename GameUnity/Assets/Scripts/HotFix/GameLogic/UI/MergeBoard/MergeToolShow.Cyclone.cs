using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using static GameLogic.MergeToolWindPlan;

namespace GameLogic
{
    // 蝶加造型机的旋风：范围框、卷入、收风、飞回和产物。画法照策划版 butterfly-motion.js 的 drawWind，时刻取自 MergeToolButterflyPlan.Wind；
    // 起飞、停在订单前、命中和回订单的星光与其他蝴蝶用法共用，在 MergeToolShow.Butterfly.cs。
    public partial class MergeToolShow
    {
        private const int TEXT_WIND_FILLED = 51000883;
        // 选中的 3×3 区域，四周各留一点（格）。
        private const float CYCLONE_FRAME = 2.94f;
        // 临时奖励仓滑出屏幕时，产物最多飞出棋盘左边这么远（格）。
        private const float DEPOT_REACH = 2f;

        private static readonly Color32 s_frameFill = new(53, 252, 255, 57);
        private static readonly Color32 s_frameLine = new(188, 255, 255, 255);
        private static readonly Color32 s_frameDash = new(0, 180, 253, 255);
        private static readonly Color32 s_cycloneRay = new(166, 251, 255, 255);
        private static readonly Color32 s_cycloneDeep = new(18, 123, 250, 255);
        private static readonly Color32 s_cycloneCyan = new(95, 252, 255, 255);
        private static readonly Color32 s_cycloneLight = new(234, 255, 255, 255);
        private static readonly Color32 s_cycloneWarm = new(255, 240, 134, 255);

        // 旋风出现之后按动画速度走的时间，与策划版的 toolAge 相同；其他用法就是 t。
        private float ButterflyAge(float t)
        {
            var wind = m_butterfly.Wind;
            return wind == null || t <= wind.Begin ? t : wind.Begin + (t - wind.Begin) * m_butterfly.Speed;
        }

        // 从 since 起过了多久，按动画速度算。
        private float ButterflyAge(float since, float t) => ButterflyAge(t) - ButterflyAge(since);

        // 补上的棋子落在哪里：格子中央，进临时奖励仓时是仓的入口。
        private Vector2 FillPoint(int cell)
        {
            if (cell >= 0)
                return Center(cell);
            // 预热时没有订单栏。
            if (m_orders == null)
                return new Vector2(0, -CELL);
            Vector2 at = m_rectToolStage.InverseTransformPoint(m_orders.Depot.position);
            return new Vector2(Mathf.Max(at.x, -DEPOT_REACH * CELL), -at.y);
        }

        // 补上的棋子停下时多大，进临时奖励仓时与入口的图标一样大。
        private float FillSize(int cell)
        {
            if (cell >= 0 || m_orders == null)
                return 1;
            var depot = (RectTransform)m_orders.Depot;
            return depot.rect.width * depot.lossyScale.x / (m_rectToolStage.lossyScale.x * CELL);
        }

        // 卷入的格子在旋风出现时才清空；飞回的和产物一样，结束时才放回格子。
        private void AddCycloneSteps(MergeToolButterflyPlan plan)
        {
            foreach (var item in plan.Wind.Items)
                m_steps.Add(new Step(plan.Wind.Begin, item.Cell, 0));
            foreach (var item in plan.Wind.Items)
            {
                if (!item.Spent)
                    m_steps.Add(new Step(plan.Seconds, item.Cell, item.Piece));
            }
        }

        private void DrawCyclone(float t)
        {
            var wind = m_butterfly.Wind;
            var center = Center(wind.Center);
            float age = ButterflyAge(t);
            DrawCycloneFrame(center, Step(wind.FrameBegin, wind.FrameShown, t) * (1 - Step(wind.FrameFade, wind.FrameEnd, t)), age);
            if (t < wind.Begin)
                return;

            float spin = (age - wind.Begin) * 14, scale = Out(Step(wind.Begin, wind.Grown, t)) * (1 - Step(wind.FoldBegin, wind.FoldEnd, t));
            if (scale > 0)
                DrawCycloneFunnel(center, spin, scale, age);
            foreach (var item in wind.Items)
                DrawCycloneItem(item, center, t);
            if (scale > 0)
            {
                // 蝴蝶和造型机隔着风心绕转。
                var around = new Vector2(Mathf.Cos(spin * 0.49f), Mathf.Sin(spin * 0.49f) * 0.54f) * (scale * CELL);
                Vector2 butterfly = center + around * 1.12f, styler = center - around * 1.04f;
                m_wings.Draw(butterfly.x, butterfly.y - 0.52f * CELL, scale * 1.18f, 0.4f * Mathf.Sin(spin), age);
                m_movers.Draw(-1, CarriedTool, styler.x, styler.y, scale * 1.12f * TOOL_ART, 0.26f);
            }
            for (int i = 0; i < wind.Products.Count; i++)
                DrawCycloneProduct(i, center, t);
        }

        // 选中的区域：淡底、亮边和滚动的虚线。
        private void DrawCycloneFrame(Vector2 center, float alpha, float age)
        {
            if (alpha <= 0)
                return;
            const float size = CYCLONE_FRAME * CELL, line = 0.047f * CELL;
            float x = center.x - size / 2, y = center.y - size / 2;
            m_glow.Panel(x, y, size, size, 0.14f * CELL, s_frameFill, alpha);
            m_glow.Frame(x, y, size, size, 0.14f * CELL, line, s_frameLine, alpha);
            var dash = s_frameDash;
            dash.a = (byte)(255 * alpha);
            m_glow.Dashes(x, y, size, size, 0.16f * CELL, 0.11f * CELL, age * 2 * CELL, line, dash);
        }

        // 上大下小的一摞光圈，边转边左右摆。
        private void DrawCycloneFunnel(Vector2 center, float spin, float scale, float age)
        {
            const int rings = 18;
            const float squash = 0.32f, alpha = 0.87f;
            m_glow.Glow(center.x, center.y, 3 * scale * CELL, s_blue, 0.84f);
            m_glow.Rays(center.x, center.y, 3.4f * scale * CELL, 14, age, s_cycloneRay, 0.31f);
            for (int i = 0; i < rings; i++)
            {
                float f = i / (float)rings, radius = (0.23f + 1.59f * f * f) * scale * CELL, turn = spin - 6 * f, tilt = 0.11f * Mathf.Cos(3 * f);
                float x = center.x + 0.14f * Mathf.Sin(spin * 0.5f - f * 4) * CELL, y = center.y + (1.36f - 2.8f * f) * scale * CELL;
                m_glow.Band(x, y, radius, 0.32f * CELL, squash, tilt, i % 2 == 1 ? s_cycloneDeep : s_cycloneCyan, 0.56f * alpha);
                m_glow.Band(x, y, radius, 0.113f * CELL, squash, tilt, i % 3 != 0 ? s_cycloneLight : s_cycloneWarm, 0.99f * alpha, turn, 3.1f);
                m_glow.Band(x, y, radius + 0.16f * CELL, 0.052f * CELL, squash, tilt, s_white, 0.84f * alpha, turn + 3.5f, 1.5f);
            }
        }

        // 没轮到的停在原格，离格后绕着风心卷进去；没被扣的收风时从风心转着飞回，停在原格直到结束。
        private void DrawCycloneItem(MergeToolButterflyPlan.Whirlwind.Item item, Vector2 center, float t)
        {
            var wind = m_butterfly.Wind;
            var home = Center(item.Cell);
            float k = Smooth(item.TakeBegin, item.TakeEnd, t);
            if (k < 1)
            {
                var way = home - center;
                float turn = Mathf.Atan2(way.y, way.x) + k * 6.3f, reach = way.magnitude * (1 - k);
                float x = center.x + Mathf.Cos(turn) * reach, y = center.y + Mathf.Sin(turn) * reach - Mathf.Sin(k * Mathf.PI) * 1.2f * CELL;
                m_glow.Glow(x, y, 0.57f * CELL, s_blue, 0.74f);
                m_pieces.Draw(item.Cell, item.Piece, x, y, 1 - 0.62f * k, k * 6, 1 - Step(0.81f, 1, k));
            }
            else if (!item.Spent && t > wind.BackBegin)
            {
                float h = Out(Step(wind.BackBegin, wind.BackEnd, t));
                var at = Vector2.Lerp(center, home, h);
                m_pieces.Draw(item.Cell, item.Piece, at.x, at.y, h, (1 - h) * 3);
            }
        }

        // 产物从风心抛出，落地就是命中，之后由 DrawFill 接着画。
        private void DrawCycloneProduct(int index, Vector2 center, float t)
        {
            var product = m_butterfly.Wind.Products[index];
            var fill = m_butterfly.Fills[index];
            // 仓里还没有棋子时入口是收起的，起飞时让它先出现。
            if (fill.Cell < 0 && ButterflyReached(product.Send, t))
                m_orders?.ShowDepotIncoming();
            if (t <= product.Send || t >= product.Land)
                return;
            float k = Step(product.Send, product.Land, t), bend = Mathf.Sin(Mathf.PI * k);
            var at = Vector2.Lerp(center, FillPoint(fill.Cell), k) + Vector2.down * (1.46f * CELL * bend);
            // 收风的迸发盖在它上面。
            m_glow.Glow(at.x, at.y, 0.91f * CELL, s_gold, 0.9f);
            m_movers.Draw(index, fill.Piece, at.x, at.y, (0.5f + 0.5f * k + 0.5f * bend) * Mathf.Lerp(1, FillSize(fill.Cell), k), (1 - k) * 1.59f);
        }

        // 预热用：3×3 全部卷入，补三件，其中一件进临时奖励仓。
        private MergeToolButterflyPlan WarmCyclone(int styler, int butterfly)
        {
            int center = m_columns * (m_rows / 2) + m_columns / 2;
            var events = new List<MergeEvent>
            {
                new(MergeEventKind.ToolUsed, 0, 1, styler, (int)MergeToolEffect.ButterflyWind),
                new(MergeEventKind.SecondToolUsed, 1, 1, butterfly, 0)
            };
            for (int row = -1; row <= 1; row++)
            {
                for (int column = -1; column <= 1; column++)
                {
                    int cell = center + row * m_columns + column;
                    events.Add(new MergeEvent(MergeEventKind.PieceSwept, cell, cell, styler, row < 0 ? 1 : 0));
                }
            }
            foreach (int cell in new[] { center - m_columns - 1, center - m_columns + 1, -1 })
                events.Add(new MergeEvent(MergeEventKind.ButterflyFilled, center, cell, styler, 0));
            return MergeToolButterflyPlan.Of(m_columns, m_rows, events, _ => styler, _ => styler, TbMergeToolConfig.ShowSpeed);
        }
    }
}
