using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>一条待确认指令：序号、提交时的逻辑时间和原始参数，重发时原样带上。</summary>
    internal readonly struct MergePendingCommand
    {
        public long Sequence { get; }
        public long Time { get; }
        public MergeCommand Command { get; }

        public MergePendingCommand(long sequence, long time, MergeCommand command)
        {
            Sequence = sequence;
            Time = time;
            Command = command;
        }

        public void Deconstruct(out long sequence, out long time, out MergeCommand command) =>
            (sequence, time, command) = (Sequence, Time, Command);
    }

    /// <summary>某一刻的积压：服务器已确认的状态与确认点，和之后还没确认的指令。内容不再变化，可以交给后台线程写到本机。</summary>
    internal sealed class MergeBacklog
    {
        public MergeGame Confirmed { get; }
        public long Sequence { get; }
        public string Digest { get; }
        /// <summary>序号从 <see cref="Sequence"/> + 1 起连续。</summary>
        public MergePendingCommand[] Pending { get; }

        public MergeBacklog(MergeGame confirmed, long sequence, string digest, MergePendingCommand[] pending)
        {
            Confirmed = confirmed;
            Sequence = sequence;
            Digest = digest;
            Pending = pending;
        }
    }

    /// <summary>
    /// 确认账本：联机会话里只依赖共享核心的确认逻辑。记着服务器已确认的状态与序号、本地待确认的指令和由它们推出的预测；
    /// 用服务器的逐条拒绝码与快照摘要核对一批确认，握手快照到来时核对已确认前缀，决定保留或丢弃积压。
    /// 收发、状态切换、对时、重连和报文本身的校验归会话。
    /// </summary>
    internal sealed class MergeConfirmationLedger
    {
        private readonly bool m_allowGm;
        private readonly Queue<MergePendingCommand> m_pending = new();
        private MergeGame m_confirmed;
        private MergeGame m_prediction;
        // 一批确认与本地重放对不上，或服务器永久拒绝：到下一次握手前不再提交，握手时一律丢弃积压。
        private bool m_diverged;

        /// <param name="allowGm">本地预测与重放是否接受 GM 指令，与会话的 GM 入口同一个条件。</param>
        public MergeConfirmationLedger(bool allowGm)
        {
            m_allowGm = allowGm;
        }

        public long ConfirmedSequence { get; private set; }
        /// <summary>服务器给出的、已确认状态的摘要；还没有已确认状态时为空。</summary>
        public string ConfirmedDigest { get; private set; }
        public int PendingCount => m_pending.Count;
        /// <summary>现在的积压，没有待确认指令时为空。已确认状态只换不改，这里不复制。</summary>
        public MergeBacklog Backlog => m_pending.Count == 0 ? null
            : new MergeBacklog(m_confirmed, ConfirmedSequence, ConfirmedDigest, m_pending.ToArray());
        /// <summary>预测状态：已确认状态加全部待确认指令；还没有已确认状态时为空。</summary>
        public IMergeQuery State => m_prediction?.State;

        /// <summary>与账本有关的提交条件：有已确认状态、没有待丢弃的分歧、下一个序号不超上限。</summary>
        public bool CanSubmit => m_prediction != null && !m_diverged &&
            ConfirmedSequence < MergeGame.MaxSequence - m_pending.Count;

        public IMergeQuery Project(long logicalTime) => m_prediction?.Project(logicalTime);

        /// <summary>按“已确认序号 + 待确认数 + 1”分配序号并预测；接受的指令进入待确认。调用前先查 <see cref="CanSubmit"/>。</summary>
        public MergeOutcome Submit(MergeCommand command, long logicalTime)
        {
            long sequence = ConfirmedSequence + m_pending.Count + 1;
            var outcome = m_prediction.Submit(command, sequence, logicalTime, m_allowGm);
            if (outcome.Accepted)
                m_pending.Enqueue(new MergePendingCommand(sequence, logicalTime, command));
            return outcome;
        }

        /// <summary>
        /// 从最早的待确认指令起取一批，至多 <see cref="MergeGame.MaxCommandsPerBatch"/> 条，带笔迹的至多
        /// <see cref="ScheduleInk.MaxPerBatch"/> 条，再遇到带笔迹的就截断留给下一批；不出队。
        /// </summary>
        public MergePendingCommand[] TakeBatch()
        {
            var batch = new List<MergePendingCommand>();
            int inked = 0;
            foreach (var item in m_pending)
            {
                if (batch.Count == MergeGame.MaxCommandsPerBatch ||
                    item.Command.Ink != null && ++inked > ScheduleInk.MaxPerBatch)
                    break;
                batch.Add(item);
            }
            return batch.ToArray();
        }

        /// <summary>
        /// 用服务器对最早 <c>rejections.Count</c> 条待确认指令的确认推进：在已确认状态上按原序号、原时间重放，
        /// 逐条拒绝码和最后一条之后的状态摘要都一致时出队并推进已确认序号，返回 true；
        /// 否则记为分歧、什么都不推进，返回 false，由会话重新握手。
        /// 调用方保证 <paramref name="rejections"/> 与最近一次 <see cref="TakeBatch"/> 等长且非空（会话收报文时已校验条数）。
        /// </summary>
        public bool Confirm(IReadOnlyList<int> rejections, string digest)
        {
            var batch = m_pending.Take(rejections.Count).ToArray();
            var confirmed = m_confirmed.Clone();
            bool matches = true;
            for (int index = 0; index < batch.Length; index++)
            {
                var (number, time, command) = batch[index];
                matches &= rejections[index] == (int)confirmed.Submit(command, number, time, m_allowGm).Rejection;
            }
            long sequence = batch[^1].Sequence;
            if (!matches || digest != confirmed.ComputeStateDigest(sequence))
            {
                m_diverged = true;
                return false;
            }

            m_confirmed = confirmed;
            ConfirmedSequence = sequence;
            ConfirmedDigest = digest;
            for (int index = 0; index < rejections.Count; index++)
                m_pending.Dequeue();
            return true;
        }

        /// <summary>服务器永久拒绝了积压（指令不支持、序号不合法），重发也不会成功：按分歧处理，下一次握手时丢弃全部积压。</summary>
        public void Abandon() => m_diverged = true;

        /// <summary>登录后第一次握手前，换上本机存下的积压；接着用 <see cref="Adopt"/> 核对，和局内重连是同一套判断。</summary>
        public void Resume(MergeBacklog backlog)
        {
            m_confirmed = backlog.Confirmed;
            ConfirmedSequence = backlog.Sequence;
            ConfirmedDigest = backlog.Digest;
            m_pending.Clear();
            foreach (var item in backlog.Pending)
                m_pending.Enqueue(item);
        }

        /// <summary>
        /// 采用握手时服务器下发的快照（会话已校验版本、序号范围与自身摘要）。已确认前缀一致时保留序号更大的积压，
        /// 首次打开、分歧之后、前缀对不上或快照超前于待确认时丢弃全部积压；再在快照上重放余下积压得到预测。
        /// </summary>
        /// <returns>
        /// 玩法状态是否被快照整体替换（没有接上原来的预测），是否丢弃了积压（需要玩家重做），
        /// 以及快照与余下积压里最晚的逻辑时间（会话从这里对时）。
        /// </returns>
        public (bool Replaced, bool NeedsReplay, long LatestTime) Adopt(MergeGame snapshot, long sequence, string digest)
        {
            bool discard = m_diverged || !MatchesPendingPrefix(sequence, digest);
            bool needsReplay = discard && m_pending.Count > 0;
            if (discard)
            {
                m_pending.Clear();
            }
            else
            {
                while (m_pending.Count > 0 && m_pending.Peek().Sequence <= sequence)
                    m_pending.Dequeue();
            }

            var prediction = snapshot.Clone();
            long latest = snapshot.State.LogicalTime;
            foreach (var (number, time, command) in m_pending)
            {
                prediction.Submit(command, number, time, m_allowGm);
                latest = time;
            }

            m_confirmed = snapshot;
            m_prediction = prediction;
            ConfirmedSequence = sequence;
            ConfirmedDigest = digest;
            m_diverged = false;
            return (discard, needsReplay, latest);
        }

        /// <summary>
        /// 服务器关闭了旧分支，最终确认到 <paramref name="sequence"/>、摘要为 <paramref name="digest"/>，之后不再有快照：
        /// 本地重放对得上时推进到那里（丢了回包的最后几批算已确认），余下的积压不会再结算，全部丢弃，预测退回已确认状态；
        /// 对不上时停在本地原来的已确认状态，重新登录后以服务器进度为准。
        /// </summary>
        /// <returns>丢弃了积压，需要玩家重做。</returns>
        public bool Close(long sequence, string digest)
        {
            if (MatchesPendingPrefix(sequence, digest))
            {
                var confirmed = m_confirmed.Clone();
                while (m_pending.Count > 0 && m_pending.Peek().Sequence <= sequence)
                {
                    var (number, time, command) = m_pending.Dequeue();
                    confirmed.Submit(command, number, time, m_allowGm);
                }
                m_confirmed = confirmed;
                ConfirmedSequence = sequence;
                ConfirmedDigest = digest;
            }

            bool lost = m_pending.Count > 0;
            m_pending.Clear();
            if (lost)
                m_prediction = m_confirmed.Clone();
            return lost;
        }

        /// <summary>丢弃全部待确认指令（会话释放、授权被拒时）。</summary>
        public void ClearPending() => m_pending.Clear();

        private bool MatchesPendingPrefix(long sequence, string digest)
        {
            if (m_confirmed == null || sequence > ConfirmedSequence + m_pending.Count)
                return false;

            var replay = m_confirmed.Clone();
            foreach (var (number, time, command) in m_pending)
            {
                if (number > sequence)
                    break;

                replay.Submit(command, number, time, m_allowGm);
            }

            return replay.ComputeStateDigest(sequence) == digest;
        }
    }
}
