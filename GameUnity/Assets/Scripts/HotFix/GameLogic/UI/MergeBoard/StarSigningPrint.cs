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

        /// <summary>照片上的笔迹至多几层，着色器每个颜色通道放一层。</summary>
        internal const int MAX_LAYERS = 4;

        private static readonly int s_radiusX = Shader.PropertyToID("_InkRadiusX"), s_radiusY = Shader.PropertyToID("_InkRadiusY"),
            s_cover = Shader.PropertyToID("_InkCover");
        private static readonly int[] s_inks =
            { Shader.PropertyToID("_Ink0"), Shader.PropertyToID("_Ink1"), Shader.PropertyToID("_Ink2"), Shader.PropertyToID("_Ink3") };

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

        /// <summary>
        /// 把笔迹画到照片上，落点、颜色和粗细取日程行。先画出每层盖住的比例，再由外到内一次混色：
        /// 后一笔的外沿不会盖住前一笔的高光，笔画交叉处也不会叠深。见面会的边缘平滑，签售的是整像素。
        /// </summary>
        /// <param name="mesh">反复使用的网格。</param>
        internal static void Paint(Material brush, Mesh mesh, Texture plate, RenderTexture image, ScheduleInk ink, MergeScheduleConfig row)
        {
            bool smooth = row.Template == MergeScheduleTemplate.FanMeeting;
            Vector4 radiusX = Vector4.zero, radiusY = Vector4.zero;
            float reach = 0;
            for (int layer = 0; layer < row.InkPrintTones.Count; layer++)
            {
                // 笔尖是椭圆：照片落点的横竖比例和签名区不同，笔也跟着压扁。
                var radius = row.InkPrintWidths[layer] * .5f;
                radiusX[layer] = radius.x;
                radiusY[layer] = radius.y;
                reach = Mathf.Max(reach, Mathf.Max(radius.x, radius.y));
                brush.SetColor(s_inks[layer], StarPhotoComposer.Hue(row.InkPrintTones[layer]));
            }
            brush.SetVector(StarBrush.Size, new Vector4(image.width, image.height, 0, 0));
            brush.SetVector(s_radiusX, radiusX);
            brush.SetVector(s_radiusY, radiusY);
            Lay(mesh, ink.IsFlower ? Flower : ink.Unpack(), Areas(row.InkPrintAreas), reach + 2, smooth);

            var cover = RenderTexture.GetTemporary(image.width, image.height, 0, RenderTextureFormat.ARGB32);
            RenderTexture.active = cover;
            GL.Clear(true, true, Color.clear, 1);
            brush.SetPass(smooth ? StarBrush.CARD_INK : StarBrush.POCKET_INK);
            Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
            brush.SetTexture(s_cover, cover);
            Graphics.Blit(plate, image, brush, StarBrush.DEVELOP_INK);
            RenderTexture.ReleaseTemporary(cover);
        }

        // 每段笔画一个矩形，四边比笔画宽 margin 像素，顶点带上这一段的两端，盖住多少由着色器算。clip 为真时不画出签名区。
        static void Lay(Mesh mesh, List<Stroke> strokes, Rect[] areas, float margin, bool clip)
        {
            var corners = new List<Vector3>();
            var ends = new List<Vector4>();
            var triangles = new List<int>();
            foreach (var stroke in strokes)
            {
                var area = areas[stroke.Side];
                var a = Map(area, stroke.Points[0]);
                for (int i = 1; i < stroke.Points.Count; i++)
                {
                    var b = Map(area, stroke.Points[i]);
                    float left = Mathf.Floor(Mathf.Min(a.x, b.x) - margin), right = Mathf.Ceil(Mathf.Max(a.x, b.x) + margin);
                    float top = Mathf.Floor(Mathf.Min(a.y, b.y) - margin), bottom = Mathf.Ceil(Mathf.Max(a.y, b.y) + margin);
                    if (clip)
                    {
                        left = Mathf.Max(left, Mathf.Floor(area.xMin));
                        right = Mathf.Min(right, Mathf.Ceil(area.xMax));
                        top = Mathf.Max(top, Mathf.Floor(area.yMin));
                        bottom = Mathf.Min(bottom, Mathf.Ceil(area.yMax));
                    }
                    int first = corners.Count;
                    corners.Add(new Vector3(left, top));
                    corners.Add(new Vector3(right, top));
                    corners.Add(new Vector3(right, bottom));
                    corners.Add(new Vector3(left, bottom));
                    var segment = new Vector4(a.x, a.y, b.x, b.y);
                    for (int k = 0; k < 4; k++) ends.Add(segment);
                    foreach (int corner in s_quad) triangles.Add(first + corner);
                    a = b;
                }
            }
            mesh.Clear();
            mesh.SetVertices(corners);
            mesh.SetUVs(0, ends);
            mesh.SetTriangles(triangles, 0);
        }

        private static readonly int[] s_quad = { 0, 1, 2, 0, 2, 3 };
    }
}
