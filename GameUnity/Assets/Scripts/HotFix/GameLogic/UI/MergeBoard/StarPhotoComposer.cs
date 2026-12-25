using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;
using Unity.Collections;
using UnityEngine;

namespace GameLogic
{
    internal static class StarPhotoComposer
    {
        internal static Color Hue(string hex)
        {
            if (!ColorUtility.TryParseHtmlString("#" + hex, out var result))
                throw new System.IO.InvalidDataException("TbMergeScheduleConfig invalid palette " + hex);
            return result;
        }

        // 底片原始坐标。按相同模板着色，显示与导出共用一张不含界面元素的纹理。
        static readonly Vector2[] s_crystal = StarOutline.Flatten("M 648 748 Q 657 748 660 759 L 703 855 L 816 873 Q 834 876 820 893 L 741 965 " +
            "L 755 1060 Q 758 1085 732 1075 L 648 1031 L 560 1073 Q 533 1084 538 1057 L 552 963 L 477 893 Q 466 877 491 873 L 594 856 " +
            "L 636 760 Q 640 748 648 748 Z", 6);

        public static Texture2D Compose(Sprite plate, MergeScheduleConfig row, SchedulePhoto photo) =>
            Compose(plate, row, photo.Choice, photo.Ink);

        internal static Texture2D ReadPlate(Sprite plate, int width, int height)
        {
            var output = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            try
            {
                Graphics.Blit(plate.texture, rt);
                RenderTexture.active = rt;
                output.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                return output;
            }
            catch
            {
                Object.Destroy(output);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        internal static Texture2D Compose(Sprite plate, MergeScheduleConfig row, int option, ScheduleInk ink)
        {
            var output = ReadPlate(plate, 1254, 1254);
            try
            {
                switch (row.Template)
                {
                    case MergeScheduleTemplate.Concert:
                        int choice = row.Choices.IndexOf(option);
                        TintCrystal(output, Hue(row.Tones[choice]), Hue(row.Lights[choice]), Hue(row.Deeps[choice]));
                        break;
                    case MergeScheduleTemplate.Signing:
                    case MergeScheduleTemplate.FanMeeting:
                        StarSigningPrint.Apply(output, ink, row);
                        break;
                    case MergeScheduleTemplate.Campaign:
                        StarLipColor.Apply(output, row, row.Choices.IndexOf(option), false);
                        break;
                    case MergeScheduleTemplate.Toast:
                        // 生活照使用原底片，不在饮料上叠加首演星棒。
                        break;
                    case MergeScheduleTemplate.EncoreConcert:
                        int shade = row.Choices.IndexOf(option);
                        StarEncorePrint.Apply(output, Hue(row.Tones[shade]), Hue(row.Lights[shade]));
                        break;
                    default: throw new System.IO.InvalidDataException("Unknown photo template " + row.Template);
                }
                output.Apply(false, false);
                return output;
            }
            catch
            {
                Object.Destroy(output);
                throw;
            }
        }

        static Color Screen(Color below, Color glow, float strength) => new(1 - (1 - below.r) * (1 - glow.r * strength),
            1 - (1 - below.g) * (1 - glow.g * strength), 1 - (1 - below.b) * (1 - glow.b * strength));

        // 画法取自策划版首演脚本的 photo。
        static void TintCrystal(Texture2D output, Color tone, Color light, Color deep)
        {
            int size = output.width;
            // ReadPlate 固定 RGBA32，直接在 CPU 像素缓冲区上着色，避免每张再分配约 6 MiB。
            var pixels = output.GetPixelData<Color32>(0);
            void Bloom(int cx, int cy, int radius)
            {
                for (int y = Mathf.Max(0, cy - radius); y < Mathf.Min(size, cy + radius); y++)
                    for (int x = Mathf.Max(0, cx - radius); x < Mathf.Min(size, cx + radius); x++)
                    {
                        float r = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius;
                        if (r >= 1) continue;
                        int i = (size - 1 - y) * size + x;
                        pixels[i] = Screen(pixels[i], tone, .5f * (1 - r));
                    }
            }
            Crystal(pixels, size, tone, light, deep);
            Bloom(0, 1190, 427);
            Bloom(1215, 292, 316);
            Bloom(250, 44, 221);
            Bloom(1194, 1145, 366);
        }

        // 星棒：保留切面明暗换色，描亮边，再从中心向外由白到高光色再到主色发光；光和亮边都是滤色叠加，先后不影响结果。
        static void Crystal(NativeArray<Color32> pixels, int size, Color tone, Color light, Color deep)
        {
            const int CENTER_X = 647, CENTER_Y = 929, GLOW = 302;
            const float EDGE = 1.7f;
            Vector2[] outer = StarOutline.Around(s_crystal, Vector2.zero, EDGE), inner = StarOutline.Around(s_crystal, Vector2.zero, -EDGE);
            float[] cover = new float[size], wide = new float[size], narrow = new float[size];
            var hits = new List<float>();
            var white = new Color(1, 1, 252 / 255f);
            Color middle = tone, fade = tone;
            middle.a = 170 / 255f;
            fade.a = 0;
            for (int y = CENTER_Y - GLOW; y < CENTER_Y + GLOW; y++)
            {
                StarOutline.Cover(s_crystal, y, cover, hits);
                StarOutline.Cover(outer, y, wide, hits);
                StarOutline.Cover(inner, y, narrow, hits);
                for (int x = CENTER_X - GLOW; x < CENTER_X + GLOW; x++)
                {
                    float dx = x + .5f - CENTER_X, dy = y + .5f - CENTER_Y, t = Mathf.Sqrt(dx * dx + dy * dy) / GLOW;
                    if (t >= 1) continue;
                    int i = (size - 1 - y) * size + x;
                    Color c = pixels[i];
                    if (cover[x] > 0) c = Color.Lerp(c, StarJewel.Stone(c, tone, deep), cover[x]);
                    c = Screen(c, light, .7f * Mathf.Max(0, wide[x] - narrow[x]));
                    var shine = t < .22f ? Color.Lerp(white, light, t / .22f)
                        : t < .48f ? Color.Lerp(light, middle, (t - .22f) / .26f) : Color.Lerp(middle, fade, (t - .48f) / .52f);
                    pixels[i] = Screen(c, shine, .68f * shine.a);
                }
            }
        }
    }
}
