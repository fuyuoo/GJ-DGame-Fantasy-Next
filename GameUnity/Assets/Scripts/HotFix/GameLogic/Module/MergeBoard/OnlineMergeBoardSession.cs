using System;
using System.IO;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    internal sealed class OnlineMergeBoardSession : IMergeBoardSession, IDisposable
    {
        private readonly GameClient m_client;
        private readonly MergeClock m_clock = new();
        private string PlayVersion => Rules.PlayVersion;
        // 与 GM 面板的入口（GmCmdHandler）同一条件 ClientGM.OnlineAllowed：开发环境且非内测时本地照常预测 GM 指令；
        // 内测和正式包在预测前拒绝，不进待确认。服务器不在开发环境时也会拒绝，重放对不上，按数据不一致恢复快照。
        private readonly MergeConfirmationLedger m_ledger = new(ClientGM.OnlineAllowed);
        private string m_branch;
        private bool m_commandTimedOut;
        private bool m_openTimedOut;
        private bool m_sending;
        private bool m_reconnecting;
        private bool m_disposed;

        public OnlineMergeBoardSession(GameClient client)
        {
            m_client = client;
            GameEventHelper.AddEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
        }

        public MergeRules Rules { get; } = MergeBoardTables.Rules;
        public EMergeSessionStatus Status { get; private set; }
        public int PendingCount => m_ledger.PendingCount;
        public bool? NeedsReplay { get; private set; } = false;
        public string Notice => null;
        public bool SkipBubbleConfirmation { get; set; }
        public bool CanSubmit => !m_disposed && m_ledger.CanSubmit &&
            Status is EMergeSessionStatus.Ready or EMergeSessionStatus.Disconnected or EMergeSessionStatus.Recovering
                or EMergeSessionStatus.RecoveryFailed or EMergeSessionStatus.AwaitingCommandRetry;
        public bool CanRetry => Status is EMergeSessionStatus.OpenFailed or EMergeSessionStatus.RecoveryFailed
            or EMergeSessionStatus.AwaitingCommandRetry;
        public IMergeQuery State => m_ledger.State;

        public long LogicalTime => m_clock.Now;

        public IMergeQuery Project() => m_ledger.Project(LogicalTime);

        public async FTask<bool> OpenForLoginAsync()
        {
            if (Status == EMergeSessionStatus.Idle)
                await OpenAsync();
            return Status == EMergeSessionStatus.Ready;
        }

        public void Retry()
        {
            if (m_disposed || !CanRetry)
                return;

            if (Status == EMergeSessionStatus.AwaitingCommandRetry && m_client.IsStatusEnter)
            {
                SetStatus(EMergeSessionStatus.Ready);
                SendPending().Coroutine();
                return;
            }

            if (Status == EMergeSessionStatus.OpenFailed)
                ResumeAsync().Coroutine();
            else if (!m_reconnecting)
                RecoverConnection().Coroutine();
        }

        private async FTask ResumeAsync()
        {
            await OpenAsync();
            if (Status == EMergeSessionStatus.Ready)
                await SendPending();
        }

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            rejection = default;
            if (!CanSubmit)
                return false;

            var outcome = m_ledger.Submit(command, m_clock.Now);
            rejection = outcome.Rejection;
            if (outcome.Accepted)
            {
                var events = GameEvent.Get<IMergeBoardEvent>();
                events.OnMergeBoardCommitted(this, new MergeCommitted(command, outcome.Events, m_ledger.State));
                events.OnMergeBoardChanged(this);
            }
            SendPending().Coroutine();
            return true;
        }

        private async FTask SendPending()
        {
            if (m_sending)
                return;

            m_sending = true;
            try
            {
                while (!m_disposed && m_client.IsStatusEnter && Status == EMergeSessionStatus.Ready &&
                       m_ledger.PendingCount > 0)
                {
                    string branch = m_branch;
                    var batch = m_ledger.TakeBatch();
                    long sequence = batch[^1].Sequence;
                    using var request = C2G_MergeCommandRequest.Create(autoReturn: false);
                    request.PlayVersion = PlayVersion;
                    request.Branch = branch;
                    foreach (var (number, time, command) in batch)
                        request.Commands.Add(MergeCommandEncoder.Encode(number, time, command));
                    var (result, timedOut) = await m_client.CallWithDeadlineAsync(request,
                        disconnectOnTimeout: m_commandTimedOut);
                    using var message = result;
                    if (m_disposed || Status != EMergeSessionStatus.Ready || branch != m_branch)
                        return;

                    m_commandTimedOut = timedOut;
                    if (message is not G2C_MergeCommandResponse { ErrorCode: 0 } response)
                    {
                        SetStatus(EMergeSessionStatus.AwaitingCommandRetry);
                        return;
                    }

                    if (response.Status == MergePlayStatus.VersionMismatch)
                    {
                        SetStatus(EMergeSessionStatus.UpdateRequired);
                        return;
                    }

                    if (response.Status == MergePlayStatus.NotAuthenticated)
                    {
                        m_client.Disconnect();
                        return;
                    }

                    // 有缺号时先取服务器快照，补交仍属于当前棋盘的指令。
                    if (response.Status is MergePlayStatus.BranchClosed or MergePlayStatus.SequenceGap)
                    {
                        await OpenAsync();
                        continue;
                    }

                    if (response.Status != MergePlayStatus.Success || response.Sequence != sequence ||
                        response.Snapshot?.ConfirmedSequence != sequence || response.Rejections.Count != batch.Length)
                    {
                        SetStatus(EMergeSessionStatus.AwaitingCommandRetry);
                        return;
                    }

                    if (response.PlayVersion != PlayVersion)
                    {
                        SetStatus(EMergeSessionStatus.UpdateRequired);
                        return;
                    }

                    // 服务端因逻辑时间倒退或超前拒绝时，账本的重放结果对不上，同样按数据不一致恢复快照。
                    if (!m_ledger.Confirm(response.Rejections, response.Snapshot.Digest))
                    {
                        await OpenAsync();
                        continue;
                    }

                    GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
                }
            }
            finally
            {
                m_sending = false;
            }
        }

        private async FTask OpenAsync()
        {
            bool recovering = !string.IsNullOrEmpty(m_branch);
            SetStatus(recovering ? EMergeSessionStatus.Recovering : EMergeSessionStatus.Opening);
            EMergeSessionStatus failed = recovering ? EMergeSessionStatus.RecoveryFailed : EMergeSessionStatus.OpenFailed;
            if (!m_client.IsStatusEnter)
            {
                m_commandTimedOut = false;
                m_openTimedOut = false;
                var entry = await LoginNetMgr.Instance.AuthenticateGateAsync(reconnecting: recovering);
                // 授权被明确拒绝（邀请撤销等）：回登录页，会话随之释放，不再重连、不再预测，积压一并丢弃。
                if (entry == GateEntry.Rejected && !m_disposed)
                {
                    LoginNetMgr.Instance.ExpireLogin();
                    return;
                }
                if (entry != GateEntry.Entered)
                {
                    SetStatus(failed);
                    return;
                }
            }

            if (m_disposed)
                return;

            using var request = C2G_OpenMergeRequest.Create(autoReturn: false);
            request.PlayVersion = PlayVersion;
            request.PreviousBranch = m_branch ?? string.Empty;
            var (result, timedOut) = await m_client.CallWithDeadlineAsync(request, disconnectOnTimeout: m_openTimedOut);
            using var message = result;
            if (m_disposed)
                return;

            m_openTimedOut = timedOut;
            if (!m_client.IsStatusEnter || message is not G2C_OpenMergeResponse { ErrorCode: 0 } response)
            {
                SetStatus(failed);
                return;
            }

            if (response.Status == MergePlayStatus.VersionMismatch)
            {
                SetStatus(EMergeSessionStatus.UpdateRequired);
                return;
            }

            if (response.Status != MergePlayStatus.Success || string.IsNullOrWhiteSpace(response.Branch) ||
                response.Branch == m_branch || !TryReadSnapshot(response, out var confirmed))
            {
                SetStatus(failed);
                return;
            }

            var (needsReplay, latest) = m_ledger.Adopt(confirmed, response.Snapshot.ConfirmedSequence,
                response.Snapshot.Digest);
            NeedsReplay = needsReplay;
            // 每次打开玩法都用服务器时间重新对时，之后的指令时间从这里按本机单调时钟前进。
            m_clock.Anchor(response.ServerTime, latest);
            m_branch = response.Branch;
            m_commandTimedOut = false;
            if (recovering)
            {
                Status = EMergeSessionStatus.Ready;
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
            }
            else
            {
                SetStatus(EMergeSessionStatus.Ready);
            }
        }

        private bool TryReadSnapshot(G2C_OpenMergeResponse response, out MergeGame game)
        {
            game = null;
            var snapshot = response.Snapshot;
            if (response.PlayVersion != PlayVersion || snapshot?.State == null ||
                snapshot.ConfirmedSequence < m_ledger.ConfirmedSequence || snapshot.ConfirmedSequence > MergeGame.MaxSequence)
                return false;

            try
            {
                game = MergeGame.Restore(Rules, snapshot.State);
            }
            catch (InvalidDataException error)
            {
                DLogger.Error("服务器下发的二合快照无法读取：{0}", error.Message);
                return false;
            }
            return game.ComputeStateDigest(snapshot.ConfirmedSequence) == snapshot.Digest;
        }

        private void SetStatus(EMergeSessionStatus status)
        {
            if (m_disposed)
                return;

            Status = status;
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        private void OnConnectionClosed()
        {
            if (Status is EMergeSessionStatus.Ready or EMergeSessionStatus.AwaitingCommandRetry)
            {
                SetStatus(EMergeSessionStatus.Disconnected);
                if (!m_reconnecting)
                    RecoverConnection().Coroutine();
            }
        }

        private async FTask RecoverConnection()
        {
            m_reconnecting = true;
            try
            {
                while (!m_disposed && (Status is EMergeSessionStatus.Disconnected or EMergeSessionStatus.RecoveryFailed))
                {
                    await UniTask.Delay(GameClient.HeartBeatInterval, DelayType.Realtime);
                    if (!m_disposed && !m_sending)
                        await ResumeAsync();
                }
            }
            finally
            {
                m_reconnecting = false;
            }
        }

        public void Dispose()
        {
            m_disposed = true;
            m_ledger.ClearPending();
            GameEventHelper.RemoveEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
        }
    }
}
