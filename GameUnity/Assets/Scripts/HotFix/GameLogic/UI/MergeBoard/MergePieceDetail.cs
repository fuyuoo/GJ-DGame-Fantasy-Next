using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>合成链详情页的配置来源：两列只导客户端，界面逻辑经它读取，不直接读棋子表。</summary>
    internal interface IMergePieceDetailConfig
    {
        /// <summary>生产来源链：发射器链的链 ID，0 为没有。</summary>
        int SourceChainId(int pieceId);

        /// <summary>详情说明文本（只有资源棋子有）；没有时为空。</summary>
        string DetailText(int pieceId);
    }

    /// <summary>详情页从哪个入口打开；关回棋盘时只有信息栏和订单入口提示来源发射器。</summary>
    internal enum MergeDetailContext
    {
        InfoBar,
        Order,
        Shop,
        /// <summary>经营日奖励（进度弹窗，今日进度 spec 接入）。</summary>
        DayReward
    }

    /// <summary>链卡的订单状态，与订单卡需求底板同一判定；按优先级从低到高，多张订单需要同一棋子时取最高的。</summary>
    internal enum MergeDetailOrderStatus
    {
        /// <summary>不足或没有订单需要：默认底图。</summary>
        None,
        /// <summary>某张订单的这一项已够。</summary>
        Enough,
        /// <summary>某张需要它的订单已整单凑齐。</summary>
        OrderReady
    }

    /// <summary>详情页的一张棋子卡（链卡或产物卡）。</summary>
    internal readonly struct MergeDetailCard : IEquatable<MergeDetailCard>
    {
        public readonly int PieceId;
        /// <summary>可用实例数（棋盘上允许交付的格子加背包）；0 不显示数量角标。</summary>
        public readonly int Count;
        /// <summary>订单状态；产物卡恒为 <see cref="MergeDetailOrderStatus.None"/>。</summary>
        public readonly MergeDetailOrderStatus Order;

        public MergeDetailCard(int pieceId, int count, MergeDetailOrderStatus order)
        {
            PieceId = pieceId;
            Count = count;
            Order = order;
        }

        public bool Equals(MergeDetailCard other) => PieceId == other.PieceId && Count == other.Count && Order == other.Order;

        public override bool Equals(object obj) => obj is MergeDetailCard other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(PieceId, Count, Order);

        public override string ToString() => $"{PieceId}×{Count}:{Order}";
    }

    /// <summary>详情页当前一层的显示参数；页面开着时随棋盘页每次整体重算按最新逻辑状态重填。</summary>
    internal sealed class MergePieceDetailData
    {
        /// <summary>当前棋子（头部与链上的选中框）。</summary>
        public int PieceId;
        public string Name;
        /// <summary>“等级 n”。</summary>
        public string Level;
        /// <summary>链顶（合成结果为空）显示满级标。</summary>
        public bool MaxLevel;
        /// <summary>返回栈的层数，1 为直接从入口打开的那一层。</summary>
        public int Depth;
        public MergeDetailContext Context;
        /// <summary>同链全部棋子，按等级升序。</summary>
        public readonly List<MergeDetailCard> Chain = new();
        /// <summary>是发射器：显示产物块。</summary>
        public bool ShowsProducts;
        /// <summary>掉落袋里的棋子，去重、按 ID 升序；卡片不可点。</summary>
        public readonly List<MergeDetailCard> Products = new();
        /// <summary>来源发射器（来源链里能产出本链的最低一级），0 为不显示。</summary>
        public int SourceEmitter;
        /// <summary>底部区的说明文字，空为没有。</summary>
        public string Explanation;

        /// <summary>底部区显示：有来源发射器或有说明。</summary>
        public bool ShowsBottom => SourceEmitter != 0 || !string.IsNullOrEmpty(Explanation);
    }

    /// <summary>
    /// 合成链详情页的返回栈与内容计算（spec #208「内容怎么算」）：纯计算，由 <see cref="MergeBoardViewLogic"/> 在整体重算时调用。
    /// 可用实例口径：棋盘上允许交付的格子（<see cref="MergeCellAccess.CanSubmitOrder"/>）里的同 ID 棋子加背包里的同 ID 棋子。
    /// </summary>
    internal sealed class MergePieceDetail
    {
        private const int TEXT_LEVEL = 51000100;

        private readonly IMergePieceDetailConfig m_config;
        private readonly IMergeBoardTexts m_texts;
        private readonly List<int> m_stack = new();
        private readonly MergePieceDetailData m_data = new();

        public MergePieceDetail(IMergePieceDetailConfig config, IMergeBoardTexts texts)
        {
            m_config = config;
            m_texts = texts;
        }

        public bool IsOpen => m_stack.Count > 0;

        /// <summary>栈顶的棋子；页面没开时为 0。</summary>
        public int Current => IsOpen ? m_stack[m_stack.Count - 1] : 0;

        /// <summary>打开页面的入口；页面关掉后保留到下一次打开。</summary>
        public MergeDetailContext Context { get; private set; }

        /// <summary>从入口打开：清空返回栈，只留这一层。</summary>
        public void Open(int pieceId, MergeDetailContext context)
        {
            m_stack.Clear();
            m_stack.Add(pieceId);
            Context = context;
        }

        /// <summary>点链卡：替换栈顶，不加层。</summary>
        public void Replace(int pieceId) => m_stack[m_stack.Count - 1] = pieceId;

        /// <summary>点来源发射器：压一层。</summary>
        public void Push(int pieceId) => m_stack.Add(pieceId);

        /// <summary>关一层；返回是否关回了棋盘（栈空）。</summary>
        public bool Pop()
        {
            m_stack.RemoveAt(m_stack.Count - 1);
            return m_stack.Count == 0;
        }

        /// <summary>直接关闭全部层（恢复、纠正），不触发关闭后的提示。</summary>
        public void Clear() => m_stack.Clear();

        /// <summary>
        /// 来源发射器：棋子配置的生产来源链里、掉落袋含本链任一棋子的最低一级发射器；来源链为 0 或没有这样的发射器时为 0。
        /// </summary>
        public int SourceEmitter(MergeRules rules, int pieceId)
        {
            int sourceChain = m_config.SourceChainId(pieceId);
            if (sourceChain == 0)
                return 0;

            int chain = rules.Pieces[pieceId].ChainId;
            MergePiece best = null;
            foreach (var piece in rules.Pieces.Values)
            {
                if (piece.ChainId != sourceChain || piece.Kind != PieceKind.Emitter || !Produces(rules, piece, chain))
                    continue;
                if (best == null || piece.Level < best.Level || (piece.Level == best.Level && piece.Id < best.Id))
                    best = piece;
            }
            return best?.Id ?? 0;
        }

        /// <summary>来源链里全部发射器的 ID（关回棋盘时提示它们的可用实例）；没有来源链时为空。</summary>
        public IEnumerable<int> SourceEmitters(MergeRules rules, int pieceId)
        {
            int sourceChain = m_config.SourceChainId(pieceId);
            if (sourceChain == 0)
                yield break;

            foreach (var piece in rules.Pieces.Values)
            {
                if (piece.ChainId == sourceChain && piece.Kind == PieceKind.Emitter)
                    yield return piece.Id;
            }
        }

        /// <summary>按最新逻辑状态填写栈顶这一层；<paramref name="orders"/> 是订单栏这次重算的订单卡。</summary>
        public MergePieceDetailData Build(MergeRules rules, IMergeQuery state, IReadOnlyList<MergeOrderViewData> orders)
        {
            var data = m_data;
            int pieceId = Current;
            var piece = rules.Pieces[pieceId];
            data.PieceId = pieceId;
            data.Name = m_texts.PieceName(pieceId);
            data.Level = m_texts.Text(TEXT_LEVEL, piece.Level);
            data.MaxLevel = piece.MergeResultId == 0;
            data.Depth = m_stack.Count;
            data.Context = Context;

            data.Chain.Clear();
            var chain = new List<MergePiece>();
            foreach (var other in rules.Pieces.Values)
            {
                if (other.ChainId == piece.ChainId)
                    chain.Add(other);
            }
            chain.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : a.Id.CompareTo(b.Id));
            foreach (var other in chain)
                data.Chain.Add(new MergeDetailCard(other.Id, UsableCount(rules, state, other.Id), OrderStatus(other.Id, orders)));

            data.Products.Clear();
            data.ShowsProducts = piece.Kind == PieceKind.Emitter;
            if (data.ShowsProducts)
            {
                var products = new SortedSet<int>();
                foreach (var entry in piece.Emitter.DropBag)
                    products.Add(entry.PieceId);
                foreach (int product in products)
                    data.Products.Add(new MergeDetailCard(product, UsableCount(rules, state, product), MergeDetailOrderStatus.None));
            }

            data.SourceEmitter = SourceEmitter(rules, pieceId);
            data.Explanation = m_config.DetailText(pieceId);
            return data;
        }

        /// <summary>棋盘上允许交付的格子里这种棋子的格子下标，按下标升序。</summary>
        public static IEnumerable<int> UsableCells(MergeRules rules, IMergeQuery state, int pieceId)
        {
            for (int cell = 0; cell < state.Cells.Count; cell++)
            {
                if (state.Cells[cell] == pieceId && MergeCellAccess.CanSubmitOrder(rules, state, cell))
                    yield return cell;
            }
        }

        /// <summary>可用实例数：棋盘上允许交付的格子加背包。</summary>
        private static int UsableCount(MergeRules rules, IMergeQuery state, int pieceId)
        {
            int count = 0;
            foreach (int _ in UsableCells(rules, state, pieceId))
                count++;
            foreach (int bagPiece in state.Backpack)
            {
                if (bagPiece == pieceId)
                    count++;
            }
            return count;
        }

        /// <summary>发射器的掉落袋里有 <paramref name="chain"/> 链的棋子。</summary>
        private static bool Produces(MergeRules rules, MergePiece emitter, int chain)
        {
            foreach (var entry in emitter.Emitter.DropBag)
            {
                if (rules.Pieces[entry.PieceId].ChainId == chain)
                    return true;
            }
            return false;
        }

        /// <summary>订单卡需求底板的同一判定：整单凑齐优先，其次这一项已够。</summary>
        private static MergeDetailOrderStatus OrderStatus(int pieceId, IReadOnlyList<MergeOrderViewData> orders)
        {
            var status = MergeDetailOrderStatus.None;
            foreach (var order in orders)
            {
                for (int i = 0; i < order.Requirements.Count; i++)
                {
                    var need = order.Requirements[i];
                    if (need.PieceId != pieceId)
                        continue;
                    var item = order.Ready ? MergeDetailOrderStatus.OrderReady
                        : order.Owned[i] >= need.Count ? MergeDetailOrderStatus.Enough
                        : MergeDetailOrderStatus.None;
                    if (item > status)
                        status = item;
                }
            }
            return status;
        }
    }
}
