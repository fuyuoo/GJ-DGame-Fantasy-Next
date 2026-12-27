namespace GameLogic
{
    /// <summary>
    /// 离开棋盘后每满一分钟提示记一次内存，记到第 7 分钟为止；重新打开棋盘就停，再次离开从头计。
    /// 时间由调用方传入（秒）。不依赖 Unity，GameClientTests 编译同一份文件。
    /// </summary>
    public sealed class MemoryLogTimer
    {
        public const int LAST_MINUTE = 7;
        private const double SECONDS_PER_MINUTE = 60;

        private double? m_closedAt;
        private int m_loggedMinute;

        public void BoardOpened() => m_closedAt = null;

        public void BoardClosed(double now)
        {
            m_closedAt = now;
            m_loggedMinute = 0;
        }

        /// <summary>
        /// 刚满的分钟数，不用记时为 0。中间隔了几分钟没调用（切后台、登录页被盖住）时只给当前这一分钟，错过的不补。
        /// </summary>
        public int Tick(double now)
        {
            if (m_closedAt == null)
                return 0;
            int minute = (int)((now - m_closedAt.Value) / SECONDS_PER_MINUTE);
            if (minute <= m_loggedMinute || minute > LAST_MINUTE)
                return 0;
            m_loggedMinute = minute;
            return minute;
        }
    }
}
