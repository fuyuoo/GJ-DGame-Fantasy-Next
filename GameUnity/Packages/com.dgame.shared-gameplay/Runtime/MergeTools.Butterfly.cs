using System;
using System.Collections.Generic;
using System.Linq;

namespace DGame.SharedGameplay
{
    /// <summary>蝴蝶的跨级上限条目：目标等级不小于 <see cref="MinLevel"/> 时，材料最多比目标低 <see cref="MaxGap"/> 级。</summary>
    public readonly struct ToolLevelGap
    {
        public int MinLevel { get; }
        public int MaxGap { get; }

        public ToolLevelGap(int minLevel, int maxGap)
        {
            MinLevel = minLevel;
            MaxGap = maxGap;
        }
    }

    /// <summary>棋盘上的一格，列、行从 0 起。</summary>
    public readonly struct BoardPoint
    {
        public int X { get; }
        public int Y { get; }

        public BoardPoint(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    /// <summary>道具棋子配置表的蝴蝶字段（spec #607），对应表里以 Butterfly 开头的列（属性名去掉前缀）。格距都是列差加行差。</summary>
    public sealed class MergeButterflySettings
    {
        /// <summary>蝴蝶发夹的棋子 ID，0 为没有。</summary>
        public int PieceId { get; }
        /// <summary>跨级上限，按目标等级下限从大到小排，取第一条符合的；最后一条下限为 1。</summary>
        public IReadOnlyList<ToolLevelGap> LevelGaps { get; }
        /// <summary>双蝶最多补几件。</summary>
        public int TwinFills { get; }
        /// <summary>双蝶落点参考格，第 n 件材料优先选离第 n 个近的。</summary>
        public IReadOnlyList<BoardPoint> TwinAnchors { get; }
        /// <summary>双蝶落点分散：离已选材料不到这么远时扣分。</summary>
        public int SpreadDistance { get; }
        /// <summary>双蝶落点分散：比分散距离每近一格，等于离参考格远这么多格。</summary>
        public int SpreadWeight { get; }
        /// <summary>蝶加造型机的区域评分：补件、卷入件数、总价值的权重。</summary>
        public int WindFillWeight { get; }
        public int WindSweptWeight { get; }
        public int WindValueWeight { get; }

        public MergeButterflySettings(int pieceId, IReadOnlyList<ToolLevelGap> levelGaps, int twinFills,
            IReadOnlyList<BoardPoint> twinAnchors, int spreadDistance, int spreadWeight, int windFillWeight, int windSweptWeight,
            int windValueWeight)
        {
            PieceId = pieceId;
            LevelGaps = levelGaps;
            TwinFills = twinFills;
            TwinAnchors = twinAnchors;
            SpreadDistance = spreadDistance;
            SpreadWeight = spreadWeight;
            WindFillWeight = windFillWeight;
            WindSweptWeight = windSweptWeight;
            WindValueWeight = windValueWeight;
        }
    }

    /// <summary>蝴蝶补上的一件，字段含义同 <see cref="MergeEventKind.ButterflyFilled"/>。</summary>
    public readonly struct MergeToolFill
    {
        /// <summary>材料所在的格；蝶加造型机为区域中心格。</summary>
        public int Source { get; }
        /// <summary>补上的棋子落在哪一格，进临时奖励仓时为 -1。</summary>
        public int Target { get; }
        /// <summary>补上的棋子 ID。</summary>
        public int PieceId { get; }
        /// <summary>缺这一件的订单。</summary>
        public int OrderId { get; }

        internal MergeToolFill(int source, int target, int pieceId, int orderId)
        {
            Source = source;
            Target = target;
            PieceId = pieceId;
            OrderId = orderId;
        }
    }

    public static partial class MergeTools
    {
        /// <summary>
        /// 预览蝴蝶，参数同 <see cref="MergeCommand.UseButterfly"/>；只读，拖动时可以反复调用。
        /// 参数不合法时拒绝 <see cref="MergeRejection.CellOutOfBounds"/>、<see cref="MergeRejection.ToolNoEffect"/> 或
        /// <see cref="MergeRejection.OrderNotFound"/>；参数合法但补不上时，原因是 <c>ToolNo…</c> 四种之一。
        /// </summary>
        public static MergeToolPlan PlanButterfly(MergeRules rules, IMergeQuery state, int source, int target,
            int orderId = MergeCommand.AnyOrder)
        {
            uint count = (uint)state.Cells.Count;
            if ((uint)source >= count || (uint)target >= count)
                return Refuse(MergeToolEffect.Butterfly, MergeRejection.CellOutOfBounds);
            var effect = ButterflyEffect(rules.Tools, state, source, target);
            if (effect == null || orderId != MergeCommand.AnyOrder && target != source)
                return Refuse(effect ?? MergeToolEffect.Butterfly, MergeRejection.ToolNoEffect);
            if (orderId != MergeCommand.AnyOrder && MergeOrders.IndexOf(rules, state, orderId) < 0)
                return Refuse(effect.Value, MergeRejection.OrderNotFound);

            var reservation = MergeOrders.Reserve(rules, state);
            if (reservation.Missing.Count == 0)
                return Refuse(effect.Value, MergeRejection.ToolNoMissing);
            var orders = MissingByOrder(rules, state, reservation.Missing, orderId);
            if (effect == MergeToolEffect.ButterflyWind)
                return PlanButterflyWind(rules, state, source, target, orders, reservation.Cells);

            var materials = Materials(rules, state, reservation.Cells);
            if (effect == MergeToolEffect.ButterflyMagnet)
                return PlanButterflyMagnet(rules, state, target, orders, materials);
            if (effect == MergeToolEffect.Butterfly && target != source)
                materials.RemoveAll(cell => cell != target);
            var fills = PlanFills(rules, state, orders, materials, effect == MergeToolEffect.TwinButterfly);
            return new MergeToolPlan(effect.Value, fills.Count > 0 ? MergeRejection.None : MergeRejection.ToolNoMaterial, null,
                fills: fills);

            static MergeToolPlan Refuse(MergeToolEffect effect, MergeRejection rejection) => new MergeToolPlan(effect, rejection, null);
        }

        /// <summary>
        /// 蝶加造型机：在能放下完整单风范围的中心格里选一块。各块按 <paramref name="orders"/> 的次序收下预算内的整单，
        /// 先比收下的第一张单的名次，再比评分，再比中心格到目标格的格距，最后取下标小的。扣件和落位同造型机。
        /// </summary>
        private static MergeToolPlan PlanButterflyWind(MergeRules rules, IMergeQuery state, int source, int target,
            List<List<MergeMissingPiece>> orders, IReadOnlyList<int> reserved)
        {
            var tools = rules.Tools;
            int radius = tools.WindRadius;
            var costs = orders.ConvertAll(order => order.Sum(item => Value(rules.Pieces[item.PieceId].Level)));
            int center = -1;
            int bestRank = 0;
            int bestSteps = 0;
            long bestScore = 0;
            long bestCost = 0;
            MergeToolArea bestArea = default;
            WindSweep bestSweep = default;
            List<MergeMissingPiece> bestItems = null;
            for (int y = radius; y < state.Height - radius; y++)
            {
                for (int x = radius; x < state.Width - radius; x++)
                {
                    int cell = y * state.Width + x;
                    var area = new MergeToolArea(state.Width, state.Height, cell, radius, radius);
                    var sweep = Sweep(rules, state.Width, state.Cells, state.States, area, reserved);
                    long budget = Budget(tools, sweep.Total);
                    long cost = 0;
                    int rank = -1;
                    var items = new List<MergeMissingPiece>();
                    for (int i = 0; i < orders.Count; i++)
                    {
                        if (cost + costs[i] > budget)
                            continue;
                        if (rank < 0)
                            rank = i;
                        cost += costs[i];
                        items.AddRange(orders[i]);
                    }
                    if (rank < 0)
                        continue;

                    long score = checked((long)items.Count * tools.Butterfly.WindFillWeight +
                        (long)sweep.Cells.Count * tools.Butterfly.WindSweptWeight + (long)sweep.Total * tools.Butterfly.WindValueWeight);
                    int steps = Steps(cell, target, state.Width);
                    bool better = center < 0 || (rank != bestRank ? rank < bestRank
                        : score != bestScore ? score > bestScore : steps < bestSteps);
                    if (!better)
                        continue;
                    center = cell;
                    bestRank = rank;
                    bestSteps = steps;
                    bestScore = score;
                    bestCost = cost;
                    bestArea = area;
                    bestSweep = sweep;
                    bestItems = items;
                }
            }
            if (center < 0)
                return new MergeToolPlan(MergeToolEffect.ButterflyWind, MergeRejection.ToolNoWindArea, null);

            var wind = SettleWind(tools, bestArea, bestSweep, bestItems.ConvertAll(item => item.PieceId), bestCost, state.Cells);
            // 落点同 ApplyWind：先放被扣的格子，再放用掉道具之后的第一个空格。
            var states = state.States.ToArray();
            states[source] = CellState.Empty;
            states[target] = CellState.Empty;
            var fills = new List<MergeToolFill>();
            foreach (var item in bestItems)
            {
                int landing = fills.Count < wind.SpentCells.Count ? wind.SpentCells[fills.Count] : Array.IndexOf(states, CellState.Empty);
                if (landing >= 0)
                    states[landing] = CellState.Normal;
                fills.Add(new MergeToolFill(center, landing, item.PieceId, item.OrderId));
            }
            return new MergeToolPlan(MergeToolEffect.ButterflyWind, MergeRejection.None, wind, fills: fills);
        }

        /// <summary>
        /// 蝶加磁铁：第一张恰好缺一件普通产品、且有 4 件低三级同款的订单。取离目标格最近的 4 件，两两合成、再合成一次，
        /// 都合进最近的一格，最后由蝴蝶升成缺的那件。
        /// </summary>
        private static MergeToolPlan PlanButterflyMagnet(MergeRules rules, IMergeQuery state, int target,
            List<List<MergeMissingPiece>> orders, List<int> materials)
        {
            foreach (var missing in orders)
            {
                if (missing.Count != 1 || rules.Pieces[missing[0].PieceId].Kind != PieceKind.Product)
                    continue;
                int second = rules.LowerLevelOf(missing[0].PieceId);
                int first = second == 0 ? 0 : rules.LowerLevelOf(second);
                int low = first == 0 ? 0 : rules.LowerLevelOf(first);
                if (low == 0)
                    continue;
                var nearest = materials.Where(cell => state.Cells[cell] == low)
                    .OrderBy(cell => Steps(cell, target, state.Width)).Take(4).ToArray();
                if (nearest.Length < 4)
                    continue;

                int into = nearest[0];
                var rounds = new IReadOnlyList<MergeToolPair>[]
                {
                    new[] { new MergeToolPair(nearest[3], into, first), new MergeToolPair(nearest[2], nearest[1], first) },
                    new[] { new MergeToolPair(nearest[1], into, second) }
                };
                return new MergeToolPlan(MergeToolEffect.ButterflyMagnet, MergeRejection.None, null, rounds,
                    new[] { new MergeToolFill(into, into, missing[0].PieceId, missing[0].OrderId) });
            }
            return new MergeToolPlan(MergeToolEffect.ButterflyMagnet, MergeRejection.ToolNoMergeMaterial, null);
        }

        /// <summary>
        /// 执行蝴蝶指令：先清空道具的格子，再按 <see cref="PlanButterfly"/> 的结果合成（蝶加磁铁）、卷入（蝶加造型机），最后补上各件。
        /// </summary>
        internal static MergeRejection UseButterfly(MergeRules rules, MergeState state, int source, int target, int orderId,
            List<MergeEvent> events)
        {
            var plan = PlanButterfly(rules, state, source, target, orderId);
            if (!plan.Effective)
                return plan.Rejection;

            events.Add(new MergeEvent(MergeEventKind.ToolUsed, source, target, state.Pieces[source], (int)plan.Effect));
            state.Put(source, 0, CellState.Empty);
            if (plan.Effect != MergeToolEffect.Butterfly)
            {
                events.Add(new MergeEvent(MergeEventKind.SecondToolUsed, target, target, state.Pieces[target], 0));
                state.Put(target, 0, CellState.Empty);
            }
            ApplyRounds(state, plan.Rounds, events);
            if (plan.Wind != null)
                ApplySweep(state, plan.Wind, events);
            foreach (var fill in plan.Fills)
            {
                PutProduct(state, fill.Target, fill.PieceId);
                events.Add(new MergeEvent(MergeEventKind.ButterflyFilled, fill.Source, fill.Target, fill.PieceId, fill.OrderId));
            }
            return MergeRejection.None;
        }

        /// <summary>源格和目标格上的棋子决定效果；源格不是普通格上的道具，或两件里没有发夹时为 null。</summary>
        private static MergeToolEffect? ButterflyEffect(MergeToolSettings tools, IMergeQuery state, int source, int target)
        {
            int butterfly = tools.Butterfly.PieceId;
            bool onButterfly = source != target && Holds(state, target, butterfly);
            if (Holds(state, source, butterfly))
            {
                return onButterfly ? MergeToolEffect.TwinButterfly
                    : Holds(state, target, tools.MagnetPieceId) ? MergeToolEffect.ButterflyMagnet
                    : Holds(state, target, tools.StylerPieceId) ? MergeToolEffect.ButterflyWind
                    : MergeToolEffect.Butterfly;
            }
            if (!onButterfly)
                return null;
            return Holds(state, source, tools.MagnetPieceId) ? MergeToolEffect.ButterflyMagnet
                : Holds(state, source, tools.StylerPieceId) ? MergeToolEffect.ButterflyWind
                : (MergeToolEffect?)null;
        }

        /// <summary>
        /// 选单：按订单分组的缺件，全部需求（含已备齐的）里最高等级高的订单在前，同级保持在场顺序。
        /// <paramref name="orderId"/> 不是 <see cref="MergeCommand.AnyOrder"/> 时只留那一张。
        /// </summary>
        private static List<List<MergeMissingPiece>> MissingByOrder(MergeRules rules, IMergeQuery state,
            IReadOnlyList<MergeMissingPiece> missing, int orderId) =>
            missing.Where(item => orderId == MergeCommand.AnyOrder || item.OrderId == orderId)
                .GroupBy(item => item.OrderId)
                .OrderByDescending(order => MergeOrders.Needs(rules, state, order.Key).Max(need => rules.Pieces[need.PieceId].Level))
                .Select(order => order.ToList())
                .ToList();

        /// <summary>可用材料：普通格上没留给订单的普通产品，按 X、再按 Y。</summary>
        private static List<int> Materials(MergeRules rules, IMergeQuery state, IReadOnlyList<int> reserved)
        {
            var cells = new List<int>();
            for (int x = 0; x < state.Width; x++)
            {
                for (int y = 0; y < state.Height; y++)
                {
                    int cell = y * state.Width + x;
                    if (state.States[cell] == CellState.Normal && rules.Pieces[state.Cells[cell]].Kind == PieceKind.Product &&
                        !reserved.Contains(cell))
                        cells.Add(cell);
                }
            }
            return cells;
        }

        /// <summary>
        /// 单蝶、双蝶补哪几件：逐张试，剩余名额放不下的跳过；一张单里按目标等级从低到高找材料，有一件找不到就整单放弃，
        /// 占用的材料还给后面的订单。
        /// </summary>
        private static List<MergeToolFill> PlanFills(MergeRules rules, IMergeQuery state, List<List<MergeMissingPiece>> orders,
            List<int> materials, bool twin)
        {
            int limit = twin ? rules.Tools.Butterfly.TwinFills : 1;
            var fills = new List<MergeToolFill>();
            foreach (var missing in orders)
            {
                int start = fills.Count;
                if (missing.Count > limit - start)
                    continue;
                foreach (var item in missing.OrderBy(item => rules.Pieces[item.PieceId].Level))
                {
                    int cell = FindMaterial(rules, state, item.PieceId, materials, fills, twin);
                    if (cell < 0)
                    {
                        fills.RemoveRange(start, fills.Count - start);
                        break;
                    }
                    fills.Add(new MergeToolFill(cell, cell, item.PieceId, item.OrderId));
                }
            }
            return fills;
        }

        /// <summary>
        /// 给 <paramref name="goalId"/> 找材料：跨级上限内、有可用材料的最低一级。单蝶取次序第一件；双蝶取落点代价最小的，
        /// 同值取次序在前的。没有返回 -1。
        /// </summary>
        private static int FindMaterial(MergeRules rules, IMergeQuery state, int goalId, List<int> materials,
            List<MergeToolFill> fills, bool twin)
        {
            var goal = rules.Pieces[goalId];
            if (goal.Kind != PieceKind.Product)
                return -1;

            int gap = rules.Tools.Butterfly.LevelGaps.First(item => goal.Level >= item.MinLevel).MaxGap;
            int best = -1;
            // 一直找到最低一级，低等级的结果覆盖高等级的。
            for (int lower = rules.LowerLevelOf(goalId); lower != 0 && gap > 0; lower = rules.LowerLevelOf(lower), gap--)
            {
                int found = -1;
                long least = 0;
                foreach (int cell in materials)
                {
                    if (state.Cells[cell] != lower || fills.Exists(fill => fill.Source == cell))
                        continue;
                    long cost = twin ? TwinCost(rules, state.Width, cell, fills) : 0;
                    if (found >= 0 && cost >= least)
                        continue;
                    found = cell;
                    least = cost;
                }
                if (found >= 0)
                    best = found;
            }
            return best;
        }

        /// <summary>双蝶的落点代价：到这一件的参考格的格距，加上离每个已选材料比分散距离近多少格乘权重。</summary>
        private static long TwinCost(MergeRules rules, int width, int cell, List<MergeToolFill> fills)
        {
            var butterfly = rules.Tools.Butterfly;
            var anchor = butterfly.TwinAnchors[fills.Count];
            long cost = Steps(cell, anchor.Y * width + anchor.X, width);
            foreach (var fill in fills)
                cost += (long)Math.Max(0, butterfly.SpreadDistance - Steps(fill.Source, cell, width)) * butterfly.SpreadWeight;
            return cost;
        }

        /// <summary>蝴蝶用的格距：列差加行差。造型机、磁铁排先后用的是 <see cref="Distance"/>。</summary>
        private static int Steps(int a, int b, int width) =>
            Math.Abs(a % width - b % width) + Math.Abs(a / width - b / width);
    }
}
