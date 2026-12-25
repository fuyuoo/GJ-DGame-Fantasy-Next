using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// spec #553「教学保底」的固定用例：开局教学合成反向与首件固定。受控配置，预期手工推导。
/// 状态行同 <see cref="OrderCases"/>，首件固定用过后末尾加 first-used。
/// 受控棋子表：1→2→3→4 一条链；5、9 各自是链顶；20 是手动发射器（袋 [1×3, 5×1]，每层 4 次 × 1 层）。
/// 每天一单 11 要 9×1，没有日奖励；共 3 天。
/// </summary>
internal static class TeachingCases
{
    private const int Order = 11;

    public static FixedCase[] Run() => [OpeningMergeReverse(), FirstEmission()];

    /// <summary>
    /// 三组：(0,0)→(1,0) 的 1、(1,0)→(2,0) 的 2、(2,0)→(3,1) 的 3，第三组目标格是普通遮罩且不与前两组的落点相邻。
    /// 三组全部反着拖与全部正着拖逐条事件、状态和摘要都相同；第二组合出 3 时第三组目标格解成半遮罩。
    /// 第 1 天两格不是同一种棋子时反着拖仍按普通规则拒绝。第 2 天同样操作不触发：普通两格按指令方向合成，半遮罩格拖不动，
    /// 合出 3 时第三组目标格还是普通遮罩。
    /// </summary>
    private static FixedCase OpeningMergeReverse()
    {
        const string board = "1N 1N 2H 0E 0E 0E 0E 3M 9N 0E 0E 0E";
        var settings = Settings(openingMerges:
            [new OpeningMerge(0, 0, 1, 0, 1), new OpeningMerge(1, 0, 2, 0, 2), new OpeningMerge(2, 0, 3, 1, 3)]);
        (int Source, int Target)[] pairs = [(0, 1), (1, 2), (2, 7)];
        var forward = new Script(Rules(4, board, settings));
        var reverse = new Script(Rules(4, board, settings));
        foreach (var (source, target) in pairs)
        {
            forward.Do(MergeCommand.Drag(source, target));
            reverse.Do(MergeCommand.Drag(target, source));
        }
        reverse.Note($"same digest {reverse.Game.ComputeStateDigest(3) == forward.Game.ComputeStateDigest(3)}");

        var other = new Script(Rules(4, board, settings));
        other.Do(MergeCommand.Drag(2, 1));

        var later = new Script(Rules(4, board, settings));
        later.NextDay();
        later.Do(MergeCommand.Drag(1, 0));
        later.Do(MergeCommand.Drag(2, 0));
        later.Do(MergeCommand.Drag(0, 2));

        const string first = "100/100/100 depot[] bag[] day1 orders[0]";
        const string second = "100/101/100 depot[] bag[] day2 orders[0]";
        string[] merges =
        [
            $"None [0E 2N 2H 0E 0E 0E 0E 3M 9N 0E 0E 0E] {first} Merge 0>1 =2",
            $"None [0E 0E 3N 0E 0E 0E 0E 3H 9N 0E 0E 0E] {first} Merge 1>2 =3; State 2=Normal by 2; State 7=HalfMask by 2",
            $"None [0E 0E 0E 0E 0E 0E 0E 4N 9N 0E 0E 0E] {first} Merge 2>7 =4; State 7=Normal by 7"
        ];
        return forward.Case("opening-merge-reverse", [reverse, other, later],
        [
            .. merges, .. merges, "same digest True",
            $"SourceLocked [{board}] {first}",
            $"None [2N 0E 2H 0E 0E 0E 0E 3M 0E 0E 0E 0E] {second} Merge 1>0 =2",
            $"SourceLocked [2N 0E 2H 0E 0E 0E 0E 3M 0E 0E 0E 0E] {second}",
            $"None [0E 0E 3N 0E 0E 0E 0E 3M 0E 0E 0E 0E] {second} Merge 0>2 =3; State 2=Normal by 2"
        ]);
    }

    /// <summary>
    /// 规则：第 2 天、发射器 20、棋子 5；棋盘上有两个 20。第 2 天第一次点没用过的 20 出 5，袋里的 5 扣掉，同一袋剩下 3 件都是 1；
    /// 用过一次后第二个没用过的 20 与没有这条规则时抽到的相同。体力不够被拒时不算用过。
    /// 第 1 天点、第 2 天再点用过的那个都不触发（产物同没有规则时），之后点另一个没用过的才触发。
    /// 用过后存读档往返一致；第 1 天就标记用过的存档被拒绝。
    /// </summary>
    private static FixedCase FirstEmission()
    {
        const string board = "20N 20N 9N 0E 0E 0E 0E 0E";
        var rule = new FirstEmission(2, 20, 5);
        Script Start(FirstEmission? first, int stamina = 100) =>
            new(Rules(4, board, Settings(initialStamina: stamina, firstEmission: first)));

        var fresh = Start(rule);
        var random = Start(null);
        fresh.NextDay();
        random.NextDay();
        fresh.Do(MergeCommand.TapEmitter(1));
        fresh.RoundTrip();
        for (int i = 0; i < 3; i++)
            fresh.Do(MergeCommand.TapEmitter(1));
        fresh.Setup(OpeningTime + 10, MergeCommand.TapEmitter(0), 1);
        random.Setup(OpeningTime + 10, MergeCommand.TapEmitter(1), 4);
        random.Setup(OpeningTime + 10, MergeCommand.TapEmitter(0), 1);
        fresh.Note($"second fresh emitter like random {fresh.Game.State.Cells[3] == random.Game.State.Cells[3]}");

        var tired = Start(rule, stamina: 0);
        tired.NextDay();
        tired.Do(MergeCommand.TapEmitter(1));

        var early = Start(rule);
        random = Start(null);
        foreach (var script in new[] { early, random })
        {
            script.Setup(OpeningTime, MergeCommand.TapEmitter(1), 1);
            script.NextDay();
            script.Setup(OpeningTime, MergeCommand.TapEmitter(1), 1);
        }
        early.Note($"day 1 and used emitter like random {early.Game.State.Cells.SequenceEqual(random.Game.State.Cells)} " +
            $"used {early.Game.State.FirstEmissionUsed}");
        var outcome = early.Game.Submit(MergeCommand.TapEmitter(0), 100, OpeningTime);
        early.Note($"other fresh emitter {outcome.Events[^1].Piece} used {early.Game.State.FirstEmissionUsed}");
        var opening = Start(rule).Game;
        early.Note("used on day 1 " + Restored(opening.Rules,
            Changed(opening.SaveState(), opening.State, SavedField.FirstEmissionUsed, 1)));

        const string day = "101/100 depot[] bag[] day2 orders[0]";
        return fresh.Case("first-emission", [tired, early],
            $"None [20N 20N 0E 0E 0E 5N 0E 0E] 99/{day} first-used Res Stamina-1 from 1; Spawn 5 1>5",
            "roundtrip same",
            $"None [20N 20N 1N 0E 0E 5N 0E 0E] 98/{day} first-used Res Stamina-1 from 1; Spawn 1 1>2",
            $"None [20N 20N 1N 0E 1N 5N 0E 0E] 97/{day} first-used Res Stamina-1 from 1; Spawn 1 1>4",
            $"None [20N 20N 1N 0E 1N 5N 1N 0E] 96/{day} first-used Res Stamina-1 from 1; Spawn 1 1>6",
            "second fresh emitter like random True",
            $"NotEnoughStamina [20N 20N 0E 0E 0E 0E 0E 0E] 0/{day}",
            "day 1 and used emitter like random True used False",
            "other fresh emitter 5 used True",
            "used on day 1 rejected");
    }

    private sealed class Script(MergeRules rules) : OrderCases.Script(rules)
    {
        /// <summary>铺垫到下一天：交付当天的一单并领取。</summary>
        public void NextDay()
        {
            Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
            Setup(OpeningTime, MergeCommand.ClaimDayReward(), 1);
        }

        protected override string State(IMergeQuery state, bool full) =>
            base.State(state, full) + (state.FirstEmissionUsed ? " first-used" : "");
    }

    private static MergeRules Rules(int width, string cells, MergeSettings settings)
    {
        var initial = InitialCells(width, cells);
        MergePiece Product(int id, int chain, int level, int result) => new(id: id, kind: PieceKind.Product, resourceType: null,
            level: level, chainId: chain, mergeResultId: result, resourceValue: 0, bubbleReleasePrice: 0,
            disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [], emitter: null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "teaching-case", "v1", 7)],
            Settings = settings,
            Pieces =
            [
                Product(1, 1, 1, 2), Product(2, 1, 2, 3), Product(3, 1, 3, 4), Product(4, 1, 4, 0), Product(5, 2, 1, 0),
                Product(9, 3, 1, 0),
                new MergePiece(id: 20, kind: PieceKind.Emitter, resourceType: null, level: 1, chainId: 4, mergeResultId: 0,
                    resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0,
                    afterMergeDrops: [],
                    emitter: new MergeEmitterRule(mode: EmitMode.Manual, dropBag: [new PieceCount(1, 3), new PieceCount(5, 1)],
                        usesPerLayer: 4, layers: 1, chargeSeconds: 60, skipChargeFactor: 7, depletedPieceId: 0))
            ],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = [new MergeOrder(Order, [new PieceCount(9, 1)], [])],
            Days = Enumerable.Range(1, 3).Select(day => new MergeDay(day, [], [Order])).ToArray(),
            Schedules = [],
            Shop = Shop(),
            Tools = Tools(),
            Assist = Assist()
        });
    }
}
