using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 把造型机结算的事件（卷入、产物）换成表现要的内容；单风、双风与磁力龙卷的后半段共用。
    /// 不引用 Unity，GameClientTests 直接链接验证。
    /// </summary>
    internal sealed class MergeToolSweep
    {
        private readonly List<MergeToolPiece> m_taken = new();
        private readonly List<MergeToolPiece> m_arrivals = new();
        private readonly List<int> m_stored = new();

        private MergeToolSweep()
        {
        }

        /// <summary>直接给出内容，预热用；正式的取自事件（<see cref="Of"/>）。</summary>
        public MergeToolSweep(IEnumerable<MergeToolPiece> taken, IEnumerable<MergeToolPiece> arrivals, int goods)
        {
            m_taken.AddRange(taken);
            m_arrivals.AddRange(arrivals);
            Goods = goods;
        }

        /// <summary>卷入的棋子，按事件顺序。</summary>
        public IReadOnlyList<MergeToolPiece> Taken => m_taken;

        /// <summary>飞回棋盘的棋子：先是落在棋盘上的产物，后是没被扣的原件。</summary>
        public IReadOnlyList<MergeToolPiece> Arrivals => m_arrivals;

        /// <summary>放不下、进临时奖励仓的产物，事件下标。</summary>
        public IReadOnlyList<int> Stored => m_stored;

        /// <summary>产物的总件数，含入仓的。</summary>
        public int Goods { get; private set; }

        public static MergeToolSweep Of(IReadOnlyList<MergeEvent> events)
        {
            var sweep = new MergeToolSweep();
            var kept = new List<MergeToolPiece>();
            for (int i = 0; i < events.Count; i++)
            {
                var item = events[i];
                if (item.Kind == MergeEventKind.PieceSwept)
                {
                    var piece = new MergeToolPiece(item.Source, item.Piece);
                    sweep.m_taken.Add(piece);
                    if (!item.SweptAway)
                        kept.Add(piece);
                }
                else if (item.Kind == MergeEventKind.ToolProduced)
                {
                    sweep.Goods++;
                    if (item.Target < 0)
                        sweep.m_stored.Add(i);
                    else
                        sweep.m_arrivals.Add(new MergeToolPiece(item.Target, item.Piece));
                }
            }
            sweep.m_arrivals.AddRange(kept);
            return sweep;
        }
    }
}
