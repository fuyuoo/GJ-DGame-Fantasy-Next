using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace DGame.SharedGameplay
{
    public enum PieceKind
    {
        Product = 1,
        Emitter = 2,
        Prerequisite = 3,
        Resource = 4,
        /// <summary>道具棋子：不能合成、不可处置，可入包和进临时奖励仓。</summary>
        Tool = 5
    }

    public enum PieceDisposal
    {
        None = 0,
        Sell = 1,
        Delete = 2
    }

    /// <summary>发射器的发射方式，与棋子表 <c>EmitMode</c>（Luban 枚举 MergeEmitMode）同值。</summary>
    public enum EmitMode
    {
        /// <summary>点击扣体力产出。</summary>
        Manual = 1,
        /// <summary>自己补满八邻空格，体力按 <see cref="MergeSettings.AutoEmitterStaminaCost"/>。</summary>
        Auto = 2
    }

    public enum RewardType
    {
        Stamina = 1,
        Gold = 2,
        Diamond = 3,
        Piece = 4
    }

    public enum CellState
    {
        Empty = 1,
        Normal = 2,
        Bubble = 3,
        HalfMask = 4,
        DayMask = 5,
        NormalMask = 6,
        RewardMask = 7
    }

    /// <summary>棋盘表的一行，由宿主从 Luban 生成表逐字段复制。</summary>
    public sealed class MergeBoardRow
    {
        public int Id { get; }
        public int Width { get; }
        public int Height { get; }
        public string StateId { get; }
        public string Version { get; }
        public int Seed { get; }

        public MergeBoardRow(int id, int width, int height, string stateId, string version, int seed)
        {
            Id = id;
            Width = width;
            Height = height;
            StateId = stateId;
            Version = version;
            Seed = seed;
        }
    }

    /// <summary>一组开局教学合成：两格的坐标（从 0 起）和两格上的棋子，方向为正向。</summary>
    public readonly struct OpeningMerge
    {
        public int SourceX { get; }
        public int SourceY { get; }
        public int TargetX { get; }
        public int TargetY { get; }
        public int PieceId { get; }

        public OpeningMerge(int sourceX, int sourceY, int targetX, int targetY, int pieceId)
        {
            SourceX = sourceX;
            SourceY = sourceY;
            TargetX = targetX;
            TargetY = targetY;
            PieceId = pieceId;
        }
    }

    /// <summary>首件固定：<see cref="Day"/> 当天第一次点 <see cref="EmitterId"/> 时固定产出 <see cref="PieceId"/>。</summary>
    public sealed class FirstEmission
    {
        public int Day { get; }
        public int EmitterId { get; }
        public int PieceId { get; }

        public FirstEmission(int day, int emitterId, int pieceId)
        {
            Day = day;
            EmitterId = emitterId;
            PieceId = pieceId;
        }
    }

    /// <summary>GameConfig 杂项表。时间单位为秒，价格单位为钻石。</summary>
    public sealed class MergeSettings
    {
        public int StaminaMax { get; }
        public int StaminaRecoverSeconds { get; }
        public int EmitterStaminaCost { get; }
        /// <summary>自动发射器每件产出（自动补位、手动点击）消耗的体力。</summary>
        public int AutoEmitterStaminaCost { get; }
        public int InitialStamina { get; }
        public int InitialGold { get; }
        public int InitialDiamond { get; }
        public IReadOnlyList<int> SkipChargePrices { get; }
        public int SkipChargeMinPrice { get; }
        public int BackpackInitialSlots { get; }
        public int BackpackMaxSlots { get; }
        public int CommandTimeToleranceSeconds { get; }
        /// <summary>同时在场的订单数上限。</summary>
        public int ActiveOrderLimit { get; }
        /// <summary>订单金币单价：每件 1 级棋子的金币，每高一级翻倍。</summary>
        public int OrderGoldPerLevelOne { get; }
        /// <summary>戳破气泡得到的金币。</summary>
        public int BubblePopGold { get; }
        /// <summary>第 1 天的教学合成，按先后排列；空为没有。</summary>
        public IReadOnlyList<OpeningMerge> OpeningMerges { get; }
        /// <summary>null 为没有这条规则。</summary>
        public FirstEmission FirstEmission { get; }
        /// <summary>升级派对开放日：经营日不小于它才触发。</summary>
        public int PartyUnlockDay { get; }
        /// <summary>升级派对触发等级：拖动合成的结果不小于它，每个等级触发一次，所有链共用。</summary>
        public int PartyTriggerLevel { get; }
        /// <summary>升级派对目标等级：低于它的普通产品升到这一级，链不够高时到链顶。</summary>
        public int PartyTargetLevel { get; }

        public MergeSettings(int staminaMax, int staminaRecoverSeconds, int emitterStaminaCost,
            int autoEmitterStaminaCost, int initialStamina, int initialGold, int initialDiamond,
            IReadOnlyList<int> skipChargePrices, int skipChargeMinPrice,
            int backpackInitialSlots, int backpackMaxSlots, int commandTimeToleranceSeconds, int activeOrderLimit,
            int orderGoldPerLevelOne, int bubblePopGold, IReadOnlyList<OpeningMerge> openingMerges, FirstEmission firstEmission,
            int partyUnlockDay, int partyTriggerLevel, int partyTargetLevel)
        {
            StaminaMax = staminaMax;
            StaminaRecoverSeconds = staminaRecoverSeconds;
            EmitterStaminaCost = emitterStaminaCost;
            AutoEmitterStaminaCost = autoEmitterStaminaCost;
            InitialStamina = initialStamina;
            InitialGold = initialGold;
            InitialDiamond = initialDiamond;
            SkipChargePrices = skipChargePrices;
            SkipChargeMinPrice = skipChargeMinPrice;
            BackpackInitialSlots = backpackInitialSlots;
            BackpackMaxSlots = backpackMaxSlots;
            CommandTimeToleranceSeconds = commandTimeToleranceSeconds;
            ActiveOrderLimit = activeOrderLimit;
            OrderGoldPerLevelOne = orderGoldPerLevelOne;
            BubblePopGold = bubblePopGold;
            OpeningMerges = openingMerges;
            FirstEmission = firstEmission;
            PartyUnlockDay = partyUnlockDay;
            PartyTriggerLevel = partyTriggerLevel;
            PartyTargetLevel = partyTargetLevel;
        }
    }

    /// <summary>货架首购折扣的一档：<see cref="Discount"/> 为万分比（现价 = 原价 × 折扣 / 10000），按权重抽取。</summary>
    public readonly struct ShelfDiscount
    {
        public int Discount { get; }
        public int Weight { get; }

        public ShelfDiscount(int discount, int weight)
        {
            Discount = discount;
            Weight = weight;
        }
    }

    /// <summary>
    /// 商城配置表的货架字段（spec #200），对应表里以 Shelf 开头的列（属性名去掉前缀）。
    /// 价格单位为钻石，时间单位为秒，概率与折扣为万分比。
    /// </summary>
    public sealed class MergeShelfSettings
    {
        /// <summary>打折格数的选项数：0、1、2 格各一个权重。</summary>
        public const int DiscountSlotOptions = 3;

        /// <summary>经营日不小于它时货架出现。</summary>
        public int UnlockDay { get; }
        /// <summary>自动刷新间隔，刷新点序号 = 逻辑时间 / 间隔（对齐 Unix 时间网格）。</summary>
        public int RefreshSeconds { get; }
        /// <summary>付费刷新阶梯价，按付费刷新次数逐档上涨，末档封顶。</summary>
        public IReadOnlyList<int> RefreshPrices { get; }
        /// <summary>6 格各自的限购次数。</summary>
        public IReadOnlyList<int> PurchaseLimits { get; }
        /// <summary>没有订单缺口时卖的棋子，也用于去重补位，按配置顺序取用。</summary>
        public IReadOnlyList<int> FallbackPool { get; }
        /// <summary>“只差一个”的候选在第 1–5 格抽取时的权重，其余候选为 1。</summary>
        public int LastOneWeight { get; }
        /// <summary>第 1–5 格改卖低一级的概率（万分比）。</summary>
        public int LowerLevelChance { get; }
        /// <summary>打折 0、1、2 格的权重。</summary>
        public IReadOnlyList<int> DiscountSlotWeights { get; }
        public IReadOnlyList<ShelfDiscount> Discounts { get; }

        public MergeShelfSettings(int unlockDay, int refreshSeconds, IReadOnlyList<int> refreshPrices,
            IReadOnlyList<int> purchaseLimits, IReadOnlyList<int> fallbackPool, int lastOneWeight, int lowerLevelChance,
            IReadOnlyList<int> discountSlotWeights, IReadOnlyList<ShelfDiscount> discounts)
        {
            UnlockDay = unlockDay;
            RefreshSeconds = refreshSeconds;
            RefreshPrices = refreshPrices;
            PurchaseLimits = purchaseLimits;
            FallbackPool = fallbackPool;
            LastOneWeight = lastOneWeight;
            LowerLevelChance = lowerLevelChance;
            DiscountSlotWeights = discountSlotWeights;
            Discounts = discounts;
        }
    }

    /// <summary>商城配置表（单行）：体力商品、日重置与货架。价格单位为钻石，时间单位为秒，概率为万分比。</summary>
    public sealed class MergeShopSettings
    {
        /// <summary>货架格数，每格限购各占一项。</summary>
        public const int ShelfSlots = 6;
        /// <summary>万分比的满值（100%）：概率与折扣的单位。</summary>
        public const int BasisPoints = 10000;

        /// <summary>买体力指令的参数 A。</summary>
        public int StaminaProductId { get; }
        public int StaminaPerPurchase { get; }
        /// <summary>永久免费次数，日重置不恢复。</summary>
        public int StaminaFreePurchases { get; }
        /// <summary>阶梯价，按购买次数逐档上涨，末档封顶，日重置后回第一档。</summary>
        public IReadOnlyList<int> StaminaPrices { get; }
        /// <summary>买完体力不能超过的值，可以高于自然恢复上限。</summary>
        public int StaminaCapAfterPurchase { get; }
        /// <summary>业务日起点相对 UTC 0 点的秒数。</summary>
        public int DayResetOffsetSeconds { get; }
        public MergeShelfSettings Shelf { get; }

        public MergeShopSettings(int staminaProductId, int staminaPerPurchase, int staminaFreePurchases,
            IReadOnlyList<int> staminaPrices, int staminaCapAfterPurchase, int dayResetOffsetSeconds, MergeShelfSettings shelf)
        {
            StaminaProductId = staminaProductId;
            StaminaPerPurchase = staminaPerPurchase;
            StaminaFreePurchases = staminaFreePurchases;
            StaminaPrices = staminaPrices;
            StaminaCapAfterPurchase = staminaCapAfterPurchase;
            DayResetOffsetSeconds = dayResetOffsetSeconds;
            Shelf = shelf;
        }
    }

    /// <summary>合成后掉落的一项。<see cref="PieceId"/> 为 0 表示不掉落。</summary>
    public readonly struct PieceDrop
    {
        public int PieceId { get; }
        public int Weight { get; }
        /// <summary>掉在棋盘上时是否带气泡。</summary>
        public bool IsBubble { get; }

        public PieceDrop(int pieceId, int weight, bool isBubble)
        {
            PieceId = pieceId;
            Weight = weight;
            IsBubble = isBubble;
        }
    }

    /// <summary>一种棋子和它的数量：掉落袋的一项，或订单的一个需求项。</summary>
    public readonly struct PieceCount
    {
        public int PieceId { get; }
        public int Count { get; }

        public PieceCount(int pieceId, int count)
        {
            PieceId = pieceId;
            Count = count;
        }
    }

    /// <summary>奖励条目。<see cref="PieceId"/> 只在类型为棋子时有效。</summary>
    public readonly struct RewardEntry
    {
        public RewardType Type { get; }
        public int PieceId { get; }
        public int Count { get; }

        public RewardEntry(RewardType type, int pieceId, int count)
        {
            Type = type;
            PieceId = pieceId;
            Count = count;
        }
    }

    /// <summary>棋子表一行里只对发射器有效的字段：发射方式、掉落袋、层数与充能。</summary>
    public sealed class MergeEmitterRule
    {
        /// <summary>null 为没填；发射器必填，非发射器不能填（规则校验报错）。</summary>
        public EmitMode? Mode { get; }
        public IReadOnlyList<PieceCount> DropBag { get; }
        public int UsesPerLayer { get; }
        public int Layers { get; }
        public int ChargeSeconds { get; }
        public int SkipChargeFactor { get; }
        /// <summary>0 为耗尽后保留。</summary>
        public int DepletedPieceId { get; }

        public MergeEmitterRule(EmitMode? mode, IReadOnlyList<PieceCount> dropBag, int usesPerLayer, int layers,
            int chargeSeconds, int skipChargeFactor, int depletedPieceId)
        {
            Mode = mode;
            DropBag = dropBag;
            UsesPerLayer = usesPerLayer;
            Layers = layers;
            ChargeSeconds = chargeSeconds;
            SkipChargeFactor = skipChargeFactor;
            DepletedPieceId = depletedPieceId;
        }
    }

    /// <summary>棋子表的一行。资源类型、资源收取值只对资源棋子有效。</summary>
    public sealed class MergePiece
    {
        public int Id { get; }
        public PieceKind Kind { get; }
        /// <summary>资源棋子收取时增加的资源：体力、金币或钻石；非资源棋子为 null。</summary>
        public RewardType? ResourceType { get; }
        public int Level { get; }
        public int ChainId { get; }
        /// <summary>0 为链顶。</summary>
        public int MergeResultId { get; }
        public int ResourceValue { get; }
        /// <summary>气泡标价（钻石）；释放时最低收 1，见 <see cref="MergeGame.BubbleReleasePrice"/>。</summary>
        public int BubbleReleasePrice { get; }
        public PieceDisposal Disposal { get; }
        public int SellPrice { get; }
        /// <summary>商城货架售价（钻石），0 为不上架。</summary>
        public int ShopDiamondPrice { get; }
        /// <summary>商城钻石价大于 0 才能上货架。棋子表手工维护，不上架的（含 1 级棋子）填 0。</summary>
        public bool ShelfSellable => ShopDiamondPrice > 0;
        public IReadOnlyList<PieceDrop> AfterMergeDrops { get; }
        /// <summary>非发射器为 null；发射方式见 <see cref="MergeEmitterRule.Mode"/>。</summary>
        public MergeEmitterRule Emitter { get; }

        public MergePiece(int id, PieceKind kind, RewardType? resourceType, int level, int chainId, int mergeResultId,
            int resourceValue, int bubbleReleasePrice, PieceDisposal disposal, int sellPrice, int shopDiamondPrice,
            IReadOnlyList<PieceDrop> afterMergeDrops, MergeEmitterRule emitter)
        {
            ShopDiamondPrice = shopDiamondPrice;
            Id = id;
            Kind = kind;
            ResourceType = resourceType;
            Level = level;
            ChainId = chainId;
            MergeResultId = mergeResultId;
            ResourceValue = resourceValue;
            BubbleReleasePrice = bubbleReleasePrice;
            Disposal = disposal;
            SellPrice = sellPrice;
            AfterMergeDrops = afterMergeDrops;
            Emitter = emitter;
        }
    }

    /// <summary>格子状态表的一行：该状态下各操作的开关。</summary>
    public sealed class MergeCellStateRule
    {
        public CellState State { get; }
        public bool CanMove { get; }
        public bool CanMerge { get; }
        /// <summary>可激活：点击发射、跳过充能、收取资源、自动补位。</summary>
        public bool CanActivate { get; }
        /// <summary>可处置：出售、删除。</summary>
        public bool CanDispose { get; }
        /// <summary>可入包。</summary>
        public bool CanStore { get; }
        public bool CanDrag { get; }
        public bool CanTarget { get; }
        public bool CanSubmitOrder { get; }
        /// <summary>解开或转化后的状态，null 为不转化。</summary>
        public CellState? NextState { get; }

        public MergeCellStateRule(CellState state, bool canMove, bool canMerge, bool canActivate, bool canDispose,
            bool canStore, bool canDrag, bool canTarget, bool canSubmitOrder, CellState? nextState)
        {
            State = state;
            CanMove = canMove;
            CanMerge = canMerge;
            CanActivate = canActivate;
            CanDispose = canDispose;
            CanStore = canStore;
            CanDrag = canDrag;
            CanTarget = canTarget;
            CanSubmitOrder = canSubmitOrder;
            NextState = nextState;
        }
    }

    /// <summary>初始棋盘表的一格。</summary>
    public sealed class MergeInitialCell
    {
        public int Id { get; }
        public int X { get; }
        public int Y { get; }
        /// <summary>0 为没有棋子。</summary>
        public int PieceId { get; }
        public CellState State { get; }
        /// <summary>经营日遮罩解开的经营日。</summary>
        public int UnlockDay { get; }
        public IReadOnlyList<RewardEntry> Rewards { get; }

        public MergeInitialCell(int id, int x, int y, int pieceId, CellState state, int unlockDay,
            IReadOnlyList<RewardEntry> rewards)
        {
            Id = id;
            X = x;
            Y = y;
            PieceId = pieceId;
            State = state;
            UnlockDay = unlockDay;
            Rewards = rewards;
        }
    }

    /// <summary>背包扩到 <see cref="Slots"/> 格的钻石价。</summary>
    public readonly struct MergeBackpackExpansion
    {
        public int Slots { get; }
        public int DiamondPrice { get; }

        public MergeBackpackExpansion(int slots, int diamondPrice)
        {
            Slots = slots;
            DiamondPrice = diamondPrice;
        }
    }

    /// <summary>订单表的一行：交付需要的棋子和交付时的额外奖励；金币按棋子等级算，不在表里配。</summary>
    public sealed class MergeOrder
    {
        public int Id { get; }
        public IReadOnlyList<PieceCount> Requirements { get; }
        public IReadOnlyList<RewardEntry> Rewards { get; }
        /// <summary>追加单的前置订单，0 为没有。</summary>
        public int AfterOrderId { get; }
        /// <summary>第一项需求的候选棋子，按优先顺序；空为需求固定。</summary>
        public IReadOnlyList<int> FirstNeedChoices { get; }

        public MergeOrder(int id, IReadOnlyList<PieceCount> requirements, IReadOnlyList<RewardEntry> rewards,
            int afterOrderId = 0, IReadOnlyList<int> firstNeedChoices = null)
        {
            Id = id;
            Requirements = requirements;
            Rewards = rewards;
            AfterOrderId = afterOrderId;
            FirstNeedChoices = firstNeedChoices ?? Array.Empty<int>();
        }
    }

    /// <summary>日奖励表的一行：某个经营日的订单序列和领取日奖励时发放的奖励。</summary>
    public sealed class MergeDay
    {
        public int Day { get; }
        public IReadOnlyList<RewardEntry> Rewards { get; }
        public IReadOnlyList<int> OrderIds { get; }

        public MergeDay(int day, IReadOnlyList<RewardEntry> rewards, IReadOnlyList<int> orderIds)
        {
            Day = day;
            Rewards = rewards;
            OrderIds = orderIds;
        }
    }

    public enum MergeRuleProblemKind
    {
        MissingTable,
        InvalidRowCount,
        MissingField,
        BadReference,
        Duplicate
    }

    /// <summary>规则配置的一处缺项，定位到表、行和字段。</summary>
    public readonly struct MergeRuleProblem
    {
        public MergeRuleProblemKind Kind { get; }
        public string Table { get; }
        public string Location { get; }

        public MergeRuleProblem(MergeRuleProblemKind kind, string table, string location)
        {
            Kind = kind;
            Table = table;
            Location = location;
        }

        public override string ToString() => $"{Kind} {Table}{Location}";
    }

    public sealed class MergeRulesException : Exception
    {
        public IReadOnlyList<MergeRuleProblem> Problems { get; }

        public MergeRulesException(IReadOnlyList<MergeRuleProblem> problems)
            : base("Merge rules are incomplete: " + string.Join("; ", problems))
        {
            Problems = problems;
        }
    }

    /// <summary>装配规则用的一组表，由宿主从 Luban 生成表转换后按名赋值。表不存在时留空。</summary>
    public sealed class MergeRuleSources
    {
        public IReadOnlyList<MergeBoardRow> Boards { get; set; }
        public MergeSettings Settings { get; set; }
        public IReadOnlyList<MergePiece> Pieces { get; set; }
        public IReadOnlyList<MergeCellStateRule> CellStates { get; set; }
        public IReadOnlyList<MergeInitialCell> InitialCells { get; set; }
        public IReadOnlyList<MergeBackpackExpansion> BackpackExpansions { get; set; }
        public IReadOnlyList<MergeOrder> Orders { get; set; }
        public IReadOnlyList<MergeDay> Days { get; set; }
        public IReadOnlyList<MergeSchedule> Schedules { get; set; }
        public MergeShopSettings Shop { get; set; }
        public MergeToolSettings Tools { get; set; }
        public MergeAssistSettings Assist { get; set; }
    }

    /// <summary>二合玩法的只读规则配置。三端宿主都从生成表经 <see cref="FromTables"/> 装配。</summary>
    public sealed class MergeRules
    {
        public const string BoardTable = "TbMergeBoardConfig";
        public const string SettingsTable = "TbGameConfig";
        public const string PieceTable = "TbMergePieceConfig";
        public const string CellStateTable = "TbMergeCellStateConfig";
        public const string InitialBoardTable = "TbMergeInitialBoardConfig";
        public const string BackpackExpandTable = "TbMergeBackpackExpandConfig";
        public const string OrderTable = "TbMergeOrderConfig";
        public const string DayRewardTable = "TbMergeDayRewardConfig";
        public const string ShopTable = "TbMergeShopConfig";
        public const string AssistTable = "TbMergeAssistConfig";
        /// <summary>棋子表里发射方式的列名，对应 <see cref="MergeEmitterRule.Mode"/>。</summary>
        private const string EmitModeField = "EmitMode";

        public string InitialStateId { get; }
        public int Width { get; }
        public int Height { get; }
        public int Seed { get; }
        public MergeSettings Settings { get; }
        public IReadOnlyDictionary<int, MergePiece> Pieces { get; }
        public IReadOnlyDictionary<CellState, MergeCellStateRule> CellStates { get; }
        /// <summary>按格子下标（Y × 宽 + X）排列的初始棋盘。</summary>
        public IReadOnlyList<MergeInitialCell> InitialBoard { get; }
        /// <summary>初始棋盘每格的棋子 ID，0 为没有棋子。</summary>
        public IReadOnlyList<int> InitialCells { get; }
        /// <summary>扩容后的格数 → 钻石价。</summary>
        public IReadOnlyDictionary<int, int> BackpackExpandPrices { get; }
        public IReadOnlyDictionary<int, MergeOrder> Orders { get; }
        /// <summary>按经营日升序排列，下标 0 是第 1 天。</summary>
        public IReadOnlyList<MergeDay> Days { get; }
        public const string ScheduleTable = "TbMergeScheduleConfig";
        public IReadOnlyDictionary<int, MergeSchedule> Schedules { get; }
        public MergeShopSettings Shop { get; }
        public const string ToolTable = "TbMergeToolConfig";
        public MergeToolSettings Tools { get; }
        public MergeAssistSettings Assist { get; }
        /// <summary>合成结果 → 合成出它的那颗棋子（唯一性由装配校验保证）。</summary>
        private readonly Dictionary<int, int> _lowerLevels;
        /// <summary>棋盘表版本加全部规则数据的指纹，三端一致才算同一份配置。</summary>
        public string ConfigurationVersion { get; }
        public string PlayVersion { get; }

        /// <summary>表为空时报缺表。有缺项时抛出 <see cref="MergeRulesException"/>，不返回部分装配的配置。</summary>
        public static MergeRules FromTables(MergeRuleSources sources)
        {
            var boards = sources.Boards;
            var settings = sources.Settings;
            var pieces = sources.Pieces;
            var cellStates = sources.CellStates;
            var initialCells = sources.InitialCells;
            var backpackExpansions = sources.BackpackExpansions;
            var orders = sources.Orders;
            var days = sources.Days;
            var shop = sources.Shop;
            var assist = sources.Assist;
            var schedules = sources.Schedules;
            var tools = sources.Tools;
            var problems = new List<MergeRuleProblem>();
            void Add(MergeRuleProblemKind kind, string table, string location)
                => problems.Add(new MergeRuleProblem(kind, table, location));
            bool Exists<T>(IReadOnlyList<T> rows, string table)
            {
                if (rows == null)
                    Add(MergeRuleProblemKind.MissingTable, table, string.Empty);
                else if (rows.Count == 0)
                    Add(MergeRuleProblemKind.InvalidRowCount, table, " rows=0");
                return rows != null && rows.Count > 0;
            }

            // 被引用的表缺失时只报缺表，不再逐行报坏引用。
            var pieceIds = Exists(pieces, PieceTable) ? new HashSet<int>(pieces.Select(piece => piece.Id)) : null;
            var states = Exists(cellStates, CellStateTable)
                ? new HashSet<CellState>(cellStates.Select(rule => rule.State))
                : null;
            void Require(bool present, string table, string location)
            {
                if (!present)
                    Add(MergeRuleProblemKind.MissingField, table, location);
            }
            void RequirePiece(int pieceId, bool optional, string table, string location)
            {
                if (pieceId == 0)
                    Require(optional, table, location);
                else if (pieceIds != null && !pieceIds.Contains(pieceId))
                    Add(MergeRuleProblemKind.BadReference, table, $"{location}={pieceId}");
            }
            void RequireRewards(IReadOnlyList<RewardEntry> rewards, string table, string location)
            {
                for (int i = 0; i < (rewards?.Count ?? 0); i++)
                {
                    var reward = rewards[i];
                    Require(reward.Count > 0, table, $"{location}[{i}].{nameof(reward.Count)}");
                    if (reward.Type == RewardType.Piece)
                        RequirePiece(reward.PieceId, false, table, $"{location}[{i}].{nameof(reward.PieceId)}");
                }
            }

            MergeBoardRow board = null;
            if (boards == null)
                Add(MergeRuleProblemKind.MissingTable, BoardTable, string.Empty);
            else if (boards.Count != 1)
                Add(MergeRuleProblemKind.InvalidRowCount, BoardTable, $" rows={boards.Count}");
            else
                board = boards[0];
            if (board != null)
            {
                string row = $"[{board.Id}].";
                Require(board.Width > 0, BoardTable, row + nameof(board.Width));
                Require(board.Height > 0, BoardTable, row + nameof(board.Height));
                Require(!string.IsNullOrWhiteSpace(board.StateId), BoardTable, row + nameof(board.StateId));
                Require(!string.IsNullOrWhiteSpace(board.Version), BoardTable, row + nameof(board.Version));
            }

            if (settings == null)
            {
                Add(MergeRuleProblemKind.MissingTable, SettingsTable, string.Empty);
            }
            else
            {
                Require(settings.StaminaMax > 0, SettingsTable, "." + nameof(settings.StaminaMax));
                Require(settings.StaminaRecoverSeconds > 0, SettingsTable, "." + nameof(settings.StaminaRecoverSeconds));
                Require(settings.EmitterStaminaCost >= 0, SettingsTable, "." + nameof(settings.EmitterStaminaCost));
                Require(settings.AutoEmitterStaminaCost >= 0, SettingsTable, "." + nameof(settings.AutoEmitterStaminaCost));
                Require(settings.InitialStamina >= 0, SettingsTable, "." + nameof(settings.InitialStamina));
                Require(settings.InitialGold >= 0, SettingsTable, "." + nameof(settings.InitialGold));
                Require(settings.InitialDiamond >= 0, SettingsTable, "." + nameof(settings.InitialDiamond));
                Require(settings.SkipChargeMinPrice >= 0, SettingsTable, "." + nameof(settings.SkipChargeMinPrice));
                Require(settings.CommandTimeToleranceSeconds >= 0, SettingsTable, "." + nameof(settings.CommandTimeToleranceSeconds));
                Require(settings.SkipChargePrices != null, SettingsTable, "." + nameof(settings.SkipChargePrices));
                Require(settings.BackpackInitialSlots >= 0 && settings.BackpackInitialSlots <= settings.BackpackMaxSlots,
                    SettingsTable, "." + nameof(settings.BackpackInitialSlots));
                Require(settings.ActiveOrderLimit >= 1, SettingsTable, "." + nameof(settings.ActiveOrderLimit));
                Require(settings.OrderGoldPerLevelOne >= 0, SettingsTable, "." + nameof(settings.OrderGoldPerLevelOne));
                Require(settings.BubblePopGold >= 0, SettingsTable, "." + nameof(settings.BubblePopGold));
                Require(settings.PartyUnlockDay >= 1, SettingsTable, "." + nameof(settings.PartyUnlockDay));
                Require(settings.PartyTriggerLevel >= 1, SettingsTable, "." + nameof(settings.PartyTriggerLevel));
                Require(settings.PartyTargetLevel >= 1, SettingsTable, "." + nameof(settings.PartyTargetLevel));
                Require(settings.OpeningMerges != null, SettingsTable, "." + nameof(settings.OpeningMerges));
                for (int i = 0; i < (settings.OpeningMerges?.Count ?? 0); i++)
                {
                    var merge = settings.OpeningMerges[i];
                    string at = $".{nameof(settings.OpeningMerges)}[{i}]";
                    RequirePiece(merge.PieceId, false, SettingsTable, $"{at}.{nameof(merge.PieceId)}");
                    // 链顶棋子没有合成结果，这一组永远不会触发。
                    if (pieces?.FirstOrDefault(piece => piece.Id == merge.PieceId) is { MergeResultId: 0 })
                        Add(MergeRuleProblemKind.BadReference, SettingsTable,
                            $"{at}.{nameof(merge.PieceId)}={merge.PieceId}.{nameof(MergePiece.MergeResultId)}=0");
                    bool sameCell = merge.SourceX == merge.TargetX && merge.SourceY == merge.TargetY;
                    if (sameCell || board != null &&
                        ((uint)merge.SourceX >= (uint)board.Width || (uint)merge.SourceY >= (uint)board.Height ||
                         (uint)merge.TargetX >= (uint)board.Width || (uint)merge.TargetY >= (uint)board.Height))
                        Add(MergeRuleProblemKind.BadReference, SettingsTable,
                            $"{at}=({merge.SourceX},{merge.SourceY})→({merge.TargetX},{merge.TargetY})");
                }
                if (settings.FirstEmission is FirstEmission first && pieceIds != null)
                {
                    string at = "." + nameof(settings.FirstEmission);
                    Require(first.Day >= 1, SettingsTable, $"{at}.{nameof(first.Day)}");
                    if (first.Day > days?.Count)
                        Add(MergeRuleProblemKind.BadReference, SettingsTable, $"{at}.{nameof(first.Day)}={first.Day}");
                    var bag = pieces.FirstOrDefault(piece => piece.Id == first.EmitterId)?.Emitter?.DropBag;
                    if (bag == null)
                        Add(MergeRuleProblemKind.BadReference, SettingsTable, $"{at}.{nameof(first.EmitterId)}={first.EmitterId}");
                    else if (bag.All(entry => entry.PieceId != first.PieceId))
                        Add(MergeRuleProblemKind.BadReference, SettingsTable, $"{at}.{nameof(first.PieceId)}={first.PieceId}");
                }
            }

            var autoEmitterIds = new HashSet<int>((pieces ?? Array.Empty<MergePiece>())
                .Where(piece => piece.Emitter?.Mode == EmitMode.Auto).Select(piece => piece.Id));
            // 合成结果 → 合成出它的棋子：货架的“低一级”按合成结果反查，必须唯一；装配通过后直接作为 LowerLevelOf 的映射。
            var mergeSources = new Dictionary<int, int>();
            foreach (var piece in pieces ?? Array.Empty<MergePiece>())
            {
                string row = $"[{piece.Id}].";
                var emitter = piece.Emitter;
                Require(piece.Level > 0, PieceTable, row + nameof(piece.Level));
                Require(piece.ChainId > 0, PieceTable, row + nameof(piece.ChainId));
                RequirePiece(piece.MergeResultId, true, PieceTable, row + nameof(piece.MergeResultId));
                if (piece.MergeResultId != 0 && !mergeSources.TryAdd(piece.MergeResultId, piece.Id))
                    Add(MergeRuleProblemKind.Duplicate, PieceTable, $"{row}{nameof(piece.MergeResultId)}={piece.MergeResultId}");
                Require(piece.ShopDiamondPrice >= 0, PieceTable, row + nameof(piece.ShopDiamondPrice));
                if (emitter != null)
                {
                    RequirePiece(emitter.DepletedPieceId, true, PieceTable, row + nameof(emitter.DepletedPieceId));
                    // 自动发射器不能耗尽成自动发射器：补位轮内换上的新发射器次数全满，会在同一轮接着补位。
                    if (emitter.Mode == EmitMode.Auto && autoEmitterIds.Contains(emitter.DepletedPieceId))
                        Add(MergeRuleProblemKind.BadReference, PieceTable,
                            $"{row}{nameof(emitter.DepletedPieceId)}={emitter.DepletedPieceId}");
                }
                Require(piece.Disposal != PieceDisposal.Sell || piece.SellPrice > 0, PieceTable, row + nameof(piece.SellPrice));
                Require(piece.AfterMergeDrops != null, PieceTable, row + nameof(piece.AfterMergeDrops));
                for (int i = 0; i < (piece.AfterMergeDrops?.Count ?? 0); i++)
                {
                    var drop = piece.AfterMergeDrops[i];
                    RequirePiece(drop.PieceId, true, PieceTable, $"{row}{nameof(piece.AfterMergeDrops)}[{i}]");
                    Require(drop.Weight >= 0, PieceTable, $"{row}{nameof(piece.AfterMergeDrops)}[{i}].{nameof(drop.Weight)}");
                }
                if (emitter != null)
                    Require(emitter.DropBag != null, PieceTable, row + nameof(emitter.DropBag));
                for (int i = 0; i < (emitter?.DropBag?.Count ?? 0); i++)
                {
                    var entry = emitter.DropBag[i];
                    RequirePiece(entry.PieceId, false, PieceTable, $"{row}{nameof(emitter.DropBag)}[{i}]");
                    Require(entry.Count > 0, PieceTable, $"{row}{nameof(emitter.DropBag)}[{i}].{nameof(entry.Count)}");
                }
                // 发射方式只对发射器有效：发射器必填，其余不能填。
                if (piece.Kind == PieceKind.Emitter)
                    Require(emitter?.Mode != null, PieceTable, row + EmitModeField);
                else if (emitter?.Mode is EmitMode mode)
                    Add(MergeRuleProblemKind.BadReference, PieceTable, $"{row}{EmitModeField}={mode}");
                // 资源类型只对资源棋子有效：资源棋子必填体力、金币或钻石，其余不能填。
                if (piece.Kind == PieceKind.Resource)
                    Require(piece.ResourceType != null, PieceTable, row + nameof(piece.ResourceType));
                if (piece.ResourceType is RewardType resource &&
                    (piece.Kind != PieceKind.Resource || resource is not (RewardType.Stamina or RewardType.Gold or RewardType.Diamond)))
                    Add(MergeRuleProblemKind.BadReference, PieceTable, $"{row}{nameof(piece.ResourceType)}={resource}");
                if (piece.Kind == PieceKind.Emitter)
                {
                    Require(emitter?.DropBag?.Count > 0, PieceTable, row + nameof(emitter.DropBag));
                    Require(emitter?.UsesPerLayer > 0, PieceTable, row + nameof(emitter.UsesPerLayer));
                    Require(emitter?.Layers > 0, PieceTable, row + nameof(emitter.Layers));
                    Require(emitter?.ChargeSeconds > 0, PieceTable, row + nameof(emitter.ChargeSeconds));
                }
                else if (piece.Kind == PieceKind.Resource)
                {
                    Require(piece.ResourceValue > 0, PieceTable, row + nameof(piece.ResourceValue));
                }
            }

            if (states != null)
            {
                // 每种格子状态都要有一行：规则按状态取操作开关，空格等状态在运行中才出现。
                foreach (CellState state in Enum.GetValues(typeof(CellState)))
                    Require(states.Contains(state), CellStateTable, $"[{state}]");
            }
            foreach (var rule in cellStates ?? Array.Empty<MergeCellStateRule>())
            {
                if (rule.NextState is CellState next && !states.Contains(next))
                    Add(MergeRuleProblemKind.BadReference, CellStateTable, $"[{rule.State}].{nameof(rule.NextState)}={next}");
                // 气泡释放后变成下一状态，不能为空。
                Require(rule.State != CellState.Bubble || rule.NextState != null, CellStateTable,
                    $"[{rule.State}].{nameof(rule.NextState)}");
            }

            bool sized = board != null && board.Width > 0 && board.Height > 0;
            if (initialCells == null)
                Add(MergeRuleProblemKind.MissingTable, InitialBoardTable, string.Empty);
            else if (sized && initialCells.Count != (long)board.Width * board.Height)
                Add(MergeRuleProblemKind.InvalidRowCount, InitialBoardTable, $" rows={initialCells.Count}");
            var positions = new HashSet<long>();
            foreach (var cell in initialCells ?? Array.Empty<MergeInitialCell>())
            {
                string row = $"[{cell.Id}].";
                bool inside = !sized || ((uint)cell.X < (uint)board.Width && (uint)cell.Y < (uint)board.Height);
                if (!inside || !positions.Add(((long)cell.Y << 32) | (uint)cell.X))
                    Add(MergeRuleProblemKind.BadReference, InitialBoardTable, $"{row}Position=({cell.X},{cell.Y})");
                if (states != null && !states.Contains(cell.State))
                    Add(MergeRuleProblemKind.BadReference, InitialBoardTable, $"{row}{nameof(cell.State)}={cell.State}");
                RequirePiece(cell.PieceId, cell.State == CellState.Empty, InitialBoardTable, row + nameof(cell.PieceId));
                Require(cell.State != CellState.DayMask || cell.UnlockDay > 0, InitialBoardTable, row + nameof(cell.UnlockDay));
                Require(cell.Rewards != null && (cell.State != CellState.RewardMask || cell.Rewards.Count > 0),
                    InitialBoardTable, row + nameof(cell.Rewards));
                RequireRewards(cell.Rewards, InitialBoardTable, row + nameof(cell.Rewards));
            }

            if (backpackExpansions == null)
            {
                Add(MergeRuleProblemKind.MissingTable, BackpackExpandTable, string.Empty);
            }
            else if (settings != null && settings.BackpackInitialSlots >= 0)
            {
                var priced = new HashSet<int>(backpackExpansions.Select(expansion => expansion.Slots));
                for (int slots = settings.BackpackInitialSlots + 1; slots <= settings.BackpackMaxSlots; slots++)
                    Require(priced.Contains(slots), BackpackExpandTable, $"[{slots}]");
            }

            var orderIds = Exists(orders, OrderTable) ? new HashSet<int>(orders.Select(order => order.Id)) : null;
            foreach (var order in orders ?? Array.Empty<MergeOrder>())
            {
                string row = $"[{order.Id}].";
                Require(order.Requirements?.Count > 0, OrderTable, row + nameof(order.Requirements));
                for (int i = 0; i < (order.Requirements?.Count ?? 0); i++)
                {
                    var need = order.Requirements[i];
                    RequirePiece(need.PieceId, false, OrderTable, $"{row}{nameof(order.Requirements)}[{i}]");
                    Require(need.Count > 0, OrderTable, $"{row}{nameof(order.Requirements)}[{i}].{nameof(need.Count)}");
                }
                Require(order.Rewards != null, OrderTable, row + nameof(order.Rewards));
                RequireRewards(order.Rewards, OrderTable, row + nameof(order.Rewards));
                // 订单金币按棋子等级算（MergeOrders.Gold），奖励列只留额外奖励。
                for (int i = 0; i < (order.Rewards?.Count ?? 0); i++)
                {
                    var reward = order.Rewards[i];
                    if (reward.Type == RewardType.Gold)
                        Add(MergeRuleProblemKind.BadReference, OrderTable,
                            $"{row}{nameof(order.Rewards)}[{i}].{nameof(reward.Type)}={reward.Type}");
                }
                var choices = new HashSet<int>();
                for (int i = 0; i < order.FirstNeedChoices.Count; i++)
                {
                    int choice = order.FirstNeedChoices[i];
                    string at = $"{row}{nameof(order.FirstNeedChoices)}[{i}]";
                    RequirePiece(choice, false, OrderTable, at);
                    if (!choices.Add(choice))
                        Add(MergeRuleProblemKind.Duplicate, OrderTable, $"{at}={choice}");
                }
            }

            if (Exists(days, DayRewardTable))
            {
                // 经营日从 1 起连续：换天按「当前经营日 + 1」取下一行。
                var dayIds = new HashSet<int>(days.Select(day => day.Day));
                for (int day = 1; day <= days.Count; day++)
                    Require(dayIds.Contains(day), DayRewardTable, $"[{day}]");
            }
            var afterOrders = (orders ?? Array.Empty<MergeOrder>()).Where(order => order.AfterOrderId != 0)
                .GroupBy(order => order.Id).ToDictionary(group => group.Key, group => group.First().AfterOrderId);
            foreach (var day in days ?? Array.Empty<MergeDay>())
            {
                string row = $"[{day.Day}].";
                Require(day.Rewards != null, DayRewardTable, row + nameof(day.Rewards));
                RequireRewards(day.Rewards, DayRewardTable, row + nameof(day.Rewards));
                Require(day.OrderIds?.Count > 0, DayRewardTable, row + nameof(day.OrderIds));
                // 同一天的订单 ID 不重复：交付指令和订单卡都按订单 ID 定位。
                var listed = new HashSet<int>();
                for (int i = 0; i < (day.OrderIds?.Count ?? 0); i++)
                {
                    // 追加单的前置订单在同一天、排在它前面。
                    if (afterOrders.TryGetValue(day.OrderIds[i], out int after) && !listed.Contains(after))
                        Add(MergeRuleProblemKind.BadReference, OrderTable,
                            $"[{day.OrderIds[i]}].{nameof(MergeOrder.AfterOrderId)}={after}");
                    if (orderIds != null && !orderIds.Contains(day.OrderIds[i]))
                        Add(MergeRuleProblemKind.BadReference, DayRewardTable, $"{row}{nameof(day.OrderIds)}[{i}]={day.OrderIds[i]}");
                    if (!listed.Add(day.OrderIds[i]))
                        Add(MergeRuleProblemKind.Duplicate, DayRewardTable, $"{row}{nameof(day.OrderIds)}[{i}]={day.OrderIds[i]}");
                }
            }

            if (shop == null)
            {
                Add(MergeRuleProblemKind.MissingTable, ShopTable, string.Empty);
            }
            else
            {
                Require(shop.StaminaProductId > 0, ShopTable, "." + nameof(shop.StaminaProductId));
                Require(shop.StaminaPerPurchase > 0, ShopTable, "." + nameof(shop.StaminaPerPurchase));
                Require(shop.StaminaFreePurchases >= 0, ShopTable, "." + nameof(shop.StaminaFreePurchases));
                Require(shop.StaminaPrices?.Count > 0, ShopTable, "." + nameof(shop.StaminaPrices));
                for (int i = 0; i < (shop.StaminaPrices?.Count ?? 0); i++)
                    Require(shop.StaminaPrices[i] > 0, ShopTable, $".{nameof(shop.StaminaPrices)}[{i}]");
                Require(shop.StaminaCapAfterPurchase >= shop.StaminaPerPurchase, ShopTable,
                    "." + nameof(shop.StaminaCapAfterPurchase));
                Require(shop.DayResetOffsetSeconds >= 0 && shop.DayResetOffsetSeconds < MergeGame.SecondsPerDay, ShopTable,
                    "." + nameof(shop.DayResetOffsetSeconds));

                // 货架：间隔与权重和在共享核心里做除数或取模，必须为正。缺项按表里的列名（Shelf 前缀加属性名）报。
                var shelf = shop.Shelf;
                string ShelfField(string name) => ".Shelf" + name;
                void RequireItems(IReadOnlyList<int> values, string name, int minimum)
                {
                    for (int i = 0; i < (values?.Count ?? 0); i++)
                        Require(values[i] >= minimum, ShopTable, $"{ShelfField(name)}[{i}]");
                }
                Require(shelf.UnlockDay >= 1, ShopTable, ShelfField(nameof(shelf.UnlockDay)));
                Require(shelf.RefreshSeconds > 0, ShopTable, ShelfField(nameof(shelf.RefreshSeconds)));
                Require(shelf.RefreshPrices?.Count > 0, ShopTable, ShelfField(nameof(shelf.RefreshPrices)));
                RequireItems(shelf.RefreshPrices, nameof(shelf.RefreshPrices), 1);
                Require(shelf.PurchaseLimits?.Count == MergeShopSettings.ShelfSlots, ShopTable,
                    ShelfField(nameof(shelf.PurchaseLimits)));
                RequireItems(shelf.PurchaseLimits, nameof(shelf.PurchaseLimits), 1);
                Require(shelf.LastOneWeight >= 1, ShopTable, ShelfField(nameof(shelf.LastOneWeight)));
                Require(shelf.LowerLevelChance >= 0 && shelf.LowerLevelChance <= MergeShopSettings.BasisPoints, ShopTable,
                    ShelfField(nameof(shelf.LowerLevelChance)));
                var slotWeights = shelf.DiscountSlotWeights;
                Require(slotWeights?.Count == MergeShelfSettings.DiscountSlotOptions && slotWeights.Sum(weight => (long)weight) > 0,
                    ShopTable, ShelfField(nameof(shelf.DiscountSlotWeights)));
                RequireItems(slotWeights, nameof(shelf.DiscountSlotWeights), 0);
                var discounts = shelf.Discounts;
                Require(discounts?.Count > 0 && discounts.Sum(discount => (long)discount.Weight) > 0, ShopTable,
                    ShelfField(nameof(shelf.Discounts)));
                for (int i = 0; i < (discounts?.Count ?? 0); i++)
                {
                    string at = $"{ShelfField(nameof(shelf.Discounts))}[{i}].";
                    Require(discounts[i].Discount >= 1 && discounts[i].Discount <= MergeShopSettings.BasisPoints, ShopTable,
                        at + nameof(ShelfDiscount.Discount));
                    Require(discounts[i].Weight >= 0, ShopTable, at + nameof(ShelfDiscount.Weight));
                }
                var pool = shelf.FallbackPool;
                Require(pool != null, ShopTable, ShelfField(nameof(shelf.FallbackPool)));
                for (int i = 0; i < (pool?.Count ?? 0); i++)
                    RequirePiece(pool[i], false, ShopTable, $"{ShelfField(nameof(shelf.FallbackPool))}[{i}]");
                // 兜底池要凑得出 6 个不同的可售棋子（货架去重补位靠它）。只在货架能解锁时要求：解锁经营日超过经营日表天数的
                // 配置（如自建棋子表的夹具）永远走不到货架。
                if (pool != null && pieces != null && days?.Count >= shelf.UnlockDay)
                {
                    var sellable = new HashSet<int>(pieces.Where(piece => piece.ShelfSellable).Select(piece => piece.Id));
                    Require(pool.Where(sellable.Contains).Distinct().Count() >= MergeShopSettings.ShelfSlots, ShopTable,
                        ShelfField(nameof(shelf.FallbackPool)));
                }
            }

            if (assist == null)
            {
                Add(MergeRuleProblemKind.MissingTable, AssistTable, string.Empty);
            }
            else
            {
                Require(assist.UnlockDay >= 1, AssistTable, "." + nameof(assist.UnlockDay));
                Require(assist.FirstTarget >= 1, AssistTable, "." + nameof(assist.FirstTarget));
                Require(assist.LaterTarget >= 1, AssistTable, "." + nameof(assist.LaterTarget));
                Require(assist.FirstMaterialCount >= 1, AssistTable, "." + nameof(assist.FirstMaterialCount));
                Require(assist.NeedMissingFromDay >= 1, AssistTable, "." + nameof(assist.NeedMissingFromDay));

                // 固定道具和随机道具都要是道具棋子。
                void RequireTool(int pieceId, string location)
                {
                    RequirePiece(pieceId, false, AssistTable, location);
                    if (pieces?.FirstOrDefault(piece => piece.Id == pieceId) is MergePiece tool && tool.Kind != PieceKind.Tool)
                        Add(MergeRuleProblemKind.BadReference, AssistTable,
                            $"{location}={pieceId}.{nameof(MergePiece.Kind)}={tool.Kind}");
                }
                Require(assist.FixedTools != null, AssistTable, "." + nameof(assist.FixedTools));
                for (int i = 0; i < (assist.FixedTools?.Count ?? 0); i++)
                    RequireTool(assist.FixedTools[i], $".{nameof(assist.FixedTools)}[{i}]");
                for (int i = 0; i < (assist.ToolWeights?.Count ?? 0); i++)
                {
                    string at = $".{nameof(assist.ToolWeights)}[{i}].";
                    RequireTool(assist.ToolWeights[i].PieceId, at + nameof(WeightedPiece.PieceId));
                    Require(assist.ToolWeights[i].Weight >= 0, AssistTable, at + nameof(WeightedPiece.Weight));
                }

                // 权重和在共享核心里做取模，必须为正；件数和等级至少为 1。
                void RequireWeights(IReadOnlyList<WeightedValue> values, string name)
                {
                    Require(values?.Sum(value => (long)value.Weight) > 0, AssistTable, "." + name);
                    for (int i = 0; i < (values?.Count ?? 0); i++)
                    {
                        Require(values[i].Value >= 1, AssistTable, $".{name}[{i}].{nameof(WeightedValue.Value)}");
                        Require(values[i].Weight >= 0, AssistTable, $".{name}[{i}].{nameof(WeightedValue.Weight)}");
                    }
                }
                RequireWeights(assist.LaterCounts, nameof(assist.LaterCounts));
                RequireWeights(assist.LaterLevels, nameof(assist.LaterLevels));

                Require(assist.DayClaimLimits != null, AssistTable, "." + nameof(assist.DayClaimLimits));
                var limitedDays = new HashSet<int>();
                for (int i = 0; i < (assist.DayClaimLimits?.Count ?? 0); i++)
                {
                    var limit = assist.DayClaimLimits[i];
                    string at = $".{nameof(assist.DayClaimLimits)}[{i}].";
                    Require(limit.Day >= 1, AssistTable, at + nameof(limit.Day));
                    Require(limit.Limit >= 0, AssistTable, at + nameof(limit.Limit));
                    if (!limitedDays.Add(limit.Day))
                        Add(MergeRuleProblemKind.Duplicate, AssistTable, $"{at}{nameof(limit.Day)}={limit.Day}");
                }

                // 依赖棋子表内容的两项只在应援能解锁时要求，与货架兜底池相同：自建棋子表的夹具没有道具棋子，也凑不齐等级。
                if (pieces != null && days?.Count >= assist.UnlockDay)
                {
                    Require(assist.ToolWeights?.Sum(tool => (long)tool.Weight) > 0, AssistTable, "." + nameof(assist.ToolWeights));
                    // 先抽等级再选链，所以每条普通产品链都要有能抽中的全部等级。链上低级可以是前置棋子（如巧克力 1–3 级）。
                    var chains = pieces.GroupBy(piece => piece.ChainId)
                        .Where(chain => chain.Any(piece => piece.Kind == PieceKind.Product)).OrderBy(chain => chain.Key);
                    foreach (var chain in chains)
                    {
                        var levels = new HashSet<int>(chain.Select(piece => piece.Level));
                        for (int i = 0; i < (assist.LaterLevels?.Count ?? 0); i++)
                        {
                            var level = assist.LaterLevels[i];
                            if (level.Weight > 0 && !levels.Contains(level.Value))
                                Add(MergeRuleProblemKind.BadReference, AssistTable,
                                    $".{nameof(assist.LaterLevels)}[{i}].{nameof(level.Value)}={level.Value}.{nameof(MergePiece.ChainId)}={chain.Key}");
                        }
                    }
                }
            }

            if (schedules == null)
                Add(MergeRuleProblemKind.MissingTable, ScheduleTable, string.Empty);
            var scheduleIds = new HashSet<int>();
            var scheduledDays = new HashSet<int>();
            foreach (var schedule in schedules ?? Array.Empty<MergeSchedule>())
            {
                string row = $"[{schedule.Id}].";
                Require(schedule.Id > 0, ScheduleTable, row + nameof(schedule.Id));
                if (!scheduleIds.Add(schedule.Id))
                    Add(MergeRuleProblemKind.Duplicate, ScheduleTable, $"{row}{nameof(schedule.Id)}={schedule.Id}");
                Require(schedule.Day > 0 && schedule.Day <= days?.Count, ScheduleTable, row + nameof(schedule.Day));
                if (!scheduledDays.Add(schedule.Day))
                    Add(MergeRuleProblemKind.Duplicate, ScheduleTable, $"{row}{nameof(schedule.Day)}={schedule.Day}");
                var choices = schedule.Choices;
                Require(choices.Count > 0, ScheduleTable, row + nameof(schedule.Choices));
                var listed = new HashSet<int>();
                for (int i = 0; i < choices.Count; i++)
                {
                    Require(choices[i] > 0, ScheduleTable, $"{row}{nameof(schedule.Choices)}[{i}]");
                    if (!listed.Add(choices[i]))
                        Add(MergeRuleProblemKind.Duplicate, ScheduleTable, $"{row}{nameof(schedule.Choices)}[{i}]={choices[i]}");
                }
            }

            if (tools == null)
            {
                Add(MergeRuleProblemKind.MissingTable, ToolTable, string.Empty);
            }
            else
            {
                // 0 为没有这种道具；填了就要是道具棋子，几种道具互不相同。
                void RequireTool(int pieceId, string field)
                {
                    RequirePiece(pieceId, true, ToolTable, "." + field);
                    if (pieces?.FirstOrDefault(piece => piece.Id == pieceId) is { } tool && tool.Kind != PieceKind.Tool)
                        Add(MergeRuleProblemKind.BadReference, ToolTable, $".{field}={pieceId}.{nameof(tool.Kind)}={tool.Kind}");
                }
                RequireTool(tools.StylerPieceId, nameof(tools.StylerPieceId));
                RequireTool(tools.MagnetPieceId, nameof(tools.MagnetPieceId));
                if (tools.MagnetPieceId != 0 && tools.MagnetPieceId == tools.StylerPieceId)
                    Add(MergeRuleProblemKind.Duplicate, ToolTable, $".{nameof(tools.MagnetPieceId)}={tools.MagnetPieceId}");
                Require(tools.WindRadius >= 0, ToolTable, "." + nameof(tools.WindRadius));
                Require(tools.TwinWindColumns >= 0, ToolTable, "." + nameof(tools.TwinWindColumns));
                Require(tools.TwinWindRows >= 0, ToolTable, "." + nameof(tools.TwinWindRows));
                Require(tools.SweepMaxLevel >= 1, ToolTable, "." + nameof(tools.SweepMaxLevel));
                Require(tools.ValueNumerator > 0, ToolTable, "." + nameof(tools.ValueNumerator));
                Require(tools.ValueDenominator > 0, ToolTable, "." + nameof(tools.ValueDenominator));

                // 蝴蝶的缺项按表里的列名（Butterfly 前缀加属性名）报。
                var butterfly = tools.Butterfly;
                string ButterflyField(string name) => "Butterfly" + name;
                RequireTool(butterfly.PieceId, ButterflyField(nameof(butterfly.PieceId)));
                if (butterfly.PieceId != 0 && (butterfly.PieceId == tools.StylerPieceId || butterfly.PieceId == tools.MagnetPieceId))
                    Add(MergeRuleProblemKind.Duplicate, ToolTable,
                        $".{ButterflyField(nameof(butterfly.PieceId))}={butterfly.PieceId}");
                var gaps = butterfly.LevelGaps;
                string gapField = "." + ButterflyField(nameof(butterfly.LevelGaps));
                Require(gaps?.Count > 0, ToolTable, gapField);
                for (int i = 0; i < (gaps?.Count ?? 0); i++)
                {
                    // 从大到小且最后一条为 1，任何等级都找得到一条。
                    bool ordered = i == 0 || gaps[i].MinLevel < gaps[i - 1].MinLevel;
                    Require(ordered && (i == gaps.Count - 1 ? gaps[i].MinLevel == 1 : gaps[i].MinLevel > 1), ToolTable,
                        $"{gapField}[{i}].{nameof(ToolLevelGap.MinLevel)}");
                    Require(gaps[i].MaxGap >= 1, ToolTable, $"{gapField}[{i}].{nameof(ToolLevelGap.MaxGap)}");
                }
                Require(butterfly.TwinFills >= 1, ToolTable, "." + ButterflyField(nameof(butterfly.TwinFills)));
                var anchors = butterfly.TwinAnchors;
                string anchorField = "." + ButterflyField(nameof(butterfly.TwinAnchors));
                Require(anchors != null && anchors.Count >= butterfly.TwinFills, ToolTable, anchorField);
                for (int i = 0; i < (anchors?.Count ?? 0); i++)
                {
                    if (board != null && ((uint)anchors[i].X >= (uint)board.Width || (uint)anchors[i].Y >= (uint)board.Height))
                        Add(MergeRuleProblemKind.BadReference, ToolTable, $"{anchorField}[{i}]=({anchors[i].X},{anchors[i].Y})");
                }
                Require(butterfly.SpreadDistance >= 0, ToolTable, "." + ButterflyField(nameof(butterfly.SpreadDistance)));
                Require(butterfly.SpreadWeight >= 0, ToolTable, "." + ButterflyField(nameof(butterfly.SpreadWeight)));
                Require(butterfly.WindFillWeight >= 0, ToolTable, "." + ButterflyField(nameof(butterfly.WindFillWeight)));
                Require(butterfly.WindSweptWeight >= 0, ToolTable, "." + ButterflyField(nameof(butterfly.WindSweptWeight)));
                Require(butterfly.WindValueWeight >= 0, ToolTable, "." + ButterflyField(nameof(butterfly.WindValueWeight)));
            }
            if (problems.Count > 0)
                throw new MergeRulesException(problems);
            return new MergeRules(board, settings, pieces, cellStates, initialCells, backpackExpansions, orders, days, shop,
                mergeSources, schedules, tools, assist);
        }

        private MergeRules(MergeBoardRow board, MergeSettings settings, IReadOnlyList<MergePiece> pieces,
            IReadOnlyList<MergeCellStateRule> cellStates, IReadOnlyList<MergeInitialCell> initialCells,
            IReadOnlyList<MergeBackpackExpansion> backpackExpansions, IReadOnlyList<MergeOrder> orders,
            IReadOnlyList<MergeDay> days, MergeShopSettings shop, Dictionary<int, int> mergeSources,
            IReadOnlyList<MergeSchedule> schedules, MergeToolSettings tools, MergeAssistSettings assist)
        {
            InitialStateId = board.StateId;
            Width = board.Width;
            Height = board.Height;
            Seed = board.Seed;
            Settings = settings;

            // 摘要与装配都按确定键排序，三端得到相同的配置版本。
            var orderedPieces = pieces.OrderBy(piece => piece.Id).ToArray();
            var orderedStates = cellStates.OrderBy(rule => rule.State).ToArray();
            var orderedCells = initialCells.OrderBy(cell => cell.Y * board.Width + cell.X).ToArray();
            var orderedExpansions = backpackExpansions.OrderBy(expansion => expansion.Slots).ToArray();
            Pieces = orderedPieces.ToDictionary(piece => piece.Id);
            CellStates = orderedStates.ToDictionary(rule => rule.State);
            InitialBoard = Array.AsReadOnly(orderedCells);
            InitialCells = Array.AsReadOnly(Array.ConvertAll(orderedCells, cell => cell.PieceId));
            BackpackExpandPrices = orderedExpansions.ToDictionary(expansion => expansion.Slots, expansion => expansion.DiamondPrice);
            var orderedOrders = orders.OrderBy(order => order.Id).ToArray();
            var orderedDays = days.OrderBy(day => day.Day).ToArray();
            Orders = orderedOrders.ToDictionary(order => order.Id);
            Days = Array.AsReadOnly(orderedDays);
            var orderedSchedules = schedules.OrderBy(schedule => schedule.Day).ToArray();
            Schedules = orderedSchedules.ToDictionary(schedule => schedule.Day);
            Shop = shop;
            Tools = tools;
            Assist = assist;
            _lowerLevels = mergeSources;

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            void WriteAll(params int[] values)
            {
                foreach (int value in values)
                    writer.Write(value);
            }
            void WriteList(IReadOnlyList<int> values)
            {
                writer.Write(values.Count);
                foreach (int value in values)
                    writer.Write(value);
            }

            writer.Write(board.StateId);
            writer.Write(board.Version);
            WriteAll(board.Width, board.Height, board.Seed);
            WriteAll(settings.StaminaMax, settings.StaminaRecoverSeconds, settings.EmitterStaminaCost,
                settings.AutoEmitterStaminaCost, settings.InitialStamina, settings.InitialGold, settings.InitialDiamond,
                settings.SkipChargeMinPrice, settings.BackpackInitialSlots, settings.BackpackMaxSlots,
                settings.CommandTimeToleranceSeconds, settings.ActiveOrderLimit, settings.OrderGoldPerLevelOne,
                settings.BubblePopGold, settings.PartyUnlockDay, settings.PartyTriggerLevel, settings.PartyTargetLevel);
            WriteList(settings.SkipChargePrices);
            writer.Write(settings.OpeningMerges.Count);
            foreach (var merge in settings.OpeningMerges)
                WriteAll(merge.SourceX, merge.SourceY, merge.TargetX, merge.TargetY, merge.PieceId);
            WriteAll(settings.FirstEmission?.Day ?? 0, settings.FirstEmission?.EmitterId ?? 0,
                settings.FirstEmission?.PieceId ?? 0);
            // 非发射器按全 0、空掉落袋写入，指纹与发射器字段成组前相同。
            var noEmitter = new MergeEmitterRule(mode: null, dropBag: Array.Empty<PieceCount>(), usesPerLayer: 0,
                layers: 0, chargeSeconds: 0, skipChargeFactor: 0, depletedPieceId: 0);
            foreach (var piece in orderedPieces)
            {
                var emitter = piece.Emitter ?? noEmitter;
                WriteAll(piece.Id, (int)piece.Kind, (int)(emitter.Mode ?? 0), (int)(piece.ResourceType ?? 0), piece.Level,
                    piece.ChainId, piece.MergeResultId,
                    piece.ResourceValue, piece.BubbleReleasePrice, (int)piece.Disposal, piece.SellPrice, piece.ShopDiamondPrice,
                    emitter.UsesPerLayer, emitter.Layers, emitter.ChargeSeconds, emitter.SkipChargeFactor,
                    emitter.DepletedPieceId, piece.AfterMergeDrops.Count, emitter.DropBag.Count);
                foreach (var drop in piece.AfterMergeDrops)
                    WriteAll(drop.PieceId, drop.Weight, drop.IsBubble ? 1 : 0);
                foreach (var entry in emitter.DropBag)
                    WriteAll(entry.PieceId, entry.Count);
            }
            foreach (var rule in orderedStates)
            {
                WriteAll((int)rule.State, (int)(rule.NextState ?? 0));
                foreach (bool allowed in new[] { rule.CanMove, rule.CanMerge, rule.CanActivate, rule.CanDispose, rule.CanStore,
                             rule.CanDrag, rule.CanTarget, rule.CanSubmitOrder })
                    writer.Write(allowed);
            }
            void WriteRewards(IReadOnlyList<RewardEntry> rewards)
            {
                writer.Write(rewards.Count);
                foreach (var reward in rewards)
                    WriteAll((int)reward.Type, reward.PieceId, reward.Count);
            }
            foreach (var cell in orderedCells)
            {
                WriteAll(cell.X, cell.Y, cell.PieceId, (int)cell.State, cell.UnlockDay);
                WriteRewards(cell.Rewards);
            }
            foreach (var expansion in orderedExpansions)
                WriteAll(expansion.Slots, expansion.DiamondPrice);
            foreach (var order in orderedOrders)
            {
                WriteAll(order.Id, order.Requirements.Count);
                foreach (var need in order.Requirements)
                    WriteAll(need.PieceId, need.Count);
                WriteRewards(order.Rewards);
                writer.Write(order.AfterOrderId);
                WriteList(order.FirstNeedChoices);
            }
            writer.Write(orderedSchedules.Length);
            foreach (var schedule in orderedSchedules)
            {
                WriteAll(schedule.Id, schedule.Day);
                writer.Write(schedule.RequiresInk);
                WriteList(schedule.Choices);
            }
            foreach (var day in orderedDays)
            {
                writer.Write(day.Day);
                WriteRewards(day.Rewards);
                WriteList(day.OrderIds);
            }
            WriteAll(shop.StaminaProductId, shop.StaminaPerPurchase, shop.StaminaFreePurchases, shop.StaminaCapAfterPurchase,
                shop.DayResetOffsetSeconds);
            WriteList(shop.StaminaPrices);
            var shelf = shop.Shelf;
            WriteAll(shelf.UnlockDay, shelf.RefreshSeconds, shelf.LastOneWeight, shelf.LowerLevelChance);
            WriteList(shelf.RefreshPrices);
            WriteList(shelf.PurchaseLimits);
            WriteList(shelf.FallbackPool);
            WriteList(shelf.DiscountSlotWeights);
            writer.Write(shelf.Discounts.Count);
            foreach (var discount in shelf.Discounts)
                WriteAll(discount.Discount, discount.Weight);
            WriteAll(tools.StylerPieceId, tools.MagnetPieceId, tools.WindRadius, tools.TwinWindColumns, tools.TwinWindRows,
                tools.SweepMaxLevel, tools.ValueNumerator, tools.ValueDenominator);
            var butterfly = tools.Butterfly;
            WriteAll(butterfly.PieceId, butterfly.TwinFills, butterfly.SpreadDistance, butterfly.SpreadWeight,
                butterfly.WindFillWeight, butterfly.WindSweptWeight, butterfly.WindValueWeight, butterfly.LevelGaps.Count,
                butterfly.TwinAnchors.Count);
            foreach (var gap in butterfly.LevelGaps)
                WriteAll(gap.MinLevel, gap.MaxGap);
            foreach (var anchor in butterfly.TwinAnchors)
                WriteAll(anchor.X, anchor.Y);
            WriteAll(assist.UnlockDay, assist.FirstTarget, assist.LaterTarget, assist.FirstMaterialCount,
                assist.NeedMissingFromDay);
            WriteList(assist.FixedTools);
            writer.Write(assist.ToolWeights?.Count ?? 0);
            foreach (var tool in assist.ToolWeights ?? Array.Empty<WeightedPiece>())
                WriteAll(tool.PieceId, tool.Weight);
            foreach (var values in new[] { assist.LaterCounts, assist.LaterLevels })
            {
                writer.Write(values.Count);
                foreach (var value in values)
                    WriteAll(value.Value, value.Weight);
            }
            writer.Write(assist.DayClaimLimits.Count);
            foreach (var limit in assist.DayClaimLimits)
                WriteAll(limit.Day, limit.Limit);

            using var sha = SHA256.Create();
            string fingerprint = BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-", string.Empty);
            ConfigurationVersion = board.Version + "-" + fingerprint;
            PlayVersion = $"merge-{MergeGame.RuleVersion}-{ConfigurationVersion}-{MergeGame.CommandVersion}";
        }

        /// <summary>低一级：合成结果是 <paramref name="pieceId"/> 的那颗棋子；没有（链底）为 0。</summary>
        public int LowerLevelOf(int pieceId) => _lowerLevels.TryGetValue(pieceId, out int lower) ? lower : 0;

        /// <summary>链 <paramref name="chainId"/> 上第 <paramref name="level"/> 级的棋子，同级有几种时取 ID 最小的；没有为 0。</summary>
        public int PieceAtLevel(int chainId, int level)
        {
            int found = 0;
            foreach (var piece in Pieces.Values)
            {
                if (piece.ChainId == chainId && piece.Level == level && (found == 0 || piece.Id < found))
                    found = piece.Id;
            }
            return found;
        }
    }
}
