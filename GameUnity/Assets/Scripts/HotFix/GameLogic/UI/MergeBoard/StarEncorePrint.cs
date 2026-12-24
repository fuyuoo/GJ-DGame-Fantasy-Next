using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace GameLogic
{
    /// <summary>演唱会合影：观众席按所选颜色重新着色，前景应援棒点亮。轮廓取自策划版 performance.js 的 photo，以底片左上角为原点。</summary>
    internal static class StarEncorePrint
    {
        // 顺着三人头发外缘的观众席。
        static readonly Vector2[] s_stands = StarOutline.Flatten("M 0 0 L 1254 0 L 1254 676 L 1046 614 C 1059 520 944 431 868 434 " +
            "C 813 435 728 476 707 550 Q 628 486 547 536 Q 468 422 406 521 L 388 516 C 365 407 182 451 222 588 L 203 615 L 0 682 Z", 12);

        // 星形灯罩，以灯心为原点。
        static readonly Vector2[] s_lamp = StarOutline.Flatten("M -4 -108 Q 0 -113 4 -108 L 33 -40 L 107 -31 Q 114 -30 107 -24 L 52 24 L 67 89 " +
            "Q 69 95 61 92 L 0 61 L -61 92 Q -69 95 -67 89 L -52 24 L -107 -24 Q -114 -30 -107 -31 L -33 -40 Z", 3);

        const int LAMP_X = 640, LAMP_Y = 1010, GLOW = 174;
        const float LAMP_ALPHA = .85f, STROKE = 2;

        internal static void Apply(Texture2D output, Color tone, Color light)
        {
            // ReadPlate 固定 RGBA32，直接在像素缓冲区上着色。
            var pixels = output.GetPixelData<Color32>(0);
            int size = output.width;
            DyeStands(pixels, size, tone);
            Fill(pixels, size, Around(0), tone);
            // 描边是外扩和内缩两圈之间的部分。
            Fill(pixels, size, Around(STROKE), light, Around(-STROKE));
            Glow(pixels, size, tone, light);
        }

        static float Screen(float below, float above) => 1 - (1 - below) * (1 - above);

        // 换成主色的色相、保留明暗，再压暗、提亮。结果只取决于原来的明暗，先算好 256 级。
        static void DyeStands(NativeArray<Color32> pixels, int size, Color tone)
        {
            var dyed = new Color[256];
            for (int i = 0; i < dyed.Length; i++)
            {
                var c = StarLipColor.PreserveLight(tone, i / 255f);
                c = Color.Lerp(c, c * tone, .59f);
                dyed[i] = new Color(Screen(c.r, .09f * tone.r), Screen(c.g, .09f * tone.g), Screen(c.b, .09f * tone.b));
            }
            var cover = new float[size];
            var hits = new List<float>();
            for (int y = 0; y < 682; y++)
            {
                StarOutline.Cover(s_stands, y, cover, hits);
                for (int x = 0; x < size; x++)
                {
                    if (cover[x] <= 0) continue;
                    int i = (size - 1 - y) * size + x;
                    var c = pixels[i];
                    pixels[i] = Color.Lerp(c, dyed[(c.r * 77 + c.g * 151 + c.b * 28) >> 8], cover[x]);
                }
            }
        }

        static void Fill(NativeArray<Color32> pixels, int size, Vector2[] outline, Color color, Vector2[] hole = null)
        {
            float[] cover = new float[size], inner = new float[size];
            var hits = new List<float>();
            for (int y = LAMP_Y - 116; y < LAMP_Y + 100; y++)
            {
                StarOutline.Cover(outline, y, cover, hits);
                if (hole != null) StarOutline.Cover(hole, y, inner, hits);
                for (int x = LAMP_X - 118; x < LAMP_X + 118; x++)
                {
                    float alpha = cover[x] - inner[x];
                    if (alpha <= 0) continue;
                    int i = (size - 1 - y) * size + x;
                    pixels[i] = Color.Lerp(pixels[i], color, LAMP_ALPHA * alpha);
                }
            }
        }

        // 灯心向外由白到高光色再到主色，滤色叠加。
        static void Glow(NativeArray<Color32> pixels, int size, Color tone, Color light)
        {
            var fade = tone;
            fade.a = 0;
            for (int y = LAMP_Y - GLOW; y < LAMP_Y + GLOW; y++)
                for (int x = LAMP_X - GLOW; x < LAMP_X + GLOW; x++)
                {
                    float dx = x + .5f - LAMP_X, dy = y + .5f - LAMP_Y;
                    float t = (Mathf.Sqrt(dx * dx + dy * dy) - 4) / (GLOW - 4);
                    if (t >= 1) continue;
                    var shine = t < .44f ? Color.Lerp(Color.white, light, t / .44f) : Color.Lerp(light, fade, (t - .44f) / .56f);
                    float alpha = LAMP_ALPHA * shine.a;
                    int i = (size - 1 - y) * size + x;
                    Color c = pixels[i];
                    pixels[i] = new Color(Screen(c.r, alpha * shine.r), Screen(c.g, alpha * shine.g), Screen(c.b, alpha * shine.b));
                }
        }

        // 灯罩移到底片上，整圈外扩 grow 像素，负数是内缩。
        static Vector2[] Around(float grow)
        {
            int count = s_lamp.Length;
            var moved = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                var along = (s_lamp[(i + 1) % count] - s_lamp[(i + count - 1) % count]).normalized;
                moved[i] = s_lamp[i] + new Vector2(LAMP_X + along.y * grow, LAMP_Y - along.x * grow);
            }
            return moved;
        }
    }
}
