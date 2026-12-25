using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 道具示范要用的目标（spec #615「选目标」）：在当前棋盘上挑最值得示范的一处。会得到什么、有没有效果都取 <see cref="MergeTools"/> 的预览，
    /// 与真正使用的结果一致。不引用 Unity。
    /// </summary>
    internal sealed class MergeToolTarget
    {
        /// <summary>目标格：发夹的材料、磁铁要拖到的一件、造型机的落点。</summary>
        public int Cell { get; private set; }

        /// <summary>发夹把 <see cref="Cell"/> 升级成的棋子，其余为 0。</summary>
        public int Result { get; private set; }

        /// <summary>要一起亮的格子：磁铁第一轮会合的同款（含目标格），造型机卷入的棋子；发夹为空。</summary>
        public IReadOnlyList<int> Cells { get; private set; } = Array.Empty<int>();

        /// <summary>造型机在落点上的作用范围，其余为空。</summary>
        public MergeToolArea? Area { get; private set; }

        /// <summary>
        /// 给 <paramref name="cell"/> 上的道具 <paramref name="piece"/> 选目标，没有能用的为空。要把候选的格子都预览一遍，
        /// 棋盘没变时调用方沿用上次的结果。
        /// </summary>
        public static MergeToolTarget Pick(MergeGuideParameters parameters, MergeRules rules, IMergeQuery now, int piece, int cell)
        {
            if (piece == rules.Tools.Butterfly.PieceId)
                return FindButterfly(rules, now, cell);
            var missing = MergeOrders.Reserve(rules, now).Missing;
            return piece == rules.Tools.MagnetPieceId
                ? FindMagnet(parameters, rules, now, cell, missing)
                : FindStyler(parameters, rules, now, cell, missing);
        }

        // 点发夹时自动补的第一件。
        private static MergeToolTarget FindButterfly(MergeRules rules, IMergeQuery now, int cell)
        {
            var plan = MergeTools.PlanButterfly(rules, now, cell, cell);
            return plan.Effective ? new MergeToolTarget { Cell = plan.Fills[0].Source, Result = plan.Fills[0].PieceId } : null;
        }

        // 依次比：连锁过程中能合出订单缺件、与缺件同链且等级更低、合成次数、直线格距与理想距离差多少，再取下标小的。
        private static MergeToolTarget FindMagnet(MergeGuideParameters parameters, MergeRules rules, IMergeQuery now, int cell,
            IReadOnlyList<MergeMissingPiece> missing)
        {
            MergeToolTarget best = null;
            (bool Fills, bool Feeds, int Merges, double Near) bestRank = default;
            for (int target = 0; target < now.Cells.Count; target++)
            {
                if (!IsProduct(rules, now, target))
                    continue;
                var plan = MergeTools.PlanMagnet(rules, now, cell, target);
                if (!plan.Effective)
                    continue;

                var piece = rules.Pieces[now.Cells[target]];
                var rank = (plan.Rounds.Any(round => round.Any(pair => IsMissing(missing, pair.Result))),
                    missing.Any(item => rules.Pieces[item.PieceId] is var goal && goal.ChainId == piece.ChainId && goal.Level > piece.Level),
                    plan.Rounds.Sum(round => round.Count),
                    -Math.Abs(Distance(cell, target, now.Width) - parameters.MagnetDemoDistance));
                if (best != null && rank.CompareTo(bestRank) <= 0)
                    continue;
                best = new MergeToolTarget { Cell = target, Cells = plan.Rounds[0].SelectMany(pair => new[] { pair.Source, pair.Target }).ToArray() };
                bestRank = rank;
            }
            return best;
        }

        // 每个可以卷入的棋子格都当作落点算一次，取分数最高的；同分取下标小的。订单没有缺件时没有产物，都无效。
        private static MergeToolTarget FindStyler(MergeGuideParameters parameters, MergeRules rules, IMergeQuery now, int cell,
            IReadOnlyList<MergeMissingPiece> missing)
        {
            if (missing.Count == 0)
                return null;

            MergeToolTarget best = null;
            double bestScore = 0;
            for (int target = 0; target < now.Cells.Count; target++)
            {
                if (!IsProduct(rules, now, target))
                    continue;
                var plan = MergeTools.PlanStyler(rules, now, cell, target);
                var wind = plan.Wind;
                // 落点自己没被卷入：留给了订单，或等级太高。
                if (!plan.Effective || !wind.SweptCells.Contains(target))
                    continue;

                // 产物里可能混有降级件，缺的整件才加分。
                double score = (wind.Products.Any(product => IsMissing(missing, product)) ? parameters.StylerDemoReadyWeight : 0) +
                    wind.ProductValue * parameters.StylerDemoValueWeight + wind.SweptCells.Count +
                    Math.Min(Distance(cell, target, now.Width), parameters.StylerDemoDistanceCap);
                if (best != null && score <= bestScore)
                    continue;
                best = new MergeToolTarget { Cell = target, Cells = wind.SweptCells, Area = wind.Area };
                bestScore = score;
            }
            return best;
        }

        // 只为少算：道具只作用于普通格上的普通产品，别的格子不用预览。
        private static bool IsProduct(MergeRules rules, IMergeQuery now, int cell) =>
            now.States[cell] == CellState.Normal && rules.Pieces[now.Cells[cell]].Kind == PieceKind.Product;

        private static bool IsMissing(IReadOnlyList<MergeMissingPiece> missing, int piece) => missing.Any(item => item.PieceId == piece);

        /// <summary>两格的直线格距。</summary>
        private static double Distance(int a, int b, int width)
        {
            int columns = a % width - b % width, rows = a / width - b / width;
            return Math.Sqrt(columns * columns + rows * rows);
        }
    }
}
