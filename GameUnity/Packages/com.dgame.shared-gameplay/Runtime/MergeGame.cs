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
        /// <summary>体力自然恢复的计时起点（Unix 秒）。体力低于上限时，下一点在起点加恢复间隔时到账。</summary>
        long StaminaAnchor { get; }
        /// <summary>临时奖励仓里的棋子 ID，按入仓顺序排列。</summary>
        IReadOnlyList<int> RewardDepot { get; }
        /// <summary>已成功释放气泡的次数，决定下一次释放取价格序列的第几项。</summary>
        int BubbleReleaseCount { get; }
        /// <summary>已成功跳过充能的次数，决定下一次跳过取价格序列的第几项。</summary>
        int SkipChargeCount { get; }
        /// <summary>普通背包已解锁的格数。</summary>
        int BackpackCapacity { get; }
        /// <summary>普通背包里的棋子 ID，按入包顺序排列，取出后前移。</summary>
        IReadOnlyList<int> Backpack { get; }
        /// <summary>最近一次出售或删除的棋子，可以撤销；0 为没有。只会被新的出售或删除覆盖。</summary>
        int UndoPiece { get; }
        /// <summary>被处置棋子原来所在的格子。</summary>
        int UndoCell { get; }
        /// <summary>撤销要扣回的金币；删除为 0。</summary>
        int UndoGold { get; }
        /// <summary>当天订单是否已完成，顺序同日奖励表当天的订单序列。</summary>
        IReadOnlyList<bool> OrderDone { get; }
        /// <summary>当天订单全部完成、可以领取日奖励；最后一个配置日始终为 false。</summary>
        bool DayRewardReady { get; }
        /// <summary>气泡格的到期时间（Unix 秒）；不是气泡格为 0。</summary>
        long BubbleEndTime(int cell);
        /// <summary>发射器每一层次数都用完时，最早恢复的那一层的恢复时间（Unix 秒）；还有可用次数或不是发射器为 0。</summary>
        long ChargeEndTime(int cell);
    }

    /// <summary>订单进度，由 <see cref="MergeGame.OrderProgress"/> 给出。</summary>
    public readonly struct MergeOrderProgress
    {
        /// <summary>
        /// 每个需求项的棋子已有多少，顺序同订单的需求：棋盘上状态允许交付的格子加背包。
        /// 两个需求项是同一种棋子时，两项都是这种棋子的总数。
        /// </summary>
        public IReadOnlyList<int> Owned { get; }
        /// <summary>棋子够交付整单；同一种棋子的多个需求项数量合起来算。</summary>
        public bool Deliverable { get; }

        internal MergeOrderProgress(IReadOnlyList<int> owned, bool deliverable)
        {
            Owned = owned;
            Deliverable = deliverable;
        }
    }

    /// <summary>每个玩法实例由宿主按顺序提交指令。</summary>
    public sealed class MergeGame
    {
        public const string RuleVersion = "r7";
        public const string CommandVersion = "p5";
        /// <summary>开局时的经营日；领取日奖励时加 1。</summary>
        public const int FirstDay = 1;
        public const long MaxSequence = long.MaxValue - 1;
        /// <summary>一次同步请求最多带的指令数。同步协议的技术约束：客户端按它分批，服务端按它校验。</summary>
        public const int MaxCommandsPerBatch = 64;
        /// <summary>棋子表里手动发射器的子类型。</summary>
        public const int ManualEmitter = 1;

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
                StaminaAnchor = openingTime,
                BackpackCapacity = rules.Settings.BackpackInitialSlots,
                OrderDone = new bool[rules.Days[FirstDay - 1].OrderIds.Count]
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
            if (state.Stamina < 0 || state.Gold < 0 || state.Diamond < 0 || state.Day < FirstDay ||
                state.BubbleReleaseCount < 0 || state.SkipChargeCount < 0)
                throw new InvalidDataException("The saved resources are out of range.");
            for (int i = 0; i < state.Pieces.Length; i++)
            {
                bool empty = state.States[i] == CellState.Empty;
                if (!rules.CellStates.ContainsKey(state.States[i]) || empty != (state.Pieces[i] == 0) ||
                    (!empty && !rules.Pieces.ContainsKey(state.Pieces[i])))
                    throw new InvalidDataException($"The saved cell {i} is invalid.");
                if (state.BubbleEnds[i] < 0 || (state.BubbleEnds[i] != 0 && state.States[i] != CellState.Bubble) ||
                    !IsValidEmitter(empty ? null : rules.Pieces[state.Pieces[i]], state.Emitters[i]))
                    throw new InvalidDataException($"The saved cell {i} holds an invalid bubble or emitter.");
            }
            foreach (int piece in state.RewardDepot)
            {
                if (!rules.Pieces.ContainsKey(piece))
                    throw new InvalidDataException("The saved reward depot holds an unknown piece.");
            }
            if (state.BackpackCapacity < rules.Settings.BackpackInitialSlots ||
                state.BackpackCapacity > rules.Settings.BackpackMaxSlots ||
                state.Backpack.Count > state.BackpackCapacity || !state.Backpack.TrueForAll(rules.Pieces.ContainsKey))
                throw new InvalidDataException("The saved backpack is invalid.");
            if (state.UndoPiece == 0
                    ? state.UndoCell != 0 || state.UndoGold != 0
                    : !rules.Pieces.ContainsKey(state.UndoPiece) || (uint)state.UndoCell >= (uint)state.Pieces.Length ||
                      state.UndoGold < 0)
                throw new InvalidDataException("The saved undo record is invalid.");
            if (state.Day > rules.Days.Count || state.OrderDone.Length != rules.Days[state.Day - 1].OrderIds.Count ||
                state.DayRewardReady != IsDayRewardReady(rules, state))
                throw new InvalidDataException("The saved orders do not match the configured day.");

            return new MergeGame(rules, state);
        }

        /// <summary>日奖励可领取：当天订单全部完成，而且不是最后一个配置日（它没有下一天）。</summary>
        private static bool IsDayRewardReady(MergeRules rules, MergeState state) =>
            state.Day < rules.Days.Count && Array.TrueForAll(state.OrderDone, done => done);

        private static bool IsValidEmitter(MergePiece piece, EmitterState emitter)
        {
            if (emitter == null)
                return true;
            var rule = piece?.Kind == PieceKind.Emitter ? piece.Emitter : null;
            if (rule == null || emitter.Uses.Length != rule.Layers ||
                (emitter.Bag != null && emitter.Bag.Length != rule.DropBag.Count))
                return false;

            for (int layer = 0; layer < emitter.Uses.Length; layer++)
            {
                if ((uint)emitter.Uses[layer] > (uint)rule.UsesPerLayer || emitter.ChargeEnds[layer] < 0)
                    return false;
            }

            long left = 0;
            for (int entry = 0; entry < (emitter.Bag?.Length ?? 0); entry++)
            {
                if ((uint)emitter.Bag[entry] > (uint)rule.DropBag[entry].Count)
                    return false;
                left += emitter.Bag[entry];
            }
            return emitter.Bag == null || left > 0;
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
            Settle(projected, logicalTime, null);
            return projected;
        }

        /// <param name="sequence">指令序号，和存档种子一起派生这条指令的随机流。</param>
        /// <param name="logicalTime">指令携带的逻辑时间（Unix 秒）。</param>
        /// <param name="allowGm">宿主是否接受 GM 指令：GM 离线棋盘和开发环境的服务器传 true。</param>
        public MergeOutcome Submit(MergeCommand command, long sequence, long logicalTime, bool allowGm = false)
        {
            if (logicalTime < _state.LogicalTime)
                return new MergeOutcome(MergeRejection.LogicalTimeRegressed, null);
            if (command.IsGm && !allowGm)
                return new MergeOutcome(MergeRejection.GmNotAllowed, null);

            // 在副本上结算和执行，被拒绝时原状态（含时间结算）保持不变。
            var working = _state.Clone();
            var events = new List<MergeEvent>();
            Settle(working, logicalTime, events);
            // 这条指令里需要随机的规则（合成后掉落、掉落袋抽取）都从这一条流取数。
            var random = MergeRandom.ForCommand(working.Seed, sequence);
            var rejection = command.Kind switch
            {
                MergeCommandType.Drag => Drag(working, command.A, command.B, events, ref random),
                MergeCommandType.TapEmitter => TapEmitter(working, command.A, events, ref random),
                MergeCommandType.SkipCharge => SkipCharge(working, command.A, events),
                MergeCommandType.ReleaseBubble => ReleaseBubble(working, command.A, events),
                MergeCommandType.PopBubble => PopBubble(working, command.A, events),
                MergeCommandType.CollectResource => CollectResource(working, command.A, events),
                MergeCommandType.Sell => DisposePiece(working, command.A, PieceDisposal.Sell, events),
                MergeCommandType.Delete => DisposePiece(working, command.A, PieceDisposal.Delete, events),
                MergeCommandType.Undo => Undo(working, events),
                MergeCommandType.StoreToBag => StoreToBag(working, command.A, events),
                MergeCommandType.TakeFromBag => TakeFromBag(working, command.A, command.B, events),
                MergeCommandType.ExpandBag => ExpandBag(working, events),
                MergeCommandType.ClaimReward => ClaimReward(working, command.A, events),
                MergeCommandType.GmPutPiece => GmPutPiece(working, command.A, command.B, command.C, events),
                MergeCommandType.GmStoreReward => GmStoreReward(working, command.A, events),
                MergeCommandType.DeliverOrder => DeliverOrder(working, command.A, events),
                MergeCommandType.ClaimDayReward => ClaimDayReward(working, events),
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
        /// 气泡到期会发出事件（<paramref name="events"/> 可为空）；体力恢复和充能完成没有事件。
        /// </summary>
        private void Settle(MergeState state, long logicalTime, List<MergeEvent> events)
        {
            state.LogicalTime = logicalTime;

            var settings = Rules.Settings;
            if (state.Stamina < settings.StaminaMax)
            {
                long intervals = (logicalTime - state.StaminaAnchor) / settings.StaminaRecoverSeconds;
                state.Stamina = (int)Math.Min(settings.StaminaMax, state.Stamina + intervals);
                state.StaminaAnchor += intervals * settings.StaminaRecoverSeconds;
            }
            // 体力不低于上限时不恢复；之后降到上限以下，从那条指令的时间起算。
            if (state.Stamina >= settings.StaminaMax)
                state.StaminaAnchor = logicalTime;

            for (int cell = 0; cell < state.Pieces.Length; cell++)
            {
                var emitter = state.Emitters[cell];
                for (int layer = 0; layer < (emitter?.Uses.Length ?? 0); layer++)
                {
                    if (emitter.ChargeEnds[layer] != 0 && emitter.ChargeEnds[layer] <= logicalTime)
                        Recharge(emitter, layer, Rules.Pieces[state.Pieces[cell]]);
                }
            }

            for (int cell = 0; cell < state.Pieces.Length; cell++)
            {
                // 初始棋盘上直接摆出的气泡没有时限（到期时间为 0）。
                if (state.BubbleEnds[cell] != 0 && state.BubbleEnds[cell] <= logicalTime)
                    EndBubble(state, cell, expired: true, events);
            }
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

            // 判定顺序：移动 → 合成 → 交换。气泡计时和发射器状态跟着棋子走。
            int moving = state.Pieces[source];
            int resting = state.Pieces[target];
            if (resting == 0)
            {
                state.Swap(source, target);
                events.Add(new MergeEvent(MergeEventKind.PieceMoved, source, target, moving, 0));
                return MergeRejection.None;
            }

            var piece = Rules.Pieces[moving];
            var other = Rules.Pieces[resting];
            if (from.CanMerge && to.CanMerge && piece.MergeResultId != 0 && piece.ChainId == other.ChainId &&
                piece.Level == other.Level)
            {
                Merge(state, source, target, piece.MergeResultId, to, events);
                DropAfterMerge(state, target, Rules.Pieces[piece.MergeResultId], events, ref random);
                return MergeRejection.None;
            }

            if (!to.CanMove)
                return to.CanMerge ? MergeRejection.CannotMerge : MergeRejection.TargetLocked;

            state.Swap(source, target);
            events.Add(new MergeEvent(MergeEventKind.PiecesSwapped, source, target, moving, resting));
            return MergeRejection.None;
        }

        private void Merge(MergeState state, int source, int target, int result, MergeCellStateRule targetRule,
            List<MergeEvent> events)
        {
            state.Put(source, 0, CellState.Empty);
            state.Put(target, result, state.States[target]);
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

            // 奖励遮罩的奖励取初始棋盘表。
            Grant(state, Rules.InitialBoard[cell].Rewards, cell, events);
        }

        /// <summary>发奖：资源直接入账，棋子一律进临时奖励仓。<paramref name="source"/> 是来源格，没有为 -1。</summary>
        private static void Grant(MergeState state, IReadOnlyList<RewardEntry> rewards, int source, List<MergeEvent> events)
        {
            foreach (var reward in rewards)
            {
                if (reward.Type == RewardType.Piece)
                {
                    for (int i = 0; i < reward.Count; i++)
                        state.RewardDepot.Add(reward.PieceId);
                    events.Add(new MergeEvent(MergeEventKind.RewardStored, source, -1, reward.PieceId, reward.Count));
                }
                else
                {
                    GainResource(state, reward.Type, reward.Count, source, events);
                }
            }
        }

        /// <summary>
        /// 按合成结果的掉落配置加权抽一次：抽中的棋子落在离目标格最近的空格，配置了气泡秒数的带气泡；
        /// 没有空格时棋子不带气泡进临时奖励仓。
        /// </summary>
        private void DropAfterMerge(MergeState state, int target, MergePiece result, List<MergeEvent> events,
            ref MergeRandom random)
        {
            int total = 0;
            foreach (var drop in result.AfterMergeDrops)
                total = checked(total + drop.Weight);
            if (total <= 0)
                return;

            int roll = random.Next(total);
            foreach (var drop in result.AfterMergeDrops)
            {
                if (roll >= drop.Weight)
                {
                    roll -= drop.Weight;
                    continue;
                }

                if (drop.PieceId == 0)
                    return;

                int cell = NearestEmpty(state, target);
                if (cell < 0)
                {
                    state.RewardDepot.Add(drop.PieceId);
                    events.Add(new MergeEvent(MergeEventKind.RewardStored, target, -1, drop.PieceId, 1));
                    return;
                }

                bool bubble = drop.BubbleSeconds > 0;
                state.Put(cell, drop.PieceId, bubble ? CellState.Bubble : CellState.Normal);
                if (bubble)
                    state.BubbleEnds[cell] = state.LogicalTime + drop.BubbleSeconds;
                events.Add(new MergeEvent(MergeEventKind.PieceSpawned, target, cell, drop.PieceId, drop.BubbleSeconds));
                return;
            }
        }

        /// <summary>离 <paramref name="origin"/> 曼哈顿距离最近的空格，同距离先比 X 再比 Y；没有空格返回 -1。</summary>
        private static int NearestEmpty(MergeState state, int origin)
        {
            int originX = origin % state.Width;
            int originY = origin / state.Width;
            int best = -1;
            int bestDistance = int.MaxValue;
            // 按 X、再按 Y 从小到大扫描，只在距离更近时替换，同距离保留先扫到的。
            for (int x = 0; x < state.Width; x++)
            {
                for (int y = 0; y < state.Height; y++)
                {
                    int cell = y * state.Width + x;
                    int distance = Math.Abs(x - originX) + Math.Abs(y - originY);
                    if (state.States[cell] == CellState.Empty && distance < bestDistance)
                    {
                        best = cell;
                        bestDistance = distance;
                    }
                }
            }
            return best;
        }

        /// <summary>点击发射器、收取资源只对普通格上的棋子有效。</summary>
        private MergeRejection FindPiece(MergeState state, int cell, out MergePiece piece)
        {
            piece = null;
            if ((uint)cell >= (uint)state.Pieces.Length)
                return MergeRejection.CellOutOfBounds;
            if (state.States[cell] != CellState.Normal || !Rules.CellStates[CellState.Normal].CanTap)
                return MergeRejection.CellLocked;

            piece = Rules.Pieces[state.Pieces[cell]];
            return MergeRejection.None;
        }

        private MergeRejection FindManualEmitter(MergeState state, int cell, out MergePiece piece)
        {
            var rejection = FindPiece(state, cell, out piece);
            if (rejection != MergeRejection.None)
                return rejection;
            return piece.Kind == PieceKind.Emitter && piece.SubType == ManualEmitter
                ? MergeRejection.None
                : MergeRejection.NotEmitter;
        }

        private MergeRejection TapEmitter(MergeState state, int cell, List<MergeEvent> events, ref MergeRandom random)
        {
            var rejection = FindManualEmitter(state, cell, out var piece);
            if (rejection != MergeRejection.None)
                return rejection;

            // 总是用编号最小、还有次数的那一层。
            var rule = piece.Emitter;
            var emitter = state.Emitters[cell];
            int layer = emitter == null ? 0 : Array.FindIndex(emitter.Uses, uses => uses > 0);
            if (layer < 0)
                return MergeRejection.EmitterCharging;
            int target = NearestEmpty(state, cell);
            if (target < 0)
                return MergeRejection.BoardFull;
            int cost = Rules.Settings.EmitterStaminaCost;
            if (state.Stamina < cost)
                return MergeRejection.NotEnoughStamina;

            if (emitter == null)
            {
                emitter = state.Emitters[cell] = new EmitterState
                {
                    Uses = new int[rule.Layers],
                    ChargeEnds = new long[rule.Layers]
                };
                for (int i = 0; i < rule.Layers; i++)
                    emitter.Uses[i] = rule.UsesPerLayer;
            }

            SpendResource(state, RewardType.Stamina, cost, cell, events);
            // 每层从第一次被使用的时间开始计时，满一个充能周期后恢复满次数。
            if (emitter.Uses[layer] == rule.UsesPerLayer)
                emitter.ChargeEnds[layer] = state.LogicalTime + rule.ChargeSeconds;
            emitter.Uses[layer]--;

            int produced = DrawFromBag(emitter, rule, ref random);
            bool depleted = rule.DepletedPieceId != 0 && Array.TrueForAll(emitter.Uses, uses => uses == 0);
            state.Put(target, produced, CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.PieceSpawned, cell, target, produced, 0));
            if (depleted)
            {
                state.Put(cell, rule.DepletedPieceId, CellState.Normal);
                events.Add(new MergeEvent(MergeEventKind.EmitterDepleted, cell, cell, rule.DepletedPieceId, 0));
            }
            return MergeRejection.None;
        }

        /// <summary>从掉落袋不放回地抽一个，抽空后补满。</summary>
        private static int DrawFromBag(EmitterState emitter, MergeEmitterRule rule, ref MergeRandom random)
        {
            if (emitter.Bag == null)
            {
                emitter.Bag = new int[rule.DropBag.Count];
                for (int i = 0; i < emitter.Bag.Length; i++)
                    emitter.Bag[i] = rule.DropBag[i].Count;
            }

            int left = 0;
            foreach (int count in emitter.Bag)
                left += count;
            int roll = random.Next(left);
            int entry = 0;
            while (roll >= emitter.Bag[entry])
                roll -= emitter.Bag[entry++];
            emitter.Bag[entry]--;
            if (left == 1)
                emitter.Bag = null;
            return rule.DropBag[entry].PieceId;
        }

        private static void Recharge(EmitterState emitter, int layer, MergePiece piece)
        {
            emitter.Uses[layer] = piece.Emitter.UsesPerLayer;
            emitter.ChargeEnds[layer] = 0;
        }

        private MergeRejection SkipCharge(MergeState state, int cell, List<MergeEvent> events)
        {
            var rejection = FindManualEmitter(state, cell, out var piece);
            if (rejection != MergeRejection.None)
                return rejection;
            // 只补满剩余充能时间最短的那一层。
            long end = state.ChargeEndTime(cell);
            if (end == 0)
                return MergeRejection.NotCharging;
            int price = SkipChargePrice(Rules, state, cell);
            if (state.Diamond < price)
                return MergeRejection.NotEnoughDiamond;

            SpendResource(state, RewardType.Diamond, price, cell, events);
            var emitter = state.Emitters[cell];
            Recharge(emitter, Array.IndexOf(emitter.ChargeEnds, end), piece);
            state.SkipChargeCount = checked(state.SkipChargeCount + 1);
            events.Add(new MergeEvent(MergeEventKind.ChargeSkipped, cell, cell, piece.Id, 0));
            return MergeRejection.None;
        }

        /// <summary>
        /// 跳过充能的钻石价：先取价格序列，用完后按 max(最低价, ceil(系数 × 剩余秒 / 每层充能秒)) 计算。
        /// <paramref name="state"/> 须已结算到要报价的时间；该格不是正在充能的发射器时返回 -1。
        /// </summary>
        public static int SkipChargePrice(MergeRules rules, IMergeQuery state, int cell)
        {
            long end = state.ChargeEndTime(cell);
            if (end == 0)
                return -1;

            var settings = rules.Settings;
            if (state.SkipChargeCount < settings.SkipChargePrices.Count)
                return settings.SkipChargePrices[state.SkipChargeCount];

            var rule = rules.Pieces[state.Cells[cell]].Emitter;
            long scaled = rule.SkipChargeFactor * (end - state.LogicalTime);
            long price = (scaled + rule.ChargeSeconds - 1) / rule.ChargeSeconds;
            return (int)Math.Max(settings.SkipChargeMinPrice, price);
        }

        /// <summary>释放气泡的钻石价：先取价格序列，用完后取棋子的气泡释放价。该格不是气泡时返回 -1。</summary>
        public static int BubbleReleasePrice(MergeRules rules, IMergeQuery state, int cell)
        {
            if (state.States[cell] != CellState.Bubble)
                return -1;

            var prices = rules.Settings.BubbleReleasePrices;
            return state.BubbleReleaseCount < prices.Count
                ? prices[state.BubbleReleaseCount]
                : rules.Pieces[state.Cells[cell]].BubbleReleasePrice;
        }

        /// <summary>气泡释放、戳破或到期后的格子状态；格子状态表气泡行的下一状态必填，装配时已校验。</summary>
        private CellState BubbleNextState => Rules.CellStates[CellState.Bubble].NextState.Value;

        private static MergeRejection FindBubble(MergeState state, int cell)
        {
            if ((uint)cell >= (uint)state.Pieces.Length)
                return MergeRejection.CellOutOfBounds;
            return state.States[cell] == CellState.Bubble ? MergeRejection.None : MergeRejection.NotBubble;
        }

        private MergeRejection ReleaseBubble(MergeState state, int cell, List<MergeEvent> events)
        {
            var rejection = FindBubble(state, cell);
            if (rejection != MergeRejection.None)
                return rejection;
            int price = BubbleReleasePrice(Rules, state, cell);
            if (state.Diamond < price)
                return MergeRejection.NotEnoughDiamond;

            SpendResource(state, RewardType.Diamond, price, cell, events);
            state.States[cell] = BubbleNextState;
            state.BubbleEnds[cell] = 0;
            state.BubbleReleaseCount = checked(state.BubbleReleaseCount + 1);
            events.Add(new MergeEvent(MergeEventKind.BubbleReleased, cell, cell, state.Pieces[cell], 0));
            return MergeRejection.None;
        }

        private MergeRejection PopBubble(MergeState state, int cell, List<MergeEvent> events)
        {
            var rejection = FindBubble(state, cell);
            if (rejection == MergeRejection.None)
                EndBubble(state, cell, expired: false, events);
            return rejection;
        }

        /// <summary>气泡到期或被戳破：变成替换棋子。</summary>
        private void EndBubble(MergeState state, int cell, bool expired, List<MergeEvent> events)
        {
            int replacement = Rules.Settings.BubbleExpirePieceId;
            state.Put(cell, replacement, BubbleNextState);
            events?.Add(new MergeEvent(MergeEventKind.BubbleEnded, cell, cell, replacement, expired ? 1 : 0));
        }

        private MergeRejection CollectResource(MergeState state, int cell, List<MergeEvent> events)
        {
            var rejection = FindPiece(state, cell, out var piece);
            if (rejection != MergeRejection.None)
                return rejection;
            if (piece.Kind != PieceKind.Resource)
                return MergeRejection.NotResource;

            state.Put(cell, 0, CellState.Empty);
            events.Add(new MergeEvent(MergeEventKind.PieceCollected, cell, -1, piece.Id, 0));
            GainResource(state, (RewardType)piece.SubType, piece.ResourceValue, cell, events);
            return MergeRejection.None;
        }

        private static MergeRejection ClaimReward(MergeState state, int pieceId, List<MergeEvent> events)
        {
            int stored = state.RewardDepot.LastIndexOf(pieceId);
            if (stored < 0)
                return MergeRejection.NotInDepot;
            int target = Array.IndexOf(state.States, CellState.Empty);
            if (target < 0)
                return MergeRejection.BoardFull;

            state.RewardDepot.RemoveAt(stored);
            state.Put(target, pieceId, CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.RewardClaimed, -1, target, pieceId, 0));
            return MergeRejection.None;
        }

        /// <summary>出售或删除普通格上的棋子，记下撤销信息并覆盖上一条。</summary>
        private MergeRejection DisposePiece(MergeState state, int cell, PieceDisposal disposal, List<MergeEvent> events)
        {
            var rejection = FindPiece(state, cell, out var piece);
            if (rejection != MergeRejection.None)
                return rejection;
            if (piece.Disposal != disposal)
                return MergeRejection.CannotDispose;

            int gold = disposal == PieceDisposal.Sell ? piece.SellPrice : 0;
            state.Put(cell, 0, CellState.Empty);
            state.UndoPiece = piece.Id;
            state.UndoCell = cell;
            state.UndoGold = gold;
            events.Add(new MergeEvent(MergeEventKind.PieceDisposed, cell, -1, piece.Id, gold));
            if (gold > 0)
                GainResource(state, RewardType.Gold, gold, cell, events);
            return MergeRejection.None;
        }

        /// <summary>撤销最近一次处置。被拒绝时撤销记录保留，之后还能再撤。</summary>
        private static MergeRejection Undo(MergeState state, List<MergeEvent> events)
        {
            if (state.UndoPiece == 0)
                return MergeRejection.NoUndo;
            int cell = state.UndoCell;
            if (state.States[cell] != CellState.Empty)
                return MergeRejection.CellOccupied;
            if (state.Gold < state.UndoGold)
                return MergeRejection.NotEnoughGold;

            SpendResource(state, RewardType.Gold, state.UndoGold, cell, events);
            state.Put(cell, state.UndoPiece, CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.PieceRestored, -1, cell, state.UndoPiece, 0));
            state.UndoPiece = state.UndoCell = state.UndoGold = 0;
            return MergeRejection.None;
        }

        private MergeRejection StoreToBag(MergeState state, int cell, List<MergeEvent> events)
        {
            var rejection = FindPiece(state, cell, out var piece);
            if (rejection != MergeRejection.None)
                return rejection;
            // 背包只记棋子 ID，放不下发射器的次数和充能状态。
            if (piece.Kind == PieceKind.Emitter)
                return MergeRejection.CannotStore;
            if (state.Backpack.Count >= state.BackpackCapacity)
                return MergeRejection.BagFull;

            state.Put(cell, 0, CellState.Empty);
            state.Backpack.Add(piece.Id);
            events.Add(new MergeEvent(MergeEventKind.PieceStored, cell, -1, piece.Id, state.Backpack.Count - 1));
            return MergeRejection.None;
        }

        private static MergeRejection TakeFromBag(MergeState state, int bagIndex, int target, List<MergeEvent> events)
        {
            if ((uint)bagIndex >= (uint)state.Backpack.Count)
                return MergeRejection.NotInBag;
            if (target == MergeCommand.FirstEmptyCell)
            {
                target = Array.IndexOf(state.States, CellState.Empty);
                if (target < 0)
                    return MergeRejection.BoardFull;
            }
            else if ((uint)target >= (uint)state.Pieces.Length)
            {
                return MergeRejection.CellOutOfBounds;
            }
            else if (state.States[target] != CellState.Empty)
            {
                return MergeRejection.CellOccupied;
            }

            int pieceId = state.Backpack[bagIndex];
            // 取出后其余棋子前移。
            state.Backpack.RemoveAt(bagIndex);
            state.Put(target, pieceId, CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.PieceTaken, -1, target, pieceId, bagIndex));
            return MergeRejection.None;
        }

        private MergeRejection ExpandBag(MergeState state, List<MergeEvent> events)
        {
            int price = BackpackExpandPrice(Rules, state);
            if (price < 0)
                return MergeRejection.BagMaxed;
            if (state.Diamond < price)
                return MergeRejection.NotEnoughDiamond;

            SpendResource(state, RewardType.Diamond, price, -1, events);
            state.BackpackCapacity++;
            events.Add(new MergeEvent(MergeEventKind.BagExpanded, -1, -1, 0, state.BackpackCapacity));
            return MergeRejection.None;
        }

        /// <summary>背包扩下一格的钻石价；已到上限时返回 -1。</summary>
        public static int BackpackExpandPrice(MergeRules rules, IMergeQuery state) =>
            state.BackpackCapacity >= rules.Settings.BackpackMaxSlots
                ? -1
                : rules.BackpackExpandPrices[state.BackpackCapacity + 1];

        private MergeRejection GmPutPiece(MergeState state, int cell, int pieceId, int bubbleSeconds,
            List<MergeEvent> events)
        {
            if (cell == MergeCommand.FirstEmptyCell)
            {
                cell = Array.IndexOf(state.States, CellState.Empty);
                if (cell < 0)
                    return MergeRejection.BoardFull;
            }
            else if ((uint)cell >= (uint)state.Pieces.Length)
            {
                return MergeRejection.CellOutOfBounds;
            }
            if (state.States[cell] != CellState.Empty || !Rules.Pieces.ContainsKey(pieceId) || bubbleSeconds < 0)
                return MergeRejection.GmInvalid;

            bool bubble = bubbleSeconds > 0;
            state.Put(cell, pieceId, bubble ? CellState.Bubble : CellState.Normal);
            if (bubble)
                state.BubbleEnds[cell] = state.LogicalTime + bubbleSeconds;
            events.Add(new MergeEvent(MergeEventKind.PieceSpawned, -1, cell, pieceId, bubbleSeconds));
            return MergeRejection.None;
        }

        private MergeRejection GmStoreReward(MergeState state, int pieceId, List<MergeEvent> events)
        {
            if (!Rules.Pieces.ContainsKey(pieceId))
                return MergeRejection.GmInvalid;

            state.RewardDepot.Add(pieceId);
            events.Add(new MergeEvent(MergeEventKind.RewardStored, -1, -1, pieceId, 1));
            return MergeRejection.None;
        }

        /// <summary>
        /// 交付当天序列里的该 ID 订单（同一天订单 ID 不重复，由规则配置校验保证）。需求项依次扣除：先扣棋盘上状态允许交付的格子（按 X、再按 Y），
        /// 不足再按背包位置升序扣，背包其余棋子前移。凑不齐（<see cref="OrderProgress"/> 判定）时整条指令被拒绝，不扣任何棋子。
        /// </summary>
        private MergeRejection DeliverOrder(MergeState state, int orderId, List<MergeEvent> events)
        {
            var orderIds = Rules.Days[state.Day - 1].OrderIds;
            int index = -1;
            for (int i = 0; i < orderIds.Count && index < 0; i++)
            {
                if (orderIds[i] == orderId)
                    index = i;
            }
            if (index < 0)
                return MergeRejection.OrderNotFound;
            if (state.OrderDone[index])
                return MergeRejection.OrderCompleted;

            if (!OrderProgress(Rules, state, orderId).Deliverable)
                return MergeRejection.NotEnoughPieces;

            var order = Rules.Orders[orderId];
            // 背包每个棋子在指令执行前的位置，随扣除一起前移。
            var slots = new List<int>(state.Backpack.Count);
            for (int i = 0; i < state.Backpack.Count; i++)
                slots.Add(i);
            foreach (var need in order.Requirements)
            {
                int left = need.Count;
                for (int x = 0; x < state.Width && left > 0; x++)
                {
                    for (int y = 0; y < state.Height && left > 0; y++)
                    {
                        int cell = y * state.Width + x;
                        if (state.Pieces[cell] != need.PieceId || !Rules.CellStates[state.States[cell]].CanSubmitOrder)
                            continue;
                        state.Put(cell, 0, CellState.Empty);
                        events.Add(new MergeEvent(MergeEventKind.PieceDelivered, cell, orderId, need.PieceId, 0));
                        left--;
                    }
                }
                for (int i = 0; i < state.Backpack.Count && left > 0;)
                {
                    if (state.Backpack[i] != need.PieceId)
                    {
                        i++;
                        continue;
                    }
                    events.Add(new MergeEvent(MergeEventKind.PieceDelivered, -1, orderId, need.PieceId, slots[i]));
                    state.Backpack.RemoveAt(i);
                    slots.RemoveAt(i);
                    left--;
                }
            }

            state.OrderDone[index] = true;
            events.Add(new MergeEvent(MergeEventKind.OrderDelivered, -1, orderId, 0, index));
            Grant(state, order.Rewards, -1, events);
            if (IsDayRewardReady(Rules, state))
            {
                state.DayRewardReady = true;
                events.Add(new MergeEvent(MergeEventKind.DayRewardReady, -1, -1, 0, state.Day));
            }
            return MergeRejection.None;
        }

        /// <summary>
        /// 订单进度：订单表里该 ID 订单的每个需求项已有多少棋子，以及棋子够不够交付整单。
        /// 只看棋子；订单是否在当天序列里、是否已完成由交付指令另行判断。
        /// </summary>
        public static MergeOrderProgress OrderProgress(MergeRules rules, IMergeQuery state, int orderId)
        {
            var needs = rules.Orders[orderId].Requirements;
            var owned = new int[needs.Count];
            bool deliverable = true;
            for (int i = 0; i < owned.Length; i++)
            {
                int pieceId = needs[i].PieceId;
                for (int cell = 0; cell < state.Cells.Count; cell++)
                {
                    if (state.Cells[cell] == pieceId && rules.CellStates[state.States[cell]].CanSubmitOrder)
                        owned[i]++;
                }
                for (int slot = 0; slot < state.Backpack.Count; slot++)
                {
                    if (state.Backpack[slot] == pieceId)
                        owned[i]++;
                }
                // 两个需求项是同一种棋子时，数量合起来算。
                int needed = 0;
                foreach (var need in needs)
                    needed += need.PieceId == pieceId ? need.Count : 0;
                deliverable &= owned[i] >= needed;
            }
            return new MergeOrderProgress(owned, deliverable);
        }

        /// <summary>
        /// 领取日奖励并换天：发放刚完成那一天的日奖励，经营日加 1，
        /// 按格子下标把解锁日不大于新经营日的经营日遮罩解开，装入新一天的订单。
        /// </summary>
        private MergeRejection ClaimDayReward(MergeState state, List<MergeEvent> events)
        {
            if (!state.DayRewardReady)
                return MergeRejection.DayRewardNotReady;

            var finished = Rules.Days[state.Day - 1];
            state.Day++;
            state.DayRewardReady = false;
            state.OrderDone = new bool[Rules.Days[state.Day - 1].OrderIds.Count];
            events.Add(new MergeEvent(MergeEventKind.DayAdvanced, finished.Day, -1, 0, state.Day));
            Grant(state, finished.Rewards, -1, events);
            for (int cell = 0; cell < state.Pieces.Length; cell++)
            {
                if (state.States[cell] == CellState.DayMask && Rules.InitialBoard[cell].UnlockDay <= state.Day)
                    ChangeState(state, cell, Rules.CellStates[CellState.DayMask].NextState ?? CellState.DayMask, -1, events); // redline-ok: 下一状态为空表示保持经营日遮罩，不是配置兜底值
            }
            return MergeRejection.None;
        }

        private static void ChangeState(MergeState state, int cell, CellState next, int cause, List<MergeEvent> events)
        {
            if (state.States[cell] == next)
                return;

            state.States[cell] = next;
            events.Add(new MergeEvent(MergeEventKind.CellStateChanged, cause, cell, 0, (int)next));
        }

        /// <summary>扣资源；花费为 0 时没有事件。</summary>
        private static void SpendResource(MergeState state, RewardType type, int amount, int source, List<MergeEvent> events)
        {
            if (amount == 0)
                return;

            switch (type)
            {
                case RewardType.Stamina:
                    state.Stamina -= amount;
                    break;
                case RewardType.Gold:
                    state.Gold -= amount;
                    break;
                case RewardType.Diamond:
                    state.Diamond -= amount;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Not a resource.");
            }
            events.Add(new MergeEvent(MergeEventKind.ResourceChanged, source, -1, (int)type, -amount));
        }

        /// <summary>奖励和资源棋子带来的体力可以超过上限。</summary>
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
