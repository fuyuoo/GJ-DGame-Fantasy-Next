using System;
using System.Collections.Generic;
using DGame;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    internal enum EOnlineMergeStatus
    {
        Idle,
        Opening,
        OpenFailed,
        Ready,
        AwaitingCommandRetry,
        Recovering,
        RecoveryFailed,
        UpdateRequired
    }

    internal sealed class OnlineMergeBoardSession : IMergeBoardSession, IDisposable
    {
        private const long MAX_SEQUENCE = long.MaxValue - (MergeSample.FirstLogicalTick - 1);

        private readonly GameClient m_client;
        private readonly string m_playVersion = MergeSample.CreateGame().PlayVersion;
        private readonly Queue<(long Sequence, MergeCommand Command)> m_pending = new();
        private MergeGame m_confirmed;
        private MergeGame m_prediction;
        private string m_branch;
        private long m_confirmedSequence;
        private bool m_commandTimedOut;
        private bool m_openTimedOut;
        private bool m_discardPending;
        private bool m_sending;
        private bool m_disposed;

        public OnlineMergeBoardSession(GameClient client)
        {
            m_client = client;
            GameEventHelper.AddEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
        }

        public EOnlineMergeStatus Status { get; private set; }
        public bool HasPending => m_pending.Count > 0;
        public bool CanSubmit => !m_disposed && Status == EOnlineMergeStatus.Ready &&
            m_client.IsStatusEnter && m_confirmedSequence < MAX_SEQUENCE - m_pending.Count;
        public bool CanRetry => Status is EOnlineMergeStatus.OpenFailed or EOnlineMergeStatus.RecoveryFailed
            or EOnlineMergeStatus.AwaitingCommandRetry;
        public IMergeBoardQuery Board => m_prediction?.Board;

        public void Open()
        {
            if (Status == EOnlineMergeStatus.Idle)
                OpenAsync().Coroutine();
        }

        public void Retry()
        {
            if (m_disposed || !CanRetry)
                return;

            if (Status == EOnlineMergeStatus.AwaitingCommandRetry && m_client.IsStatusEnter)
            {
                SetStatus(EOnlineMergeStatus.Ready);
                SendPending().Coroutine();
                return;
            }

            ResumeAsync().Coroutine();
        }

        private async FTask ResumeAsync()
        {
            await OpenAsync();
            if (Status == EOnlineMergeStatus.Ready)
                await SendPending();
        }

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            rejection = default;
            if (!CanSubmit)
                return false;

            long sequence = m_confirmedSequence + m_pending.Count + 1;
            m_pending.Enqueue((sequence, command));
            rejection = m_prediction.Submit(command, MergeSample.LogicalTickForSequence(sequence));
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
                while (!m_disposed && Status == EOnlineMergeStatus.Ready && HasPending)
                {
                    string branch = m_branch;
                    var (sequence, command) = m_pending.Peek();
                    using var request = C2G_MergeCommandRequest.Create(autoReturn: false);
                    request.PlayVersion = m_playVersion;
                    request.Branch = branch;
                    request.Sequence = sequence;
                    request.Source = command.Source;
                    request.Target = command.Target;
                    var (result, timedOut) = await m_client.CallWithDeadlineAsync(request,
                        disconnectOnTimeout: m_commandTimedOut);
                    using var message = result;
                    if (m_disposed || Status != EOnlineMergeStatus.Ready || branch != m_branch)
                        return;

                    m_commandTimedOut = timedOut;
                    if (message is not G2C_MergeCommandResponse { ErrorCode: 0 } response)
                    {
                        SetStatus(EOnlineMergeStatus.AwaitingCommandRetry);
                        return;
                    }

                    if (response.Status == MergePlayStatus.VersionMismatch)
                    {
                        SetStatus(EOnlineMergeStatus.UpdateRequired);
                        return;
                    }

                    if (response.Status == MergePlayStatus.NotAuthenticated)
                    {
                        m_client.Disconnect();
                        return;
                    }

                    // 一次只发送队首指令。服务端若缺更早的序号，本地已无对应待发记录。
                    if (response.Status == MergePlayStatus.BranchClosed ||
                        (response.Status == MergePlayStatus.SequenceGap && response.ExpectedSequence != sequence))
                    {
                        await OpenAsync();
                        continue;
                    }

                    if (response.Status != MergePlayStatus.Success || response.Sequence != sequence ||
                        response.Snapshot?.ConfirmedSequence != sequence)
                    {
                        SetStatus(EOnlineMergeStatus.AwaitingCommandRetry);
                        return;
                    }

                    if (response.PlayVersion != m_playVersion)
                    {
                        SetStatus(EOnlineMergeStatus.UpdateRequired);
                        return;
                    }

                    var confirmed = Copy(m_confirmed);
                    var rejection = confirmed.Submit(command, MergeSample.LogicalTickForSequence(sequence));
                    if (response.Rejection != (int)rejection ||
                        response.Snapshot.Digest != confirmed.ComputeStateDigest(sequence))
                    {
                        m_discardPending = true;
                        await OpenAsync();
                        continue;
                    }

                    m_confirmed = confirmed;
                    m_confirmedSequence = sequence;
                    m_pending.Dequeue();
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
            SetStatus(recovering ? EOnlineMergeStatus.Recovering : EOnlineMergeStatus.Opening);
            EOnlineMergeStatus failed = recovering ? EOnlineMergeStatus.RecoveryFailed : EOnlineMergeStatus.OpenFailed;
            if (!m_client.IsStatusEnter)
            {
                m_commandTimedOut = false;
                m_openTimedOut = false;
                if (!await LoginNetMgr.Instance.AuthenticateGateAsync())
                {
                    SetStatus(failed);
                    return;
                }
            }

            if (m_disposed)
                return;

            using var request = C2G_OpenMergeRequest.Create(autoReturn: false);
            request.PlayVersion = m_playVersion;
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
                SetStatus(EOnlineMergeStatus.UpdateRequired);
                return;
            }

            if (response.Status != MergePlayStatus.Success || string.IsNullOrWhiteSpace(response.Branch) ||
                response.Branch == m_branch || !TryReadSnapshot(response, out var confirmed))
            {
                SetStatus(failed);
                return;
            }

            long sequence = response.Snapshot.ConfirmedSequence;
            if (m_discardPending || !MatchesPendingPrefix(sequence, response.Snapshot.Digest))
            {
                m_pending.Clear();
            }
            else
            {
                while (m_pending.Count > 0 && m_pending.Peek().Sequence <= sequence)
                    m_pending.Dequeue();
            }

            var prediction = Copy(confirmed);
            foreach (var pending in m_pending)
                prediction.Submit(pending.Command, MergeSample.LogicalTickForSequence(pending.Sequence));

            prediction.ItemMerged += OnItemMerged;
            if (m_prediction != null)
                m_prediction.ItemMerged -= OnItemMerged;
            m_confirmed = confirmed;
            m_prediction = prediction;
            m_confirmedSequence = sequence;
            m_branch = response.Branch;
            m_discardPending = false;
            m_commandTimedOut = false;
            if (recovering)
            {
                Status = EOnlineMergeStatus.Ready;
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
            }
            else
            {
                SetStatus(EOnlineMergeStatus.Ready);
            }
        }

        private bool TryReadSnapshot(G2C_OpenMergeResponse response, out MergeGame game)
        {
            game = null;
            var snapshot = response.Snapshot;
            if (response.PlayVersion != m_playVersion || snapshot?.Cells == null ||
                snapshot.ConfirmedSequence < m_confirmedSequence || snapshot.ConfirmedSequence > MAX_SEQUENCE ||
                snapshot.Width <= 0 || snapshot.Height <= 0 ||
                (long)snapshot.Width * snapshot.Height != snapshot.Cells.Count)
                return false;

            var cells = new MergeItem[snapshot.Cells.Count];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = (MergeItem)snapshot.Cells[i];
                if (cells[i] < MergeItem.Empty || cells[i] > MergeItem.B)
                    return false;
            }

            game = new MergeGame(MergeSample.Configuration, snapshot.Width, snapshot.Height, cells, snapshot.Seed);
            return game.ComputeStateDigest(snapshot.ConfirmedSequence) == snapshot.Digest;
        }

        private bool MatchesPendingPrefix(long sequence, string digest)
        {
            if (m_confirmed == null || sequence > m_confirmedSequence + m_pending.Count)
                return false;

            var replay = Copy(m_confirmed);
            foreach (var pending in m_pending)
            {
                if (pending.Sequence > sequence)
                    break;

                replay.Submit(pending.Command, MergeSample.LogicalTickForSequence(pending.Sequence));
            }

            return replay.ComputeStateDigest(sequence) == digest;
        }

        private static MergeGame Copy(MergeGame game)
            => new MergeGame(MergeSample.Configuration, game.Board.Width, game.Board.Height, game.Board.Cells, game.Seed);

        private void SetStatus(EOnlineMergeStatus status)
        {
            if (m_disposed)
                return;

            Status = status;
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        private void OnConnectionClosed()
        {
            if (Status is EOnlineMergeStatus.Ready or EOnlineMergeStatus.AwaitingCommandRetry)
                SetStatus(EOnlineMergeStatus.RecoveryFailed);
        }

        private void OnItemMerged(MergeCompleted change) =>
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardItemMerged(this, change);

        public void Dispose()
        {
            m_disposed = true;
            GameEventHelper.RemoveEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
            if (m_prediction != null)
                m_prediction.ItemMerged -= OnItemMerged;
        }
    }
}
