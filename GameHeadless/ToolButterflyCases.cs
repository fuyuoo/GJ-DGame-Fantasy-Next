using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 蝴蝶发夹的固定用例（spec #607「选单」「单蝶与双蝶」「拒绝」），预期按 spec 手工推导。
/// 受控棋子：普通产品 11–19、21–29、31–39，十位是链、个位是等级；发射器 40、资源 50、前置物 61→62，
/// 造型机 90、磁铁 91、蝴蝶发夹 92。订单 ID 是它在列表里的序号，从 1 起。
/// 每一步先预览再执行，两者不一致时在行尾写出不同的项（写法见 <see cref="ToolWindCases.Script"/>）。
/// </summary>
internal static class ToolButterflyCases
{
    private const int Emitter = 40, Resource = 50, Prerequisite = 61, Styler = 90, Magnet = 91, Butterfly = 92;

    public static FixedCase[] Run() => [Single(), Protected(), Double(), Rejected()];

    /// <summary>
    /// 各行依次是：
    /// 三张单都补得上，补等级最高的，同是 4 级的取先在场的 #2；指定 #1 补 #1；指定格 1 的 12 也只能补 #1。
    /// #1 最高的需求 16 已备齐，仍按 6 级排在 #2 前。#1 缺两件，单蝶放不下，换 #2。#1 差得太远，换 #2。
    /// 两张单都要 12 而棋盘上只有一件：那件留给 #1，补 #2。
    /// 材料先用低级的；同级按列、再按行，取第 1 列的格 2。指定材料时有更低级的也不换。
    /// 正式的跨级上限：5 级跨 3、6 级和 7 级跨 2、8 级跨 1，再低一级的都不用。
    /// 换一组上限（7 级起跨 3、5 级起跨 2、其余跨 1）：4 级跨 1、5 级和 6 级跨 2、8 级跨 3。
    /// </summary>
    private static FixedCase Single()
    {
        int[][] three = [[13], [24], [34]];
        const string board = "92N 12N 23N 33N 0E";
        var other = Tools(Styler, Magnet, butterfly: CaseFixture.Butterfly(Butterfly, levelGaps: [new(7, 3), new(5, 2), new(1, 1)]));
        var auto = MergeCommand.UseButterfly(0, 0);
        return Used(5, board, three, auto).Case("tool-butterfly-single",
            [
                Used(5, board, three, MergeCommand.UseButterfly(0, 0, 1)),
                Used(5, board, three, MergeCommand.UseButterfly(0, 1)),
                Used(5, "92N 16N 12N 23N 0E", [[16, 13], [24]], auto),
                Used(5, "92N 13N 23N 11N 0E", [[14, 24], [12]], auto),
                Used(5, "92N 13N 11N 0E 0E", [[16], [12]], auto),
                Used(5, "92N 12N 11N 0E 0E", [[12], [12]], auto),
                Used(5, "92N 14N 13N 12N 0E", [[15]], auto),
                Used(2, "92N 12N 12N 0E", [[13]], auto),
                Used(5, "92N 11N 13N 0E 0E", [[14]], MergeCommand.UseButterfly(0, 2)),
                Used(3, "92N 11N 12N", [[15]], auto), Used(3, "92N 13N 14N", [[16]], auto),
                Used(3, "92N 14N 15N", [[17]], auto), Used(3, "92N 16N 17N", [[18]], auto),
                Used(3, "92N 12N 13N", [[14]], auto, other), Used(3, "92N 12N 13N", [[15]], auto, other),
                Used(3, "92N 13N 14N", [[16]], auto, other), Used(3, "92N 14N 15N", [[18]], auto, other)
            ],
            "None [0E 12N 24N 33N 0E] depot[] Tool Butterfly 92 0>0; Fill 24 2>2 #2",
            "None [0E 13N 23N 33N 0E] depot[] Tool Butterfly 92 0>0; Fill 13 1>1 #1",
            "None [0E 13N 23N 33N 0E] depot[] Tool Butterfly 92 0>1; Fill 13 1>1 #1",
            "None [0E 16N 13N 23N 0E] depot[] Tool Butterfly 92 0>0; Fill 13 2>2 #1",
            "None [0E 13N 23N 12N 0E] depot[] Tool Butterfly 92 0>0; Fill 12 3>3 #2",
            "None [0E 13N 12N 0E 0E] depot[] Tool Butterfly 92 0>0; Fill 12 2>2 #2",
            "None [0E 12N 12N 0E 0E] depot[] Tool Butterfly 92 0>0; Fill 12 2>2 #2",
            "None [0E 14N 13N 15N 0E] depot[] Tool Butterfly 92 0>0; Fill 15 3>3 #1",
            "None [0E 12N 13N 0E] depot[] Tool Butterfly 92 0>0; Fill 13 2>2 #1",
            "None [0E 11N 14N 0E 0E] depot[] Tool Butterfly 92 0>2; Fill 14 2>2 #1",
            "None [0E 11N 15N] depot[] Tool Butterfly 92 0>0; Fill 15 2>2 #1",
            "None [0E 13N 16N] depot[] Tool Butterfly 92 0>0; Fill 16 2>2 #1",
            "None [0E 14N 17N] depot[] Tool Butterfly 92 0>0; Fill 17 2>2 #1",
            "None [0E 16N 18N] depot[] Tool Butterfly 92 0>0; Fill 18 2>2 #1",
            "None [0E 12N 14N] depot[] Tool Butterfly 92 0>0; Fill 14 2>2 #1",
            "None [0E 12N 15N] depot[] Tool Butterfly 92 0>0; Fill 15 2>2 #1",
            "None [0E 13N 16N] depot[] Tool Butterfly 92 0>0; Fill 16 2>2 #1",
            "None [0E 14N 18N] depot[] Tool Butterfly 92 0>0; Fill 18 2>2 #1");
    }

    /// <summary>
    /// 缺一件 13。12 分别留给 #2（格 1）、在半遮罩上、在气泡里、在背包和临时奖励仓里，另有发射器、资源和前置物：都不能用，拒绝。
    /// 格 8 再放一件 12，只用掉它，其余不变。双蝶同样只用这一件。
    /// </summary>
    private static FixedCase Protected()
    {
        const string board = "92N 12N 12H 12B 40N 50N 61N 92N 0E";
        ToolWindCases.Script Stored()
        {
            var script = new ToolWindCases.Script(Rules(3, board, [[13], [12]]));
            foreach (var command in new[] { MergeCommand.GmPutPiece(8, 12, 0), MergeCommand.StoreToBag(8), MergeCommand.GmStoreReward(12) })
            {
                if (!script.Game.Submit(command, 1, OpeningTime, allowGm: true).Accepted)
                    script.Note($"{command.Kind} rejected");
            }
            return script;
        }
        ToolWindCases.Script WithSpare(int target)
        {
            var script = Stored();
            script.Game.Submit(MergeCommand.GmPutPiece(8, 12, 0), 1, OpeningTime, allowGm: true);
            script.Use(MergeCommand.UseButterfly(0, target));
            script.Note($"bag[{string.Join(",", script.Game.State.Backpack)}]");
            return script;
        }
        var none = Stored();
        none.Rejects(MergeCommand.UseButterfly(0, 0), MergeCommand.UseButterfly(0, 7));
        string kept = $"ToolNoMaterial [{board}] depot[12] unchanged";
        return none.Case("tool-butterfly-protected", [WithSpare(0), WithSpare(7)],
            kept, kept,
            "None [0E 12N 12H 12B 40N 50N 61N 92N 13N] depot[12] Tool Butterfly 92 0>0; Fill 13 8>8 #1", "bag[12]",
            "None [0E 12N 12H 12B 40N 50N 61N 0E 13N] depot[12] Tool TwinButterfly 92 0>7; Tool2 92 7>7; Fill 13 8>8 #1", "bag[12]");
    }

    /// <summary>
    /// 各行依次是：
    /// 四张单都补得上，只补等级最高的三件；上限配成 2 时只补两件。
    /// #1 用掉两个名额，#2 缺两件放不下，跳过，补 #3。
    /// #1 的 15 先占了唯一的 12，25 没有材料，整单放弃，12 留给 #2。
    /// 一张单里先补 13、再补 15：13 用掉 12，15 用 14；反过来 13 就没有材料。
    /// 落点：八件 12 铺满格 0–7，参考格是格 0、4、7，三件正好各落在参考格上。
    /// 参考格都是格 0 时靠分散拉开：第二件在格 3、7 同为 3 格远，格 7 的列在前；第三件离两件都不近的是格 4。
    /// 分散权重为 0 时只看离格 0 的远近：格 5、格 1 同为 1 格远，第 1 列的格 5 在前。
    /// </summary>
    private static FixedCase Double()
    {
        MergeToolSettings Twin(int fills = 3, int spreadWeight = 5, params BoardPoint[] anchors) =>
            Tools(Styler, Magnet, butterfly: CaseFixture.Butterfly(Butterfly, twinFills: fills, twinAnchors: anchors, spreadWeight: spreadWeight));
        BoardPoint[] apart = [new(0, 0), new(4, 0), new(2, 1)], together = [new(0, 0), new(0, 0), new(0, 0)];
        const string four = "92N 92N 13N 24N 32N 11N", spread = "12N 12N 12N 12N 12N 12N 12N 12N 92N 92N";
        int[][] singles = [[12], [33], [14], [25]], same = [[13], [13], [13]];
        var twin = MergeCommand.UseButterfly(0, 1);
        var far = MergeCommand.UseButterfly(8, 9);
        return Used(3, four, singles, twin).Case("tool-butterfly-double",
            [
                Used(3, four, singles, twin, Twin(2, 5, new(0, 0), new(0, 0))),
                Used(5, "92N 92N 14N 21N 33N 23N 12N 11N 0E 0E", [[15, 25], [34, 24], [13]], twin),
                Used(3, "92N 92N 12N", [[15, 25], [13]], twin),
                Used(4, "92N 92N 12N 14N", [[15, 13]], twin),
                Used(5, spread, same, far, Twin(anchors: apart)), Used(5, spread, same, far, Twin(anchors: together)),
                Used(5, spread, same, far, Twin(spreadWeight: 0, anchors: together))
            ],
            "None [0E 0E 13N 25N 33N 14N] depot[] Tool TwinButterfly 92 0>1; Tool2 92 1>1; Fill 25 3>3 #4; Fill 14 5>5 #3; Fill 33 4>4 #2",
            "None [0E 0E 13N 25N 32N 14N] depot[] Tool TwinButterfly 92 0>1; Tool2 92 1>1; Fill 25 3>3 #4; Fill 14 5>5 #3",
            "None [0E 0E 14N 21N 33N 25N 15N 13N 0E 0E] depot[] Tool TwinButterfly 92 0>1; Tool2 92 1>1; " +
            "Fill 15 6>6 #1; Fill 25 5>5 #1; Fill 13 7>7 #3",
            "None [0E 0E 13N] depot[] Tool TwinButterfly 92 0>1; Tool2 92 1>1; Fill 13 2>2 #2",
            "None [0E 0E 13N 15N] depot[] Tool TwinButterfly 92 0>1; Tool2 92 1>1; Fill 13 2>2 #1; Fill 15 3>3 #1",
            "None [13N 12N 12N 12N 13N 12N 12N 13N 0E 0E] depot[] Tool TwinButterfly 92 8>9; Tool2 92 9>9; " +
            "Fill 13 0>0 #1; Fill 13 4>4 #2; Fill 13 7>7 #3",
            "None [13N 12N 12N 12N 13N 12N 12N 13N 0E 0E] depot[] Tool TwinButterfly 92 8>9; Tool2 92 9>9; " +
            "Fill 13 0>0 #1; Fill 13 7>7 #2; Fill 13 4>4 #3",
            "None [13N 13N 12N 12N 12N 13N 12N 12N 0E 0E] depot[] Tool TwinButterfly 92 8>9; Tool2 92 9>9; " +
            "Fill 13 0>0 #1; Fill 13 5>5 #2; Fill 13 1>1 #3");
    }

    /// <summary>
    /// 在场 #1 要 13（已备齐，格 3）、#2 要 14（格 1 的 12 能补），#3 在候场。没有匹配的材料：目标是空格、留给订单的棋子、别的链、
    /// 半遮罩、气泡里的发夹，指定已备齐的 #1、候场的 #3。参数不合法：没有这张订单，指定订单而目标格不是源格，
    /// 源格是产品、单独的造型机、气泡里的发夹，越界。两种组合还没有接上，原因各不相同，方向不限。
    /// 在场订单没有缺件时，不管怎么用都是这一条。#1 差得太远、#1 要的不是普通产品，都没有材料。
    /// </summary>
    private static FixedCase Rejected()
    {
        const string board = "92N 12N 0E 13N 21N 12H 92B 90N 91N 92N", ready = "92N 12N 11N 92N 91N 90N";
        const string far = "92N 13N 92N", other = "92N 61N 92N";
        var wrong = new ToolWindCases.Script(Rules(5, board, [[13], [14], [12]], activeOrderLimit: 2));
        MergeCommand[] noMaterial = [.. new[] { 2, 3, 4, 5, 6 }.Select(target => MergeCommand.UseButterfly(0, target)),
            MergeCommand.UseButterfly(0, 0, 1), MergeCommand.UseButterfly(0, 0, 3)];
        MergeCommand[] invalid = [MergeCommand.UseButterfly(0, 1, 2), MergeCommand.UseButterfly(1, 1), MergeCommand.UseButterfly(1, 0),
            MergeCommand.UseButterfly(7, 7), MergeCommand.UseButterfly(7, 1), MergeCommand.UseButterfly(6, 6)];
        MergeCommand[] outside = [MergeCommand.UseButterfly(-1, 0), MergeCommand.UseButterfly(0, 10)];
        wrong.Rejects([.. noMaterial, MergeCommand.UseButterfly(0, 0, 99), .. invalid, .. outside,
            MergeCommand.UseButterfly(0, 8), MergeCommand.UseButterfly(8, 0), MergeCommand.UseButterfly(0, 7), MergeCommand.UseButterfly(7, 0)]);
        var complete = new ToolWindCases.Script(Rules(3, ready, [[12]]));
        complete.Rejects([.. new[] { 0, 2, 3, 4, 5 }.Select(target => MergeCommand.UseButterfly(0, target)), MergeCommand.UseButterfly(0, 0, 1)]);
        ToolWindCases.Script Both(string cells, int need)
        {
            var script = new ToolWindCases.Script(Rules(3, cells, [[need]]));
            script.Rejects(MergeCommand.UseButterfly(0, 0), MergeCommand.UseButterfly(0, 2));
            return script;
        }
        IEnumerable<string> Lines(string rejection, string cells, int count) =>
            Enumerable.Repeat($"{rejection} [{cells}] depot[] unchanged", count);
        return wrong.Case("tool-butterfly-rejected", [complete, Both(far, 17), Both(other, 62)],
        [
            .. Lines("ToolNoMaterial", board, noMaterial.Length), .. Lines("OrderNotFound", board, 1),
            .. Lines("ToolNoEffect", board, invalid.Length), .. Lines("CellOutOfBounds", board, outside.Length),
            .. Lines("ToolNoMergeMaterial", board, 2), .. Lines("ToolNoWindArea", board, 2),
            .. Lines("ToolNoMissing", ready, 6), .. Lines("ToolNoMaterial", far, 2), .. Lines("ToolNoMaterial", other, 2)
        ]);
    }

    private static ToolWindCases.Script Used(int width, string cells, int[][] orders, MergeCommand command, MergeToolSettings? tools = null)
    {
        var script = new ToolWindCases.Script(Rules(width, cells, orders, tools));
        script.Use(command);
        return script;
    }

    /// <param name="orders">每张订单要的棋子，各一件。</param>
    private static MergeRules Rules(int width, string cells, int[][] orders, MergeToolSettings? tools = null, int activeOrderLimit = 5)
    {
        var initial = InitialCells(width, cells);
        MergePiece Piece(int id, PieceKind kind, int level, int chain, int next = 0) => new(id: id, kind: kind,
            resourceType: kind == PieceKind.Resource ? RewardType.Gold : null, level: level, chainId: chain, mergeResultId: next,
            resourceValue: kind == PieceKind.Resource ? 1 : 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0,
            shopDiamondPrice: 0, afterMergeDrops: [],
            emitter: kind == PieceKind.Emitter ? new MergeEmitterRule(EmitMode.Manual, [new PieceCount(11, 1)], 1, 1, 10, 1, 0) : null);
        var products = Enumerable.Range(1, 3).SelectMany(chain => Enumerable.Range(1, 9).Select(level =>
            Piece(chain * 10 + level, PieceKind.Product, level, chain, level == 9 ? 0 : chain * 10 + level + 1)));
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "tool-butterfly-case", "v1", 7)],
            Settings = Settings(activeOrderLimit: activeOrderLimit),
            Pieces = [.. products, Piece(Emitter, PieceKind.Emitter, 1, 4), Piece(Resource, PieceKind.Resource, 1, 5),
                Piece(Prerequisite, PieceKind.Prerequisite, 1, 6, Prerequisite + 1), Piece(Prerequisite + 1, PieceKind.Prerequisite, 2, 6),
                Piece(Styler, PieceKind.Tool, 1, 20), Piece(Magnet, PieceKind.Tool, 1, 22), Piece(Butterfly, PieceKind.Tool, 1, 21)],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = orders.Select((needs, index) =>
                new MergeOrder(index + 1, needs.Select(need => new PieceCount(need, 1)).ToArray(), [])).ToArray(),
            Days = [new MergeDay(1, [], Enumerable.Range(1, orders.Length).ToArray())],
            Schedules = [],
            Shop = Shop(),
            Tools = tools ?? Tools(Styler, Magnet, butterfly: CaseFixture.Butterfly(Butterfly))
        });
    }
}
