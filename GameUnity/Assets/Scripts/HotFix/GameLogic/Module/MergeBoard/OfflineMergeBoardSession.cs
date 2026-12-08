using DGame;
using DGame.SharedGameplay;

namespace GameLogic
{
    public interface IMergeBoardSession
    {
        IMergeBoardQuery Board { get; }
        bool TrySubmit(MergeCommand command, out MergeRejection rejection);
    }

    internal sealed class OfflineMergeBoardSession : IMergeBoardSession
    {
        private readonly MergeGame m_game = MergeSample.CreateGame();
        private long m_nextTick = MergeSample.FirstLogicalTick;

        public IMergeBoardQuery Board => m_game.Board;

        public OfflineMergeBoardSession() => m_game.ItemMerged += OnItemMerged;

        private void OnItemMerged(MergeCompleted change) =>
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardItemMerged(this, change);

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            rejection = m_game.Submit(command, m_nextTick++);
            return true;
        }
    }
}
