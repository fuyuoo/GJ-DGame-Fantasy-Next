using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 3 天签售：对白、签名和合影取景。坐标和颜色取自策划版 index.html 里第 3 天的演出脚本，单位是 1080 × 2400 设计坐标。
    public sealed partial class StarLights
    {
        /// <summary>第 3 天一帧画面里由日程窗口决定的部分。</summary>
        internal struct SigningFrame
        {
            public Stage Stage;
            /// <summary>签好以后口袋附近的闪星颗数。</summary>
            public int Sparkles;
            /// <summary>手写时笔尖的位置，没有落笔为空。</summary>
            public Vector2? Nib;
            /// <summary>取景框的缩放。</summary>
            public float Viewfinder;
            /// <summary>取景背景的三段渐变。</summary>
            public Color Top, Middle, Bottom;
        }

        SigningFrame m_signing;

        /// <summary><paramref name="front"/> 为假时画合影后面的一层，只有取景用。</summary>
        internal void Signing(in SigningFrame frame, float clock, bool front)
        {
            m_look = Look.Signing;
            m_signing = frame;
            m_time = clock;
            m_front = front;
            SetVerticesDirty();
        }

        void Signing(VertexHelper v)
        {
            if (m_signing.Stage == Stage.Selfie)
            {
                if (m_front) SelfieFront(v);
                else
                {
                    Backdrop(v, m_signing.Top, m_signing.Middle, m_signing.Bottom);
                    if (Floats != null) Dust(v, Floats.Dust, Floats.DustTop, Floats.DustHeight);
                }
                return;
            }
            Aura(v, 64 + 58 * Mathf.Sin(m_time), 59, 657, Rgb(0xffc777, .42f + .12f * Mathf.Sin(2.2f * m_time)), 32);
            Floating(v);
            for (int i = 0; i < m_signing.Sparkles; i++)
                Spark(v, 126 + 822 * Scatter(i + 37), 1340 + 318 * Scatter(i + 1), .51f + .48f * Scatter(i),
                    .48f + .47f * Mathf.Sin(4 * m_time + i), .53f * m_time, WIDE_WAIST);
            if (m_signing.Nib is { } nib)
            {
                Aura(v, nib.x, nib.y, 103, Rgb(0xffdf72, .9f), 32);
                Spark(v, nib.x, nib.y, 1.2f, 1, m_time, WIDE_WAIST);
            }
            DrawBubbles(v);
        }

        void SelfieFront(VertexHelper v)
        {
            float zoom = m_signing.Viewfinder;
            Vector2 At(float x, float y) => new(540 + x * zoom, 1008 + y * zoom);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int end = -1; end <= 1; end += 2)
                {
                    var corner = At(473 * side, 473 * end);
                    Line(v, At(473 * side, 381 * end), corner, 4 * zoom, Color.white);
                    Line(v, corner, At(381 * side, 473 * end), 4 * zoom, Color.white);
                }
            }
            Round(v, 540, 1866, 146, 146, 73, Rgb(0x35102e, .267f), Rgb(0x35102e, .267f));
            Ring(v, 540, 1866, 146, 146, 73, 6, Color.white);
            Round(v, 540, 1866, 110, 110, 55, Color.white, Color.white);
            if (Floats != null) Petals(v, Floats.Petals);
        }
    }
}
