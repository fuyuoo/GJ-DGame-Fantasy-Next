using System;

namespace GameLogic
{
    /// <summary>性能记录的步骤，也是结果页每段的顺序。</summary>
    public enum PerfRecordStep
    {
        FirstOpen,
        Reopen,
        Idle,
        Drag,
        Operate,
        Backpack,
        Shop
    }

    /// <summary>推进一帧后宿主要做的事。</summary>
    public enum PerfRecordAction
    {
        None,
        /// <summary>关掉临时棋盘，准备重新打开。</summary>
        CloseBoard,
        /// <summary>开始取样，并在同一帧打开临时棋盘。</summary>
        OpenBoard,
        /// <summary>开始取样。</summary>
        Record,
        /// <summary>停止取样；这一步还要再开一次棋盘，样本接着往下加。</summary>
        PauseRecord,
        /// <summary>停止取样，这一步的样本齐了。</summary>
        FinishStep
    }

    /// <summary>各步的时长（秒）和次数。工具参数，不影响玩法，不进配置表；测试传入缩短的时长。</summary>
    public sealed class PerfRecordTimings
    {
        /// <summary>每步开始前的倒计时。</summary>
        public double Countdown { get; set; } = 3;
        /// <summary>自动进出棋盘：关掉后隔多久再打开。</summary>
        public double Closed { get; set; } = 0.5;
        /// <summary>自动进出棋盘：每次打开后记录多久。</summary>
        public double Open { get; set; } = 5;
        public double Idle { get; set; } = 30;
        public double Drag { get; set; } = 30;
        public double Operate { get; set; } = 60;
        /// <summary>背包、商店各自最多等多久。</summary>
        public double Popup { get; set; } = 30;
        /// <summary>背包、商店最后一次关闭后再记录多久，把关闭的开销算进来。</summary>
        public double PopupTail { get; set; } = 0.5;
        /// <summary>棋盘、背包、商店各开几次。</summary>
        public int Times { get; set; } = 3;

        /// <summary>全程最长需要的分钟数，向上取整，供开始前的说明显示。</summary>
        public int Minutes => (int)Math.Ceiling((Countdown * PerfRecordFlow.StepCount + (Closed + Open) * Times + Idle + Drag +
                                                 Operate + Popup * 2) / 60);
    }

    /// <summary>
    /// 性能记录的步骤推进：倒计时、自动进出棋盘、各段计时、背包与商店的开关计数。只算时间，不碰界面。
    /// 不依赖 Unity，GameClientTests 编译同一份文件。
    /// </summary>
    public sealed class PerfRecordFlow
    {
        public const int StepCount = (int)PerfRecordStep.Shop + 1;

        private enum Phase
        {
            Countdown,
            Closed,
            Recording,
            Finished
        }

        private readonly PerfRecordTimings m_timings;
        private Phase m_phase = Phase.Countdown;
        private double m_left;
        private bool m_popupOpen;
        // 本步记录期间打开过窗口；次数已够、正在记录最后一小段。
        private bool m_opened;
        private bool m_tail;

        public PerfRecordStep Step { get; private set; }
        public bool CountingDown => m_phase == Phase.Countdown;
        public bool Finished => m_phase == Phase.Finished;
        /// <summary>当前倒计时或当前这次记录的剩余秒数，向上取整。</summary>
        public int SecondsLeft => (int)Math.Ceiling(Math.Max(0, m_left));
        /// <summary>自动进出棋盘：正在第几次；背包、商店：已经开关了几次。</summary>
        public int Count { get; private set; }
        public int Times => m_timings.Times;

        public PerfRecordFlow(PerfRecordTimings timings)
        {
            m_timings = timings;
            m_left = timings.Countdown;
        }

        /// <param name="seconds">距上次推进的真实秒数。</param>
        /// <param name="popupOpen">当前步骤要开关的窗口（背包或商店）现在开着。</param>
        public PerfRecordAction Tick(double seconds, bool popupOpen)
        {
            if (Finished)
                return PerfRecordAction.None;
            m_left -= seconds;
            if (m_phase == Phase.Recording && IsPopupStep)
                CountPopup(popupOpen);
            if (m_left > 0)
                return PerfRecordAction.None;

            switch (m_phase)
            {
                case Phase.Countdown when Step <= PerfRecordStep.Reopen:
                    // 首次进棋盘只开一次，其余几次归“再次进棋盘”，次数接着数。
                    Count = Step == PerfRecordStep.FirstOpen ? 1 : 2;
                    return Enter(Phase.Closed, m_timings.Closed, PerfRecordAction.CloseBoard);
                case Phase.Countdown:
                    Count = 0;
                    m_popupOpen = popupOpen;
                    m_opened = false;
                    m_tail = false;
                    return Enter(Phase.Recording, Duration, PerfRecordAction.Record);
                case Phase.Closed:
                    return Enter(Phase.Recording, m_timings.Open, PerfRecordAction.OpenBoard);
                default:
                    if (Step == PerfRecordStep.Reopen && Count < Times)
                    {
                        Count++;
                        return Enter(Phase.Closed, m_timings.Closed, PerfRecordAction.PauseRecord);
                    }
                    return FinishStep();
            }
        }

        private bool IsPopupStep => Step >= PerfRecordStep.Backpack;

        private double Duration => Step switch
        {
            PerfRecordStep.Idle => m_timings.Idle,
            PerfRecordStep.Drag => m_timings.Drag,
            PerfRecordStep.Operate => m_timings.Operate,
            _ => m_timings.Popup
        };

        // 开着变成关着算一次；次数够了只再记录一小段。开始前就开着的那次关闭不算。
        private void CountPopup(bool open)
        {
            if (m_popupOpen == open)
                return;
            m_popupOpen = open;
            if (open)
                m_opened = true;
            else if (m_opened && Count < Times)
                Count++;
            if (Count == Times && !m_tail)
            {
                m_tail = true;
                m_left = Math.Min(m_left, m_timings.PopupTail);
            }
        }

        private PerfRecordAction FinishStep()
        {
            if (Step == PerfRecordStep.Shop)
            {
                m_phase = Phase.Finished;
                return PerfRecordAction.FinishStep;
            }
            Step++;
            return Enter(Phase.Countdown, m_timings.Countdown, PerfRecordAction.FinishStep);
        }

        private PerfRecordAction Enter(Phase phase, double seconds, PerfRecordAction action)
        {
            m_phase = phase;
            m_left = seconds;
            return action;
        }
    }
}
