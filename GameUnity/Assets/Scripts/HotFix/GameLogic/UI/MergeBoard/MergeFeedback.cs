using DGame.SharedGameplay;

namespace GameLogic
{
    internal enum MergeFeedbackKind
    {
        /// <summary>发射器产物起飞（点击发射器、自动补位）。</summary>
        Emit,

        /// <summary>合成结果在目标格回弹。</summary>
        Merge
    }

    /// <summary>
    /// 一次本地接受的成功操作在表现时点上的反馈意图：发射器产物起飞、合成结果回弹开始时由表现队列交给界面，
    /// 界面按客户端配置换成音效与触感（见 <see cref="IMergeBoardView.Feedback"/>）。跳到终态后不再给出，重连确认、恢复、重开都不补。
    /// 身份按提交前的状态沿本条指令的事件推算：发射器 ID 是产出这一枚时格上的发射器（之后耗尽换棋、移动或换位都不影响），
    /// 合成源等级是并入前源棋子的等级，都不按落地时格上的棋子倒推。只有界面逻辑自己提交的点击发射器、自动补位和拖拽合成有反馈；
    /// 合成额外掉落、GM 生成、奖励飞行、背包取出都不算发射。
    /// </summary>
    internal readonly struct MergeFeedback
    {
        public MergeFeedback(MergeFeedbackKind kind, long operation, MergeCommandType command, bool first, int emitterId,
            int piece, int cell, int sourceLevel)
        {
            Kind = kind;
            Operation = operation;
            Command = command;
            First = first;
            EmitterId = emitterId;
            Piece = piece;
            Cell = cell;
            SourceLevel = sourceLevel;
        }

        public MergeFeedbackKind Kind { get; }

        /// <summary>本页第几次被本地接受的操作（从 1 起）；同一条指令的各条反馈相同。</summary>
        public long Operation { get; }

        /// <summary>产生它的指令：点击发射器（含点自动发射器）、自动补位或拖拽。</summary>
        public MergeCommandType Command { get; }

        /// <summary>这次操作的第一条（主产物起飞或合成回弹）：一次操作的触感只在这一条。</summary>
        public bool First { get; }

        /// <summary>发射：产出这一枚的发射器；合成为 0。</summary>
        public int EmitterId { get; }

        /// <summary>发射：产物；合成：结果。</summary>
        public int Piece { get; }

        /// <summary>发射：落点格；合成：目标格。</summary>
        public int Cell { get; }

        /// <summary>合成：并入前源棋子的等级；发射为 0。</summary>
        public int SourceLevel { get; }

        public override string ToString() =>
            $"{Kind} op={Operation} command={Command} first={First} emitter={EmitterId} piece={Piece} cell={Cell} level={SourceLevel}";

        /// <summary>
        /// 一条已提交指令每条事件的反馈，顺序同事件，没有反馈的为 null；整条指令都没有时返回 null。
        /// </summary>
        /// <param name="before">提交前的状态（结算到提交时的逻辑时间）。</param>
        public static MergeFeedback?[] Of(MergeRules rules, IMergeQuery before, MergeCommitted commit, long operation)
        {
            var command = commit.Command.Kind;
            bool emits = command is MergeCommandType.TapEmitter or MergeCommandType.AutoEmit;
            if (!emits && command != MergeCommandType.Drag)
                return null;

            var events = commit.Events;
            var pieces = new int[before.Cells.Count];
            for (int cell = 0; cell < pieces.Length; cell++)
                pieces[cell] = before.Cells[cell];
            MergeFeedback?[] feedback = null;
            bool first = true;
            for (int i = 0; i < events.Length; i++)
            {
                var item = events[i];
                switch (item.Kind)
                {
                    case MergeEventKind.PieceSpawned:
                        if (emits && item.Source >= 0)
                        {
                            (feedback ??= new MergeFeedback?[events.Length])[i] = new MergeFeedback(MergeFeedbackKind.Emit, operation,
                                command, first, pieces[item.Source], item.Piece, item.Target, 0);
                            first = false;
                        }
                        pieces[item.Target] = item.Piece;
                        break;
                    case MergeEventKind.EmitterDepleted:
                        pieces[item.Target] = item.Piece;
                        break;
                    case MergeEventKind.PiecesMerged:
                        (feedback ??= new MergeFeedback?[events.Length])[i] = new MergeFeedback(MergeFeedbackKind.Merge, operation,
                            command, first, 0, item.Piece, item.Target, rules.Pieces[pieces[item.Source]].Level);
                        first = false;
                        pieces[item.Target] = item.Piece;
                        pieces[item.Source] = 0;
                        break;
                }
            }
            return feedback;
        }
    }
}
