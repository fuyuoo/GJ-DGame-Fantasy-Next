using System;
using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>Luban 生成表 → 共享规则配置。</summary>
    internal static class MergeBoardTables
    {
        private static readonly Lazy<MergeRules> s_rules = new(() => MergeRules.FromTables(
            Rows("tbmergeboardconfig", () => TbMergeBoardConfig.DataList, row => new MergeBoardRow(row.Id, row.Width,
                row.Height, row.InitialPieces, row.StateId, row.Version, row.Seed, row.FirstLogicalTick)),
            Rows("tbmergerecipeconfig", () => TbMergeRecipeConfig.DataList,
                row => new MergeRecipeRow(row.PieceId, row.ResultPieceId))));

        public static MergeRules Rules => s_rules.Value;

        // 资源包里没有这张表即缺表，传 null 交给共享核心统一报告。
        private static TRow[] Rows<TSource, TRow>(string location, Func<List<TSource>> table,
            Converter<TSource, TRow> convert)
            => GameModule.ResourceModule.CheckLocationValid(location) ? table().ConvertAll(convert).ToArray() : null;
    }
}
