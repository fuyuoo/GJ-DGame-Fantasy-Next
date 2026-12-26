using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的显示参数。格子和资源是界面当前该显示的值，不一定是最新逻辑值。
    /// 界面逻辑一直复用同一个实例，界面按差异只更新变化的节点。
    /// </summary>
    internal sealed class MergeBoardViewData
    {
        public int Width;
        /// <summary>每格的显示内容。</summary>
        public MergeCellView[] Cells = Array.Empty<MergeCellView>();
        public int Day;
        public int Stamina;
        public int Gold;
        public int Diamond;
        /// <summary>背包入口显示已用格数 / 已解锁容量。</summary>
        public int BagCount;
        public int BagCapacity;
        /// <summary>离下一点体力恢复还有多少秒；体力不低于上限时为 -1，不显示倒计时。</summary>
        public long StaminaCountdown = -1;
        /// <summary>每格发射器的剩余充能时间占一个充能周期的比例，0 为没有在充能；逐逻辑秒单独更新。</summary>
        public float[] Charges = Array.Empty<float>();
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
        /// <summary>
        /// 信息栏详情按钮打开的棋子，0 为不显示按钮：选中的格子看得到棋子（遮罩格和道具棋子不算），或可撤销状态下刚处置的那颗。
        /// </summary>
        public int DetailPiece;
        /// <summary>合成链详情页栈顶这一层；为空时详情页关闭。</summary>
        public MergePieceDetailData Detail;
        /// <summary>仅点数量角标退回背包的这次重算有值，详情正常关窗后提示该 ID 的可见棋子。</summary>
        public int BagHintPiece;
        /// <summary>
        /// 这次重算要提示（抖动并闪光）的棋盘格，按下标升序，包括非背包入口点数量角标的同种棋子，或关回棋盘时的来源发射器。
        /// 只在发出提示的那一次重算里有值。
        /// </summary>
        public readonly List<int> Hints = new();
        public bool CanInteract;
        public bool CanRetry;
        /// <summary>订单栏里的在场订单（候场的不在内），按显示顺序：可交付的在前，同类按当天订单序列。</summary>
        public List<MergeOrderViewData> Orders = new();
        /// <summary>右上角的应援礼盒入口。</summary>
        public MergeAssistView Assist;
        /// <summary>订单栏显示的经营日有明星日程。</summary>
        public bool OrderDayHasSchedule;
        /// <summary>订单栏进度卡的状态；没有棋盘状态时为 <see cref="MergeProgressCard.Hidden"/>。</summary>
        public MergeProgressCard ProgressCard;
        /// <summary>进度卡当前显示的经营日有明星日程。</summary>
        public bool ProgressHasSchedule;
        /// <summary>订单栏背景跟随的日程编号：进度卡当前显示的经营日的日程，放行后就是新一天的；0 为没有日程，露出原夜景。</summary>
        public int SceneryScheduleId;
        /// <summary>日程入口的日程编号；0 为不显示入口。</summary>
        public int EntryScheduleId;
        /// <summary>大厅曲跟随的日程编号：最新逻辑状态经营日的日程，不等换天的表现；0 为没有大厅曲。</summary>
        public int LobbyScheduleId;
        /// <summary>当天的日程照片已经拍下、还没领取：日程入口接着它，重进棋盘时自动打开。</summary>
        public bool EntryResumesPhoto;
        /// <summary>有已经收藏的日程照片、没有未确认的操作时可以打开相册；当天待领取的那张不算收藏。</summary>
        public bool CanOpenAlbum;
        /// <summary>进度卡上的今日进度：完成动画已落地的订单数；已放行时是新一天的 0。</summary>
        public int ProgressDone;
        /// <summary>进度卡上的当天订单总数；已放行时是新一天的总数。</summary>
        public int ProgressTotal;
        /// <summary>进度弹窗的显示参数（弹窗开着时随每次整体重算刷新）。</summary>
        public MergeProgressPopupViewData ProgressPopup { get; } = new();
        /// <summary>每格的订单标记（底板或绿勾）；订单栏变化时单独比较。</summary>
        public MergeOrderBadge[] OrderBadges = Array.Empty<MergeOrderBadge>();

        /// <summary>这一格现在画出来的订单标记：拿起中的原格（<paramref name="lifted"/>，没有时为 -1）底和勾都不画，其余照数据。</summary>
        public static MergeOrderBadge BadgeWhileLifting(MergeOrderBadge[] badges, int cell, int lifted) =>
            cell == lifted ? MergeOrderBadge.None : badges[cell];

        /// <summary>体力商品（商城体力格与体力不足弹窗共用）：每次购买得到的体力。</summary>
        public int StaminaPerPurchase;
        /// <summary>还有免费次数：显示“免费”，不显示价格、钻石图标和划线原价。</summary>
        public bool StaminaFree;
        /// <summary>当前钻石价，免费时为 0。</summary>
        public int StaminaPrice;
        /// <summary>划线原价；免费或已到末档时为 -1，不显示。</summary>
        public int StaminaOriginalPrice = -1;
        /// <summary>弹窗说明“每 N 分钟可自动恢复 1 点体力”，分钟数取杂项表的体力恢复间隔。</summary>
        public string StaminaRecovery;
        /// <summary>商城显示货架区：界面显示的经营日已到货架解锁经营日，且货架生成过（版本不为 0）。为假时货架字段都是清空后的值。</summary>
        public bool ShelfShown;
        /// <summary>当前显示的货架批次，购买和刷新只操作这一批。隐藏时为 0。</summary>
        public int ShelfRevision;
        /// <summary>货架 6 格，按格下标；按最新逻辑状态显示（买下立即减剩余）。</summary>
        public MergeShelfSlotView[] ShelfSlots = new MergeShelfSlotView[MergeShopSettings.ShelfSlots];
        /// <summary>付费刷新（“更换商品”）的当前钻石价。</summary>
        public int ShelfRefreshPrice;
        /// <summary>离下次刷新还有多少秒，逐逻辑秒更新；货架已过期、等待结算时为 0，不显示货架时为 -1。</summary>
        public long ShelfCountdown = -1;

        /// <summary>重新填写前清空上一次的值。逐格数组只在格子数变化时重建，否则原地清零。</summary>
        public void Reset(int width, int count)
        {
            Width = width;
            if (Cells.Length != count)
            {
                Cells = new MergeCellView[count];
                Charges = new float[count];
                OrderBadges = new MergeOrderBadge[count];
            }
            else
            {
                Array.Clear(Cells, 0, count);
                Array.Clear(Charges, 0, count);
                Array.Clear(OrderBadges, 0, count);
            }
            Day = Stamina = Gold = Diamond = DepotCount = DepotTopPiece = StaminaPerPurchase = StaminaPrice = 0;
            BagCount = BagCapacity = 0;
            StaminaCountdown = ShelfCountdown = -1;
            ProgressDone = ProgressTotal = 0;
            ProgressCard = MergeProgressCard.Hidden;
            OrderDayHasSchedule = false;
            ProgressHasSchedule = false;
            SceneryScheduleId = EntryScheduleId = LobbyScheduleId = 0;
            EntryResumesPhoto = CanOpenAlbum = false;
            Selected = -1;
            Title = Description = StaminaRecovery = null;
            DetailPiece = 0;
            Detail = null;
            BagHintPiece = 0;
            Hints.Clear();
            ReleasePrice = SkipPrice = StaminaOriginalPrice = -1;
            CanPopBubble = CanSell = CanDelete = CanUndo = CanInteract = CanRetry =
                StaminaFree = ShelfShown = false;
            Orders.Clear();
            Assist = default;
            Array.Clear(ShelfSlots, 0, ShelfSlots.Length);
            ShelfRevision = ShelfRefreshPrice = 0;
            ProgressPopup.Reset();
        }
    }

    /// <summary>
    /// 订单栏进度卡的状态（spec #216 状态表），点击去向见 <see cref="MergeBoardViewLogic.TapProgressCard"/>。
    /// 日奖励已可领取但还有订单表现在播时按进行中。
    /// </summary>
    internal enum MergeProgressCard
    {
        /// <summary>还没有棋盘状态：不显示。</summary>
        Hidden,
        /// <summary>滑条与“已完成 / 总数”，礼盒静止；点击打开进度弹窗。</summary>
        InProgress,
        /// <summary>日奖励可领取且全部订单表现播完：完成长条、发光、礼盒循环；点击提交领取日奖励。</summary>
        Claimable,
        /// <summary>已提交领取、奖励弹窗还没点领取放行：滑条满，完成长条已收起；点击无效。</summary>
        Claiming,
        /// <summary>已放行、换天还没生效：显示新一天的 0 / N；点击无效。</summary>
        Released,
        /// <summary>全部完成（最后一个配置日的奖励已领取）：满进度，礼盒静止；点击打开进度弹窗。</summary>
        Finished,
        Schedule
    }

    /// <summary>进度弹窗的显示参数：订单栏显示的经营日与它的今日进度、日奖励。</summary>
    internal sealed class MergeProgressPopupViewData
    {
        public int Day;
        public int Done;
        public int Total;
        /// <summary>显示目标说明、奖励区和礼包按钮；全部完成后为 false。</summary>
        public bool ShowsReward;
        /// <summary>当天的日奖励（与奖励弹窗同一来源）；<see cref="RewardType.Piece"/> 的是棋子奖励。不显示奖励时为空。</summary>
        public IReadOnlyList<RewardEntry> Rewards = Array.Empty<RewardEntry>();

        public void Reset()
        {
            Day = Done = Total = 0;
            ShowsReward = false;
            Rewards = Array.Empty<RewardEntry>();
        }
    }

    /// <summary>货架一格的显示内容。</summary>
    internal readonly struct MergeShelfSlotView
    {
        // 角标按百分比显示：万分比 ÷ 100。
        private const int BASIS_POINTS_PER_PERCENT = MergeShopSettings.BasisPoints / 100;

        /// <summary>棋子 ID（图标）。</summary>
        public readonly int Piece;
        /// <summary>当前钻石价：首购折扣还在时为折后价。</summary>
        public readonly int Price;
        /// <summary>这一格的首购折扣还在，显示折扣角标。</summary>
        public readonly bool Discounted;
        /// <summary>折扣角标“-{0}%”的参数：减去的百分比 (10000 − 折扣万分比) / 100（3000 → 70）；没有折扣为 0。</summary>
        public readonly int DiscountOff;
        /// <summary>剩余可买数（“剩余：N”）。</summary>
        public readonly int Remaining;
        /// <summary>订单关系底框：棋子是订单栏里某张订单（含正在播完成表现、尚未离栏的）的需求棋子，按当前订单栏现算。</summary>
        public readonly bool OrderFrame;

        /// <param name="discount">首购折扣（万分比），0 为没有折扣。</param>
        public MergeShelfSlotView(int piece, int price, int discount, int remaining, bool orderFrame)
        {
            Piece = piece;
            Price = price;
            Discounted = discount != 0;
            DiscountOff = Discounted ? (MergeShopSettings.BasisPoints - discount) / BASIS_POINTS_PER_PERCENT : 0;
            Remaining = remaining;
            OrderFrame = orderFrame;
        }

        /// <summary>已售罄：有棋子且剩余为 0。点它只播不可购买音效、不提交。</summary>
        public bool SoldOut => Piece != 0 && Remaining == 0;
    }

    /// <summary>棋盘一格的显示内容；内容相同的格子不重新显示。</summary>
    internal readonly struct MergeCellView : IEquatable<MergeCellView>
    {
        /// <summary>棋子 ID，0 为没有棋子。</summary>
        public readonly int Piece;
        public readonly CellState State;
        /// <summary>经营日遮罩还没到的解锁日，取会话规则的初始棋盘；0 为不显示解锁日。</summary>
        public readonly int UnlockDay;
        /// <summary>奖励遮罩的奖励数量（首项奖励），取会话规则的初始棋盘；0 为不是奖励遮罩。</summary>
        public readonly int RewardCount;
        /// <summary>满级标与资源满级光效：显示的棋子处在链顶（合成结果为 0）、格子为普通状态才显示。</summary>
        public readonly MergeMaxLevelMark MaxLevelMark;
        /// <summary>发射器角标：所在格可激活、不在充能的发射器才显示。</summary>
        public readonly MergeEmitterBadge EmitterBadge;

        public MergeCellView(int piece, CellState state, int unlockDay, int rewardCount, MergeMaxLevelMark maxLevelMark,
            MergeEmitterBadge emitterBadge)
        {
            Piece = piece;
            State = state;
            UnlockDay = unlockDay;
            RewardCount = rewardCount;
            MaxLevelMark = maxLevelMark;
            EmitterBadge = emitterBadge;
        }

        public bool Equals(MergeCellView other) => Piece == other.Piece && State == other.State &&
            UnlockDay == other.UnlockDay && RewardCount == other.RewardCount && MaxLevelMark == other.MaxLevelMark &&
            EmitterBadge == other.EmitterBadge;

        public override bool Equals(object obj) => obj is MergeCellView other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Piece, State, UnlockDay, RewardCount, MaxLevelMark, EmitterBadge);

        public static bool operator ==(MergeCellView left, MergeCellView right) => left.Equals(right);

        public static bool operator !=(MergeCellView left, MergeCellView right) => !left.Equals(right);
    }

    /// <summary>满级标的三态（资源满级光效只叠在满级标之上）。</summary>
    internal enum MergeMaxLevelMark
    {
        None,
        /// <summary>只有满级标：产品链顶。</summary>
        Mark,
        /// <summary>满级标加循环的资源满级光效（随棋子走）：资源链顶。</summary>
        MarkAndGlow
    }

    /// <summary>发射器角标的三态（来源：体力只给非自动发射器）。</summary>
    internal enum MergeEmitterBadge
    {
        None,
        /// <summary>只有星星：自动发射器。</summary>
        Star,
        /// <summary>星星加体力闪电：手动发射器。</summary>
        StarAndStamina
    }

    /// <summary>棋盘格的订单标记：只标留给在场订单的格子，多出来的同款不标。</summary>
    internal enum MergeOrderBadge
    {
        None,
        /// <summary>勾：订单一共要两件、只齐了这一件，不垫底，棋子右下角画绿勾。</summary>
        Tick,
        /// <summary>底：其余留给订单的棋子，格子垫底板。</summary>
        Ready
    }

    /// <summary>订单栏的一张订单卡。</summary>
    internal sealed class MergeOrderViewData
    {
        /// <summary>在当天订单序列里的位置，换天前不变。</summary>
        public int Index;
        public int OrderId;
        /// <summary>当前需求，见 <see cref="MergeOrders.Needs"/>。</summary>
        public IReadOnlyList<PieceCount> Requirements;
        /// <summary>每个需求项已有的数量，顺序同需求；见 <see cref="MergeOrderProgress.Owned"/>。</summary>
        public IReadOnlyList<int> Owned;
        /// <summary>
        /// 每个需求项的“商城可购”标记，顺序同需求：显示货架区且该棋子在售（<see cref="MergeGame.TryFindShelfSale"/>）。
        /// 只看在售；界面只在这一项还缺且整单未齐时才显示购物车。
        /// </summary>
        public bool[] ShopBadges;
        /// <summary>交付得到的全部奖励，顺序同交付事件：先是按等级算的金币（<see cref="MergeOrders.Gold"/>，为 0 时没有），再是订单表的额外奖励。</summary>
        public IReadOnlyList<RewardEntry> Rewards;
        /// <summary>奖励后面显示应援星：现在交付会加星；已经交付的看那次有没有加。</summary>
        public bool AssistStar;
        /// <summary>应援解锁演出里星星还没落到这张卡：<see cref="AssistStar"/> 占着位置但看不见。</summary>
        public bool AssistStarHidden;
        /// <summary>这张订单刚进入订单栏（换天装入、补位、追加单），只在这一次重算为真，播放入场。打开页面时和跳到终态后不标。</summary>
        public bool Entering;
        /// <summary>需求都凑齐了，而且这张卡没有在播放完成动画。</summary>
        public bool Deliverable;
        /// <summary>
        /// 刚变为可交付：可交付，且上一次整体重算时不可交付，只在这一次重算为真，订单栏据此播一次性爆光与抖动。
        /// 打开页面时、跳到终态（含快照恢复）后仍可交付的不标，不补播。
        /// </summary>
        public bool BecameDeliverable;
        /// <summary>
        /// 刚变为可交付并排到前面，只在这一次重算为真，订单栏据此滑回最前。整段表现途中放行凑齐的订单
        /// （<see cref="IMergeStageRun.ReleaseOrder"/>）先标 <see cref="BecameDeliverable"/>，结束后重新排序时才标这一项。
        /// </summary>
        public bool ComesForward;
        /// <summary>整段表现正在给它补件，或途中放行凑齐、整段还没结束：订单栏让这张卡停在聚焦的样子，亮起时不抖、交付按钮不跳。</summary>
        public bool Focused;
        /// <summary>
        /// 交付刚被本地接受：这张卡在这次重算里第一次锁定（完成动画排队或在播），只在这一次重算为真，订单栏据此让顾客角色从头再笑一次。
        /// 被拒绝、重复点击、打开页面和跳到终态都不标。
        /// </summary>
        public bool DeliveryAccepted;
        /// <summary>需求底板按凑齐显示：可交付，或已经交付、正在播放完成动画。</summary>
        public bool Ready;
    }
}
