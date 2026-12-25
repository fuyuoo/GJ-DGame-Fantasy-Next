using DGame;

namespace GameLogic
{
    [EventInterface(EEventGroup.GroupUI)]
    public interface IMergeBoardEvent
    {
        /// <summary>一条指令已在本地生效，待确认数量也已更新，不另发 <see cref="OnMergeBoardChanged"/>。界面据此生成表现任务并重算。</summary>
        void OnMergeBoardCommitted(IMergeBoardSession session, MergeCommitted commit);
        /// <summary>提交之外的同步状态、待确认数量或提示变化，玩法状态没有被整体替换。</summary>
        void OnMergeBoardChanged(IMergeBoardSession session);
        /// <summary>玩法状态被整体替换（快照恢复、读档、清空）。界面清空表现任务并按完整状态重建。</summary>
        void OnMergeBoardRestored(IMergeBoardSession session);
    }
}
