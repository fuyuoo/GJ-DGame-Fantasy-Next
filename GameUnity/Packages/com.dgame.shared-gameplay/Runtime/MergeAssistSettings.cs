using System.Collections.Generic;

namespace DGame.SharedGameplay
{
    /// <summary>按权重抽取的一个数值：礼盒的件数或等级。</summary>
    public readonly struct WeightedValue
    {
        public int Value { get; }
        public int Weight { get; }

        public WeightedValue(int value, int weight)
        {
            Value = value;
            Weight = weight;
        }
    }

    /// <summary>按权重抽取的一种棋子。</summary>
    public readonly struct WeightedPiece
    {
        public int PieceId { get; }
        public int Weight { get; }

        public WeightedPiece(int pieceId, int weight)
        {
            PieceId = pieceId;
            Weight = weight;
        }
    }

    /// <summary>某个经营日的次数上限。</summary>
    public readonly struct DayLimit
    {
        public int Day { get; }
        public int Limit { get; }

        public DayLimit(int day, int limit)
        {
            Day = day;
            Limit = limit;
        }
    }

    /// <summary>应援配置表（单行，spec #588）里参与规则的字段；开盒、飞行时长和预览棋子只导客户端，不在这里。</summary>
    public sealed class MergeAssistSettings
    {
        /// <summary>经营日不小于它时交单攒星、可领礼盒。</summary>
        public int UnlockDay { get; }
        /// <summary>首盒需要的星数。</summary>
        public int FirstTarget { get; }
        /// <summary>首盒之后每盒需要的星数。</summary>
        public int LaterTarget { get; }
        /// <summary>首盒的一级材料件数，不含道具。</summary>
        public int FirstMaterialCount { get; }
        /// <summary>按盒数固定送的道具，下标 0 是首盒；用完后按 <see cref="ToolWeights"/> 抽。</summary>
        public IReadOnlyList<int> FixedTools { get; }
        public IReadOnlyList<WeightedPiece> ToolWeights { get; }
        /// <summary>首盒之后每盒的材料件数，不含道具。</summary>
        public IReadOnlyList<WeightedValue> LaterCounts { get; }
        /// <summary>首盒之后每件材料的等级。</summary>
        public IReadOnlyList<WeightedValue> LaterLevels { get; }
        /// <summary>每日领取上限，没列出的经营日不限。</summary>
        public IReadOnlyList<DayLimit> DayClaimLimits { get; }
        /// <summary>从这个经营日起，首盒之后的礼盒要有缺件才能领，道具排在材料后面发放。</summary>
        public int NeedMissingFromDay { get; }

        public MergeAssistSettings(int unlockDay, int firstTarget, int laterTarget, int firstMaterialCount,
            IReadOnlyList<int> fixedTools, IReadOnlyList<WeightedPiece> toolWeights, IReadOnlyList<WeightedValue> laterCounts,
            IReadOnlyList<WeightedValue> laterLevels, IReadOnlyList<DayLimit> dayClaimLimits, int needMissingFromDay)
        {
            UnlockDay = unlockDay;
            FirstTarget = firstTarget;
            LaterTarget = laterTarget;
            FirstMaterialCount = firstMaterialCount;
            FixedTools = fixedTools;
            ToolWeights = toolWeights;
            LaterCounts = laterCounts;
            LaterLevels = laterLevels;
            DayClaimLimits = dayClaimLimits;
            NeedMissingFromDay = needMissingFromDay;
        }
    }
}
