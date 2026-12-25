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
        private static readonly Lazy<MergeRules> s_rules = new(() => MergeRules.FromTables(Sources()));

        public static MergeRules Rules => s_rules.Value;

        /// <summary>性能记录的临时棋盘：规则同正式表，开局换成由正式初始棋盘推导的固定棋盘。</summary>
        public static MergeRules PerfRecordRules()
        {
            var sources = Sources();
            sources.InitialCells = PerfRecordBoard.Open(sources.InitialCells, sources.Pieces);
            return MergeRules.FromTables(sources);
        }

        private static MergeRuleSources Sources() => new()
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
            Shop = Table("tbmergeshopconfig", () => MergeRuleRows.Shop(TbMergeShopConfig.Instance.Data)),
            Tools = Table("tbmergetoolconfig", () => MergeRuleRows.Tools(TbMergeToolConfig.Instance.Data)),
            Assist = Table("tbmergeassistconfig", () => MergeRuleRows.Assist(TbMergeAssistConfig.Instance.Data))
        };

        // 资源包里没有这张表即缺表，传 null 交给共享核心统一报告。
        private static T Table<T>(string location, Func<T> read) where T : class
            => GameModule.ResourceModule.CheckLocationValid(location) ? read() : null;
    }
}
