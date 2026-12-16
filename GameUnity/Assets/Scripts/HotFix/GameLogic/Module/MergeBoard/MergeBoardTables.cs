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
        private static readonly Lazy<MergeRules> s_rules = new(() => MergeRules.FromTables(new MergeRuleSources
        {
            Boards = Table("tbmergeboardconfig", () => TbMergeBoardConfig.DataList.ConvertAll(MergeRuleRows.Board)),
            Settings = Table("tbgameconfig", () => MergeRuleRows.Settings(TbGameConfig.Instance.Data)),
            Pieces = Table("tbmergepiececonfig", () => TbMergePieceConfig.DataList.ConvertAll(MergeRuleRows.Piece)),
            CellStates = Table("tbmergecellstateconfig",
                () => TbMergeCellStateConfig.DataList.ConvertAll(MergeRuleRows.CellStateRule)),
            InitialCells = Table("tbmergeinitialboardconfig",
                () => TbMergeInitialBoardConfig.DataList.ConvertAll(MergeRuleRows.InitialCell)),
            BackpackExpansions = Table("tbmergebackpackexpandconfig",
                () => TbMergeBackpackExpandConfig.DataList.ConvertAll(MergeRuleRows.BackpackExpansion)),
            Orders = Table("tbmergeorderconfig", () => TbMergeOrderConfig.DataList.ConvertAll(MergeRuleRows.Order)),
            Schedules = Table("tbmergescheduleconfig", () => TbMergeScheduleConfig.DataList.ConvertAll(MergeRuleRows.Schedule)),
            Days = Table("tbmergedayrewardconfig", () => TbMergeDayRewardConfig.DataList.ConvertAll(MergeRuleRows.Day)),
            Shop = Table("tbmergeshopconfig", () => MergeRuleRows.Shop(TbMergeShopConfig.Instance.Data))
        }));

        public static MergeRules Rules => s_rules.Value;

        // 资源包里没有这张表即缺表，传 null 交给共享核心统一报告。
        private static T Table<T>(string location, Func<T> read) where T : class
            => GameModule.ResourceModule.CheckLocationValid(location) ? read() : null;
    }
}
