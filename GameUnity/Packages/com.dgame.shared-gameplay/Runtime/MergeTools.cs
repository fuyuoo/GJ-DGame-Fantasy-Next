namespace DGame.SharedGameplay
{
    /// <summary>道具生效的效果种类，<see cref="MergeEvent.ToolEffect"/> 的取值。</summary>
    public enum MergeToolEffect
    {
        /// <summary>单风：一台造型机。</summary>
        Wind = 1,
        /// <summary>双风：两台造型机叠放。</summary>
        TwinWind = 2,
        /// <summary>单磁铁。</summary>
        Magnet = 3,
        /// <summary>双磁铁：两枚磁铁叠放。</summary>
        TwinMagnet = 4,
        /// <summary>磁力龙卷：磁铁与造型机叠放。</summary>
        MagnetStorm = 5
    }

    /// <summary>道具棋子配置表（单行）的规则字段。距离单位为格；表现字段只在客户端，不进共享核心。</summary>
    public sealed class MergeToolSettings
    {
        /// <summary>星风造型机的棋子 ID，0 为没有。</summary>
        public int StylerPieceId { get; }
        /// <summary>爱心磁铁的棋子 ID，0 为没有。</summary>
        public int MagnetPieceId { get; }
        /// <summary>单风半径：落点格上下左右各这么多格。</summary>
        public int WindRadius { get; }
        /// <summary>双风横向半径：中心左右各这么多列。</summary>
        public int TwinWindColumns { get; }
        /// <summary>双风纵向半径：中心上下各这么多行。</summary>
        public int TwinWindRows { get; }
        /// <summary>高于这个等级的棋子不吸入。</summary>
        public int SweepMaxLevel { get; }
        /// <summary>价值系数的分子：产出预算 = 吸入总价值 × 分子 / 分母，整场只向上取整一次。</summary>
        public int ValueNumerator { get; }
        public int ValueDenominator { get; }

        public MergeToolSettings(int stylerPieceId, int magnetPieceId, int windRadius, int twinWindColumns, int twinWindRows,
            int sweepMaxLevel, int valueNumerator, int valueDenominator)
        {
            StylerPieceId = stylerPieceId;
            MagnetPieceId = magnetPieceId;
            WindRadius = windRadius;
            TwinWindColumns = twinWindColumns;
            TwinWindRows = twinWindRows;
            SweepMaxLevel = sweepMaxLevel;
            ValueNumerator = valueNumerator;
            ValueDenominator = valueDenominator;
        }
    }
}
