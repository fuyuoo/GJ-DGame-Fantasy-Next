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
                () => MergeRules.FromTables([new MergeBoardRow(1, 2, 2, "", "", 7)],
                    Settings(staminaMax: 0, bubbleExpirePieceId: 0),
                    [
                        Piece(1, mergeResultId: 2, disposal: PieceDisposal.Sell), Piece(2),
                        Piece(3, PieceKind.Emitter, subType: 1), Piece(4, PieceKind.Resource, subType: 2)
                    ],
                    CellStates(),
                    [
                        Cell(1, 0, 0, 0), Cell(2, 1, 0, 1), Cell(3, 0, 1, 2, CellState.RewardMask),
                        Cell(4, 1, 1, 2, CellState.DayMask)
                    ],
                    [], Orders(), Days())),
            Case("config-bad-reference",
                [
                    "BadReference TbGameConfig.BubbleExpirePieceId=9",
                    "BadReference TbMergePieceConfig[1].MergeResultId=9",
                    "BadReference TbMergePieceConfig[1].AfterMergeDrops[0]=8",
                    "BadReference TbMergePieceConfig[3].DepletedPieceId=6",
                    "BadReference TbMergePieceConfig[3].DropBag[0]=7",
                    "BadReference TbMergePieceConfig[4].SubType=5",
                    "BadReference TbMergeCellStateConfig[HalfMask].NextState=9",
                    "BadReference TbMergeInitialBoardConfig[1].Position=(5,0)",
                    "BadReference TbMergeInitialBoardConfig[2].PieceId=6",
                    "BadReference TbMergeInitialBoardConfig[4].Rewards[0].PieceId=5"
                ],
                () => MergeRules.FromTables(Board(), Settings(bubbleExpirePieceId: 9),
                    [
                        Piece(1, mergeResultId: 9, drops: [new PieceDrop(8, 1, 0)]), Piece(2),
                        Piece(3, PieceKind.Emitter, subType: 1, bag: [new PieceBagEntry(7, 1)], uses: 1, depletedPieceId: 6),
                        Piece(4, PieceKind.Resource, subType: 5, resourceValue: 1)
                    ],
                    CellStates(halfMaskNext: (CellState)9),
                    [
                        Cell(1, 5, 0, 1), Cell(2, 1, 0, 6), Cell(3, 0, 1, 2),
                        Cell(4, 1, 1, 2, CellState.RewardMask, rewards: [new RewardEntry(RewardType.Piece, 5, 1)])
                    ],
                    Expansions(), Orders(), Days())),
            // 非发射器行误填的发射器字段经行级转换后仍要校验，不能被丢弃。
            Case("config-stray-emitter-fields",
                [
                    "BadReference TbMergePieceConfig[3].DepletedPieceId=6",
                    "BadReference TbMergePieceConfig[3].DropBag[0]=7"
                ],
                () => MergeRules.FromTables(Board(), Settings(),
                    [
                        .. Pieces(),
                        MergeRuleRows.Piece(new MergePieceConfig
                        {
                            Id = 3, Kind = MergePieceKind.Product, Level = 1, ChainId = 1, Disposal = MergeDisposal.Delete,
                            AfterMergeDrops = [], DropBag = [new MergeBagEntry { PieceId = 7, Count = 1 }],
                            DepletedPieceId = 6
                        })
                    ],
                    CellStates(), Cells(), Expansions(), Orders(), Days())),
            // 格子状态表 7 种状态都要有行；气泡行的下一状态必填（释放、戳破、到期后变成它）。
            Case("config-cell-states",
                [
                    "MissingField TbMergeCellStateConfig[Empty]",
                    "MissingField TbMergeCellStateConfig[NormalMask]",
                    "MissingField TbMergeCellStateConfig[Bubble].NextState"
                ],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(),
                    [.. CellStates(bubbleNext: null).Where(rule => rule.State is not (CellState.Empty or CellState.NormalMask))],
                    Cells(), Expansions(), Orders(), Days())),
            // 数值范围：背包初始格数不超过上限且不为负，掉落权重不为负，掉落袋每项数量大于 0。
            Case("config-range",
                [
                    "MissingField TbGameConfig.BackpackInitialSlots",
                    "MissingField TbMergePieceConfig[1].AfterMergeDrops[1].Weight",
                    "MissingField TbMergePieceConfig[3].DropBag[1].Count"
                ],
                () => MergeRules.FromTables(Board(), Settings(backpackInitialSlots: 3),
                    [
                        Piece(1, mergeResultId: 2, drops: [new PieceDrop(2, 1, 0), new PieceDrop(0, -1, 0)]), Piece(2),
                        Piece(3, PieceKind.Emitter, subType: 1, bag: [new PieceBagEntry(1, 1), new PieceBagEntry(2, 0)], uses: 1)
                    ],
                    CellStates(), Cells(), Expansions(), Orders(), Days())),
            Case("config-negative-slots", ["MissingField TbGameConfig.BackpackInitialSlots"],
                () => MergeRules.FromTables(Board(), Settings(backpackInitialSlots: -1), Pieces(), CellStates(), Cells(),
                    Expansions(), Orders(), Days())),
            Case("config-row-count",
                [
                    "InvalidRowCount TbMergePieceConfig rows=0",
                    "InvalidRowCount TbMergeCellStateConfig rows=0",
                    "InvalidRowCount TbMergeBoardConfig rows=2"
                ],
                () => MergeRules.FromTables([.. Board(), .. Board()], Settings(), [], [], Cells(), Expansions(), Orders(),
                    Days())),
            Case("config-board-size", ["InvalidRowCount TbMergeInitialBoardConfig rows=3"],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells()[..3], Expansions(), Orders(),
                    Days())),
            // 订单至少一项需求，需求与奖励数量大于 0；经营日从 1 起连续，每天至少一单。
            Case("config-order-missing-field",
                [
                    "MissingField TbMergeOrderConfig[1].Requirements",
                    "MissingField TbMergeOrderConfig[2].Requirements[0].Count",
                    "MissingField TbMergeOrderConfig[2].Rewards[0].Count",
                    "MissingField TbMergeDayRewardConfig[2]",
                    "MissingField TbMergeDayRewardConfig[3].OrderIds"
                ],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells(), Expansions(),
                    [
                        new MergeOrder(1, [], []),
                        new MergeOrder(2, [new PieceBagEntry(1, 0)], [new RewardEntry(RewardType.Gold, 0, 0)])
                    ],
                    [new MergeDay(1, [], [1]), new MergeDay(3, [], [])])),
            // 订单需求、订单奖励和日奖励里的棋子要在棋子表，日奖励表引用的订单要在订单表。
            Case("config-order-bad-reference",
                [
                    "BadReference TbMergeOrderConfig[1].Requirements[0]=9",
                    "BadReference TbMergeOrderConfig[1].Rewards[0].PieceId=8",
                    "BadReference TbMergeDayRewardConfig[1].Rewards[0].PieceId=7",
                    "BadReference TbMergeDayRewardConfig[1].OrderIds[1]=99"
                ],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells(), Expansions(),
                    [new MergeOrder(1, [new PieceBagEntry(9, 1)], [new RewardEntry(RewardType.Piece, 8, 1)])],
                    [new MergeDay(1, [new RewardEntry(RewardType.Piece, 7, 1)], [1, 99])])),
            // 同一天的订单序列里订单 ID 不能重复；不同经营日可以用同一个订单。
            Case("config-order-duplicate",
                ["Duplicate TbMergeDayRewardConfig[1].OrderIds[2]=1", "Duplicate TbMergeDayRewardConfig[3].OrderIds[1]=2"],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells(), Expansions(),
                    [.. Orders(), new MergeOrder(2, [new PieceBagEntry(2, 1)], [])],
                    [new MergeDay(1, [], [1, 2, 1]), new MergeDay(2, [], [1, 2]), new MergeDay(3, [], [2, 2])])),
            Case("config-order-row-count",
                ["InvalidRowCount TbMergeOrderConfig rows=0", "InvalidRowCount TbMergeDayRewardConfig rows=0"],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells(), Expansions(), [], [])),
            Case("config-accepted",
                ["Accepted cells=1,1,2,2 merge 1→2 stamina 100/120s backpack 1→2:10 day 1 orders 1 needs 1x1 gives Gold 10"],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells(), Expansions(), Orders(), Days()))
        ];
    }

    private static MergeBoardRow[] Board() => [new(1, 2, 2, "case", "v1", 7)];

    private static MergeSettings Settings(int staminaMax = 100, int bubbleExpirePieceId = 1, int backpackInitialSlots = 1)
        => new(staminaMax: staminaMax, staminaRecoverSeconds: 120, emitterStaminaCost: 1, initialStamina: 100,
            initialGold: 100, initialDiamond: 100, bubbleExpirePieceId: bubbleExpirePieceId, bubbleReleasePrices: [0],
            skipChargePrices: [0], skipChargeMinPrice: 1, backpackInitialSlots: backpackInitialSlots,
            backpackMaxSlots: 2, commandTimeToleranceSeconds: 10);

    private static MergePiece Piece(int id, PieceKind kind = PieceKind.Product, int subType = 0, int mergeResultId = 0,
        PieceDisposal disposal = PieceDisposal.Delete, int resourceValue = 0, PieceDrop[]? drops = null,
        PieceBagEntry[]? bag = null, int uses = 0, int depletedPieceId = 0)
        => new(id: id, kind: kind, subType: subType, level: 1, chainId: 1, mergeResultId: mergeResultId,
            resourceValue: resourceValue, bubbleReleasePrice: 0, disposal: disposal, sellPrice: 0,
            afterMergeDrops: drops ?? [],
            emitter: kind == PieceKind.Emitter
                ? new MergeEmitterRule(dropBag: bag ?? [], usesPerLayer: uses, layers: uses, chargeSeconds: uses,
                    skipChargeFactor: 0, depletedPieceId: depletedPieceId)
                : null);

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
