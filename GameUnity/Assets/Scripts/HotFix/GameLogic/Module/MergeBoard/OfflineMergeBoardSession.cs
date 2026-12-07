using System;
using DGame.SharedGameplay;

namespace GameLogic
{
    public interface IMergeBoardSession
    {
        IMergeBoardQuery Board { get; }
        event Action<MergeCompleted> ItemMerged;
        bool TrySubmit(MergeCommand command, out MergeRejection rejection);
    }

    internal sealed class OfflineMergeBoardSession : IMergeBoardSession
    {
        private readonly MergeGame m_game = MergeSample.CreateGame();
        private long m_nextTick = MergeSample.FirstLogicalTick;

        public IMergeBoardQuery Board => m_game.Board;

        public event Action<MergeCompleted> ItemMerged
        {
            add => m_game.ItemMerged += value;
            remove => m_game.ItemMerged -= value;
        }

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            rejection = m_game.Submit(command, m_nextTick++);
            return true;
        }
    }
}
