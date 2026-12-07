using DGame;

namespace GameLogic
{
    [EventInterface(EEventGroup.GroupLogic)]
    public interface IGameClientEvent
    {
        void OnGameConnectionClosed();
    }
}
