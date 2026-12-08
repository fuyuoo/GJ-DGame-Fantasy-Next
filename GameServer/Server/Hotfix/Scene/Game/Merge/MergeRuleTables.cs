using DGame.SharedGameplay;
using GameProto;

namespace Hotfix;

/// <summary>Luban 生成表 → 共享规则配置。服务端与 Headless 编译同一份文件。</summary>
public static class MergeRuleTables
{
    public static MergeRules Load(Tables tables) => MergeRules.FromTables(
        Rows(() => tables.TbMergeBoardConfig.dataList, row => new MergeBoardRow(row.Id, row.Width, row.Height,
            row.InitialPieces, row.StateId, row.Version, row.Seed, row.FirstLogicalTick)),
        Rows(() => tables.TbMergeRecipeConfig.dataList, row => new MergeRecipeRow(row.PieceId, row.ResultPieceId)));

    // bin 产物不存在即缺表，传 null 交给共享核心统一报告。
    private static TRow[]? Rows<TSource, TRow>(Func<List<TSource>> table, Converter<TSource, TRow> convert)
    {
        try
        {
            return table().ConvertAll(convert).ToArray();
        }
        catch (IOException)
        {
            return null;
        }
    }
}
