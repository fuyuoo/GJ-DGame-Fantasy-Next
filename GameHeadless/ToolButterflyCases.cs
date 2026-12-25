using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 蝴蝶发夹的固定用例（spec #607「选单」「单蝶与双蝶」「蝶加造型机」「蝶加磁铁」「拒绝」），预期按 spec 手工推导。
/// 受控棋子：普通产品 11–19、21–29、31–39，十位是链、个位是等级；发射器 40、资源 50、前置物 61→62，
/// 造型机 90、磁铁 91、蝴蝶发夹 92。订单 ID 是它在列表里的序号，从 1 起。
/// 每一步先预览再执行，两者不一致时在行尾写出不同的项（写法见 <see cref="ToolWindCases.Script"/>）。
/// </summary>
internal static class ToolButterflyCases
{
    private const int Emitter = 40, Resource = 50, Prerequisite = 61, Styler = 90, Magnet = 91, Butterfly = 92;

    public static FixedCase[] Run() => [Single(), Protected(), Double(), Wind(), MagnetCombo(), NoParty(), Rejected()];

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
    /// 价值是 2 的（等级 − 1）次方，预算是卷入总价值的 1.5 倍向上取整，扣件要凑到不小于产物总价值的 2/3。各行依次是：
    /// 3×3 棋盘只有正中能放下完整范围：离目标格更近的角上也卷得到那件 13，但被裁掉了，不算。
    /// 6×3：左边总价值 11、预算 17，只放得下最高的 #2（25）；右边预算 15，放不下 #2 但能补 #1、#3 两件。先比名次，选左边。
    /// 名次相同：左边一件 13 能补两件，右边两件 11 只能补一件，右边离目标格更近，仍选左边；第二件放第一个空格（左上角之后的格 1）。
    /// 同一局把补件的权重配成 0：卷入件数多的右边评分高，扣掉一件 11，另一件留在原格。
    /// 三个中心都只卷得到格 2 的 13，评分相同：选离目标格近的，两种叠放方向各选一边，结果的棋盘相同。
    /// 左右各一件 13，中心格离目标格一样远：取下标小的左边。
    /// 范围里留给 #1 的 13、6 级的 16、半遮罩上的 13 都不卷入；缺的 23（4）扣掉 14，21 留在原格。
    /// 预算 6 放不下 #1 的两件：不拆单给 33，也不给低一级的 24，只补 #2 的 32。
    /// 满盘：15 的预算 24，一块补上四张单。先放 15 的格子，再放两件道具腾出的格子，最后一件进临时奖励仓。
    /// </summary>
    private static FixedCase Wind()
    {
        const string empties = "0E 0E 0E 0E 0E 0E";
        const string unequal = $"13N 0E 92N 0E 0E 11N 0E 0E 0E 90N 0E 11N {empties}";
        const string middle = "0E 0E 0E 0E 0E 0E 0E 0E 0E 0E";
        var noFillWeight = Tools(Styler, Magnet, butterfly: CaseFixture.Butterfly(Butterfly, windFillWeight: 0));
        return Used(3, "92N 0E 0E 0E 13N 0E 0E 0E 90N", [[23]], MergeCommand.UseButterfly(0, 8)).Case("tool-butterfly-wind",
            [
                Used(6, "14N 0E 92N 0E 0E 14N 22N 0E 0E 90N 0E 22N 21N 0E 0E 0E 0E 0E", [[12], [25], [32]], MergeCommand.UseButterfly(2, 9)),
                Used(6, unequal, [[22], [32]], MergeCommand.UseButterfly(2, 9)),
                Used(6, unequal, [[22], [32]], MergeCommand.UseButterfly(2, 9), noFillWeight),
                Used(5, $"92N 0E 13N 0E 90N {middle}", [[23]], MergeCommand.UseButterfly(0, 4)),
                Used(5, $"92N 0E 13N 0E 90N {middle}", [[23]], MergeCommand.UseButterfly(4, 0)),
                Used(5, "13N 0E 92N 0E 13N 0E 0E 90N 0E 0E 0E 0E 0E 0E 0E", [[23]], MergeCommand.UseButterfly(2, 7)),
                Used(3, "92N 13N 14N 16N 13H 21N 90N 0E 0E", [[13, 23]], MergeCommand.UseButterfly(0, 6)),
                Used(3, "92N 90N 0E 0E 13N 0E 0E 0E 0E", [[25, 33], [32]], MergeCommand.UseButterfly(0, 1)),
                Used(3, "92N 16N 16N 16N 15N 16N 16N 16N 90N", [[22], [32], [21], [31]], MergeCommand.UseButterfly(0, 8))
            ],
            "None [0E 0E 0E 0E 23N 0E 0E 0E 0E] depot[] Tool ButterflyWind 92 0>8; Tool2 90 8>8; Sweep 13 from 4; Fill 23 4>4 #1",
            "None [25N 0E 0E 0E 0E 14N 0E 0E 0E 0E 0E 22N 0E 0E 0E 0E 0E 0E] depot[] Tool ButterflyWind 92 2>9; Tool2 90 9>9; " +
            "Sweep 14 from 0; Sweep 22 from 6; Sweep 21 from 12; Fill 25 7>0 #2",
            $"None [22N 32N 0E 0E 0E 11N 0E 0E 0E 0E 0E 11N {empties}] depot[] Tool ButterflyWind 92 2>9; Tool2 90 9>9; " +
            "Sweep 13 from 0; Fill 22 7>0 #1; Fill 32 7>1 #2",
            $"None [13N 0E 0E 0E 0E 22N 0E 0E 0E 0E 0E 11N {empties}] depot[] Tool ButterflyWind 92 2>9; Tool2 90 9>9; " +
            "Sweep 11 from 5; Sweep 11 from 11 back; Fill 22 10>5 #1",
            $"None [0E 0E 23N 0E 0E {middle}] depot[] Tool ButterflyWind 92 0>4; Tool2 90 4>4; Sweep 13 from 2; Fill 23 8>2 #1",
            $"None [0E 0E 23N 0E 0E {middle}] depot[] Tool ButterflyWind 90 4>0; Tool2 92 0>0; Sweep 13 from 2; Fill 23 6>2 #1",
            "None [23N 0E 0E 0E 13N 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E] depot[] Tool ButterflyWind 92 2>7; Tool2 90 7>7; " +
            "Sweep 13 from 0; Fill 23 6>0 #1",
            "None [0E 13N 23N 16N 13H 21N 0E 0E 0E] depot[] Tool ButterflyWind 92 0>6; Tool2 90 6>6; " +
            "Sweep 14 from 2; Sweep 21 from 5 back; Fill 23 4>2 #1",
            "None [0E 0E 0E 0E 32N 0E 0E 0E 0E] depot[] Tool ButterflyWind 92 0>1; Tool2 90 1>1; Sweep 13 from 4; Fill 32 4>4 #2",
            "None [32N 16N 16N 16N 22N 16N 16N 16N 21N] depot[31] Tool ButterflyWind 92 0>8; Tool2 90 8>8; Sweep 15 from 4; " +
            "Fill 22 4>4 #1; Fill 32 4>0 #2; Fill 21 4>8 #3; Fill 31 4>depot #4");
    }

    /// <summary>
    /// 各行依次是：
    /// 恰好 4 件 11。落点格 2：格 1 最近，格 8、格 4 同是 2 格远，第 3 列的格 8 在前，格 5 最远；合进格 1。
    /// 反过来叠，落点是格 0：先是第 0 列的格 5、再是格 1，然后格 8、格 4；合进格 5。
    /// 六件 11：格 5、2 离落点 1 格，格 4、6、3 同是 2 格远，按列取前两件；格 3、7 不动。
    /// #1 缺两件，#2 要的 24 只剩两件能用，都跳过；#3 要的 24 已备齐，恰好缺一件 14，补它。格 5 的 11 留给 #4，用另外 4 件。
    /// </summary>
    private static FixedCase MagnetCombo()
    {
        const string four = "92N 11N 91N 0E 11N 11N 0E 0E 11N 0E";
        return Used(5, four, [[14]], MergeCommand.UseButterfly(0, 2)).Case("tool-butterfly-magnet",
            [
                Used(5, four, [[14]], MergeCommand.UseButterfly(2, 0)),
                Used(4, "92N 91N 11N 11N 11N 11N 11N 11N", [[14]], MergeCommand.UseButterfly(0, 1)),
                Used(5, "92N 91N 11N 11N 11N 11N 11N 24N 24N 24N", [[29, 28], [27], [14, 24], [11]], MergeCommand.UseButterfly(0, 1))
            ],
            "None [0E 14N 0E 0E 0E 0E 0E 0E 0E 0E] depot[] Tool ButterflyMagnet 92 0>2; Tool2 91 2>2; " +
            "ToolMerge r1 5>1 =12; ToolMerge r1 4>8 =12; ToolMerge r2 8>1 =13; Fill 14 1>1 #1",
            "None [0E 0E 0E 0E 0E 14N 0E 0E 0E 0E] depot[] Tool ButterflyMagnet 91 2>0; Tool2 92 0>0; " +
            "ToolMerge r1 4>5 =12; ToolMerge r1 8>1 =12; ToolMerge r2 1>5 =13; Fill 14 5>5 #1",
            "None [0E 0E 0E 11N 0E 14N 0E 11N] depot[] Tool ButterflyMagnet 92 0>1; Tool2 91 1>1; " +
            "ToolMerge r1 6>5 =12; ToolMerge r1 4>2 =12; ToolMerge r2 2>5 =13; Fill 14 5>5 #1",
            "None [0E 0E 0E 0E 0E 11N 14N 24N 24N 24N] depot[] Tool ButterflyMagnet 92 0>1; Tool2 91 1>1; " +
            "ToolMerge r1 4>6 =12; ToolMerge r1 3>2 =12; ToolMerge r2 2>6 =13; Fill 14 6>6 #3");
    }

    /// <summary>
    /// 在场 #1 要 13（已备齐，格 3）、#2 要 14（格 1 的 12 能补），#3 在候场。没有匹配的材料：目标是空格、留给订单的棋子、别的链、
    /// 半遮罩、气泡里的发夹，指定已备齐的 #1、候场的 #3。参数不合法：没有这张订单，指定订单而目标格不是源格，
    /// 源格是产品、单独的造型机、气泡里的发夹，越界。两种组合分别没有 4 件同款、放不下完整的 3×3，原因各不相同，方向不限。
    /// 在场订单没有缺件时，不管怎么用都是这一条。#1 差得太远、#1 要的不是普通产品，都没有材料。
    /// 蝶加磁铁：低三级的同款只有三件；有 4 件但那张单缺两件；缺的 13 没有低三级的。蝶加造型机：范围完整但预算不够补 25。
    /// 这几局里同一只发夹单用（最后一条指令）的原因都是没有匹配材料，与组合不同。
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
        // 组合的两个方向，再单用同一只发夹。
        ToolWindCases.Script Combined(string cells, params int[] needs)
        {
            var script = new ToolWindCases.Script(Rules(3, cells, [needs]));
            script.Rejects(MergeCommand.UseButterfly(0, 1), MergeCommand.UseButterfly(1, 0), MergeCommand.UseButterfly(0, 0));
            return script;
        }
        const string three = "92N 91N 25N 25N 25N 0E", two = "92N 91N 25N 25N 25N 25N", low = "92N 91N 21N 21N 21N 21N";
        const string poor = "92N 90N 12N 0E 0E 0E 0E 0E 0E";
        return wrong.Case("tool-butterfly-rejected", [complete, Both(far, 17), Both(other, 62), Combined(three, 28), Combined(two, 28, 38),
            Combined(low, 13), Combined(poor, 25)],
        [
            .. Lines("ToolNoMaterial", board, noMaterial.Length), .. Lines("OrderNotFound", board, 1),
            .. Lines("ToolNoEffect", board, invalid.Length), .. Lines("CellOutOfBounds", board, outside.Length),
            .. Lines("ToolNoMergeMaterial", board, 2), .. Lines("ToolNoWindArea", board, 2),
            .. Lines("ToolNoMissing", ready, 6), .. Lines("ToolNoMaterial", far, 2), .. Lines("ToolNoMaterial", other, 2),
            .. new[] { three, two, low }.SelectMany(cells => Lines("ToolNoMergeMaterial", cells, 2).Concat(Lines("ToolNoMaterial", cells, 1))),
            .. Lines("ToolNoWindArea", poor, 2), .. Lines("ToolNoMaterial", poor, 1)
        ]);
    }

    /// <summary>
    /// 升级派对已开放、7 级起触发：单蝶、双蝶、蝶加造型机、蝶加磁铁各直接补出 7 级的 17，都不开派对，也不记录等级，31 没有升级。
    /// 之后亲手合出同是 7 级的 27 才触发，把 31 升到 33。
    /// </summary>
    private static FixedCase NoParty()
    {
        ToolWindCases.Script Play(int width, string cells, int target, int pair)
        {
            var script = new ToolWindCases.Script(Rules(width, cells, [[17]], partyUnlockDay: 1));
            script.Use(MergeCommand.UseButterfly(0, target));
            script.Note($"party[{string.Join(",", script.Game.State.PartyLevels)}]");
            script.Do(MergeCommand.Drag(pair, pair + 1));
            script.Note($"party[{string.Join(",", script.Game.State.PartyLevels)}]");
            return script;
        }
        const string empties = "0E 0E 0E 0E 0E";
        return Play(3, "92N 15N 26N 26N 31N 0E", 0, 2).Case("tool-butterfly-no-party",
            [
                Play(3, "92N 92N 15N 26N 26N 31N", 1, 3),
                Play(6, $"92N 15N 0E 26N 26N 31N 0E 15N 15N 0E 0E 0E 90N {empties}", 12, 3),
                Play(3, "92N 91N 14N 14N 14N 14N 26N 26N 31N", 1, 6)
            ],
            "None [0E 17N 26N 26N 31N 0E] depot[] Tool Butterfly 92 0>0; Fill 17 1>1 #1", "party[]",
            "None [0E 17N 0E 27N 33N 0E] depot[] Merge 2>3 =27; Party 27 at 3 x1; Upgrade 4 31>33 by 3", "party[7]",
            "None [0E 0E 17N 26N 26N 31N] depot[] Tool TwinButterfly 92 0>1; Tool2 92 1>1; Fill 17 2>2 #1", "party[]",
            "None [0E 0E 17N 0E 27N 33N] depot[] Merge 3>4 =27; Party 27 at 4 x1; Upgrade 5 31>33 by 4", "party[7]",
            $"None [0E 17N 0E 26N 26N 31N 0E 0E 0E 0E 0E 0E 0E {empties}] depot[] Tool ButterflyWind 92 0>12; Tool2 90 12>12; " +
            "Sweep 15 from 1; Sweep 15 from 7; Sweep 15 from 8; Fill 17 7>1 #1", "party[]",
            $"None [0E 17N 0E 0E 27N 33N 0E 0E 0E 0E 0E 0E 0E {empties}] depot[] Merge 3>4 =27; Party 27 at 4 x1; Upgrade 5 31>33 by 4",
            "party[7]",
            "None [0E 0E 0E 0E 17N 0E 26N 26N 31N] depot[] Tool ButterflyMagnet 92 0>1; Tool2 91 1>1; " +
            "ToolMerge r1 5>4 =15; ToolMerge r1 3>2 =15; ToolMerge r2 2>4 =16; Fill 17 4>4 #1", "party[]",
            "None [0E 0E 0E 0E 17N 0E 0E 27N 33N] depot[] Merge 6>7 =27; Party 27 at 7 x1; Upgrade 8 31>33 by 7", "party[7]");
    }

    private static ToolWindCases.Script Used(int width, string cells, int[][] orders, MergeCommand command, MergeToolSettings? tools = null)
    {
        var script = new ToolWindCases.Script(Rules(width, cells, orders, tools));
        script.Use(command);
        return script;
    }

    /// <param name="orders">每张订单要的棋子，各一件。</param>
    /// <summary><see cref="ToolPreviewCases"/> 共用。</summary>
    public static MergeRules Rules(int width, string cells, int[][] orders, MergeToolSettings? tools = null, int activeOrderLimit = 5,
        int partyUnlockDay = PartyLockedDay)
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
            Settings = Settings(activeOrderLimit: activeOrderLimit, partyUnlockDay: partyUnlockDay),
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
            Tools = tools ?? Tools(Styler, Magnet, butterfly: CaseFixture.Butterfly(Butterfly)),
            Assist = Assist()
        });
    }
}
