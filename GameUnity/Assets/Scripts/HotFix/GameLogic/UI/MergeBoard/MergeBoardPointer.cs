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

    /// <summary>长按的一帧发生了什么。</summary>
    internal enum MergeHoldStep
    {
        /// <summary>没有在长按，或时候没到。</summary>
        None,
        /// <summary>发出一件；这也可能是最后一件，看 <see cref="MergeBoardPointer.Holding"/>。</summary>
        Emitted,
        /// <summary>一件没发，这次手势作废。</summary>
        Stopped
    }

    /// <summary>长按发射器的时长（秒）：按住多久开始显示进度圈，进度圈多久走满并发第一件，之后隔多久一件。</summary>
    internal readonly struct MergeHoldTimes
    {
        public readonly double Delay;
        public readonly double Fill;
        public readonly double Repeat;

        public MergeHoldTimes(double delay, double fill, double repeat)
        {
            Delay = delay;
            Fill = fill;
            Repeat = repeat;
        }
    }

    /// <summary>
    /// 棋盘格的一次手势（来源 ItemViewMono 的按下、起拖阈值与抬手）：首个按下的指针独占，其余指针的按下、移动和抬手都忽略。
    /// 指针相对按下点的屏幕距离有实际位移且达到阈值才越过阈值，越过时这一格能拖才拿起；没越过就抬手是点按，越过后抬手不点按。
    /// 阈值在按下时给定，只对这一次手势生效。只用屏幕像素，不依赖 Unity。
    /// 按住可用的手动发射器是长按（策划版 input.js 的 updateEmitterHold）：<see cref="StartHold"/> 后每帧 <see cref="Hold"/>，
    /// 发出第一件之后这次手势只能接着发或停下，抬手和移开都不再是点按或拖动。
    /// </summary>
    internal sealed class MergeBoardPointer
    {
        private readonly MergeBoardViewLogic m_logic;
        private int? m_pointer;
        private float m_pressX;
        private float m_pressY;
        private int m_threshold;
        private bool m_crossed;
        // 长按：按下时的发射器和同步状态（棋子为 0 是没有在长按）、按下和下一件的时刻、已经发过。
        private (int Piece, EMergeSessionStatus Status) m_held;
        private double m_holdStart;
        private double m_nextEmit;
        private bool m_emitted;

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

        /// <summary>正在长按发射器（含进度圈显示之前）。</summary>
        public bool Holding => m_held.Piece != 0;

        /// <summary>进度圈走到哪里，0 到 1；连发时一直是 1，没有在长按时为 0。</summary>
        public double HoldProgress { get; private set; }

        /// <summary>按下之后调用：按着的是可用的手动发射器时从 <paramref name="time"/> 开始计时，否则没有作用。</summary>
        /// <param name="thresholdPixels">开始计时后这次手势改用的起拖阈值（屏幕像素），连发时移开多远算停也是它。</param>
        public void StartHold(double time, int thresholdPixels)
        {
            m_held = m_logic.HoldTarget(Cell);
            m_holdStart = time;
            if (Holding)
                m_threshold = thresholdPixels;
        }

        /// <summary>
        /// 每帧推进长按：走满后发第一件，之后到间隔再发，每次最多一件，迟到不补。
        /// 发射器换了、进入充能、不能操作、同步状态变了、上面盖了东西，或这一件被拒，手势作废。
        /// </summary>
        public MergeHoldStep Hold(double time, MergeHoldTimes times)
        {
            if (!Holding)
                return MergeHoldStep.None;
            if (m_logic.HoldTarget(Cell) != m_held)
            {
                Cancel();
                return MergeHoldStep.Stopped;
            }

            double filled = time - m_holdStart - times.Delay;
            HoldProgress = filled <= 0 ? 0 : filled >= times.Fill ? 1 : filled / times.Fill;
            if (filled < times.Fill || time < m_nextEmit)
                return MergeHoldStep.None;

            m_emitted = true;
            m_nextEmit = time + times.Repeat;
            bool accepted = m_logic.EmitHeld(Cell, out bool more);
            if (!more)
                Cancel();
            return accepted ? MergeHoldStep.Emitted : MergeHoldStep.Stopped;
        }

        /// <summary>应用失去焦点：正在长按时作废这次手势，点按和拖动不受影响。</summary>
        public void CancelHold()
        {
            if (Holding)
                Cancel();
        }

        private void EndHold()
        {
            m_held = default;
            m_nextEmit = 0;
            m_emitted = false;
            HoldProgress = 0;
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

            if (m_emitted)
            {
                Cancel();
                return MergePointerStep.Ignored;
            }
            EndHold();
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

            bool lifted = Lifted, taps = !m_crossed && !m_emitted;
            int cell = Cell;
            Cancel();
            if (lifted)
                return MergePointerStep.Dropped;
            return taps && m_logic.Tap(cell) ? MergePointerStep.Tapped : MergePointerStep.Ignored;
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
            EndHold();
            if (active)
                m_logic.OnGestureEnded();
        }
    }
}
