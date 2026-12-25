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
    }
}
