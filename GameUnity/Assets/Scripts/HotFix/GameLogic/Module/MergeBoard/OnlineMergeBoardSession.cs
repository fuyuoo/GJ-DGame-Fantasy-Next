using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    internal sealed class OnlineMergeBoardSession : IMergeBoardSession, IDisposable
    {
        // 与 GM 面板的入口（GmCmdHandler）用同一个编译条件：Editor 和开发包本地照常预测 GM 指令，
        // 服务器不在开发环境时会拒绝，重放对不上，按数据不一致恢复快照；正式包直接拒绝。
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private const bool ALLOW_GM = true;
#else
        private const bool ALLOW_GM = false;
#endif
        private readonly GameClient m_client;
        private readonly MergeClock m_clock = new();
        private string PlayVersion => Rules.PlayVersion;
        // 待确认的原始指令：序号、提交时的逻辑时间和参数，重发时原样带上。
        private readonly Queue<(long Sequence, long Time, MergeCommand Command)> m_pending = new();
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

        public MergeRules Rules { get; } = MergeBoardTables.Rules;
        public EMergeSessionStatus Status { get; private set; }
        public bool HasPending => m_pending.Count > 0;
        public int PendingCount => m_pending.Count;
        public bool? NeedsReplay { get; private set; } = false;
        public string Notice => null;
        public bool CanSubmit => !m_disposed && m_prediction != null && !m_discardPending &&
            (Status is EMergeSessionStatus.Ready or EMergeSessionStatus.Disconnected or EMergeSessionStatus.Recovering
                or EMergeSessionStatus.RecoveryFailed or EMergeSessionStatus.AwaitingCommandRetry) &&
            m_confirmedSequence < MergeGame.MaxSequence - m_pending.Count;
        public bool CanRetry => Status is EMergeSessionStatus.OpenFailed or EMergeSessionStatus.RecoveryFailed
            or EMergeSessionStatus.AwaitingCommandRetry;
        public IMergeQuery State => m_prediction?.State;

        public IMergeQuery Project() => m_prediction?.Project(m_clock.Now);

        public void Open()
        {
            if (Status == EMergeSessionStatus.Idle)
                OpenAsync().Coroutine();
        }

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

            long sequence = m_confirmedSequence + m_pending.Count + 1;
            long time = m_clock.Now;
            var outcome = m_prediction.Submit(command, sequence, time, ALLOW_GM);
            rejection = outcome.Rejection;
            if (outcome.Accepted)
            {
                m_pending.Enqueue((sequence, time, command));
                var events = GameEvent.Get<IMergeBoardEvent>();
                events.OnMergeBoardCommitted(this, new MergeCommitted(command, outcome.Events, m_prediction.State));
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
                while (!m_disposed && m_client.IsStatusEnter && Status == EMergeSessionStatus.Ready && HasPending)
                {
                    string branch = m_branch;
                    var batch = m_pending.Take(MergeGame.MaxCommandsPerBatch).ToArray();
                    long sequence = batch[^1].Sequence;
                    using var request = C2G_MergeCommandRequest.Create(autoReturn: false);
                    request.PlayVersion = PlayVersion;
                    request.Branch = branch;
                    foreach (var (number, time, command) in batch)
                    {
                        var item = CSMergeOperation.Create();
                        item.Sequence = number;
                        item.LogicalTime = time;
                        // 共享规则的指令类型取值与协议的 MergeCommandKind 相同；每种参数形状对应一个参数消息。
                        item.Kind = (MergeCommandKind)command.Kind;
                        var shape = MergeCommand.ShapeOf(command.Kind);
                        switch (shape)
                        {
                            case MergeCommandShape.None:
                                break;
                            case MergeCommandShape.Cell:
                                item.Cell = CSMergeCell.Create();
                                item.Cell.Cell = command.A;
                                break;
                            case MergeCommandShape.Drag:
                                item.Drag = CSMergeDrag.Create();
                                item.Drag.Source = command.A;
                                item.Drag.Target = command.B;
                                break;
                            case MergeCommandShape.TakeFromBag:
                                item.TakeFromBag = CSMergeTakeFromBag.Create();
                                item.TakeFromBag.BagIndex = command.A;
                                item.TakeFromBag.Target = command.B;
                                break;
                            case MergeCommandShape.ClaimReward:
                                item.ClaimReward = CSMergeClaimReward.Create();
                                item.ClaimReward.PieceId = command.A;
                                break;
                            case MergeCommandShape.GmPutPiece:
                                item.Gm = CSMergeGm.Create();
                                item.Gm.Cell = command.A;
                                item.Gm.PieceId = command.B;
                                item.Gm.BubbleSeconds = command.C;
                                break;
                            case MergeCommandShape.GmStoreReward:
                                item.Gm = CSMergeGm.Create();
                                item.Gm.PieceId = command.A;
                                break;
                            case MergeCommandShape.DeliverOrder:
                                item.DeliverOrder = CSMergeDeliverOrder.Create();
                                item.DeliverOrder.OrderId = command.A;
                                break;
                            default:
                                throw new ArgumentOutOfRangeException(nameof(shape), shape, "未知的参数形状");
                        }
                        request.Commands.Add(item);
                    }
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

                    // 服务端因逻辑时间倒退或超前拒绝时，这里的重放结果对不上，同样按数据不一致恢复快照。
                    var confirmed = m_confirmed.Clone();
                    bool matches = true;
                    for (int index = 0; index < batch.Length; index++)
                    {
                        var (number, time, command) = batch[index];
                        var rejection = confirmed.Submit(command, number, time, ALLOW_GM).Rejection;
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
            SetStatus(recovering ? EMergeSessionStatus.Recovering : EMergeSessionStatus.Opening);
            EMergeSessionStatus failed = recovering ? EMergeSessionStatus.RecoveryFailed : EMergeSessionStatus.OpenFailed;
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
                SetStatus(EMergeSessionStatus.UpdateRequired);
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

            var prediction = confirmed.Clone();
            long latest = confirmed.State.LogicalTime;
            foreach (var pending in m_pending)
            {
                prediction.Submit(pending.Command, pending.Sequence, pending.Time, ALLOW_GM);
                latest = pending.Time;
            }

            // 每次打开玩法都用服务器时间重新对时，之后的指令时间从这里按本机单调时钟前进。
            m_clock.Anchor(response.ServerTime, latest);
            m_confirmed = confirmed;
            m_prediction = prediction;
            m_confirmedSequence = sequence;
            m_branch = response.Branch;
            m_discardPending = false;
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
                snapshot.ConfirmedSequence < m_confirmedSequence || snapshot.ConfirmedSequence > MergeGame.MaxSequence)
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

        private bool MatchesPendingPrefix(long sequence, string digest)
        {
            if (m_confirmed == null || sequence > m_confirmedSequence + m_pending.Count)
                return false;

            var replay = m_confirmed.Clone();
            foreach (var pending in m_pending)
            {
                if (pending.Sequence > sequence)
                    break;

                replay.Submit(pending.Command, pending.Sequence, pending.Time, ALLOW_GM);
            }

            return replay.ComputeStateDigest(sequence) == digest;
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
            m_pending.Clear();
            GameEventHelper.RemoveEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
        }
    }
}
