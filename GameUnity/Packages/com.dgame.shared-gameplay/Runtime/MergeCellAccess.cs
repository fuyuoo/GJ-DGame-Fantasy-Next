using System;

namespace DGame.SharedGameplay
{
    /// <summary>格子准入查询的动作，各对应格子状态表的一个开关。</summary>
    public enum CellAction
    {
        /// <summary>点击发射、跳过充能、收取资源、自动补位。</summary>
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
    /// 格子准入：这一格的棋子现在能做什么。指令处理器用这里的判定做准入，界面、选步和测试只问 <c>CanXxx</c> 查询，不自己组合开关。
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

        /// <summary>可激活：格子允许激活的发射器（任一发射方式；点击发射、跳过充能）或资源棋子（收取）。</summary>
        public static bool CanActivate(MergeRules rules, IMergeQuery state, int cell) =>
            CheckEmitter(rules, state, cell) == MergeRejection.None ||
            CheckResource(rules, state, cell) == MergeRejection.None;

        /// <summary>可按 <paramref name="disposal"/>（出售或删除）处置：格子允许处置，且棋子的处置方式就是这一种。</summary>
        public static bool CanDispose(MergeRules rules, IMergeQuery state, int cell, PieceDisposal disposal) =>
            CheckDispose(rules, state, cell, disposal) == MergeRejection.None;

        /// <summary>可拖起：格上有棋子，格子允许拖起和移动。道具棋子也能拖起（拖动即使用），但拖拽指令拒绝它，见 <see cref="CheckDrag"/>。</summary>
        public static bool CanDrag(MergeRules rules, IMergeQuery state, int cell) =>
            CheckDragSource(rules, state, cell) == MergeRejection.None;

        /// <summary>
        /// 把 <paramref name="source"/> 拖到 <paramref name="target"/> 会合成：拖拽准入通过、目标格有棋子，
        /// 两格都允许合成，两个棋子同链同级且不是链顶。
        /// </summary>
        public static bool CanMerge(MergeRules rules, IMergeQuery state, int source, int target) =>
            CheckDrag(rules, state, source, target) == MergeRejection.None && state.Cells[target] != 0 &&
            Merges(rules, state, source, target);

        /// <summary>
        /// 有可补位的自动发射器：体力够第一件（杂项表 AutoEmitterStaminaCost），且有一格可补位（<see cref="IsReadyAutoEmitter"/>）
        /// 的自动发射器八邻格里有空格。宿主对 <c>MergeGame.Project(当前逻辑时间)</c> 的结果调用；为真 ⇔ 同一状态提交自动补位被接受。
        /// </summary>
        public static bool CanAutoEmit(MergeRules rules, IMergeQuery state)
        {
            if (state.Stamina < rules.Settings.AutoEmitterStaminaCost)
                return false;
            for (int cell = 0; cell < state.Cells.Count; cell++)
            {
                if (!IsReadyAutoEmitter(rules, state, cell))
                    continue;
                foreach (int neighbour in Neighbours(state, cell))
                {
                    if (IsEmpty(state, neighbour))
                        return true;
                }
            }
            return false;
        }

        /// <summary>这一格的自动发射器能补位：格上是自动发射器，格子允许激活，还有可用次数（不在充能）。</summary>
        internal static bool IsReadyAutoEmitter(MergeRules rules, IMergeQuery state, int cell) =>
            CheckPiece(rules, state, cell, CellAction.Activate) == MergeRejection.None &&
            rules.Pieces[state.Cells[cell]].Emitter?.Mode == EmitMode.Auto && state.ChargeEndTime(cell) == 0;

        /// <summary>八邻格（不含越界），按 X、再按 Y 从小到大。</summary>
        internal static int[] Neighbours(IMergeQuery state, int cell)
        {
            int originX = cell % state.Width;
            int originY = cell / state.Width;
            var cells = new int[8];
            int count = 0;
            for (int x = originX - 1; x <= originX + 1; x++)
            {
                for (int y = originY - 1; y <= originY + 1; y++)
                {
                    if ((x != originX || y != originY) && (uint)x < (uint)state.Width && (uint)y < (uint)state.Height)
                        cells[count++] = y * state.Width + x;
                }
            }
            Array.Resize(ref cells, count);
            return cells;
        }

        /// <summary>格上的棋子可用于交付订单：格上有棋子，格子允许交付。</summary>
        public static bool CanSubmitOrder(MergeRules rules, IMergeQuery state, int cell) =>
            CheckPiece(rules, state, cell, CellAction.SubmitOrder) == MergeRejection.None;

        /// <summary>格上棋子做 <paramref name="action"/>：越界拒绝为越界，没有棋子或格子状态不允许拒绝为 <see cref="MergeRejection.CellLocked"/>。</summary>
        internal static MergeRejection CheckPiece(MergeRules rules, IMergeQuery state, int cell, CellAction action)
        {
            if ((uint)cell >= (uint)state.Cells.Count)
                return MergeRejection.CellOutOfBounds;
            return state.Cells[cell] == 0 || !Allows(rules, state.States[cell], action)
                ? MergeRejection.CellLocked
                : MergeRejection.None;
        }

        /// <summary>点击发射、跳过充能的准入：格子允许激活，棋子是发射器（任一发射方式）。</summary>
        internal static MergeRejection CheckEmitter(MergeRules rules, IMergeQuery state, int cell)
        {
            var rejection = CheckPiece(rules, state, cell, CellAction.Activate);
            if (rejection != MergeRejection.None)
                return rejection;
            return rules.Pieces[state.Cells[cell]].Kind == PieceKind.Emitter
                ? MergeRejection.None
                : MergeRejection.NotEmitter;
        }

        /// <summary>收取资源的准入：格子允许激活，棋子是资源棋子。</summary>
        internal static MergeRejection CheckResource(MergeRules rules, IMergeQuery state, int cell)
        {
            var rejection = CheckPiece(rules, state, cell, CellAction.Activate);
            if (rejection != MergeRejection.None)
                return rejection;
            return rules.Pieces[state.Cells[cell]].Kind == PieceKind.Resource
                ? MergeRejection.None
                : MergeRejection.NotResource;
        }

        /// <summary>出售、删除的准入：格子允许处置，棋子的处置方式是 <paramref name="disposal"/>。</summary>
        internal static MergeRejection CheckDispose(MergeRules rules, IMergeQuery state, int cell, PieceDisposal disposal)
        {
            var rejection = CheckPiece(rules, state, cell, CellAction.Dispose);
            if (rejection != MergeRejection.None)
                return rejection;
            return rules.Pieces[state.Cells[cell]].Disposal == disposal
                ? MergeRejection.None
                : MergeRejection.CannotDispose;
        }

        /// <summary>拖拽源格的准入：格上有棋子，格子允许拖起和移动。</summary>
        internal static MergeRejection CheckDragSource(MergeRules rules, IMergeQuery state, int cell)
        {
            if ((uint)cell >= (uint)state.Cells.Count)
                return MergeRejection.CellOutOfBounds;
            if (state.Cells[cell] == 0)
                return MergeRejection.EmptySource;
            var cellState = state.States[cell];
            return Allows(rules, cellState, CellAction.Drag) && Allows(rules, cellState, CellAction.Move)
                ? MergeRejection.None
                : MergeRejection.SourceLocked;
        }

        /// <summary>拖拽的准入：两格都在棋盘内且不同，源格可拖起且不是道具棋子，目标格允许作为目标。之后按移动 → 合成 → 交换判定。</summary>
        internal static MergeRejection CheckDrag(MergeRules rules, IMergeQuery state, int source, int target)
        {
            int count = state.Cells.Count;
            if ((uint)source >= (uint)count || (uint)target >= (uint)count)
                return MergeRejection.CellOutOfBounds;
            if (source == target)
                return MergeRejection.SameCell;
            var rejection = CheckDragSource(rules, state, source);
            if (rejection != MergeRejection.None)
                return rejection;
            if (rules.Pieces[state.Cells[source]].Kind == PieceKind.Tool)
                return MergeRejection.ToolNotMovable;
            return Allows(rules, state.States[target], CellAction.Target)
                ? MergeRejection.None
                : MergeRejection.TargetLocked;
        }

        /// <summary>两格都有棋子且已通过拖拽准入时，这次拖拽是否合成：两格都允许合成，两个棋子同链同级且不是链顶。</summary>
        internal static bool Merges(MergeRules rules, IMergeQuery state, int source, int target)
        {
            var piece = rules.Pieces[state.Cells[source]];
            var other = rules.Pieces[state.Cells[target]];
            return Allows(rules, state.States[source], CellAction.Merge) &&
                   Allows(rules, state.States[target], CellAction.Merge) && piece.MergeResultId != 0 &&
                   piece.ChainId == other.ChainId && piece.Level == other.Level;
        }

        /// <summary>新棋子能否落在这一格：只有空格可以。</summary>
        internal static bool IsEmpty(IMergeQuery state, int cell) => state.States[cell] == CellState.Empty;

        /// <summary>行优先第一个空格（下标最小）；没有空格返回 -1。</summary>
        internal static int FirstEmpty(IMergeQuery state)
        {
            for (int cell = 0; cell < state.States.Count; cell++)
            {
                if (IsEmpty(state, cell))
                    return cell;
            }
            return -1;
        }

        /// <summary>离 <paramref name="origin"/> 曼哈顿距离最近的空格，同距离先比 X 再比 Y；没有空格返回 -1。</summary>
        internal static int NearestEmpty(IMergeQuery state, int origin)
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
