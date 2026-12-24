using DGame.SharedGameplay;
using GameProto;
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
        static readonly Vector2[] Crystal =
        {
            new(648,748), new(703,855), new(826,875), new(741,965), new(755,1080),
            new(648,1031), new(538,1080), new(552,963), new(468,875), new(594,856)
        };

        static bool Inside(int x, int y)
        {
            bool hit = false;
            Vector2 a = Crystal[Crystal.Length - 1];
            foreach (var b in Crystal)
            {
                if ((a.y > y) != (b.y > y) && x < a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y)) hit = !hit;
                a = b;
            }
            return hit;
        }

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
                        TintCrystal(output, Hue(row.Tones[choice]), Hue(row.Lights[choice]));
                        break;
                    case MergeScheduleTemplate.Signing:
                    case MergeScheduleTemplate.FanMeeting:
                        StarSigningPrint.Apply(output, ink, StarSigningPrint.Areas(row.InkPrintAreas));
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

        static void TintCrystal(Texture2D output, Color tone, Color light)
        {
            int size = output.width;
            // ReadPlate 固定 RGBA32，直接在 CPU 像素缓冲区上着色，避免每张再分配约 6 MiB。
            var pixels = output.GetPixelData<Color32>(0);
            static float Screen(float c, float glow, float strength) =>
                1f - (1f - c) * (1f - glow * strength);
            void Bloom(int cx, int cy, int radius, float alpha, bool crystal)
            {
                for (int y = Mathf.Max(0, cy - radius); y < Mathf.Min(size, cy + radius); y++)
                    for (int x = Mathf.Max(0, cx - radius); x < Mathf.Min(size, cx + radius); x++)
                    {
                        float r = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius;
                        if (r >= 1) continue;
                        int i = (size - 1 - y) * size + x;
                        Color c = pixels[i];
                        if (crystal && x >= 468 && x <= 826 && y >= 748 && y <= 1080 && Inside(x, y))
                        {
                            var shade = Color.Lerp(tone, light, Mathf.Clamp01((c.grayscale - .53f) * 2));
                            c = Color.Lerp(c, shade, .87f);
                        }
                        var glow = crystal ? Color.Lerp(Color.white, Color.Lerp(light, tone, r), r * 4) : tone;
                        float strength = alpha * (1 - r);
                        pixels[i] = new Color(Screen(c.r, glow.r, strength), Screen(c.g, glow.g, strength),
                            Screen(c.b, glow.b, strength), Screen(c.a, glow.a, strength));
                    }
            }
            Bloom(647, 929, 302, .8f, true);
            Bloom(0, 1190, 427, .5f, false);
            Bloom(1215, 292, 316, .5f, false);
            Bloom(250, 44, 221, .5f, false);
            Bloom(1194, 1145, 366, .5f, false);
        }
    }
}
