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
            Case("config-missing-table", ["MissingTable TbGameConfig", "MissingTable TbMergeBackpackExpandConfig"],
                () => MergeRuleTables.Load(new Tables(file => file is "tbgameconfig" or "tbmergebackpackexpandconfig"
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
                    [])),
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
                    Expansions())),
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
                    CellStates(), Cells(), Expansions())),
            // 格子状态表 7 种状态都要有行；气泡行的下一状态必填（释放、戳破、到期后变成它）。
            Case("config-cell-states",
                [
                    "MissingField TbMergeCellStateConfig[Empty]",
                    "MissingField TbMergeCellStateConfig[NormalMask]",
                    "MissingField TbMergeCellStateConfig[Bubble].NextState"
                ],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(),
                    [.. CellStates(bubbleNext: null).Where(rule => rule.State is not (CellState.Empty or CellState.NormalMask))],
                    Cells(), Expansions())),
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
                    CellStates(), Cells(), Expansions())),
            Case("config-negative-slots", ["MissingField TbGameConfig.BackpackInitialSlots"],
                () => MergeRules.FromTables(Board(), Settings(backpackInitialSlots: -1), Pieces(), CellStates(), Cells(),
                    Expansions())),
            Case("config-row-count",
                [
                    "InvalidRowCount TbMergePieceConfig rows=0",
                    "InvalidRowCount TbMergeCellStateConfig rows=0",
                    "InvalidRowCount TbMergeBoardConfig rows=2"
                ],
                () => MergeRules.FromTables([.. Board(), .. Board()], Settings(), [], [], Cells(), Expansions())),
            Case("config-board-size", ["InvalidRowCount TbMergeInitialBoardConfig rows=3"],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells()[..3], Expansions())),
            Case("config-accepted", ["Accepted cells=1,1,2,2 merge 1→2 stamina 100/120s backpack 1→2:10"],
                () => MergeRules.FromTables(Board(), Settings(), Pieces(), CellStates(), Cells(), Expansions()))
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
                string.Join(",", rules.BackpackExpandPrices.Select(price => $"{price.Key}:{price.Value}"))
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
