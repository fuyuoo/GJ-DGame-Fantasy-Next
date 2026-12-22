using System;
using System.Diagnostics;
using System.IO;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 一次性能记录：换上独立的临时棋盘，固定 60 帧，按 <see cref="PerfRecordFlow"/> 逐段取样；走完、中途停止或窗口被关掉时都还原帧率和帧循环，
    /// 前两种另回到原来的离线棋盘。临时棋盘不读写离线存档，原会话对象一直留着，没存盘的进度也不丢。
    /// </summary>
    internal sealed class PerfRecordRun
    {
        /// <summary>记录期间固定的帧率，改前改后才可比。</summary>
        public const int FRAME_RATE = 60;
        /// <summary>帧间隔超过它算慢帧（毫秒）。</summary>
        public const int SLOW_MILLISECONDS = 25;

        // GetWindow<T> 每次取类型全名会分配字符串，每帧查询用存好的名字。
        private static readonly string s_boardName = typeof(PerfRecordBoardUI).FullName;
        private static readonly string s_backpackName = typeof(MergeBackpackUI).FullName;
        private static readonly string s_shopName = typeof(MergeShopUI).FullName;

        /// <summary>各步时长；测试换成缩短的。</summary>
        internal static PerfRecordTimings Timings { get; set; } = new();
        /// <summary>读进程内存的方式；测试替换成给定值或抛错。</summary>
        internal static Func<double> MemoryReader { get; set; } = PerfRecordReport.ReadProcessMemory;

        private readonly OfflineMergeBoardSession m_board;
        private readonly IMergeBoardSession m_original;
        private readonly Action<PerfRecordRun> m_changed;
        private readonly Action<PerfRecordReport> m_ended;
        private readonly PerfRecordSeries m_series = new();
        private readonly PerfRecordStats[] m_stats = new PerfRecordStats[PerfRecordFlow.StepCount];
        private readonly int m_frameRate;
        private bool m_recording;
        private bool m_released;
        private long m_last;
        private (PerfRecordStep, bool, int, int) m_shown;

        public PerfRecordFlow Flow { get; }

        /// <param name="original">原来的离线棋盘会话，结束后用它重新打开棋盘。</param>
        /// <param name="changed">提示要刷新：换步、秒数或次数变了。</param>
        /// <param name="ended">记录结束且已回到原棋盘；走完时带结果，被中断时为空。</param>
        public PerfRecordRun(IMergeBoardSession original, Action<PerfRecordRun> changed, Action<PerfRecordReport> ended)
        {
            m_original = original;
            m_changed = changed;
            m_ended = ended;
            Flow = new PerfRecordFlow(Timings);
            // 目录只是占位：不调用 Load 和 Save，临时棋盘上也没有保存、清空按钮，不会建出来。
            m_board = new OfflineMergeBoardSession(Path.Combine(Application.temporaryCachePath, "PerfRecordBoard"),
                MergeBoardTables.PerfRecordRules());

            m_frameRate = Application.targetFrameRate;
            Application.targetFrameRate = FRAME_RATE;
            // 帧循环插不进去时只缺主线程耗时，其余照常。
            try
            {
                PerfRecordFrameMarks.Install();
            }
            catch (Exception error)
            {
                DLogger.Error("性能记录取不到主线程耗时：{0}", error.Message);
            }
            DGame.Utility.UnityUtil.AddUpdateListener(Tick);
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnApplicationPause);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            OpenBoard();
        }

        /// <summary>中途停止：还原并回到原棋盘，没有结果。</summary>
        public void Stop() => End(null);

        /// <summary>只还原帧率、帧循环和监听，不碰窗口：记录窗口随别的原因被关掉时用。</summary>
        public void Release()
        {
            if (m_released)
                return;
            m_released = true;
            SetRecording(false);
            Application.targetFrameRate = m_frameRate;
            PerfRecordFrameMarks.Uninstall();
            DGame.Utility.UnityUtil.RemoveUpdateListener(Tick);
            DGame.Utility.UnityUtil.RemoveOnApplicationPauseListener(OnApplicationPause);
        }

        internal void Tick()
        {
            // 监听是下一帧才挂上的，可能晚于还原。
            if (m_released)
            {
                DGame.Utility.UnityUtil.RemoveUpdateListener(Tick);
                return;
            }

            long now = Stopwatch.GetTimestamp();
            double elapsed = m_last == 0 ? 0 : PerfRecordFrameMarks.Milliseconds(m_last, now);
            m_last = now;
            if (m_recording)
                m_series.AddInterval(elapsed);

            var step = Flow.Step;
            switch (Flow.Tick(elapsed / 1000, IsOpen(step == PerfRecordStep.Shop ? s_shopName : s_backpackName)))
            {
                case PerfRecordAction.CloseBoard:
                    CloseBoard();
                    break;
                case PerfRecordAction.OpenBoard:
                    SetRecording(true);
                    OpenBoard();
                    break;
                case PerfRecordAction.Record:
                    SetRecording(true);
                    break;
                case PerfRecordAction.PauseRecord:
                    SetRecording(false);
                    CloseBoard();
                    break;
                case PerfRecordAction.FinishStep:
                    SetRecording(false);
                    // 一次都没打开过背包或商店时，这段只录到了静置画面，不当作它的结果。
                    if (step < PerfRecordStep.Backpack || Flow.Count > 0)
                        m_stats[(int)step] = m_series.Stats(SLOW_MILLISECONDS);
                    m_series.Clear();
                    if (Flow.Finished)
                    {
                        // 进程内存在棋盘还开着时读，不落在任何一段里。
                        End(new PerfRecordReport(m_stats, SLOW_MILLISECONDS, MemoryReader));
                        return;
                    }
                    break;
            }

            var shown = (Flow.Step, Flow.CountingDown, Flow.SecondsLeft, Flow.Count);
            if (m_shown == shown)
                return;
            m_shown = shown;
            m_changed(this);
        }

        // 切到后台的时间会被算成停顿，这次记录作废。
        private void OnApplicationPause(bool paused)
        {
            if (paused)
                Stop();
        }

        private void End(PerfRecordReport report)
        {
            if (m_released)
                return;
            Release();
            CloseBoard();
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(m_original);
            m_ended(report);
        }

        private void SetRecording(bool recording)
        {
            m_recording = recording;
            PerfRecordFrameMarks.Target = recording ? m_series : null;
        }

        private void OpenBoard() => GameModule.UIModule.ShowWindow<PerfRecordBoardUI>(m_board);

        private static void CloseBoard() => GameModule.UIModule.CloseWindow<PerfRecordBoardUI>();

        private static bool IsOpen(string window) => GameModule.UIModule.GetWindow(window) != null;
    }
}
