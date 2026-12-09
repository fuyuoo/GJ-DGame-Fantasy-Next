using System;

namespace DGame.SharedGameplay
{
    public enum MergeRejection
    {
        None = 0,
        CellOutOfBounds,
        SameCell,
        EmptySource,
        /// <summary>源格的状态不允许拖拽或移动（遮罩、半遮罩）。</summary>
        SourceLocked,
        /// <summary>目标格的状态不允许作为目标或被换走（遮罩、气泡）。</summary>
        TargetLocked,
        /// <summary>目标格只接受合成（半遮罩），而两个棋子合不了。</summary>
        CannotMerge,
        /// <summary>逻辑时间早于上一条已生效指令。</summary>
        LogicalTimeRegressed,
        /// <summary>逻辑时间晚于服务器收到时间加容差，只由服务端宿主判定。</summary>
        LogicalTimeAhead
    }

    public enum MergeCommandType
    {
        Drag = 1
    }

    /// <summary>一条玩家指令。<see cref="A"/>、<see cref="B"/> 的含义由类型决定，用工厂方法创建。</summary>
    public readonly struct MergeCommand : IEquatable<MergeCommand>
    {
        public MergeCommandType Kind { get; }
        public int A { get; }
        public int B { get; }

        private MergeCommand(MergeCommandType kind, int a, int b)
        {
            Kind = kind;
            A = a;
            B = b;
        }

        /// <summary>把源格的棋子拖到目标格：依次按移动、合成、交换判定。</summary>
        public static MergeCommand Drag(int source, int target) => new MergeCommand(MergeCommandType.Drag, source, target);

        public bool Equals(MergeCommand other) => Kind == other.Kind && A == other.A && B == other.B;
        public override bool Equals(object obj) => obj is MergeCommand other && Equals(other);
        public override int GetHashCode() => ((int)Kind * 397 ^ A) * 397 ^ B;
    }

    public enum MergeEventKind
    {
        /// <summary>棋子从 Source 移到空格 Target。</summary>
        PieceMoved = 1,
        /// <summary>Source 与 Target 互换；Piece 是到达 Target 的棋子，Value 是到达 Source 的棋子。</summary>
        PiecesSwapped = 2,
        /// <summary>Source 的棋子并入 Target，Piece 是合成结果。</summary>
        PiecesMerged = 3,
        /// <summary>Target 格的状态变为 Value（<see cref="CellState"/>）；Source 是引起变化的格子。</summary>
        CellStateChanged = 4,
        /// <summary>资源 Piece（<see cref="RewardType"/>）变化 Value，负数为花费；Source 是来源格，没有为 -1。</summary>
        ResourceChanged = 5,
        /// <summary>Value 个棋子 Piece 进入临时奖励仓；Source 是来源格，没有为 -1。</summary>
        RewardStored = 6
    }

    /// <summary>已提交的事实。字段含义见 <see cref="MergeEventKind"/>，不用的字段为 -1（格子）或 0。</summary>
    public readonly struct MergeEvent : IEquatable<MergeEvent>
    {
        public MergeEventKind Kind { get; }
        public int Source { get; }
        public int Target { get; }
        public int Piece { get; }
        public int Value { get; }

        public MergeEvent(MergeEventKind kind, int source, int target, int piece, int value)
        {
            Kind = kind;
            Source = source;
            Target = target;
            Piece = piece;
            Value = value;
        }

        public bool Equals(MergeEvent other) => Kind == other.Kind && Source == other.Source &&
            Target == other.Target && Piece == other.Piece && Value == other.Value;
        public override bool Equals(object obj) => obj is MergeEvent other && Equals(other);
        public override int GetHashCode() => (((((int)Kind * 397 ^ Source) * 397 ^ Target) * 397) ^ Piece) * 397 ^ Value;
    }

    /// <summary>一条指令的结果：被拒绝时状态不变、没有事件；通过时事件按发生顺序排列。</summary>
    public readonly struct MergeOutcome
    {
        private static readonly MergeEvent[] s_none = new MergeEvent[0];

        public MergeRejection Rejection { get; }
        public MergeEvent[] Events { get; }
        public bool Accepted => Rejection == MergeRejection.None;

        internal MergeOutcome(MergeRejection rejection, MergeEvent[] events)
        {
            Rejection = rejection;
            Events = events ?? s_none;
        }
    }
}
