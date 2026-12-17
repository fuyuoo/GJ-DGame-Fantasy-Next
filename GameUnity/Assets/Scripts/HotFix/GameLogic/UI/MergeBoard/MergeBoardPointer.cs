namespace GameLogic
{
    /// <summary>棋盘手势一步的结果，棋盘格按它更新显示。</summary>
    internal enum MergePointerStep
    {
        /// <summary>不是本次手势的指针，或手势已被中断。</summary>
        Ignored,
        /// <summary>按住未拿起：还没达到起拖阈值，或越过阈值时这一格拖不起来。</summary>
        Held,
        /// <summary>这一步越过起拖阈值并拿起了棋子。</summary>
        Lifted,
        /// <summary>已拿起，指针继续移动。</summary>
        Dragged,
        /// <summary>没有越过阈值就抬手，交给界面逻辑当作一次点按。</summary>
        Tapped,
        /// <summary>拿起后抬手，由棋盘格决定落点。</summary>
        Dropped
    }

    /// <summary>
    /// 棋盘格的一次手势（来源 ItemViewMono 的按下、起拖阈值与抬手）：首个按下的指针独占，其余指针的按下、移动和抬手都忽略。
    /// 指针相对按下点的屏幕距离有实际位移且达到阈值才越过阈值，越过时这一格能拖才拿起；没越过就抬手是点按，越过后抬手不点按。
    /// 阈值在按下时给定，只对这一次手势生效。只用屏幕像素，不依赖 Unity。
    /// </summary>
    internal sealed class MergeBoardPointer
    {
        private readonly MergeBoardViewLogic m_logic;
        private int? m_pointer;
        private float m_pressX;
        private float m_pressY;
        private int m_threshold;
        private bool m_crossed;

        public MergeBoardPointer(MergeBoardViewLogic logic) => m_logic = logic;

        /// <summary>本次手势按下的格子；没有手势时为 -1。</summary>
        public int Cell { get; private set; } = -1;

        /// <summary>本次手势已拿起棋子。</summary>
        public bool Lifted { get; private set; }

        /// <summary><paramref name="pointer"/> 是本次手势的指针。</summary>
        public bool Owns(int pointer) => m_pointer == pointer;

        /// <summary>
        /// 指针在第 <paramref name="cell"/> 格按下。已有别的指针在操作时忽略，返回假；
        /// 同一指针再次按下说明上次抬手没有送到，按新手势重来。
        /// </summary>
        /// <param name="thresholdPixels">起拖阈值（屏幕像素，非负）。</param>
        public bool Down(int pointer, int cell, float x, float y, int thresholdPixels)
        {
            if (m_pointer != null && m_pointer != pointer)
                return false;

            Cancel();
            m_pointer = pointer;
            Cell = cell;
            m_pressX = x;
            m_pressY = y;
            m_threshold = thresholdPixels;
            m_logic.OnCellPressed();
            return true;
        }

        public MergePointerStep Move(int pointer, float x, float y)
        {
            if (m_pointer != pointer)
                return MergePointerStep.Ignored;
            if (Lifted)
                return MergePointerStep.Dragged;
            if (m_crossed)
                return MergePointerStep.Held;

            double dx = x - m_pressX, dy = y - m_pressY;
            double distance = dx * dx + dy * dy;
            if (distance == 0 || distance < (double)m_threshold * m_threshold)
                return MergePointerStep.Held;

            m_crossed = true;
            if (!m_logic.CanDrag(Cell))
                return MergePointerStep.Held;

            Lifted = true;
            m_logic.SetDragging(true);
            return MergePointerStep.Lifted;
        }

        public MergePointerStep Up(int pointer)
        {
            if (m_pointer != pointer)
                return MergePointerStep.Ignored;

            bool lifted = Lifted, crossed = m_crossed;
            int cell = Cell;
            Cancel();
            if (lifted)
                return MergePointerStep.Dropped;
            return !crossed && m_logic.Tap(cell) ? MergePointerStep.Tapped : MergePointerStep.Ignored;
        }

        /// <summary>中断本次手势（切后台、恢复快照、打开戳破确认、重建格子）：之后这个指针的移动和抬手都无效。</summary>
        public void Cancel()
        {
            if (Lifted)
                m_logic.SetDragging(false);
            bool active = m_pointer != null;
            m_pointer = null;
            Cell = -1;
            Lifted = false;
            m_crossed = false;
            if (active)
                m_logic.OnGestureEnded();
        }
    }
}
