namespace DGame.SharedGameplay
{
    public enum MergeRejection
    {
        None = 0,
        CellOutOfBounds,
        SameCell,
        EmptySource,
        RecipeMismatch
    }

    public readonly struct MergeCommand
    {
        public int Source { get; }
        public int Target { get; }

        public MergeCommand(int source, int target)
        {
            Source = source;
            Target = target;
        }
    }

    public readonly struct MergeCompleted
    {
        public MergeCommand Command { get; }
        /// <summary>合成得到的棋子 ID。</summary>
        public int Item { get; }
        public long LogicalTick { get; }

        internal MergeCompleted(MergeCommand command, int item, long logicalTick)
        {
            Command = command;
            Item = item;
            LogicalTick = logicalTick;
        }
    }
}
