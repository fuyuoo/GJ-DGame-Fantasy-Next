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
        DayReward,
        Backpack
    }

    /// <summary>详情链卡的订单状态按优先级从低到高分三档。订单卡的需求项只用小勾标出数量已够。</summary>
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
        /// <summary>
        /// 链卡有报价：显示购买按钮与 <see cref="MergeShelfSale.Price"/>。报价是显示批次里的真实在售，或直购在飞时暂留的上次报价
        /// （此时货架上可能已售罄、过期或下架）；产物卡恒为假。
        /// </summary>
        public readonly bool OnSale;
        /// <summary>报价（格下标、价、货架批次），直购按它提交；暂留时是上次显示的旧报价，可能属于旧批次。没有报价时为默认值。</summary>
        public readonly MergeShelfSale Sale;

        public MergeDetailCard(int pieceId, int count, MergeDetailOrderStatus order, bool onSale = false, MergeShelfSale sale = default)
        {
            PieceId = pieceId;
            Count = count;
            Order = order;
            OnSale = onSale;
            Sale = sale;
        }

        public bool Equals(MergeDetailCard other) => PieceId == other.PieceId && Count == other.Count && Order == other.Order &&
            OnSale == other.OnSale && Sale.Slot == other.Sale.Slot && Sale.Price == other.Sale.Price &&
            Sale.Revision == other.Sale.Revision;

        public override bool Equals(object obj) => obj is MergeDetailCard other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(PieceId, Count, Order, OnSale, Sale.Slot, Sale.Price, Sale.Revision);

        public override string ToString() => OnSale ? $"{PieceId}×{Count}:{Order}@{Sale.Slot}/{Sale.Price}" : $"{PieceId}×{Count}:{Order}";
    }

    /// <summary>详情页这次重算要用的货架情况，由 <see cref="MergeBoardViewLogic"/> 按显示的经营日与货架区给出。</summary>
    internal readonly struct MergeDetailShelf
    {
        /// <summary>货架已解锁（按显示的经营日）：“前往商城”的前提。</summary>
        public readonly bool Unlocked;
        /// <summary>商城显示货架区（<see cref="MergeBoardViewData.ShelfShown"/>）：此时才按显示批次查在售。</summary>
        public readonly bool Shown;

        public MergeDetailShelf(bool unlocked, bool shown)
        {
            Unlocked = unlocked;
            Shown = shown;
        }
    }

    /// <summary>详情页直购的提交方式：由 <see cref="MergeBoardViewLogic"/> 统一提交，返回是否被接受，被拒时给出原因。</summary>
    internal delegate bool MergeDetailSubmit(MergeCommand command, out MergeRejection rejection);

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
        /// <summary>
        /// 显示“前往商城”：货架已解锁、当前棋子是普通产品、入口不是商城，且入口是信息栏或链上至少有一颗在显示批次里真实在售
        /// （直购在飞时的暂留报价不算）。
        /// </summary>
        public bool GoShop;
        /// <summary>
        /// 面板留出“前往商城”的位置：显示它时，或它只因链上仅剩暂留报价而隐藏时。最后一笔直购落地、暂留清空后才收回，
        /// 飞行中链卡的购买按钮因此留在原位。
        /// </summary>
        public bool GoShopSpace;

        /// <summary>底部区显示：有来源发射器或有说明。</summary>
        public bool ShowsBottom => SourceEmitter != 0 || !string.IsNullOrEmpty(Explanation);
    }

    /// <summary>
    /// 合成链详情页的返回栈、内容计算与链卡直购状态（spec #208「内容怎么算」、#326），由 <see cref="MergeBoardViewLogic"/>
    /// 在整体重算时调用，提交结果、入仓落地和跳到终态由它转交。
    /// 可用实例口径：棋盘上允许交付的格子（<see cref="MergeCellAccess.CanSubmitOrder"/>）里的同 ID 棋子加背包里的同 ID 棋子。
    /// </summary>
    internal sealed class MergePieceDetail
    {
        private const int TEXT_LEVEL = 51000100;

        private readonly IMergePieceDetailConfig m_config;
        private readonly IMergeBoardTexts m_texts;
        private readonly List<int> m_stack = new();
        private readonly MergePieceDetailData m_data = new();
        // 正在从链卡提交。依赖会话在提交内同步回调（Submit 返回前已经调过 TrackDirectBuy），提交返回即复位。
        private bool m_buying;
        // 链卡直购被接受、入仓还没落地的提交（按生效后的状态认）；不为空时查不到在售的链卡暂留上次报价。
        private readonly HashSet<IMergeQuery> m_purchases = new();
        // 每张链卡上次显示的报价（格、价、批次）；直购全部落地后的那次重算清空。
        // 暂留对全部链卡生效、不区分是哪笔直购：spec #326「兑现」要求保持现有作用范围，不改为按棋子独立暂留。
        private readonly Dictionary<int, MergeShelfSale> m_sales = new();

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

        /// <summary>关一层，返回是否已退回来源界面（栈空）。</summary>
        public bool Pop()
        {
            m_stack.RemoveAt(m_stack.Count - 1);
            return m_stack.Count == 0;
        }

        /// <summary>直接关闭全部层（恢复、纠正），不触发关闭后的提示；已接受的直购照常等落地。</summary>
        public void Clear() => m_stack.Clear();

        /// <summary>
        /// 链卡的购买按钮：按这张卡显示的在售格（批次、格下标）经 <paramref name="submit"/> 提交买货架棋子，
        /// 提交期间被接受的那笔登记为直购（见 <see cref="TrackDirectBuy"/>）。页面没开或卡不在售时不提交。返回是否被接受。
        /// 无论接受、拒绝、被拦截还是提交中抛出异常，返回后提交来源都已复位，不会把下一笔普通购买认成直购。
        /// </summary>
        public bool Buy(int pieceId, MergeDetailSubmit submit, out MergeRejection rejection)
        {
            rejection = MergeRejection.None;
            var card = IsOpen ? m_data.Chain.Find(item => item.PieceId == pieceId) : default;
            if (!card.OnSale)
                return false;

            m_buying = true;
            try
            {
                return submit(MergeCommand.BuyShelfPiece(card.Sale.Revision, card.Sale.Slot), out rejection);
            }
            finally
            {
                m_buying = false;
            }
        }

        /// <summary>
        /// 棋盘接受了一笔要入队播放的提交（入队前）：链卡发起的买货架提交登记为待落地直购，其他提交忽略。
        /// 棋盘页即时显示（不入队）的提交不经这里；买货架的入仓不是即时事件，必定入队，所以不会漏登记。
        /// </summary>
        public void TrackDirectBuy(MergeCommitted commit)
        {
            if (m_buying && commit.Command.Kind == MergeCommandType.BuyShelfPiece)
                m_purchases.Add(commit.After);
        }

        /// <summary>一件入仓落地：按生效后的状态核销对应的那笔直购，其他入仓不影响。</summary>
        public void Land(IMergeQuery after) => m_purchases.Remove(after);

        /// <summary>
        /// 棋盘页跳到终态（见 <see cref="MergeBoardViewLogic.SkipToLatest"/>：关闭棋盘界面、切后台、快照恢复、读档、清空）：
        /// 丢掉全部待落地直购，下次重算按最新货架。只关详情页不调用，已接受的直购照常等落地（见 <see cref="Clear"/>）。
        /// </summary>
        public void SkipToLatest() => m_purchases.Clear();

        /// <summary>
        /// 来源发射器：棋子配置的生产来源链里、掉落袋含本链任一棋子的最低一级发射器；来源链为 0 或没有这样的发射器时为 0。
        /// </summary>
        public int SourceEmitter(MergeRules rules, int pieceId)
        {
            int chain = rules.Pieces[pieceId].ChainId;
            MergePiece best = null;
            foreach (int id in SourceEmitters(rules, pieceId))
            {
                var piece = rules.Pieces[id];
                if (!Produces(rules, piece, chain))
                    continue;
                if (best == null || piece.Level < best.Level || (piece.Level == best.Level && piece.Id < best.Id))
                    best = piece;
            }
            return best?.Id ?? 0;
        }

        /// <summary>
        /// 来源链里全部发射器的 ID（关回棋盘时提示它们的可用实例，不论掉落袋是否含本链）；没有来源链时为空。
        /// </summary>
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

        /// <summary>
        /// 按最新逻辑状态填写栈顶这一层；<paramref name="orders"/> 是订单栏这次重算的订单卡。
        /// 每张链卡在显示批次里有在售格时立即换成 <see cref="MergeGame.TryFindShelfSale"/> 的格、价与批次（直购在飞也换）；
        /// 查不到在售、但仍有直购未落地时暂留上次的格、价与批次（任一笔未落地即对全部链卡生效）；两者都没有则不显示按钮。
        /// </summary>
        public MergePieceDetailData Build(MergeRules rules, IMergeQuery state, IReadOnlyList<MergeOrderViewData> orders,
            MergeDetailShelf shelf)
        {
            if (m_purchases.Count == 0)
                m_sales.Clear();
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
            bool chainOnSale = false, chainQuoted = false;
            foreach (var other in chain)
            {
                if (shelf.Shown && MergeGame.TryFindShelfSale(rules, state, other.Id, out var current))
                {
                    m_sales[other.Id] = current;
                    chainOnSale = true;
                }
                bool onSale = m_sales.TryGetValue(other.Id, out var sale);
                chainQuoted |= onSale;
                data.Chain.Add(new MergeDetailCard(other.Id, UsableCount(rules, state, other.Id), OrderStatus(other.Id, orders),
                    onSale, sale));
            }
            bool canGoShop = shelf.Unlocked && piece.Kind == PieceKind.Product && Context != MergeDetailContext.Shop;
            data.GoShop = canGoShop && (Context == MergeDetailContext.InfoBar || chainOnSale);
            data.GoShopSpace = data.GoShop || (canGoShop && chainQuoted);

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

        /// <summary>这种棋子有详情页；道具棋子没有合成链，所以没有。</summary>
        public static bool Exists(MergeRules rules, int pieceId) =>
            rules.Pieces.TryGetValue(pieceId, out var piece) && piece.Kind != PieceKind.Tool;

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

        /// <summary>多张订单需要同一棋子时取最高状态，整单凑齐优先，其次这一项已够。</summary>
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
