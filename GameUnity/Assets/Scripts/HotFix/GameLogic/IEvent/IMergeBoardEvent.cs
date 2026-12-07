using DGame;
using DGame.SharedGameplay;

namespace GameLogic
{
    [EventInterface(EEventGroup.GroupUI)]
    public interface IMergeBoardEvent
    {
        void OnMergeBoardItemMerged(IMergeBoardSession session, MergeCompleted change);
        void OnMergeBoardChanged(IMergeBoardSession session);
        void OnMergeBoardRestored(IMergeBoardSession session);
    }
}
