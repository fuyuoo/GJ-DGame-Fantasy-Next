using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using Point = DGame.SharedGameplay.ScheduleInk.Point;
using Stroke = DGame.SharedGameplay.ScheduleInk.Stroke;

namespace GameLogic
{
    /// <summary>特写和收藏各自从同一条局部轨迹投影：签名区、照片落点和笔迹各层都取日程表，笔画按分区落到对应的一项。</summary>
    internal static class StarSigningPrint
    {
        internal static readonly List<Stroke> Flower = BuildFlower();
        /// <summary>单个签名区用的一键签名：花签的左区笔画。取整后重合的相邻点去掉，否则笔迹格式会拒绝。</summary>
        internal static readonly ScheduleInk Signature = ScheduleInk.Create(Flower.Where(stroke => stroke.Side == 0).Select(Distinct).ToList());

        internal static Rect[] Areas(List<Vector4> column) => column.Select(area => new Rect(area.x, area.y, area.z, area.w)).ToArray();

        static Stroke Distinct(Stroke source)
        {
            var stroke = new Stroke(source.Side);
            foreach (var point in source.Points)
                if (stroke.Points.Count == 0 || !stroke.Points[^1].Equals(point)) stroke.Points.Add(point);
            return stroke;
        }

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

        /// <summary>把笔迹画到照片上，落点、颜色和粗细取日程行。</summary>
        internal static void Apply(Texture2D output, ScheduleInk ink, MergeScheduleConfig row)
        {
            var strokes = ink.IsFlower ? Flower : ink.Unpack();
            var areas = Areas(row.InkPrintAreas);
            var pixels = output.GetPixels32();
            if (row.Template == MergeScheduleTemplate.FanMeeting)
            {
                for (int side = 0; side < areas.Length; side++) Smooth(pixels, output.width, output.height, strokes, side, areas[side], row);
                output.SetPixels32(pixels);
                return;
            }
            // 全部笔画先画外沿再画高光，后一个点的外沿不会盖住前一个点的高光，底片深浅都一样。
            for (int layer = 0; layer < row.InkPrintTones.Count; layer++)
            {
                Color32 color = StarPhotoComposer.Hue(row.InkPrintTones[layer]);
                // 笔尖是椭圆：照片落点的横竖比例和签名区不同，笔也跟着压扁。
                var radius = row.InkPrintWidths[layer] * .5f;
                int reachX = Mathf.FloorToInt(radius.x), reachY = Mathf.FloorToInt(radius.y);
                float squareX = radius.x * radius.x, squareY = radius.y * radius.y;
                foreach (var stroke in strokes)
                {
                    var area = areas[stroke.Side];
                    var previous = Map(area, stroke.Points[0]);
                    for (int i = 1; i < stroke.Points.Count; i++)
                    {
                        var next = Map(area, stroke.Points[i]);
                        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(previous, next)));
                        for (int j = 0; j <= steps; j++)
                        {
                            var p = Vector2.Lerp(previous, next, j / (float)steps);
                            int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
                            for (int dy = -reachY; dy <= reachY; dy++)
                            for (int dx = -reachX; dx <= reachX; dx++)
                                if (dx*dx / squareX + dy*dy / squareY <= 1)
                                    pixels[(output.height - 1 - y - dy) * output.width + x + dx] = color;
                        }
                        previous = next;
                    }
                }
            }
            output.SetPixels32(pixels);
        }

        // 见面会的笔迹边缘平滑：每层先算各像素被笔画盖住多少，再一次混色，笔画自己交叉处不会叠深。签售照片不走这里，保持逐像素不变。
        static void Smooth(Color32[] pixels, int width, int height, List<Stroke> strokes, int side, Rect area, MergeScheduleConfig row)
        {
            int left = Mathf.Max(0, Mathf.FloorToInt(area.xMin)), right = Mathf.Min(width, Mathf.CeilToInt(area.xMax));
            int top = Mathf.Max(0, Mathf.FloorToInt(area.yMin)), bottom = Mathf.Min(height, Mathf.CeilToInt(area.yMax));
            int columns = right - left;
            var cover = new float[columns * (bottom - top)];
            for (int layer = 0; layer < row.InkPrintTones.Count; layer++)
            {
                System.Array.Clear(cover, 0, cover.Length);
                // 笔尖是椭圆，除以半径后在笔尖为单位圆的坐标里量距离。
                float rx = row.InkPrintWidths[layer].x * .5f, ry = row.InkPrintWidths[layer].y * .5f;
                float reach = 1 + 1 / Mathf.Min(rx, ry);
                reach *= reach;
                foreach (var stroke in strokes)
                {
                    if (stroke.Side != side) continue;
                    var a = Map(area, stroke.Points[0]);
                    for (int i = 1; i < stroke.Points.Count; i++)
                    {
                        var b = Map(area, stroke.Points[i]);
                        int x0 = Mathf.Max(left, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - rx - 1)), x1 = Mathf.Min(right, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + rx + 1));
                        int y0 = Mathf.Max(top, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - ry - 1)), y1 = Mathf.Min(bottom, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + ry + 1));
                        float dx = (b.x - a.x) / rx, dy = (b.y - a.y) / ry, length = dx * dx + dy * dy;
                        for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            float px = (x + .5f - a.x) / rx, py = (y + .5f - a.y) / ry;
                            float along = length > 0 ? Mathf.Clamp01((px * dx + py * dy) / length) : 0;
                            px -= along * dx;
                            py -= along * dy;
                            float square = px * px + py * py;
                            if (square >= reach) continue;
                            // 换回像素：到笔画边缘的距离，里正外负，边缘正好盖住一半。
                            float gradient = Mathf.Sqrt(px * px / (rx * rx) + py * py / (ry * ry));
                            float edge = gradient > 0 ? (1 - Mathf.Sqrt(square)) * Mathf.Sqrt(square) / gradient : 1;
                            int at = (y - top) * columns + x - left;
                            cover[at] = Mathf.Max(cover[at], Mathf.Clamp01(edge + .5f));
                        }
                        a = b;
                    }
                }
                Color32 color = StarPhotoComposer.Hue(row.InkPrintTones[layer]);
                for (int i = 0; i < cover.Length; i++)
                {
                    if (cover[i] <= 0) continue;
                    int at = (height - 1 - top - i / columns) * width + left + i % columns;
                    pixels[at] = Color32.Lerp(pixels[at], color, cover[i]);
                }
            }
        }
    }
}
