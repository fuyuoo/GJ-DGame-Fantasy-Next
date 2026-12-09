using System;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>
    /// Luban 生成表 → 共享规则配置：这里只管取表和缺表判断，行级转换在与服务端共用的 <see cref="MergeRuleRows"/>。
    /// </summary>
    internal static class MergeBoardTables
    {
        private static readonly Lazy<MergeRules> s_rules = new(() => MergeRules.FromTables(
            Table("tbmergeboardconfig", () => TbMergeBoardConfig.DataList.ConvertAll(MergeRuleRows.Board)),
            Table("tbgameconfig", () => MergeRuleRows.Settings(TbGameConfig.Instance.Data)),
            Table("tbmergepiececonfig", () => TbMergePieceConfig.DataList.ConvertAll(MergeRuleRows.Piece)),
            Table("tbmergecellstateconfig", () => TbMergeCellStateConfig.DataList.ConvertAll(MergeRuleRows.CellStateRule)),
            Table("tbmergeinitialboardconfig", () => TbMergeInitialBoardConfig.DataList.ConvertAll(MergeRuleRows.InitialCell)),
            Table("tbmergebackpackexpandconfig",
                () => TbMergeBackpackExpandConfig.DataList.ConvertAll(MergeRuleRows.BackpackExpansion)),
            Table("tbmergeorderconfig", () => TbMergeOrderConfig.DataList.ConvertAll(MergeRuleRows.Order)),
            Table("tbmergedayrewardconfig", () => TbMergeDayRewardConfig.DataList.ConvertAll(MergeRuleRows.Day))));

        public static MergeRules Rules => s_rules.Value;

        // 资源包里没有这张表即缺表，传 null 交给共享核心统一报告。
        private static T Table<T>(string location, Func<T> read) where T : class
            => GameModule.ResourceModule.CheckLocationValid(location) ? read() : null;
    }
}
