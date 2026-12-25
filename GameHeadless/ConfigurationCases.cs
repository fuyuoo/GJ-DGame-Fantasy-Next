using DGame.SharedGameplay;
using GameLogic;
using Gameplay;
using GameProto;
using Luban;
using static CaseFixture;

/// <summary>规则配置装配的固定用例：受控输入，预期缺项来自 spec 验收 5b。</summary>
internal static class ConfigurationCases
{
    /// <summary>受控表原样装配时的结果。</summary>
    private const string Accepted =
        "Accepted cells=1,1,2,2 merge 1→2 stamina 100/120s backpack 1→2:10 day 1 orders 1 needs 1x1 gives Diamond 10";

    public static FixedCase[] Run(Func<string, ByteBuf> loadTable)
    {
        return
        [
            Case("config-missing-table",
                [
                    "MissingTable TbGameConfig", "MissingTable TbMergeBackpackExpandConfig", "MissingTable TbMergeOrderConfig",
                    "MissingTable TbMergeDayRewardConfig", "MissingTable TbMergeShopConfig", "MissingTable TbMergeAssistConfig",
                    "MissingTable TbMergeScheduleConfig", "MissingTable TbMergeToolConfig"
                ],
                () => MergeRuleTables.Load(new Tables(file =>
                    file is "tbgameconfig" or "tbmergebackpackexpandconfig" or "tbmergeorderconfig" or "tbmergedayrewardconfig"
                        or "tbmergeshopconfig" or "tbmergeassistconfig" or "tbmergescheduleconfig"
                        or "tbmergetoolconfig"
                        ? throw new FileNotFoundException(file)
                        : loadTable(file)))),
            Case("config-missing-field",
                [
                    "MissingField TbMergeBoardConfig[1].StateId",
                    "MissingField TbMergeBoardConfig[1].Version",
                    "MissingField TbGameConfig.StaminaMax",
                    "MissingField TbMergePieceConfig[1].SellPrice",
                    "MissingField TbMergePieceConfig[3].DropBag",
                    "MissingField TbMergePieceConfig[3].UsesPerLayer",
                    "MissingField TbMergePieceConfig[3].Layers",
                    "MissingField TbMergePieceConfig[3].ChargeSeconds",
                    "MissingField TbMergePieceConfig[4].ResourceValue",
                    "MissingField TbMergeInitialBoardConfig[1].PieceId",
                    "MissingField TbMergeInitialBoardConfig[3].Rewards",
                    "MissingField TbMergeInitialBoardConfig[4].UnlockDay",
                    "MissingField TbMergeBackpackExpandConfig[2]"
                ],
                Assemble(tables =>
                {
                    tables.Boards = [new MergeBoardRow(1, 2, 2, "", "", 7)];
                    tables.Settings = Settings(staminaMax: 0, backpackMaxSlots: 2);
                    tables.Pieces =
                    [
                        Piece(1, mergeResultId: 2, disposal: PieceDisposal.Sell), Piece(2),
                        Piece(3, PieceKind.Emitter, emitMode: EmitMode.Manual),
                        Piece(4, PieceKind.Resource, resourceType: RewardType.Gold)
                    ];
                    tables.InitialCells =
                    [
                        Cell(1, 0, 0, 0), Cell(2, 1, 0, 1), Cell(3, 0, 1, 2, CellState.RewardMask),
                        Cell(4, 1, 1, 2, CellState.DayMask)
                    ];
                    tables.BackpackExpansions = [];
                })),
            Case("config-bad-reference",
                [
                    "BadReference TbMergePieceConfig[1].MergeResultId=9",
                    "BadReference TbMergePieceConfig[1].AfterMergeDrops[0]=8",
                    "BadReference TbMergePieceConfig[3].DepletedPieceId=6",
                    "BadReference TbMergePieceConfig[3].DropBag[0]=7",
                    "BadReference TbMergePieceConfig[4].ResourceType=Piece",
                    "BadReference TbMergeCellStateConfig[HalfMask].NextState=9",
                    "BadReference TbMergeInitialBoardConfig[1].Position=(5,0)",
                    "BadReference TbMergeInitialBoardConfig[2].PieceId=6",
                    "BadReference TbMergeInitialBoardConfig[4].Rewards[0].PieceId=5"
                ],
                Assemble(tables =>
                {
                    tables.Pieces =
                    [
                        Piece(1, mergeResultId: 9, drops: [new PieceDrop(8, 1, false)]), Piece(2),
                        Piece(3, PieceKind.Emitter, emitMode: EmitMode.Manual, bag: [new PieceCount(7, 1)], uses: 1,
                            depletedPieceId: 6),
                        Piece(4, PieceKind.Resource, resourceType: RewardType.Piece, resourceValue: 1)
                    ];
                    tables.CellStates = CellStates(halfMaskNext: (CellState)9);
                    tables.InitialCells =
                    [
                        Cell(1, 5, 0, 1), Cell(2, 1, 0, 6), Cell(3, 0, 1, 2),
                        Cell(4, 1, 1, 2, CellState.RewardMask, rewards: [new RewardEntry(RewardType.Piece, 5, 1)])
                    ];
                })),
            // 非发射器行误填的发射器字段经行级转换后仍要校验，不能被丢弃。
            Case("config-stray-emitter-fields",
                [
                    "BadReference TbMergePieceConfig[3].DepletedPieceId=6",
                    "BadReference TbMergePieceConfig[3].DropBag[0]=7"
                ],
                Assemble(tables => tables.Pieces =
                [
                    .. Pieces(),
                    MergeRuleRows.Piece(new MergePieceConfig
                    {
                        Id = 3, Kind = MergePieceKind.Product, Level = 1, ChainId = 1, Disposal = MergeDisposal.Delete,
                        AfterMergeDrops = [], DropBag = [new MergeBagEntry { PieceId = 7, Count = 1 }],
                        DepletedPieceId = 6
                    })
                ])),
            // 发射方式只对发射器、资源类型只对资源棋子：发射器必填发射方式，资源棋子必填体力、金币或钻石，其余棋子都不能填。
            // 行经宿主行级转换装配，确认非发射器行填的发射方式也带进共享核心。
            Case("config-piece-type-validation",
                [
                    "MissingField TbMergePieceConfig[3].EmitMode",
                    "BadReference TbMergePieceConfig[4].EmitMode=Manual",
                    "BadReference TbMergePieceConfig[5].ResourceType=Piece",
                    "MissingField TbMergePieceConfig[6].ResourceType",
                    "BadReference TbMergePieceConfig[7].ResourceType=Gold"
                ],
                Assemble(tables => tables.Pieces =
                [
                    .. Pieces(),
                    Row(3, MergePieceKind.Emitter, row =>
                    {
                        row.EmitMode = null;
                        row.DropBag = [new MergeBagEntry { PieceId = 1, Count = 1 }];
                        row.UsesPerLayer = row.Layers = row.ChargeSeconds = 1;
                    }),
                    Row(4, MergePieceKind.Product, row => row.EmitMode = MergeEmitMode.Manual),
                    Row(5, MergePieceKind.Resource, row => row.ResourceType = MergeRewardType.Piece),
                    Row(6, MergePieceKind.Resource, row => row.ResourceType = null),
                    Row(7, MergePieceKind.Product, row => row.ResourceType = MergeRewardType.Gold)
                ])),
            // 格子状态表 7 种状态都要有行；气泡行的下一状态必填（释放后变成它）。
            Case("config-cell-states",
                [
                    "MissingField TbMergeCellStateConfig[Empty]",
                    "MissingField TbMergeCellStateConfig[NormalMask]",
                    "MissingField TbMergeCellStateConfig[Bubble].NextState"
                ],
                Assemble(tables => tables.CellStates =
                    [.. CellStates(bubbleNext: null).Where(rule => rule.State is not (CellState.Empty or CellState.NormalMask))])),
            // 数值范围：背包初始格数不超过上限且不为负，掉落权重不为负，掉落袋每项数量大于 0。
            Case("config-range",
                [
                    "MissingField TbGameConfig.BackpackInitialSlots",
                    "MissingField TbMergePieceConfig[1].AfterMergeDrops[1].Weight",
                    "MissingField TbMergePieceConfig[3].DropBag[1].Count"
                ],
                Assemble(tables =>
                {
                    tables.Settings = Settings(backpackInitialSlots: 3, backpackMaxSlots: 2);
                    tables.Pieces =
                    [
                        Piece(1, mergeResultId: 2, drops: [new PieceDrop(2, 1, false), new PieceDrop(0, -1, false)]), Piece(2),
                        Piece(3, PieceKind.Emitter, emitMode: EmitMode.Manual, bag: [new PieceCount(1, 1), new PieceCount(2, 0)],
                            uses: 1)
                    ];
                })),
            Case("config-negative-slots", ["MissingField TbGameConfig.BackpackInitialSlots"],
                Assemble(tables => tables.Settings = Settings(backpackInitialSlots: -1, backpackMaxSlots: 2))),
            // 手动发射器每件的体力消耗不为负。
            Case("config-emitter-stamina", ["MissingField TbGameConfig.EmitterStaminaCost"],
                Assemble(tables => tables.Settings = Settings(emitterStaminaCost: -1, backpackMaxSlots: 2))),
            // 自动发射器每件的体力消耗不为负。
            Case("config-auto-emitter-stamina", ["MissingField TbGameConfig.AutoEmitterStaminaCost"],
                Assemble(tables => tables.Settings = Settings(autoEmitterStaminaCost: -1, backpackMaxSlots: 2))),
            // 自动发射器不能耗尽成自动发射器；耗尽成普通棋子、手动发射器耗尽成自动发射器都通过。
            Case("config-depleted-auto-emitter",
                ["BadReference TbMergePieceConfig[3].DepletedPieceId=4", Accepted, Accepted],
                DepletedEmitter(EmitMode.Auto, 4), DepletedEmitter(EmitMode.Auto, 2), DepletedEmitter(EmitMode.Manual, 4)),
            // 初始体力、金币、钻石不为负，0 合法。
            Case("config-initial-resources",
                [
                    "MissingField TbGameConfig.InitialStamina", "MissingField TbGameConfig.InitialGold",
                    "MissingField TbGameConfig.InitialDiamond", Accepted
                ],
                Assemble(tables => tables.Settings =
                    Settings(initialStamina: -1, initialGold: -1, initialDiamond: -1, backpackMaxSlots: 2)),
                Assemble(tables => tables.Settings =
                    Settings(initialStamina: 0, initialGold: 0, initialDiamond: 0, backpackMaxSlots: 2))),
            // 跳过充能的最低钻石价不为负，0 合法。
            Case("config-skip-min-price", ["MissingField TbGameConfig.SkipChargeMinPrice", Accepted],
                Assemble(tables => tables.Settings = Settings(skipChargeMinPrice: -1, backpackMaxSlots: 2)),
                Assemble(tables => tables.Settings = Settings(skipChargeMinPrice: 0, backpackMaxSlots: 2))),
            // 指令时间容差不为负，0 合法。
            Case("config-command-tolerance", ["MissingField TbGameConfig.CommandTimeToleranceSeconds", Accepted],
                Assemble(tables => tables.Settings = Settings(commandTimeToleranceSeconds: -1, backpackMaxSlots: 2)),
                Assemble(tables => tables.Settings = Settings(commandTimeToleranceSeconds: 0, backpackMaxSlots: 2))),
            Case("config-row-count",
                [
                    "InvalidRowCount TbMergePieceConfig rows=0",
                    "InvalidRowCount TbMergeCellStateConfig rows=0",
                    "InvalidRowCount TbMergeBoardConfig rows=2"
                ],
                Assemble(tables =>
                {
                    tables.Boards = [.. Board(), .. Board()];
                    tables.Pieces = [];
                    tables.CellStates = [];
                })),
            Case("config-board-size", ["InvalidRowCount TbMergeInitialBoardConfig rows=3"],
                Assemble(tables => tables.InitialCells = Cells()[..3])),
            // 订单至少一项需求，需求与奖励数量大于 0；经营日从 1 起连续，每天至少一单。
            Case("config-order-missing-field",
                [
                    "MissingField TbMergeOrderConfig[1].Requirements",
                    "MissingField TbMergeOrderConfig[2].Requirements[0].Count",
                    "MissingField TbMergeOrderConfig[2].Rewards[0].Count",
                    "MissingField TbMergeDayRewardConfig[2]",
                    "MissingField TbMergeDayRewardConfig[3].OrderIds"
                ],
                Assemble(tables =>
                {
                    tables.Orders =
                    [
                        new MergeOrder(1, [], []),
                        new MergeOrder(2, [new PieceCount(1, 0)], [new RewardEntry(RewardType.Diamond, 0, 0)])
                    ];
                    tables.Days = [new MergeDay(1, [], [1]), new MergeDay(3, [], [])];
                })),
            // 订单需求、订单奖励和日奖励里的棋子要在棋子表，日奖励表引用的订单要在订单表。
            Case("config-order-bad-reference",
                [
                    "BadReference TbMergeOrderConfig[1].Requirements[0]=9",
                    "BadReference TbMergeOrderConfig[1].Rewards[0].PieceId=8",
                    "BadReference TbMergeDayRewardConfig[1].Rewards[0].PieceId=7",
                    "BadReference TbMergeDayRewardConfig[1].OrderIds[1]=99"
                ],
                Assemble(tables =>
                {
                    tables.Orders = [new MergeOrder(1, [new PieceCount(9, 1)], [new RewardEntry(RewardType.Piece, 8, 1)])];
                    tables.Days = [new MergeDay(1, [new RewardEntry(RewardType.Piece, 7, 1)], [1, 99])];
                })),
            // 订单金币按棋子等级算，奖励列配了金币就报错；日奖励照常可以给金币。
            Case("config-order-gold-reward", ["BadReference TbMergeOrderConfig[1].Rewards[1].Type=Gold", Accepted],
                Assemble(tables => tables.Orders =
                [
                    new MergeOrder(1, [new PieceCount(1, 1)],
                        [new RewardEntry(RewardType.Diamond, 0, 10), new RewardEntry(RewardType.Gold, 0, 5)])
                ]),
                Assemble(tables => tables.Days = [new MergeDay(1, [new RewardEntry(RewardType.Gold, 0, 5)], [1])])),
            // 同一天的订单序列里订单 ID 不能重复；不同经营日可以用同一个订单。
            Case("config-order-duplicate",
                ["Duplicate TbMergeDayRewardConfig[1].OrderIds[2]=1", "Duplicate TbMergeDayRewardConfig[3].OrderIds[1]=2"],
                Assemble(tables =>
                {
                    tables.Orders = [.. Orders(), new MergeOrder(2, [new PieceCount(2, 1)], [])];
                    tables.Days = [new MergeDay(1, [], [1, 2, 1]), new MergeDay(2, [], [1, 2]), new MergeDay(3, [], [2, 2])];
                })),
            // 追加单的前置订单在同一天、排在它前面：不同天、排在后面、指向自己都报错，排在前面通过。
            Case("config-order-after",
                [
                    "BadReference TbMergeOrderConfig[2].AfterOrderId=1", "BadReference TbMergeOrderConfig[2].AfterOrderId=1",
                    "BadReference TbMergeOrderConfig[2].AfterOrderId=2", Accepted
                ],
                AfterOrder(1, new MergeDay(1, [], [1]), new MergeDay(2, [], [2])),
                AfterOrder(1, new MergeDay(1, [], [2, 1])), AfterOrder(2, new MergeDay(1, [], [1, 2])),
                AfterOrder(1, new MergeDay(1, [], [1]), new MergeDay(2, [], [1, 2]))),
            // 可变需求的候选棋子要在棋子表、不重复。
            Case("config-order-first-need",
                [
                    "BadReference TbMergeOrderConfig[1].FirstNeedChoices[1]=9",
                    "Duplicate TbMergeOrderConfig[1].FirstNeedChoices[2]=2", Accepted
                ],
                FirstNeed(2, 9), FirstNeed(2, 1, 2), FirstNeed(2, 1)),
            // 首件固定：发射器要是发射器，棋子要在它的掉落袋里（受控发射器 3 只掉棋子 1），经营日从 1 到配置的天数（受控 2 天）。
            Case("config-first-emission",
                [
                    "BadReference TbGameConfig.FirstEmission.PieceId=2", "BadReference TbGameConfig.FirstEmission.EmitterId=1",
                    "MissingField TbGameConfig.FirstEmission.Day", "BadReference TbGameConfig.FirstEmission.Day=3", Accepted
                ],
                First(new FirstEmission(2, 3, 2)), First(new FirstEmission(2, 1, 1)), First(new FirstEmission(0, 3, 1)),
                First(new FirstEmission(3, 3, 1)), First(new FirstEmission(2, 3, 1))),
            // 教学合成的棋子要在棋子表、不是链顶（受控棋子 2 是链顶），两格都在棋盘内（受控棋盘 2×2）、不是同一格。
            Case("config-opening-merges",
                [
                    "BadReference TbGameConfig.OpeningMerges[0].PieceId=9",
                    "BadReference TbGameConfig.OpeningMerges[1]=(0,0)→(2,0)",
                    "BadReference TbGameConfig.OpeningMerges[0].PieceId=2.MergeResultId=0",
                    "BadReference TbGameConfig.OpeningMerges[1]=(1,1)→(1,1)", Accepted
                ],
                Assemble(tables => tables.Settings =
                    Settings(backpackMaxSlots: 2, openingMerges: [new(0, 0, 1, 0, 9), new(0, 0, 2, 0, 1)])),
                Assemble(tables => tables.Settings =
                    Settings(backpackMaxSlots: 2, openingMerges: [new(0, 0, 1, 0, 2), new(1, 1, 1, 1, 1)])),
                Assemble(tables => tables.Settings = Settings(backpackMaxSlots: 2, openingMerges: [new(0, 0, 1, 0, 1)]))),
            // 在场上限至少 1；订单金币单价和戳破金币不为负，0 合法。
            Case("config-order-settings",
                [
                    "MissingField TbGameConfig.ActiveOrderLimit", "MissingField TbGameConfig.OrderGoldPerLevelOne",
                    "MissingField TbGameConfig.BubblePopGold", Accepted
                ],
                Assemble(tables => tables.Settings =
                    Settings(backpackMaxSlots: 2, activeOrderLimit: 0, orderGoldPerLevelOne: -1, bubblePopGold: -1)),
                Assemble(tables => tables.Settings =
                    Settings(backpackMaxSlots: 2, activeOrderLimit: 1, orderGoldPerLevelOne: 0, bubblePopGold: 0))),
            // 升级派对三个参数至少 1。
            Case("config-party-settings",
                [
                    "MissingField TbGameConfig.PartyUnlockDay", "MissingField TbGameConfig.PartyTriggerLevel",
                    "MissingField TbGameConfig.PartyTargetLevel", Accepted
                ],
                Party(0, 1, 1), Party(1, 0, 1), Party(1, 1, 0), Party(1, 1, 1)),
            new FixedCase("config-party-version",
                ["PartyUnlockDay changed", "PartyTriggerLevel changed", "PartyTargetLevel changed"],
                VersionChanges(
                    ("PartyUnlockDay", tables => tables.Settings = Settings(backpackMaxSlots: 2, partyUnlockDay: PartyLockedDay + 1)),
                    ("PartyTriggerLevel", tables => tables.Settings = Settings(backpackMaxSlots: 2, partyTriggerLevel: 8)),
                    ("PartyTargetLevel", tables => tables.Settings = Settings(backpackMaxSlots: 2, partyTargetLevel: 4)))),
            // 改任一新字段或参数后配置版本都变。基线带发射器 3，首件固定各列单独改。
            new FixedCase("config-order-version",
                [
                    "ActiveOrderLimit changed", "OrderGoldPerLevelOne changed", "BubblePopGold changed", "AfterOrderId changed",
                    "FirstNeedChoices changed", "FirstNeedChoices changed", "OpeningMerges changed",
                    "OpeningMerges.SourceX changed", "OpeningMerges.SourceY changed", "OpeningMerges.TargetX changed",
                    "OpeningMerges.TargetY changed", "OpeningMerges.PieceId changed", "FirstEmission changed",
                    "FirstEmission.Day changed", "FirstEmission.EmitterId changed", "FirstEmission.PieceId changed"
                ],
                OrderVersionChanges()),
            Case("config-order-row-count",
                ["InvalidRowCount TbMergeOrderConfig rows=0", "InvalidRowCount TbMergeDayRewardConfig rows=0"],
                Assemble(tables =>
                {
                    tables.Orders = [];
                    tables.Days = [];
                })),
            // 商城配置的合法范围：商品 ID、每次体力大于 0，免费次数不为负，阶梯价非空且每项大于 0，
            // 购买后上限不小于每次体力，日重置偏移在 0–86399 秒。
            Case("config-shop-range",
                [
                    "MissingField TbMergeShopConfig.StaminaPrices",
                    "MissingField TbMergeShopConfig.StaminaPrices[1]", "MissingField TbMergeShopConfig.StaminaPrices[2]",
                    "MissingField TbMergeShopConfig.DayResetOffsetSeconds",
                    "MissingField TbMergeShopConfig.DayResetOffsetSeconds",
                    "MissingField TbMergeShopConfig.StaminaCapAfterPurchase",
                    "MissingField TbMergeShopConfig.StaminaFreePurchases",
                    "MissingField TbMergeShopConfig.StaminaProductId", "MissingField TbMergeShopConfig.StaminaPerPurchase"
                ],
                Assemble(tables => tables.Shop = Shop(staminaPrices: [])),
                Assemble(tables => tables.Shop = Shop(staminaPrices: [10, 0, -1])),
                Assemble(tables => tables.Shop = Shop(dayResetOffsetSeconds: -1)),
                Assemble(tables => tables.Shop = Shop(dayResetOffsetSeconds: 86400)),
                Assemble(tables => tables.Shop = Shop(staminaCapAfterPurchase: 99)),
                Assemble(tables => tables.Shop = Shop(staminaFreePurchases: -1)),
                Assemble(tables => tables.Shop = Shop(staminaProductId: 0, staminaPerPurchase: 0))),
            // 边界值都合法：日重置偏移 0 与 86399、上限等于每次体力、没有免费次数、阶梯只有一档。
            Case("config-shop-bounds", [Accepted, Accepted, Accepted],
                Assemble(tables => tables.Shop = Shop(dayResetOffsetSeconds: 0, staminaFreePurchases: 0)),
                Assemble(tables => tables.Shop = Shop(dayResetOffsetSeconds: 86399, staminaPrices: [1])),
                Assemble(tables => tables.Shop = Shop(staminaCapAfterPurchase: 100))),
            // 改任一商城字段后配置版本都变：三端靠它发现商城配置不同。
            new FixedCase("config-shop-version",
                [
                    "StaminaProductId changed", "StaminaPerPurchase changed", "StaminaFreePurchases changed",
                    "StaminaPrices changed", "StaminaPrices changed", "StaminaCapAfterPurchase changed",
                    "DayResetOffsetSeconds changed"
                ],
                ShopVersionChanges()),
            // spec #200 列出的货架非法值，每组各自报出表、行、字段：间隔 ≤ 0、打折格数权重和为 0、折扣权重和为 0、
            // 兜底池坏引用、兜底池可售棋子不足 6 个（有一颗价 0、一颗重复）、限购不是 6 项、两颗棋子合成结果相同。
            Case("config-shelf-invalid",
                [
                    "MissingField TbMergeShopConfig.ShelfRefreshSeconds",
                    "MissingField TbMergeShopConfig.ShelfRefreshSeconds",
                    "MissingField TbMergeShopConfig.ShelfDiscountSlotWeights",
                    "MissingField TbMergeShopConfig.ShelfDiscounts",
                    "BadReference TbMergeShopConfig.ShelfFallbackPool[1]=99",
                    "MissingField TbMergeShopConfig.ShelfFallbackPool",
                    "MissingField TbMergeShopConfig.ShelfPurchaseLimits",
                    "Duplicate TbMergePieceConfig[2].MergeResultId=3"
                ],
                Assemble(tables => tables.Shop = Shop(shelfRefreshSeconds: 0)),
                Assemble(tables => tables.Shop = Shop(shelfRefreshSeconds: -1)),
                Assemble(tables => tables.Shop = Shop(shelfDiscountSlotWeights: [0, 0, 0])),
                Assemble(tables => tables.Shop = Shop(shelfDiscounts: [new(3000, 0), new(4000, 0)])),
                Assemble(tables => tables.Shop = Shop(shelfFallbackPool: [1, 99])),
                Shelf([3, 4, 5, 6, 7, 9, 3], unlockDay: 1),
                Assemble(tables => tables.Shop = Shop(shelfPurchaseLimits: [1, 2, 2, 3, 3])),
                Assemble(tables => tables.Pieces = [Piece(1, mergeResultId: 3), Piece(2, mergeResultId: 3), Piece(3)])),
            // 其余货架字段与商城钻石价的合法范围。解锁经营日 0 时货架从第 1 天就走得到，受控表的空兜底池也一起报出。
            Case("config-shelf-range",
                [
                    "MissingField TbMergeShopConfig.ShelfUnlockDay", "MissingField TbMergeShopConfig.ShelfFallbackPool",
                    "MissingField TbMergeShopConfig.ShelfRefreshPrices",
                    "MissingField TbMergeShopConfig.ShelfRefreshPrices[1]",
                    "MissingField TbMergeShopConfig.ShelfPurchaseLimits[5]",
                    "MissingField TbMergeShopConfig.ShelfLastOneWeight",
                    "MissingField TbMergeShopConfig.ShelfLowerLevelChance",
                    "MissingField TbMergeShopConfig.ShelfLowerLevelChance",
                    "MissingField TbMergeShopConfig.ShelfDiscountSlotWeights",
                    "MissingField TbMergeShopConfig.ShelfDiscountSlotWeights[0]",
                    "MissingField TbMergeShopConfig.ShelfDiscounts",
                    "MissingField TbMergeShopConfig.ShelfDiscounts[0].Discount",
                    "MissingField TbMergeShopConfig.ShelfDiscounts[1].Discount",
                    "MissingField TbMergeShopConfig.ShelfDiscounts[1].Weight",
                    "MissingField TbMergePieceConfig[2].ShopDiamondPrice"
                ],
                Assemble(tables => tables.Shop = Shop(shelfUnlockDay: 0)),
                Assemble(tables => tables.Shop = Shop(shelfRefreshPrices: [])),
                Assemble(tables => tables.Shop = Shop(shelfRefreshPrices: [10, 0])),
                Assemble(tables => tables.Shop = Shop(shelfPurchaseLimits: [1, 2, 2, 3, 3, 0])),
                Assemble(tables => tables.Shop = Shop(shelfLastOneWeight: 0)),
                Assemble(tables => tables.Shop = Shop(shelfLowerLevelChance: -1)),
                Assemble(tables => tables.Shop = Shop(shelfLowerLevelChance: 10001)),
                Assemble(tables => tables.Shop = Shop(shelfDiscountSlotWeights: [50, 35])),
                Assemble(tables => tables.Shop = Shop(shelfDiscountSlotWeights: [-1, 1, 1])),
                Assemble(tables => tables.Shop = Shop(shelfDiscounts: [])),
                Assemble(tables => tables.Shop = Shop(shelfDiscounts: [new(0, 10)])),
                Assemble(tables => tables.Shop = Shop(shelfDiscounts: [new(3000, 10), new(10001, -1)])),
                Assemble(tables => tables.Pieces = [Piece(1, mergeResultId: 2), Piece(2, shopDiamondPrice: -1)])),
            // 边界值都合法：兜底池正好 6 个可售（另有价 0 与重复的项）；货架走不到时（解锁经营日大于经营日表天数，
            // 自建夹具的做法）不要求兜底池；概率 0 与 10000、折扣 1 与 10000、打折格数只有一项权重不为 0。
            Case("config-shelf-bounds", [Accepted, Accepted, Accepted, Accepted],
                Shelf([9, 3, 4, 5, 6, 7, 8, 3], unlockDay: 1),
                Shelf([3, 4, 5, 6, 7, 9], unlockDay: 2),
                Assemble(tables => tables.Shop = Shop(shelfLowerLevelChance: 0, shelfDiscounts: [new(1, 1), new(10000, 0)])),
                Assemble(tables => tables.Shop = Shop(shelfLowerLevelChance: 10000, shelfDiscountSlotWeights: [0, 0, 1]))),
            // 改任一货架字段或某颗棋子的商城钻石价后配置版本都变。
            new FixedCase("config-shelf-version",
                [
                    "ShelfUnlockDay changed", "ShelfRefreshSeconds changed", "ShelfRefreshPrices changed",
                    "ShelfPurchaseLimits changed", "ShelfFallbackPool changed", "ShelfLastOneWeight changed",
                    "ShelfLowerLevelChance changed", "ShelfDiscountSlotWeights changed", "ShelfDiscounts changed",
                    "ShelfDiscounts changed", "ShopDiamondPrice changed"
                ],
                VersionChanges(
                    ("ShelfUnlockDay", tables => tables.Shop = Shop(shelfUnlockDay: 98)),
                    ("ShelfRefreshSeconds", tables => tables.Shop = Shop(shelfRefreshSeconds: 21599)),
                    ("ShelfRefreshPrices", tables => tables.Shop = Shop(shelfRefreshPrices: [10, 20, 30, 60])),
                    ("ShelfPurchaseLimits", tables => tables.Shop = Shop(shelfPurchaseLimits: [1, 2, 2, 3, 3, 4])),
                    ("ShelfFallbackPool", tables => tables.Shop = Shop(shelfFallbackPool: [2])),
                    ("ShelfLastOneWeight", tables => tables.Shop = Shop(shelfLastOneWeight: 4)),
                    ("ShelfLowerLevelChance", tables => tables.Shop = Shop(shelfLowerLevelChance: 4999)),
                    ("ShelfDiscountSlotWeights", tables => tables.Shop = Shop(shelfDiscountSlotWeights: [50, 35, 16])),
                    ("ShelfDiscounts", tables => tables.Shop =
                        Shop(shelfDiscounts: [new(3500, 10), new(4000, 20), new(5000, 30), new(6000, 40)])),
                    ("ShelfDiscounts", tables => tables.Shop =
                        Shop(shelfDiscounts: [new(3000, 11), new(4000, 20), new(5000, 30), new(6000, 40)])),
                    ("ShopDiamondPrice", tables => tables.Pieces = [Piece(1, mergeResultId: 2), Piece(2, shopDiamondPrice: 5)]))),
            // 明星日程表（spec #434「规则与存档」）：漏配报缺表；以下各报到具体行。经营日表 3 天，日程可以配在最后一天，不能超出天数。
            Case("config-schedule-missing-table", ["MissingTable TbMergeScheduleConfig"],
                Assemble(tables => tables.Schedules = null)),
            Case("config-schedule-duplicate-id", ["Duplicate TbMergeScheduleConfig[81].Id=81"],
                Schedules(new MergeSchedule(81, 1, [1]), new MergeSchedule(81, 2, [1]))),
            Case("config-schedule-day-range",
                ["MissingField TbMergeScheduleConfig[81].Day", "MissingField TbMergeScheduleConfig[81].Day", Accepted],
                Schedules(new MergeSchedule(81, 0, [1])), Schedules(new MergeSchedule(81, 4, [1])),
                Schedules(new MergeSchedule(81, 3, [1]))),
            Case("config-schedule-duplicate-day", ["Duplicate TbMergeScheduleConfig[82].Day=1"],
                Schedules(new MergeSchedule(81, 1, [1]), new MergeSchedule(82, 1, [1]))),
            Case("config-schedule-empty-choices", ["MissingField TbMergeScheduleConfig[81].Choices"],
                Schedules(new MergeSchedule(81, 1, []))),
            Case("config-schedule-nonpositive-choice",
                ["MissingField TbMergeScheduleConfig[81].Choices[1]", "MissingField TbMergeScheduleConfig[81].Choices[0]"],
                Schedules(new MergeSchedule(81, 1, [1, 0])), Schedules(new MergeSchedule(81, 1, [-2]))),
            Case("config-schedule-duplicate-choice", ["Duplicate TbMergeScheduleConfig[81].Choices[2]=1"],
                Schedules(new MergeSchedule(81, 1, [1, 2, 1]))),
            // 道具棋子配置表（spec #579）：半径不为负、等级上限至少 1、系数为正；边界值合法。
            Case("config-tool-range",
                [
                    "MissingField TbMergeToolConfig.WindRadius", "MissingField TbMergeToolConfig.TwinWindColumns",
                    "MissingField TbMergeToolConfig.TwinWindRows", "MissingField TbMergeToolConfig.SweepMaxLevel",
                    "MissingField TbMergeToolConfig.ValueNumerator", "MissingField TbMergeToolConfig.ValueDenominator",
                    "MissingField TbMergeToolConfig.ValueNumerator", "MissingField TbMergeToolConfig.ValueDenominator", Accepted
                ],
                ToolTable(Tools(windRadius: -1)), ToolTable(Tools(twinWindColumns: -1)), ToolTable(Tools(twinWindRows: -1)),
                ToolTable(Tools(sweepMaxLevel: 0)), ToolTable(Tools(valueNumerator: 0)), ToolTable(Tools(valueDenominator: 0)),
                ToolTable(Tools(valueNumerator: -1)), ToolTable(Tools(valueDenominator: -1)),
                ToolTable(Tools(windRadius: 0, twinWindColumns: 0, twinWindRows: 0, sweepMaxLevel: 1, valueNumerator: 1,
                    valueDenominator: 1))),
            // 造型机、磁铁要在棋子表、是道具棋子、互不相同（受控棋子 1 是产品，8、9 是道具）。
            Case("config-tool-reference",
                [
                    "BadReference TbMergeToolConfig.StylerPieceId=99", "BadReference TbMergeToolConfig.MagnetPieceId=1.Kind=Product",
                    "Duplicate TbMergeToolConfig.MagnetPieceId=8", Accepted
                ],
                ToolTable(Tools(stylerPieceId: 99)), ToolTable(Tools(magnetPieceId: 1)),
                ToolTable(Tools(stylerPieceId: 8, magnetPieceId: 8)), ToolTable(Tools(stylerPieceId: 8, magnetPieceId: 9))),
            // 蝴蝶字段（spec #607）：跨级上限从大到小、最后一条下限为 1、至少跨 1 级；双蝶至少补 1 件；参考格不少于件数、都在 2×2 棋盘里；
            // 分散和权重不为负。边界值合法。
            Case("config-butterfly-range",
                [
                    "MissingField TbMergeToolConfig.ButterflyLevelGaps",
                    "MissingField TbMergeToolConfig.ButterflyLevelGaps[1].MinLevel",
                    "MissingField TbMergeToolConfig.ButterflyLevelGaps[1].MinLevel",
                    "MissingField TbMergeToolConfig.ButterflyLevelGaps[0].MinLevel",
                    "MissingField TbMergeToolConfig.ButterflyLevelGaps[0].MaxGap",
                    "MissingField TbMergeToolConfig.ButterflyTwinFills", "MissingField TbMergeToolConfig.ButterflyTwinAnchors",
                    "BadReference TbMergeToolConfig.ButterflyTwinAnchors[2]=(2,0)",
                    "BadReference TbMergeToolConfig.ButterflyTwinAnchors[2]=(0,-1)",
                    "MissingField TbMergeToolConfig.ButterflySpreadDistance", "MissingField TbMergeToolConfig.ButterflySpreadWeight",
                    "MissingField TbMergeToolConfig.ButterflyWindFillWeight", "MissingField TbMergeToolConfig.ButterflyWindSweptWeight",
                    "MissingField TbMergeToolConfig.ButterflyWindValueWeight", Accepted
                ],
                ButterflyTable(Butterfly(levelGaps: [])), ButterflyTable(Butterfly(levelGaps: [new(6, 2), new(6, 2), new(1, 3)])),
                ButterflyTable(Butterfly(levelGaps: [new(6, 2), new(2, 3)])), ButterflyTable(Butterfly(levelGaps: [new(2, 3)])),
                ButterflyTable(Butterfly(levelGaps: [new(1, 0)])),
                ButterflyTable(Butterfly(twinFills: 0)), ButterflyTable(Butterfly(twinFills: 4)),
                ButterflyTable(Butterfly(twinAnchors: [new(0, 0), new(1, 1), new(2, 0)])),
                ButterflyTable(Butterfly(twinAnchors: [new(0, 0), new(1, 1), new(0, -1)])),
                ButterflyTable(Butterfly(spreadDistance: -1)), ButterflyTable(Butterfly(spreadWeight: -1)),
                ButterflyTable(Butterfly(windFillWeight: -1)), ButterflyTable(Butterfly(windSweptWeight: -1)),
                ButterflyTable(Butterfly(windValueWeight: -1)),
                ButterflyTable(Butterfly(levelGaps: [new(1, 1)], twinFills: 1, twinAnchors: [new(1, 1)], spreadDistance: 0,
                    spreadWeight: 0, windFillWeight: 0, windSweptWeight: 0, windValueWeight: 0))),
            Case("config-butterfly-reference",
                [
                    "BadReference TbMergeToolConfig.ButterflyPieceId=99", "BadReference TbMergeToolConfig.ButterflyPieceId=1.Kind=Product",
                    "Duplicate TbMergeToolConfig.ButterflyPieceId=8", "Duplicate TbMergeToolConfig.ButterflyPieceId=9", Accepted
                ],
                ButterflyTable(Butterfly(99)), ButterflyTable(Butterfly(1)),
                ToolTable(Tools(stylerPieceId: 8, butterfly: Butterfly(8))), ToolTable(Tools(magnetPieceId: 9, butterfly: Butterfly(9))),
                ToolTable(Tools(stylerPieceId: 8, butterfly: Butterfly(9)))),
            // 改任一规则字段后配置版本都变。两边用同一张棋子表。
            new FixedCase("config-tool-version",
                [
                    "StylerPieceId changed", "MagnetPieceId changed", "WindRadius changed", "TwinWindColumns changed",
                    "TwinWindRows changed", "SweepMaxLevel changed", "ValueNumerator changed", "ValueDenominator changed",
                    "ButterflyPieceId changed", "ButterflyLevelGaps changed", "ButterflyLevelGaps.MinLevel changed",
                    "ButterflyLevelGaps.MaxGap changed", "ButterflyTwinFills changed", "ButterflyTwinAnchors changed",
                    "ButterflyTwinAnchors.X changed", "ButterflyTwinAnchors.Y changed", "ButterflySpreadDistance changed",
                    "ButterflySpreadWeight changed", "ButterflyWindFillWeight changed", "ButterflyWindSweptWeight changed",
                    "ButterflyWindValueWeight changed"
                ],
                ToolVersionChanges()),
            // 应援配置（spec #588）：权重全为 0、件数小于 1、道具不是道具棋子、某条普通产品链缺少能抽中的等级，各自报出字段。
            Case("config-assist-invalid",
                [
                    "MissingField TbMergeAssistConfig.LaterCounts", "MissingField TbMergeAssistConfig.LaterLevels",
                    "MissingField TbMergeAssistConfig.ToolWeights", "MissingField TbMergeAssistConfig.ToolWeights",
                    "MissingField TbMergeAssistConfig.LaterCounts[1].Value", "MissingField TbMergeAssistConfig.FirstMaterialCount",
                    "BadReference TbMergeAssistConfig.FixedTools[0]=1.Kind=Product",
                    "BadReference TbMergeAssistConfig.FixedTools[1]=99",
                    "BadReference TbMergeAssistConfig.ToolWeights[1].PieceId=2.Kind=Product",
                    "BadReference TbMergeAssistConfig.LaterLevels[1].Value=2.ChainId=3"
                ],
                AssistRules(OpenAssist(laterCounts: [new(4, 0), new(5, 0)])),
                AssistRules(OpenAssist(laterLevels: [new(1, 0), new(2, 0)])),
                AssistRules(OpenAssist(toolWeights: [new(20, 0)])),
                AssistRules(OpenAssist(toolWeights: [])),
                AssistRules(OpenAssist(laterCounts: [new(4, 1), new(0, 1)])),
                AssistRules(OpenAssist(firstMaterialCount: 0)),
                AssistRules(OpenAssist(fixedTools: [1])),
                AssistRules(OpenAssist(fixedTools: [20, 99])),
                AssistRules(OpenAssist(toolWeights: [new(20, 1), new(2, 1)])),
                AssistRules(OpenAssist(), Piece(5, chainId: 3))),
            // 其余字段的合法范围；每日上限同一天写两次时取哪条说不清，也报错。
            Case("config-assist-range",
                [
                    "MissingTable TbMergeAssistConfig", "MissingField TbMergeAssistConfig.UnlockDay",
                    "MissingField TbMergeAssistConfig.FirstTarget", "MissingField TbMergeAssistConfig.LaterTarget",
                    "MissingField TbMergeAssistConfig.NeedMissingFromDay", "MissingField TbMergeAssistConfig.ToolWeights[1].Weight",
                    "MissingField TbMergeAssistConfig.LaterCounts[1].Weight", "MissingField TbMergeAssistConfig.LaterLevels[2].Value",
                    "MissingField TbMergeAssistConfig.DayClaimLimits[0].Day",
                    "MissingField TbMergeAssistConfig.DayClaimLimits[0].Limit",
                    "Duplicate TbMergeAssistConfig.DayClaimLimits[1].Day=5"
                ],
                Assemble(tables => tables.Assist = null),
                AssistRules(OpenAssist(unlockDay: 0)), AssistRules(OpenAssist(firstTarget: 0)),
                AssistRules(OpenAssist(laterTarget: 0)), AssistRules(OpenAssist(needMissingFromDay: 0)),
                AssistRules(OpenAssist(toolWeights: [new(20, 2), new(20, -1)])),
                AssistRules(OpenAssist(laterCounts: [new(4, 2), new(5, -1)])),
                AssistRules(OpenAssist(laterLevels: [new(1, 1), new(2, 1), new(0, 0)])),
                AssistRules(OpenAssist(dayClaimLimits: [new(0, 1)])),
                AssistRules(OpenAssist(dayClaimLimits: [new(5, -1)])),
                AssistRules(OpenAssist(dayClaimLimits: [new(5, 1), new(5, 2)]))),
            // 都合法：完整的一组；没有固定道具和每日上限；产品链缺的等级权重为 0，抽不中；链上低级是前置棋子；
            // 解锁经营日大于经营日表天数时走不到，不要求道具权重和链的等级。
            Case("config-assist-bounds", [Accepted, Accepted, Accepted, Accepted, Accepted],
                AssistRules(OpenAssist()), AssistRules(OpenAssist(fixedTools: [], dayClaimLimits: [])),
                AssistRules(OpenAssist(laterLevels: [new(1, 1), new(2, 0)]), Piece(5, chainId: 3)),
                AssistRules(OpenAssist(), Piece(5, PieceKind.Prerequisite, chainId: 3), Piece(6, chainId: 3, level: 2)),
                AssistRules(OpenAssist(unlockDay: 2, toolWeights: []), Piece(5, chainId: 3))),
            // 改任一应援规则字段后配置版本都变；列表分别改值、权重和项数。
            new FixedCase("config-assist-version",
                [
                    "UnlockDay changed", "FirstTarget changed", "LaterTarget changed", "FirstMaterialCount changed",
                    "FixedTools changed", "ToolWeights.PieceId changed", "ToolWeights.Weight changed", "LaterCounts.Value changed",
                    "LaterCounts.Weight changed", "LaterCounts.Count changed", "LaterLevels.Value changed",
                    "LaterLevels.Weight changed", "DayClaimLimits.Day changed", "DayClaimLimits.Limit changed",
                    "DayClaimLimits.Count changed", "NeedMissingFromDay changed"
                ],
                AssistVersionChanges(
                    ("UnlockDay", OpenAssist(unlockDay: 2)), ("FirstTarget", OpenAssist(firstTarget: 3)),
                    ("LaterTarget", OpenAssist(laterTarget: 5)), ("FirstMaterialCount", OpenAssist(firstMaterialCount: 6)),
                    ("FixedTools", OpenAssist(fixedTools: [21])), ("ToolWeights.PieceId", OpenAssist(toolWeights: [new(21, 1)])),
                    ("ToolWeights.Weight", OpenAssist(toolWeights: [new(20, 2)])),
                    ("LaterCounts.Value", OpenAssist(laterCounts: [new(3, 1), new(5, 1)])),
                    ("LaterCounts.Weight", OpenAssist(laterCounts: [new(4, 1), new(5, 2)])),
                    ("LaterCounts.Count", OpenAssist(laterCounts: [new(4, 1)])),
                    ("LaterLevels.Value", OpenAssist(laterLevels: [new(2, 1), new(1, 1)])),
                    ("LaterLevels.Weight", OpenAssist(laterLevels: [new(1, 1), new(2, 2)])),
                    ("DayClaimLimits.Day", OpenAssist(dayClaimLimits: [new(6, 1)])),
                    ("DayClaimLimits.Limit", OpenAssist(dayClaimLimits: [new(5, 2)])),
                    ("DayClaimLimits.Count", OpenAssist(dayClaimLimits: [])),
                    ("NeedMissingFromDay", OpenAssist(needMissingFromDay: 6)))),
            Case("config-accepted", [Accepted], Assemble(_ => { }))
        ];
    }

    /// <summary>棋子表加两件道具棋子 8、9，道具棋子配置表为 <paramref name="tools"/>。</summary>
    private static Func<MergeRules> ToolTable(MergeToolSettings tools) => Assemble(tables =>
    {
        tables.Pieces = [.. Pieces(), Piece(8, PieceKind.Tool), Piece(9, PieceKind.Tool)];
        tables.Tools = tools;
    });

    private static Func<MergeRules> ButterflyTable(MergeButterflySettings butterfly) => ToolTable(Tools(butterfly: butterfly));

    private static string[] ToolVersionChanges()
    {
        MergeToolSettings Changed(MergeButterflySettings butterfly) => Tools(butterfly: butterfly);
        string baseline = ToolTable(Tools())().ConfigurationVersion;
        (string Field, MergeToolSettings Tools)[] changes =
        [
            ("StylerPieceId", Tools(stylerPieceId: 8)), ("MagnetPieceId", Tools(magnetPieceId: 8)),
            ("WindRadius", Tools(windRadius: 2)), ("TwinWindColumns", Tools(twinWindColumns: 2)),
            ("TwinWindRows", Tools(twinWindRows: 3)), ("SweepMaxLevel", Tools(sweepMaxLevel: 4)),
            ("ValueNumerator", Tools(valueNumerator: 4)), ("ValueDenominator", Tools(valueDenominator: 1)),
            ("ButterflyPieceId", Changed(Butterfly(8))), ("ButterflyLevelGaps", Changed(Butterfly(levelGaps: [new(8, 1), new(1, 3)]))),
            ("ButterflyLevelGaps.MinLevel", Changed(Butterfly(levelGaps: [new(8, 1), new(5, 2), new(1, 3)]))),
            ("ButterflyLevelGaps.MaxGap", Changed(Butterfly(levelGaps: [new(8, 1), new(6, 2), new(1, 4)]))),
            ("ButterflyTwinFills", Changed(Butterfly(twinFills: 2))),
            ("ButterflyTwinAnchors", Changed(Butterfly(twinAnchors: [new(0, 0), new(0, 0), new(0, 0), new(0, 0)]))),
            ("ButterflyTwinAnchors.X", Changed(Butterfly(twinAnchors: [new(0, 0), new(0, 0), new(1, 0)]))),
            ("ButterflyTwinAnchors.Y", Changed(Butterfly(twinAnchors: [new(0, 0), new(0, 0), new(0, 1)]))),
            ("ButterflySpreadDistance", Changed(Butterfly(spreadDistance: 2))), ("ButterflySpreadWeight", Changed(Butterfly(spreadWeight: 4))),
            ("ButterflyWindFillWeight", Changed(Butterfly(windFillWeight: 9999))),
            ("ButterflyWindSweptWeight", Changed(Butterfly(windSweptWeight: 99))),
            ("ButterflyWindValueWeight", Changed(Butterfly(windValueWeight: 2)))
        ];
        return changes.Select(change =>
            $"{change.Field} {(ToolTable(change.Tools)().ConfigurationVersion == baseline ? "unchanged" : "changed")}").ToArray();
    }

    /// <summary>订单 2 是 <paramref name="after"/> 的追加单，经营日表为 <paramref name="days"/>。</summary>
    private static Func<MergeRules> AfterOrder(int after, params MergeDay[] days) => Assemble(tables =>
    {
        tables.Orders = [.. Orders(), new MergeOrder(2, [new PieceCount(2, 1)], [], afterOrderId: after)];
        tables.Days = days;
    });

    /// <summary>订单 1 的第一项需求有候选 <paramref name="choices"/>。</summary>
    private static Func<MergeRules> FirstNeed(params int[] choices) => Assemble(tables => tables.Orders =
        [new MergeOrder(1, [new PieceCount(1, 1)], [new RewardEntry(RewardType.Diamond, 0, 10)], firstNeedChoices: choices)]);

    /// <summary>共 2 天，棋子表加手动发射器 3（掉落袋只有棋子 1），首件固定为 <paramref name="first"/>。</summary>
    private static Func<MergeRules> First(FirstEmission first) => Assemble(tables =>
    {
        tables.Days = [new MergeDay(1, [], [1]), new MergeDay(2, [], [1])];
        tables.Pieces = [.. Pieces(), Emitter(3, 1)];
        tables.Settings = Settings(backpackMaxSlots: 2, firstEmission: first);
    });

    private static MergePiece Emitter(int id, params int[] bag) => Piece(id, PieceKind.Emitter, emitMode: EmitMode.Manual,
        bag: [.. bag.Select(piece => new PieceCount(piece, 1))], uses: 1);

    /// <summary>
    /// 每行把「改前」「改后」各装配一次，比较配置版本。每次只差一个字段；两边共用同一张棋子表（1→2→5，发射器 3、4 都掉棋子 1、2）
    /// 和三天的日奖励表，第 1 天两单。
    /// </summary>
    private static string[] OrderVersionChanges()
    {
        string Version(MergeSettings settings, int after = 0, params int[] choices) => Assemble(tables =>
        {
            tables.Pieces =
                [Piece(1, mergeResultId: 2), Piece(2, mergeResultId: 5), Piece(5), Emitter(3, 1, 2), Emitter(4, 1, 2)];
            tables.Settings = settings;
            tables.Orders =
                [.. Orders(), new MergeOrder(2, [new PieceCount(2, 1)], [], afterOrderId: after, firstNeedChoices: choices)];
            tables.Days = [new MergeDay(1, [], [1, 2]), new MergeDay(2, [], [1]), new MergeDay(3, [], [1])];
        })().ConfigurationVersion;
        MergeSettings Opening(int sourceX, int sourceY, int targetX, int targetY, int piece) =>
            Settings(backpackMaxSlots: 2, openingMerges: [new(sourceX, sourceY, targetX, targetY, piece)]);
        MergeSettings Emission(int day, int emitter, int piece) =>
            Settings(backpackMaxSlots: 2, firstEmission: new FirstEmission(day, emitter, piece));
        var plain = Settings(backpackMaxSlots: 2);
        (string Field, string Before, string After)[] changes =
        [
            ("ActiveOrderLimit", Version(plain), Version(Settings(backpackMaxSlots: 2, activeOrderLimit: 4))),
            ("OrderGoldPerLevelOne", Version(plain), Version(Settings(backpackMaxSlots: 2, orderGoldPerLevelOne: 2))),
            ("BubblePopGold", Version(plain), Version(Settings(backpackMaxSlots: 2, bubblePopGold: 2))),
            ("AfterOrderId", Version(plain), Version(plain, after: 1)),
            ("FirstNeedChoices", Version(plain), Version(plain, 0, 1)),
            ("FirstNeedChoices", Version(plain, 0, 1, 2), Version(plain, 0, 2, 1)),
            ("OpeningMerges", Version(plain), Version(Opening(0, 0, 1, 0, 1))),
            ("OpeningMerges.SourceX", Version(Opening(0, 0, 1, 1, 1)), Version(Opening(1, 0, 1, 1, 1))),
            ("OpeningMerges.SourceY", Version(Opening(0, 0, 1, 0, 1)), Version(Opening(0, 1, 1, 0, 1))),
            ("OpeningMerges.TargetX", Version(Opening(0, 0, 1, 1, 1)), Version(Opening(0, 0, 0, 1, 1))),
            ("OpeningMerges.TargetY", Version(Opening(0, 0, 1, 0, 1)), Version(Opening(0, 0, 1, 1, 1))),
            ("OpeningMerges.PieceId", Version(Opening(0, 0, 1, 0, 1)), Version(Opening(0, 0, 1, 0, 2))),
            ("FirstEmission", Version(plain), Version(Emission(2, 3, 1))),
            ("FirstEmission.Day", Version(Emission(2, 3, 1)), Version(Emission(3, 3, 1))),
            ("FirstEmission.EmitterId", Version(Emission(2, 3, 1)), Version(Emission(2, 4, 1))),
            ("FirstEmission.PieceId", Version(Emission(2, 3, 1)), Version(Emission(2, 3, 2)))
        ];
        return changes.Select(change =>
            $"{change.Field} {(change.Before == change.After ? "unchanged" : "changed")}").ToArray();
    }

    /// <summary>经营日表 3 天（每天一单 1），明星日程表为 <paramref name="schedules"/>。</summary>
    private static Func<MergeRules> Schedules(params MergeSchedule[] schedules) => Assemble(tables =>
    {
        tables.Days = [new(1, [], [1]), new(2, [], [1]), new(3, [], [1])];
        tables.Schedules = schedules;
    });

    /// <summary>
    /// 货架用的棋子表与商城表：棋子 3–8 商城钻石价 2（可售），棋子 9 价 0（不上架）；兜底池为
    /// <paramref name="pool"/>。受控经营日表只有 1 天：解锁经营日 1 时货架走得到，2 时走不到。
    /// </summary>
    private static Func<MergeRules> Shelf(int[] pool, int unlockDay) => Assemble(tables =>
    {
        tables.Pieces = [.. Pieces(), .. Enumerable.Range(3, 6).Select(id => Piece(id, shopDiamondPrice: 2)), Piece(9)];
        tables.Shop = Shop(shelfUnlockDay: unlockDay, shelfFallbackPool: pool);
    });

    private static Func<MergeRules> Party(int unlockDay, int triggerLevel, int targetLevel) => Assemble(tables => tables.Settings =
        Settings(backpackMaxSlots: 2, partyUnlockDay: unlockDay, partyTriggerLevel: triggerLevel, partyTargetLevel: targetLevel));

    /// <summary>
    /// 第 1 天就解锁的应援配置，道具是棋子 20，件数 4、5，等级 1、2；配 <see cref="AssistRules"/> 的棋子表正好合法。
    /// </summary>
    private static MergeAssistSettings OpenAssist(int unlockDay = 1, int firstTarget = 2, int laterTarget = 4,
        int firstMaterialCount = 5, int[]? fixedTools = null, WeightedPiece[]? toolWeights = null,
        WeightedValue[]? laterCounts = null, WeightedValue[]? laterLevels = null, DayLimit[]? dayClaimLimits = null,
        int needMissingFromDay = 5) =>
        Assist(unlockDay, firstTarget, laterTarget, firstMaterialCount, fixedTools ?? [20], toolWeights ?? [new(20, 1)],
            laterCounts ?? [new(4, 1), new(5, 1)], laterLevels ?? [new(1, 1), new(2, 1)], dayClaimLimits, needMissingFromDay);

    /// <summary>棋子表是一条两级产品链（1→2）、道具棋子 20 和 21，再加 <paramref name="extra"/>；受控经营日表只有 1 天。</summary>
    private static Func<MergeRules> AssistRules(MergeAssistSettings assist, params MergePiece[] extra) => Assemble(tables =>
    {
        tables.Pieces =
        [
            Piece(1, mergeResultId: 2), Piece(2, level: 2), Piece(20, PieceKind.Tool, chainId: 20),
            Piece(21, PieceKind.Tool, chainId: 21), .. extra
        ];
        tables.Assist = assist;
    });

    /// <summary>每组应援配置单独装配一次，逐个与 <see cref="OpenAssist"/> 默认值的配置版本比较。</summary>
    private static string[] AssistVersionChanges(params (string Field, MergeAssistSettings Assist)[] changes)
    {
        string baseline = AssistRules(OpenAssist())().ConfigurationVersion;
        return changes.Select(change =>
            $"{change.Field} {(AssistRules(change.Assist)().ConfigurationVersion == baseline ? "unchanged" : "changed")}").ToArray();
    }

    /// <summary>每组改动单独装配一次，逐个与受控表原样装配的配置版本比较。</summary>
    private static string[] VersionChanges(params (string Field, Action<MergeRuleSources> Change)[] changes)
    {
        string baseline = Assemble(_ => { })().ConfigurationVersion;
        return changes.Select(change =>
            $"{change.Field} {(Assemble(change.Change)().ConfigurationVersion == baseline ? "unchanged" : "changed")}").ToArray();
    }

    /// <summary>每个商城字段单独改一次，逐个与默认商城配置的配置版本比较。阶梯价分别改一档的值和档数。</summary>
    private static string[] ShopVersionChanges()
    {
        string baseline = Assemble(_ => { })().ConfigurationVersion;
        (string Field, MergeShopSettings Shop)[] changes =
        [
            ("StaminaProductId", Shop(staminaProductId: 2)),
            ("StaminaPerPurchase", Shop(staminaPerPurchase: 50)),
            ("StaminaFreePurchases", Shop(staminaFreePurchases: 0)),
            ("StaminaPrices", Shop(staminaPrices: [10, 10, 10, 20, 20, 30, 40])),
            ("StaminaPrices", Shop(staminaPrices: [10, 10, 10, 20, 20, 30])),
            ("StaminaCapAfterPurchase", Shop(staminaCapAfterPurchase: 998)),
            ("DayResetOffsetSeconds", Shop(dayResetOffsetSeconds: 0))
        ];
        return changes.Select(change =>
        {
            string version = Assemble(tables => tables.Shop = change.Shop)().ConfigurationVersion;
            return $"{change.Field} {(version == baseline ? "unchanged" : "changed")}";
        }).ToArray();
    }

    private static MergeBoardRow[] Board() => [new(1, 2, 2, "case", "v1", 7)];

    /// <summary>棋子 3 是 <paramref name="mode"/> 发射器、耗尽成 <paramref name="depletedPieceId"/>，棋子 4 是自动发射器。</summary>
    private static Func<MergeRules> DepletedEmitter(EmitMode mode, int depletedPieceId) => Assemble(tables => tables.Pieces =
    [
        .. Pieces(),
        Piece(3, PieceKind.Emitter, emitMode: mode, bag: [new PieceCount(1, 1)], uses: 1, depletedPieceId: depletedPieceId),
        Piece(4, PieceKind.Emitter, emitMode: EmitMode.Auto, bag: [new PieceCount(1, 1)], uses: 1)
    ]);

    private static MergePiece Piece(int id, PieceKind kind = PieceKind.Product, EmitMode? emitMode = null,
        RewardType? resourceType = null, int mergeResultId = 0, PieceDisposal disposal = PieceDisposal.Delete,
        int resourceValue = 0, PieceDrop[]? drops = null, PieceCount[]? bag = null, int uses = 0, int depletedPieceId = 0,
        int shopDiamondPrice = 0, int level = 1, int chainId = 1)
        => new(id: id, kind: kind, resourceType: resourceType, level: level, chainId: chainId, mergeResultId: mergeResultId,
            resourceValue: resourceValue, bubbleReleasePrice: 0, disposal: disposal, sellPrice: 0,
            shopDiamondPrice: shopDiamondPrice, afterMergeDrops: drops ?? [],
            emitter: kind == PieceKind.Emitter
                ? new MergeEmitterRule(mode: emitMode, dropBag: bag ?? [], usesPerLayer: uses, layers: uses,
                    chargeSeconds: uses, skipChargeFactor: 0, depletedPieceId: depletedPieceId)
                : null);

    /// <summary>一行生成表棋子经宿主行级转换；除 <paramref name="change"/> 改的列外都是合法值（资源棋子带金币和收取值）。</summary>
    private static MergePiece Row(int id, MergePieceKind kind, Action<MergePieceConfig> change)
    {
        var row = new MergePieceConfig
        {
            Id = id, Kind = kind, Level = 1, ChainId = 1, Disposal = MergeDisposal.Delete, AfterMergeDrops = [], DropBag = [],
            EmitMode = kind == MergePieceKind.Emitter ? MergeEmitMode.Manual : null,
            ResourceType = kind == MergePieceKind.Resource ? MergeRewardType.Gold : null,
            ResourceValue = kind == MergePieceKind.Resource ? 1 : 0
        };
        change(row);
        return MergeRuleRows.Piece(row);
    }

    private static MergePiece[] Pieces() => [Piece(1, mergeResultId: 2), Piece(2)];

    private static MergeInitialCell Cell(int id, int x, int y, int pieceId, CellState state = CellState.Normal,
        int unlockDay = 0, RewardEntry[]? rewards = null)
        => new(id, x, y, pieceId, state, unlockDay, rewards ?? []);

    private static MergeInitialCell[] Cells() =>
    [
        Cell(1, 0, 0, 1), Cell(2, 1, 0, 1),
        Cell(3, 0, 1, 2, CellState.RewardMask, rewards: [new RewardEntry(RewardType.Gold, 0, 5)]),
        Cell(4, 1, 1, 2, CellState.DayMask, unlockDay: 2)
    ];

    private static MergeBackpackExpansion[] Expansions() => [new(2, 10)];

    /// <summary>从一组完整的受控表出发，替换用例关心的表后装配。</summary>
    private static Func<MergeRules> Assemble(Action<MergeRuleSources> change) => () =>
    {
        var tables = new MergeRuleSources
        {
            Boards = Board(), Settings = Settings(backpackMaxSlots: 2), Pieces = Pieces(), CellStates = CellStates(),
            InitialCells = Cells(), BackpackExpansions = Expansions(), Orders = Orders(), Days = Days(), Schedules = [],
            Shop = Shop(), Tools = Tools(), Assist = Assist()
        };
        change(tables);
        return MergeRules.FromTables(tables);
    };

    /// <summary>依次装配每组表，实际结果按顺序拼接。</summary>
    private static FixedCase Case(string name, string[] expected, params Func<MergeRules>[] assemblies)
        => new(name, expected, assemblies.SelectMany(Outcome).ToArray());

    private static string[] Outcome(Func<MergeRules> assemble)
    {
        try
        {
            var rules = assemble();
            var settings = rules.Settings;
            return
            [
                $"Accepted cells={string.Join(",", rules.InitialCells)} merge 1→{rules.Pieces[1].MergeResultId} " +
                $"stamina {settings.StaminaMax}/{settings.StaminaRecoverSeconds}s backpack {settings.BackpackInitialSlots}→" +
                string.Join(",", rules.BackpackExpandPrices.Select(price => $"{price.Key}:{price.Value}")) +
                $" day {rules.Days[0].Day} orders {string.Join(",", rules.Days[0].OrderIds)} needs " +
                string.Join(",", rules.Orders[1].Requirements.Select(need => $"{need.PieceId}x{need.Count}")) + " gives " +
                string.Join(",", rules.Orders[1].Rewards.Select(reward => $"{reward.Type} {reward.Count}"))
            ];
        }
        catch (MergeRulesException error)
        {
            return error.Problems.Select(problem => problem.ToString()).ToArray();
        }
    }
}

/// <summary>受控输入的固定用例：预期来自规格，实际来自本次运行。</summary>
sealed record FixedCase(string Name, string[] Expected, string[] Actual);
