using System;

namespace DGame.SharedGameplay
{
    public enum MergeRejection
    {
        None = 0,
        CellOutOfBounds,
        SameCell,
        EmptySource,
        /// <summary>源格的状态不允许拖拽或移动（遮罩、半遮罩）。</summary>
        SourceLocked,
        /// <summary>目标格的状态不允许作为目标或被换走（遮罩、气泡）。</summary>
        TargetLocked,
        /// <summary>目标格只接受合成（半遮罩），而两个棋子合不了。</summary>
        CannotMerge,
        /// <summary>逻辑时间早于上一条已生效指令。</summary>
        LogicalTimeRegressed,
        /// <summary>逻辑时间晚于服务器收到时间加容差，只由服务端宿主判定。</summary>
        LogicalTimeAhead,
        /// <summary>格子上没有棋子，或格子状态不允许这个操作（遮罩、半遮罩、气泡）。</summary>
        CellLocked,
        NotEmitter,
        /// <summary>发射器每一层的次数都用完了，正在充能。</summary>
        EmitterCharging,
        /// <summary>棋盘上没有空格。</summary>
        BoardFull,
        NotEnoughStamina,
        NotEnoughDiamond,
        /// <summary>发射器还有可用次数，没有需要跳过的充能。</summary>
        NotCharging,
        NotBubble,
        NotResource,
        /// <summary>临时奖励仓里没有这个棋子。</summary>
        NotInDepot,
        /// <summary>GM 指令只在宿主允许时生效：GM 离线棋盘，或开发环境的服务器。</summary>
        GmNotAllowed,
        /// <summary>GM 指令的参数不对：棋子表里没有这个棋子、指定的目标格不是空格、是否气泡不是 0 或 1、道具棋子带气泡、加星颗数小于 1 或星已满。</summary>
        GmInvalid,
        /// <summary>棋子的处置方式不是这条指令要的那一种（不可处置，或出售与删除用错）。</summary>
        CannotDispose,
        /// <summary>没有可撤销的出售或删除。</summary>
        NoUndo,
        /// <summary>目标格不是空格：撤销时原格被占（撤销记录保留），或出包指定的格子上有棋子。</summary>
        CellOccupied,
        NotEnoughGold,
        /// <summary>这种棋子不能放进普通背包（发射器）。</summary>
        CannotStore,
        BagFull,
        /// <summary>背包里没有这个位置的棋子。</summary>
        NotInBag,
        /// <summary>背包已经扩到上限。</summary>
        BagMaxed,
        /// <summary>当天的订单序列里没有这个订单。</summary>
        OrderNotFound,
        /// <summary>这个订单已经交付过。</summary>
        OrderCompleted,
        /// <summary>棋盘上可交付的格子加背包凑不齐订单需求。</summary>
        NotEnoughPieces,
        /// <summary>日奖励还不能领取：当天订单没有全部完成，有明星日程时还没拍照，或已经全部完成（见 <see cref="IMergeQuery.AllDaysCompleted"/>）。</summary>
        DayRewardNotReady,
        /// <summary>自动补位一件都没产出：没有可补位的自动发射器（邻格满、次数用尽、格子不可激活）或体力不够第一件。</summary>
        NothingToEmit,
        /// <summary>买完体力会超过商城配置的购买后体力上限。</summary>
        StaminaCapReached,
        /// <summary>商城没有这个商品 ID。</summary>
        ProductNotFound,
        /// <summary>经营日还没到商城配置的货架解锁经营日。</summary>
        ShelfLocked,
        /// <summary>货架没过期（已生成过，且还在当前刷新点内），不需要商城结算。</summary>
        NothingToSettle,
        /// <summary>货架过期（含还没生成过），或指令带的货架版本不是当前版本：界面按最新状态重算，需要时先提交商城结算。</summary>
        ShelfChanged,
        /// <summary>货架这一格的剩余可买数为 0。</summary>
        SoldOut,
        ScheduleNotReady,
        InvalidPhotoChoice,
        /// <summary>这个订单还是候场订单（见 <see cref="MergeOrders.Active"/>），不能交付。</summary>
        OrderNotActive,
        /// <summary>源格是道具棋子：道具不能移动、交换或合成，只能用道具指令使用。</summary>
        ToolNotMovable,
        /// <summary>道具用在这里没有效果：道具保留，状态不变。</summary>
        ToolNoEffect,
        /// <summary>蝴蝶：在场订单没有缺件。以下四种都保留道具，状态不变。</summary>
        ToolNoMissing,
        /// <summary>蝶加磁铁：没有够 4 件的低三级同款。</summary>
        ToolNoMergeMaterial,
        /// <summary>蝶加造型机：没有能补齐订单的区域。</summary>
        ToolNoWindArea,
        /// <summary>蝴蝶：没有匹配的材料，包括目标是空格、指定的订单在候场或已备齐。</summary>
        ToolNoMaterial,
        /// <summary>粉丝应援未解锁，或已经全部完成（见 <see cref="MergeAssist.IsUnlocked"/>）。</summary>
        AssistLocked,
        /// <summary>今天领取的应援礼盒已到每日上限。</summary>
        AssistDayLimitReached,
        /// <summary>应援星没攒到目标。</summary>
        NotEnoughStars,
        /// <summary>礼盒没有可发的内容：首盒取不到一级材料，或后续礼盒没有缺件（也没有发射器）。</summary>
        AssistNothingToGive
    }

    /// <summary>
    /// 指令类型，协议的 Kind 字段传它的整数值。新增指令只改共享核心：这里加值，在 <see cref="MergeCommand.ParameterCount"/> 登记参数个数，
    /// 再加工厂方法和处理器；协议、客户端编码、Gate、Game 原样透传。
    /// </summary>
    public enum MergeCommandType
    {
        Drag = 1,
        TapEmitter = 2,
        SkipCharge = 3,
        ReleaseBubble = 4,
        PopBubble = 5,
        CollectResource = 6,
        Sell = 7,
        Delete = 8,
        Undo = 9,
        StoreToBag = 10,
        TakeFromBag = 11,
        ExpandBag = 12,
        ClaimReward = 13,
        GmPutPiece = 14,
        GmStoreReward = 15,
        DeliverOrder = 16,
        ClaimDayReward = 17,
        AutoEmit = 18,
        BuyStamina = 19,
        SettleShop = 20,
        BuyShelfPiece = 21,
        RefreshShelf = 22,
        RecordSchedulePhoto = 23,
        UseStyler = 24,
        UseMagnet = 25,
        ClaimAssistBox = 26,
        GmAddAssistStars = 28,
        UseButterfly = 29
    }

    /// <summary>
    /// 一条玩家指令。<see cref="A"/>、<see cref="B"/>、<see cref="C"/> 的含义由类型决定（见各工厂方法），
    /// 按 A、B、C 依次使用，个数见 <see cref="ParameterCount"/>，不用的为 0。
    /// 用工厂方法创建；从协议或回放还原时用 <see cref="Create"/>，两者走同一个校验。
    /// </summary>
    public readonly struct MergeCommand : IEquatable<MergeCommand>
    {
        /// <summary><see cref="TakeFromBag"/>、<see cref="GmPutPiece"/> 的目标格取这个值时，放到行优先第一个空格。</summary>
        public const int FirstEmptyCell = -1;
        /// <summary><see cref="UseStyler"/> 只用一台造型机时，另一台所在格取这个值。</summary>
        public const int NoOtherStyler = -1;
        /// <summary><see cref="UseButterfly"/> 不指定订单时，订单 ID 取这个值。</summary>
        public const int AnyOrder = 0;

        public MergeCommandType Kind { get; }
        public int A { get; }
        public int B { get; }
        public int C { get; }
        public ScheduleInk Ink { get; }
        /// <summary>GM 指令用来直接生成验收所需的局面，宿主不允许时被拒绝。</summary>
        public bool IsGm => Kind == MergeCommandType.GmPutPiece || Kind == MergeCommandType.GmStoreReward ||
            Kind == MergeCommandType.GmAddAssistStars;

        private MergeCommand(MergeCommandType kind, int a, int b, int c, ScheduleInk ink)
        {
            Ink = ink;
            Kind = kind;
            A = a;
            B = b;
            C = c;
        }

        /// <summary>这种指令用几个参数（A、B、C 依次）；未知的类型返回 -1。每种指令的参数个数只在这里定义。</summary>
        public static int ParameterCount(MergeCommandType kind)
        {
            switch (kind)
            {
                case MergeCommandType.Undo:
                case MergeCommandType.ExpandBag:
                case MergeCommandType.ClaimDayReward:
                case MergeCommandType.AutoEmit:
                case MergeCommandType.SettleShop:
                case MergeCommandType.ClaimAssistBox:
                    return 0;
                case MergeCommandType.TapEmitter:
                case MergeCommandType.SkipCharge:
                case MergeCommandType.ReleaseBubble:
                case MergeCommandType.PopBubble:
                case MergeCommandType.CollectResource:
                case MergeCommandType.Sell:
                case MergeCommandType.Delete:
                case MergeCommandType.StoreToBag:
                case MergeCommandType.ClaimReward:
                case MergeCommandType.GmStoreReward:
                case MergeCommandType.DeliverOrder:
                case MergeCommandType.BuyStamina:
                case MergeCommandType.RefreshShelf:
                case MergeCommandType.GmAddAssistStars:
                    return 1;
                case MergeCommandType.Drag:
                case MergeCommandType.TakeFromBag:
                case MergeCommandType.BuyShelfPiece:
                case MergeCommandType.RecordSchedulePhoto:
                case MergeCommandType.UseMagnet:
                    return 2;
                case MergeCommandType.UseStyler:
                case MergeCommandType.UseButterfly:
                case MergeCommandType.GmPutPiece:
                    return 3;
                default:
                    return -1;
            }
        }

        /// <summary>
        /// 按类型和原始参数还原指令。类型未知，或给了这种指令不用的参数（超出 <see cref="ParameterCount"/> 的位置不为 0）时返回 false。
        /// </summary>
        public static bool TryCreate(MergeCommandType kind, int a, int b, int c, out MergeCommand command, byte[] ink = null)
        {
            bool valid = Problem(kind, a, b, c, ink, out var parsed) == null;
            command = valid ? new MergeCommand(kind, a, b, c, parsed) : default;
            return valid;
        }

        /// <summary>同 <see cref="TryCreate"/>，不合法时抛出 <see cref="ArgumentException"/>。工厂方法都经过这里。</summary>
        public static MergeCommand Create(MergeCommandType kind, int a = 0, int b = 0, int c = 0, byte[] ink = null)
        {
            string problem = Problem(kind, a, b, c, ink, out var parsed);
            if (problem != null) throw new ArgumentException(problem);
            return new MergeCommand(kind, a, b, c, parsed);
        }

        /// <summary>
        /// 指令合法时返回 null，否则返回原因，依次判定：类型未知；笔迹不合法（只有拍照指令能带，且须是合法的
        /// <see cref="ScheduleInk"/> 字节，空数组等于不带）；给了这种指令不用的参数。
        /// </summary>
        private static string Problem(MergeCommandType kind, int a, int b, int c, byte[] ink, out ScheduleInk parsed)
        {
            parsed = null;
            int used = ParameterCount(kind);
            if (used < 0) return $"Unknown command kind {kind}.";
            if ((kind != MergeCommandType.RecordSchedulePhoto && ink != null && ink.Length != 0) ||
                !ScheduleInk.TryRead(ink, out parsed)) return $"{kind} has invalid schedule ink.";
            if ((used < 1 && a != 0) || (used < 2 && b != 0) || (used < 3 && c != 0))
                return $"{kind} takes {used} parameter(s).";
            return null;
        }

        /// <summary>把源格的棋子拖到目标格：依次按移动、合成、交换判定。</summary>
        public static MergeCommand Drag(int source, int target) => Create(MergeCommandType.Drag, source, target);

        /// <summary>点击发射器（任一发射方式）：按发射方式扣体力，从掉落袋抽一个棋子放到最近的空格。</summary>
        public static MergeCommand TapEmitter(int cell) => Create(MergeCommandType.TapEmitter, cell);

        /// <summary>花钻石补满发射器最快恢复的那一层。</summary>
        public static MergeCommand SkipCharge(int cell) => Create(MergeCommandType.SkipCharge, cell);

        /// <summary>花钻石释放气泡，保留原棋子；价格见 <see cref="MergeGame.BubbleReleasePrice"/>。</summary>
        public static MergeCommand ReleaseBubble(int cell) => Create(MergeCommandType.ReleaseBubble, cell);

        /// <summary>戳破气泡：清空格子，得到 <see cref="MergeSettings.BubblePopGold"/> 金币。</summary>
        public static MergeCommand PopBubble(int cell) => Create(MergeCommandType.PopBubble, cell);

        /// <summary>收取资源棋子。</summary>
        public static MergeCommand CollectResource(int cell) => Create(MergeCommandType.CollectResource, cell);

        /// <summary>出售处置方式为出售的棋子，按售价加金币；可撤销。</summary>
        public static MergeCommand Sell(int cell) => Create(MergeCommandType.Sell, cell);

        /// <summary>删除处置方式为删除的棋子；可撤销。</summary>
        public static MergeCommand Delete(int cell) => Create(MergeCommandType.Delete, cell);

        /// <summary>撤销最近一次出售或删除：棋子回到原格，出售得到的金币扣回。</summary>
        public static MergeCommand Undo() => Create(MergeCommandType.Undo);

        /// <summary>把可入包格（格子状态表“可入包”）上的棋子放进背包末尾，发射器除外。</summary>
        public static MergeCommand StoreToBag(int cell) => Create(MergeCommandType.StoreToBag, cell);

        /// <summary>
        /// 把背包第 <paramref name="bagIndex"/> 个棋子取到空格 <paramref name="target"/>，
        /// <see cref="FirstEmptyCell"/> 为行优先第一个空格；其余棋子前移。
        /// </summary>
        public static MergeCommand TakeFromBag(int bagIndex, int target = FirstEmptyCell) =>
            Create(MergeCommandType.TakeFromBag, bagIndex, target);

        /// <summary>花钻石给背包加一格，价格按扩容表。</summary>
        public static MergeCommand ExpandBag() => Create(MergeCommandType.ExpandBag);

        /// <summary>从临时奖励仓领取该棋子最后入仓的那一个，放到行优先第一个空格。</summary>
        public static MergeCommand ClaimReward(int pieceId) => Create(MergeCommandType.ClaimReward, pieceId);

        /// <summary>
        /// GM：在空格 <paramref name="cell"/> 上生成一个棋子，<see cref="FirstEmptyCell"/> 为行优先第一个空格；
        /// <paramref name="bubble"/> 为 1 时带气泡，0 为不带，其他值拒绝。
        /// </summary>
        public static MergeCommand GmPutPiece(int cell, int pieceId, int bubble) =>
            Create(MergeCommandType.GmPutPiece, cell, pieceId, bubble);

        /// <summary>GM：往临时奖励仓放一个棋子。</summary>
        public static MergeCommand GmStoreReward(int pieceId) => Create(MergeCommandType.GmStoreReward, pieceId);

        /// <summary>
        /// 交付当天的一个订单：需求按棋盘上可交付的格子加背包合计，先扣棋盘（按 X、再按 Y），不足再按背包位置升序扣。
        /// </summary>
        public static MergeCommand DeliverOrder(int orderId) => Create(MergeCommandType.DeliverOrder, orderId);

        /// <summary>
        /// 领取日奖励并换天：发放刚完成那一天的日奖励，经营日加 1，解开到期的经营日遮罩，装入新一天的订单。
        /// 有明星日程的经营日要先拍下当天照片，照片随领取转为收藏。最后一个配置日只发日奖励并标记全部完成，不换天。
        /// </summary>
        public static MergeCommand ClaimDayReward() => Create(MergeCommandType.ClaimDayReward);

        /// <summary>
        /// 拍下经营日 <paramref name="day"/>（须是当天）的日程照片，选项 <paramref name="choice"/> 须在明星日程表里；
        /// 签名日须带笔迹 <paramref name="ink"/>，其余日不能带。拍照后日奖励才可领取。
        /// </summary>
        public static MergeCommand RecordSchedulePhoto(int day, int choice, ScheduleInk ink = null) =>
            Create(MergeCommandType.RecordSchedulePhoto, day, choice, 0, ink?.Copy());

        /// <summary>这条指令领取日奖励：换天，最后一个配置日为全部完成。</summary>
        public bool AdvancesDay => Kind == MergeCommandType.ClaimDayReward;

        /// <summary>
        /// 自动补位：按格子下标先后，每个可补位的自动发射器把八邻格（按 X、再按 Y）里的空格逐个补上一件，直到邻格没有空格或次数用尽。
        /// 不是玩家输入：宿主在 <see cref="MergeCellAccess.CanAutoEmit"/> 为真时提交。
        /// </summary>
        public static MergeCommand AutoEmit() => Create(MergeCommandType.AutoEmit);

        /// <summary>
        /// 用钻石买体力商品 <paramref name="productId"/>：还有免费次数时用掉一次、不花钻石，否则按当前阶梯价扣钻、阶梯进一档（末档封顶）。
        /// 价格见 <see cref="MergeGame.StaminaOffer"/>。
        /// </summary>
        public static MergeCommand BuyStamina(int productId) => Create(MergeCommandType.BuyStamina, productId);

        /// <summary>
        /// 商城结算：货架已解锁且过期（<see cref="MergeGame.IsShelfExpired"/>）时按在场订单缺口重新生成货架，
        /// 版本加 1、所属刷新点取当前值、付费刷新次数归零。离线跨多个刷新点也只生成一次。
        /// 不是玩家输入：宿主在货架已解锁且过期时提交。
        /// </summary>
        public static MergeCommand SettleShop() => Create(MergeCommandType.SettleShop);

        /// <summary>
        /// 用钻石买货架第 <paramref name="slot"/> 格（0–5）的棋子，<paramref name="revision"/> 是界面看到的货架版本：
        /// 扣当前价（<see cref="MergeGame.ShelfSlotPrice"/>），剩余可买数减 1，首购折扣清零，棋子进临时奖励仓。
        /// 判定顺序：货架未解锁 → 货架已变化（过期或版本不对）→ 商品不存在（格下标越界）→ 已售罄 → 钻石不足。
        /// 某棋子在不在售、在哪一格用 <see cref="MergeGame.TryFindShelfSale"/>。
        /// </summary>
        public static MergeCommand BuyShelfPiece(int revision, int slot) => Create(MergeCommandType.BuyShelfPiece, revision, slot);

        /// <summary>
        /// 付费刷新货架，<paramref name="revision"/> 是界面看到的货架版本：扣当前刷新价（<see cref="MergeGame.ShelfRefreshPrice"/>），
        /// 付费刷新次数加 1（末档封顶），重新生成货架（版本加 1，所属刷新点不变）。
        /// 判定顺序：货架未解锁 → 货架已变化（过期或版本不对）→ 钻石不足。
        /// </summary>
        public static MergeCommand RefreshShelf(int revision) => Create(MergeCommandType.RefreshShelf, revision);

        /// <summary>
        /// 把 <paramref name="source"/> 的星风造型机用在 <paramref name="target"/>（空格或有棋子的格都可以）；
        /// <paramref name="other"/> 是叠放的另一台造型机所在格，只用一台时为 <see cref="NoOtherStyler"/>。
        /// </summary>
        public static MergeCommand UseStyler(int source, int target, int other = NoOtherStyler) =>
            Create(MergeCommandType.UseStyler, source, target, other);

        /// <summary>
        /// 把 <paramref name="source"/> 的爱心磁铁用在 <paramref name="target"/>；与造型机叠放时谁叠谁都用这条指令。
        /// </summary>
        public static MergeCommand UseMagnet(int source, int target) => Create(MergeCommandType.UseMagnet, source, target);

        /// <summary>
        /// 使用蝴蝶发夹，把低级材料升成在场订单缺的那件。<paramref name="target"/> 等于 <paramref name="source"/> 时自动选材料，
        /// 是普通棋子时只用那一件，是另一件道具时叠放（两格里至少一格是发夹，谁叠谁都行）。
        /// <paramref name="orderId"/> 指定补哪张订单，此时 <paramref name="target"/> 须等于 <paramref name="source"/>；
        /// 不指定时为 <see cref="AnyOrder"/>。
        /// </summary>
        public static MergeCommand UseButterfly(int source, int target, int orderId = AnyOrder) =>
            Create(MergeCommandType.UseButterfly, source, target, orderId);

        /// <summary>
        /// 领取应援礼盒：材料和一件道具依次放行优先第一个空格，放不下的进临时奖励仓；星数清零。
        /// 能不能领、为什么不能见 <see cref="MergeAssist.CheckClaim"/>。
        /// </summary>
        public static MergeCommand ClaimAssistBox() => Create(MergeCommandType.ClaimAssistBox);

        /// <summary>GM：加 <paramref name="count"/> 颗应援星，加满为止；应援未解锁或已满时拒绝。</summary>
        public static MergeCommand GmAddAssistStars(int count) => Create(MergeCommandType.GmAddAssistStars, count);

        public bool Equals(MergeCommand other) => Kind == other.Kind && A == other.A && B == other.B && C == other.C && Equals(Ink, other.Ink);
        public override bool Equals(object obj) => obj is MergeCommand other && Equals(other);
        public override int GetHashCode() => (((int)Kind * 397 ^ A) * 397 ^ B) * 397 ^ C ^ (Ink?.GetHashCode() ?? 0);
    }

    /// <summary>
    /// 事件类型。各值注释写的是 <see cref="MergeEvent"/> 原字段的存储布局；读方按含义用具名读取面
    /// （<see cref="MergeEvent.ResourceType"/>、<see cref="MergeEvent.Amount"/>、<see cref="MergeEvent.NewState"/> 等），不自己解释 Piece、Value。
    /// </summary>
    public enum MergeEventKind
    {
        /// <summary>棋子从 Source 移到空格 Target。</summary>
        PieceMoved = 1,
        /// <summary>Source 与 Target 互换；Piece 是到达 Target 的棋子，Value 是到达 Source 的棋子。</summary>
        PiecesSwapped = 2,
        /// <summary>Source 的棋子并入 Target，Piece 是合成结果。</summary>
        PiecesMerged = 3,
        /// <summary>Target 格的状态变为 Value（<see cref="CellState"/>）；Source 是引起变化的格子。</summary>
        CellStateChanged = 4,
        /// <summary>资源 Piece（<see cref="RewardType"/>）变化 Value，负数为花费；Source 是来源格，没有为 -1。</summary>
        ResourceChanged = 5,
        /// <summary>Value 个棋子 Piece 进入临时奖励仓；Source 是来源格，没有为 -1。</summary>
        RewardStored = 6,
        /// <summary>棋子 Piece 出现在 Target；Source 是来源格（发射器、合成目标格），GM 生成的为 -1。Value 为 1 时带气泡。</summary>
        PieceSpawned = 7,
        /// <summary>Target 的气泡被释放，原棋子 Piece 留下。</summary>
        BubbleReleased = 8,
        /// <summary>Target 的气泡被戳破，连同里面的棋子 Piece 消失；得到的金币事件紧随其后。</summary>
        BubblePopped = 9,
        /// <summary>Source 的棋子 Piece 被收取。</summary>
        PieceCollected = 10,
        /// <summary>临时奖励仓的棋子 Piece 领取到 Target。</summary>
        RewardClaimed = 11,
        /// <summary>Target 的发射器次数耗尽，变成棋子 Piece。</summary>
        EmitterDepleted = 12,
        /// <summary>Target 的发射器跳过了充能。</summary>
        ChargeSkipped = 13,
        /// <summary>Source 的棋子 Piece 被出售或删除；Value 是出售得到的金币，删除为 0。</summary>
        PieceDisposed = 14,
        /// <summary>撤销处置：棋子 Piece 回到 Target。</summary>
        PieceRestored = 15,
        /// <summary>Source 的棋子 Piece 放进背包，Value 是它在背包里的位置。</summary>
        PieceStored = 16,
        /// <summary>背包第 Value 个棋子 Piece 取到 Target。</summary>
        PieceTaken = 17,
        /// <summary>背包扩到 Value 格。</summary>
        BagExpanded = 18,
        /// <summary>交付订单 Target 扣掉一个棋子 Piece：Source 是棋盘格；取自背包时 Source 为 -1，Value 是它在指令执行前的背包位置。</summary>
        PieceDelivered = 19,
        /// <summary>订单 Target 完成，Value 是它在当天订单序列里的位置；奖励事件紧随其后。</summary>
        OrderDelivered = 20,
        /// <summary>第 Value 个经营日的日奖励可以领取：订单全部完成，有明星日程的经营日还已拍下当天照片（随拍照发出）。</summary>
        DayRewardReady = 21,
        /// <summary>领取了第 Source 个经营日的日奖励，经营日变为 Value；日奖励和遮罩解开的事件紧随其后，新订单取日奖励表。</summary>
        DayAdvanced = 22,
        /// <summary>货架换成第 Value 版；Piece 为 1 是付费刷新，0 是商城结算（自动刷新）。</summary>
        ShelfRefreshed = 23,
        /// <summary>拍下第 Source 个经营日的日程照片，Value 是选项；日奖励可领取事件紧随其后。</summary>
        SchedulePhotoRecorded = 24,
        /// <summary>领取了最后一个配置日（第 Source 个经营日）的日奖励，全部完成，经营日仍为 Value；日奖励的事件紧随其后，不发换天事件。</summary>
        AllDaysCompleted = 25,
        /// <summary>道具生效：Source 的道具 Piece（被拖的那件）用在 Target，Value 是效果种类（<see cref="MergeToolEffect"/>）。</summary>
        ToolUsed = 40,
        /// <summary>叠放的第二件道具 Piece 一起用掉：Source 是它所在的格，Target 是落点格。</summary>
        SecondToolUsed = 41,
        /// <summary>道具把 Source 的棋子合进 Target，Piece 是合成结果，Value 是第几轮（从 1 起）。</summary>
        ToolMerged = 42,
        /// <summary>Source（同 Target）的棋子 Piece 被卷入：Value 为 1 时被扣掉，0 时飞回原格。</summary>
        PieceSwept = 43,
        /// <summary>道具产出棋子 Piece 到 Target，进临时奖励仓时 Target 为 -1；Value 是序号。入仓只发这一条，不另发 <see cref="RewardStored"/>。</summary>
        ToolProduced = 44,
        /// <summary>
        /// 蝴蝶补件：Source 的材料变成订单 Value 缺的棋子 Piece，落在 Target。
        /// 蝶加造型机时 Source 是区域中心格，进临时奖励仓时 Target 为 -1，不另发 <see cref="ToolProduced"/>、<see cref="RewardStored"/>。
        /// </summary>
        ButterflyFilled = 70,
        /// <summary>升级派对：Source 是触发的格子，Piece 是合成结果，Value 是升级件数（可以为 0）；每件的升级事件紧随其后。</summary>
        PartyStarted = 60,
        /// <summary>升级派对把 Target 的棋子 Value 换成 Piece；Source 是触发的格子。</summary>
        PartyPieceUpgraded = 61,
        /// <summary>应援星增加：Piece 是当前星数，Value 是目标星数。交付订单时排在订单奖励之后。</summary>
        AssistStarAdded = 50,
        /// <summary>打开了累计第 Value 盒应援礼盒；每件内容的发放事件紧随其后。</summary>
        AssistBoxOpened = 51,
        /// <summary>应援礼盒的第 Value 件（从 0 起）棋子 Piece 放到 Target；Target 为 -1 表示进了临时奖励仓。</summary>
        AssistGiftGiven = 52
    }

    /// <summary>
    /// 已提交的事实。字段含义见 <see cref="MergeEventKind"/>，不用的字段为 -1（格子）或 0。
    /// 读方按含义用具名读取面；读取面不检查事件类型，类型不符时按原字段换算返回。原字段只用于存储、复制和序列化。
    /// </summary>
    public readonly struct MergeEvent : IEquatable<MergeEvent>
    {
        public MergeEventKind Kind { get; }
        public int Source { get; }
        public int Target { get; }
        public int Piece { get; }
        public int Value { get; }

        /// <summary>资源变化：变化的资源。</summary>
        public RewardType ResourceType => (RewardType)Piece;
        /// <summary>资源变化：变化量，负数为花费；入临时奖励仓：件数。</summary>
        public int Amount => Value;
        /// <summary>棋子出现：是否带气泡。</summary>
        public bool IsBubble => Value == 1;
        /// <summary>格子状态变化：新状态。</summary>
        public CellState NewState => (CellState)Value;
        /// <summary>处置：出售得到的金币，删除为 0。</summary>
        public int SoldGold => Value;
        /// <summary>交换：到达 Source 的棋子。</summary>
        public int SwappedPiece => Value;
        /// <summary>入包、出包、从背包交付：背包位置。</summary>
        public int BagIndex => Value;
        /// <summary>背包扩容：扩容后的格数。</summary>
        public int BagSlots => Value;
        /// <summary>交付扣棋子、订单完成：订单 ID。</summary>
        public int OrderId => Target;
        /// <summary>订单完成：在当天订单序列里的位置。</summary>
        public int OrderIndex => Value;
        /// <summary>日奖励可领：完成的经营日；换天：新的经营日。</summary>
        public int Day => Value;
        /// <summary>换天、全部完成：领取日奖励的经营日。</summary>
        public int FinishedDay => Source;
        /// <summary>货架刷新：新的货架版本。</summary>
        public int ShelfRevision => Value;
        /// <summary>货架刷新：付费刷新为 true，商城结算为 false。</summary>
        public bool PaidRefresh => Piece == 1;
        /// <summary>道具生效：效果种类。</summary>
        public MergeToolEffect ToolEffect => (MergeToolEffect)Value;
        /// <summary>道具合成：第几轮，从 1 起。</summary>
        public int MergeRound => Value;
        /// <summary>卷入：被扣掉为 true，飞回原格为 false。</summary>
        public bool SweptAway => Value == 1;
        /// <summary>道具产物：序号。</summary>
        public int ProductIndex => Value;
        /// <summary>蝴蝶补件：补的是哪张订单。</summary>
        public int FilledOrderId => Value;
        /// <summary>升级派对：升级件数。</summary>
        public int UpgradeCount => Value;
        /// <summary>派对升级一件：升级前的棋子。</summary>
        public int UpgradedFrom => Value;
        /// <summary>应援加星：加完后的星数。</summary>
        public int AssistStars => Piece;
        /// <summary>应援加星：目标星数。</summary>
        public int AssistTarget => Value;
        /// <summary>打开礼盒：累计第几盒。</summary>
        public int AssistBox => Value;
        /// <summary>礼盒发放：第几件，从 0 起。</summary>
        public int GiftIndex => Value;

        public MergeEvent(MergeEventKind kind, int source, int target, int piece, int value)
        {
            Kind = kind;
            Source = source;
            Target = target;
            Piece = piece;
            Value = value;
        }

        public bool Equals(MergeEvent other) => Kind == other.Kind && Source == other.Source &&
            Target == other.Target && Piece == other.Piece && Value == other.Value;
        public override bool Equals(object obj) => obj is MergeEvent other && Equals(other);
        public override int GetHashCode() => (((((int)Kind * 397 ^ Source) * 397 ^ Target) * 397) ^ Piece) * 397 ^ Value;
    }

    /// <summary>一条指令的结果：被拒绝时状态不变、没有事件；通过时事件按发生顺序排列。</summary>
    public readonly struct MergeOutcome
    {
        private static readonly MergeEvent[] s_none = new MergeEvent[0];

        public MergeRejection Rejection { get; }
        public MergeEvent[] Events { get; }
        public bool Accepted => Rejection == MergeRejection.None;

        internal MergeOutcome(MergeRejection rejection, MergeEvent[] events)
        {
            Rejection = rejection;
            Events = events ?? s_none;
        }
    }
}
