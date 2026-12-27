using System.Collections.Generic;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 性能记录窗口（spec #530）：开始前的说明 → 记录中的提示条 → 一页结果。取样和换棋盘在 <see cref="PerfRecordRun"/>。
    /// 在顶层显示，盖在棋盘、背包和商店之上；记录中只有“停止记录”挡点击。
    /// </summary>
    public partial class PerfRecordUI
    {
        private const int TEXT_TITLE = 51000405;
        private const int TEXT_INTRO = 51000406;
        private const int TEXT_START = 51000407;
        private const int TEXT_COUNTDOWN = 51000408;
        private const int TEXT_OPEN_BOARD = 51000409;
        private const int TEXT_IDLE = 51000410;
        private const int TEXT_DRAG = 51000411;
        private const int TEXT_OPERATE = 51000412;
        private const int TEXT_BACKPACK = 51000413;
        private const int TEXT_SHOP = 51000414;
        private const int TEXT_STOP = 51000415;
        private const int TEXT_STOPPED = 51000416;
        private const int TEXT_NO_BOARD = 51000417;
        private const int TEXT_RESULT = 51000418;
        private const int TEXT_BACK = 51000614;

        private readonly List<PerfRecordSegmentItem> m_segments = new();
        private PerfRecordRun m_run;

        protected override UILayer windowLayer => UILayer.Top;
        // 记录中按返回键不能关掉窗口，用“停止记录”退出。
        public override bool CanEscClose => m_run == null;
        protected override ModelType GetModelType() => ModelType.NoneType;
        protected override bool NeedTweenPop => false;

        /// <summary>GM 命令 perf_record：只在离线棋盘里打开。在线棋盘开着时一律不行，包括离线棋盘盖在它上面的情形。</summary>
        public static void Open()
        {
            var ui = GameModule.UIModule;
            if (ui.GetWindow<GmMergeBoardUI>() == null || ui.GetWindow<MergeBoardUI>() != null)
                ui.ShowTipsUI(G.R(TEXT_NO_BOARD));
            else
                ui.ShowWindow<PerfRecordUI>();
        }

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            // 顶部让开刘海，与棋盘顶栏同样的算法。
            float inset = (Screen.height - Screen.safeArea.yMax) * m_rectDesign.rect.height / Screen.height;
            m_rectPrompt.anchoredPosition += Vector2.down * inset;
            m_rectResultPage.offsetMax += Vector2.down * inset;

            m_textPerfTitle.text = G.R(TEXT_TITLE);
            m_textPerfIntro.text = G.R(TEXT_INTRO, PerfRecordRun.Timings.Minutes);
            m_textPerfStart.text = G.R(TEXT_START);
            m_textPerfStop.text = G.R(TEXT_STOP);
            m_textPerfResult.text = G.R(TEXT_RESULT);
            m_textPerfBack.text = G.R(TEXT_BACK);
            m_itemPerfSegment.SetActive(false);
            Show(m_goIntro);
        }

        private partial void OnClickPerfStartBtn()
        {
            Show(m_rectPrompt.gameObject);
            m_run = new PerfRecordRun(GameModule.OfflineMergeBoard, ShowPrompt, OnEnded);
            ShowPrompt(m_run);
        }

        private partial void OnClickPerfCloseBtn() => Close();

        private partial void OnClickPerfStopBtn() => m_run.Stop();

        private partial void OnClickPerfBackBtn() => Close();

        private void ShowPrompt(PerfRecordRun run)
        {
            var flow = run.Flow;
            m_textPerfPrompt.text = flow.CountingDown
                ? G.R(TEXT_COUNTDOWN, (int)flow.Step + 1, PerfRecordFlow.StepCount, PerfRecordReport.StepName(flow.Step), flow.SecondsLeft)
                : flow.Step switch
                {
                    PerfRecordStep.FirstOpen or PerfRecordStep.Reopen => G.R(TEXT_OPEN_BOARD, flow.Count, flow.Times, flow.SecondsLeft),
                    PerfRecordStep.Idle => G.R(TEXT_IDLE, flow.SecondsLeft),
                    PerfRecordStep.Drag => G.R(TEXT_DRAG, flow.SecondsLeft),
                    PerfRecordStep.Operate => G.R(TEXT_OPERATE, flow.SecondsLeft),
                    PerfRecordStep.Backpack => G.R(TEXT_BACKPACK, flow.Count, flow.Times, flow.SecondsLeft),
                    _ => G.R(TEXT_SHOP, flow.Count, flow.Times, flow.SecondsLeft)
                };
        }

        private void OnEnded(PerfRecordReport report)
        {
            m_run = null;
            if (report == null)
            {
                Close();
                GameModule.UIModule.ShowTipsUI(G.R(TEXT_STOPPED));
                return;
            }

            report.Save();
            ShowResult(report);
        }

        internal void ShowResult(PerfRecordReport report)
        {
            Show(m_goResult);
            m_textPerfDevice.text = report.Device;
            m_textPerfDisplay.text = report.Display;
            m_textPerfMemory.text = report.Memory;
            AdjustItemNum(m_segments, report.Segments.Length, m_vlayPerfSegments.transform, m_itemPerfSegment);
            for (int i = 0; i < m_segments.Count; i++)
                m_segments[i].Show(report.Segments[i]);
        }

        private void Show(GameObject page)
        {
            m_goIntro.SetActive(page == m_goIntro);
            m_rectPrompt.gameObject.SetActive(page == m_rectPrompt.gameObject);
            m_goResult.SetActive(page == m_goResult);
        }

        protected override void OnDestroy() => m_run?.Release();
    }

    /// <summary>结果页的一段。</summary>
    public partial class PerfRecordSegmentItem
    {
        public void Show(string text) => m_textPerfSegment.text = text;
    }

    /// <summary>性能记录的临时棋盘：和离线棋盘同一个页面，没有保存、清空、GM 和关闭按钮，也不启用引导、不写内存日志。</summary>
    public sealed class PerfRecordBoardUI : MergeBoardUI
    {
        public override string AssetLocation => nameof(MergeBoardUI);
        protected override bool OfflineTools => false;
        protected override bool LogsMemory => false;
        protected override bool Guided => false;
    }
}
