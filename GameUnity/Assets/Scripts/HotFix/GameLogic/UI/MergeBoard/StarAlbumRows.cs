namespace GameLogic
{
    /// <summary>相册网格的行位置，单位是设计像素，天数从 1 起。不引用 Unity，在 GameClientTests 里验证。</summary>
    internal readonly struct StarAlbumRows
    {
        private const int COLUMNS = 2;

        private readonly float m_top, m_row, m_view;

        /// <param name="top">第一行上方的留白。</param>
        /// <param name="row">行高。</param>
        /// <param name="view">视口高度。</param>
        public StarAlbumRows(float top, float row, float view) => (m_top, m_row, m_view) = (top, row, view);

        /// <summary>滚到 <paramref name="scroll"/> 时，这一天的格子离视口上下边不超过 <paramref name="margin"/>；0 为看得到。</summary>
        public bool Near(int day, float scroll, float margin)
        {
            float top = m_top + (day - 1) / COLUMNS * m_row;
            return top + m_row > scroll - margin && top < scroll + m_view + margin;
        }

        /// <summary>离视口不到一屏，成片留着。</summary>
        public bool Keeps(int day, float scroll) => Near(day, scroll, m_view);
    }
}
