using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 第 2～4 天共用的奶白圆角框：对白带尾巴，片名和说明不带。画法取自策划版各天脚本的 note、line。
    public sealed partial class StarLights
    {
        /// <summary>一个框，不含文字。</summary>
        internal struct Bubble
        {
            /// <summary>中心和大小，设计坐标。</summary>
            public Vector2 At, Size;
            /// <summary>尾巴在左下为 -1，右下为 1，没有为 0。</summary>
            public int Tail;
            public float Scale, Alpha;
        }

        /// <summary>当前画面里的框，由日程窗口每帧填。</summary>
        internal readonly List<Bubble> Bubbles = new();

        void DrawBubbles(VertexHelper v)
        {
            foreach (var bubble in Bubbles)
            {
                if (bubble.Alpha <= 0) continue;
                float x = bubble.At.x, y = bubble.At.y, k = bubble.Scale, width = bubble.Size.x * k, height = bubble.Size.y * k, radius = height * .49f;
                // 投影向下 8、模糊 18，在框的外沿内外各渐隐 9。
                var shadow = Rgb(0x331c22, .18f * bubble.Alpha);
                Hoop(v, y + 8 * k, width, height, radius, 9 * k, -9 * k, Alpha(shadow, 0), shadow, x);
                var cream = Rgb(0xfff9ea, .96f * bubble.Alpha);
                Round(v, x, y, width, height, radius, cream, cream);
                Ring(v, x, y, width, height, radius, 4 * k, Rgb(0xffefe4, bubble.Alpha));
                if (bubble.Tail != 0)
                    Band(v, x + bubble.Tail * 196 * k, y + 55 * k, x + bubble.Tail * 196 * k, y + 88 * k, 22 * k, 0, Rgb(0xfff9ea, bubble.Alpha), Rgb(0xfff9ea, bubble.Alpha));
            }
        }
    }
}
