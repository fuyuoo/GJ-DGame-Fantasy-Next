using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 道具预览的内容（spec #615「扩展只读查询」）：道具教学按预览选目标，这里把预览的各项和执行后的事件分别手工推导写死。
/// 受控棋子和配置同 <see cref="ToolButterflyCases"/>：产品 11–39，十位是链、个位是等级；造型机 90、磁铁 91、蝴蝶发夹 92。
/// </summary>
internal static class ToolPreviewCases
{
    public static FixedCase[] Run() => [Details()];

    /// <summary>
    /// 有效的九种，每种先是预览、再是执行：
    /// 单风：14 和 11 共 9，预算 14，三件缺的都给（7），扣掉 14，11 留在原格。
    /// 双风：13 和 12 共 6，预算 9。25（16）放不下，先给 31，剩 8 再给低一级的 24；两件都扣。
    /// 单磁铁：四件 11 合两轮，近的配远的。双磁铁：两条链同一轮合成，各对按合成目标离落点的远近排，12 再合一轮。
    /// 磁力龙卷：先合出一件 12，再和原有的 12 一起换成 23、21；卷入的是吸合之后的格子。
    /// 单蝶；双蝶先补等级高的 #2；蝶加造型机的两件从中心格 4 出，第二件落在腾出的格 0；蝶加磁铁先合两轮再升级。
    ///
    /// 无效的：配对和补件都为空。造型机、磁力龙卷仍给出范围和卷入，供拖动时画框；降级产出正好是被扣的那件时，
    /// 被扣、产物和总价值也照给，有没有效果只看拒绝原因。没有合适区域的蝶加造型机、源格不是道具的都没有造型机结算。
    /// </summary>
    private static FixedCase Details()
    {
        ToolWindCases.Script Used(int width, string cells, int[][] orders, MergeCommand command)
        {
            var script = new ToolWindCases.Script(ToolButterflyCases.Rules(width, cells, orders));
            script.Preview(command);
            script.Use(command);
            return script;
        }
        ToolWindCases.Script Useless(int width, string cells, int need, params MergeCommand[] commands)
        {
            var script = new ToolWindCases.Script(ToolButterflyCases.Rules(width, cells, [[need]]));
            foreach (var command in commands)
            {
                script.Preview(command);
                script.Rejects(command);
            }
            return script;
        }
        const string same = "90N 12N 0E 0E 0E 0E 0E 90N 91N", ready = "90N 13N 0E 0E 0E 0E 0E 90N 91N";
        const string alone = "91N 11N 91N", bare = "92N 0E 92N 90N 91N 0E 0E 0E 0E";
        const string area = "(0,0)-(2,2)", noWind = "wind none fills[] unchanged";
        string Refused(string reason, string cells) => $"{reason} [{cells}] depot[] unchanged";
        string useless = Refused("ToolNoEffect", same), complete = Refused("ToolNoEffect", ready), single = Refused("ToolNoEffect", alone);

        return Used(3, "90N 14N 11N 0E 0E 0E 0E 0E 0E", [[23], [22], [21]], MergeCommand.UseStyler(0, 4)).Case("tool-preview-details",
            [
                Used(3, "90N 13N 0E 0E 12N 0E 0E 0E 90N", [[25], [31]], MergeCommand.UseStyler(0, 8, 8)),
                Used(3, "91N 11N 11N 11N 11N 0E", [[19]], MergeCommand.UseMagnet(0, 1)),
                Used(3, "91N 11N 21N 11N 91N 21N 11N 11N 0E", [[19]], MergeCommand.UseMagnet(0, 4)),
                Used(3, "90N 11N 11N 0E 0E 0E 12N 0E 91N", [[23], [21]], MergeCommand.UseMagnet(8, 0)),
                Used(3, "92N 12N 0E", [[13]], MergeCommand.UseButterfly(0, 0)),
                Used(3, "92N 92N 12N 23N 0E 0E", [[13], [24]], MergeCommand.UseButterfly(0, 1)),
                Used(3, "92N 0E 0E 0E 14N 11N 0E 0E 90N", [[23, 22]], MergeCommand.UseButterfly(0, 8)),
                Used(3, "92N 91N 11N 11N 11N 11N", [[14]], MergeCommand.UseButterfly(0, 1)),
                Useless(3, same, 13, MergeCommand.UseStyler(0, 4), MergeCommand.UseStyler(0, 7, 7), MergeCommand.UseMagnet(8, 0),
                    MergeCommand.UseStyler(1, 4)),
                Useless(3, ready, 13, MergeCommand.UseStyler(0, 4), MergeCommand.UseStyler(0, 7, 7), MergeCommand.UseMagnet(8, 0)),
                Useless(3, alone, 19, MergeCommand.UseMagnet(0, 1), MergeCommand.UseMagnet(0, 2)),
                Useless(3, bare, 13, MergeCommand.UseButterfly(0, 0), MergeCommand.UseButterfly(0, 2), MergeCommand.UseButterfly(0, 3),
                    MergeCommand.UseButterfly(0, 4))
            ],
            $"Wind None rounds[] wind {area} swept[1,2] spent[1] products[23,22,21] value 7 fills[] unchanged",
            "None [22N 23N 11N 21N 0E 0E 0E 0E 0E] depot[] Tool Wind 90 0>4; Sweep 14 from 1; Sweep 11 from 2 back; " +
            "Produce 0 23>1; Produce 1 22>0; Produce 2 21>3",
            $"TwinWind None rounds[] wind {area} swept[1,4] spent[1,4] products[31,24] value 9 fills[] unchanged",
            "None [0E 31N 0E 0E 24N 0E 0E 0E 0E] depot[] Tool TwinWind 90 0>8; Tool2 90 8>8; Sweep 13 from 1; Sweep 12 from 4; " +
            "Produce 0 31>1; Produce 1 24>4",
            $"Magnet None rounds[3>1=12 4>2=12 | 2>1=13] {noWind}",
            "None [0E 13N 0E 0E 0E 0E] depot[] Tool Magnet 91 0>1; ToolMerge r1 3>1 =12; ToolMerge r1 4>2 =12; ToolMerge r2 2>1 =13",
            $"TwinMagnet None rounds[3>1=12 6>7=12 2>5=22 | 7>1=13] {noWind}",
            "None [0E 13N 0E 0E 0E 22N 0E 0E 0E] depot[] Tool TwinMagnet 91 0>4; Tool2 91 4>4; " +
            "ToolMerge r1 3>1 =12; ToolMerge r1 6>7 =12; ToolMerge r1 2>5 =22; ToolMerge r2 7>1 =13",
            $"MagnetStorm None rounds[2>1=12] wind {area} swept[1,6] spent[1,6] products[23,21] value 5 fills[] unchanged",
            "None [0E 23N 0E 0E 0E 0E 21N 0E 0E] depot[] Tool MagnetStorm 91 8>0; Tool2 90 0>0; ToolMerge r1 2>1 =12; " +
            "Sweep 12 from 1; Sweep 12 from 6; Produce 0 23>1; Produce 1 21>6",
            "Butterfly None rounds[] wind none fills[1>1=13#1] unchanged",
            "None [0E 13N 0E] depot[] Tool Butterfly 92 0>0; Fill 13 1>1 #1",
            "TwinButterfly None rounds[] wind none fills[3>3=24#2 2>2=13#1] unchanged",
            "None [0E 0E 13N 24N 0E 0E] depot[] Tool TwinButterfly 92 0>1; Tool2 92 1>1; Fill 24 3>3 #2; Fill 13 2>2 #1",
            $"ButterflyWind None rounds[] wind {area} swept[4,5] spent[4] products[23,22] value 6 fills[4>4=23#1 4>0=22#1] unchanged",
            "None [22N 0E 0E 0E 23N 11N 0E 0E 0E] depot[] Tool ButterflyWind 92 0>8; Tool2 90 8>8; Sweep 14 from 4; " +
            "Sweep 11 from 5 back; Fill 23 4>4 #1; Fill 22 4>0 #1",
            "ButterflyMagnet None rounds[5>4=12 3>2=12 | 2>4=13] wind none fills[4>4=14#1] unchanged",
            "None [0E 0E 0E 0E 14N 0E] depot[] Tool ButterflyMagnet 92 0>1; Tool2 91 1>1; " +
            "ToolMerge r1 5>4 =12; ToolMerge r1 3>2 =12; ToolMerge r2 2>4 =13; Fill 14 4>4 #1",

            $"Wind ToolNoEffect rounds[] wind {area} swept[1] spent[1] products[12] value 2 fills[] unchanged", useless,
            $"TwinWind ToolNoEffect rounds[] wind {area} swept[1] spent[1] products[12] value 2 fills[] unchanged", useless,
            $"MagnetStorm ToolNoEffect rounds[] wind {area} swept[1] spent[1] products[12] value 2 fills[] unchanged", useless,
            $"Wind ToolNoEffect rounds[] {noWind}", useless,
            $"Wind ToolNoEffect rounds[] wind {area} swept[] spent[] products[] value 0 fills[] unchanged", complete,
            $"TwinWind ToolNoEffect rounds[] wind {area} swept[] spent[] products[] value 0 fills[] unchanged", complete,
            $"MagnetStorm ToolNoEffect rounds[] wind {area} swept[] spent[] products[] value 0 fills[] unchanged", complete,
            $"Magnet ToolNoEffect rounds[] {noWind}", single,
            $"TwinMagnet ToolNoEffect rounds[] {noWind}", single,
            $"Butterfly ToolNoMaterial rounds[] {noWind}", Refused("ToolNoMaterial", bare),
            $"TwinButterfly ToolNoMaterial rounds[] {noWind}", Refused("ToolNoMaterial", bare),
            $"ButterflyWind ToolNoWindArea rounds[] {noWind}", Refused("ToolNoWindArea", bare),
            $"ButterflyMagnet ToolNoMergeMaterial rounds[] {noWind}", Refused("ToolNoMergeMaterial", bare));
    }
}
