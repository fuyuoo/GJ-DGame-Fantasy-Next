using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 2 天咖啡馆：片名、对白和碰杯。坐标和颜色取自策划版 index.html 里第 2 天的演出脚本，单位是 1080 × 2400 设计坐标。
    public sealed partial class StarLights
    {
        /// <summary>第 2 天一帧画面里由日程窗口决定的部分。</summary>
        internal struct PicnicFrame
        {
            public Stage Stage;
            /// <summary>对白画面、碰杯取景框、两杯相碰处闪光的不透明度。</summary>
            public float Talk, Viewfinder, Flash;
            /// <summary>取景框的缩放。</summary>
            public float Zoom;
        }

        // 看得清形状的几颗星，腰身照策划版的星形图画宽一些。
        internal const float WIDE_WAIST = 9;

        PicnicFrame m_picnic;

        /// <summary><paramref name="front"/> 为假时画杯子后面的一层，只有碰杯用。</summary>
        internal void Picnic(in PicnicFrame frame, float clock, bool front)
        {
            m_look = Look.Picnic;
            m_picnic = frame;
            m_time = clock;
            m_front = front;
            SetVerticesDirty();
        }

        void Picnic(VertexHelper v)
        {
            if (m_picnic.Stage is Stage.Toast or Stage.Clink or Stage.Cheers)
            {
                if (m_front)
                {
                    CheersFront(v);
                    return;
                }
                Shade(v, 1287, 2400, Rgb(0x3e211b, 0), Rgb(0x321f24, .6f));
            }
            else if (m_front)
            {
                if (m_picnic.Talk > 0) Shade(v, 0, 618, Rgb(0x3e1d1b, .36f * m_picnic.Talk), Rgb(0x221a13, 0));
                DrawBubbles(v);
            }
            else return;
            Aura(v, 64 + 58 * Mathf.Sin(m_time), 59, 657, Rgb(0xffc777, .42f + .12f * Mathf.Sin(2.2f * m_time)), 32);
            Floating(v);
        }

        void CheersFront(VertexHelper v)
        {
            if (m_picnic.Viewfinder > 0)
            {
                var cream = Rgb(0xfffbee, m_picnic.Viewfinder);
                Vector2 At(float x, float y) => new(540 + x * m_picnic.Zoom, 1190 + y * m_picnic.Zoom);
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int end = -1; end <= 1; end += 2)
                    {
                        var corner = At(473 * side, 524 * end);
                        Line(v, At(473 * side, 441 * end), corner, 4 * m_picnic.Zoom, cream);
                        Line(v, corner, At(390 * side, 524 * end), 4 * m_picnic.Zoom, cream);
                    }
                }
            }
            if (m_picnic.Flash <= 0) return;
            // 相碰处的大星，光晕和星形照原来的 3 倍大。
            Aura(v, 540, 833, 84 * m_picnic.Flash, Rgb(0xfff1ae, .8f * m_picnic.Flash), 32);
            Spark(v, 540, 833, 2 * m_picnic.Flash, m_picnic.Flash, .17f, WIDE_WAIST);
            Aura(v, 540, 820, 371, Rgb(0xffffcd, .92f * m_picnic.Flash), 32);
        }

        /// <summary>主按钮左上和右下的闪星，画在按钮上面，原点在按钮中心。</summary>
        internal void ButtonSparks(float clock)
        {
            m_look = Look.ButtonSparks;
            m_time = clock;
            SetVerticesDirty();
        }

        void ButtonSparks(VertexHelper v)
        {
            Spark(v, 276, 1144, .82f, .88f, m_time, WIDE_WAIST);
            Spark(v, 827, 1240, .72f, .88f, m_time, WIDE_WAIST);
        }
    }
}
