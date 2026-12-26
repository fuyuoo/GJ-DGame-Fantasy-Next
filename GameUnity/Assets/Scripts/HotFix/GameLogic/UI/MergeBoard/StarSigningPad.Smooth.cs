using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;
using Stroke = DGame.SharedGameplay.ScheduleInk.Stroke;

namespace GameLogic
{
    // 边缘平滑的笔画：连续的带子加圆头圆角，边缘渐隐到透明。只由 Smooth 打开，关着时仍是原来的画法。示范线、钢笔和虚线框一直用这里的带子。
    public sealed partial class StarSigningPad
    {
        /// <summary>笔画边缘平滑，照策划版画布的抗锯齿。</summary>
        internal bool Smooth;

        // 边缘从实到透明的半宽（设计像素）。
        const float FEATHER = .6f;
        // 转角小于它时相邻两段共用顶点，尖出来不到半像素；更急的转角补圆角。
        const float SOFT_TURN = 30;

        /// <summary>
        /// 画一层里的一笔。界面网格最多 65000 个顶点：点多时圆角改成每 45° 一段，
        /// 写满 <see cref="ScheduleInk.MaxPoints"/> 个急转弯、三层笔迹也放得下。
        /// </summary>
        void SmoothStroke(VertexHelper mesh, Stroke stroke, int count, float radius, Color32 color, int total)
        {
            var area = Areas[stroke.Side];
            float step = total > 700 ? 45 : 22.5f;
            var from = StarSigningPrint.Map(area, stroke.Points[0]);
            if (count == 1)
            {
                Arc(mesh, from, radius, color, 0, 360, step);
                return;
            }
            var to = StarSigningPrint.Map(area, stroke.Points[1]);
            var along = (to - from).normalized;
            float angle = Angle(along);
            Arc(mesh, from, radius, color, angle + 90, 180, step);
            int rail = Rail(mesh, from, Vector2.Perpendicular(along), radius, color);
            for (int i = 1; i < count; i++)
            {
                if (i + 1 == count)
                {
                    Rail(mesh, to, Vector2.Perpendicular(along), radius, color, rail);
                    Arc(mesh, to, radius, color, angle - 90, 180, step);
                    return;
                }
                from = to;
                to = StarSigningPrint.Map(area, stroke.Points[i + 1]);
                var next = (to - from).normalized;
                float turned = Angle(next), turn = Mathf.DeltaAngle(angle, turned);
                if (Mathf.Abs(turn) <= SOFT_TURN)
                    rail = Rail(mesh, from, Vector2.Perpendicular(along + next).normalized / Mathf.Cos(turn * .5f * Mathf.Deg2Rad), radius, color, rail);
                else
                {
                    Rail(mesh, from, Vector2.Perpendicular(along), radius, color, rail);
                    rail = Rail(mesh, from, Vector2.Perpendicular(next), radius, color);
                    Corner(mesh, from, radius, color, turn > 0 ? angle - 90 : angle + 90, turn, step);
                }
                along = next;
                angle = turned;
            }
        }

        static float Angle(Vector2 v) => Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;

        // 带子的一道横截面：外沿透明、内沿实色，两侧各一对。返回它的首个顶点；给了上一道的 previous 时两道连起来。
        static int Rail(VertexHelper mesh, Vector2 p, Vector2 normal, float radius, Color32 color, int previous = -1)
        {
            var clear = color;
            clear.a = 0;
            Vector2 core = normal * (radius - FEATHER), rim = normal * (radius + FEATHER);
            int n = mesh.currentVertCount;
            mesh.AddVert(Local(p - rim), clear, Vector2.zero);
            mesh.AddVert(Local(p - core), color, Vector2.zero);
            mesh.AddVert(Local(p + core), color, Vector2.zero);
            mesh.AddVert(Local(p + rim), clear, Vector2.zero);
            for (int k = 0; previous >= 0 && k < 3; k++)
            {
                mesh.AddTriangle(previous + k, previous + k + 1, n + k);
                mesh.AddTriangle(previous + k + 1, n + k, n + k + 1);
            }
            return n;
        }

        // 在刚画的两道横截面之间，沿转弯外侧补圆角。两端用横截面上已有的顶点，扇形的尖取内侧的顶点。
        static void Corner(VertexHelper mesh, Vector2 p, float radius, Color32 color, float start, float turn, float step)
        {
            var clear = color;
            clear.a = 0;
            int end = mesh.currentVertCount - 4, begin = end - 4, steps = Mathf.CeilToInt(Mathf.Abs(turn) / step);
            int rim = turn > 0 ? 0 : 3, core = turn > 0 ? 1 : 2, hub = begin + 3 - core;
            int lastRim = begin + rim, lastCore = begin + core;
            for (int i = 1; i <= steps; i++)
            {
                int nextRim = end + rim, nextCore = end + core;
                if (i < steps)
                {
                    float a = (start + turn * i / steps) * Mathf.Deg2Rad;
                    var ray = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    nextCore = mesh.currentVertCount;
                    nextRim = nextCore + 1;
                    mesh.AddVert(Local(p + ray * (radius - FEATHER)), color, Vector2.zero);
                    mesh.AddVert(Local(p + ray * (radius + FEATHER)), clear, Vector2.zero);
                }
                mesh.AddTriangle(hub, lastCore, nextCore);
                mesh.AddTriangle(lastCore, lastRim, nextCore);
                mesh.AddTriangle(lastRim, nextCore, nextRim);
                lastRim = nextRim;
                lastCore = nextCore;
            }
        }

        // 以 p 为圆心的扇形，角度按设计坐标，从 start 转过 sweep。
        static void Arc(VertexHelper mesh, Vector2 p, float radius, Color32 color, float start, float sweep, float step)
        {
            var clear = color;
            clear.a = 0;
            int center = mesh.currentVertCount, steps = Mathf.CeilToInt(Mathf.Abs(sweep) / step - .001f);
            mesh.AddVert(Local(p), color, Vector2.zero);
            for (int i = 0; i <= steps; i++)
            {
                float a = (start + sweep * i / steps) * Mathf.Deg2Rad;
                var ray = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                mesh.AddVert(Local(p + ray * (radius - FEATHER)), color, Vector2.zero);
                mesh.AddVert(Local(p + ray * (radius + FEATHER)), clear, Vector2.zero);
                if (i == 0) continue;
                int n = center + 2 * i;
                mesh.AddTriangle(center, n - 1, n + 1);
                mesh.AddTriangle(n - 1, n, n + 1);
                mesh.AddTriangle(n, n + 1, n + 2);
            }
        }
    }
}
