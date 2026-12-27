using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页订单栏的显示：订单卡、排序、棋盘格的订单底板、整段表现的逐件放行和礼盒在途件的扣减。
    /// 只读会话、已显示状态和表现队列，要不要整体重算由返回值告诉 <see cref="MergeBoardViewLogic"/>；
    /// 交付指令、教学期间藏星标和应援状态在那边。
    /// </summary>
    internal sealed class MergeOrderDisplay
    {
        private readonly IMergeBoardSession m_session;
        private readonly MergeBoardShownState m_shown;
        private readonly MergePresentationQueue m_queue;
        // “刚变为可交付”的门禁（来源 OrderViewAdapter）：上一次整体重算里可交付或已交付的订单 ID，每次重算换成这次的。
        // 跳到终态不清空，恢复后仍可交付的不重标；第一次有状态的重算只登记。
        private HashSet<int> m_deliverableOrders = new();
        private HashSet<int> m_nextDeliverableOrders = new();
        // “交付刚被接受”的门禁：上一次整体重算里锁定（完成动画排队或在播）的订单 ID，每次重算换成这次的。
        private HashSet<int> m_lockedOrders = new();
        private HashSet<int> m_nextLockedOrders = new();
        private bool m_ordersRegistered;
        // 交付时加了星、完成动画还没播完的订单 ID：卡上的星标留着，等它飞出。
        private readonly HashSet<int> m_starOrders = new();
        // 上一次整体重算时订单栏里的订单 ID，新出现的播放入场；打开页面和跳到终态后为空，那次重算只登记。
        private HashSet<int> m_barOrders;
        // 各订单最近一次按逻辑状态算出的已有数量和是否凑齐，整段表现推迟可交付反馈期间照它显示。
        private readonly Dictionary<int, (IReadOnlyList<int> Owned, bool Complete)> m_orderProgress = new();
        // 推迟期间因放行而凑齐的订单（见 Release）：卡上已经亮起，排序仍按没凑齐算；不再推迟时清空。
        private readonly HashSet<int> m_releasedOrders = new();
        // 订单保留的格子各自的标记，只对这一个逻辑状态成立；状态随指令整个换掉，时间结算不改棋子和订单。
        // 整段表现推迟可交付反馈期间还随放行变，不能沿用。
        private readonly List<(int Cell, MergeOrderBadge Badge)> m_badges = new();
        private IMergeQuery m_badgeState;
        private bool m_badgesDelayed;
        // 订单栏排列用：第几次重算，以及各订单是否凑齐、从第几次重算起是这样、是否先显示为没凑齐再凑齐（见 SortOrders）。
        private long m_orderRefresh;
        private readonly Dictionary<int, (bool Ready, long Since, bool Promoted)> m_orderReady = new();

        public MergeOrderDisplay(IMergeBoardSession session, MergeBoardShownState shown, MergePresentationQueue queue)
        {
            m_session = session;
            m_shown = shown;
            m_queue = queue;
        }

        /// <summary>
        /// 订单栏显示的是按 <see cref="MergeBoardShownState.Done"/> 算出的在场订单，候场的不显示、不亮订单底板；
        /// 交付的完成表现落地后才补位。需求、已有数量和能否交付按最新逻辑状态算，
        /// 所以棋子还在飞向格子时就能点交付，交付的表现排在那条表现后面；例外是礼盒发到棋盘的件，落地才计入。
        /// 上一次重算时不在栏里的订单标“刚进入”，打开页面和跳到终态后的第一次重算只登记不标。
        /// 可交付而上一次重算时既不可交付也没交付（或不在当天订单里）的订单标“刚变为可交付”，打开页面后第一次有状态的重算只登记不标。
        /// 锁定而上一次重算时没锁定的订单标“交付刚被接受”：交付指令入队的那次重算，跳到终态会丢掉表现任务，不会再标。
        /// 整段表现推迟可交付反馈期间，已有数量和是否凑齐停在它提交前的值，排序随之不变，结束后的重算才标“刚变为可交付”；
        /// 逐件放行的订单（<see cref="Release"/>）先更新数量，凑齐时先标，排序仍不变。
        /// 棋盘格的订单底板照策划版不推迟，只有蝴蝶正在补的订单例外，见 <see cref="JudgeOrderBadges"/>。
        /// </summary>
        public void Show(MergeBoardViewData data, IMergeQuery now)
        {
            var rules = m_session.Rules;
            var orderIds = rules.Days[m_shown.Day - 1].OrderIds;
            var done = m_shown.Done;
            // 换天的表现还没落地时，栏里是前一天的订单，逻辑状态已经是新一天：这时不再统计。
            bool current = now.Day == m_shown.Day;
            bool earnsStar = current && MergeAssist.EarnsStar(rules, now);
            bool giftsFlying = m_queue.PendingGifts() > 0;
            if (m_queue.Idle)
                m_starOrders.Clear();
            // 已交付的单（完成动画在播或已离栏）也留在门禁里：交付表现中途恢复到交付前时不重标。
            for (int index = 0; index < done.Length; index++)
            {
                if (done[index])
                    m_nextDeliverableOrders.Add(orderIds[index]);
            }
            var bar = new HashSet<int>();
            foreach (int index in MergeOrders.Active(rules, m_shown.Day, done))
            {
                var order = rules.Orders[orderIds[index]];
                bar.Add(order.Id);
                var needs = MergeOrders.Needs(rules, now, order.Id);
                IReadOnlyList<int> owned = new int[needs.Count];
                bool complete = false;
                if (current)
                {
                    var progress = MergeGame.OrderProgress(rules, now, order.Id);
                    if (!m_queue.DelaysDeliverable)
                        m_orderProgress[order.Id] = giftsFlying ? WithoutFlyingGifts(needs, progress) : (progress.Owned, progress.Deliverable);
                    // 推迟期间才出现的订单没有记录，先按什么都没有显示。
                    if (m_orderProgress.TryGetValue(order.Id, out var shown))
                        (owned, complete) = shown;
                }

                bool locked = m_queue.IsOrderLocked(index);
                // 正在播放完成动画的订单留在原来的位置，不能再点。
                bool deliverable = complete && !locked;
                bool became = deliverable && m_ordersRegistered && !m_deliverableOrders.Contains(order.Id);
                if (deliverable || locked)
                    m_nextDeliverableOrders.Add(order.Id);
                if (locked)
                    m_nextLockedOrders.Add(order.Id);
                data.Orders.Add(new MergeOrderViewData
                {
                    Index = index,
                    OrderId = order.Id,
                    Requirements = needs,
                    Owned = owned,
                    ShopBadges = new bool[needs.Count],
                    Rewards = MergeOrders.Rewards(rules, now, order.Id),
                    AssistStar = locked ? m_starOrders.Contains(order.Id) : earnsStar,
                    Entering = m_barOrders != null && !m_barOrders.Contains(order.Id),
                    Deliverable = deliverable,
                    BecameDeliverable = became,
                    // 途中放行凑齐的，等不再推迟、重新排序时才算。
                    ComesForward = !m_queue.DelaysDeliverable &&
                        (became || deliverable && m_ordersRegistered && m_releasedOrders.Contains(order.Id)),
                    Focused = m_queue.Fills(order.Id) || m_queue.DelaysDeliverable && m_releasedOrders.Contains(order.Id),
                    DeliveryAccepted = locked && m_ordersRegistered && !m_lockedOrders.Contains(order.Id),
                    Ready = complete || locked
                });
            }
            (m_deliverableOrders, m_nextDeliverableOrders) = (m_nextDeliverableOrders, m_deliverableOrders);
            m_nextDeliverableOrders.Clear();
            (m_lockedOrders, m_nextLockedOrders) = (m_nextLockedOrders, m_lockedOrders);
            m_nextLockedOrders.Clear();
            m_barOrders = bar;
            m_ordersRegistered = true;

            if (!m_queue.DelaysDeliverable)
                m_releasedOrders.Clear();
            SortOrders(data.Orders, orderIds);
            if (current)
                ShowOrderBadges(data, now);
        }

        /// <summary>
        /// 整段表现放行一件（见 <see cref="IMergeStageRun.ReleaseOrder"/>）：只改这张订单被推迟的进度，返回是否要整体重算；
        /// 订单不在栏里或已经换天时什么都不改。
        /// <paramref name="last"/> 为假时还有补给它的件没放行，数量够了也先不算凑齐（卡上的数量含给别的订单留着的）。
        /// </summary>
        /// <param name="orders">上一次整体重算出的订单栏。</param>
        public bool Release(List<MergeOrderViewData> orders, int orderId, int piece, bool last)
        {
            var state = m_session.State;
            var order = orders.Find(item => item.OrderId == orderId);
            if (order == null || state.Day != m_shown.Day)
                return false;

            var needs = order.Requirements;
            var latest = MergeGame.OrderProgress(m_session.Rules, state, orderId);
            m_orderProgress.TryGetValue(orderId, out var shown);
            var owned = new int[needs.Count];
            bool complete = last && latest.Deliverable;
            for (int i = 0; i < owned.Length; i++)
            {
                owned[i] = shown.Owned?[i] ?? 0;
                if (needs[i].PieceId == piece && owned[i] < latest.Owned[i])
                    owned[i]++;
                // 两个需求项是同一种棋子时，数量合起来算。
                int needed = 0;
                foreach (var need in needs)
                    needed += need.PieceId == needs[i].PieceId ? need.Count : 0;
                complete &= owned[i] >= needed;
            }
            if (complete && !shown.Complete)
                m_releasedOrders.Add(orderId);
            m_orderProgress[orderId] = (owned, shown.Complete || complete);
            return true;
        }

        /// <summary>交付这张订单时加了星：完成动画播完前卡上的星标留着。要在交付入队之前记。</summary>
        public void StarAdded(int orderId) => m_starOrders.Add(orderId);

        /// <summary>跳到终态，队列跳过之前调用：被推迟的可交付反馈不补播，下一次重算只登记。</summary>
        public void BeforeSkip() => m_ordersRegistered &= !m_queue.DelaysDeliverable && m_queue.PendingGifts() == 0;

        /// <summary>跳到终态，队列跳过之后调用：下一次重算不标“刚进入”。</summary>
        public void AfterSkip() => m_barOrders = null;

        /// <summary>
        /// 棋盘格的订单底板：只标订单保留（<see cref="MergeOrders.Reserve"/>）的格子，标哪些格子始终按最新逻辑状态；
        /// 显示的棋子还没换成逻辑上的棋子的格子先不标，换图后的那次重算再标。逻辑状态没变时沿用上次算好的，
        /// 整段表现推迟可交付反馈期间会逐件放行，每次都重新算，结束后的那次也重新算。
        /// </summary>
        private void ShowOrderBadges(MergeBoardViewData data, IMergeQuery now)
        {
            bool delayed = m_queue.DelaysDeliverable;
            if (delayed || m_badgesDelayed || !ReferenceEquals(m_badgeState, m_session.State))
            {
                m_badgesDelayed = delayed;
                m_badgeState = m_session.State;
                m_badges.Clear();
                JudgeOrderBadges(now);
            }
            foreach (var (cell, badge) in m_badges)
            {
                if (m_shown.ShowsLogic(now, cell))
                    data.OrderBadges[cell] = badge;
            }
        }

        /// <summary>
        /// 保留的格子垫底；一共要两件、只齐了一件的订单，那一件改画勾（策划版 <c>board.js</c> 的 <c>partialOrderCells</c>）。
        /// 同款被几张订单要时，按分配次序先把底给已经可交付的订单，数量用完后剩下的才画勾。
        /// 齐了几件按最新逻辑状态；蝴蝶正在补的订单按卡上显示的进度，放行后才从画勾换成垫底。
        /// </summary>
        private void JudgeOrderBadges(IMergeQuery now)
        {
            var rules = m_session.Rules;
            var orderIds = rules.Days[now.Day - 1].OrderIds;
            var plates = new Dictionary<int, int>();
            var halves = new HashSet<int>();
            foreach (int index in MergeOrders.Active(rules, now))
            {
                var needs = MergeOrders.Needs(rules, now, orderIds[index]);
                var latest = MergeGame.OrderProgress(rules, now, orderIds[index]);
                (IReadOnlyList<int> Owned, bool Complete) progress = (latest.Owned, latest.Deliverable);
                if (m_queue.Fills(orderIds[index]) && m_orderProgress.TryGetValue(orderIds[index], out var shown))
                    progress = shown;
                int needed = 0, present = 0, half = 0;
                for (int i = 0; i < needs.Count; i++)
                {
                    var need = needs[i];
                    if (progress.Complete)
                        plates[need.PieceId] = plates.GetValueOrDefault(need.PieceId) + need.Count;
                    // 两个需求项是同一种棋子时，已有的先算给前一项。
                    int owned = progress.Owned[i];
                    for (int earlier = 0; earlier < i; earlier++)
                        owned -= needs[earlier].PieceId == need.PieceId ? needs[earlier].Count : 0;
                    needed += need.Count;
                    if (owned <= 0)
                        continue;
                    present += Math.Min(owned, need.Count);
                    half = need.PieceId;
                }
                if (needed == 2 && present == 1)
                    halves.Add(half);
            }
            foreach (int cell in MergeOrders.Reserve(rules, now).Cells)
            {
                int piece = now.Cells[cell];
                int left = plates.GetValueOrDefault(piece);
                bool tick = halves.Contains(piece) && left == 0;
                if (left > 0)
                    plates[piece] = left - 1;
                m_badges.Add((cell, tick ? MergeOrderBadge.Tick : MergeOrderBadge.Ready));
            }
        }

        /// <summary>扣掉礼盒还没飞到棋盘的件：落一件，订单的已有数量才加一件，凑齐时标“刚变为可交付”（策划版 <c>visualReady</c>）。</summary>
        private (IReadOnlyList<int> Owned, bool Complete) WithoutFlyingGifts(IReadOnlyList<PieceCount> needs, MergeOrderProgress progress)
        {
            var owned = new int[needs.Count];
            bool complete = progress.Deliverable;
            for (int i = 0; i < owned.Length; i++)
            {
                int piece = needs[i].PieceId;
                owned[i] = progress.Owned[i] - m_queue.PendingGifts(piece);
                int wanted = 0;
                foreach (var need in needs)
                    wanted += need.PieceId == piece ? need.Count : 0;
                complete &= owned[i] >= wanted;
            }
            return (owned, complete);
        }

        /// <summary>
        /// 订单栏的排列（策划版 <c>board.js</c> 的 <c>orderedRequests</c>）：平时凑齐的在前，同类内保持当天订单序列。
        /// 刚解锁的追加单（前置单是最后交付的那张）排最前，之后才凑齐的订单再排到它前面，后凑齐的更靠前；
        /// 追加单自己凑齐或又缺时重新算起，回到最前。再交付别的订单后恢复平时的排列；没有交付先后（<see cref="MergeBoardShownState.LastDone"/>）时也按平时排。
        /// 只管显示，共享规则里在场订单和订单保留的顺序不变。
        /// </summary>
        private void SortOrders(List<MergeOrderViewData> orders, IReadOnlyList<int> orderIds)
        {
            m_orderRefresh++;
            foreach (var order in orders)
            {
                bool sorted = order.Ready && !m_releasedOrders.Contains(order.OrderId);
                if (!m_orderReady.TryGetValue(order.OrderId, out var seen))
                    m_orderReady[order.OrderId] = (sorted, m_orderRefresh, false);
                else if (seen.Ready != sorted)
                    m_orderReady[order.OrderId] = (sorted, m_orderRefresh, sorted);
            }

            int last = m_shown.LastDone < 0 ? 0 : orderIds[m_shown.LastDone];
            bool Unlocked(MergeOrderViewData order) => last != 0 && m_session.Rules.Orders[order.OrderId].AfterOrderId == last;
            long front = long.MaxValue;
            foreach (var order in orders)
            {
                if (Unlocked(order))
                    front = Math.Min(front, m_orderReady[order.OrderId].Since);
            }
            long Priority(MergeOrderViewData order)
            {
                var (ready, since, promoted) = m_orderReady[order.OrderId];
                if (Unlocked(order) || promoted && since >= front)
                    return since;
                return ready ? 0 : -1;
            }
            // List.Sort 不稳定，用位置作第二键。
            orders.Sort((a, b) =>
            {
                int result = Priority(b).CompareTo(Priority(a));
                return result != 0 ? result : a.Index.CompareTo(b.Index);
            });
        }
    }
}
