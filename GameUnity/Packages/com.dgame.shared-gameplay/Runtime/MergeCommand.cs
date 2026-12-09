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
        /// <summary>GM 指令的参数不对：棋子表里没有这个棋子、指定的目标格不是空格、气泡秒数为负。</summary>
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
        /// <summary>日奖励还不能领取：当天订单没有全部完成，或已是最后一个配置日。</summary>
        DayRewardNotReady
    }

    /// <summary>取值与协议的 MergeCommandKind 相同。</summary>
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
        ClaimDayReward = 17
    }

    /// <summary>指令带哪一组参数。同步协议里每种形状对应一个参数消息，各宿主按形状编解码。</summary>
    public enum MergeCommandShape
    {
        /// <summary>没有参数。</summary>
        None,
        /// <summary>A 是格子。</summary>
        Cell,
        /// <summary>A 是源格，B 是目标格。</summary>
        Drag,
        /// <summary>A 是背包位置，B 是目标格。</summary>
        TakeFromBag,
        /// <summary>A 是棋子 ID。</summary>
        ClaimReward,
        /// <summary>A 是格子，B 是棋子 ID，C 是气泡秒数。</summary>
        GmPutPiece,
        /// <summary>A 是棋子 ID。</summary>
        GmStoreReward,
        /// <summary>A 是订单 ID。</summary>
        DeliverOrder
    }

    /// <summary>
    /// 一条玩家指令。<see cref="A"/>、<see cref="B"/>、<see cref="C"/> 的含义由类型决定（见 <see cref="ShapeOf"/>），
    /// 用工厂方法创建；从协议或回放还原时用 <see cref="Create"/>。
    /// </summary>
    public readonly struct MergeCommand : IEquatable<MergeCommand>
    {
        /// <summary><see cref="TakeFromBag"/>、<see cref="GmPutPiece"/> 的目标格取这个值时，放到行优先第一个空格。</summary>
        public const int FirstEmptyCell = -1;

        public MergeCommandType Kind { get; }
        public int A { get; }
        public int B { get; }
        public int C { get; }
        /// <summary>GM 指令用来直接生成验收所需的局面，宿主不允许时被拒绝。</summary>
        public bool IsGm => Kind == MergeCommandType.GmPutPiece || Kind == MergeCommandType.GmStoreReward;

        private MergeCommand(MergeCommandType kind, int a, int b, int c = 0)
        {
            Kind = kind;
            A = a;
            B = b;
            C = c;
        }

        /// <summary>这种指令带哪一组参数；未知的类型抛出异常。</summary>
        public static MergeCommandShape ShapeOf(MergeCommandType kind)
        {
            switch (kind)
            {
                case MergeCommandType.Undo:
                case MergeCommandType.ExpandBag:
                case MergeCommandType.ClaimDayReward:
                    return MergeCommandShape.None;
                case MergeCommandType.TapEmitter:
                case MergeCommandType.SkipCharge:
                case MergeCommandType.ReleaseBubble:
                case MergeCommandType.PopBubble:
                case MergeCommandType.CollectResource:
                case MergeCommandType.Sell:
                case MergeCommandType.Delete:
                case MergeCommandType.StoreToBag:
                    return MergeCommandShape.Cell;
                case MergeCommandType.Drag:
                    return MergeCommandShape.Drag;
                case MergeCommandType.TakeFromBag:
                    return MergeCommandShape.TakeFromBag;
                case MergeCommandType.ClaimReward:
                    return MergeCommandShape.ClaimReward;
                case MergeCommandType.GmPutPiece:
                    return MergeCommandShape.GmPutPiece;
                case MergeCommandType.GmStoreReward:
                    return MergeCommandShape.GmStoreReward;
                case MergeCommandType.DeliverOrder:
                    return MergeCommandShape.DeliverOrder;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown command kind.");
            }
        }

        /// <summary>
        /// 按类型和原始参数还原指令，参数含义见 <see cref="MergeCommandShape"/>。
        /// 未知的类型、给了这种指令不用的参数时抛出 <see cref="ArgumentException"/>。
        /// </summary>
        public static MergeCommand Create(MergeCommandType kind, int a = 0, int b = 0, int c = 0)
        {
            var shape = ShapeOf(kind);
            int used = shape == MergeCommandShape.None ? 0
                : shape == MergeCommandShape.GmPutPiece ? 3
                : shape == MergeCommandShape.Drag || shape == MergeCommandShape.TakeFromBag ? 2
                : 1;
            if ((used < 1 && a != 0) || (used < 2 && b != 0) || (used < 3 && c != 0))
                throw new ArgumentException($"{kind} takes {used} parameter(s).");
            return new MergeCommand(kind, a, b, c);
        }

        /// <summary>把源格的棋子拖到目标格：依次按移动、合成、交换判定。</summary>
        public static MergeCommand Drag(int source, int target) => new MergeCommand(MergeCommandType.Drag, source, target);

        /// <summary>点击手动发射器：扣体力，从掉落袋抽一个棋子放到最近的空格。</summary>
        public static MergeCommand TapEmitter(int cell) => new MergeCommand(MergeCommandType.TapEmitter, cell, 0);

        /// <summary>花钻石补满发射器最快恢复的那一层。</summary>
        public static MergeCommand SkipCharge(int cell) => new MergeCommand(MergeCommandType.SkipCharge, cell, 0);

        /// <summary>花钻石释放气泡，保留原棋子。</summary>
        public static MergeCommand ReleaseBubble(int cell) => new MergeCommand(MergeCommandType.ReleaseBubble, cell, 0);

        /// <summary>戳破气泡，变成替换棋子。</summary>
        public static MergeCommand PopBubble(int cell) => new MergeCommand(MergeCommandType.PopBubble, cell, 0);

        /// <summary>收取资源棋子。</summary>
        public static MergeCommand CollectResource(int cell) => new MergeCommand(MergeCommandType.CollectResource, cell, 0);

        /// <summary>出售处置方式为出售的棋子，按售价加金币；可撤销。</summary>
        public static MergeCommand Sell(int cell) => new MergeCommand(MergeCommandType.Sell, cell, 0);

        /// <summary>删除处置方式为删除的棋子；可撤销。</summary>
        public static MergeCommand Delete(int cell) => new MergeCommand(MergeCommandType.Delete, cell, 0);

        /// <summary>撤销最近一次出售或删除：棋子回到原格，出售得到的金币扣回。</summary>
        public static MergeCommand Undo() => new MergeCommand(MergeCommandType.Undo, 0, 0);

        /// <summary>把普通格上的棋子放进背包末尾。</summary>
        public static MergeCommand StoreToBag(int cell) => new MergeCommand(MergeCommandType.StoreToBag, cell, 0);

        /// <summary>
        /// 把背包第 <paramref name="bagIndex"/> 个棋子取到空格 <paramref name="target"/>，
        /// <see cref="FirstEmptyCell"/> 为行优先第一个空格；其余棋子前移。
        /// </summary>
        public static MergeCommand TakeFromBag(int bagIndex, int target = FirstEmptyCell) =>
            new MergeCommand(MergeCommandType.TakeFromBag, bagIndex, target);

        /// <summary>花钻石给背包加一格，价格按扩容表。</summary>
        public static MergeCommand ExpandBag() => new MergeCommand(MergeCommandType.ExpandBag, 0, 0);

        /// <summary>从临时奖励仓领取该棋子最后入仓的那一个，放到行优先第一个空格。</summary>
        public static MergeCommand ClaimReward(int pieceId) => new MergeCommand(MergeCommandType.ClaimReward, pieceId, 0);

        /// <summary>
        /// GM：在空格 <paramref name="cell"/> 上生成一个棋子，<see cref="FirstEmptyCell"/> 为行优先第一个空格；
        /// <paramref name="bubbleSeconds"/> 大于 0 时是这么多秒后到期的气泡。
        /// </summary>
        public static MergeCommand GmPutPiece(int cell, int pieceId, int bubbleSeconds) =>
            new MergeCommand(MergeCommandType.GmPutPiece, cell, pieceId, bubbleSeconds);

        /// <summary>GM：往临时奖励仓放一个棋子。</summary>
        public static MergeCommand GmStoreReward(int pieceId) => new MergeCommand(MergeCommandType.GmStoreReward, pieceId, 0);

        /// <summary>
        /// 交付当天的一个订单：需求按棋盘上可交付的格子加背包合计，先扣棋盘（按 X、再按 Y），不足再按背包位置升序扣。
        /// </summary>
        public static MergeCommand DeliverOrder(int orderId) => new MergeCommand(MergeCommandType.DeliverOrder, orderId, 0);

        /// <summary>领取日奖励并换天：发放刚完成那一天的日奖励，经营日加 1，解开到期的经营日遮罩，装入新一天的订单。</summary>
        public static MergeCommand ClaimDayReward() => new MergeCommand(MergeCommandType.ClaimDayReward, 0, 0);

        public bool Equals(MergeCommand other) => Kind == other.Kind && A == other.A && B == other.B && C == other.C;
        public override bool Equals(object obj) => obj is MergeCommand other && Equals(other);
        public override int GetHashCode() => (((int)Kind * 397 ^ A) * 397 ^ B) * 397 ^ C;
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
        /// <summary>棋子 Piece 出现在 Target；Source 是来源格（发射器、合成目标格），GM 生成的为 -1。Value 大于 0 时是气泡，值为气泡秒数。</summary>
        PieceSpawned = 7,
        /// <summary>Target 的气泡被释放，原棋子 Piece 留下。</summary>
        BubbleReleased = 8,
        /// <summary>Target 的气泡变成替换棋子 Piece；Value 为 1 是到期，0 是戳破。</summary>
        BubbleEnded = 9,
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
        /// <summary>第 Value 个经营日的订单全部完成，日奖励可以领取。</summary>
        DayRewardReady = 21,
        /// <summary>领取了第 Source 个经营日的日奖励，经营日变为 Value；日奖励和遮罩解开的事件紧随其后，新订单取日奖励表。</summary>
        DayAdvanced = 22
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
        /// <summary>棋子出现：气泡秒数，0 为不是气泡。</summary>
        public int BubbleSeconds => Value;
        /// <summary>格子状态变化：新状态。</summary>
        public CellState NewState => (CellState)Value;
        /// <summary>气泡结束：到期为 true，戳破为 false。</summary>
        public bool Expired => Value == 1;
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
        /// <summary>换天：领取日奖励的经营日。</summary>
        public int FinishedDay => Source;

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
