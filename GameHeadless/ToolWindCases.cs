using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 星风造型机的固定用例（spec #579「造型机规则」），预期按 spec 手工推导。
/// 受控棋子：普通产品 11–16、21–26，十位是链、个位是等级（价值 1、2、4、8、16、32）；发射器 40、资源 50、造型机 90、磁铁 91。
/// 每一步先预览再执行，两者不一致时在行尾写出不同的项。
/// </summary>
internal static class ToolWindCases
{
    private const int Emitter = 40, Resource = 50, Styler = 90, Magnet = 91;

    public static FixedCase[] Run() => [Area(), Reserve(), Budget(), Cost(), Rejected(), Overflow()];

    /// <summary>
    /// 7×9 满盘 11，造型机在 (4,8)、(5,8)。单风、双风各取左上角、上边、正中、右下角，出界的部分裁掉；造型机自己的格子不卷入。
    /// 半径换成单风 2、双风横 1 纵 0 时范围跟着变。
    /// </summary>
    private static FixedCase Area()
    {
        string board = string.Join(' ', Enumerable.Range(0, 63).Select(cell => cell is 60 or 61 ? "90N" : "11N"));
        var script = new Script(Rules(7, board, [21]));
        foreach (int target in new[] { 0, 3, 31, 62 })
            script.Range(60, target);
        foreach (int target in new[] { 0, 3, 31, 62 })
            script.Range(60, target, 61);
        var other = new Script(Rules(7, board, [21], Tools(Styler, Magnet, windRadius: 2, twinWindColumns: 1, twinWindRows: 0)));
        other.Range(60, 31);
        other.Range(60, 31, 61);
        return script.Case("tool-wind-area", other,
            "Wind at 0: (0,0)-(1,1) swept 4",
            "Wind at 3: (2,0)-(4,1) swept 6",
            "Wind at 31: (2,3)-(4,5) swept 9",
            "Wind at 62: (5,7)-(6,8) swept 3",
            "TwinWind at 0: (0,0)-(3,4) swept 20",
            "TwinWind at 3: (0,0)-(6,4) swept 35",
            "TwinWind at 31: (0,0)-(6,8) swept 61",
            "TwinWind at 62: (3,4)-(6,8) swept 18",
            "Wind at 31: (1,2)-(5,6) swept 25",
            "TwinWind at 31: (2,4)-(4,4) swept 3");
    }

    /// <summary>
    /// 双风盖住整个 5×3 棋盘，订单要 11、12、13。11 留第 1 列的格 1，12 留第 4 列的格 9，13 缺（格 14 是半遮罩）。
    /// 能卷入的只有多出来的 11（格 2）和 14（格 11）：等级 6、半遮罩、气泡、普通遮罩、发射器、资源、磁铁都不动。
    /// 总价值 9，预算 14，给一件 13（4）；至少扣 3，凑得出的最小总价值是 8，扣掉 14，11 留在原格。
    /// </summary>
    private static FixedCase Reserve()
    {
        var script = new Script(Rules(5, "90N 11N 11N 16N 12H 11B 40N 50N 91N 12N 12M 14N 0E 90N 13H", [11, 12, 13]));
        script.Use(MergeCommand.UseStyler(0, 7, 13));
        return script.Case("tool-wind-reserve",
            "None [0E 11N 11N 16N 12H 11B 40N 50N 91N 12N 12M 13N 0E 0E 13H] depot[] " +
            "Tool TwinWind 90 0>7; Tool2 90 13>7; Sweep 11 from 2 back; Sweep 14 from 11; Produce 0 13>11");
    }

    /// <summary>
    /// 三件 11 总价值 3、缺 23（4）和 22（2）。
    /// 系数 3/2：整场取整一次预算是 5（逐件取整会是 6）。给 23 后剩 1，22 放不下，降成 21。
    /// 系数 1/1：预算 3。23 放不下排到后面，先给 22，剩 1；23 降到 22 仍放不下，再降成 21。
    /// 系数 5/4：预算 4。给 23 后没有剩余，22 降到 21 也放不下。
    /// 一件 14（8）、缺 25（16）：预算 12，只降成一件 24（8），剩下的 4 不再给。
    /// </summary>
    private static FixedCase Budget()
    {
        const string board = "90N 11N 0E 11N 0E 0E 11N 0E 0E";
        Script Used(string cells, int[] needs, int numerator = 3, int denominator = 2)
        {
            var script = new Script(Rules(3, cells, needs, Tools(Styler, Magnet, valueNumerator: numerator, valueDenominator: denominator)));
            script.Use(MergeCommand.UseStyler(0, 4));
            return script;
        }
        const string all = "Tool Wind 90 0>4; Sweep 11 from 1; Sweep 11 from 3; Sweep 11 from 6; ";
        return Used(board, [23, 22]).Case("tool-wind-budget",
            [Used(board, [23, 22], 1, 1), Used(board, [23, 22], 5, 4), Used("90N 14N 0E 0E 0E 0E 0E 0E 0E", [25])],
            $"None [0E 23N 0E 21N 0E 0E 0E 0E 0E] depot[] {all}Produce 0 23>1; Produce 1 21>3",
            $"None [0E 22N 0E 21N 0E 0E 0E 0E 0E] depot[] {all}Produce 0 22>1; Produce 1 21>3",
            $"None [0E 23N 0E 0E 0E 0E 0E 0E 0E] depot[] {all}Produce 0 23>1",
            "None [0E 24N 0E 0E 0E 0E 0E 0E 0E] depot[] Tool Wind 90 0>4; Sweep 14 from 1; Produce 0 24>1");
    }

    /// <summary>
    /// 缺 22、21，产出总价值 3，至少扣 2。
    /// 11、11、12、12、13：同是 2，一件 12 比两件 11 少扣一件；两件 12 取格子下标小的。产物多出一件，放行优先第一个空格（造型机的格子）。
    /// 11、13、13：凑不出 2，扣一件 13（4），不扣 11 加 13（5）。
    /// 只有三件 11：扣前两件，第三件留在原格。
    /// </summary>
    private static FixedCase Cost()
    {
        Script Used(string cells, params int[] needs)
        {
            var script = new Script(Rules(3, cells, needs));
            script.Use(MergeCommand.UseStyler(0, 4));
            return script;
        }
        return Used("90N 11N 11N 12N 12N 13N 0E 0E 0E", 22, 21).Case("tool-wind-cost",
            [Used("90N 11N 13N 13N 0E 0E 0E 0E 0E", 22, 21), Used("90N 0E 11N 11N 11N 0E 0E 0E 0E", 22, 21)],
            "None [21N 11N 11N 22N 12N 13N 0E 0E 0E] depot[] Tool Wind 90 0>4; Sweep 11 from 1 back; Sweep 11 from 2 back; " +
            "Sweep 12 from 3; Sweep 12 from 4 back; Sweep 13 from 5 back; Produce 0 22>3; Produce 1 21>0",
            "None [21N 11N 22N 13N 0E 0E 0E 0E 0E] depot[] Tool Wind 90 0>4; Sweep 11 from 1 back; Sweep 13 from 2; " +
            "Sweep 13 from 3 back; Produce 0 22>2; Produce 1 21>0",
            "None [0E 0E 22N 21N 11N 0E 0E 0E 0E] depot[] Tool Wind 90 0>4; Sweep 11 from 2; Sweep 11 from 3; " +
            "Sweep 11 from 4 back; Produce 0 22>2; Produce 1 21>3");
    }

    /// <summary>
    /// 三种没有效果：订单要的 11 已在棋盘上，没有缺件；范围内没有能卷入的；缺 13、只有一件 12，降级产出的正是 12。
    /// 指令不对：源格是产品、是空格，另一台是磁铁、是源格自己，造型机在气泡里；源格、目标格、另一台越界。都不改状态。
    /// </summary>
    private static FixedCase Rejected()
    {
        Script Refused(string cells, int need, params MergeCommand[] commands)
        {
            var script = new Script(Rules(3, cells, [need]));
            script.Rejects(commands);
            return script;
        }
        const string complete = "90N 11N 12N 0E 0E 0E 0E 0E 0E";
        const string far = "90N 0E 0E 0E 0E 0E 0E 0E 12N";
        const string same = "90N 12N 0E 0E 0E 0E 0E 0E 0E";
        const string wrong = "90N 12N 0E 91N 90B 0E 0E 0E 0E";
        string Unchanged(string reason, string cells) => $"{reason} [{cells}] depot[] unchanged";
        string useless = Unchanged("ToolNoEffect", wrong), outside = Unchanged("CellOutOfBounds", wrong);
        return Refused(complete, 11, MergeCommand.UseStyler(0, 4)).Case("tool-wind-rejected",
            [
                Refused(far, 21, MergeCommand.UseStyler(0, 0)), Refused(same, 13, MergeCommand.UseStyler(0, 4)),
                Refused(wrong, 21, MergeCommand.UseStyler(1, 4), MergeCommand.UseStyler(2, 4), MergeCommand.UseStyler(0, 4, 3),
                    MergeCommand.UseStyler(0, 4, 0), MergeCommand.UseStyler(0, 4, 4), MergeCommand.UseStyler(4, 4),
                    MergeCommand.UseStyler(9, 4), MergeCommand.UseStyler(0, -1), MergeCommand.UseStyler(0, 4, 9),
                    MergeCommand.UseStyler(0, 4, -2))
            ],
            Unchanged("ToolNoEffect", complete), Unchanged("ToolNoEffect", far), Unchanged("ToolNoEffect", same),
            useless, useless, useless, useless, useless, useless, outside, outside, outside, outside);
    }

    /// <summary>
    /// 一件 15（16）换五件 21，扣一件。满盘单风：第一件放 15 的格子，第二件放造型机腾出的格子，其余三件进临时奖励仓。
    /// 满盘双风腾出两格，进仓两件。有空格时按行优先：造型机的格 0、格 2、格 3。
    /// </summary>
    private static FixedCase Overflow()
    {
        int[] needs = [21, 21, 21, 21, 21];
        Script Used(string cells, MergeCommand command)
        {
            var script = new Script(Rules(3, cells, needs));
            script.Use(command);
            return script;
        }
        return Used("90N 15N 16N 16N 16N 16N", MergeCommand.UseStyler(0, 1)).Case("tool-wind-overflow",
            [
                Used("90N 15N 16N 90N 16N 16N", MergeCommand.UseStyler(0, 1, 3)),
                Used("90N 15N 0E 0E 16N 0E", MergeCommand.UseStyler(0, 1))
            ],
            "None [21N 21N 16N 16N 16N 16N] depot[21,21,21] Tool Wind 90 0>1; Sweep 15 from 1; Produce 0 21>1; " +
            "Produce 1 21>0; Produce 2 21>depot; Produce 3 21>depot; Produce 4 21>depot",
            "None [21N 21N 16N 21N 16N 16N] depot[21,21] Tool TwinWind 90 0>1; Tool2 90 3>1; Sweep 15 from 1; " +
            "Produce 0 21>1; Produce 1 21>0; Produce 2 21>3; Produce 3 21>depot; Produce 4 21>depot",
            "None [21N 21N 21N 21N 16N 21N] depot[] Tool Wind 90 0>1; Sweep 15 from 1; Produce 0 21>1; " +
            "Produce 1 21>0; Produce 2 21>2; Produce 3 21>3; Produce 4 21>5");
    }

    /// <summary><see cref="ToolMagnetCases"/> 共用。</summary>
    public sealed class Script(MergeRules rules) : ToolCases.Script(rules)
    {
        /// <summary>记一行预览的范围和卷入件数。</summary>
        public void Range(int source, int target, int other = MergeCommand.NoOtherStyler)
        {
            var plan = MergeTools.PlanStyler(Game.Rules, Game.State, source, target, other);
            var area = plan.Wind.Area;
            Note($"{plan.Effect} at {target}: ({area.Left},{area.Top})-({area.Right},{area.Bottom}) swept {plan.Wind.SweptCells.Count}");
        }

        /// <summary>记一行预览的全部内容，并核对存档和摘要都没变。轮与轮之间用竖线隔开。</summary>
        public void Preview(MergeCommand command)
        {
            byte[] saved = Game.SaveState();
            string digest = Game.ComputeStateDigest(1);
            var plan = ToolCases.Plan(Game, command);
            bool same = Game.SaveState().SequenceEqual(saved) && Game.ComputeStateDigest(1) == digest;
            string rounds = string.Join(" | ", plan.Rounds.Select(pairs =>
                string.Join(" ", pairs.Select(pair => $"{pair.Source}>{pair.Target}={pair.Result}"))));
            string wind = plan.Wind is not { } settled ? "none"
                : $"({settled.Area.Left},{settled.Area.Top})-({settled.Area.Right},{settled.Area.Bottom}) " +
                $"swept[{string.Join(",", settled.SweptCells)}] spent[{string.Join(",", settled.SpentCells)}] " +
                $"products[{string.Join(",", settled.Products)}] value {settled.ProductValue}";
            string fills = string.Join(" ", plan.Fills.Select(fill => $"{fill.Source}>{fill.Target}={fill.PieceId}#{fill.OrderId}"));
            Note($"{plan.Effect} {plan.Rejection} rounds[{rounds}] wind {wind} fills[{fills}] {(same ? "unchanged" : "changed")}");
        }

        /// <summary>先预览再执行，比对两者。</summary>
        public void Use(MergeCommand command)
        {
            var plan = ToolCases.Plan(Game, command);
            var outcome = Game.Submit(command, 1, OpeningTime + 1);
            Note($"{outcome.Rejection} {State(Game.State, true)} {string.Join("; ", outcome.Events.Select(RuleCases.EventText))}" +
                ToolCases.PlanDifference(Game.Rules, plan, outcome));
        }

        protected override string State(IMergeQuery state, bool full) =>
            $"{base.State(state, full)} depot[{string.Join(",", state.RewardDepot)}]";
    }

    /// <param name="needs">每件一张订单，都在场。</param>
    /// <param name="drops">每种能合成的产品合成后的掉落。</param>
    public static MergeRules Rules(int width, string cells, int[] needs, MergeToolSettings? tools = null, PieceDrop[]? drops = null)
    {
        var initial = InitialCells(width, cells);
        MergePiece Piece(int id, PieceKind kind, int level, int chain, int next = 0) => new(id: id, kind: kind,
            resourceType: kind == PieceKind.Resource ? RewardType.Gold : null, level: level, chainId: chain, mergeResultId: next,
            resourceValue: kind == PieceKind.Resource ? 1 : 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0,
            shopDiamondPrice: 0, afterMergeDrops: next == 0 ? [] : drops ?? [],
            emitter: kind == PieceKind.Emitter ? new MergeEmitterRule(EmitMode.Manual, [new PieceCount(11, 1)], 1, 1, 10, 1, 0) : null);
        var products = new[] { 1, 2 }.SelectMany(chain => Enumerable.Range(1, 6).Select(level =>
            Piece(chain * 10 + level, PieceKind.Product, level, chain, level == 6 ? 0 : chain * 10 + level + 1)));
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "tool-wind-case", "v1", 7)],
            Settings = Settings(),
            Pieces = [.. products, Piece(Emitter, PieceKind.Emitter, 1, 4), Piece(Resource, PieceKind.Resource, 1, 5),
                Piece(Styler, PieceKind.Tool, 1, 20), Piece(Magnet, PieceKind.Tool, 1, 22)],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = needs.Select((need, index) => new MergeOrder(index + 1, [new PieceCount(need, 1)], [])).ToArray(),
            Days = [new MergeDay(1, [], Enumerable.Range(1, needs.Length).ToArray())],
            Schedules = [],
            Shop = Shop(),
            Tools = tools ?? Tools(Styler, Magnet),
            Assist = Assist()
        });
    }
}
