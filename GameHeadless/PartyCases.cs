using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 升级派对的固定用例（spec #595「规则」）。受控配置，预期手工推导。
/// 受控棋子表：1xx、4xx 是普通产品链，2xx 是发射器链，3xx 是资源棋子链，各 1–10 级，个位和十位是等级（101 是 1 级，110 是 10 级）；
/// 501→502 是只有两级的产品链；601→602→603 是前置物；701、901 是道具棋子；806→807 是 6、7 级产品，合出 807 必掉一个不带气泡的 101。
/// 每天一单：订单 1 要 1 个 401，订单 2 要 2 个 101，订单 3 要 1 个 107。
/// 状态行为「棋盘 day经营日 party[已触发的等级]」；不关心棋盘的用例省掉棋盘。
/// </summary>
internal static class PartyCases
{
    private const int Magnet = 701, Styler = 901;

    public static FixedCase[] Run() => [Trigger(), Quiet(), ToolsQuiet(), Upgrade(), AfterDrop(), BadSave()];

    /// <summary>
    /// 触发等级 7 和 4 各跑一遍：合出低一级的不触发；先合出高一级触发，再合出触发等级仍触发（没有可升级的也算）；
    /// 发射器合出同一等级不再触发；存读档、换天后资源棋子合出同一等级仍不触发；发射器合出更高两级、资源棋子合出更高三级都触发。
    /// 第一次触发把没保留的 101 升到 103，订单 1 要的 401 不动。
    /// </summary>
    private static FixedCase Trigger()
    {
        Script Play(int trigger)
        {
            int product = 100 + trigger, emitter = 200 + trigger, resource = 300 + trigger;
            var script = new Script(Rules(8,
                $"{product}N {product}N {product - 1}N {product - 1}N {emitter - 1}N {emitter - 1}N {emitter + 1}N {emitter + 1}N " +
                $"401N 101N {resource + 2}N {resource + 2}N {resource - 1}N {resource - 1}N {product - 2}N {product - 2}N",
                Settings(partyUnlockDay: 1, partyTriggerLevel: trigger), order: 1), board: false);
            script.Do(MergeCommand.Drag(14, 15));
            script.Do(MergeCommand.Drag(0, 1));
            script.Do(MergeCommand.Drag(2, 3));
            script.Do(MergeCommand.Drag(4, 5));
            script.RoundTrip();
            script.Setup(1005, MergeCommand.DeliverOrder(1), 1);
            script.Setup(1006, MergeCommand.ClaimDayReward(), 1);
            script.Do(MergeCommand.Drag(12, 13));
            script.Do(MergeCommand.Drag(6, 7));
            script.Do(MergeCommand.Drag(10, 11));
            return script;
        }
        string[] Expected(int trigger) =>
        [
            $"None day1 party[] Merge 14>15 ={100 + trigger - 1}",
            $"None day1 party[{trigger + 1}] Merge 0>1 ={100 + trigger + 1}; Party {100 + trigger + 1} at 1 x1; Upgrade 9 101>103 by 1",
            $"None day1 party[{trigger + 1},{trigger}] Merge 2>3 ={100 + trigger}; Party {100 + trigger} at 3 x0",
            $"None day1 party[{trigger + 1},{trigger}] Merge 4>5 ={200 + trigger}",
            "roundtrip same",
            $"None day2 party[{trigger + 1},{trigger}] Merge 12>13 ={300 + trigger}",
            $"None day2 party[{trigger + 1},{trigger},{trigger + 2}] Merge 6>7 ={200 + trigger + 2}; Party {200 + trigger + 2} at 7 x0",
            $"None day2 party[{trigger + 1},{trigger},{trigger + 2},{trigger + 3}] Merge 10>11 ={300 + trigger + 3}; Party {300 + trigger + 3} at 11 x0"
        ];
        return Play(7).Case("party-trigger", Play(4), [.. Expected(7), .. Expected(4)]);
    }

    /// <summary>
    /// 第 2 天开放：第 1 天合出 7 级不触发也不记录。第 2 天移动、交换、入包出包、从临时奖励仓领取、GM 摆放、购买 7 级棋子都不触发；
    /// 之后亲手合出 7 级才触发，之前那次没有用掉机会。
    /// </summary>
    private static FixedCase Quiet()
    {
        var script = new Script(Rules(6, "106N 106N 401N 0E 0E 106N 0E 0E 0E 0E 0E 106N",
            Settings(partyUnlockDay: 2), order: 1), board: false);
        script.Do(MergeCommand.Drag(0, 1));
        script.Setup(1002, MergeCommand.DeliverOrder(1), 1);
        script.Setup(1003, MergeCommand.ClaimDayReward(), 1);
        script.Do(MergeCommand.Drag(1, 0));
        script.Do(MergeCommand.Drag(0, 5));
        script.Do(MergeCommand.Drag(5, 0));
        script.Do(MergeCommand.StoreToBag(0));
        script.Do(MergeCommand.TakeFromBag(0));
        script.Do(MergeCommand.GmStoreReward(107), gm: true);
        script.Do(MergeCommand.ClaimReward(107));
        script.Do(MergeCommand.GmPutPiece(2, 207, 0), gm: true);
        // 货架只卖兜底池里的 6 种 7 级以上棋子。
        script.Setup(1012, MergeCommand.SettleShop(), 1);
        script.Setup(1013, MergeCommand.BuyShelfPiece(1, 0), 1);
        script.Setup(1014, MergeCommand.ClaimReward(script.Game.State.ShelfPieces[0]), 1);
        script.Show();
        script.Do(MergeCommand.Drag(5, 11));
        return script.Case("party-quiet",
            "None day1 party[] Merge 0>1 =107",
            "None day2 party[] Move 1>0 107",
            "None day2 party[] Swap 0<>5 107/106",
            "None day2 party[] Swap 5<>0 107/106",
            "None day2 party[] Store 107 0>bag0",
            "None day2 party[] Take 107 bag0>0",
            "None day2 party[] Depot 107 x1 from -1",
            "None day2 party[] Claim 107>1",
            "None day2 party[] Spawn 207 -1>2",
            "state day2 party[]",
            "None day2 party[7] Merge 5>11 =107; Party 107 at 11 x0");
    }

    /// <summary>
    /// 订单 2 要 2 个 101：按列先后保留格 7（第 0 列）和格 3（第 3 列）。格 1 合出 107 后，格 4、5 的 101 和格 6 的 102 升到 103，
    /// 格 8 的 501 升到链顶 502，格 19 的 402 升到 403。不升的：链顶 502、已有 3 级和更高的、前置物 601、发射器 201、资源 301、道具 701、
    /// 气泡、半遮罩、普通遮罩。格 5 下面的普通遮罩（格 12）不解开。目标等级 2 时 102、402 不升，101 升到 102。
    /// 第三局没有可升级的棋子，照样记为已触发。
    /// </summary>
    private static FixedCase Upgrade()
    {
        const string rest = "103N 101B 101H 301N 104N";
        const string board = "106N 106N 0E 101N 101N 101N 102N 101N 501N 502N 601N 201N 101M 701N " + rest + " 402N 0E";
        Script Play(string cells, int target)
        {
            var script = new Script(Rules(7, cells, Settings(partyUnlockDay: 1, partyTargetLevel: target), order: 2), board: true);
            script.Do(MergeCommand.Drag(0, 1));
            return script;
        }
        return Play(board, 3).Case("party-upgrade", [Play(board, 2), Play("106N 106N 101N 101N 103N 601N 0E", 3)],
            $"None [0E 107N 0E 101N 103N 103N 103N 101N 502N 502N 601N 201N 101M 701N {rest} 403N 0E] day1 party[7] " +
            "Merge 0>1 =107; Party 107 at 1 x5; Upgrade 4 101>103 by 1; Upgrade 5 101>103 by 1; Upgrade 6 102>103 by 1; " +
            "Upgrade 8 501>502 by 1; Upgrade 19 402>403 by 1",
            $"None [0E 107N 0E 101N 102N 102N 102N 101N 502N 502N 601N 201N 101M 701N {rest} 402N 0E] day1 party[7] " +
            "Merge 0>1 =107; Party 107 at 1 x3; Upgrade 4 101>102 by 1; Upgrade 5 101>102 by 1; Upgrade 8 501>502 by 1",
            "None [0E 107N 101N 101N 103N 601N 0E] day1 party[7] Merge 0>1 =107; Party 107 at 1 x0");
    }

    /// <summary>
    /// 合出 807 时先解开格 2 的普通遮罩（成为半遮罩，里面的 102 不升），再把 101 掉到腾空的源格 0，最后派对把这个 101 升到 103。
    /// 当天订单要 401，不保留 101。
    /// </summary>
    private static FixedCase AfterDrop()
    {
        var script = new Script(Rules(3, "806N 806N 102M", Settings(partyUnlockDay: 1), order: 1), board: true);
        script.Do(MergeCommand.Drag(0, 1));
        return script.Case("party-after-drop",
            "None [103N 807N 102H] day1 party[7] Merge 0>1 =807; State 2=HalfMask by 1; Spawn 101 1>0; " +
            "Party 807 at 1 x1; Upgrade 0 101>103 by 1");
    }

    /// <summary>
    /// 道具合出或换来 7 级不触发派对，也不记为已触发（spec #579「自动合成不触发升级派对」）；之后拖动第一次合出 7 级照常触发，把 101 升到 103。
    /// 磁铁：格 2 的 106 合进格 1，成为 107；另一对 406 不同款，留给拖动，订单 1 要的 401 不动。
    /// 造型机：订单 3 缺 107（值 64），卷入三件 405（48），预算 72，至少扣 43，三件全扣；406 超过吸入等级上限，101 在范围外。
    /// </summary>
    private static FixedCase ToolsQuiet()
    {
        Script Play(int width, string cells, int order, MergeCommand tool, MergeCommand drag)
        {
            var script = new Script(Rules(width, cells, Settings(partyUnlockDay: 1), order, Tools(Styler, Magnet)), board: true);
            script.Do(tool);
            script.Do(drag);
            return script;
        }
        return Play(7, $"{Magnet}N 106N 106N 406N 406N 101N 401N", 1, MergeCommand.UseMagnet(0, 1), MergeCommand.Drag(3, 4))
            .Case("party-tools-quiet",
                Play(3, $"{Styler}N 405N 405N 405N 0E 406N 406N 0E 0E 101N 0E 0E", 3, MergeCommand.UseStyler(0, 4), MergeCommand.Drag(5, 6)),
                [
                    $"None [0E 107N 0E 406N 406N 101N 401N] day1 party[] Tool Magnet {Magnet} 0>1; ToolMerge r1 2>1 =107",
                    "None [0E 107N 0E 0E 407N 103N 401N] day1 party[7] Merge 3>4 =407; Party 407 at 4 x1; Upgrade 5 101>103 by 4",
                    $"None [0E 107N 0E 0E 0E 406N 406N 0E 0E 101N 0E 0E] day1 party[] Tool Wind {Styler} 0>4; " +
                    "Sweep 405 from 1; Sweep 405 from 2; Sweep 405 from 3; Produce 0 107>1",
                    "None [0E 107N 0E 0E 0E 0E 407N 0E 0E 103N 0E 0E] day1 party[7] Merge 5>6 =407; Party 407 at 6 x1; Upgrade 9 101>103 by 6"
                ]);
    }

    /// <summary>已触发 8、7 级的存档：换成别的合法等级能读回；重复、小于触发等级、超过棋子表最高等级（10）都拒绝。</summary>
    private static FixedCase BadSave()
    {
        var script = new Script(Rules(4, "107N 107N 106N 106N", Settings(partyUnlockDay: 1), order: 1), board: false);
        script.Do(MergeCommand.Drag(0, 1));
        script.Do(MergeCommand.Drag(2, 3));
        var saved = script.Game.SaveState();
        string Restore(int level) =>
            Restored(script.Game.Rules, Changed(saved, script.Game.State, SavedField.PartyLevel, level, index: 1));
        script.Note($"10 {Restore(10)}, repeated 8 {Restore(8)}, below trigger {Restore(6)}, above top {Restore(11)}");
        return script.Case("party-bad-save-rejected",
            "None day1 party[8] Merge 0>1 =108; Party 108 at 1 x0",
            "None day1 party[8,7] Merge 2>3 =107; Party 107 at 3 x0",
            "10 restored, repeated 8 rejected, below trigger rejected, above top rejected");
    }

    private sealed class Script(MergeRules rules, bool board) : OrderCases.Script(rules)
    {
        protected override string State(IMergeQuery state, bool full)
        {
            var cells = Enumerable.Range(0, state.Cells.Count).Select(cell => $"{state.Cells[cell]}{StateLetters[(int)state.States[cell]]}");
            return (board ? $"[{string.Join(" ", cells)}] " : "") + $"day{state.Day} party[{string.Join(",", state.PartyLevels)}]";
        }
    }

    /// <param name="order">每天的那一单：1 要 1 个 401，2 要 2 个 101，3 要 1 个 107。</param>
    private static MergeRules Rules(int width, string cells, MergeSettings settings, int order, MergeToolSettings? tools = null)
    {
        const int levels = 10;
        var initial = InitialCells(width, cells);
        MergePiece Piece(int id, PieceKind kind, int level, int result, params PieceDrop[] drops) => new(id: id, kind: kind,
            resourceType: kind == PieceKind.Resource ? RewardType.Gold : null, level: level, chainId: id / 100, mergeResultId: result,
            resourceValue: kind == PieceKind.Resource ? 1 : 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0,
            shopDiamondPrice: kind == PieceKind.Product && level >= 7 ? 1 : 0, afterMergeDrops: drops,
            emitter: kind == PieceKind.Emitter
                ? new MergeEmitterRule(mode: EmitMode.Manual, dropBag: [new PieceCount(101, 1)], usesPerLayer: 1, layers: 1,
                    chargeSeconds: 1, skipChargeFactor: 0, depletedPieceId: 0)
                : null);
        IEnumerable<MergePiece> Chain(int first, PieceKind kind, int count) => Enumerable.Range(1, count)
            .Select(level => Piece(first + level, kind, level, level == count ? 0 : first + level + 1));
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "party-case", "v1", 7)],
            Settings = settings,
            Pieces =
            [
                .. Chain(100, PieceKind.Product, levels), .. Chain(200, PieceKind.Emitter, levels),
                .. Chain(300, PieceKind.Resource, levels), .. Chain(400, PieceKind.Product, levels),
                .. Chain(500, PieceKind.Product, 2), .. Chain(600, PieceKind.Prerequisite, 3), .. Chain(700, PieceKind.Tool, 1),
                .. Chain(900, PieceKind.Tool, 1),
                Piece(806, PieceKind.Product, 6, 807), Piece(807, PieceKind.Product, 7, 0, new PieceDrop(101, 1, false))
            ],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = [new(1, [new(401, 1)], []), new(2, [new(101, 2)], []), new(3, [new(107, 1)], [])],
            Days = [new(1, [], [order]), new(2, [], [order])],
            Schedules = [],
            Shop = Shop(shelfUnlockDay: 2, shelfFallbackPool: [107, 108, 109, 407, 408, 409]),
            Tools = tools ?? Tools(),
            Assist = Assist()
        });
    }
}
