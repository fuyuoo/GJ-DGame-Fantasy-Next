using System;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 第 1 天后台那颗大星星的着色：只换颜色，保留原画水晶切面的明暗。画法取自策划版首演脚本的 jewel。
    /// 每种颜色算一次，得到一小块盖在原画上的贴片。
    /// </summary>
    internal sealed class StarJewel : IDisposable
    {
        // 星星轮廓和贴片范围，原画像素坐标，左上原点。素材四边各补过 1～2 像素，见 PAD。
        static readonly Vector2[] s_outline =
        {
            new(420, 317), new(450, 393), new(537, 395), new(471, 442), new(492, 522),
            new(420, 473), new(350, 522), new(369, 441), new(305, 395), new(391, 393)
        };
        static readonly RectInt s_area = new(300, 312, 242, 215);
        const int PAD = 1;
        const float EDGE = 3.4f;

        readonly Color[] m_plate;
        // 每个像素被轮廓盖住的比例，和被描边盖住的比例。
        readonly float[] m_cover, m_edge;
        readonly Texture2D[] m_faces;

        /// <summary>贴片在整张原画里的位置，用作锚点。</summary>
        public readonly Rect Anchor;

        public StarJewel(Sprite wings, int tones)
        {
            var source = wings.texture;
            int width = s_area.width, height = s_area.height;
            Anchor = new Rect((s_area.x + PAD) / (float)source.width, 1 - (s_area.yMax + PAD) / (float)source.height,
                width / (float)source.width, height / (float)source.height);
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(source, target, Anchor.size, Anchor.min);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                m_plate = copy.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(copy);
            }
            m_cover = new float[m_plate.Length];
            m_edge = new float[m_plate.Length];
            for (int i = 0; i < m_plate.Length; i++)
            {
                var center = new Vector2(s_area.x + i % width + .5f, s_area.y + height - i / width - .5f);
                float distance = Distance(center, out bool inside);
                m_cover[i] = Mathf.Clamp01(.5f + (inside ? distance : -distance));
                m_edge[i] = Mathf.Clamp01(EDGE * .5f + .5f - distance);
            }
            m_faces = new Texture2D[tones];
        }

        // 到轮廓的距离，以及在不在轮廓里。
        static float Distance(Vector2 p, out bool inside)
        {
            inside = false;
            float nearest = float.MaxValue;
            var a = s_outline[^1];
            foreach (var b in s_outline)
            {
                var side = b - a;
                float along = Mathf.Clamp01(Vector2.Dot(p - a, side) / side.sqrMagnitude);
                nearest = Mathf.Min(nearest, (p - a - side * along).sqrMagnitude);
                if (a.y > p.y != b.y > p.y && p.x < a.x + side.x * (p.y - a.y) / side.y) inside = !inside;
                a = b;
            }
            return Mathf.Sqrt(nearest);
        }

        public Texture2D Face(int index, Color tone, Color light, Color deep)
        {
            if (m_faces[index] != null) return m_faces[index];
            var pixels = new Color[m_plate.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                float cover = m_cover[i], edge = .7f * m_edge[i];
                if (cover <= 0 && edge <= 0) continue;
                var stone = Color.Lerp(Stone(m_plate[i], tone, deep), light, edge);
                float alpha = cover + (1 - cover) * edge;
                var color = Color.Lerp(light, stone, cover / alpha);
                color.a = alpha;
                pixels[i] = color;
            }
            var face = m_faces[index] = new Texture2D(s_area.width, s_area.height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            face.SetPixels(pixels);
            face.Apply(false, true);
            return face;
        }

        /// <summary>水晶上一点换色后的颜色：换成深色的色相，再压一层主色。合影照片里的星棒也用它。</summary>
        internal static Color Stone(Color plate, Color tone, Color deep)
        {
            var stone = Color.Lerp(plate, Recolor(deep, Luma(plate)), .88f);
            return Color.Lerp(stone, stone * tone, .67f);
        }

        static float Luma(Color c) => .3f * c.r + .59f * c.g + .11f * c.b;

        // 画布的 color 混合：取 hue 的色相和饱和度，亮度用 luma。
        static Color Recolor(Color hue, float luma)
        {
            float shift = luma - Luma(hue);
            var c = new Color(hue.r + shift, hue.g + shift, hue.b + shift);
            float low = Mathf.Min(c.r, c.g, c.b), high = Mathf.Max(c.r, c.g, c.b);
            var gray = new Color(luma, luma, luma);
            if (low < 0) c = Color.LerpUnclamped(gray, c, luma / (luma - low));
            if (high > 1) c = Color.LerpUnclamped(gray, c, (1 - luma) / (high - luma));
            return c;
        }

        public void Dispose()
        {
            foreach (var face in m_faces)
                if (face != null) UnityEngine.Object.Destroy(face);
        }
    }
}
