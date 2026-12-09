using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的显示参数。格子和资源是界面当前该显示的值，不一定是最新逻辑值。
    /// 界面逻辑一直复用同一个实例，界面按差异只更新变化的节点。
    /// </summary>
    internal sealed class MergeBoardViewData
    {
        public int Width;
        public int[] Pieces = Array.Empty<int>();
        public CellState[] States = Array.Empty<CellState>();
        public int Day;
        public int Stamina;
        public int Gold;
        public int Diamond;
        /// <summary>离下一点体力恢复还有多少秒；体力不低于上限时为 -1，不显示倒计时。</summary>
        public long StaminaCountdown = -1;
        /// <summary>每格是否显示发射器角标（普通格上的手动发射器）。</summary>
        public bool[] Emitters = Array.Empty<bool>();
        /// <summary>每格发射器的剩余充能时间占一个充能周期的比例，0 为没有在充能。</summary>
        public float[] Charges = Array.Empty<float>();
        /// <summary>每格经营日遮罩还没到的解锁日，取会话规则的初始棋盘；0 为不显示解锁日。</summary>
        public int[] UnlockDays = Array.Empty<int>();
        /// <summary>每格奖励遮罩的奖励数量（首项奖励），取会话规则的初始棋盘；0 为不是奖励遮罩。</summary>
        public int[] RewardCounts = Array.Empty<int>();
        /// <summary>临时奖励仓里已经落地的件数；为 0 时入口隐藏。</summary>
        public int DepotCount;
        /// <summary>最后入仓的棋子 ID。</summary>
        public int DepotTopPiece;
        /// <summary>选中的格子，-1 为没有选中。</summary>
        public int Selected = -1;
        /// <summary>信息栏标题，空为不显示标题行。</summary>
        public string Title;
        /// <summary>信息栏说明行：同步状态优先，其次是选中格的说明；空为不显示。</summary>
        public string Description;
        /// <summary>选中的是气泡：显示戳破按钮。</summary>
        public bool CanPopBubble;
        /// <summary>钻石释放气泡的价格；-1 为不显示按钮。</summary>
        public int ReleasePrice = -1;
        /// <summary>跳过充能的价格；-1 为不显示按钮。</summary>
        public int SkipPrice = -1;
        /// <summary>选中的棋子可以出售。</summary>
        public bool CanSell;
        /// <summary>选中的棋子可以删除。</summary>
        public bool CanDelete;
        /// <summary>没有选中、有可撤销的处置：标题是被处置的棋子，显示撤销按钮。</summary>
        public bool CanUndo;
        public bool CanInteract;
        public bool CanRetry;
        /// <summary>订单栏里还没完成的订单，按显示顺序：可交付的在前，同类按当天订单序列。</summary>
        public List<MergeOrderViewData> Orders = new();
        /// <summary>当天订单的完成动画都播完了，显示领取日奖励入口。</summary>
        public bool CanClaimDay;
        /// <summary>这次刷新的订单是换天后新装入的，播放入场。</summary>
        public bool OrdersEntering;
        /// <summary>每格的订单底板。</summary>
        public MergeOrderBadge[] OrderBadges = Array.Empty<MergeOrderBadge>();

        /// <summary>
        /// 重新填写前清空上一次的值。<see cref="Pieces"/> 与 <see cref="States"/> 由调用方指定；
        /// 逐格数组只在格子数变化时重建，否则原地清零。
        /// </summary>
        public void Reset(int width, int count)
        {
            Width = width;
            if (Emitters.Length != count)
            {
                Emitters = new bool[count];
                Charges = new float[count];
                UnlockDays = new int[count];
                RewardCounts = new int[count];
                OrderBadges = new MergeOrderBadge[count];
            }
            else
            {
                Array.Clear(Emitters, 0, count);
                Array.Clear(Charges, 0, count);
                Array.Clear(UnlockDays, 0, count);
                Array.Clear(RewardCounts, 0, count);
                Array.Clear(OrderBadges, 0, count);
            }
            Day = Stamina = Gold = Diamond = DepotCount = DepotTopPiece = 0;
            StaminaCountdown = -1;
            Selected = -1;
            Title = Description = null;
            ReleasePrice = SkipPrice = -1;
            CanPopBubble = CanSell = CanDelete = CanUndo = CanInteract = CanRetry = CanClaimDay = OrdersEntering = false;
            Orders.Clear();
        }
    }

    /// <summary>棋盘格的订单底板，按优先级从低到高：一格被多张订单需要时显示最高的。</summary>
    internal enum MergeOrderBadge
    {
        None,
        /// <summary>被订单需要。</summary>
        Needed,
        /// <summary>所在订单已经凑齐。</summary>
        Ready
    }

    /// <summary>奖励和资源在界面上用的图标。</summary>
    internal static class MergeIcons
    {
        /// <summary>资源配置表的一行；<paramref name="type"/> 是事件和奖励里的 <see cref="RewardType"/>。</summary>
        public static MergeResourceConfig Resource(RewardType type) => TbMergeResourceConfig.DataMap[(MergeRewardType)type];

        /// <summary>一条奖励的图标：棋子取棋子表，资源取资源配置表。</summary>
        public static string Of(RewardEntry reward) => reward.Type == RewardType.Piece
            ? TbMergePieceConfig.DataMap[reward.PieceId].Icon
            : Resource(reward.Type).Icon;
    }

    /// <summary>订单栏的一张订单卡。</summary>
    internal sealed class MergeOrderViewData
    {
        /// <summary>在当天订单序列里的位置，换天前不变。</summary>
        public int Index;
        public int OrderId;
        public IReadOnlyList<PieceCount> Requirements;
        /// <summary>每个需求项已有的数量，顺序同需求；见 <see cref="MergeOrderProgress.Owned"/>。</summary>
        public IReadOnlyList<int> Owned;
        public IReadOnlyList<RewardEntry> Rewards;
        /// <summary>需求都凑齐了，而且这张卡没有在播放完成动画。</summary>
        public bool Deliverable;
        /// <summary>需求底板按凑齐显示：可交付，或已经交付、正在播放完成动画。</summary>
        public bool Ready;
    }

    internal interface IMergeBoardView
    {
        void Render(MergeBoardViewData data);

        /// <summary>逐逻辑秒的定时更新：只改体力倒计时、充能遮罩和跳过价格，其余显示不动。</summary>
        void ShowTimers(MergeBoardViewData data);

        /// <summary>
        /// 播放一条事件的表现。到达落地时刻时调用 <paramref name="land"/>（界面此时才显示这条事件的结果），
        /// 之后可以继续播收尾动画。取消后尽快返回。
        /// </summary>
        /// <param name="command">产生这条事件的指令：订单奖励从订单卡飞出，日奖励从奖励弹窗飞出。</param>
        UniTask Play(MergeEvent item, MergeCommand command, Action land, CancellationToken token);

        /// <summary>把正在播放的补间直接完成。</summary>
        void CompleteAnimations();

        /// <summary>指令被拒绝时给玩家的一句提示。</summary>
        void ShowTip(string text);
    }

    /// <summary>
    /// 棋盘页的界面逻辑：交互入口、拒绝提示、显示参数组装和同步状态文字。逻辑在提交时立即结算；
    /// 每条指令的结果交给 <see cref="MergePresentationQueue"/> 播放，落地时才更新 <see cref="MergeBoardShownState"/>
    /// 里界面当前显示的内容（格子、顶栏资源、临时奖励仓）。花费不延迟。
    /// 订单栏同样延迟：订单在完成动画播完后才从栏里消失，当天所有订单的表现都播完才出现领取日奖励入口；
    /// 领取后奖励弹窗关闭前整个棋盘不可操作，关闭后才显示新一天的订单和解开的遮罩。
    /// </summary>
    internal sealed class MergeBoardViewLogic : IDisposable
    {
        private const int TEXT_NORMAL_MASK = 51000012;
        private const int TEXT_DAY_MASK = 51000013;
        private const int TEXT_REWARD_MASK = 51000014;
        private const int TEXT_BUBBLE = 51000015;
        private const int TEXT_CHARGING = 51000018;
        private const int TEXT_NO_STAMINA = 51000019;
        private const int TEXT_NO_DIAMOND = 51000020;
        private const int TEXT_BOARD_FULL = 51000021;
        private const int TEXT_UNDO_SELL = 51000022;
        private const int TEXT_UNDO_DELETE = 51000023;
        private const int TEXT_BAG_FULL = 51000024;
        private const int TEXT_NO_GOLD = 51000025;
        private const int TEXT_UNDO_OCCUPIED = 51000026;
        private const int TEXT_CANNOT_STORE = 51000027;
        private const int TEXT_OPENING = 51000028;
        private const int TEXT_UPDATE_REQUIRED = 51000029;
        private const int TEXT_OPEN_FAILED = 51000030;
        private const int TEXT_DISCONNECTED = 51000031;
        private const int TEXT_AWAITING_RETRY = 51000032;
        private const int TEXT_RECOVERING = 51000033;
        private const int TEXT_RECOVERY_FAILED = 51000034;
        private const int TEXT_RESTORED = 51000035;
        private const int TEXT_RESTORED_REPLAY = 51000036;

        private readonly IMergeBoardSession m_session;
        private readonly IMergeBoardView m_view;
        private readonly MergePresentationQueue m_queue;
        private readonly MergeBoardShownState m_shown = new();
        private readonly MergeBoardViewData m_data = new();
        // 快照恢复后的一次性提示，下一次操作时清掉。
        private string m_notice;
        // 上一次显示用的逻辑时间（秒）；逻辑时间走到新的一秒才更新倒计时。
        private long m_shownTime;
        // 下一个时间驱动的变化点（体力恢复、最早的充能结束、最早的气泡到期），每次整体重算时求出；
        // 还没有按棋盘状态重算过时为最小值，有状态后的第一次计时就整体重算。
        private long m_nextChange = long.MinValue;
        // 下一点体力恢复的时间，体力不低于上限时为 -1。
        private long m_staminaRecoverAt = -1;
        // 显示充能遮罩的格子的充能结束时间，0 为不显示。
        private long[] m_chargeEnds = Array.Empty<long>();

        public MergeBoardViewLogic(IMergeBoardSession session, IMergeBoardView view)
        {
            m_session = session;
            m_view = view;
            m_queue = new MergePresentationQueue(view, (after, item) =>
            {
                m_shown.Land(after, item, m_session.Rules);
                Refresh();
            }, Refresh);
        }

        public IMergeBoardSession Session => m_session;

        private bool CanInteract => m_session.State != null && m_session.CanSubmit && !m_shown.Modal;

        /// <summary>按当前逻辑时间整体重算显示参数，并求出下一个时间驱动的变化点。</summary>
        public void Refresh()
        {
            var data = m_data;
            var state = m_session.State;
            if (state == null)
            {
                data.Reset(0, 0);
                data.Pieces = Array.Empty<int>();
                data.States = Array.Empty<CellState>();
                data.Description = StatusText();
                data.CanRetry = m_session.CanRetry;
                m_nextChange = long.MinValue;
                m_view.Render(data);
                return;
            }

            // 没有表现在播时，格子按结算到当前时间的状态显示（气泡到期、充能恢复）。
            var now = m_session.Project();
            if (m_queue.Idle || m_shown.Pieces.Length != state.Cells.Count)
                m_shown.ShowLatest(now);

            var pieces = m_shown.Pieces;
            var states = m_shown.States;
            int depot = now.RewardDepot.Count - m_queue.PendingDepot;
            data.Reset(state.Width, pieces.Length);
            data.Pieces = pieces;
            data.States = states;
            data.Day = m_shown.Day;
            data.Stamina = now.Stamina - m_queue.PendingGain(RewardType.Stamina);
            data.Gold = now.Gold - m_queue.PendingGain(RewardType.Gold);
            data.Diamond = now.Diamond - m_queue.PendingGain(RewardType.Diamond);
            data.DepotCount = depot;
            data.DepotTopPiece = depot > 0 ? now.RewardDepot[depot - 1] : 0;
            data.Selected = m_shown.Selected;
            data.CanInteract = CanInteract;
            data.CanRetry = m_session.CanRetry;
            data.CanClaimDay = ClaimShown;
            data.OrdersEntering = m_shown.OrdersEntering;
            m_shown.OrdersEntering = false;
            ShowOrders(data, now);
            var rules = m_session.Rules;
            var settings = rules.Settings;
            m_shownTime = now.LogicalTime;
            m_staminaRecoverAt = now.Stamina < settings.StaminaMax ? now.StaminaAnchor + settings.StaminaRecoverSeconds : -1;
            m_nextChange = m_staminaRecoverAt >= 0 ? m_staminaRecoverAt : long.MaxValue;
            if (m_staminaRecoverAt >= 0)
                data.StaminaCountdown = m_staminaRecoverAt - m_shownTime;
            if (m_chargeEnds.Length != pieces.Length)
                m_chargeEnds = new long[pieces.Length];
            else
                Array.Clear(m_chargeEnds, 0, m_chargeEnds.Length);
            for (int cell = 0; cell < pieces.Length; cell++)
            {
                // 变化点按逻辑状态求，不管界面是否已经显示到这一格。
                long chargeEnd = now.ChargeEndTime(cell);
                long bubbleEnd = now.BubbleEndTime(cell);
                if (chargeEnd != 0)
                    m_nextChange = Math.Min(m_nextChange, chargeEnd);
                if (bubbleEnd != 0)
                    m_nextChange = Math.Min(m_nextChange, bubbleEnd);

                // 遮罩上的解锁日和奖励数量按会话规则的初始棋盘（Y × 宽 + X 排序，下标即格子）。
                var initial = rules.InitialBoard[cell];
                if (states[cell] == CellState.DayMask && initial.UnlockDay > m_shown.Day)
                    data.UnlockDays[cell] = initial.UnlockDay;
                else if (states[cell] == CellState.RewardMask && initial.Rewards.Count > 0)
                    data.RewardCounts[cell] = initial.Rewards[0].Count;

                if (!m_shown.ShowsLogic(now, cell) || states[cell] != CellState.Normal)
                    continue;
                data.Emitters[cell] = rules.Pieces[pieces[cell]].IsManualEmitter;
                m_chargeEnds[cell] = chargeEnd;
                data.Charges[cell] = ChargeLeft(cell);
            }
            DescribeSelection(data, now);
            string status = StatusText();
            if (!string.IsNullOrEmpty(status))
                data.Description = status;
            m_view.Render(data);
        }

        /// <summary>
        /// 每帧调用。逻辑时间走到新的一秒时只更新体力倒计时和充能遮罩（选中充能中的发射器时连同按剩余时间计价的跳过价格）；
        /// 到达下一个变化点时整体重算一次。
        /// </summary>
        public void Tick()
        {
            if (m_session.State == null)
                return;

            long now = m_session.LogicalTime;
            if (now == m_shownTime)
                return;
            if (now >= m_nextChange)
            {
                Refresh();
                return;
            }

            m_shownTime = now;
            var data = m_data;
            if (m_staminaRecoverAt >= 0)
                data.StaminaCountdown = m_staminaRecoverAt - now;
            for (int cell = 0; cell < m_chargeEnds.Length; cell++)
                data.Charges[cell] = ChargeLeft(cell);
            if (data.SkipPrice >= 0)
                data.SkipPrice = MergeGame.SkipChargePrice(m_session.Rules, m_session.Project(), m_shown.Selected);
            m_view.ShowTimers(data);
        }

        /// <summary>一格发射器的剩余充能时间占一个充能周期的比例，0 为没有在充能。</summary>
        private float ChargeLeft(int cell)
        {
            long end = m_chargeEnds[cell];
            return end == 0 ? 0f
                : (float)(end - m_shownTime) / m_session.Rules.Pieces[m_shown.Pieces[cell]].Emitter.ChargeSeconds;
        }

        public void Retry() => m_session.Retry();

        /// <summary>
        /// 订单栏显示的是 <see cref="MergeBoardShownState.Done"/> 里还没完成的订单；已有数量和能否交付按最新逻辑状态算，
        /// 所以棋子还在飞向格子时就能点交付，交付的表现排在那条表现后面。
        /// </summary>
        private void ShowOrders(MergeBoardViewData data, IMergeQuery now)
        {
            var rules = m_session.Rules;
            var orderIds = rules.Days[m_shown.Day - 1].OrderIds;
            var done = m_shown.Done;
            // 换天的表现还没落地时，栏里是前一天的订单，逻辑状态已经是新一天：这时不再统计。
            bool current = now.Day == m_shown.Day;
            for (int index = 0; index < done.Length; index++)
            {
                if (done[index])
                    continue;

                var order = rules.Orders[orderIds[index]];
                IReadOnlyList<int> owned = new int[order.Requirements.Count];
                bool complete = false;
                if (current)
                {
                    var progress = MergeGame.OrderProgress(rules, now, order.Id);
                    owned = progress.Owned;
                    complete = progress.Deliverable;
                }

                bool locked = m_queue.IsOrderLocked(index);
                var badge = complete ? MergeOrderBadge.Ready : MergeOrderBadge.Needed;
                foreach (var need in order.Requirements)
                {
                    for (int cell = 0; !locked && cell < m_shown.Pieces.Length; cell++)
                    {
                        if (m_shown.Pieces[cell] == need.PieceId && m_shown.ShowsLogic(now, cell) &&
                            rules.CellStates[m_shown.States[cell]].CanSubmitOrder && badge > data.OrderBadges[cell])
                            data.OrderBadges[cell] = badge;
                    }
                }
                data.Orders.Add(new MergeOrderViewData
                {
                    Index = index,
                    OrderId = order.Id,
                    Requirements = order.Requirements,
                    Owned = owned,
                    Rewards = order.Rewards,
                    // 正在播放完成动画的订单留在原来的位置，不能再点。
                    Deliverable = complete && !locked,
                    Ready = complete || locked
                });
            }

            // 可交付的排在前面，同类内保持当天订单序列。List.Sort 不稳定，用位置作第二键。
            data.Orders.Sort((a, b) => a.Ready != b.Ready ? (a.Ready ? -1 : 1) : a.Index.CompareTo(b.Index));
        }

        /// <summary>交付订单栏里的一张订单；它的完成动画还在播放时不能再点。</summary>
        public void DeliverOrder(int index)
        {
            if (!CanInteract || (uint)index >= (uint)m_shown.Done.Length || m_shown.Done[index] ||
                m_queue.IsOrderLocked(index) || m_session.State.Day != m_shown.Day)
                return;

            m_notice = null;
            m_session.TrySubmit(MergeCommand.DeliverOrder(m_session.Rules.Days[m_shown.Day - 1].OrderIds[index]), out _);
        }

        /// <summary>
        /// 领取入口是否显示：可领取已经落地，而且没有订单的表现还在播。
        /// 各单的表现并行播放，后交付的一单可能先播完，入口要等最慢的一单。
        /// </summary>
        private bool ClaimShown => m_shown.Claim && !m_queue.PlaysOrder;

        /// <summary>刚完成的经营日的日奖励，给奖励弹窗展示：图标资源地址和数量。</summary>
        public List<(string Icon, int Count)> DayRewards(int day) =>
            m_session.Rules.Days[day - 1].Rewards.Select(reward => (MergeIcons.Of(reward), reward.Count)).ToList();

        /// <summary>领取日奖励并换天；入口显示出来之后才能领。</summary>
        public void ClaimDayReward()
        {
            if (!CanInteract || !ClaimShown)
                return;

            m_notice = null;
            m_session.TrySubmit(MergeCommand.ClaimDayReward(), out _);
        }

        /// <summary>
        /// 点选格子：有棋子或遮罩的格子被选中，点空格取消选中。
        /// 再点一次已选中的棋子是激活它：手动发射器产出，资源棋子收取。
        /// </summary>
        public void Tap(int cell)
        {
            if (m_session.State == null || m_shown.Modal || (uint)cell >= (uint)m_shown.Pieces.Length)
                return;

            m_notice = null;
            if (cell == m_shown.Selected && m_shown.States[cell] == CellState.Normal)
            {
                var piece = m_session.Rules.Pieces[m_shown.Pieces[cell]];
                if (piece.IsManualEmitter)
                    Submit(MergeCommand.TapEmitter(cell), cell);
                else if (piece.Kind == PieceKind.Resource)
                    Submit(MergeCommand.CollectResource(cell), cell);
                return;
            }

            m_shown.Selected = m_shown.States[cell] == CellState.Empty ? -1 : cell;
            Refresh();
        }

        public void PopBubble() => Submit(MergeCommand.PopBubble(m_shown.Selected), m_shown.Selected);

        public void ReleaseBubble() => Submit(MergeCommand.ReleaseBubble(m_shown.Selected), m_shown.Selected);

        public void SkipCharge() => Submit(MergeCommand.SkipCharge(m_shown.Selected), m_shown.Selected);

        public void Sell() => Submit(MergeCommand.Sell(m_shown.Selected), m_shown.Selected);

        public void Delete() => Submit(MergeCommand.Delete(m_shown.Selected), m_shown.Selected);

        /// <summary>撤销最近一次出售或删除；原格的出售表现还没播完时先不能撤。</summary>
        public void Undo()
        {
            var state = m_session.State;
            if (state != null && state.UndoPiece != 0)
                Submit(MergeCommand.Undo(), state.UndoCell);
        }

        /// <summary>把棋盘上的棋子拖进背包。</summary>
        public void StoreToBag(int cell) => Submit(MergeCommand.StoreToBag(cell), cell);

        /// <summary>把背包里的棋子取到行优先第一个空格。</summary>
        public void TakeFromBag(int bagIndex) => SubmitFree(MergeCommand.TakeFromBag(bagIndex));

        public void ExpandBag() => SubmitFree(MergeCommand.ExpandBag());

        /// <summary>提交不针对某个棋盘格的指令。</summary>
        private void SubmitFree(MergeCommand command)
        {
            if (CanInteract && m_session.TrySubmit(command, out var rejection))
                ShowRejection(rejection);
        }

        /// <summary>临时奖励仓是栈：领取入口上显示的那一个（最后入仓的）。</summary>
        public void ClaimReward()
        {
            var state = m_session.State;
            int depot = state == null ? 0 : state.RewardDepot.Count - m_queue.PendingDepot;
            if (depot > 0 && CanInteract && m_session.TrySubmit(MergeCommand.ClaimReward(state.RewardDepot[depot - 1]), out var rejection))
                ShowRejection(rejection);
        }

        /// <summary>对一个格子提交指令；正在播放表现的格子暂时不能操作。</summary>
        private void Submit(MergeCommand command, int cell)
        {
            if (CanInteract && cell >= 0 && !m_queue.IsLocked(cell) && m_session.TrySubmit(command, out var rejection))
                ShowRejection(rejection);
        }

        /// <summary>给玩家一句提示的拒绝原因：充能中、资源不足、满盘、满包、撤销的原格被占、不能入包。</summary>
        private void ShowRejection(MergeRejection rejection)
        {
            int textId = rejection switch
            {
                MergeRejection.EmitterCharging => TEXT_CHARGING,
                MergeRejection.NotEnoughStamina => TEXT_NO_STAMINA,
                MergeRejection.NotEnoughDiamond => TEXT_NO_DIAMOND,
                MergeRejection.BoardFull => TEXT_BOARD_FULL,
                MergeRejection.BagFull => TEXT_BAG_FULL,
                MergeRejection.NotEnoughGold => TEXT_NO_GOLD,
                MergeRejection.CellOccupied => TEXT_UNDO_OCCUPIED,
                MergeRejection.CannotStore => TEXT_CANNOT_STORE,
                _ => 0
            };
            if (textId != 0)
                m_view.ShowTip(G.R(textId));
        }

        /// <summary>这一格的棋子现在能不能拖起来：格子状态允许拖拽，且没有在播放表现。</summary>
        public bool CanDrag(int cell) => CanInteract && !m_queue.IsLocked(cell) && m_shown.Pieces[cell] != 0 &&
            m_session.Rules.CellStates[m_shown.States[cell]].CanDrag;

        public void Drag(int source, int target)
        {
            // 正在播放表现的格子暂时不能操作。
            if (!CanInteract || target < 0 || m_queue.IsLocked(source) || m_queue.IsLocked(target))
                return;

            m_notice = null;
            m_session.TrySubmit(MergeCommand.Drag(source, target), out _);
        }

        public void OnCommitted(IMergeBoardSession session, MergeCommitted commit)
        {
            if (session != m_session)
                return;

            if (commit.Command.Kind == MergeCommandType.Drag)
                m_shown.Selected = commit.Command.B;
            else if (commit.Command.Kind is MergeCommandType.CollectResource or MergeCommandType.Sell
                     or MergeCommandType.Delete or MergeCommandType.StoreToBag)
                m_shown.Selected = -1;

            if (m_queue.ShowsAtOnce(commit.Events))
            {
                foreach (var item in commit.Events)
                    m_shown.ShowCells(commit.After, item);
                Refresh();
                return;
            }

            // 领取日奖励：奖励弹窗关闭（换天落地）前整个棋盘不可操作。
            m_shown.Modal |= commit.Command.Kind == MergeCommandType.ClaimDayReward;
            m_queue.Enqueue(commit);
        }

        /// <summary>
        /// 丢掉全部表现任务，界面直接显示最新逻辑状态（含订单栏；奖励弹窗由界面关掉）。
        /// 关闭界面、切后台、快照恢复、读档和清空时调用。
        /// </summary>
        public void SkipToLatest()
        {
            m_queue.Skip();
            m_shown.Modal = false;
            m_shown.OrdersEntering = false;
        }

        public void OnBoardChanged(IMergeBoardSession session)
        {
            if (session == m_session)
                Refresh();
        }

        public void OnStateRestored(IMergeBoardSession session)
        {
            if (session != m_session)
                return;

            SkipToLatest();
            m_shown.Selected = -1;
            m_notice = m_session.NeedsReplay is bool replay ? G.R(replay ? TEXT_RESTORED_REPLAY : TEXT_RESTORED) : null;
            Refresh();
        }

        public void Dispose() => m_queue.Dispose();

        private void DescribeSelection(MergeBoardViewData data, IMergeQuery now)
        {
            int selected = m_shown.Selected;
            if (selected < 0)
            {
                // 来源：出售或删除后信息栏留着被处置棋子的名称，说明行写撤销的代价，按钮换成撤销。
                if (now.UndoPiece != 0)
                {
                    data.Title = G.R(TbMergePieceConfig.DataMap[now.UndoPiece].NameTextId);
                    data.Description = now.UndoGold > 0 ? G.R(TEXT_UNDO_SELL, now.UndoGold) : G.R(TEXT_UNDO_DELETE);
                    data.CanUndo = !m_queue.IsLocked(now.UndoCell);
                }
                return;
            }

            var state = m_shown.States[selected];
            if (m_shown.ShowsLogic(now, selected) && !m_queue.IsLocked(selected))
            {
                if (state == CellState.Normal)
                {
                    var disposal = m_session.Rules.Pieces[m_shown.Pieces[selected]].Disposal;
                    data.CanSell = disposal == PieceDisposal.Sell;
                    data.CanDelete = disposal == PieceDisposal.Delete;
                }
                data.CanPopBubble = state == CellState.Bubble;
                data.ReleasePrice = MergeGame.BubbleReleasePrice(m_session.Rules, now, selected);
                data.SkipPrice = MergeGame.SkipChargePrice(m_session.Rules, now, selected);
            }

            switch (state)
            {
                case CellState.NormalMask:
                    data.Description = G.R(TEXT_NORMAL_MASK);
                    break;
                case CellState.DayMask:
                    data.Description = G.R(TEXT_DAY_MASK, m_session.Rules.InitialBoard[selected].UnlockDay);
                    break;
                case CellState.RewardMask:
                    data.Description = G.R(TEXT_REWARD_MASK);
                    break;
                default:
                    var piece = TbMergePieceConfig.DataMap[m_shown.Pieces[selected]];
                    data.Title = G.R(piece.NameTextId);
                    // 来源：气泡的说明是固定文案。
                    data.Description = G.R(state == CellState.Bubble ? TEXT_BUBBLE : piece.DescTextId);
                    break;
            }
        }

        private string StatusText() => m_session.Status switch
        {
            EMergeSessionStatus.UpdateRequired => G.R(TEXT_UPDATE_REQUIRED),
            EMergeSessionStatus.OpenFailed => G.R(TEXT_OPEN_FAILED),
            EMergeSessionStatus.Disconnected => G.R(TEXT_DISCONNECTED, m_session.PendingCount),
            EMergeSessionStatus.AwaitingCommandRetry => G.R(TEXT_AWAITING_RETRY),
            EMergeSessionStatus.Recovering => G.R(TEXT_RECOVERING),
            EMergeSessionStatus.RecoveryFailed => G.R(TEXT_RECOVERY_FAILED, m_session.PendingCount),
            EMergeSessionStatus.Idle or EMergeSessionStatus.Opening => G.R(TEXT_OPENING),
            _ => m_session.Notice ?? m_notice
        };
    }
}
