using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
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
        Disconnected,
        AwaitingCommandRetry,
        Recovering,
        RecoveryFailed,
        UpdateRequired
    }

    internal sealed class OnlineMergeBoardSession : IMergeBoardSession, IDisposable
    {
        private readonly GameClient m_client;
        private readonly MergeRules m_sample = MergeBoardTables.Rules;
        private string PlayVersion => m_sample.PlayVersion;
        private readonly Queue<(long Sequence, MergeCommand Command)> m_pending = new();
        private MergeGame m_confirmed;
        private MergeGame m_prediction;
        private string m_branch;
        private long m_confirmedSequence;
        private bool m_commandTimedOut;
        private bool m_openTimedOut;
        private bool m_discardPending;
        private bool m_sending;
        private bool m_reconnecting;
        private bool m_disposed;

        public OnlineMergeBoardSession(GameClient client)
        {
            m_client = client;
            GameEventHelper.AddEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
        }

        public EOnlineMergeStatus Status { get; private set; }
        public bool HasPending => m_pending.Count > 0;
        public int PendingCount => m_pending.Count;
        public bool NeedsReplay { get; private set; }
        public bool CanSubmit => !m_disposed && m_prediction != null && !m_discardPending &&
            (Status is EOnlineMergeStatus.Ready or EOnlineMergeStatus.Disconnected or EOnlineMergeStatus.Recovering
                or EOnlineMergeStatus.RecoveryFailed or EOnlineMergeStatus.AwaitingCommandRetry) &&
            m_confirmedSequence < m_sample.MaxSequence - m_pending.Count;
        public bool CanRetry => Status is EOnlineMergeStatus.OpenFailed or EOnlineMergeStatus.RecoveryFailed
            or EOnlineMergeStatus.AwaitingCommandRetry;
        public IMergeBoardQuery Board => m_prediction?.Board;

        public void Open()
        {
            if (Status == EOnlineMergeStatus.Idle)
                OpenAsync().Coroutine();
        }

        public async FTask<bool> OpenForLoginAsync()
        {
            if (Status == EOnlineMergeStatus.Idle)
                await OpenAsync();
            return Status == EOnlineMergeStatus.Ready;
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

            if (Status == EOnlineMergeStatus.OpenFailed)
                ResumeAsync().Coroutine();
            else if (!m_reconnecting)
                RecoverConnection().Coroutine();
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
            rejection = m_prediction.Submit(command, m_sample.LogicalTickForSequence(sequence));
            if (rejection == MergeRejection.None)
            {
                m_pending.Enqueue((sequence, command));
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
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
                while (!m_disposed && m_client.IsStatusEnter && Status == EOnlineMergeStatus.Ready && HasPending)
                {
                    string branch = m_branch;
                    var batch = m_pending.Take(m_prediction.Board.Cells.Count).ToArray();
                    long sequence = batch[^1].Sequence;
                    using var request = C2G_MergeCommandRequest.Create(autoReturn: false);
                    request.PlayVersion = PlayVersion;
                    request.Branch = branch;
                    foreach (var (number, command) in batch)
                    {
                        var item = CSMergeOperation.Create();
                        item.Sequence = number;
                        item.LogicalTime = m_sample.LogicalTickForSequence(number);
                        item.Kind = MergeCommandKind.Drag;
                        item.Drag = CSMergeDrag.Create();
                        item.Drag.Source = command.Source;
                        item.Drag.Target = command.Target;
                        request.Commands.Add(item);
                    }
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

                    // 有缺号时先取服务器快照，补交仍属于当前棋盘的指令。
                    if (response.Status is MergePlayStatus.BranchClosed or MergePlayStatus.SequenceGap)
                    {
                        await OpenAsync();
                        continue;
                    }

                    if (response.Status != MergePlayStatus.Success || response.Sequence != sequence ||
                        response.Snapshot?.ConfirmedSequence != sequence || response.Rejections.Count != batch.Length)
                    {
                        SetStatus(EOnlineMergeStatus.AwaitingCommandRetry);
                        return;
                    }

                    if (response.PlayVersion != PlayVersion)
                    {
                        SetStatus(EOnlineMergeStatus.UpdateRequired);
                        return;
                    }

                    var confirmed = Copy(m_confirmed);
                    bool matches = true;
                    for (int index = 0; index < batch.Length; index++)
                    {
                        var (number, command) = batch[index];
                        var rejection = confirmed.Submit(command, m_sample.LogicalTickForSequence(number));
                        matches &= response.Rejections[index] == (int)rejection;
                    }
                    if (!matches || response.Snapshot.Digest != confirmed.ComputeStateDigest(sequence))
                    {
                        m_discardPending = true;
                        await OpenAsync();
                        continue;
                    }

                    m_confirmed = confirmed;
                    m_confirmedSequence = sequence;
                    for (int index = 0; index < batch.Length; index++)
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
                if (!await LoginNetMgr.Instance.AuthenticateGateAsync(reconnecting: recovering))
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
            bool discardPending = m_discardPending || !MatchesPendingPrefix(sequence, response.Snapshot.Digest);
            NeedsReplay = discardPending && HasPending;
            if (discardPending)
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
                prediction.Submit(pending.Command, m_sample.LogicalTickForSequence(pending.Sequence));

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
            if (response.PlayVersion != PlayVersion || snapshot?.Cells == null ||
                snapshot.ConfirmedSequence < m_confirmedSequence || snapshot.ConfirmedSequence > m_sample.MaxSequence ||
                snapshot.Width <= 0 || snapshot.Height <= 0 ||
                (long)snapshot.Width * snapshot.Height != snapshot.Cells.Count)
                return false;

            var cells = snapshot.Cells.ToArray();
            if (cells.Any(cell => cell != 0 && !m_sample.Configuration.IsPiece(cell)))
                return false;

            game = new MergeGame(m_sample.Configuration, snapshot.Width, snapshot.Height, cells, snapshot.Seed);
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

                replay.Submit(pending.Command, m_sample.LogicalTickForSequence(pending.Sequence));
            }

            return replay.ComputeStateDigest(sequence) == digest;
        }

        private MergeGame Copy(MergeGame game)
            => new MergeGame(m_sample.Configuration, game.Board.Width, game.Board.Height, game.Board.Cells, game.Seed);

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
            {
                SetStatus(EOnlineMergeStatus.Disconnected);
                if (!m_reconnecting)
                    RecoverConnection().Coroutine();
            }
        }

        private async FTask RecoverConnection()
        {
            m_reconnecting = true;
            try
            {
                while (!m_disposed && (Status is EOnlineMergeStatus.Disconnected or EOnlineMergeStatus.RecoveryFailed))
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

        private void OnItemMerged(MergeCompleted change) =>
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardItemMerged(this, change);

        public void Dispose()
        {
            m_disposed = true;
            m_pending.Clear();
            GameEventHelper.RemoveEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
            if (m_prediction != null)
                m_prediction.ItemMerged -= OnItemMerged;
        }
    }
}
