using System;

namespace GameLogic
{
    /// <summary>
    /// 日程窗口里等距、整排居中的一排子块（选项、造型、奖励），界面节点和跟着画的色球、拍点、底框共用一份。
    /// 按原间距放不下时，间距和子块按同一比例缩小。单位是 1080 宽的设计坐标。
    /// </summary>
    internal readonly struct StarRow
    {
        // 左右各留 20。
        internal const float WIDTH = 1040;

        public readonly int Count;
        /// <summary>子块的缩放，放得下时为 1。</summary>
        public readonly float Scale;
        private readonly float m_gap;

        /// <param name="gap">相邻两块中心的间距。</param>
        /// <param name="size">一块的宽度，按离中心较远的一侧算。</param>
        public StarRow(int count, float gap, float size)
        {
            Count = count;
            Scale = Math.Min(1, WIDTH / (gap * (count - 1) + size));
            m_gap = gap * Scale;
        }

        /// <summary>第 <paramref name="i"/> 块的中心在画面中线右边多远，从 0 数起。</summary>
        public float Offset(int i) => (i - (Count - 1) * .5f) * m_gap;

        /// <summary>第 <paramref name="i"/> 块中心的设计横坐标。</summary>
        public float X(int i) => 540 + Offset(i);
    }
}
