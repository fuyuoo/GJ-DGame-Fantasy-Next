using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 爱心磁铁的固定用例（spec #579「磁铁规则」），预期按 spec 手工推导。受控棋子和写法同 <see cref="ToolWindCases"/>：
/// 普通产品 11–16、21–26，造型机 90、磁铁 91。不关心订单的用例只有一单，要棋盘上没有的 26。
/// </summary>
internal static class ToolMagnetCases
{
    private const int Styler = 90, Magnet = 91;

    public static FixedCase[] Run() => [Single(), Double(), Storm(), Quiet(), Order(), Rejected()];

    /// <summary>
    /// 目标是格 1 的 11，同款在格 1–5。离目标由近到远是 1、2、5、3、4，最近的配最远的：4 合进 1、3 合进 2，格 5 落单。
    /// 第二轮只看刚合出的两件 12，格 8 原有的 12 不参与，合成 13 后停下；21 不受影响。
    /// 订单要 11 时留第 1 列的格 5：拿它作目标被拒绝，拿格 1 作目标照常，格 5 不动。
    /// </summary>
    private static FixedCase Single()
    {
        const string board = "91N 11N 11N 11N 11N 11N 21N 21N 12N 0E";
        var refused = new ToolWindCases.Script(ToolWindCases.Rules(5, board, [11]));
        refused.Rejects(MergeCommand.UseMagnet(0, 5));
        const string merged = "None [0E 13N 0E 0E 0E 11N 21N 21N 12N 0E] depot[] " +
            "Tool Magnet 91 0>1; ToolMerge r1 4>1 =12; ToolMerge r1 3>2 =12; ToolMerge r2 2>1 =13";
        return Used(5, board, [26], MergeCommand.UseMagnet(0, 1)).Case("tool-magnet-single",
            [refused, Used(5, board, [11], MergeCommand.UseMagnet(0, 1))],
            merged, $"ToolNoEffect [{board}] depot[] unchanged", merged);
    }

    /// <summary>
    /// 八件 11 落点在格 9：三轮合成一件 14，逐对的先后按每次取的合成目标重新排。
    /// 订单要 12、13，开始只有格 5 的 12：每轮都留着它，新合出的两件 12 再合成 13；第三轮 13 也留给订单。
    /// 第二轮如果按列重新挑，会改留格 1 的 12，结果就不同。
    /// </summary>
    private static FixedCase Double() =>
        Used(5, "91N 11N 11N 11N 11N 11N 11N 11N 11N 91N", [26], MergeCommand.UseMagnet(0, 9)).Case("tool-magnet-double",
            [Used(4, "91N 11N 11N 11N 11N 12N 16N 91N", [12, 13], MergeCommand.UseMagnet(0, 7))],
            "None [0E 0E 0E 0E 14N 0E 0E 0E 0E 0E] depot[] Tool TwinMagnet 91 0>9; Tool2 91 9>9; " +
            "ToolMerge r1 3>4 =12; ToolMerge r1 7>8 =12; ToolMerge r1 1>2 =12; ToolMerge r1 5>6 =12; " +
            "ToolMerge r2 8>4 =13; ToolMerge r2 6>2 =13; ToolMerge r3 2>4 =14",
            "None [0E 0E 0E 13N 0E 12N 16N 0E] depot[] Tool TwinMagnet 91 0>7; Tool2 91 7>7; " +
            "ToolMerge r1 2>3 =12; ToolMerge r1 4>1 =12; ToolMerge r2 1>3 =13");

    /// <summary>
    /// 3×3，道具在格 0、8，双风盖住整个棋盘。各行依次是：
    /// 两步都有效：三件 11 只合一轮，12 不再往上合；剩下的 11 换成订单缺的 21。磁铁叠造型机、造型机叠磁铁，棋盘结果相同。
    /// 只有结算有效：一件 11 换成 21。只有吸合有效：合出的 12 正是订单要的，没有可卷入的。
    /// 吸合有效而结算无效，照样结算（系数 1/1）：缺 13、23，降级产出 12、21，正是被扣的两件，换了位置。
    /// 同一个棋盘没有可配对的时，两步都无效，拒绝；订单留住唯一的 11 时也拒绝，两种叠放都一样。
    /// 订单要 12，留着原有的格 5，卷入的是新合出的格 1；如果按列重新挑会反过来。
    /// 结算以棋盘中心为中心，与落点无关：半径换成 0，只卷入格 4。
    /// </summary>
    private static FixedCase Storm()
    {
        var storm = MergeCommand.UseMagnet(8, 0);
        var even = Tools(Styler, Magnet, valueNumerator: 1, valueDenominator: 1);
        var center = Tools(Styler, Magnet, twinWindColumns: 0, twinWindRows: 0);
        ToolWindCases.Script Refused(string cells, int[] needs, MergeToolSettings? tools = null)
        {
            var script = new ToolWindCases.Script(ToolWindCases.Rules(3, cells, needs, tools));
            script.Rejects(storm, MergeCommand.UseMagnet(0, 8));
            return script;
        }
        const string both = "None [0E 12N 0E 21N 0E 0E 0E 0E 0E] depot[] Tool MagnetStorm {0} 8>0; Tool2 {1} 0>0; " +
            "ToolMerge r1 2>1 =12; Sweep 12 from 1 back; Sweep 11 from 3; Produce 0 21>3";
        const string start = "Tool MagnetStorm 91 8>0; Tool2 90 0>0; ";
        const string unpaired = "90N 21N 0E 12N 0E 0E 0E 0E 91N";
        const string reserved = "90N 11N 0E 0E 0E 0E 0E 0E 91N";
        string useless = $"ToolNoEffect [{unpaired}] depot[] unchanged", kept = $"ToolNoEffect [{reserved}] depot[] unchanged";
        return Used(3, "90N 11N 11N 11N 0E 0E 0E 0E 91N", [21], storm).Case("tool-magnet-storm",
            [
                Used(3, "91N 11N 11N 11N 0E 0E 0E 0E 90N", [21], storm),
                Used(3, "90N 11N 0E 0E 0E 0E 0E 0E 91N", [21], storm),
                Used(3, "90N 11N 11N 0E 0E 0E 0E 0E 91N", [12], storm),
                Used(3, "90N 21N 11N 11N 0E 0E 0E 0E 91N", [13, 23], storm, even),
                Refused(unpaired, [13, 23], even), Refused(reserved, [11]),
                Used(3, "90N 11N 0E 11N 0E 12N 0E 0E 91N", [12, 21], storm),
                Used(3, "90N 21N 0E 0E 11N 0E 0E 0E 91N", [23], storm, center)
            ],
            string.Format(both, 91, 90),
            string.Format(both, 90, 91),
            $"None [0E 21N 0E 0E 0E 0E 0E 0E 0E] depot[] {start}Sweep 11 from 1; Produce 0 21>1",
            $"None [0E 12N 0E 0E 0E 0E 0E 0E 0E] depot[] {start}ToolMerge r1 2>1 =12",
            $"None [0E 12N 0E 21N 0E 0E 0E 0E 0E] depot[] {start}ToolMerge r1 2>3 =12; Sweep 21 from 1; Sweep 12 from 3; " +
            "Produce 0 12>1; Produce 1 21>3",
            useless, useless, kept, kept,
            $"None [0E 21N 0E 0E 0E 12N 0E 0E 0E] depot[] {start}ToolMerge r1 3>1 =12; Sweep 12 from 1; Produce 0 21>1",
            $"None [0E 21N 0E 0E 22N 0E 0E 0E 0E] depot[] {start}Sweep 11 from 4; Produce 0 22>4");
    }

    /// <summary>
    /// 每种产品合成后必掉一件 21，格 2 是普通遮罩。单磁铁、双磁铁把格 3 的 11 合进格 1：遮罩不解开、没有掉落，半遮罩上的 12 也不参与。
    /// 同一步用拖动合成时，遮罩解成半遮罩，并在离格 1 最近的空格 6 掉出 21。
    /// </summary>
    private static FixedCase Quiet()
    {
        const string board = "91N 11N 12M 11N 91N 12H 0E 0E";
        var rules = ToolWindCases.Rules(4, board, [26], drops: [new PieceDrop(21, 1, false)]);
        ToolWindCases.Script After(MergeCommand command)
        {
            var script = new ToolWindCases.Script(rules);
            script.Use(command);
            return script;
        }
        var dragged = new ToolWindCases.Script(rules);
        dragged.Do(MergeCommand.Drag(3, 1));
        return After(MergeCommand.UseMagnet(0, 1)).Case("tool-magnet-quiet", [After(MergeCommand.UseMagnet(0, 4)), dragged],
            "None [0E 12N 12M 0E 91N 12H 0E 0E] depot[] Tool Magnet 91 0>1; ToolMerge r1 3>1 =12",
            "None [0E 12N 12M 0E 0E 12H 0E 0E] depot[] Tool TwinMagnet 91 0>4; Tool2 91 4>4; ToolMerge r1 3>1 =12",
            "None [91N 12N 12H 0E 91N 12H 21N 0E] depot[] Merge 3>1 =12; State 2=HalfMask by 1; Spawn 21 1>6");
    }

    /// <summary>
    /// 5×5，落点在正中的格 12，四件 11 在格 2、10、14、22，离它一样远，按格子下标排。
    /// 单磁铁（格 12 也是 11）配最远的，同远取排在最后的：22 合进 12，14 合进 2，格 10 落单。
    /// 双磁铁配离合成目标最近的，同近取排在最前的：10 合进 2，22 合进 14。
    /// 9×1 双磁铁，落点在格 4：先取格 2，配格 1，剩下的按到格 2 的距离排成 0、6，所以下一对是 6 合进 0，不是 0 合进 6。
    /// 两种棋子各一对：11 先出现，但 21 的合成目标离落点近，先发事件。
    /// </summary>
    private static FixedCase Order()
    {
        string Around(string center) => $"91N 0E 11N 0E 0E 0E 0E 0E 0E 0E 11N 0E {center} 0E 11N 0E 0E 0E 0E 0E 0E 0E 11N 0E 0E";
        return Used(5, Around("11N"), [26], MergeCommand.UseMagnet(0, 12)).Case("tool-magnet-order",
            [
                Used(5, Around("91N"), [26], MergeCommand.UseMagnet(0, 12)),
                Used(9, "11N 11N 11N 0E 91N 0E 11N 0E 91N", [26], MergeCommand.UseMagnet(8, 4)),
                Used(9, "11N 11N 0E 21N 91N 21N 0E 0E 91N", [26], MergeCommand.UseMagnet(8, 4))
            ],
            "None [0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 11N 0E 13N 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E] depot[] " +
            "Tool Magnet 91 0>12; ToolMerge r1 22>12 =12; ToolMerge r1 14>2 =12; ToolMerge r2 2>12 =13",
            "None [0E 0E 13N 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E] depot[] " +
            "Tool TwinMagnet 91 0>12; Tool2 91 12>12; ToolMerge r1 10>2 =12; ToolMerge r1 22>14 =12; ToolMerge r2 14>2 =13",
            "None [0E 0E 13N 0E 0E 0E 0E 0E 0E] depot[] Tool TwinMagnet 91 8>4; Tool2 91 4>4; " +
            "ToolMerge r1 1>2 =12; ToolMerge r1 6>0 =12; ToolMerge r2 0>2 =13",
            "None [0E 12N 0E 22N 0E 0E 0E 0E 0E] depot[] Tool TwinMagnet 91 8>4; Tool2 91 4>4; " +
            "ToolMerge r1 5>3 =22; ToolMerge r1 0>1 =12");
    }

    /// <summary>
    /// 目标不行：只有一件、已是链顶、半遮罩、气泡、发射器、资源、空格、气泡里的磁铁、普通格上只有一件 11、磁铁自己。
    /// 源格不行：气泡里的磁铁、产品、造型机的目标不是磁铁（产品、另一台造型机）。越界。全盘没有可配对的双磁铁。都不改状态。
    /// </summary>
    private static FixedCase Rejected()
    {
        const string board = "91N 12N 16N 16N 11H 11B 40N 40N 50N 50N 0E 91B 11N 90N 90N";
        const string unpaired = "91N 11N 16N 16N 21N 91N";
        int[] targets = [1, 2, 4, 5, 6, 8, 10, 11, 12, 0];
        var wrong = new ToolWindCases.Script(ToolWindCases.Rules(5, board, [26]));
        wrong.Rejects([.. targets.Select(target => MergeCommand.UseMagnet(0, target)), MergeCommand.UseMagnet(11, 12),
            MergeCommand.UseMagnet(1, 12), MergeCommand.UseMagnet(13, 12), MergeCommand.UseMagnet(13, 14)]);
        wrong.Rejects(MergeCommand.UseMagnet(15, 0), MergeCommand.UseMagnet(-1, 0), MergeCommand.UseMagnet(0, 15),
            MergeCommand.UseMagnet(0, -1));
        var alone = new ToolWindCases.Script(ToolWindCases.Rules(3, unpaired, [26]));
        alone.Rejects(MergeCommand.UseMagnet(0, 5));
        return wrong.Case("tool-magnet-rejected", alone,
        [
            .. Enumerable.Repeat($"ToolNoEffect [{board}] depot[] unchanged", targets.Length + 4),
            .. Enumerable.Repeat($"CellOutOfBounds [{board}] depot[] unchanged", 4),
            $"ToolNoEffect [{unpaired}] depot[] unchanged"
        ]);
    }

    private static ToolWindCases.Script Used(int width, string cells, int[] needs, MergeCommand command, MergeToolSettings? tools = null)
    {
        var script = new ToolWindCases.Script(ToolWindCases.Rules(width, cells, needs, tools));
        script.Use(command);
        return script;
    }
}
