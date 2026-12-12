using DGame.SharedGameplay;

namespace GameLogic
{
    public enum EMergeSessionStatus
    {
        Idle,
        Opening,
        OpenFailed,
        Ready,
        Disconnected,
        AwaitingCommandRetry,
        Recovering,
        RecoveryFailed,
        UpdateRequired
    }

    public interface IMergeBoardSession
    {
        MergeRules Rules { get; }
        /// <summary>最新的玩法状态（含尚未确认的本地预测）；还没有加载到状态时为空。</summary>
        IMergeQuery State { get; }
        /// <summary>当前逻辑时间（Unix 秒），取会话自己的逻辑时钟；只读，不结算状态。</summary>
        long LogicalTime { get; }
        /// <summary>把最新状态结算到当前逻辑时间，供界面显示体力和倒计时；不改变状态。</summary>
        IMergeQuery Project();
        /// <summary>
        /// 会话现在能提交时，把指令交给玩法核心结算并返回 true：<paramref name="rejection"/> 是核心给出的拒绝原因，
        /// 接受时为 <see cref="MergeRejection.None"/>；接受后发 OnMergeBoardCommitted（联机会话随后另发 OnMergeBoardChanged）。
        /// 会话现在不能提交时不结算、不发事件，返回 false。返回值不表示指令被接受。
        /// </summary>
        bool TrySubmit(MergeCommand command, out MergeRejection rejection);

        EMergeSessionStatus Status { get; }
        /// <summary>现在能不能提交指令。</summary>
        bool CanSubmit { get; }
        /// <summary>仅本次登录或本次 GM 试玩生效，重连保留，不入存档。</summary>
        bool SkipBubbleConfirmation { get; set; }
        /// <summary>现在能不能由玩家手动重试。</summary>
        bool CanRetry { get; }
        void Retry();
        /// <summary>已在本地生效、还没有得到确认的指令数。</summary>
        int PendingCount { get; }
        /// <summary>最近一次恢复是否丢掉了未确认的操作，需要玩家重做；恢复后不需要提示的会话为空。</summary>
        bool? NeedsReplay { get; }
        /// <summary>会话自己要显示的一句提示（读档、保存、清空的结果）；没有时为空。</summary>
        string Notice { get; }
    }

    /// <summary>一条已在本地生效的指令。</summary>
    public sealed class MergeCommitted
    {
        public MergeCommand Command { get; }
        /// <summary>按发生顺序排列的事实。</summary>
        public MergeEvent[] Events { get; }
        /// <summary>这条指令生效后的玩法状态，之后不再变化。</summary>
        public IMergeQuery After { get; }

        public MergeCommitted(MergeCommand command, MergeEvent[] events, IMergeQuery after)
        {
            Command = command;
            Events = events;
            After = after;
        }
    }
}
