using System;
using System.Collections.Generic;
using System.Linq;

namespace DGame.SharedGameplay
{
    /// <summary>道具生效的效果种类，<see cref="MergeEvent.ToolEffect"/> 的取值。</summary>
    public enum MergeToolEffect
    {
        /// <summary>单风：一台造型机。</summary>
        Wind = 1,
        /// <summary>双风：两台造型机叠放。</summary>
        TwinWind = 2,
        /// <summary>单磁铁。</summary>
        Magnet = 3,
        /// <summary>双磁铁：两枚磁铁叠放。</summary>
        TwinMagnet = 4,
        /// <summary>磁力龙卷：磁铁与造型机叠放。</summary>
        MagnetStorm = 5,
        /// <summary>单蝶：一只蝴蝶发夹。</summary>
        Butterfly = 6,
        /// <summary>双蝶：两只蝴蝶发夹叠放。</summary>
        TwinButterfly = 7,
        /// <summary>蝶加造型机。</summary>
        ButterflyWind = 8,
        /// <summary>蝶加磁铁。</summary>
        ButterflyMagnet = 9
    }

    /// <summary>道具棋子配置表（单行）的规则字段。距离单位为格；表现字段只在客户端，不进共享核心。</summary>
    public sealed class MergeToolSettings
    {
        /// <summary>星风造型机的棋子 ID，0 为没有。</summary>
        public int StylerPieceId { get; }
        /// <summary>爱心磁铁的棋子 ID，0 为没有。</summary>
        public int MagnetPieceId { get; }
        /// <summary>单风半径：落点格上下左右各这么多格。</summary>
        public int WindRadius { get; }
        /// <summary>双风横向半径：中心左右各这么多列。</summary>
        public int TwinWindColumns { get; }
        /// <summary>双风纵向半径：中心上下各这么多行。</summary>
        public int TwinWindRows { get; }
        /// <summary>高于这个等级的棋子不吸入。</summary>
        public int SweepMaxLevel { get; }
        /// <summary>价值系数的分子：产出预算 = 吸入总价值 × 分子 / 分母，整场只向上取整一次。</summary>
        public int ValueNumerator { get; }
        public int ValueDenominator { get; }
        public MergeButterflySettings Butterfly { get; }

        public MergeToolSettings(int stylerPieceId, int magnetPieceId, int windRadius, int twinWindColumns, int twinWindRows,
            int sweepMaxLevel, int valueNumerator, int valueDenominator, MergeButterflySettings butterfly)
        {
            Butterfly = butterfly;
            StylerPieceId = stylerPieceId;
            MagnetPieceId = magnetPieceId;
            WindRadius = windRadius;
            TwinWindColumns = twinWindColumns;
            TwinWindRows = twinWindRows;
            SweepMaxLevel = sweepMaxLevel;
            ValueNumerator = valueNumerator;
            ValueDenominator = valueDenominator;
        }
    }

    /// <summary>造型机的作用范围，含四边，出棋盘的部分已裁掉。</summary>
    public readonly struct MergeToolArea
    {
        public int Left { get; }
        public int Top { get; }
        public int Right { get; }
        public int Bottom { get; }

        /// <param name="width">棋盘列数。</param>
        /// <param name="height">棋盘行数。</param>
        /// <param name="center">中心格。</param>
        /// <param name="columns">中心左右各这么多列。</param>
        /// <param name="rows">中心上下各这么多行。</param>
        public MergeToolArea(int width, int height, int center, int columns, int rows)
        {
            int x = center % width;
            int y = center / width;
            Left = x - Math.Min(columns, x);
            Top = y - Math.Min(rows, y);
            Right = x + Math.Min(columns, width - 1 - x);
            Bottom = y + Math.Min(rows, height - 1 - y);
        }
    }

    /// <summary>造型机结算的结果。没有效果时也给出范围和卷入的格子。</summary>
    public sealed class MergeWindPlan
    {
        public MergeToolArea Area { get; }
        /// <summary>卷入的格子，下标升序。</summary>
        public IReadOnlyList<int> SweptCells { get; }
        /// <summary>其中被扣掉棋子的格子，下标升序；其余棋子留在原格。</summary>
        public IReadOnlyList<int> SpentCells { get; }
        /// <summary>产出的棋子 ID，按产出先后。</summary>
        public IReadOnlyList<int> Products { get; }
        /// <summary>产出的总价值，1 级棋子为 1，每高一级翻倍。</summary>
        public long ProductValue { get; }
        /// <summary>产物里至少有一件不能与被扣的同 ID 棋子逐件抵消。</summary>
        public bool Effective { get; }

        internal MergeWindPlan(MergeToolArea area, IReadOnlyList<int> sweptCells, IReadOnlyList<int> spentCells,
            IReadOnlyList<int> products, long productValue, bool effective)
        {
            Area = area;
            SweptCells = sweptCells;
            SpentCells = spentCells;
            Products = products;
            ProductValue = productValue;
            Effective = effective;
        }
    }

    /// <summary>磁铁吸合的一对：<see cref="Source"/> 的棋子合进 <see cref="Target"/>，得到 <see cref="Result"/>。</summary>
    public readonly struct MergeToolPair
    {
        public int Source { get; }
        public int Target { get; }
        /// <summary>合成结果的棋子 ID。</summary>
        public int Result { get; }

        internal MergeToolPair(int source, int target, int result)
        {
            Source = source;
            Target = target;
            Result = result;
        }
    }

    /// <summary>道具用下去会发生什么。预览查询和指令执行用同一份结果。</summary>
    public sealed class MergeToolPlan
    {
        public MergeToolEffect Effect { get; }
        /// <summary>同一状态提交对应指令的拒绝原因；<see cref="MergeRejection.None"/> 为有效。</summary>
        public MergeRejection Rejection { get; }
        public bool Effective => Rejection == MergeRejection.None;
        /// <summary>
        /// 磁铁逐轮吸合的各对，同一轮同时合成，按合成目标离落点由近到远排列；没有可配对的或不是磁铁时为空。
        /// 第一轮各对的格子就是当前棋盘上被吸合的棋子。蝶加磁铁是两轮共三对，最后一对的结果再由 <see cref="Fills"/> 升一级。
        /// </summary>
        public IReadOnlyList<IReadOnlyList<MergeToolPair>> Rounds { get; }
        /// <summary>
        /// 造型机结算的结果，磁力龙卷的是吸合之后的结算；其他效果、没有合适区域的蝶加造型机，以及格子不对（越界、格上不是要用的道具）时为 null。
        /// 磁力龙卷只要有吸合就有效，此时这里的 <see cref="MergeWindPlan.Effective"/> 可能为 false，结算照样执行。
        /// 蝶加造型机的产物就是 <see cref="Fills"/> 的各件，落点和订单在那里。
        /// </summary>
        public MergeWindPlan Wind { get; }
        /// <summary>蝴蝶补上的各件，按补上的先后；没有效果或不是蝴蝶时为空。</summary>
        public IReadOnlyList<MergeToolFill> Fills { get; }

        internal MergeToolPlan(MergeToolEffect effect, MergeRejection rejection, MergeWindPlan wind,
            IReadOnlyList<IReadOnlyList<MergeToolPair>> rounds = null, IReadOnlyList<MergeToolFill> fills = null)
        {
            Fills = fills ?? Array.Empty<MergeToolFill>();
            Effect = effect;
            Rejection = rejection;
            Wind = wind;
            Rounds = rounds ?? Array.Empty<IReadOnlyList<MergeToolPair>>();
        }
    }

    /// <summary>道具棋子的规则：只读的预览查询，以及用同一份结果执行的指令。只有普通格上的道具能用，只有普通格上的普通产品受影响。</summary>
    public static partial class MergeTools
    {
        /// <summary>
        /// 预览造型机，参数同 <see cref="MergeCommand.UseStyler"/>；只读，拖动时可以反复调用。
        /// </summary>
        public static MergeToolPlan PlanStyler(MergeRules rules, IMergeQuery state, int source, int target,
            int other = MergeCommand.NoOtherStyler)
        {
            bool twin = other != MergeCommand.NoOtherStyler;
            var effect = twin ? MergeToolEffect.TwinWind : MergeToolEffect.Wind;
            uint count = (uint)state.Cells.Count;
            if ((uint)source >= count || (uint)target >= count || twin && (uint)other >= count)
                return new MergeToolPlan(effect, MergeRejection.CellOutOfBounds, null);
            int styler = rules.Tools.StylerPieceId;
            if (!Holds(state, source, styler) || twin && (other == source || !Holds(state, other, styler)))
                return new MergeToolPlan(effect, MergeRejection.ToolNoEffect, null);

            var wind = PlanWind(rules, state, state.Cells, state.States, target, twin);
            return new MergeToolPlan(effect, wind.Effective ? MergeRejection.None : MergeRejection.ToolNoEffect, wind);
        }

        /// <summary>单风（<paramref name="twin"/> 为真时双风）以 <paramref name="center"/> 格为中心的作用范围。</summary>
        public static MergeToolArea WindArea(MergeRules rules, int center, bool twin)
        {
            var tools = rules.Tools;
            return new MergeToolArea(rules.Width, rules.Height, center, twin ? tools.TwinWindColumns : tools.WindRadius,
                twin ? tools.TwinWindRows : tools.WindRadius);
        }

        /// <summary>执行造型机指令：先清空道具的格子，再按 <see cref="PlanStyler"/> 的结果结算。</summary>
        internal static MergeRejection UseStyler(MergeRules rules, MergeState state, int source, int target, int other,
            List<MergeEvent> events)
        {
            var plan = PlanStyler(rules, state, source, target, other);
            if (!plan.Effective)
                return plan.Rejection;

            int styler = rules.Tools.StylerPieceId;
            state.Put(source, 0, CellState.Empty);
            events.Add(new MergeEvent(MergeEventKind.ToolUsed, source, target, styler, (int)plan.Effect));
            if (other != MergeCommand.NoOtherStyler)
            {
                state.Put(other, 0, CellState.Empty);
                events.Add(new MergeEvent(MergeEventKind.SecondToolUsed, other, target, styler, 0));
            }
            ApplyWind(state, plan.Wind, events);
            return MergeRejection.None;
        }

        /// <summary>
        /// 预览磁铁，参数同 <see cref="MergeCommand.UseMagnet"/>；只读，拖动时可以反复调用。
        /// </summary>
        public static MergeToolPlan PlanMagnet(MergeRules rules, IMergeQuery state, int source, int target)
        {
            uint count = (uint)state.Cells.Count;
            if ((uint)source >= count || (uint)target >= count)
                return new MergeToolPlan(MergeToolEffect.Magnet, MergeRejection.CellOutOfBounds, null);
            int styler = rules.Tools.StylerPieceId;
            int magnet = rules.Tools.MagnetPieceId;
            bool onMagnet = Holds(state, target, magnet);
            bool storm = Holds(state, source, styler) && onMagnet || Holds(state, source, magnet) && Holds(state, target, styler);
            var effect = storm ? MergeToolEffect.MagnetStorm : onMagnet ? MergeToolEffect.TwinMagnet : MergeToolEffect.Magnet;
            if (source == target || state.States[target] != CellState.Normal || !storm && !Holds(state, source, magnet))
                return new MergeToolPlan(effect, MergeRejection.ToolNoEffect, null);

            var cells = state.Cells.ToArray();
            var states = state.States.ToArray();
            cells[source] = 0;
            states[source] = CellState.Empty;
            if (effect != MergeToolEffect.Magnet)
            {
                cells[target] = 0;
                states[target] = CellState.Empty;
            }
            var rounds = PlanRounds(rules, state, cells, states, target, effect, out var cellOrder);
            var wind = storm ? PlanWind(rules, state, cells, states, cells.Length / 2, twin: true, cellOrder) : null;
            bool effective = rounds.Count > 0 || wind != null && wind.Effective;
            return new MergeToolPlan(effect, effective ? MergeRejection.None : MergeRejection.ToolNoEffect, wind, rounds);
        }

        /// <summary>执行磁铁指令：先清空道具的格子，再按 <see cref="PlanMagnet"/> 的结果逐轮合成，磁力龙卷接着结算。</summary>
        internal static MergeRejection UseMagnet(MergeRules rules, MergeState state, int source, int target, List<MergeEvent> events)
        {
            var plan = PlanMagnet(rules, state, source, target);
            if (!plan.Effective)
                return plan.Rejection;

            events.Add(new MergeEvent(MergeEventKind.ToolUsed, source, target, state.Pieces[source], (int)plan.Effect));
            state.Put(source, 0, CellState.Empty);
            if (plan.Effect != MergeToolEffect.Magnet)
            {
                events.Add(new MergeEvent(MergeEventKind.SecondToolUsed, target, target, state.Pieces[target], 0));
                state.Put(target, 0, CellState.Empty);
            }
            ApplyRounds(state, plan.Rounds, events);
            if (plan.Wind != null)
                ApplyWind(state, plan.Wind, events);
            return MergeRejection.None;
        }

        /// <summary>逐轮落实道具合成，每对一条事件。道具的格子须已清空。</summary>
        private static void ApplyRounds(MergeState state, IReadOnlyList<IReadOnlyList<MergeToolPair>> rounds, List<MergeEvent> events)
        {
            for (int round = 0; round < rounds.Count; round++)
            {
                foreach (var pair in rounds[round])
                {
                    state.Put(pair.Source, 0, CellState.Empty);
                    state.Put(pair.Target, pair.Result, CellState.Normal);
                    events.Add(new MergeEvent(MergeEventKind.ToolMerged, pair.Source, pair.Target, pair.Result, round + 1));
                }
            }
        }

        /// <summary>
        /// 逐轮配对，直接在虚拟棋盘 <paramref name="cells"/>、<paramref name="states"/> 上推演，结束时它们是吸合后的棋盘。
        /// 每轮先重新算订单保留，再把同款两两配对；磁力龙卷只合一轮，其余合到没有可配对的为止。
        /// </summary>
        /// <param name="cellOrder">
        /// 之后算订单保留时取格子的先后：最后一轮保留的格子在前，免得新合出的同款把它们挤出订单。
        /// </param>
        private static List<IReadOnlyList<MergeToolPair>> PlanRounds(MergeRules rules, IMergeQuery state, int[] cells,
            CellState[] states, int target, MergeToolEffect effect, out List<int> cellOrder)
        {
            bool single = effect == MergeToolEffect.Magnet;
            var rounds = new List<IReadOnlyList<MergeToolPair>>();
            cellOrder = null;
            // 单磁铁这一轮能吸的格子：第一轮是目标的同款，之后是上一轮的产物。
            var batch = single ? Enumerable.Range(0, cells.Length).Where(cell => cells[cell] == cells[target]).ToList() : null;
            do
            {
                var reserved = MergeOrders.Reserve(rules, state, cells, states, cellOrder).Cells;
                if (single && rounds.Count == 0 && reserved.Contains(target))
                    break;
                cellOrder = ReservedFirst(reserved, state.Width, state.Height);

                // 按棋子分组，组的先后是格子下标首次出现的先后。
                var groups = new List<List<int>>();
                for (int cell = 0; cell < cells.Length; cell++)
                {
                    if (states[cell] != CellState.Normal || batch != null && !batch.Contains(cell) || reserved.Contains(cell))
                        continue;
                    var piece = rules.Pieces[cells[cell]];
                    if (piece.Kind != PieceKind.Product || piece.MergeResultId == 0)
                        continue;
                    var group = groups.Find(same => cells[same[0]] == piece.Id);
                    if (group == null)
                        groups.Add(group = new List<int>());
                    group.Add(cell);
                }

                var pairs = new List<MergeToolPair>();
                foreach (var group in groups)
                {
                    int result = rules.Pieces[cells[group[0]]].MergeResultId;
                    SortByDistance(group, target, state.Width);
                    while (group.Count > 1)
                    {
                        int into = group[0];
                        group.RemoveAt(0);
                        // 单磁铁配离落点最远的一件；其余配离合成目标最近的一件，剩下的保持这次排好的先后。
                        if (!single)
                            SortByDistance(group, into, state.Width);
                        int from = single ? group.Count - 1 : 0;
                        pairs.Add(new MergeToolPair(group[from], into, result));
                        cells[group[from]] = 0;
                        states[group[from]] = CellState.Empty;
                        cells[into] = result;
                        group.RemoveAt(from);
                    }
                }
                if (pairs.Count == 0)
                    break;
                rounds.Add(pairs.OrderBy(pair => Distance(pair.Target, target, state.Width)).ToList());
                if (single)
                    batch = pairs.ConvertAll(pair => pair.Target);
            }
            while (effect != MergeToolEffect.MagnetStorm);
            return rounds;
        }

        /// <summary>全部格子：先是保留的，再按 X、再按 Y。</summary>
        private static List<int> ReservedFirst(IReadOnlyList<int> reserved, int width, int height)
        {
            var order = new List<int>(width * height);
            order.AddRange(reserved);
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    int cell = y * width + x;
                    if (!reserved.Contains(cell))
                        order.Add(cell);
                }
            }
            return order;
        }

        /// <summary>按到 <paramref name="center"/> 的距离升序排列，距离相同的保持原来的先后（<see cref="List{T}.Sort()"/> 不保证）。</summary>
        private static void SortByDistance(List<int> cells, int center, int width)
        {
            for (int i = 1; i < cells.Count; i++)
            {
                int cell = cells[i];
                int distance = Distance(cell, center, width);
                int at = i;
                for (; at > 0 && Distance(cells[at - 1], center, width) > distance; at--)
                    cells[at] = cells[at - 1];
                cells[at] = cell;
            }
        }

        /// <summary>两格的距离：列差、行差的平方和。</summary>
        private static int Distance(int a, int b, int width)
        {
            int columns = a % width - b % width;
            int rows = a / width - b / width;
            return columns * columns + rows * rows;
        }

        private static bool Holds(IMergeQuery state, int cell, int pieceId) =>
            state.Cells[cell] == pieceId && state.States[cell] == CellState.Normal;

        /// <summary>
        /// 造型机结算：在 <paramref name="cells"/>、<paramref name="states"/> 表示的棋盘上（可以是推演中的虚拟棋盘）算出
        /// 卷入、产物和扣件。订单保留按整盘计算，取格先后见 <see cref="MergeOrders.Reserve(MergeRules, IMergeQuery,
        /// IReadOnlyList{int}, IReadOnlyList{CellState}, IReadOnlyList{int})"/>。
        /// </summary>
        internal static MergeWindPlan PlanWind(MergeRules rules, IMergeQuery state, IReadOnlyList<int> cells,
            IReadOnlyList<CellState> states, int center, bool twin, IReadOnlyList<int> cellOrder = null)
        {
            var tools = rules.Tools;
            var area = WindArea(rules, center, twin);
            var reservation = MergeOrders.Reserve(rules, state, cells, states, cellOrder);
            var sweep = Sweep(rules, state.Width, cells, states, area, reservation.Cells);
            var products = Produce(rules, reservation.Missing, Budget(tools, sweep.Total), out long cost);
            return SettleWind(tools, area, sweep, products, cost, cells);
        }

        /// <summary>范围内卷入的格子（下标升序）、各自的价值和总价值。</summary>
        private readonly struct WindSweep
        {
            public readonly List<int> Cells;
            public readonly List<int> Values;
            public readonly int Total;

            public WindSweep(List<int> cells, List<int> values, int total)
            {
                Cells = cells;
                Values = values;
                Total = total;
            }
        }

        /// <summary>找出范围内能卷入的棋子：普通格上没留给订单、等级不超过吸入上限的普通产品。</summary>
        private static WindSweep Sweep(MergeRules rules, int width, IReadOnlyList<int> cells, IReadOnlyList<CellState> states,
            MergeToolArea area, IReadOnlyList<int> reserved)
        {
            var swept = new List<int>();
            var values = new List<int>();
            int total = 0;
            for (int y = area.Top; y <= area.Bottom; y++)
            {
                for (int x = area.Left; x <= area.Right; x++)
                {
                    int cell = y * width + x;
                    if (states[cell] != CellState.Normal)
                        continue;
                    var piece = rules.Pieces[cells[cell]];
                    if (piece.Kind != PieceKind.Product || piece.Level > rules.Tools.SweepMaxLevel || reserved.Contains(cell))
                        continue;
                    int value = checked((int)Value(piece.Level));
                    swept.Add(cell);
                    values.Add(value);
                    total = checked(total + value);
                }
            }
            return new WindSweep(swept, values, total);
        }

        /// <summary>产物定下后选要扣的格子，得出整场结算。<paramref name="cost"/> 是产物的总价值，不能超过预算。</summary>
        private static MergeWindPlan SettleWind(MergeToolSettings tools, MergeToolArea area, WindSweep sweep, List<int> products,
            long cost, IReadOnlyList<int> cells)
        {
            var spent = Spend(tools, sweep.Cells, sweep.Values, sweep.Total, cost);
            return new MergeWindPlan(area, sweep.Cells, spent, products, cost, IsChange(products, spent, cells));
        }

        /// <summary>
        /// 落实造型机结算：清空被扣的格子，第 n 件产物放第 n 个被扣的格子，不够时放行优先第一个空格，再没有进临时奖励仓。
        /// 道具的格子须已清空。<paramref name="state"/> 的棋盘须与算 <paramref name="plan"/> 时的棋盘相同（道具的格子除外）。
        /// </summary>
        internal static void ApplyWind(MergeState state, MergeWindPlan plan, List<MergeEvent> events)
        {
            ApplySweep(state, plan, events);
            for (int i = 0; i < plan.Products.Count; i++)
            {
                int target = i < plan.SpentCells.Count ? plan.SpentCells[i] : MergeCellAccess.FirstEmpty(state);
                PutProduct(state, target, plan.Products[i]);
                events.Add(new MergeEvent(MergeEventKind.ToolProduced, -1, target, plan.Products[i], i));
            }
        }

        /// <summary>产物放到 <paramref name="target"/>，-1 为进临时奖励仓。</summary>
        private static void PutProduct(MergeState state, int target, int pieceId)
        {
            if (target >= 0)
                state.Put(target, pieceId, CellState.Normal);
            else
                state.RewardDepot.Add(pieceId);
        }

        /// <summary>落实卷入：每格一条事件，清空被扣的格子。</summary>
        private static void ApplySweep(MergeState state, MergeWindPlan plan, List<MergeEvent> events)
        {
            int spent = 0;
            foreach (int cell in plan.SweptCells)
            {
                bool away = spent < plan.SpentCells.Count && plan.SpentCells[spent] == cell;
                events.Add(new MergeEvent(MergeEventKind.PieceSwept, cell, cell, state.Pieces[cell], away ? 1 : 0));
                if (!away)
                    continue;
                state.Put(cell, 0, CellState.Empty);
                spent++;
            }
        }

        /// <summary>棋子的价值：2^(等级 − 1)。</summary>
        private static long Value(int level) => 1L << (level - 1);

        /// <summary>价值乘系数，向上取整。</summary>
        private static long Budget(MergeToolSettings tools, long value) =>
            checked(value * tools.ValueNumerator + tools.ValueDenominator - 1) / tools.ValueDenominator;

        /// <summary>按缺件先后给整件；放不下的排到后面，各自从低一级起逐级往低找，放得下就给一件。</summary>
        private static List<int> Produce(MergeRules rules, IReadOnlyList<MergeMissingPiece> missing, long budget, out long cost)
        {
            var products = new List<int>();
            var tooBig = new List<int>();
            long used = 0;
            bool Make(int pieceId)
            {
                long value = Value(rules.Pieces[pieceId].Level);
                if (used + value > budget)
                    return false;
                used += value;
                products.Add(pieceId);
                return true;
            }

            foreach (var item in missing)
            {
                if (!Make(item.PieceId))
                    tooBig.Add(item.PieceId);
            }
            foreach (int pieceId in tooBig)
            {
                int lower = rules.LowerLevelOf(pieceId);
                while (lower != 0 && !Make(lower))
                    lower = rules.LowerLevelOf(lower);
            }
            cost = used;
            return products;
        }

        /// <summary>
        /// 选要扣的格子：价值乘系数不小于 <paramref name="cost"/> 的组合里总价值最小的；同值取件数最少的，再相同取动态规划先得的。
        /// 逐件、总价值从大到小更新，只有件数更少才替换，先后与策划版相同。
        /// </summary>
        private static IReadOnlyList<int> Spend(MergeToolSettings tools, List<int> swept, List<int> values, int total, long cost)
        {
            if (cost == 0)
                return Array.Empty<int>();

            // 乘系数向上取整后够 cost 的最小总价值。答案比它多出的部分小于最大的一件，否则去掉一件仍然够；更大的总价值不用算。
            int least = checked((int)((cost - 1) * tools.ValueDenominator / tools.ValueNumerator)) + 1;
            int largest = 0;
            foreach (int value in values)
                largest = Math.Max(largest, value);
            int limit = (int)Math.Min(total, (long)least + largest - 1);

            // pieces[v]：凑出总价值 v 用的件数，0 为凑不出（v = 0 除外）。taken 每件一行，记这一件更新了哪些总价值，用来倒推组合。
            var pieces = new int[limit + 1];
            int words = limit / 64 + 1;
            var taken = new ulong[words * swept.Count];
            int reached = 0;
            for (int i = 0; i < swept.Count; i++)
            {
                for (int from = Math.Min(reached, limit - values[i]); from >= 0; from--)
                {
                    int to = from + values[i];
                    if (from != 0 && pieces[from] == 0 || pieces[to] != 0 && pieces[to] <= pieces[from] + 1)
                        continue;
                    pieces[to] = pieces[from] + 1;
                    taken[i * words + to / 64] |= 1UL << (to % 64);
                }
                reached = Math.Min(limit, reached + values[i]);
            }

            int left = least;
            while (pieces[left] == 0)
                left++;
            var spent = new int[pieces[left]];
            for (int i = swept.Count - 1, next = spent.Length - 1; next >= 0; i--)
            {
                if ((taken[i * words + left / 64] & 1UL << (left % 64)) == 0)
                    continue;
                spent[next--] = swept[i];
                left -= values[i];
            }
            return spent;
        }

        /// <summary>产物与被扣的棋子逐件抵消后还有剩的产物。</summary>
        private static bool IsChange(List<int> products, IReadOnlyList<int> spent, IReadOnlyList<int> cells)
        {
            var originals = new List<int>(spent.Count);
            foreach (int cell in spent)
                originals.Add(cells[cell]);
            foreach (int product in products)
            {
                if (!originals.Remove(product))
                    return true;
            }
            return false;
        }
    }
}
