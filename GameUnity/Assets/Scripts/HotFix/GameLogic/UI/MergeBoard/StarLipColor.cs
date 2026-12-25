using System.Collections.Generic;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    /// <summary>V1 试妆镜和品牌原画使用两套嘴唇轮廓，统一用左上角为原点的原图像素。</summary>
    internal static class StarLipColor
    {
        sealed class Mask
        {
            internal readonly RectInt Bounds;
            internal readonly float[] Alpha;
            readonly List<Vector2> m_points = new();

            internal Mask(bool mirror)
            {
                if (mirror)
                {
                    Bounds = new RectInt(425,742,165,100);
                    m_points.Add(new Vector2(430,785));
                    Cubic(456,805,489,776,510,779);
                    Quad(518,783,532,774);
                    Cubic(548,767,565,776,582,754);
                    Cubic(573,769,565,805,542,817);
                    Quad(513,833,483,819);
                    Cubic(462,809,450,795,430,785);
                }
                else
                {
                    Bounds = new RectInt(662,444,146,94);
                    m_points.Add(new Vector2(668,497));
                    Cubic(712,504,745,466,768,471);
                    Quad(773,472,780,465);
                    Quad(787,457,801,451);
                    Cubic(799,473,798,495,783,505);
                    Cubic(744,532,708,506,668,497);
                }
                Alpha = new float[Bounds.width * Bounds.height];
                // 以四条子扫描线做边缘覆盖率，耗时只发生在首次使用。
                var hits = new List<float>();
                for (int row = 0; row < Bounds.height; row++)
                for (int sub = 0; sub < 4; sub++)
                {
                    float y = Bounds.y + row + (sub + .5f) / 4;
                    hits.Clear();
                    for (int i = 1; i < m_points.Count; i++)
                    {
                        var a = m_points[i - 1];
                        var b = m_points[i];
                        if ((a.y > y) == (b.y > y)) continue;
                        hits.Add(a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y));
                    }
                    hits.Sort();
                    for (int i = 1; i < hits.Count; i += 2)
                    for (int x = Mathf.FloorToInt(hits[i-1]); x < hits[i]; x++)
                        Alpha[(Bounds.height-1-row)*Bounds.width+x-Bounds.x] +=
                            .25f * (Mathf.Min(x+1, hits[i])-Mathf.Max(x,hits[i-1]));
                }
            }

            void Quad(float x, float y, float endX, float endY)
            {
                var a = m_points[m_points.Count - 1];
                var b = new Vector2(x, y);
                var c = new Vector2(endX, endY);
                var first = Vector2.Lerp(a,b,2f/3);
                var second = Vector2.Lerp(c,b,2f/3);
                Cubic(first.x, first.y, second.x, second.y, endX, endY);
            }

            void Cubic(float x1, float y1, float x2, float y2, float x3, float y3)
            {
                var a = m_points[m_points.Count - 1];
                var b = new Vector2(x1,y1);
                var c = new Vector2(x2,y2);
                var d = new Vector2(x3,y3);
                for (int i = 1; i <= 24; i++)
                {
                    float t = i/24f, u = 1-t;
                    m_points.Add(a*(u*u*u) + b*(3*t*u*u) + c*(3*t*t*u) + d*(t*t*t));
                }
            }
        }

        static readonly Mask Mirror = new(true), Cover = new(false);

        static float Luma(Color c) => .3f*c.r + .59f*c.g + .11f*c.b;
        /// <summary>取 <paramref name="ink"/> 的色相和饱和度、<paramref name="light"/> 的明暗。</summary>
        internal static Color PreserveLight(Color ink, float light)
        {
            var c = ink + Color.white * (light - Luma(ink));
            float lo = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            float hi = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            var gray = Color.white * light;
            if (lo < 0) c = Color.Lerp(gray, c, light / (light - lo));
            if (hi > 1) c = Color.Lerp(gray, c, (1-light) / (hi-light));
            c.a = 1;
            return c;
        }

        static float Soft(float baseValue, float shade)
        {
            if (shade <= .5f) return baseValue - (1 - 2*shade) * baseValue * (1-baseValue);
            float glow = baseValue <= .25f ? ((16*baseValue-12)*baseValue+4)*baseValue : Mathf.Sqrt(baseValue);
            return baseValue + (2*shade-1)*(glow-baseValue);
        }

        // 试妆切色总从同一块未着色原图开始，避免反复叠色。
        internal static Color[] Apply(Texture2D image, MergeScheduleConfig row, int shade, bool mirror, Color[] original = null)
        {
            var mask = mirror ? Mirror : Cover;
            var area = mask.Bounds;
            int y = image.height - area.yMax;
            original ??= image.GetPixels(area.x, y, area.width, area.height);
            var pixels = (Color[])original.Clone();
            var tone = StarPhotoComposer.Hue(row.Tones[shade]);
            var ink = StarPhotoComposer.Hue(row.Lights[shade]);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (mask.Alpha[i] <= 0) continue;
                Color src = original[i];
                Color c = Color.Lerp(src, PreserveLight(ink, Luma(src)), .58f);
                var layer = shade == 0 ? Color.white - (Color.white-c)*(Color.white-tone) : c*tone;
                c = Color.Lerp(c, layer, shade == 0 ? .15f : shade == 1 ? .33f : .09f);
                var soft = new Color(Soft(c.r,tone.r), Soft(c.g,tone.g), Soft(c.b,tone.b));
                pixels[i] = Color.Lerp(src, Color.Lerp(c,soft,.25f), mask.Alpha[i]);
            }
            image.SetPixels(area.x, y, area.width, area.height, pixels);
            return original;
        }
    }
}
