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
        /// <summary>规则或协议与服务器不同：取得补丁、重启后重新登录。</summary>
        UpdateRequired,
        /// <summary>安装包低于服务器要求的最低宿主版本。</summary>
        HostUpgradeRequired,
        /// <summary>服务器目标缺失或不完整：暂停，可重试，不猜目标。</summary>
        VersionUnknown,
        /// <summary>版本处置要求停下时仍有待确认操作：保留账本，提示重连后再协商。</summary>
        ReconnectRequired,
        /// <summary>规则切换中本人的旧分支已关闭，等整批放行或取消。</summary>
        SwitchSettled
    }

    /// <summary>登录时核对上次没同步完的操作的结果。</summary>
    public readonly struct MergeSavedProgress
    {
        /// <summary>接上了，正在接着同步；否则已放弃，需要玩家重做。</summary>
        public bool Resumed { get; }
        /// <summary>接上的步数，或需要重做的步数；后者读不出时为空。</summary>
        public int? Steps { get; }

        public MergeSavedProgress(bool resumed, int? steps)
        {
            Resumed = resumed;
            Steps = steps;
        }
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
        /// 接受时为 <see cref="MergeRejection.None"/>；接受后只发一次 OnMergeBoardCommitted。
        /// 会话现在不能提交时不结算、不发事件，返回 false。返回值不表示指令被接受。
        /// </summary>
        bool TrySubmit(MergeCommand command, out MergeRejection rejection);

        EMergeSessionStatus Status { get; }
        /// <summary>首次开局失败的原因，只在 <see cref="EMergeSessionStatus.OpenFailed"/> 时有值。</summary>
        ESessionFailure Failure { get; }
        /// <summary>现在能不能提交指令。</summary>
        bool CanSubmit { get; }
        /// <summary>仅本次登录或本次 GM 试玩生效，重连保留，不入存档。</summary>
        bool SkipBubbleConfirmation { get; set; }
        /// <summary>现在能不能由玩家手动重试。</summary>
        bool CanRetry { get; }
        void Retry();
        /// <summary>已在本地生效、还没有得到确认的指令数。</summary>
        int PendingCount { get; }
        /// <summary>连接正常，但有操作等确认超过了配置的时长；随时间变化，不发事件。</summary>
        bool SyncDelayed { get; }
        /// <summary>服务器正在换规则：不接受新操作，已有操作照常同步；结清后一直保持到取消或更新后重新登录。</summary>
        bool SwitchPaused { get; }
        /// <summary>最近一次恢复或规则切换的结清是否丢掉了未确认的操作，需要玩家重做；恢复后不需要提示的会话为空。</summary>
        bool? NeedsReplay { get; }
        /// <summary><see cref="NeedsReplay"/> 为真时，本机是否确实丢弃了操作；为假是服务器按权威恢复结清、本机没有积压，说不准有没有丢。</summary>
        bool DroppedPending { get; }
        /// <summary>登录时核对上次没同步完的操作的结果，棋盘打开时提示；没有这样的操作时为空。</summary>
        MergeSavedProgress? SavedProgress { get; }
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
