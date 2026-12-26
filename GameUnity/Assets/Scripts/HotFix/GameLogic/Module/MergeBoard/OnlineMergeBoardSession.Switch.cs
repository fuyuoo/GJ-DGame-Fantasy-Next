using Cysharp.Threading.Tasks;
using DGame;
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    /// <summary>
    /// 规则切换（spec #301，#307）：服务器要换规则时停下新操作，已有操作照常按原规则发完；结清回执反复发送，
    /// 直到服务器裁决本人已结清、整批生效、取消或邀请撤销。进度见 <see cref="MergeSwitchProgress"/>。
    /// </summary>
    internal sealed partial class OnlineMergeBoardSession
    {
        private readonly MergeSwitchProgress m_switch = new();
        // 登录时就遇到这一批切换；接上了本机存下的积压。
        private bool m_coldEntry;
        private bool m_savedResumed;
        private int m_opening;
        // 开局途中到达的通知：回包没处理完，还不知道是不是本人现在的分支。只留最后一条。
        private Ruling? m_heldNotice;
        private bool m_settling;
        // 不等间隔，立即再发一次回执。
        private bool m_receiptDue;

        public bool SwitchPaused => m_switch.Phase != EMergeSwitchPhase.None;

        /// <summary>服务器在通知或回执答复里给出的裁决和它记录的状态；报文用完就回收，所以先取出来。</summary>
        private readonly struct Ruling
        {
            public readonly MergeSwitchTarget Target;
            public readonly MergeSettleDisposition Disposition;
            /// <summary>目标要求先结清旧分支。</summary>
            public readonly bool Settle;
            public readonly string Branch;
            public readonly string PreviousBranch;
            /// <summary>已裁决时表示走的是权威恢复：确认点之后的操作作废，要重做。</summary>
            public readonly bool Lost;
            public readonly long ConfirmedSequence;
            public readonly string ConfirmedDigest;

            public Ruling(MergeSwitchTarget target, MergeSettleDisposition disposition, CSMergeSwitchState state)
            {
                Target = target;
                Disposition = disposition;
                Settle = state?.Target?.Action == MergeVersionAction.SettleOldBranch;
                Branch = state?.Branch;
                PreviousBranch = state?.PreviousBranch;
                Lost = state?.HasPendingQueue ?? false;
                ConfirmedSequence = state?.ConfirmedSequence ?? 0;
                ConfirmedDigest = state?.ConfirmedDigest;
            }
        }

        private static MergeSwitchTarget TargetOf(CSMergeVersionTarget target) =>
            new(target.PlayVersion, target.ReleaseId, target.MinHostVersion, target.Generation);

        internal void OnSwitchNotify(G2C_MergeSwitchNotify notify)
        {
            if (m_disposed || notify.State?.Target == null)
                return;

            var notice = new Ruling(TargetOf(notify.State.Target), notify.Disposition, notify.State);
            if (m_opening > 0)
                m_heldNotice = notice;
            else
                OnNotice(notice);
        }

        private void OnNotice(in Ruling notice)
        {
            // 别的角色、或已经换下的分支的通知。
            if (!string.IsNullOrEmpty(m_branch) && (notice.Branch == m_branch || notice.PreviousBranch == m_branch))
                OnRuling(notice);
        }

        private void OnRuling(in Ruling ruling)
        {
            if (ruling.Disposition != MergeSettleDisposition.NotYet)
                Decide(ruling);
            else if (ruling.Settle)
                BeginSwitch(ruling.Target, login: false);
        }

        /// <param name="login">登录开局时就遇到这一批。</param>
        private void BeginSwitch(MergeSwitchTarget target, bool login)
        {
            // 上一批已取消而通知丢了：旧分支还关着，先换上新分支，开局回包会再带来这一批。
            if (m_switch.Phase == EMergeSwitchPhase.Settled && target.Generation > m_switch.Target.Generation)
            {
                Decide(new Ruling(m_switch.Target, MergeSettleDisposition.BatchCancelled, null));
                return;
            }

            if (!m_switch.Begin(target))
                return;

            m_coldEntry = login;
            if (!login)
                NeedsReplay = DroppedPending = false;
            SetStatus(Status);
            RunSettle().Coroutine();
        }

        private void Decide(in Ruling ruling)
        {
            var before = m_switch.Phase;
            if (!m_switch.Rule(ruling.Target, ruling.Disposition))
                return;

            switch (m_switch.Phase)
            {
                case EMergeSwitchPhase.Revoked:
                    m_ledger.ClearPending();
                    m_store.MarkChanged(m_ledger);
                    LoginNetMgr.Instance.EndRevokedLogin();
                    break;
                case EMergeSwitchPhase.None:
                    if (before == EMergeSwitchPhase.None)
                        break;
                    GameModule.UIModule.ShowTipsUI(PatchTexts.SWITCH_CANCELLED);
                    // 旧分支已经关闭的换一个新分支；没结清的接着用原分支。
                    if (Status == EMergeSessionStatus.SwitchSettled)
                        ResumeAsync().Coroutine();
                    else
                        SetStatus(Status);
                    break;
                default:
                    CloseBranch(ruling, before);
                    break;
            }
        }

        private void CloseBranch(in Ruling ruling, EMergeSwitchPhase before)
        {
            bool dropped = m_ledger.Close(ruling.ConfirmedSequence, ruling.ConfirmedDigest);
            m_branchClosed = true;
            NeedsReplay = ruling.Lost || dropped || before != EMergeSwitchPhase.None && NeedsReplay == true;
            DroppedPending = dropped || before != EMergeSwitchPhase.None && DroppedPending;
            OnBacklogChanged();
            if (dropped)
            {
                Status = ClosedStatus;
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
            }
            else
            {
                SetStatus(ClosedStatus);
            }
        }

        private EMergeSessionStatus ClosedStatus => m_switch.Phase == EMergeSwitchPhase.Effective
            ? EMergeSessionStatus.UpdateRequired : EMergeSessionStatus.SwitchSettled;

        /// <summary>
        /// 开局没有给分支：本人的旧分支已经关闭，或目标规则已经生效而手里还有旧操作。问清裁决再决定，不猜。
        /// </summary>
        private async FTask ResolveClosedAsync(EMergeVersionVerdict verdict, MergeSwitchTarget target, bool recovering)
        {
            // 本机有积压文件却用不上（玩法版本不同或损坏）：里面的操作也作废了。
            bool unusable = false;
            if (!recovering)
            {
                m_coldEntry = true;
                // 确认丢了就被杀掉时，本机还留着其实已结清的操作：一并核对，免得更新后误报要重做。
                var saved = await ReadSavedAsync();
                if (m_disposed)
                    return;
                if (saved?.Backlog != null)
                    m_ledger.Resume(saved.Value.Backlog);
                unusable = saved is { Backlog: null };
            }
            if (verdict == EMergeVersionVerdict.UpdateRelogin && m_ledger.PendingCount == 0)
            {
                StopForVersion(verdict);
                return;
            }

            var ruling = await AskAsync(target);
            if (ruling is { } answer)
                OnRuling(answer);
            if (m_disposed)
                return;

            switch (ruling?.Disposition)
            {
                case MergeSettleDisposition.SettledAwaitBatch or MergeSettleDisposition.TargetEffective when SwitchPaused:
                    m_lost = m_lostShown = false;
                    DroppedPending |= unusable;
                    SetStatus(ClosedStatus);
                    RunSettle().Coroutine();
                    break;
                case MergeSettleDisposition.BatchCancelled when verdict == EMergeVersionVerdict.Settle:
                    m_branchClosed = true;
                    await OpenAsync();
                    break;
                default:
                    if (verdict == EMergeVersionVerdict.UpdateRelogin)
                        StopForVersion(verdict);
                    // 登录时服务器答了却还不能结清、或没给裁决：请玩家稍后再来；没有答复才算超时。
                    else if (!recovering && ruling != null)
                        StopForVersion(EMergeVersionVerdict.Unknown);
                    else
                        FailOpen(recovering, ESessionFailure.TimedOut);
                    break;
            }
        }

        /// <summary>目标规则已生效而手里还有旧操作：问一次它们还能不能结算。</summary>
        private async FTask AskKeptAsync(MergeSwitchTarget target)
        {
            if (await AskAsync(target) is { } ruling)
                OnRuling(ruling);
        }

        /// <summary>
        /// 结清和等待整批结果期间反复发回执：队列清空、重新开局后立即发，其余隔 <see cref="GameClient.HeartBeatInterval"/>。
        /// 通知可能丢，服务器重启后也不补发，只有回执一定能问到结论。
        /// </summary>
        private async FTask RunSettle()
        {
            m_receiptDue = true;
            if (m_settling)
                return;

            m_settling = true;
            try
            {
                while (Waiting())
                {
                    if (m_opening == 0 && m_client.IsStatusEnter && Status is EMergeSessionStatus.Ready
                            or EMergeSessionStatus.AwaitingCommandRetry or EMergeSessionStatus.SwitchSettled)
                    {
                        m_receiptDue = false;
                        if (await AskAsync(m_switch.Target) is { } ruling)
                            OnRuling(ruling);
                    }

                    double next = NextRoundTime();
                    do
                        await UniTask.Yield();
                    while (Waiting() && !m_receiptDue && UnityEngine.Time.realtimeSinceStartupAsDouble < next);
                }
            }
            finally
            {
                m_settling = false;
            }

            bool Waiting() => !m_disposed && m_switch.Phase is EMergeSwitchPhase.Settling or EMergeSwitchPhase.Settled;
        }

        /// <summary>发一次结清回执，照实声明手里的确认点和队列。</summary>
        /// <returns>没有得到答复、或会话已释放时为空；答复带错误码时裁决为 <see cref="MergeSettleDisposition.Unknown"/>。</returns>
        private async FTask<Ruling?> AskAsync(MergeSwitchTarget target)
        {
            using var request = C2G_MergeSettleRequest.Create(autoReturn: false);
            int pending = m_ledger.PendingCount;
            var state = CSMergeSwitchState.Create();
            state.Branch = m_branch ?? string.Empty;
            state.LoadedReleaseId = LoadedReleaseId;
            state.PlayVersion = PlayVersion;
            state.ReleaseId = LoadedReleaseId;
            state.Target = CSMergeVersionTarget.Create();
            state.Target.PlayVersion = target.PlayVersion;
            state.Target.ReleaseId = target.ReleaseId;
            state.Target.MinHostVersion = target.MinHostVersion;
            state.Target.Generation = target.Generation;
            state.Target.Action = MergeVersionAction.SettleOldBranch;
            // 登录时接上的积压发完以后，已经知道没有落下的操作，和局内续接一样。
            state.Entry = m_coldEntry && (pending > 0 || !m_savedResumed) ? MergeSwitchEntry.ColdLogin : MergeSwitchEntry.Resume;
            state.HasPendingQueue = pending > 0;
            state.ConfirmedSequence = m_ledger.ConfirmedSequence;
            state.ConfirmedDigest = m_ledger.ConfirmedDigest ?? string.Empty;
            state.PendingUpperSequence = m_ledger.ConfirmedSequence + pending;
            request.State = state;

            var (result, _) = await m_client.CallWithDeadlineAsync(request, disconnectOnTimeout: false);
            using var message = result;
            if (m_disposed || message is not G2C_MergeSettleResponse response)
                return null;
            if (response.ErrorCode != 0)
                return new Ruling(target, MergeSettleDisposition.Unknown, null);
            return new Ruling(response.State?.Target is { } answered ? TargetOf(answered) : target, response.Disposition, response.State);
        }
    }
}
