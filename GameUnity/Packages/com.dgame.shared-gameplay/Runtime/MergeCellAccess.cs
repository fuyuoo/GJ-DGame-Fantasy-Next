using System;

namespace DGame.SharedGameplay
{
    /// <summary>格子准入查询的动作，各对应格子状态表的一个开关。</summary>
    public enum CellAction
    {
        /// <summary>点击发射、跳过充能、收取资源。</summary>
        Activate,
        /// <summary>出售、删除。</summary>
        Dispose,
        /// <summary>入包。</summary>
        Store,
        /// <summary>拖起。</summary>
        Drag,
        /// <summary>移动：拖出的源格，以及交换时的目标格。</summary>
        Move,
        /// <summary>参与合成（源格与目标格都要允许）。</summary>
        Merge,
        /// <summary>作为拖拽目标。</summary>
        Target,
        /// <summary>格上的棋子可用于交付订单。</summary>
        SubmitOrder
    }

    /// <summary>
    /// 格子准入：指令处理器和界面判断格子状态只经这里。
    /// 动作是否允许读格子状态表；新棋子（发射产出、合成掉落、撤销、取出、领取、GM 生成）只落空格，不设开关；
    /// 气泡释放、戳破只作用于气泡格，遮罩按状态身份解开，都不经开关。
    /// </summary>
    public static class MergeCellAccess
    {
        /// <summary>该格子状态是否允许这个动作。</summary>
        public static bool Allows(MergeRules rules, CellState state, CellAction action)
        {
            var rule = rules.CellStates[state];
            switch (action)
            {
                case CellAction.Activate: return rule.CanActivate;
                case CellAction.Dispose: return rule.CanDispose;
                case CellAction.Store: return rule.CanStore;
                case CellAction.Drag: return rule.CanDrag;
                case CellAction.Move: return rule.CanMove;
                case CellAction.Merge: return rule.CanMerge;
                case CellAction.Target: return rule.CanTarget;
                case CellAction.SubmitOrder: return rule.CanSubmitOrder;
                default: throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown cell action.");
            }
        }

        /// <summary>新棋子能否落在这一格：只有空格可以。</summary>
        public static bool IsEmpty(IMergeQuery state, int cell) => state.States[cell] == CellState.Empty;

        /// <summary>行优先第一个空格（下标最小）；没有空格返回 -1。</summary>
        public static int FirstEmpty(IMergeQuery state)
        {
            for (int cell = 0; cell < state.States.Count; cell++)
            {
                if (IsEmpty(state, cell))
                    return cell;
            }
            return -1;
        }

        /// <summary>离 <paramref name="origin"/> 曼哈顿距离最近的空格，同距离先比 X 再比 Y；没有空格返回 -1。</summary>
        public static int NearestEmpty(IMergeQuery state, int origin)
        {
            int originX = origin % state.Width;
            int originY = origin / state.Width;
            int best = -1;
            int bestDistance = int.MaxValue;
            // 按 X、再按 Y 从小到大扫描，只在距离更近时替换，同距离保留先扫到的。
            for (int x = 0; x < state.Width; x++)
            {
                for (int y = 0; y < state.Height; y++)
                {
                    int cell = y * state.Width + x;
                    int distance = Math.Abs(x - originX) + Math.Abs(y - originY);
                    if (IsEmpty(state, cell) && distance < bestDistance)
                    {
                        best = cell;
                        bestDistance = distance;
                    }
                }
            }
            return best;
        }
    }
}
