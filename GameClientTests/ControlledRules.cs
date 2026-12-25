using DGame.SharedGameplay;

/// <summary>
/// 受控规则：小棋盘和自建棋子表，用来摆出边界与时序。数值只是测试输入，预期按这里的配置推导。
/// 棋子表：
/// 1→2→3（合成出 2 必掉一个带气泡的体力资源 11）；5→6、7→8 不掉落；9 是单级产品（链顶）；
/// 产品 1–9 可删除，12 可出售（售价 6，不能合成）。资源棋子的气泡释放价都是 3；资源 11 体力 5；资源链 13→14（金币 1、2，14 是链顶）。手动发射器 20（袋 [1]，每层 2 次 × 1 层）；自动发射器 30（袋 [5]，1 层）；货架棋子 40–45 见 <see cref="ShelfPool"/>（链 10–15；链 15 是 46→45，46 不可售）；只靠订单缺口上架的链 16 见 <see cref="OrderShelfLow"/>。
/// 详情页用的阶段链 20：前置物 61→62→63，再合成出手动发射器 64（4 级，袋 [5]）→65（5 级，袋 [71,5,70,71]）→66（6 级，链顶，袋 [70]）；
/// 普通产品链 21：70→71（链顶），来源链是 20，最低可产出级是 65 而不是链里第一级发射器 64。来源与说明见 <see cref="Details"/>。
/// 杂项表：体力上限 100，手动发射器每件耗 1 体力、自动不耗，跳过充能 2 钻石，戳破气泡得 4 金币，其余见 <see cref="Settings"/>。
/// 订单与经营日默认只有第 1 天一单（要 3，按等级算得 4 金币），用例可整张替换。
/// </summary>
internal static class ControlledRules
{
    public const int Produced = 1;
    public const int Merged = 2;
    public const int Plain = 5;
    public const int Other = 7;
    public const int SingleLevel = 9;
    public const int StaminaResource = 11;
    public const int Sellable = 12;
    public const int GoldResource = 13;
    public const int GoldResourceTop = 14;
    public const int Emitter = 20;
    public const int AutoEmitter = 30;
    public const int StaminaMax = 100;
    public const int EmitterStaminaCost = 1;
    public const int ResourceStamina = 5;
    public const int ReleasePrice = 3;
    public const int PopGold = 4;
    public const int SkipPrice = 2;
    public const int SellPrice = 6;
    public const int StaminaProduct = 1;
    public const int StageChain = 20;
    public const int PrerequisiteLow = 61;
    public const int FirstStageEmitter = 64;
    public const int ProducingEmitter = 65;
    public const int TopStageEmitter = 66;
    public const int StageProductChain = 21;
    public const int StageProduct = 70;
    public const int StageProductTop = 71;
    /// <summary>道具棋子爱心磁铁、星风造型机、蝴蝶发夹，各自成链。</summary>
    public const int Magnet = 80;
    public const int Styler = 81;
    public const int Butterfly = 82;
    /// <summary>四级的链 83→84→85→86，合成不掉落：蝶加磁铁要低三级的同款。</summary>
    public const int DeepLow = 83;
    public const int DeepTop = DeepLow + 3;
    public const string GoldResourceText = "detail13";
    /// <summary>货架棋子 45 在链 15 的第 2 级；第 1 级 46 不可售（商城价 0），不在兜底池里。</summary>
    public const int ShelfChainTop = 45;
    public const int ShelfChainLow = 46;
    /// <summary>
    /// 链 16 是 47→48，两级都可售（商城价见 <see cref="OrderShelfPrices"/>），不在兜底池里：只有订单缺口要它们时才上货架，
    /// 缺口填满后再换批就下架。用来摆出换批下架和同链另有在售。
    /// </summary>
    public const int OrderShelfLow = 47;
    public const int OrderShelfTop = 48;
    public static readonly int[] OrderShelfPrices = [9, 18];

    /// <summary>
    /// 详情页配置：产品链 1 的来源链是手动发射器 20 的链 6；产品链 21 的来源链是阶段链 20；
    /// 产品链 3（7、8）也指向链 20，但链 20 没有发射器掉它（不显示来源）；资源 13 只有说明，没有来源。其余全是 0 与空。
    /// </summary>
    public static FakePieceDetails Details()
    {
        var details = new FakePieceDetails();
        foreach (int piece in new[] { Produced, Merged, 3 })
            details.SourceChains[piece] = 6;
        foreach (int piece in new[] { StageProduct, StageProductTop, Other, 8 })
            details.SourceChains[piece] = StageChain;
        details.Texts[GoldResource] = GoldResourceText;
        return details;
    }

    /// <summary>格子写法同 Headless：棋子 ID 加状态字母（E 空、N 普通、B 气泡、H 半遮罩、D 经营日遮罩、M 普通遮罩、R 奖励遮罩）。</summary>
    private const string StateLetters = "?ENBHDMR";

    /// <param name="backpackMaxSlots">背包上限；超出初始 1 格的每一格都要在 <see cref="Build"/> 的扩容表里有价格。</param>
    public static MergeSettings Settings(int initialStamina = StaminaMax, int staminaRecoverSeconds = 120,
        int backpackMaxSlots = 1, int initialDiamond = 100, int autoEmitterStaminaCost = 0,
        OpeningMerge[]? openingMerges = null, int activeOrderLimit = 5, int orderGold = 1, int partyUnlockDay = 99,
        int partyTriggerLevel = 7) =>
        new(staminaMax: StaminaMax, staminaRecoverSeconds: staminaRecoverSeconds, emitterStaminaCost: EmitterStaminaCost,
            autoEmitterStaminaCost: autoEmitterStaminaCost, initialStamina: initialStamina, initialGold: 100, initialDiamond: initialDiamond,
            skipChargePrices: [SkipPrice], skipChargeMinPrice: 1, backpackInitialSlots: 1, backpackMaxSlots: backpackMaxSlots, commandTimeToleranceSeconds: 10,
            activeOrderLimit: activeOrderLimit, orderGoldPerLevelOne: orderGold, bubblePopGold: PopGold, openingMerges: openingMerges ?? [], firstEmission: null,
            partyUnlockDay: partyUnlockDay, partyTriggerLevel: partyTriggerLevel, partyTargetLevel: 3);

    /// <summary>货架棋子 40–45：互不相关的单级产品，商城钻石价依次 2、4、7、15、29、58（同正式兜底池 302–307），只用作货架的兜底池。</summary>
    public static readonly int[] ShelfPool = [40, 41, 42, 43, 44, 45];
    public static readonly int[] ShelfPrices = [2, 4, 7, 15, 29, 58];
    public static readonly int[] ShelfLimits = [1, 2, 2, 3, 3, 3];
    public const int ShelfRefreshSeconds = 21600;
    public const int ShelfDiscountRate = 3000;
    /// <summary>货架付费刷新的阶梯价（spec #200 正式值），<see cref="Shop"/> 与 <see cref="ShelfShop"/> 共用。</summary>
    public static readonly int[] ShelfRefreshPrices = [10, 20, 30, 50];

    /// <summary>
    /// 商城配置表，默认值取 spec #191 的示例数值：体力商品 1，每次 100 体力，免费 1 次，阶梯价 [10,10,10,20,20,30,30]，
    /// 购买后体力上限 999，日重置偏移 72000 秒（UTC+8 凌晨 4 点）。货架字段默认取 spec #200 的正式值，只有解锁经营日为 99
    /// （大于用例会到达的天数，货架走不到）、兜底池为空。
    /// </summary>
    public static MergeShopSettings Shop(MergeShelfSettings? shelf = null) =>
        new(staminaProductId: StaminaProduct, staminaPerPurchase: 100, staminaFreePurchases: 1,
            staminaPrices: [10, 10, 10, 20, 20, 30, 30], staminaCapAfterPurchase: 999, dayResetOffsetSeconds: 72000,
            shelf: shelf ?? new MergeShelfSettings(unlockDay: 99, refreshSeconds: ShelfRefreshSeconds,
                refreshPrices: ShelfRefreshPrices, purchaseLimits: ShelfLimits, fallbackPool: [], lastOneWeight: 3,
                lowerLevelChance: 5000, discountSlotWeights: [50, 35, 15],
                discounts: [new(3000, 10), new(4000, 20), new(5000, 30), new(6000, 40)]));

    /// <summary>
    /// 货架夹具的商城配置：第 <paramref name="unlockDay"/> 个经营日解锁，兜底池为 <see cref="ShelfPool"/>（受控订单要的棋子都不可售，
    /// 货架总是兜底池洗牌后的 6 个）；每批恰好 2 格打折，折扣都是 3000（角标“-70%”）。体力商品同 <see cref="Shop"/>。
    /// </summary>
    public static MergeShopSettings ShelfShop(int unlockDay = 1) =>
        Shop(new MergeShelfSettings(unlockDay: unlockDay, refreshSeconds: ShelfRefreshSeconds, refreshPrices: ShelfRefreshPrices,
            purchaseLimits: ShelfLimits, fallbackPool: ShelfPool, lastOneWeight: 3, lowerLevelChance: 5000,
            discountSlotWeights: [0, 0, 1], discounts: [new(ShelfDiscountRate, 1)]));

    /// <summary>应援配置表，数值取 spec #588 的正式值；解锁经营日 99，用例走不到，道具留空。</summary>
    private static MergeAssistSettings Assist() =>
        new(unlockDay: 99, firstTarget: 2, laterTarget: 4, firstMaterialCount: 5, fixedTools: [], toolWeights: [],
            laterCounts: [new(4, 1), new(5, 1), new(6, 1), new(7, 1)],
            laterLevels: [new(1, 1), new(2, 6), new(3, 4), new(4, 2)], dayClaimLimits: [new(5, 1)], needMissingFromDay: 5);

    /// <summary>用例走得到的应援配置：首盒 2 星、之后 3 星，只发一级材料，道具都是 <see cref="Styler"/>。</summary>
    public static MergeAssistSettings OpenAssist(int unlockDay = 1, DayLimit[]? limits = null, int needMissingFromDay = 99) =>
        new(unlockDay: unlockDay, firstTarget: 2, laterTarget: 3, firstMaterialCount: 1, fixedTools: [Styler], toolWeights: [new(Styler, 1)],
            laterCounts: [new(1, 1)], laterLevels: [new(1, 1)], dayClaimLimits: limits ?? [], needMissingFromDay: needMissingFromDay);

    /// <param name="cells">行优先的格子串，空格分隔。</param>
    /// <param name="rewards">奖励遮罩的奖励，键为格子下标。</param>
    /// <param name="unlockDays">经营日遮罩的解锁日，键为格子下标。</param>
    /// <param name="chargeSeconds">两种发射器的充能秒数。</param>
    /// <param name="autoUses">自动发射器每层次数。</param>
    /// <param name="orders">订单表；与 <paramref name="days"/> 一起替换默认的一天一单。</param>
    /// <param name="expansions">背包扩容表。</param>
    /// <param name="shop">商城配置表，默认 <see cref="Shop"/>。</param>
    /// <param name="bubbleAsTarget">允许两个气泡直接交换，验证同种棋子的替换。</param>
    /// <param name="emitterDepleted">手动发射器 20 的 2 次用完后换成的棋子，0 为不耗尽（照常充能）。</param>
    /// <param name="emitterLayers">手动发射器 20 的层数（每层 2 次、各自从第一次使用起充能）。</param>
    /// <param name="mergedDrop">合出 2 时必掉的棋子，默认是带气泡的体力资源 11。</param>
    /// <param name="assist">应援配置，默认用例走不到解锁日。</param>
    public static MergeRules Build(int width, string cells, MergeSettings? settings = null,
        Dictionary<int, RewardEntry[]>? rewards = null, int chargeSeconds = 600, int autoUses = 16,
        Dictionary<int, int>? unlockDays = null, MergeOrder[]? orders = null, MergeDay[]? days = null,
        MergeBackpackExpansion[]? expansions = null, MergeShopSettings? shop = null, bool bubbleAsTarget = false,
        int emitterDepleted = 0, int emitterLayers = 1, MergeSchedule[]? schedules = null, MergeAssistSettings? assist = null,
        PieceDrop? mergedDrop = null)
    {
        var initial = cells.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((token, index) =>
        {
            int letter = token.IndexOfAny(StateLetters.ToCharArray());
            return new MergeInitialCell(index + 1, index % width, index / width, int.Parse(token[..letter]),
                (CellState)StateLetters.IndexOf(token[letter]), unlockDays?.GetValueOrDefault(index) ?? 0,
                rewards?.GetValueOrDefault(index) ?? []);
        }).ToArray();
        MergePiece Product(int id, int chain, int level, int result, params PieceDrop[] drops) =>
            new(id: id, kind: PieceKind.Product, resourceType: null, level: level, chainId: chain, mergeResultId: result,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: 0,
                afterMergeDrops: drops, emitter: null);
        // 可上货架的产品：有商城钻石价，可删除，合成不掉落。
        MergePiece ShelfProduct(int id, int chain, int level, int result, int price) =>
            new(id: id, kind: PieceKind.Product, resourceType: null, level: level, chainId: chain, mergeResultId: result,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: price,
                afterMergeDrops: [], emitter: null);
        MergePiece Resource(int id, RewardType type, int chain, int level, int result, int value) =>
            new(id: id, kind: PieceKind.Resource, resourceType: type, level: level, chainId: chain, mergeResultId: result,
                resourceValue: value, bubbleReleasePrice: ReleasePrice, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [],
                emitter: null);
        MergePiece EmitterPiece(int id, int chain, EmitMode mode, int bagPiece, int uses, int depleted = 0, int layers = 1) =>
            new(id: id, kind: PieceKind.Emitter, resourceType: null, level: 1, chainId: chain, mergeResultId: 0,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [],
                emitter: new MergeEmitterRule(mode: mode, dropBag: [new PieceCount(bagPiece, 1)], usesPerLayer: uses,
                    layers: layers, chargeSeconds: chargeSeconds, skipChargeFactor: 7, depletedPieceId: depleted));
        MergePiece Prerequisite(int id, int level, int result) =>
            new(id: id, kind: PieceKind.Prerequisite, resourceType: null, level: level, chainId: StageChain,
                mergeResultId: result, resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0,
                shopDiamondPrice: 0, afterMergeDrops: [], emitter: null);
        MergePiece StageEmitter(int id, int level, int result, params int[] bag) =>
            new(id: id, kind: PieceKind.Emitter, resourceType: null, level: level, chainId: StageChain, mergeResultId: result,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [],
                emitter: new MergeEmitterRule(mode: EmitMode.Manual, dropBag: bag.Select(piece => new PieceCount(piece, 1)).ToArray(),
                    usesPerLayer: 2, layers: 1, chargeSeconds: chargeSeconds, skipChargeFactor: 7, depletedPieceId: 0));
        MergePiece ToolPiece(int id, int chain) =>
            new(id: id, kind: PieceKind.Tool, resourceType: null, level: 1, chainId: chain, mergeResultId: 0,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0,
                afterMergeDrops: [], emitter: null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "client-test", "v1", 7)],
            Settings = settings ?? Settings(),
            Pieces =
            [
                Product(Produced, 1, 1, Merged), Product(Merged, 1, 2, 3, mergedDrop ?? new PieceDrop(StaminaResource, 1, true)),
                Product(3, 1, 3, 0), Product(Plain, 2, 1, 6), Product(6, 2, 2, 0), Product(Other, 3, 1, 8),
                Product(8, 3, 2, 0), Product(SingleLevel, 4, 1, 0),
                new MergePiece(id: Sellable, kind: PieceKind.Product, resourceType: null, level: 1, chainId: 8,
                    mergeResultId: 0, resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Sell,
                    sellPrice: SellPrice, shopDiamondPrice: 0, afterMergeDrops: [], emitter: null),
                Resource(StaminaResource, RewardType.Stamina, 5, 1, 0, ResourceStamina),
                Resource(GoldResource, RewardType.Gold, 9, 1, GoldResourceTop, 1),
                Resource(GoldResourceTop, RewardType.Gold, 9, 2, 0, 2),
                EmitterPiece(Emitter, 6, EmitMode.Manual, Produced, 2, emitterDepleted, emitterLayers),
                EmitterPiece(AutoEmitter, 7, EmitMode.Auto, Plain, autoUses),
                .. ShelfPool.Select((id, index) => ShelfProduct(id, 10 + index, id == ShelfChainTop ? 2 : 1, 0, ShelfPrices[index])),
                Product(ShelfChainLow, 15, 1, ShelfChainTop),
                ShelfProduct(OrderShelfLow, 16, 1, OrderShelfTop, OrderShelfPrices[0]),
                ShelfProduct(OrderShelfTop, 16, 2, 0, OrderShelfPrices[1]),
                Prerequisite(PrerequisiteLow, 1, PrerequisiteLow + 1), Prerequisite(PrerequisiteLow + 1, 2, PrerequisiteLow + 2),
                Prerequisite(PrerequisiteLow + 2, 3, FirstStageEmitter),
                StageEmitter(FirstStageEmitter, 4, ProducingEmitter, Plain),
                StageEmitter(ProducingEmitter, 5, TopStageEmitter, StageProductTop, Plain, StageProduct, StageProductTop),
                StageEmitter(TopStageEmitter, 6, 0, StageProduct),
                Product(StageProduct, StageProductChain, 1, StageProductTop), Product(StageProductTop, StageProductChain, 2, 0),
                ToolPiece(Magnet, 22), ToolPiece(Styler, 23), ToolPiece(Butterfly, 24),
                Product(DeepLow, 25, 1, DeepLow + 1), Product(DeepLow + 1, 25, 2, DeepLow + 2),
                Product(DeepLow + 2, 25, 3, DeepTop), Product(DeepTop, 25, 4, 0)
            ],
            // 开关与正式格子状态表相同。列序：移动、合成、激活、处置、入包、拖起、作为目标、交付。
            CellStates =
            [
                new(CellState.Empty, false, false, false, false, false, false, true, false, null),
                new(CellState.Normal, true, true, true, true, true, true, true, true, null),
                new(CellState.Bubble, true, false, false, false, false, true, bubbleAsTarget, false, CellState.Normal),
                new(CellState.HalfMask, false, true, false, false, false, false, true, false, CellState.Normal),
                new(CellState.DayMask, false, false, false, false, false, false, false, false, CellState.HalfMask),
                new(CellState.NormalMask, false, false, false, false, false, false, false, false, CellState.HalfMask),
                new(CellState.RewardMask, false, false, false, false, false, false, false, false, CellState.HalfMask)
            ],
            InitialCells = initial,
            BackpackExpansions = expansions ?? [],
            Orders = orders ?? [new MergeOrder(1, [new PieceCount(3, 1)], [])],
            Days = days ?? [new MergeDay(1, [], [1])],
            Schedules = schedules ?? [],
            Shop = shop ?? Shop(),
            Tools = new MergeToolSettings(stylerPieceId: Styler, magnetPieceId: Magnet, windRadius: 1, twinWindColumns: 3,
                twinWindRows: 4, sweepMaxLevel: 5, valueNumerator: 3, valueDenominator: 2,
                butterfly: new MergeButterflySettings(pieceId: Butterfly, levelGaps: [new(8, 1), new(6, 2), new(1, 3)], twinFills: 3,
                    twinAnchors: [new(0, 0), new(0, 0), new(0, 0)], spreadDistance: 3, spreadWeight: 5, windFillWeight: 10000,
                    windSweptWeight: 100, windValueWeight: 1)),
            Assist = assist ?? Assist()
        });
    }

    /// <summary>日奖励、揭格奖励里的金币。</summary>
    public static RewardEntry Gold(int count) => new(RewardType.Gold, 0, count);

    /// <summary>棋盘内部一格的八邻格，按 X、再按 Y 从小到大（自动补位的补位顺序）。</summary>
    public static int[] NeighboursOf(int width, int cell) =>
        (from x in Enumerable.Range(cell % width - 1, 3)
            from y in Enumerable.Range(cell / width - 1, 3)
            where x != cell % width || y != cell / width
            select y * width + x).ToArray();
}
