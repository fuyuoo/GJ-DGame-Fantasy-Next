using System.Collections.Generic;
using DGame.SharedGameplay;
using UnityEngine;
using Point = DGame.SharedGameplay.ScheduleInk.Point;
using Stroke = DGame.SharedGameplay.ScheduleInk.Stroke;

namespace GameLogic
{
    /// <summary>签售 V1 的两个前袋采用不同机位。特写和收藏各自从同一条局部轨迹投影。</summary>
    internal static class StarSigningPrint
    {
        internal static readonly Rect[] Pockets = { new(104, 1352, 390, 307), new(578, 1352, 392, 307) };
        static readonly Rect[] Photo = { new(431, 1049, 178, 116), new(651, 1049, 177, 116) };
        internal static readonly List<Stroke> Flower = BuildFlower();

        internal static Vector2 Map(Rect r, Point p) => new(r.x + r.width * p.X / ScheduleInk.Width,
            r.y + r.height * p.Y / ScheduleInk.Height);

        // 签售演示 show.js 的花签和爱心三次贝塞尔控制点。仅预设使用，不替代手写。
        static List<Stroke> BuildFlower()
        {
            var strokes = new List<Stroke>();
            void Curve(int side, int x, int y, params int[] controls)
            {
                var stroke = new Stroke(side);
                strokes.Add(stroke);
                stroke.Points.Add(new Point(x, y));
                for (int i = 0; i < controls.Length; i += 6)
                {
                    var a = new Vector2(x, y);
                    var b = new Vector2(controls[i], controls[i + 1]);
                    var c = new Vector2(controls[i + 2], controls[i + 3]);
                    var d = new Vector2(x = controls[i + 4], y = controls[i + 5]);
                    for (int k = 1; k <= 20; k++)
                    {
                        float t = k / 20f, u = 1 - t;
                        var p = a * (u*u*u) + b * (3*u*u*t) + c * (3*u*t*t) + d * (t*t*t);
                        stroke.Points.Add(new Point(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y)));
                    }
                }
            }
            Curve(0, 18, 133, 29, 41, 109, 10, 76, 108, 30, 245, 70, 216, 126, 122, 214, -29, 184, 39, 134, 101, 97, 147, 127, 165, 151, 131, 129, 177, 153, 182, 188, 129, 151, 234, 231, 141, 226, 117, 223, 137, 201, 164, 268, 116, 225, 196, 267, 152, 304, 130, 344, 106, 359, 151, 315, 151);
            Curve(0, 46, 224, 145, 199, 231, 166, 373, 173, 245, 177, 244, 212, 330, 201);
            Curve(0, 167, 94, 168, 91, 174, 85, 178, 88);
            Curve(0, 280, 84, 283, 82, 289, 77, 292, 78);
            Curve(1, 38, 175, 135, 178, 295, 42, 207, 45, 111, 48, 200, 208, 214, 214, 225, 173, 362, 70, 287, 53, 200, 31, 146, 202, 365, 129);
            Curve(1, 67, 115, 96, 112, 98, 105, 102, 80, 101, 106, 105, 110, 132, 112, 110, 117, 105, 119, 100, 146, 96, 122, 93, 120, 67, 115);
            return strokes;
        }

        internal static void Apply(Texture2D output, ScheduleInk ink)
        {
            var strokes = ink.IsFlower ? Flower : ink.Unpack();
            var pixels = output.GetPixels32();
            foreach (var stroke in strokes)
            {
                var area = Photo[stroke.Side];
                var previous = Map(area, stroke.Points[0]);
                for (int i = 1; i < stroke.Points.Count; i++)
                {
                    var next = Map(area, stroke.Points[i]);
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(previous, next)));
                    for (int j = 0; j <= steps; j++)
                    {
                        var p = Vector2.Lerp(previous, next, j / (float)steps);
                        int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
                        for (int dy = -4; dy <= 4; dy++)
                        for (int dx = -4; dx <= 4; dx++)
                        {
                            int r = dx*dx + dy*dy;
                            if (r > 16) continue;
                            int index = (output.height - 1 - y - dy) * output.width + x + dx;
                            var color = pixels[index];
                            // 前一采样点的高光不能被后一个点的外沿盖住。
                            if (r <= 1) pixels[index] = new Color32(255, 253, 211, 255);
                            else if (r <= 4 && color.g < 253) pixels[index] = new Color32(255, 233, 125, 255);
                            else if (r <= 10 && color.g < 233) pixels[index] = new Color32(246, 172, 45, 255);
                            else if (r > 10 && color.g < 172) pixels[index] = new Color32(132, 48, 65, 255);
                        }
                    }
                    previous = next;
                }
            }
            output.SetPixels32(pixels);
        }
    }
}
