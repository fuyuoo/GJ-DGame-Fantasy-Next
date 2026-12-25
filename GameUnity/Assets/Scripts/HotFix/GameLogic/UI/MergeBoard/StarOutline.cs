using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace GameLogic
{
    /// <summary>策划版用 SVG 路径描的轮廓，折成首尾相接的多边形。</summary>
    internal static class StarOutline
    {
        /// <param name="path">绝对坐标、只含 M L Q C Z，命令和数字用空格隔开。</param>
        /// <param name="steps">每段直线或曲线折成几份。</param>
        internal static Vector2[] Flatten(string path, int steps)
        {
            var points = new List<Vector2>();
            var tokens = path.Split(' ');
            var from = Vector2.zero;
            for (int i = 0; i < tokens.Length;)
            {
                string command = tokens[i++];
                Vector2 Next() => new(float.Parse(tokens[i++], CultureInfo.InvariantCulture), float.Parse(tokens[i++], CultureInfo.InvariantCulture));
                if (command == "Z") break;
                if (command == "M") { points.Add(from = Next()); continue; }
                // 直线和二次曲线都升成三次曲线来折。
                Vector2 a = Next(), b = a, to = a;
                if (command == "Q")
                {
                    to = Next();
                    b = to + (a - to) * 2 / 3;
                    a = from + (a - from) * 2 / 3;
                }
                else if (command == "C") { b = Next(); to = Next(); }
                else { a = Vector2.Lerp(from, to, 1f / 3); b = Vector2.Lerp(from, to, 2f / 3); }
                for (int step = 1; step <= steps; step++)
                {
                    float t = step / (float)steps, u = 1 - t;
                    points.Add(u * u * u * from + 3 * u * u * t * a + 3 * u * t * t * b + t * t * t * to);
                }
                from = to;
            }
            if (points[0] == points[points.Count - 1]) points.RemoveAt(points.Count - 1);
            return points.ToArray();
        }

        /// <summary>整圈移到 <paramref name="center"/>，再外扩 <paramref name="grow"/> 像素，负数是内缩。轮廓按画面上的顺时针给出。</summary>
        internal static Vector2[] Around(Vector2[] outline, Vector2 center, float grow)
        {
            int count = outline.Length;
            var moved = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                var along = (outline[(i + 1) % count] - outline[(i + count - 1) % count]).normalized;
                moved[i] = outline[i] + new Vector2(center.x + along.y * grow, center.y - along.x * grow);
            }
            return moved;
        }

        /// <summary>第 <paramref name="y"/> 行各像素被多边形盖住的比例，写进 <paramref name="cover"/>；<paramref name="hits"/> 是反复使用的缓冲。</summary>
        internal static void Cover(Vector2[] outline, int y, float[] cover, List<float> hits)
        {
            System.Array.Clear(cover, 0, cover.Length);
            // 每行四条子扫描线，边缘不起锯齿。
            for (int sub = 0; sub < 4; sub++)
            {
                float line = y + (sub + .5f) / 4;
                hits.Clear();
                var a = outline[outline.Length - 1];
                foreach (var b in outline)
                {
                    if ((a.y > line) != (b.y > line)) hits.Add(a.x + (b.x - a.x) * (line - a.y) / (b.y - a.y));
                    a = b;
                }
                hits.Sort();
                for (int i = 1; i < hits.Count; i += 2)
                    // 贴着图边的直线折点会有极小误差，不出图。
                    for (int x = Mathf.Max(0, Mathf.FloorToInt(hits[i - 1])); x < hits[i] && x < cover.Length; x++)
                        cover[x] += .25f * (Mathf.Min(x + 1, hits[i]) - Mathf.Max(x, hits[i - 1]));
            }
        }
    }
}
