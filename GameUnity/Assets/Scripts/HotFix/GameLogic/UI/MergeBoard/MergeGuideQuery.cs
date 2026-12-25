using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 棋盘引导要问棋盘的事：有没有某种棋子、能不能产出、可合成的一对等。只读，不缓存结果，也不改任何状态；不引用 Unity。
    /// </summary>
    internal sealed class MergeGuideQuery
    {
        // 选中的格子，没有为 -1。
        private readonly int m_selected;

        public MergeGuideQuery(IMergeQuery now, MergeRules rules, int selected)
        {
            Now = now;
            Rules = rules;
            m_selected = selected;
        }

        public IMergeQuery Now { get; }

        public MergeRules Rules { get; }

        public bool DeliveredToday => Now.OrderDone.Any(done => done);

        public bool HasSpace => Now.States.Contains(CellState.Empty);

        /// <summary>手动发射器再产出一件的体力和空格都够。</summary>
        public bool CanAffordProduce => Now.Stamina >= Rules.Settings.EmitterStaminaCost && HasSpace;

        public bool IsMasked(int cell) => Now.States[cell] == CellState.HalfMask;

        /// <summary>这一格可激活，不在充能。</summary>
        public bool IsCharged(int cell) => MergeCellAccess.CanActivate(Rules, Now, cell) && Now.ChargeEndTime(cell) == 0;

        /// <summary>发射器能产出和 <paramref name="piece"/> 同链的棋子。</summary>
        public bool Makes(MergePiece emitter, int piece) => emitter.Emitter.DropBag
            .Any(drop => Rules.Pieces[drop.PieceId].ChainId == Rules.Pieces[piece].ChainId);

        /// <summary>棋盘或临时奖励仓里有这种发射器或同链更高级的；发射器进不了背包。</summary>
        public bool Owns(int emitter)
        {
            var target = Rules.Pieces[emitter];
            bool Reaches(int id) => Rules.Pieces[id] is var piece && piece.ChainId == target.ChainId && piece.Level >= target.Level;
            for (int cell = 0; cell < Now.Cells.Count; cell++)
            {
                if (MergeCellAccess.CanActivate(Rules, Now, cell) && Reaches(Now.Cells[cell]))
                    return true;
            }
            return Now.RewardDepot.Any(Reaches);
        }

        /// <summary>棋盘上有一件能拿起来的这种棋子。</summary>
        public bool HasUsable(int piece)
        {
            for (int cell = 0; cell < Now.Cells.Count; cell++)
            {
                if (Now.Cells[cell] == piece && MergeCellAccess.CanDrag(Rules, Now, cell))
                    return true;
            }
            return false;
        }

        /// <summary>有能操作的棋子的行，从上到下：能拖起的，和能被合成的半遮罩格。</summary>
        public int[] UsableRows() => Enumerable.Range(0, Now.Cells.Count)
            .Where(cell => MergeCellAccess.CanDrag(Rules, Now, cell) || IsMasked(cell))
            .Select(cell => cell / Now.Width).Distinct().ToArray();

        /// <summary>这一格能拖到别的某一格上合成；给出 <paramref name="badges"/> 时，有订单标记的格子不算目标。</summary>
        public bool CanMergeFrom(int cell, MergeOrderBadge[] badges = null)
        {
            for (int target = 0; target < Now.Cells.Count; target++)
            {
                if (badges != null && badges[target] != MergeOrderBadge.None)
                    continue;
                if (Now.Cells[target] == Now.Cells[cell] && MergeCellAccess.CanMerge(Rules, Now, cell, target))
                    return true;
            }
            return false;
        }

        /// <summary>棋盘上有这种手动发射器能产出一件：可激活、不在充能，有空格和体力。</summary>
        public bool CanProduce(int emitter, out int cell)
        {
            cell = -1;
            if (!CanAffordProduce)
                return false;

            for (int i = 0; i < Now.Cells.Count && cell < 0; i++)
            {
                if (Now.Cells[i] == emitter && IsCharged(i))
                    cell = i;
            }
            return cell >= 0;
        }

        /// <summary>
        /// 这些棋子里能合成的一对，没有为空。多对时依次比：含选中的格子、目标是半遮罩格、相距最近，再取下标靠前的。
        /// 目标是下标较大的一格；一格在半遮罩时只有它能作目标。
        /// </summary>
        public (int From, int To)? FindPair(IReadOnlyList<int> pieces)
        {
            (int From, int To)? best = null;
            (int Priority, int Distance) bestRank = default;
            for (int first = 0; first < Now.Cells.Count; first++)
            {
                if (IndexOf(pieces, Now.Cells[first]) < 0)
                    continue;
                for (int second = first + 1; second < Now.Cells.Count; second++)
                {
                    if (Now.Cells[second] != Now.Cells[first])
                        continue;

                    (int From, int To) pair;
                    if (MergeCellAccess.CanMerge(Rules, Now, first, second))
                        pair = (first, second);
                    else if (MergeCellAccess.CanMerge(Rules, Now, second, first))
                        pair = (second, first);
                    else
                        continue;

                    int priority = (m_selected == first || m_selected == second ? 2 : 0) + (IsMasked(pair.To) ? 1 : 0);
                    int x = second % Now.Width - first % Now.Width, y = second / Now.Width - first / Now.Width;
                    var rank = (priority, -(x * x + y * y));
                    if (best != null && rank.CompareTo(bestRank) <= 0)
                        continue;
                    best = pair;
                    bestRank = rank;
                }
            }
            return best;
        }

        /// <summary>棋子在名单里排第几，没有为 -1。</summary>
        public static int IndexOf(IReadOnlyList<int> pieces, int piece)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i] == piece)
                    return i;
            }
            return -1;
        }
    }
}
