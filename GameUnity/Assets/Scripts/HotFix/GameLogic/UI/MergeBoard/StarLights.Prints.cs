using System;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 第 1～4 天结算的背景、扫光和领取后飞行的光点。画法取自策划版各天脚本的 backdrop、result、fly，单位是 1080 × 2400 设计坐标。
    public sealed partial class StarLights
    {
        /// <summary>结算背景层一帧里由日程窗口决定的部分。</summary>
        internal struct ResultFrame
        {
            /// <summary>盖在虚化背景上的三段渐变。</summary>
            public Color Top, Middle, Bottom;
            /// <summary>已经飘了多少秒的彩带和片数。</summary>
            public float ConfettiTime;
            public int Confetti;
            /// <summary>标题两侧的星星和次按钮下划线的不透明度，相纸停好前逐渐变到 1；下划线在领取后淡出。</summary>
            public float Title, Link;
            public Vector2 LeftStar, RightStar;
            /// <summary>下划线上边的高度和宽度。</summary>
            public float LinkY, LinkWidth;
        }

        /// <summary>第 1～4 天的结算画面，其余画面为空。</summary>
        internal ResultFrame? Settling;

        void PrintBackdrop(VertexHelper v, in ResultFrame frame)
        {
            Backdrop(v, frame.Top, frame.Middle, frame.Bottom);
            Confetti(v, frame.ConfettiTime, frame.Confetti);
            Floating(v);
            if (frame.Title > 0)
            {
                Spark(v, frame.LeftStar.x, frame.LeftStar.y, 1, frame.Title, m_time);
                Spark(v, frame.RightStar.x, frame.RightStar.y, .92f, .95f * frame.Title, -m_time);
            }
            if (frame.Link <= 0) return;
            var white = Rgb(0xfff4ef, frame.Link);
            Band(v, 540, frame.LinkY, 540, frame.LinkY + 3, frame.LinkWidth * .5f, frame.LinkWidth * .5f, white, white);
        }

        float m_sweep;
        Color[] m_sweepTones;

        /// <summary>斜扫过相纸的一道光，<paramref name="progress"/> 从 0 到 1；画在相纸的坐标里，不出相纸。</summary>
        internal void Sweep(float progress, Color[] tones)
        {
            m_look = Look.Sweep;
            m_sweep = progress;
            m_sweepTones = tones;
            SetVerticesDirty();
        }

        static readonly Vector2[] s_strip = new Vector2[8], s_cut = new Vector2[8];

        void Shine(VertexHelper v)
        {
            const float half = 128, reach = 750, lean = .33f;
            // 光带的横向和纵向，向下为正。
            Vector2 across = new(Mathf.Cos(lean), Mathf.Sin(lean)), along = new(-across.y, across.x);
            float center = 1600 * m_sweep - 800, step = 2 * half / (m_sweepTones.Length - 1);
            for (int i = 1; i < m_sweepTones.Length; i++)
            {
                float right = center - half + i * step, left = right - step;
                s_strip[0] = across * left - along * reach;
                s_strip[1] = across * right - along * reach;
                s_strip[2] = across * right + along * reach;
                s_strip[3] = across * left + along * reach;
                int count = Cut(4, Vector2.right, 445);
                count = Cut(count, Vector2.left, 445);
                count = Cut(count, Vector2.up, 515);
                count = Cut(count, Vector2.down, 515);
                int first = v.currentVertCount;
                for (int n = 0; n < count; n++)
                {
                    float k = (Vector2.Dot(s_strip[n], across) - left) / step;
                    Vertex(v, 540 + s_strip[n].x, 1200 + s_strip[n].y, Color.Lerp(m_sweepTones[i - 1], m_sweepTones[i], k));
                    if (n > 1) v.AddTriangle(first, first + n - 1, first + n);
                }
            }
        }

        // 切掉 s_strip 里沿 normal 超出 limit 的部分，返回剩下的顶点数。
        static int Cut(int count, Vector2 normal, float limit)
        {
            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = s_strip[i], b = s_strip[(i + 1) % count];
                float over = Vector2.Dot(a, normal) - limit, next = Vector2.Dot(b, normal) - limit;
                if (over <= 0) s_cut[kept++] = a;
                if (over < 0 && next > 0 || over > 0 && next < 0) s_cut[kept++] = Vector2.Lerp(a, b, over / (over - next));
            }
            Array.Copy(s_cut, s_strip, kept);
            return kept;
        }

        int m_sparkles;

        /// <summary>贴纸弹出时从中心散开的 <paramref name="count"/> 颗闪星，<paramref name="progress"/> 从 0 到 1。原点在贴纸中心，单位是相纸坐标。</summary>
        internal void Flare(float progress, int count)
        {
            m_look = Look.Flare;
            m_progress = progress;
            m_sparkles = count;
            SetVerticesDirty();
        }

        void Sparkles(VertexHelper v)
        {
            float t = m_progress, away = 117 * (1 - Mathf.Pow(1 - t, 3));
            if (t is <= 0 or >= 1) return;
            for (int i = 0; i < m_sparkles; i++)
            {
                float angle = 2.4f * i + .43f, reach = away * (.48f + .7f * Scatter(i + 14));
                Spark(v, 540 + reach * Mathf.Cos(angle), 1194 + .77f * reach * Mathf.Sin(angle) + 37 * t * t,
                    (.26f + .54f * Scatter(i + 90)) * Mathf.Pow(Mathf.Sin(Mathf.PI * t), .55f), 1 - t * t, 1.6f * t + i);
            }
        }

        Vector2[] m_comets;

        /// <summary>飞行中的奖励：<paramref name="front"/> 为假时画图标后面的光，为真时画图标左下的闪星。</summary>
        internal void Comets(Vector2[] centers, float size, bool front)
        {
            m_look = Look.Comets;
            m_comets = centers;
            m_scale = size;
            m_front = front;
            SetVerticesDirty();
        }

        void CometTrail(VertexHelper v)
        {
            foreach (var at in m_comets)
                if (m_front) Spark(v, at.x - 25, at.y + 32, .85f, .95f);
                else Aura(v, at.x, at.y, 1.15f * m_scale, Rgb(0xfff0af, .8f), 32);
        }
    }
}
