using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DGame.SharedGameplay
{
    /// <summary>玩家玩法状态的只读查询。格子下标为 Y × 宽 + X，第 0 行在最上。</summary>
    public interface IMergeQuery
    {
        int Width { get; }
        int Height { get; }
        int Seed { get; }
        /// <summary>最近一次结算到的逻辑时间（Unix 秒）。</summary>
        long LogicalTime { get; }
        /// <summary>当前经营日，从 1 开始。</summary>
        int Day { get; }
        /// <summary>每格的棋子 ID，0 为没有棋子。</summary>
        IReadOnlyList<int> Cells { get; }
        IReadOnlyList<CellState> States { get; }
        int Stamina { get; }
        int Gold { get; }
        int Diamond { get; }
        /// <summary>体力自然恢复的计时起点（Unix 秒）。</summary>
        long StaminaAnchor { get; }
        /// <summary>临时奖励仓里的棋子 ID，按入仓顺序排列。</summary>
        IReadOnlyList<int> RewardDepot { get; }
    }

    /// <summary>每个玩法实例由宿主按顺序提交指令。</summary>
    public sealed class MergeGame
    {
        public const string RuleVersion = "r2";
        public const string CommandVersion = "p3";
        /// <summary>开局时的经营日；推进由订单与经营日玩法负责。</summary>
        public const int FirstDay = 1;
        public const long MaxSequence = long.MaxValue - 1;

        private MergeState _state;

        public MergeRules Rules { get; }
        /// <summary>当前状态。每条指令生效后换成新的实例，之前取到的引用不再变化，可以当作那一刻的快照。</summary>
        public IMergeQuery State => _state;
        public string PlayVersion => Rules.PlayVersion;

        private MergeGame(MergeRules rules, MergeState state)
        {
            Rules = rules;
            _state = state;
        }

        /// <summary>按初始棋盘表开局。<paramref name="openingTime"/> 是首条指令前的逻辑时间，也是体力恢复的起点。</summary>
        public static MergeGame Create(MergeRules rules, long openingTime)
        {
            if (rules == null)
                throw new ArgumentNullException(nameof(rules));

            var state = new MergeState(rules.Width, rules.Height)
            {
                Seed = rules.Seed,
                LogicalTime = openingTime,
                Day = FirstDay,
                Stamina = rules.Settings.InitialStamina,
                Gold = rules.Settings.InitialGold,
                Diamond = rules.Settings.InitialDiamond,
                StaminaAnchor = openingTime
            };
            for (int i = 0; i < state.Pieces.Length; i++)
            {
                var cell = rules.InitialBoard[i];
                // 已到解锁日的经营日遮罩开局即解开。
                bool unlocked = cell.State == CellState.DayMask && cell.UnlockDay <= state.Day;
                state.Put(i, cell.PieceId, unlocked ? rules.CellStates[cell.State].NextState ?? cell.State : cell.State);
            }

            return new MergeGame(rules, state);
        }

        /// <summary>从 <see cref="SaveState"/> 的结果恢复。数据与规则配置对不上时抛出 <see cref="InvalidDataException"/>。</summary>
        public static MergeGame Restore(MergeRules rules, byte[] saved)
        {
            if (rules == null)
                throw new ArgumentNullException(nameof(rules));
            if (saved == null)
                throw new InvalidDataException("The saved state is missing.");

            MergeState state;
            try
            {
                state = MergeState.Read(saved);
            }
            catch (Exception error) when (error is EndOfStreamException || error is OverflowException ||
                                          error is ArgumentException)
            {
                throw new InvalidDataException("The saved state is truncated or malformed.", error);
            }

            if (state.Width != rules.Width || state.Height != rules.Height)
                throw new InvalidDataException("The saved board does not match the configured size.");
            if (state.Stamina < 0 || state.Gold < 0 || state.Diamond < 0 || state.Day < FirstDay)
                throw new InvalidDataException("The saved resources are out of range.");
            for (int i = 0; i < state.Pieces.Length; i++)
            {
                bool empty = state.States[i] == CellState.Empty;
                if (!rules.CellStates.ContainsKey(state.States[i]) || empty != (state.Pieces[i] == 0) ||
                    (!empty && !rules.Pieces.ContainsKey(state.Pieces[i])))
                    throw new InvalidDataException($"The saved cell {i} is invalid.");
            }
            foreach (int piece in state.RewardDepot)
            {
                if (!rules.Pieces.ContainsKey(piece))
                    throw new InvalidDataException("The saved reward depot holds an unknown piece.");
            }

            return new MergeGame(rules, state);
        }

        public MergeGame Clone() => new MergeGame(Rules, _state.Clone());

        public byte[] SaveState() => _state.Write();

        /// <summary>摘要覆盖玩法版本、确认序号和全部玩法状态。</summary>
        public string ComputeStateDigest(long confirmedSequence)
        {
            using var buffer = new MemoryStream();
            using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(PlayVersion);
                writer.Write(confirmedSequence);
                writer.Write(_state.Write());
            }

            using var sha256 = SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(buffer.ToArray())).Replace("-", string.Empty);
        }

        /// <summary>把状态结算到给定逻辑时间后的只读结果，不改变当前状态。供界面显示体力和倒计时。</summary>
        public IMergeQuery Project(long logicalTime)
        {
            if (logicalTime <= _state.LogicalTime)
                return _state;

            var projected = _state.Clone();
            Settle(projected, logicalTime);
            return projected;
        }

        /// <param name="sequence">指令序号，和存档种子一起派生这条指令的随机流。</param>
        /// <param name="logicalTime">指令携带的逻辑时间（Unix 秒）。</param>
        public MergeOutcome Submit(MergeCommand command, long sequence, long logicalTime)
        {
            if (logicalTime < _state.LogicalTime)
                return new MergeOutcome(MergeRejection.LogicalTimeRegressed, null);

            // 在副本上结算和执行，被拒绝时原状态（含时间结算）保持不变。
            var working = _state.Clone();
            Settle(working, logicalTime);
            var events = new List<MergeEvent>();
            // 这条指令里需要随机的规则（合成后掉落、掉落袋抽取）都从这一条流取数。
            var random = MergeRandom.ForCommand(working.Seed, sequence);
            var rejection = command.Kind switch
            {
                MergeCommandType.Drag => Drag(working, command.A, command.B, events, ref random),
                _ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "Unknown command kind.")
            };
            if (rejection != MergeRejection.None)
                return new MergeOutcome(rejection, null);

            _state = working;
            return new MergeOutcome(MergeRejection.None, events.ToArray());
        }

        /// <summary>
        /// 指令执行前的时间结算，顺序固定：体力恢复 → 发射器充能 → 气泡到期。
        /// 每一步只依赖状态里的计时起点和目标时间，分几次结算到同一时间结果相同。
        /// </summary>
        private void Settle(MergeState state, long logicalTime)
        {
            state.LogicalTime = logicalTime;
        }

        private MergeRejection Drag(MergeState state, int source, int target, List<MergeEvent> events,
            ref MergeRandom random)
        {
            int count = state.Pieces.Length;
            if ((uint)source >= (uint)count || (uint)target >= (uint)count)
                return MergeRejection.CellOutOfBounds;
            if (source == target)
                return MergeRejection.SameCell;
            if (state.Pieces[source] == 0)
                return MergeRejection.EmptySource;

            // 每种格子状态允许的操作读格子状态表。
            var from = Rules.CellStates[state.States[source]];
            var to = Rules.CellStates[state.States[target]];
            if (!from.CanDrag || !from.CanMove)
                return MergeRejection.SourceLocked;
            if (!to.CanTarget)
                return MergeRejection.TargetLocked;

            // 判定顺序：移动 → 合成 → 交换。
            int moving = state.Pieces[source];
            int resting = state.Pieces[target];
            if (resting == 0)
            {
                state.Put(target, moving, state.States[source]);
                state.Put(source, 0, CellState.Empty);
                events.Add(new MergeEvent(MergeEventKind.PieceMoved, source, target, moving, 0));
                return MergeRejection.None;
            }

            var piece = Rules.Pieces[moving];
            var other = Rules.Pieces[resting];
            if (from.CanMerge && to.CanMerge && piece.MergeResultId != 0 && piece.ChainId == other.ChainId &&
                piece.Level == other.Level)
            {
                Merge(state, source, target, piece.MergeResultId, to, events);
                return MergeRejection.None;
            }

            if (!to.CanMove)
                return to.CanMerge ? MergeRejection.CannotMerge : MergeRejection.TargetLocked;

            var sourceState = state.States[source];
            state.Put(source, resting, state.States[target]);
            state.Put(target, moving, sourceState);
            events.Add(new MergeEvent(MergeEventKind.PiecesSwapped, source, target, moving, resting));
            return MergeRejection.None;
        }

        private void Merge(MergeState state, int source, int target, int result, MergeCellStateRule targetRule,
            List<MergeEvent> events)
        {
            state.Put(source, 0, CellState.Empty);
            state.Pieces[target] = result;
            events.Add(new MergeEvent(MergeEventKind.PiecesMerged, source, target, result, 0));
            // 半遮罩格被同 ID 棋子合成后转为普通格。
            if (targetRule.NextState is CellState revealed)
                ChangeState(state, target, revealed, target, events);

            // 目标格四邻按上、左、右、下的固定顺序解开普通遮罩和奖励遮罩。
            int x = target % state.Width;
            if (target >= state.Width)
                Unmask(state, target - state.Width, target, events);
            if (x > 0)
                Unmask(state, target - 1, target, events);
            if (x < state.Width - 1)
                Unmask(state, target + 1, target, events);
            if (target + state.Width < state.Pieces.Length)
                Unmask(state, target + state.Width, target, events);
        }

        private void Unmask(MergeState state, int cell, int cause, List<MergeEvent> events)
        {
            var masked = state.States[cell];
            if (masked != CellState.NormalMask && masked != CellState.RewardMask)
                return;

            ChangeState(state, cell, Rules.CellStates[masked].NextState ?? masked, cause, events);
            if (masked != CellState.RewardMask)
                return;

            // 奖励遮罩的奖励取初始棋盘表：资源直接入账，棋子一律进临时奖励仓。
            foreach (var reward in Rules.InitialBoard[cell].Rewards)
            {
                if (reward.Type == RewardType.Piece)
                {
                    for (int i = 0; i < reward.Count; i++)
                        state.RewardDepot.Add(reward.PieceId);
                    events.Add(new MergeEvent(MergeEventKind.RewardStored, cell, -1, reward.PieceId, reward.Count));
                }
                else
                {
                    GainResource(state, reward.Type, reward.Count, cell, events);
                }
            }
        }

        private static void ChangeState(MergeState state, int cell, CellState next, int cause, List<MergeEvent> events)
        {
            if (state.States[cell] == next)
                return;

            state.States[cell] = next;
            events.Add(new MergeEvent(MergeEventKind.CellStateChanged, cause, cell, 0, (int)next));
        }

        /// <summary>奖励带来的体力可以超过上限。</summary>
        private static void GainResource(MergeState state, RewardType type, int amount, int source, List<MergeEvent> events)
        {
            switch (type)
            {
                case RewardType.Stamina:
                    state.Stamina = checked(state.Stamina + amount);
                    break;
                case RewardType.Gold:
                    state.Gold = checked(state.Gold + amount);
                    break;
                case RewardType.Diamond:
                    state.Diamond = checked(state.Diamond + amount);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Not a resource.");
            }

            events.Add(new MergeEvent(MergeEventKind.ResourceChanged, source, -1, (int)type, amount));
        }
    }
}
