using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 道具棋子的固定用例（spec #579）。受控棋子：产品 1→2（链顶）、造型机 90、磁铁 91。
/// 棋盘 3×2：造型机在格 0、5，格 1 空，产品 1 在格 2，磁铁在格 3，格 4 是半遮罩上的产品 1。
/// </summary>
internal static class ToolCases
{
    private const int Styler = 90, Magnet = 91;
    private const string Board = "90N 0E 1N 91N 1H 90N";

    public static FixedCase[] Run() => [NotDraggable()];

    /// <summary>
    /// 道具棋子能拖起，但不能移动、交换或合成：拖到空格、产品、同款道具、另一种道具、半遮罩格都拒绝 ToolNotMovable，存档和摘要不变；
    /// 产品拖到道具上照常交换。
    /// </summary>
    private static FixedCase NotDraggable()
    {
        var script = new Script(Rules());
        var state = script.Game.State;
        script.Note($"can drag {MergeCellAccess.CanDrag(script.Game.Rules, state, 0)} " +
            $"can merge {MergeCellAccess.CanMerge(script.Game.Rules, state, 0, 5)}");
        script.Rejects(MergeCommand.Drag(0, 1), MergeCommand.Drag(0, 2), MergeCommand.Drag(0, 5), MergeCommand.Drag(0, 3),
            MergeCommand.Drag(3, 0), MergeCommand.Drag(0, 4));
        script.Do(MergeCommand.Drag(2, 0));
        const string rejected = $"ToolNotMovable [{Board}] unchanged";
        return script.Case("tool-not-draggable",
            "can drag True can merge False",
            rejected, rejected, rejected, rejected, rejected, rejected,
            "None [1N 0E 90N 91N 1H 90N] Swap 2<>0 1/90");
    }

    /// <summary>道具指令对应的预览。</summary>
    public static MergeToolPlan Plan(MergeGame game, MergeCommand command) => command.Kind switch
    {
        MergeCommandType.UseStyler => MergeTools.PlanStyler(game.Rules, game.State, command.A, command.B, command.C),
        MergeCommandType.UseMagnet => MergeTools.PlanMagnet(game.Rules, game.State, command.A, command.B),
        MergeCommandType.UseButterfly => MergeTools.PlanButterfly(game.Rules, game.State, command.A, command.B, command.C),
        _ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "不是道具指令")
    };

    /// <summary>
    /// 执行前的预览和执行结果不同的项，空为一致：拒绝原因、效果种类、逐轮的配对，蝴蝶补上的各件，以及卷入、被扣、产出的棋子和总价值。
    /// 总价值按事件里的产物另算，<paramref name="rules"/> 只用来查等级。
    /// </summary>
    public static string PlanDifference(MergeRules rules, MergeToolPlan plan, MergeOutcome outcome)
    {
        var differences = new List<string>();
        void Check(string item, object planned, object done)
        {
            if (!planned.Equals(done))
                differences.Add($"{item} 预览 {planned} 执行 {done}");
        }
        string List(IEnumerable<int> items) => $"[{string.Join(",", items)}]";

        Check("结果", plan.Rejection, outcome.Rejection);
        if (outcome.Accepted)
        {
            var swept = outcome.Events.Where(item => item.Kind == MergeEventKind.PieceSwept).ToArray();
            // 蝶加造型机的产物按蝴蝶补件发出。
            var produced = plan.Effect == MergeToolEffect.ButterflyWind ? MergeEventKind.ButterflyFilled : MergeEventKind.ToolProduced;
            var products = outcome.Events.Where(item => item.Kind == produced).Select(item => item.Piece).ToArray();
            Check("效果", plan.Effect, outcome.Events[0].ToolEffect);
            Check("配对", string.Join(" ", plan.Rounds.SelectMany((pairs, round) =>
                    pairs.Select(pair => $"r{round + 1} {pair.Source}>{pair.Target}={pair.Result}"))),
                string.Join(" ", outcome.Events.Where(item => item.Kind == MergeEventKind.ToolMerged)
                    .Select(item => $"r{item.MergeRound} {item.Source}>{item.Target}={item.Piece}")));
            Check("补件", string.Join(" ", plan.Fills.Select(fill => $"{fill.Source}>{fill.Target}={fill.PieceId}#{fill.OrderId}")),
                string.Join(" ", outcome.Events.Where(item => item.Kind == MergeEventKind.ButterflyFilled)
                    .Select(item => $"{item.Source}>{item.Target}={item.Piece}#{item.FilledOrderId}")));
            Check("卷入",List(plan.Wind?.SweptCells ?? []), List(swept.Select(item => item.Source)));
            Check("被扣", List(plan.Wind?.SpentCells ?? []), List(swept.Where(item => item.SweptAway).Select(item => item.Source)));
            Check("产物", List(plan.Wind?.Products ?? []), List(products));
            Check("总价值", plan.Wind?.ProductValue ?? 0, products.Sum(piece => 1L << (rules.Pieces[piece].Level - 1)));
        }
        return string.Join("；", differences);
    }

    public class Script(MergeRules rules) : CaseScript(rules)
    {
        /// <summary>逐条提交预期被拒的指令，并核对存档和摘要都没变。</summary>
        public void Rejects(params MergeCommand[] commands)
        {
            byte[] saved = Game.SaveState();
            string digest = Game.ComputeStateDigest(1);
            foreach (var command in commands)
            {
                var outcome = Game.Submit(command, 1, OpeningTime + 1);
                bool same = Game.SaveState().SequenceEqual(saved) && Game.ComputeStateDigest(1) == digest;
                Note($"{outcome.Rejection} {State(Game.State, true)} {(same ? "unchanged" : "changed")}");
            }
        }

        protected override string State(IMergeQuery state, bool full) => "[" + string.Join(" ", Enumerable.Range(0, state.Cells.Count)
            .Select(cell => $"{state.Cells[cell]}{StateLetters[(int)state.States[cell]]}")) + "]";
    }

    private static MergeRules Rules()
    {
        MergePiece Piece(int id, PieceKind kind, int level, int chain, int result = 0) => new(id: id, kind: kind, resourceType: null,
            level: level, chainId: chain, mergeResultId: result, resourceValue: 0, bubbleReleasePrice: 0,
            disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [], emitter: null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, 3, 2, "tool-case", "v1", 7)],
            Settings = Settings(),
            Pieces =
            [
                Piece(1, PieceKind.Product, 1, 1, 2), Piece(2, PieceKind.Product, 2, 1),
                Piece(Styler, PieceKind.Tool, 1, 20), Piece(Magnet, PieceKind.Tool, 1, 22)
            ],
            CellStates = CellStates(),
            InitialCells = InitialCells(3, Board),
            BackpackExpansions = [],
            Orders = Orders(),
            Days = Days(),
            Schedules = [],
            Shop = Shop(),
            Tools = Tools(stylerPieceId: Styler, magnetPieceId: Magnet),
            Assist = Assist()
        });
    }
}
