using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 第 5、6 天结算的相纸和压在照片上的闪光，尺寸和颜色取自策划版 performance.js 的 result。
    public sealed partial class StarLights
    {
        float m_alpha;

        /// <summary><paramref name="front"/> 为假时画相纸，原点在相纸中心；为真时画照片左上角的闪光。</summary>
        internal void Polaroid(float clock, float alpha, bool front)
        {
            m_look = Look.Polaroid;
            m_time = clock;
            m_alpha = alpha;
            m_front = front;
            SetVerticesDirty();
        }

        void Sheet(VertexHelper v)
        {
            if (m_front)
            {
                Spark(v, 180, 539, 1.35f, .94f * m_alpha, m_time);
                return;
            }
            Round(v, 540, 1218, 928, 1070, 36, Rgb(0x1e1029, .16f), Rgb(0x1e1029, .16f));
            Round(v, 540, 1218, 908, 1050, 26, Rgb(0x1e1029, .24f), Rgb(0x1e1029, .24f));
            Round(v, 540, 1200, 900, 1042, 22, Color.white, Rgb(0xfff0dc), Rgb(0xfffdfa));
            Ring(v, 540, 1200, 900, 1042, 22, 4, Rgb(0xfffbed));
            Round(v, 540, 1129, 840, 840, 8, Rgb(0x251e3b), Rgb(0x251e3b));
        }
    }
}
