using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页当前显示的状态：格子与格子状态、订单栏的经营日、各单是否完成、可领取、选中格，
    /// 以及领取日奖励的表现播完前的整盘不可操作。只在事件落地和按最新逻辑状态整体重建时改变，不一定是最新逻辑值。
    /// </summary>
    internal sealed class MergeBoardShownState
    {
        public int[] Pieces { get; private set; } = Array.Empty<int>();
        public CellState[] States { get; private set; } = Array.Empty<CellState>();
        /// <summary>选中的格子，-1 为没有选中。</summary>
        public int Selected { get; set; } = -1;
        /// <summary>订单栏显示的经营日。</summary>
        public int Day { get; private set; }
        /// <summary>当天各单是否已经显示为完成。</summary>
        public bool[] Done { get; private set; } = Array.Empty<bool>();
        /// <summary>“可领取日奖励”已经落地。</summary>
        public bool DayRewardReady { get; private set; }
        /// <summary>“全部完成”已经落地（最后一个配置日的奖励已领取、表现播完）。</summary>
        public bool AllDaysCompleted { get; private set; }
        /// <summary>领取日奖励后整条领取表现还没播完（换天还没生效）：整个棋盘不可操作。</summary>
        public bool Modal { get; set; }
        /// <summary>新一天的订单刚装入，下一次刷新播放入场。</summary>
        public bool OrdersEntering { get; set; }

        /// <summary>界面上这一格显示的就是逻辑状态里的棋子（没有等待落地的表现）。</summary>
        public bool ShowsLogic(IMergeQuery logic, int cell) =>
            logic.Cells[cell] == Pieces[cell] && logic.States[cell] == States[cell];

        /// <summary>按最新逻辑状态整体重建格子和订单栏；选中格不再存在或变空时取消选中。数组只在格子数变化时重建。</summary>
        public void ShowLatest(IMergeQuery state)
        {
            if (Pieces.Length != state.Cells.Count)
            {
                Pieces = new int[state.Cells.Count];
                States = new CellState[Pieces.Length];
            }
            for (int i = 0; i < Pieces.Length; i++)
            {
                Pieces[i] = state.Cells[i];
                States[i] = state.States[i];
            }
            if (Selected >= Pieces.Length || (Selected >= 0 && States[Selected] == CellState.Empty))
                Selected = -1;
            Day = state.Day;
            Done = state.OrderDone.ToArray();
            DayRewardReady = state.DayRewardReady;
            AllDaysCompleted = state.AllDaysCompleted;
        }

        /// <summary>
        /// 把事件改变的格子显示成该指令生效后的样子；<paramref name="unsettled"/> 里的格子同一指令还有没落地的事件要改，
        /// 这里不动，由 <see cref="Show"/> 给出中间内容。
        /// </summary>
        public void ShowCells(IMergeQuery after, MergeEvent item, IReadOnlyCollection<int> unsettled = null)
        {
            foreach (int cell in MergePresentationQueue.ChangedCells(item))
            {
                if (unsettled == null || !unsettled.Contains(cell))
                    ShowCell(cell, after.Cells[cell], after.States[cell]);
            }
        }

        /// <summary>显示中间棋盘。</summary>
        public void Show(IReadOnlyList<MergeStageCell> board)
        {
            foreach (var item in board)
                ShowCell(item.Cell, item.Piece, item.State);
        }

        private void ShowCell(int cell, int piece, CellState state)
        {
            Pieces[cell] = piece;
            States[cell] = state;
            // 选中的棋子被拿走（例如订单交付扣除）：取消选中。
            if (cell == Selected && state == CellState.Empty)
                Selected = -1;
        }

        /// <summary>一条事件落地后显示它的结果：格子（<paramref name="unsettled"/> 见 <see cref="ShowCells"/>）、订单完成、可领取、换天和全部完成。</summary>
        public void Land(IMergeQuery after, MergeEvent item, MergeRules rules, IReadOnlyCollection<int> unsettled)
        {
            ShowCells(after, item, unsettled);
            if (item.Kind == MergeEventKind.OrderDelivered)
                Done[item.OrderIndex] = true;
            else if (item.Kind == MergeEventKind.DayRewardReady)
                DayRewardReady = true;
            else if (item.Kind == MergeEventKind.DayAdvanced)
            {
                // 换天和这条指令的其余表现都已播完、新一天弹窗已结束：换到新一天的订单，棋盘恢复操作。
                Day = item.Day;
                Done = new bool[rules.Days[Day - 1].OrderIds.Count];
                DayRewardReady = false;
                Modal = false;
                OrdersEntering = true;
            }
            else if (item.Kind == MergeEventKind.AllDaysCompleted)
            {
                // 经营日和订单栏不变，棋盘恢复操作。
                AllDaysCompleted = true;
                DayRewardReady = false;
                Modal = false;
            }
        }
    }
}
