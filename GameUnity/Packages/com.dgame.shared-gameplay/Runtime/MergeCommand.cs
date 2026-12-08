namespace DGame.SharedGameplay
{
    public enum MergeItem
    {
        Empty = 0,
        A = 1,
        B = 2
    }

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
        public MergeItem Item { get; }
        public long LogicalTick { get; }

        internal MergeCompleted(MergeCommand command, MergeItem item, long logicalTick)
        {
            Command = command;
            Item = item;
            LogicalTick = logicalTick;
        }
    }
}
