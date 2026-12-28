using Fantasy;

namespace GameLogic
{
    /// <summary>一批规则切换在客户端走到哪一步。</summary>
    public enum EMergeSwitchPhase
    {
        /// <summary>没有切换，或上一批已取消。</summary>
        None,
        /// <summary>不接受新操作，把已有的操作按原规则交完。</summary>
        Settling,
        /// <summary>本人旧分支已关闭，等整批放行或取消。</summary>
        Settled,
        /// <summary>目标规则已生效，要更新后重新登录。</summary>
        Effective,
        /// <summary>邀请已撤销。</summary>
        Revoked
    }

    /// <summary>一批切换的目标，结清回执里原样带回。</summary>
    public readonly struct MergeSwitchTarget
    {
        public string PlayVersion { get; }
        public string ReleaseId { get; }
        public string MinHostVersion { get; }
        public long Generation { get; }

        public MergeSwitchTarget(string playVersion, string releaseId, string minHostVersion, long generation)
        {
            PlayVersion = playVersion;
            ReleaseId = releaseId;
            MinHostVersion = minHostVersion;
            Generation = generation;
        }
    }

    /// <summary>
    /// 规则切换在客户端一侧的进度（spec #301，#307）：通知、普通回包和结清回执的答复都交到这里，返回 true 才算新变化，
    /// 所以重复送达只处理一次。更低的代次一律忽略；同一代次只向前走，取消是终态，之后同代次的结清要求和生效通知都不理会。
    /// 结没结清只听服务器裁决，这里不自行判定。
    /// </summary>
    public sealed class MergeSwitchProgress
    {
        private bool m_cancelled;

        public EMergeSwitchPhase Phase { get; private set; }
        /// <summary>见过的最高一批；没有时代次为 0。</summary>
        public MergeSwitchTarget Target { get; private set; }

        /// <summary>服务器要求先结清旧分支。</summary>
        public bool Begin(in MergeSwitchTarget target)
        {
            if (target.Generation <= Target.Generation)
                return false;

            Target = target;
            m_cancelled = false;
            Phase = EMergeSwitchPhase.Settling;
            return true;
        }

        /// <summary>服务器对 <paramref name="target"/> 那一批的裁决；还不能结清或未知的裁决不改变进度。</summary>
        public bool Rule(in MergeSwitchTarget target, MergeSettleDisposition disposition)
        {
            bool cancelled = disposition == MergeSettleDisposition.BatchCancelled;
            var next = disposition switch
            {
                MergeSettleDisposition.SettledAwaitBatch => EMergeSwitchPhase.Settled,
                MergeSettleDisposition.TargetEffective => EMergeSwitchPhase.Effective,
                MergeSettleDisposition.InviteRevoked => EMergeSwitchPhase.Revoked,
                _ => EMergeSwitchPhase.None
            };
            if (next == EMergeSwitchPhase.None && !cancelled || target.Generation <= 0 || target.Generation < Target.Generation)
                return false;

            if (target.Generation == Target.Generation && next != EMergeSwitchPhase.Revoked &&
                (m_cancelled || Phase >= EMergeSwitchPhase.Effective || !cancelled && next <= Phase))
                return false;
            if (next == EMergeSwitchPhase.Revoked && Phase == EMergeSwitchPhase.Revoked)
                return false;

            Target = target;
            m_cancelled = cancelled;
            Phase = next;
            return true;
        }

        /// <summary>
        /// 结清回执里声明冷登录还是续接。登录时接上的积压发完以后，已经知道没有落下的操作，和局内续接一样。
        /// </summary>
        /// <param name="atLogin">登录时就遇到这一批切换。</param>
        /// <param name="savedResumed">接上了本机存下的积压。</param>
        public static MergeSwitchEntry EntryOf(bool atLogin, bool hasPending, bool savedResumed) =>
            atLogin && (hasPending || !savedResumed) ? MergeSwitchEntry.ColdLogin : MergeSwitchEntry.Resume;
    }
}
