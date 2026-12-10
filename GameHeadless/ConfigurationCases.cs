using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using Hotfix;
using Luban;
using static CaseFixture;

/// <summary>规则配置装配的固定用例：受控输入，预期缺项来自 spec 验收 5b。</summary>
internal static class ConfigurationCases
{
    public static FixedCase[] Run(Func<string, ByteBuf> loadTable)
    {
        return
        [
            Case("config-missing-table",
                [
                    "MissingTable TbGameConfig", "MissingTable TbMergeBackpackExpandConfig", "MissingTable TbMergeOrderConfig",
                    "MissingTable TbMergeDayRewardConfig"
                ],
                () => MergeRuleTables.Load(new Tables(file =>
                    file is "tbgameconfig" or "tbmergebackpackexpandconfig" or "tbmergeorderconfig" or "tbmergedayrewardconfig"
                        ? throw new FileNotFoundException(file)
                        : loadTable(file)))),
            Case("config-missing-field",
                [
                    "MissingField TbMergeBoardConfig[1].StateId",
                    "MissingField TbMergeBoardConfig[1].Version",
                    "MissingField TbGameConfig.StaminaMax",
                    "MissingField TbGameConfig.BubbleExpirePieceId",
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
                    tables.Settings = Settings(staminaMax: 0, bubbleExpirePieceId: 0);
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
                    "BadReference TbGameConfig.BubbleExpirePieceId=9",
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
                    tables.Settings = Settings(bubbleExpirePieceId: 9);
                    tables.Pieces =
                    [
                        Piece(1, mergeResultId: 9, drops: [new PieceDrop(8, 1, 0)]), Piece(2),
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
            // 格子状态表 7 种状态都要有行；气泡行的下一状态必填（释放、戳破、到期后变成它）。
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
                    tables.Settings = Settings(backpackInitialSlots: 3);
                    tables.Pieces =
                    [
                        Piece(1, mergeResultId: 2, drops: [new PieceDrop(2, 1, 0), new PieceDrop(0, -1, 0)]), Piece(2),
                        Piece(3, PieceKind.Emitter, emitMode: EmitMode.Manual, bag: [new PieceCount(1, 1), new PieceCount(2, 0)],
                            uses: 1)
                    ];
                })),
            Case("config-negative-slots", ["MissingField TbGameConfig.BackpackInitialSlots"],
                Assemble(tables => tables.Settings = Settings(backpackInitialSlots: -1))),
            // 自动发射器每件的体力消耗不为负。
            Case("config-auto-emitter-stamina", ["MissingField TbGameConfig.AutoEmitterStaminaCost"],
                Assemble(tables => tables.Settings = Settings(autoEmitterStaminaCost: -1))),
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
                        new MergeOrder(2, [new PieceCount(1, 0)], [new RewardEntry(RewardType.Gold, 0, 0)])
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
            // 同一天的订单序列里订单 ID 不能重复；不同经营日可以用同一个订单。
            Case("config-order-duplicate",
                ["Duplicate TbMergeDayRewardConfig[1].OrderIds[2]=1", "Duplicate TbMergeDayRewardConfig[3].OrderIds[1]=2"],
                Assemble(tables =>
                {
                    tables.Orders = [.. Orders(), new MergeOrder(2, [new PieceCount(2, 1)], [])];
                    tables.Days = [new MergeDay(1, [], [1, 2, 1]), new MergeDay(2, [], [1, 2]), new MergeDay(3, [], [2, 2])];
                })),
            Case("config-order-row-count",
                ["InvalidRowCount TbMergeOrderConfig rows=0", "InvalidRowCount TbMergeDayRewardConfig rows=0"],
                Assemble(tables =>
                {
                    tables.Orders = [];
                    tables.Days = [];
                })),
            Case("config-accepted",
                ["Accepted cells=1,1,2,2 merge 1→2 stamina 100/120s backpack 1→2:10 day 1 orders 1 needs 1x1 gives Gold 10"],
                Assemble(_ => { }))
        ];
    }

    private static MergeBoardRow[] Board() => [new(1, 2, 2, "case", "v1", 7)];

    private static MergeSettings Settings(int staminaMax = 100, int bubbleExpirePieceId = 1, int backpackInitialSlots = 1,
        int autoEmitterStaminaCost = 0)
        => new(staminaMax: staminaMax, staminaRecoverSeconds: 120, emitterStaminaCost: 1,
            autoEmitterStaminaCost: autoEmitterStaminaCost, initialStamina: 100,
            initialGold: 100, initialDiamond: 100, bubbleExpirePieceId: bubbleExpirePieceId, bubbleReleasePrices: [0],
            skipChargePrices: [0], skipChargeMinPrice: 1, backpackInitialSlots: backpackInitialSlots,
            backpackMaxSlots: 2, commandTimeToleranceSeconds: 10);

    private static MergePiece Piece(int id, PieceKind kind = PieceKind.Product, EmitMode? emitMode = null,
        RewardType? resourceType = null, int mergeResultId = 0, PieceDisposal disposal = PieceDisposal.Delete,
        int resourceValue = 0, PieceDrop[]? drops = null, PieceCount[]? bag = null, int uses = 0, int depletedPieceId = 0)
        => new(id: id, kind: kind, resourceType: resourceType, level: 1, chainId: 1, mergeResultId: mergeResultId,
            resourceValue: resourceValue, bubbleReleasePrice: 0, disposal: disposal, sellPrice: 0,
            afterMergeDrops: drops ?? [],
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
            Boards = Board(), Settings = Settings(), Pieces = Pieces(), CellStates = CellStates(), InitialCells = Cells(),
            BackpackExpansions = Expansions(), Orders = Orders(), Days = Days()
        };
        change(tables);
        return MergeRules.FromTables(tables);
    };

    private static FixedCase Case(string name, string[] expected, Func<MergeRules> assemble)
    {
        string[] actual;
        try
        {
            var rules = assemble();
            var settings = rules.Settings;
            actual =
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
            actual = error.Problems.Select(problem => problem.ToString()).ToArray();
        }

        return new FixedCase(name, expected, actual);
    }
}

/// <summary>受控输入的固定用例：预期来自规格，实际来自本次运行。</summary>
sealed record FixedCase(string Name, string[] Expected, string[] Actual);
