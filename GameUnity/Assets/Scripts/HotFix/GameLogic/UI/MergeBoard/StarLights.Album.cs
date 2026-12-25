using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 相册和第 1～4 天结算的相纸、印章底框、未到日子的空位。尺寸和颜色取自策划版 game.css 的 .album-*，相纸按 900×1042 画，原点在中心。
    public sealed partial class StarLights
    {
        // 一个绘制单位合多少设计像素。阴影和边缘渐隐按设计像素给，不随相纸缩放。
        float m_scale = 1;
        /// <summary>印章底框的宽高、圆角、描边粗细和颜色。</summary>
        internal readonly struct StampFace
        {
            public readonly float Width, Height, Radius, Thick;
            public readonly Color Fill, Edge;

            public StampFace(float width, float height, float radius, float thick, Color fill, Color edge) =>
                (Width, Height, Radius, Thick, Fill, Edge) = (width, height, radius, thick, fill, edge);

            /// <summary>相册里各天统一的样子，也是第 4 天结算的。</summary>
            public static readonly StampFace Album = new(226, 88, 12, 4, Rgb(0x0f323c, .62f), Rgb(0xffefc9));
        }

        // 印章画成原大的几倍。
        float m_stampSize = 1;
        StampFace m_stampFace;
        bool m_halo;
        Color m_plate;

        /// <summary><paramref name="halo"/> 为当天照片外圈的暖光；<paramref name="plate"/> 为照片显影前露出的底色，照片一直盖着时不用画。</summary>
        internal void Paper(float scale, bool halo, Color plate = default)
        {
            m_look = Look.Paper;
            m_scale = scale;
            m_halo = halo;
            m_plate = plate;
            SetVerticesDirty();
        }

        internal void EmptySlot(float scale)
        {
            m_look = Look.EmptySlot;
            m_scale = scale;
            SetVerticesDirty();
        }

        /// <summary>印章底框，画成原大的 <paramref name="size"/> 倍。</summary>
        internal void Stamp(float size, in StampFace face)
        {
            m_look = Look.Stamp;
            m_stampSize = size;
            m_stampFace = face;
            SetVerticesDirty();
        }

        void PaperSheet(VertexHelper v)
        {
            if (m_halo) Soft(v, 1200, 108 / m_scale, Rgb(0xffcb81, .4f));
            Soft(v, 1200 + 22 / m_scale, 32 / m_scale, Rgb(0x102220, .56f));
            Round(v, 540, 1200, 900, 1042, 22, Color.white, Rgb(0xfff0dc), Rgb(0xfffdfa));
            Border(v, 900, 1042, 22, 4, .5f / m_scale, Rgb(0xfffbed));
            if (m_plate.a > 0) Round(v, 540, 1129, 840, 840, 8, m_plate, m_plate);
        }

        void EmptyFrame(VertexHelper v)
        {
            float k = 1 / m_scale;
            Round(v, 540, 1200, 378 * k, 416 * k, 24 * k, Rgb(0xebedff, .08f), Rgb(0xebedff, .08f));
            Border(v, 378 * k, 416 * k, 24 * k, 3 * k, .5f * k, Rgb(0xdcd9ff, .45f));
        }

        void StampPlate(VertexHelper v)
        {
            float k = m_stampSize;
            var face = m_stampFace;
            Round(v, 540, 1200, face.Width * k, face.Height * k, face.Radius * k, face.Fill, face.Fill);
            Border(v, face.Width * k, face.Height * k, face.Radius * k, face.Thick * k, .5f, face.Edge);
        }

        // 相纸形状的柔光或阴影，从边里 blur/2 渐隐到边外 blur/2。
        static void Soft(VertexHelper v, float y, float blur, Color color)
        {
            float half = blur * .5f;
            Round(v, 540, y, 900 - blur, 1042 - blur, Mathf.Max(22 - half, 1), color, color);
            Hoop(v, y, 900, 1042, 22, half, -half, Alpha(color, 0), color);
        }

        // 以外沿为中线的描边，两侧各渐隐 fade，斜边和弧线不起台阶。
        static void Border(VertexHelper v, float width, float height, float radius, float thick, float fade, Color color)
        {
            float half = thick * .5f;
            Hoop(v, 1200, width, height, radius, half + fade, half - fade, Alpha(color, 0), color);
            Hoop(v, 1200, width, height, radius, half - fade, fade - half, color, color);
            Hoop(v, 1200, width, height, radius, fade - half, -half - fade, color, Alpha(color, 0));
        }
    }
}
