using System;
using System.Collections.Generic;
using System.Net.Sockets;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;

namespace GameLogic
{
    internal enum OnlineMergeStatus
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
        private const long MaxSequence = long.MaxValue - (MergeSample.FirstLogicalTick - 1);
        private const long RpcTimeout = 8000;

        private readonly GameClient m_client;
        private readonly string m_playVersion = MergeSample.CreateGame().PlayVersion;
        private readonly Queue<(long Sequence, MergeCommand Command)> m_pending = new();
        private MergeGame m_confirmed;
        private MergeGame m_prediction;
        private string m_branch;
        private long m_confirmedSequence;
        private int m_inFlight;
        private bool m_sending;
        private bool m_disposed;

        public OnlineMergeBoardSession(GameClient client)
        {
            m_client = client;
            m_client.ConnectionClosed += OnConnectionClosed;
        }

        public OnlineMergeStatus Status { get; private set; }
        public bool HasPending => m_pending.Count > 0;
        public bool CanSubmit => !m_disposed && Status == OnlineMergeStatus.Ready &&
            m_client.IsStatusEnter && m_confirmedSequence < MaxSequence - m_pending.Count;
        public bool CanRetry => Status is OnlineMergeStatus.OpenFailed or OnlineMergeStatus.RecoveryFailed
            or OnlineMergeStatus.AwaitingCommandRetry;
        public IMergeBoardQuery Board => m_prediction?.Board;
        public event Action<MergeCompleted> ItemMerged;
        public event Action Changed;
        public event Action StateRestored;

        public void Open()
        {
            if (Status == OnlineMergeStatus.Idle)
                OpenAsync().Coroutine();
        }

        public void Retry()
        {
            if (m_disposed || !CanRetry)
                return;

            if (Status == OnlineMergeStatus.AwaitingCommandRetry && m_client.IsStatusEnter)
            {
                SetStatus(OnlineMergeStatus.Ready);
                SendPending().Coroutine();
                return;
            }

            OpenAsync().Coroutine();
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
                while (!m_disposed && Status == OnlineMergeStatus.Ready && HasPending)
                {
                    string branch = m_branch;
                    var (sequence, command) = m_pending.Peek();
                    using var request = C2G_MergeCommandRequest.Create(autoReturn: false);
                    request.PlayVersion = m_playVersion;
                    request.Branch = branch;
                    request.Sequence = sequence;
                    request.Source = command.Source;
                    request.Target = command.Target;
                    using var message = await Call(request);
                    if (m_disposed || Status != OnlineMergeStatus.Ready || branch != m_branch)
                        return;

                    if (message is not G2C_MergeCommandResponse { ErrorCode: 0 } response)
                    {
                        SetStatus(OnlineMergeStatus.AwaitingCommandRetry);
                        return;
                    }

                    if (response.Status == MergePlayStatus.VersionMismatch)
                    {
                        SetStatus(OnlineMergeStatus.UpdateRequired);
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
                        return;
                    }

                    if (response.Status != MergePlayStatus.Success || response.Sequence != sequence ||
                        response.Snapshot?.ConfirmedSequence != sequence)
                    {
                        SetStatus(OnlineMergeStatus.AwaitingCommandRetry);
                        return;
                    }

                    if (response.PlayVersion != m_playVersion)
                    {
                        SetStatus(OnlineMergeStatus.UpdateRequired);
                        return;
                    }

                    var confirmed = Copy(m_confirmed);
                    var rejection = confirmed.Submit(command, MergeSample.LogicalTickForSequence(sequence));
                    if (response.Rejection != (int)rejection || response.Snapshot.Digest != confirmed.ComputeStateDigest())
                    {
                        await OpenAsync();
                        return;
                    }

                    m_confirmed = confirmed;
                    m_confirmedSequence = sequence;
                    m_pending.Dequeue();
                    Changed?.Invoke();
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
            SetStatus(recovering ? OnlineMergeStatus.Recovering : OnlineMergeStatus.Opening);
            OnlineMergeStatus failed = recovering ? OnlineMergeStatus.RecoveryFailed : OnlineMergeStatus.OpenFailed;
            if (!m_client.IsStatusEnter && !await LoginNetMgr.Instance.AuthenticateGateAsync())
            {
                SetStatus(failed);
                return;
            }

            if (m_disposed)
                return;

            using var request = C2G_OpenMergeRequest.Create(autoReturn: false);
            request.PlayVersion = m_playVersion;
            request.PreviousBranch = m_branch ?? string.Empty;
            using var message = await Call(request);
            if (m_disposed)
                return;

            if (!m_client.IsStatusEnter || message is not G2C_OpenMergeResponse { ErrorCode: 0 } response)
            {
                SetStatus(failed);
                return;
            }

            if (response.Status == MergePlayStatus.VersionMismatch)
            {
                SetStatus(OnlineMergeStatus.UpdateRequired);
                return;
            }

            if (response.Status != MergePlayStatus.Success || string.IsNullOrWhiteSpace(response.Branch) ||
                response.Branch == m_branch || !TryReadSnapshot(response, out var confirmed))
            {
                SetStatus(failed);
                return;
            }

            var prediction = Copy(confirmed);
            prediction.ItemMerged += ForwardMerge;
            if (m_prediction != null)
                m_prediction.ItemMerged -= ForwardMerge;
            m_confirmed = confirmed;
            m_prediction = prediction;
            m_confirmedSequence = response.Snapshot.ConfirmedSequence;
            m_branch = response.Branch;
            m_pending.Clear();
            if (recovering)
            {
                Status = OnlineMergeStatus.Ready;
                StateRestored?.Invoke();
            }
            else
            {
                SetStatus(OnlineMergeStatus.Ready);
            }
        }

        private bool TryReadSnapshot(G2C_OpenMergeResponse response, out MergeGame game)
        {
            game = null;
            var snapshot = response.Snapshot;
            if (response.PlayVersion != m_playVersion || snapshot?.Cells == null ||
                snapshot.ConfirmedSequence < m_confirmedSequence || snapshot.ConfirmedSequence > MaxSequence ||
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
            return game.ComputeStateDigest() == snapshot.Digest;
        }

        private async FTask<IResponse> Call<T>(T request) where T : IRequest
        {
            // KCP 心跳正常时，Session.Call 本身也可能一直等单条 RPC。
            var timer = Client.TimerScheduler;
            var completion = FTask<IResponse>.Create();
            bool timedOut = false;
            m_inFlight++;
            long timerId = timer.OnceTimer(RpcTimeout, () =>
            {
                timedOut = true;
                // 保留一次原分支重发的机会。再次丢失时关闭连接并清理遗留 RPC。
                if (!m_disposed && m_inFlight > 1)
                    m_client.Disconnect();
                completion.SetResult(null);
            });
            Receive().Coroutine();
            return await completion;

            async FTask Receive()
            {
                IResponse response = null;
                try
                {
                    response = await m_client.Call(request);
                }
                catch (Exception error) when (error is ObjectDisposedException or SocketException)
                {
                    // 连接在 RPC 期间关闭，由调用方保留操作并等待重试。
                }

                m_inFlight--;
                if (timedOut)
                {
                    response?.Dispose();
                    return;
                }

                timer.Remove(timerId);
                completion.SetResult(response);
            }
        }

        private static MergeGame Copy(MergeGame game)
            => new MergeGame(MergeSample.Configuration, game.Board.Width, game.Board.Height, game.Board.Cells, game.Seed);

        private void SetStatus(OnlineMergeStatus status)
        {
            if (m_disposed)
                return;

            Status = status;
            Changed?.Invoke();
        }

        private void OnConnectionClosed()
        {
            if (Status is OnlineMergeStatus.Ready or OnlineMergeStatus.AwaitingCommandRetry)
                SetStatus(OnlineMergeStatus.RecoveryFailed);
        }

        private void ForwardMerge(MergeCompleted change) => ItemMerged?.Invoke(change);

        public void Dispose()
        {
            m_disposed = true;
            m_client.ConnectionClosed -= OnConnectionClosed;
            if (m_prediction != null)
                m_prediction.ItemMerged -= ForwardMerge;
        }
    }
}
