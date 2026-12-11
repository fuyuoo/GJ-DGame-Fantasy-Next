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
        public bool CanInteract;
        public bool CanRetry;
        /// <summary>订单栏里还没完成的订单，按显示顺序：可交付的在前，同类按当天订单序列。</summary>
        public List<MergeOrderViewData> Orders = new();
        /// <summary>当天订单的完成动画都播完了，显示领取日奖励入口。</summary>
        public bool CanClaimDay;
        /// <summary>这次刷新的订单是换天后新装入的，播放入场。</summary>
        public bool OrdersEntering;
        /// <summary>每格的订单底板；订单栏变化时单独比较。</summary>
        public MergeOrderBadge[] OrderBadges = Array.Empty<MergeOrderBadge>();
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
            StaminaCountdown = -1;
            Selected = -1;
            Title = Description = StaminaRecovery = null;
            ReleasePrice = SkipPrice = StaminaOriginalPrice = -1;
            CanPopBubble = CanSell = CanDelete = CanUndo = CanInteract = CanRetry = CanClaimDay = OrdersEntering =
                StaminaFree = false;
            Orders.Clear();
        }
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

    /// <summary>棋盘格的订单底板，按优先级从低到高：一格被多张订单需要时显示最高的。</summary>
    internal enum MergeOrderBadge
    {
        None,
        /// <summary>被订单需要。</summary>
        Needed,
        /// <summary>所在订单已经凑齐。</summary>
        Ready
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
        /// <summary>
        /// 刚变为可交付：可交付，且上一次整体重算时不可交付，只在这一次重算为真，订单栏据此播一次性爆光与抖动。
        /// 打开页面时、跳到终态（含快照恢复）后仍可交付的不标，不补播。
        /// </summary>
        public bool BecameDeliverable;
        /// <summary>需求底板按凑齐显示：可交付，或已经交付、正在播放完成动画。</summary>
        public bool Ready;
    }
}
