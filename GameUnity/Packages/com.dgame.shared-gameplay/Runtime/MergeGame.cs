using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        /// <summary>当天各单进入当天时定下的可变需求棋子，0 为需求固定；顺序同 <see cref="OrderDone"/>。当前需求用 <see cref="MergeOrders.Needs"/>。</summary>
        IReadOnlyList<int> OrderFirstNeeds { get; }
        IReadOnlyList<SchedulePhoto> Photos { get; }
        /// <summary>当天订单全部完成（有明星日程的经营日还须已拍下当天照片），可以领取日奖励。</summary>
        bool DayRewardReady { get; }
        /// <summary>最后一个配置日的日奖励已领取：经营日停在这一天，不再有订单、日奖励和日程；棋盘、背包、体力和商城照常。</summary>
        bool AllDaysCompleted { get; }
        /// <summary>首件固定（<see cref="MergeSettings.FirstEmission"/>）已经用过。</summary>
        bool FirstEmissionUsed { get; }
        /// <summary>商城体力商品已用掉的免费次数，永久累计，日重置不恢复。</summary>
        int StaminaFreeUsed { get; }
        /// <summary>商城体力商品的阶梯位置：下一次付费购买取阶梯价的第几项。</summary>
        int StaminaPriceTier { get; }
        /// <summary>阶梯位置所属的业务日序号（见 <see cref="MergeGame.BusinessDay"/>），进入更晚的业务日时阶梯回第一档。</summary>
        long StaminaPriceDay { get; }
        /// <summary>货架版本：每生成一次加 1；0 为还没生成过。</summary>
        int ShelfRevision { get; }
        /// <summary>当前货架所属的刷新点序号（见 <see cref="MergeGame.ShelfRefreshPoint"/>）。</summary>
        long ShelfRefreshPoint { get; }
        /// <summary>当前刷新点内的付费刷新次数，决定下一次付费刷新取阶梯价的第几项（末档封顶）；商城结算后归零。</summary>
        int ShelfPaidRefreshes { get; }
        /// <summary>货架 6 格的棋子 ID；还没生成过为 0。</summary>
        IReadOnlyList<int> ShelfPieces { get; }
        /// <summary>货架每格的剩余可买数。</summary>
        IReadOnlyList<int> ShelfRemaining { get; }
        /// <summary>货架每格的首购折扣（万分比），0 为不打折；买过一次后清零。</summary>
        IReadOnlyList<int> ShelfFirstDiscounts { get; }
        /// <summary>已经触发过升级派对的等级，按触发先后，跨天保留。</summary>
        IReadOnlyList<int> PartyLevels { get; }
        /// <summary>当前应援星数，跨天保留，领取礼盒后清零；目标见 <see cref="MergeAssist.Target"/>。</summary>
        int AssistStars { get; }
        /// <summary>累计领取的应援礼盒数。</summary>
        int AssistBoxes { get; }
        /// <summary>当前经营日领取的应援礼盒数，换天清零。</summary>
        int AssistBoxesToday { get; }
        /// <summary>发射器每一层次数都用完时，最早恢复的那一层的恢复时间（Unix 秒）；还有可用次数或不是发射器为 0。</summary>
        long ChargeEndTime(int cell);
    }

    /// <summary>订单进度，由 <see cref="MergeGame.OrderProgress"/> 给出。</summary>
    public readonly struct MergeOrderProgress
    {
        /// <summary>
        /// 每个需求项的棋子已有多少，顺序同订单的当前需求：棋盘上状态允许交付的格子加背包。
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

    /// <summary>商城体力商品的当前报价，由 <see cref="MergeGame.StaminaOffer"/> 给出；买体力指令按同一份报价判定。</summary>
    public readonly struct MergeStaminaOffer
    {
        /// <summary>还有免费次数：这次购买不花钻石，阶梯不动。</summary>
        public bool Free { get; }
        /// <summary>这次购买的钻石价，免费时为 0。</summary>
        public int Price { get; }
        /// <summary>划线原价：阶梯末档价；免费或当前价不低于末档时为 -1（不显示）。</summary>
        public int OriginalPrice { get; }

        internal MergeStaminaOffer(bool free, int price, int originalPrice)
        {
            Free = free;
            Price = price;
            OriginalPrice = originalPrice;
        }
    }

    /// <summary>货架一格的当前价，由 <see cref="MergeGame.ShelfSlotPrice"/> 给出；买货架棋子指令按同一个价判定。</summary>
    public readonly struct MergeShelfPrice
    {
        /// <summary>
        /// 这次购买的钻石价：有首购折扣时 max(1, 原价 × 折扣 / 10000) 向下取整，否则为原价（棋子表的商城钻石价）。
        /// 货架还没生成过为 -1。
        /// </summary>
        public int Price { get; }
        /// <summary>这一格的首购折扣还在（<see cref="IMergeQuery.ShelfFirstDiscounts"/> 不为 0）。</summary>
        public bool Discounted { get; }

        internal MergeShelfPrice(int price, bool discounted)
        {
            Price = price;
            Discounted = discounted;
        }
    }

    /// <summary>某棋子在货架上在售的那一格，由 <see cref="MergeGame.TryFindShelfSale"/> 给出；买它就提交 <c>MergeCommand.BuyShelfPiece(Revision, Slot)</c>。</summary>
    public readonly struct MergeShelfSale
    {
        /// <summary>格下标（0–5）：棋子相同且还能买的格里下标最小的一格。</summary>
        public int Slot { get; }
        /// <summary>这一格的当前价，同 <see cref="MergeGame.ShelfSlotPrice"/>。</summary>
        public int Price { get; }
        /// <summary>查询时的货架版本。</summary>
        public int Revision { get; }

        internal MergeShelfSale(int slot, int price, int revision)
        {
            Slot = slot;
            Price = price;
            Revision = revision;
        }
    }

    /// <summary>每个玩法实例由宿主按顺序提交指令。</summary>
    public sealed class MergeGame
    {
        public const string RuleVersion = "r19";
        public const string CommandVersion = "p16";
        /// <summary>开局时的经营日；领取日奖励时加 1。</summary>
        public const int FirstDay = 1;
        public const long MaxSequence = long.MaxValue - 1;
        /// <summary>一次同步请求最多带的指令数。同步协议的技术约束：客户端按它分批，服务端按它校验。</summary>
        public const int MaxCommandsPerBatch = 64;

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
                StaminaPriceDay = BusinessDay(rules.Shop, openingTime)
            };
            for (int i = 0; i < state.Pieces.Length; i++)
            {
                var cell = rules.InitialBoard[i];
                // 已到解锁日的经营日遮罩开局即解开。
                bool unlocked = cell.State == CellState.DayMask && cell.UnlockDay <= state.Day;
                state.Put(i, cell.PieceId, unlocked ? rules.CellStates[cell.State].NextState ?? cell.State : cell.State);
            }
            MergeOrders.Load(rules, state);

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
                state.SkipChargeCount < 0)
                throw new InvalidDataException("The saved resources are out of range.");
            for (int i = 0; i < state.Pieces.Length; i++)
            {
                bool empty = state.States[i] == CellState.Empty;
                if (!rules.CellStates.ContainsKey(state.States[i]) || empty != (state.Pieces[i] == 0) ||
                    (!empty && !rules.Pieces.ContainsKey(state.Pieces[i])))
                    throw new InvalidDataException($"The saved cell {i} is invalid.");
                if (!IsValidEmitter(empty ? null : rules.Pieces[state.Pieces[i]], state.Emitters[i]))
                    throw new InvalidDataException($"The saved cell {i} holds an invalid emitter.");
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
            if (state.Day > rules.Days.Count || !MergeOrders.IsValid(rules, state) ||
                state.AllDaysCompleted && (state.Day != rules.Days.Count || !OrdersDone(state)) ||
                !ValidPhotos(rules, state) || state.DayRewardReady != IsDayRewardReady(rules, state))
                throw new InvalidDataException("The saved orders do not match the configured day.");
            if (state.FirstEmissionUsed && !(state.Day >= rules.Settings.FirstEmission?.Day))
                throw new InvalidDataException("The saved first emission was used before its day.");
            var shop = rules.Shop;
            var shelf = shop.Shelf;
            if ((uint)state.StaminaFreeUsed > (uint)shop.StaminaFreePurchases ||
                (uint)state.StaminaPriceTier >= (uint)shop.StaminaPrices.Count ||
                state.StaminaPriceDay > BusinessDay(shop, state.LogicalTime))
                throw new InvalidDataException("The saved stamina shop state is out of range.");
            if (state.ShelfRevision < 0 || state.ShelfRefreshPoint > ShelfRefreshPoint(shop, state.LogicalTime) ||
                (uint)state.ShelfPaidRefreshes >= (uint)shelf.RefreshPrices.Count)
                throw new InvalidDataException("The saved shelf state is out of range.");
            for (int slot = 0; slot < MergeShopSettings.ShelfSlots; slot++)
            {
                int piece = state.ShelfPieces[slot];
                int remaining = state.ShelfRemaining[slot];
                int discount = state.ShelfFirstDiscounts[slot];
                bool valid = state.ShelfRevision == 0
                    ? piece == 0 && remaining == 0 && discount == 0
                    : rules.Pieces.TryGetValue(piece, out var sold) && sold.ShelfSellable &&
                      (uint)remaining <= (uint)shelf.PurchaseLimits[slot] &&
                      (discount == 0 || shelf.Discounts.Any(tier => tier.Discount == discount));
                if (!valid)
                    throw new InvalidDataException($"The saved shelf slot {slot} is invalid.");
            }
            int maxLevel = rules.Pieces.Values.Max(piece => piece.Level);
            if (state.PartyLevels.Distinct().Count() != state.PartyLevels.Count ||
                state.PartyLevels.Exists(level => level < rules.Settings.PartyTriggerLevel || level > maxLevel))
                throw new InvalidDataException("The saved party levels are invalid.");
            if (!MergeAssist.IsValid(rules, state))
                throw new InvalidDataException("The saved assist state is out of range.");

            return new MergeGame(rules, state);
        }

        /// <summary>日程已就绪：当天有明星日程、订单全部完成，且还没有全部完成（见 <see cref="IMergeQuery.AllDaysCompleted"/>）。</summary>
        public static bool SchedulePrepared(MergeRules rules, IMergeQuery state) =>
            !state.AllDaysCompleted && rules.Schedules.ContainsKey(state.Day) && OrdersDone(state);

        /// <summary>当天的日程照片待领取；领取日奖励后（含最后一天）转为收藏。</summary>
        public static bool HasPendingPhoto(IMergeQuery state) => !state.AllDaysCompleted &&
            state.Photos.Count > 0 && state.Photos[state.Photos.Count - 1].Day == state.Day;

        private static bool OrdersDone(IMergeQuery state) => state.OrderDone.All(done => done);

        private static bool ValidPhotos(MergeRules rules, MergeState state)
        {
            int index = 0;
            for (int day = FirstDay; day <= state.Day; day++)
            {
                if (!rules.Schedules.TryGetValue(day, out var schedule))
                    continue;
                if (day == state.Day && index == state.Photos.Count && !state.AllDaysCompleted)
                    break;
                if (index == state.Photos.Count || !schedule.Matches(state.Photos[index++]) ||
                    day == state.Day && !OrdersDone(state))
                    return false;
            }
            return index == state.Photos.Count;
        }

        private static bool IsDayRewardReady(MergeRules rules, MergeState state) =>
            !state.AllDaysCompleted && OrdersDone(state) && (!rules.Schedules.ContainsKey(state.Day) || HasPendingPhoto(state));

        private MergeRejection Photograph(MergeState state, MergeCommand command, List<MergeEvent> events)
        {
            if (command.A != state.Day || !Rules.Schedules.TryGetValue(state.Day, out var schedule) ||
                !SchedulePrepared(Rules, state) || HasPendingPhoto(state))
                return MergeRejection.ScheduleNotReady;
            var photo = new SchedulePhoto(state.Day, command.B, command.Ink);
            if (!schedule.Matches(photo))
                return MergeRejection.InvalidPhotoChoice;

            state.Photos.Add(photo);
            state.DayRewardReady = IsDayRewardReady(Rules, state);
            events.Add(new MergeEvent(MergeEventKind.SchedulePhotoRecorded, state.Day, -1, 0, command.B));
            events.Add(new MergeEvent(MergeEventKind.DayRewardReady, -1, -1, 0, state.Day));
            return MergeRejection.None;
        }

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
            Settle(projected, logicalTime);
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
            Settle(working, logicalTime);
            // 这条指令里需要随机的规则（合成后掉落、掉落袋抽取、货架生成、应援礼盒）都从这一条流取数。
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
                MergeCommandType.RecordSchedulePhoto => Photograph(working, command, events),
                MergeCommandType.ClaimDayReward => ClaimDayReward(working, events),
                MergeCommandType.AutoEmit => AutoEmit(working, events, ref random),
                MergeCommandType.BuyStamina => BuyStamina(working, command.A, events),
                MergeCommandType.SettleShop => SettleShop(working, events, ref random),
                MergeCommandType.BuyShelfPiece => BuyShelfPiece(working, command.A, command.B, events),
                MergeCommandType.RefreshShelf => RefreshShelf(working, command.A, events, ref random),
                MergeCommandType.UseStyler => MergeTools.UseStyler(Rules, working, command.A, command.B, command.C, events),
                MergeCommandType.UseMagnet => MergeTools.UseMagnet(Rules, working, command.A, command.B, events),
                MergeCommandType.UseButterfly => MergeTools.UseButterfly(Rules, working, command.A, command.B, command.C, events),
                MergeCommandType.ClaimAssistBox => MergeAssist.Claim(Rules, working, events, ref random),
                MergeCommandType.GmAddAssistStars => GmAddAssistStars(working, command.A, events),
                _ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "Unknown command kind.")
            };
            if (rejection != MergeRejection.None)
                return new MergeOutcome(rejection, null);

            _state = working;
            return new MergeOutcome(MergeRejection.None, events.ToArray());
        }

        /// <summary>
        /// 指令执行前的时间结算，顺序固定：体力恢复 → 发射器充能 → 业务日重置，都没有事件。
        /// 每一步只依赖状态里的计时起点和目标时间，分几次结算到同一时间结果相同。
        /// </summary>
        private void Settle(MergeState state, long logicalTime)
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

            // 进入更晚的业务日时体力商品的阶梯回第一档；免费次数不恢复。
            long day = BusinessDay(Rules.Shop, logicalTime);
            if (day > state.StaminaPriceDay)
            {
                state.StaminaPriceTier = 0;
                state.StaminaPriceDay = day;
            }
        }

        /// <summary>业务日的长度（秒）。</summary>
        public const long SecondsPerDay = 86400;

        /// <summary>
        /// 逻辑时间所在的业务日序号：floor((逻辑时间 − 日重置偏移) / 86400)。被除数为负时同样向下取整，
        /// 每天在日重置偏移（相对 UTC 0 点）那一刻进入下一个业务日。
        /// </summary>
        public static long BusinessDay(MergeShopSettings shop, long logicalTime) =>
            FloorDivide(logicalTime - shop.DayResetOffsetSeconds, SecondsPerDay);

        /// <summary>整数除法向下取整（被除数为负时也一样）；除数为正。</summary>
        private static long FloorDivide(long dividend, long divisor)
        {
            long quotient = dividend / divisor;
            return dividend % divisor < 0 ? quotient - 1 : quotient;
        }

        /// <summary>逻辑时间之后的下一个业务日起点（Unix 秒）：体力商品的阶梯在这一刻回第一档。</summary>
        public static long NextBusinessDayStart(MergeShopSettings shop, long logicalTime) =>
            (BusinessDay(shop, logicalTime) + 1) * SecondsPerDay + shop.DayResetOffsetSeconds;

        /// <summary>体力商品的当前报价。<paramref name="state"/> 须已结算到要报价的时间（业务日重置在结算里做）。</summary>
        public static MergeStaminaOffer StaminaOffer(MergeRules rules, IMergeQuery state)
        {
            var shop = rules.Shop;
            if (state.StaminaFreeUsed < shop.StaminaFreePurchases)
                return new MergeStaminaOffer(free: true, price: 0, originalPrice: -1);

            int price = shop.StaminaPrices[state.StaminaPriceTier];
            int last = shop.StaminaPrices[shop.StaminaPrices.Count - 1];
            return new MergeStaminaOffer(free: false, price: price, originalPrice: price < last ? last : -1);
        }

        /// <summary>
        /// 买体力，判定顺序：商品不存在 → 钻石不足 → 买完超过购买后体力上限。
        /// 免费时用掉一次免费次数、不发钻石变化事件；付费时扣钻、阶梯进一档（末档封顶）。体力可以超过自然恢复上限。
        /// </summary>
        private MergeRejection BuyStamina(MergeState state, int productId, List<MergeEvent> events)
        {
            var shop = Rules.Shop;
            if (productId != shop.StaminaProductId)
                return MergeRejection.ProductNotFound;
            var offer = StaminaOffer(Rules, state);
            if (state.Diamond < offer.Price)
                return MergeRejection.NotEnoughDiamond;
            if ((long)state.Stamina + shop.StaminaPerPurchase > shop.StaminaCapAfterPurchase)
                return MergeRejection.StaminaCapReached;

            if (offer.Free)
            {
                state.StaminaFreeUsed++;
            }
            else
            {
                SpendResource(state, RewardType.Diamond, offer.Price, -1, events);
                state.StaminaPriceTier = Math.Min(state.StaminaPriceTier + 1, shop.StaminaPrices.Count - 1);
            }
            GainResource(state, RewardType.Stamina, shop.StaminaPerPurchase, -1, events);
            return MergeRejection.None;
        }

        /// <summary>逻辑时间所在的货架刷新点序号：floor(逻辑时间 / 刷新间隔)，对齐 Unix 时间网格。</summary>
        public static long ShelfRefreshPoint(MergeShopSettings shop, long logicalTime) =>
            FloorDivide(logicalTime, shop.Shelf.RefreshSeconds);

        /// <summary>逻辑时间之后的下一个刷新点（Unix 秒）：货架在这一刻过期。</summary>
        public static long NextShelfRefreshTime(MergeShopSettings shop, long logicalTime) =>
            (ShelfRefreshPoint(shop, logicalTime) + 1) * shop.Shelf.RefreshSeconds;

        /// <summary>货架已解锁：经营日不小于商城配置的货架解锁经营日。</summary>
        public static bool IsShelfUnlocked(MergeRules rules, IMergeQuery state) => IsShelfUnlocked(rules.Shop, state.Day);

        /// <summary>
        /// 货架在经营日 <paramref name="day"/> 是否已解锁。界面按显示的经营日判定（换天表现落地前仍是前一天）时用这个重载。
        /// </summary>
        public static bool IsShelfUnlocked(MergeShopSettings shop, int day) => day >= shop.Shelf.UnlockDay;

        /// <summary>
        /// 货架过期（需要商城结算）：还没生成过，或所属刷新点早于当前刷新点。
        /// <paramref name="state"/> 须已结算到要判定的时间（界面用 <see cref="Project"/>）；不看是否已解锁。
        /// </summary>
        public static bool IsShelfExpired(MergeRules rules, IMergeQuery state) =>
            state.ShelfRevision == 0 || state.ShelfRefreshPoint < ShelfRefreshPoint(rules.Shop, state.LogicalTime);

        /// <summary>商城结算，判定顺序：货架未解锁 → 无需结算（没过期）。成功时重新生成货架，版本加 1，所属刷新点取当前值，付费刷新次数归零。</summary>
        private MergeRejection SettleShop(MergeState state, List<MergeEvent> events, ref MergeRandom random)
        {
            if (!IsShelfUnlocked(Rules, state))
                return MergeRejection.ShelfLocked;
            if (!IsShelfExpired(Rules, state))
                return MergeRejection.NothingToSettle;

            state.ShelfRefreshPoint = ShelfRefreshPoint(Rules.Shop, state.LogicalTime);
            state.ShelfPaidRefreshes = 0;
            RegenerateShelf(state, paid: false, events, ref random);
            return MergeRejection.None;
        }

        /// <summary>
        /// 货架一格的当前价（<paramref name="slot"/> 为 0–5）：原价是棋子表的商城钻石价；首购折扣不为 0 时
        /// max(1, 原价 × 折扣万分比 / 10000)，向下取整。货架还没生成过（这一格没有棋子）时价为 -1。
        /// </summary>
        public static MergeShelfPrice ShelfSlotPrice(MergeRules rules, IMergeQuery state, int slot)
        {
            int piece = state.ShelfPieces[slot];
            if (piece == 0)
                return new MergeShelfPrice(-1, discounted: false);

            int original = rules.Pieces[piece].ShopDiamondPrice;
            int discount = state.ShelfFirstDiscounts[slot];
            int price = discount == 0
                ? original
                : (int)Math.Max(1, (long)original * discount / MergeShopSettings.BasisPoints);
            return new MergeShelfPrice(price, discount != 0);
        }

        /// <summary>付费刷新的当前价：刷新阶梯价的第“付费刷新次数”项（末档封顶，商城结算后回第一档）。</summary>
        public static int ShelfRefreshPrice(MergeRules rules, IMergeQuery state) =>
            rules.Shop.Shelf.RefreshPrices[state.ShelfPaidRefreshes];

        /// <summary>
        /// 棋子 <paramref name="pieceId"/> 是否在货架上在售：货架已解锁、没过期，有一格棋子相同且剩余可买数大于 0；
        /// 在售时给出下标最小的那一格、它的当前价与货架版本。<paramref name="state"/> 须已结算到要判定的时间（界面用 <see cref="Project"/>）。
        /// </summary>
        public static bool TryFindShelfSale(MergeRules rules, IMergeQuery state, int pieceId, out MergeShelfSale sale)
        {
            sale = default;
            if (pieceId == 0 || !IsShelfUnlocked(rules, state) || IsShelfExpired(rules, state))
                return false;

            for (int slot = 0; slot < MergeShopSettings.ShelfSlots; slot++)
            {
                if (state.ShelfPieces[slot] != pieceId || state.ShelfRemaining[slot] == 0)
                    continue;
                sale = new MergeShelfSale(slot, ShelfSlotPrice(rules, state, slot).Price, state.ShelfRevision);
                return true;
            }
            return false;
        }

        /// <summary>买货架棋子、付费刷新共用的前两条判定：货架未解锁 → 货架已变化（过期，或版本不是 <paramref name="revision"/>）。</summary>
        private MergeRejection CheckShelf(MergeState state, int revision)
        {
            if (!IsShelfUnlocked(Rules, state))
                return MergeRejection.ShelfLocked;
            return IsShelfExpired(Rules, state) || revision != state.ShelfRevision
                ? MergeRejection.ShelfChanged
                : MergeRejection.None;
        }

        /// <summary>
        /// 买货架棋子，判定顺序：货架未解锁 → 货架已变化 → 商品不存在（格下标不在 0–5）→ 已售罄 → 钻石不足。
        /// 成功时扣当前价，剩余可买数减 1，首购折扣清零，棋子进临时奖励仓（来源格 -1）。
        /// </summary>
        private MergeRejection BuyShelfPiece(MergeState state, int revision, int slot, List<MergeEvent> events)
        {
            var rejection = CheckShelf(state, revision);
            if (rejection != MergeRejection.None)
                return rejection;
            if ((uint)slot >= MergeShopSettings.ShelfSlots)
                return MergeRejection.ProductNotFound;
            if (state.ShelfRemaining[slot] == 0)
                return MergeRejection.SoldOut;
            int price = ShelfSlotPrice(Rules, state, slot).Price;
            if (state.Diamond < price)
                return MergeRejection.NotEnoughDiamond;

            SpendResource(state, RewardType.Diamond, price, -1, events);
            state.ShelfRemaining[slot]--;
            state.ShelfFirstDiscounts[slot] = 0;
            int piece = state.ShelfPieces[slot];
            state.RewardDepot.Add(piece);
            events.Add(new MergeEvent(MergeEventKind.RewardStored, -1, -1, piece, 1));
            return MergeRejection.None;
        }

        /// <summary>
        /// 付费刷新货架，判定顺序：货架未解锁 → 货架已变化 → 钻石不足。
        /// 成功时扣当前刷新价，付费刷新次数加 1（末档封顶），重新生成货架：版本加 1，所属刷新点不变。
        /// </summary>
        private MergeRejection RefreshShelf(MergeState state, int revision, List<MergeEvent> events, ref MergeRandom random)
        {
            var rejection = CheckShelf(state, revision);
            if (rejection != MergeRejection.None)
                return rejection;
            int price = ShelfRefreshPrice(Rules, state);
            if (state.Diamond < price)
                return MergeRejection.NotEnoughDiamond;

            SpendResource(state, RewardType.Diamond, price, -1, events);
            state.ShelfPaidRefreshes = Math.Min(state.ShelfPaidRefreshes + 1, Rules.Shop.Shelf.RefreshPrices.Count - 1);
            RegenerateShelf(state, paid: true, events, ref random);
            return MergeRejection.None;
        }

        /// <summary>按 spec #200「货架生成」七步重新生成 6 格，版本加 1 并发出货架已刷新事件。随机数按步骤的书写顺序取用。</summary>
        private void RegenerateShelf(MergeState state, bool paid, List<MergeEvent> events, ref MergeRandom random)
        {
            var shelf = Rules.Shop.Shelf;
            const int slots = MergeShopSettings.ShelfSlots;
            var pieces = state.ShelfPieces;

            // 1. 候选：在场订单的当前需求按订单序列、需求顺序遍历，缺口 ≥ 1 的棋子按首次出现排列，同一棋子只留一条，
            // 任一处缺口为 1 就标“只差一个”；再去掉不可售的。不取随机数。
            var candidates = new List<(int Piece, bool LastOne)>();
            var orderIds = Rules.Days[state.Day - 1].OrderIds;
            foreach (int index in MergeOrders.Active(Rules, state))
            {
                var needs = MergeOrders.Needs(Rules, state, orderIds[index]);
                var owned = OrderProgress(Rules, state, orderIds[index]).Owned;
                for (int i = 0; i < needs.Count; i++)
                {
                    int gap = needs[i].Count - owned[i];
                    if (gap < 1)
                        continue;
                    int piece = needs[i].PieceId;
                    int at = candidates.FindIndex(candidate => candidate.Piece == piece);
                    if (at < 0)
                        candidates.Add((piece, gap == 1));
                    else if (gap == 1)
                        candidates[at] = (piece, true);
                }
            }
            candidates.RemoveAll(candidate => !IsShelfSellable(candidate.Piece));

            if (candidates.Count == 0)
            {
                // 2. 没有候选：兜底池里可售的棋子（去重，按配置顺序）洗牌后取前 6 个。
                var pool = shelf.FallbackPool.Where(IsShelfSellable).Distinct().ToArray();
                Shuffle(pool, ref random);
                Array.Copy(pool, pieces, slots);
            }
            else
            {
                // 3. 第 0 格：从“只差一个”的候选里等概率取一个，没有就从全部候选里取；1 次随机数。
                var lastOnes = candidates.Where(candidate => candidate.LastOne).ToList();
                var firstPick = lastOnes.Count > 0 ? lastOnes : candidates;
                pieces[0] = firstPick[random.Next(firstPick.Count)].Piece;

                // 4. 第 1–5 格：按权重取候选（1 次），再取 1 次与卖低一级的概率比较（无论低一级是否存在都取）。
                var weights = candidates.Select(candidate => candidate.LastOne ? shelf.LastOneWeight : 1).ToArray();
                for (int slot = 1; slot < slots; slot++)
                {
                    int candidate = candidates[PickWeighted(weights, ref random)].Piece;
                    bool lower = random.Next(MergeShopSettings.BasisPoints) < shelf.LowerLevelChance;
                    int below = Rules.LowerLevelOf(candidate);
                    pieces[slot] = lower && below != 0 && IsShelfSellable(below) ? below : candidate;
                }
            }

            // 5. 去重：保留每个棋子第一次出现的格，其余重复格按兜底池配置顺序换成货架上还没有的可售棋子。不取随机数。
            var shown = new HashSet<int>();
            var duplicates = new List<int>();
            for (int slot = 0; slot < slots; slot++)
            {
                if (!shown.Add(pieces[slot]))
                    duplicates.Add(slot);
            }
            int next = 0;
            foreach (int slot in duplicates)
            {
                while (!IsShelfSellable(shelf.FallbackPool[next]) || shown.Contains(shelf.FallbackPool[next]))
                    next++;
                pieces[slot] = shelf.FallbackPool[next];
                shown.Add(pieces[slot]);
            }

            // 6. 剩余可买数取限购，首购折扣清零（第 7 步再抽）。
            for (int slot = 0; slot < slots; slot++)
            {
                state.ShelfRemaining[slot] = shelf.PurchaseLimits[slot];
                state.ShelfFirstDiscounts[slot] = 0;
            }

            // 7. 折扣：按权重抽打折格数（1 次）；不为 0 时把 6 格下标洗牌取前几格，每格按权重抽一档折扣（各 1 次）。
            int discounted = PickWeighted(shelf.DiscountSlotWeights, ref random);
            if (discounted > 0)
            {
                var order = Enumerable.Range(0, slots).ToArray();
                Shuffle(order, ref random);
                var tierWeights = shelf.Discounts.Select(tier => tier.Weight).ToArray();
                for (int i = 0; i < discounted; i++)
                    state.ShelfFirstDiscounts[order[i]] = shelf.Discounts[PickWeighted(tierWeights, ref random)].Discount;
            }

            state.ShelfRevision = checked(state.ShelfRevision + 1);
            events.Add(new MergeEvent(MergeEventKind.ShelfRefreshed, -1, -1, paid ? 1 : 0, state.ShelfRevision));
        }

        private bool IsShelfSellable(int pieceId) => Rules.Pieces[pieceId].ShelfSellable;

        /// <summary>Fisher–Yates 洗牌：从末位往前，每一位（含第 0 位）取一次随机数，与 [0, 该位] 中的一位互换。</summary>
        private static void Shuffle(int[] items, ref MergeRandom random)
        {
            for (int i = items.Length - 1; i >= 0; i--)
            {
                int j = random.Next(i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
        }

        /// <summary>按权重抽一个下标；货架各处的权重和由规则配置校验保证为正，不会返回 -1。</summary>
        private static int PickWeighted(IReadOnlyList<int> weights, ref MergeRandom random) =>
            PickWeighted(weights, weight => weight, ref random);

        /// <summary>
        /// 加权抽取的唯一实现：权重和为 0 时返回 -1，不取随机数；否则取 1 次随机数，
        /// 逐项减去权重直到落入区间，零权重项被跳过。权重都不为负。
        /// </summary>
        internal static int PickWeighted<T>(IReadOnlyList<T> items, Func<T, int> weight, ref MergeRandom random)
        {
            int total = 0;
            foreach (var item in items)
                total = checked(total + weight(item));
            if (total <= 0)
                return -1;
            int roll = random.Next(total);
            int index = 0;
            while (roll >= weight(items[index]))
                roll -= weight(items[index++]);
            return index;
        }

        private MergeRejection Drag(MergeState state, int source, int target, List<MergeEvent> events,
            ref MergeRandom random)
        {
            // 开局教学合成反着拖也按正向结算，要在拖拽准入之前换向：反向的源格通常是拖不动的半遮罩格。
            if (IsReversedOpeningMerge(state, source, target))
                (source, target) = (target, source);
            var rejection = MergeCellAccess.CheckDrag(Rules, state, source, target);
            if (rejection != MergeRejection.None)
                return rejection;

            // 判定顺序：移动 → 合成 → 交换。格子状态和发射器状态跟着棋子走。
            int moving = state.Pieces[source];
            int resting = state.Pieces[target];
            if (resting == 0)
            {
                state.Swap(source, target);
                events.Add(new MergeEvent(MergeEventKind.PieceMoved, source, target, moving, 0));
                return MergeRejection.None;
            }

            if (MergeCellAccess.Merges(Rules, state, source, target))
            {
                int result = Rules.Pieces[moving].MergeResultId;
                Merge(state, source, target, result, events);
                UnmaskLastOpeningTarget(state, target, result, events);
                DropAfterMerge(state, target, Rules.Pieces[result], events, ref random);
                StartParty(state, target, Rules.Pieces[result], events);
                return MergeRejection.None;
            }

            if (!Allows(state, target, CellAction.Move))
                return Allows(state, target, CellAction.Merge) ? MergeRejection.CannotMerge : MergeRejection.TargetLocked;

            state.Swap(source, target);
            events.Add(new MergeEvent(MergeEventKind.PiecesSwapped, source, target, moving, resting));
            return MergeRejection.None;
        }

        /// <summary>第 1 天把某组开局教学合成（<see cref="MergeSettings.OpeningMerges"/>）从目标格拖到源格：两格都是该组棋子，且正向可以合成。</summary>
        private bool IsReversedOpeningMerge(MergeState state, int source, int target)
        {
            if (state.Day != FirstDay)
                return false;
            foreach (var merge in Rules.Settings.OpeningMerges)
            {
                int from = merge.SourceY * state.Width + merge.SourceX;
                int to = merge.TargetY * state.Width + merge.TargetX;
                if (source == to && target == from && state.Pieces[from] == merge.PieceId &&
                    state.Pieces[to] == merge.PieceId && MergeCellAccess.CanMerge(Rules, state, from, to))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 开局教学合成的最后一组（正式表第三组）要靠前几组的落点解开目标格的遮罩，玩家在别处合成时会解不开：
        /// 第 1 天合出这组棋子时，目标格还是盖着同种棋子的普通遮罩就解开，保证能接着合。
        /// </summary>
        private void UnmaskLastOpeningTarget(MergeState state, int cause, int result, List<MergeEvent> events)
        {
            var merges = Rules.Settings.OpeningMerges;
            if (state.Day != FirstDay || merges.Count == 0 || merges[merges.Count - 1].PieceId != result)
                return;
            int target = merges[merges.Count - 1].TargetY * state.Width + merges[merges.Count - 1].TargetX;
            if (state.States[target] == CellState.NormalMask && state.Pieces[target] == result)
                Unmask(state, target, cause, events);
        }

        /// <summary>该格当前的格子状态是否允许这个动作，见 <see cref="MergeCellAccess"/>。</summary>
        private bool Allows(MergeState state, int cell, CellAction action) =>
            MergeCellAccess.Allows(Rules, state.States[cell], action);

        private void Merge(MergeState state, int source, int target, int result, List<MergeEvent> events)
        {
            state.Put(source, 0, CellState.Empty);
            state.Put(target, result, state.States[target]);
            events.Add(new MergeEvent(MergeEventKind.PiecesMerged, source, target, result, 0));
            // 半遮罩格被同 ID 棋子合成后转为普通格。
            if (Rules.CellStates[state.States[target]].NextState is CellState revealed)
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
        /// 按合成结果的掉落配置加权抽一次：抽中的棋子落在离目标格最近的空格，是否带气泡按该掉落项的配置；
        /// 没有空格时棋子不带气泡进临时奖励仓。
        /// </summary>
        private void DropAfterMerge(MergeState state, int target, MergePiece result, List<MergeEvent> events,
            ref MergeRandom random)
        {
            int pick = PickWeighted(result.AfterMergeDrops, entry => entry.Weight, ref random);
            if (pick < 0)
                return;
            var drop = result.AfterMergeDrops[pick];
            if (drop.PieceId == 0)
                return;

            int cell = MergeCellAccess.NearestEmpty(state, target);
            if (cell < 0)
            {
                state.RewardDepot.Add(drop.PieceId);
                events.Add(new MergeEvent(MergeEventKind.RewardStored, target, -1, drop.PieceId, 1));
                return;
            }

            state.Put(cell, drop.PieceId, drop.IsBubble ? CellState.Bubble : CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.PieceSpawned, target, cell, drop.PieceId, drop.IsBubble ? 1 : 0));
        }

        /// <summary>
        /// 升级派对（spec #595）：开放日起，拖动合成的结果达到触发等级、且这个等级还没触发过时触发一次，没有可升级的棋子也记为已触发。
        /// 在解遮罩和合成后掉落之后执行：普通格上没留给在场订单、低于目标等级的普通产品，按格子下标升序原位换成同链目标等级，
        /// 链不够高时换成链顶。升级不算合成：不解遮罩、不掉落，也不再触发派对。
        /// </summary>
        private void StartParty(MergeState state, int source, MergePiece result, List<MergeEvent> events)
        {
            var settings = Rules.Settings;
            if (state.Day < settings.PartyUnlockDay || result.Level < settings.PartyTriggerLevel ||
                state.PartyLevels.Contains(result.Level))
                return;

            state.PartyLevels.Add(result.Level);
            var reserved = MergeOrders.Reserve(Rules, state).Cells;
            var upgrades = new List<MergeEvent>();
            for (int cell = 0; cell < state.Pieces.Length; cell++)
            {
                if (state.States[cell] != CellState.Normal || reserved.Contains(cell))
                    continue;
                var piece = PieceAt(state, cell);
                if (piece.Kind != PieceKind.Product)
                    continue;
                var upgraded = piece;
                while (upgraded.Level < settings.PartyTargetLevel && upgraded.MergeResultId != 0)
                    upgraded = Rules.Pieces[upgraded.MergeResultId];
                if (upgraded.Level <= piece.Level)
                    continue;

                state.Put(cell, upgraded.Id, CellState.Normal);
                upgrades.Add(new MergeEvent(MergeEventKind.PartyPieceUpgraded, source, cell, upgraded.Id, piece.Id));
            }
            events.Add(new MergeEvent(MergeEventKind.PartyStarted, source, -1, result.Id, upgrades.Count));
            events.AddRange(upgrades);
        }

        /// <summary>格上的棋子；只在准入通过（格上有棋子）后调用。</summary>
        private MergePiece PieceAt(MergeState state, int cell) => Rules.Pieces[state.Pieces[cell]];

        private MergeRejection TapEmitter(MergeState state, int cell, List<MergeEvent> events, ref MergeRandom random)
        {
            var rejection = MergeCellAccess.CheckEmitter(Rules, state, cell);
            if (rejection != MergeRejection.None)
                return rejection;

            if (state.ChargeEndTime(cell) != 0)
                return MergeRejection.EmitterCharging;
            int target = MergeCellAccess.NearestEmpty(state, cell);
            if (target < 0)
                return MergeRejection.BoardFull;
            int cost = PieceAt(state, cell).Emitter.Mode == EmitMode.Auto
                ? Rules.Settings.AutoEmitterStaminaCost
                : Rules.Settings.EmitterStaminaCost;
            if (state.Stamina < cost)
                return MergeRejection.NotEnoughStamina;

            // 首件固定：指定经营日第一次点还没用过的指定发射器，整局只用一次。
            var first = Rules.Settings.FirstEmission;
            bool guaranteed = first != null && !state.FirstEmissionUsed && state.Day == first.Day &&
                state.Pieces[cell] == first.EmitterId && state.Emitters[cell] == null;
            state.FirstEmissionUsed |= guaranteed;
            Emit(state, cell, target, cost, events, ref random, guaranteed ? first.PieceId : 0);
            return MergeRejection.None;
        }

        /// <summary>
        /// 自动补位：先通过 <see cref="MergeCellAccess.CanAutoEmit"/>（否则拒绝 <see cref="MergeRejection.NothingToEmit"/>），
        /// 再按格子下标遍历可补位的自动发射器，八邻格按 X、再按 Y 逐个空格产出一件，直到邻格没有空格或次数用尽；
        /// 每件按杂项表扣体力，不够时整轮停止，已产出的保留。全部发射器共用这条指令的随机流，后处理的看得到先处理的产物。
        /// </summary>
        private MergeRejection AutoEmit(MergeState state, List<MergeEvent> events, ref MergeRandom random)
        {
            if (!MergeCellAccess.CanAutoEmit(Rules, state))
                return MergeRejection.NothingToEmit;

            int cost = Rules.Settings.AutoEmitterStaminaCost;
            for (int cell = 0; cell < state.Pieces.Length; cell++)
            {
                if (!MergeCellAccess.IsReadyAutoEmitter(Rules, state, cell))
                    continue;
                foreach (int target in MergeCellAccess.Neighbours(state, cell))
                {
                    // 每件之前重新判定：次数用完（或耗尽换成了别的棋子）就换下一个发射器。
                    if (!MergeCellAccess.IsReadyAutoEmitter(Rules, state, cell))
                        break;
                    if (!MergeCellAccess.IsEmpty(state, target))
                        continue;
                    if (state.Stamina < cost)
                        return MergeRejection.None;
                    Emit(state, cell, target, cost, events, ref random);
                }
            }
            return MergeRejection.None;
        }

        /// <summary>
        /// 发射器产出一件到空格 <paramref name="target"/>：扣体力，用编号最小、还有次数的那一层（该层第一次被使用时起计充能），
        /// 从掉落袋抽取；配置了耗尽棋子且各层次数都用完时换成耗尽棋子，格子保持原状态。调用方已确认还有次数、体力够。
        /// <paramref name="fixedPiece"/> 不为 0 时从掉落袋取这种棋子（调用方保证袋里有），不取随机数。
        /// </summary>
        private void Emit(MergeState state, int cell, int target, int cost, List<MergeEvent> events, ref MergeRandom random,
            int fixedPiece = 0)
        {
            var rule = PieceAt(state, cell).Emitter;
            var emitter = state.Emitters[cell];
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
            int layer = Array.FindIndex(emitter.Uses, uses => uses > 0);

            SpendResource(state, RewardType.Stamina, cost, cell, events);
            // 每层从第一次被使用的时间开始计时，满一个充能周期后恢复满次数。
            if (emitter.Uses[layer] == rule.UsesPerLayer)
                emitter.ChargeEnds[layer] = state.LogicalTime + rule.ChargeSeconds;
            emitter.Uses[layer]--;

            int produced = DrawFromBag(emitter, rule, fixedPiece, ref random);
            bool depleted = rule.DepletedPieceId != 0 && Array.TrueForAll(emitter.Uses, uses => uses == 0);
            state.Put(target, produced, CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.PieceSpawned, cell, target, produced, 0));
            if (depleted)
            {
                // 耗尽不是格子状态的变化路径：格子状态不动，只换棋子、丢掉发射器状态。
                state.Pieces[cell] = rule.DepletedPieceId;
                state.Emitters[cell] = null;
                events.Add(new MergeEvent(MergeEventKind.EmitterDepleted, cell, cell, rule.DepletedPieceId, 0));
            }
        }

        /// <summary>从掉落袋不放回地抽一个（<paramref name="fixedPiece"/> 不为 0 时取这种棋子），抽空后补满。</summary>
        private static int DrawFromBag(EmitterState emitter, MergeEmitterRule rule, int fixedPiece, ref MergeRandom random)
        {
            if (emitter.Bag == null)
            {
                emitter.Bag = new int[rule.DropBag.Count];
                for (int i = 0; i < emitter.Bag.Length; i++)
                    emitter.Bag[i] = rule.DropBag[i].Count;
            }

            // 恢复校验保证非空袋的剩余合计为正，抽空即置 null，所以不会返回 -1。
            int entry = fixedPiece == 0 ? PickWeighted(emitter.Bag, ref random) : 0;
            while (fixedPiece != 0 && rule.DropBag[entry].PieceId != fixedPiece)
                entry++;
            emitter.Bag[entry]--;
            if (Array.TrueForAll(emitter.Bag, count => count == 0))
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
            var rejection = MergeCellAccess.CheckEmitter(Rules, state, cell);
            if (rejection != MergeRejection.None)
                return rejection;
            var piece = PieceAt(state, cell);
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
        /// <paramref name="state"/> 须已结算到要报价的时间；该格不是正在充能的发射器或格子状态不允许激活时返回 -1。
        /// </summary>
        public static int SkipChargePrice(MergeRules rules, IMergeQuery state, int cell)
        {
            long end = state.ChargeEndTime(cell);
            if (end == 0 || !MergeCellAccess.Allows(rules, state.States[cell], CellAction.Activate))
                return -1;

            var settings = rules.Settings;
            if (state.SkipChargeCount < settings.SkipChargePrices.Count)
                return settings.SkipChargePrices[state.SkipChargeCount];

            var rule = rules.Pieces[state.Cells[cell]].Emitter;
            long scaled = rule.SkipChargeFactor * (end - state.LogicalTime);
            long price = (scaled + rule.ChargeSeconds - 1) / rule.ChargeSeconds;
            return (int)Math.Max(settings.SkipChargeMinPrice, price);
        }

        /// <summary>释放气泡的钻石价：棋子的气泡释放价，最低 1。该格不是气泡时返回 -1。</summary>
        public static int BubbleReleasePrice(MergeRules rules, IMergeQuery state, int cell) =>
            state.States[cell] == CellState.Bubble
                ? Math.Max(1, rules.Pieces[state.Cells[cell]].BubbleReleasePrice)
                : -1;

        /// <summary>气泡释放后的格子状态；格子状态表气泡行的下一状态必填，装配时已校验。</summary>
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
            events.Add(new MergeEvent(MergeEventKind.BubbleReleased, cell, cell, state.Pieces[cell], 0));
            return MergeRejection.None;
        }

        private MergeRejection PopBubble(MergeState state, int cell, List<MergeEvent> events)
        {
            var rejection = FindBubble(state, cell);
            if (rejection != MergeRejection.None)
                return rejection;

            events.Add(new MergeEvent(MergeEventKind.BubblePopped, cell, cell, state.Pieces[cell], 0));
            state.Put(cell, 0, CellState.Empty);
            int gold = Rules.Settings.BubblePopGold;
            if (gold > 0)
                GainResource(state, RewardType.Gold, gold, cell, events);
            return MergeRejection.None;
        }

        private MergeRejection CollectResource(MergeState state, int cell, List<MergeEvent> events)
        {
            var rejection = MergeCellAccess.CheckResource(Rules, state, cell);
            if (rejection != MergeRejection.None)
                return rejection;

            var piece = PieceAt(state, cell);
            state.Put(cell, 0, CellState.Empty);
            events.Add(new MergeEvent(MergeEventKind.PieceCollected, cell, -1, piece.Id, 0));
            GainResource(state, piece.ResourceType.Value, piece.ResourceValue, cell, events);
            return MergeRejection.None;
        }

        private static MergeRejection ClaimReward(MergeState state, int pieceId, List<MergeEvent> events)
        {
            int stored = state.RewardDepot.LastIndexOf(pieceId);
            if (stored < 0)
                return MergeRejection.NotInDepot;
            int target = MergeCellAccess.FirstEmpty(state);
            if (target < 0)
                return MergeRejection.BoardFull;

            state.RewardDepot.RemoveAt(stored);
            state.Put(target, pieceId, CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.RewardClaimed, -1, target, pieceId, 0));
            return MergeRejection.None;
        }

        /// <summary>出售或删除格子状态允许处置的棋子，记下撤销信息并覆盖上一条。</summary>
        private MergeRejection DisposePiece(MergeState state, int cell, PieceDisposal disposal, List<MergeEvent> events)
        {
            var rejection = MergeCellAccess.CheckDispose(Rules, state, cell, disposal);
            if (rejection != MergeRejection.None)
                return rejection;

            var piece = PieceAt(state, cell);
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
            if (!MergeCellAccess.IsEmpty(state, cell))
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
            var rejection = MergeCellAccess.CheckPiece(Rules, state, cell, CellAction.Store);
            if (rejection != MergeRejection.None)
                return rejection;
            var piece = PieceAt(state, cell);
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
                target = MergeCellAccess.FirstEmpty(state);
                if (target < 0)
                    return MergeRejection.BoardFull;
            }
            else if ((uint)target >= (uint)state.Pieces.Length)
            {
                return MergeRejection.CellOutOfBounds;
            }
            else if (!MergeCellAccess.IsEmpty(state, target))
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

        private MergeRejection GmPutPiece(MergeState state, int cell, int pieceId, int bubble,
            List<MergeEvent> events)
        {
            if (cell == MergeCommand.FirstEmptyCell)
            {
                cell = MergeCellAccess.FirstEmpty(state);
                if (cell < 0)
                    return MergeRejection.BoardFull;
            }
            else if ((uint)cell >= (uint)state.Pieces.Length)
            {
                return MergeRejection.CellOutOfBounds;
            }
            if (!MergeCellAccess.IsEmpty(state, cell) || !Rules.Pieces.TryGetValue(pieceId, out var piece) || (uint)bubble > 1 ||
                bubble == 1 && piece.Kind == PieceKind.Tool)
                return MergeRejection.GmInvalid;

            state.Put(cell, pieceId, bubble == 1 ? CellState.Bubble : CellState.Normal);
            events.Add(new MergeEvent(MergeEventKind.PieceSpawned, -1, cell, pieceId, bubble));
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

        private MergeRejection GmAddAssistStars(MergeState state, int count, List<MergeEvent> events)
        {
            if (!MergeAssist.IsUnlocked(Rules, state))
                return MergeRejection.AssistLocked;
            if (count < 1 || !MergeAssist.EarnsStar(Rules, state))
                return MergeRejection.GmInvalid;

            MergeAssist.AddStars(Rules, state, count, events);
            return MergeRejection.None;
        }

        /// <summary>
        /// 交付当天序列里的该 ID 订单，判定顺序：订单不存在 → 已完成 → 不在场 → 棋子不够。当前需求依次扣除：先扣棋盘上状态允许交付的格子（按 X、再按 Y），
        /// 不足再按背包位置升序扣，背包其余棋子前移。被拒绝时不扣任何棋子。
        /// 奖励按 <see cref="MergeOrders.Rewards"/> 的顺序发，之后按 <see cref="MergeAssist.EarnsStar"/> 加一颗应援星。
        /// </summary>
        private MergeRejection DeliverOrder(MergeState state, int orderId, List<MergeEvent> events)
        {
            int index = MergeOrders.IndexOf(Rules, state, orderId);
            if (index < 0)
                return MergeRejection.OrderNotFound;
            if (state.OrderDone[index])
                return MergeRejection.OrderCompleted;
            if (!MergeOrders.Active(Rules, state).Contains(index))
                return MergeRejection.OrderNotActive;
            if (!OrderProgress(Rules, state, orderId).Deliverable)
                return MergeRejection.NotEnoughPieces;

            var rewards = MergeOrders.Rewards(Rules, state, orderId);
            // 背包每个棋子在指令执行前的位置，随扣除一起前移。
            var slots = new List<int>(state.Backpack.Count);
            for (int i = 0; i < state.Backpack.Count; i++)
                slots.Add(i);
            foreach (var need in MergeOrders.Needs(Rules, state, orderId))
            {
                int left = need.Count;
                for (int x = 0; x < state.Width && left > 0; x++)
                {
                    for (int y = 0; y < state.Height && left > 0; y++)
                    {
                        int cell = y * state.Width + x;
                        if (state.Pieces[cell] != need.PieceId || !MergeCellAccess.CanSubmitOrder(Rules, state, cell))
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
            Grant(state, rewards, -1, events);
            if (MergeAssist.EarnsStar(Rules, state))
                MergeAssist.AddStars(Rules, state, 1, events);
            if (IsDayRewardReady(Rules, state))
            {
                state.DayRewardReady = true;
                events.Add(new MergeEvent(MergeEventKind.DayRewardReady, -1, -1, 0, state.Day));
            }
            return MergeRejection.None;
        }

        /// <summary>
        /// 订单进度：该 ID 订单的当前需求（<see cref="MergeOrders.Needs"/>）每项已有多少棋子，以及棋子够不够交付整单。
        /// 只看棋子；订单是否在当天序列里、是否已完成、是否在场由交付指令另行判断。
        /// </summary>
        public static MergeOrderProgress OrderProgress(MergeRules rules, IMergeQuery state, int orderId)
        {
            var needs = MergeOrders.Needs(rules, state, orderId);
            var owned = new int[needs.Count];
            bool deliverable = true;
            for (int i = 0; i < owned.Length; i++)
            {
                int pieceId = needs[i].PieceId;
                for (int cell = 0; cell < state.Cells.Count; cell++)
                {
                    if (state.Cells[cell] == pieceId && MergeCellAccess.CanSubmitOrder(rules, state, cell))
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
        /// 有明星日程的经营日，可领取还要求已拍下当天照片（见 <see cref="IsDayRewardReady"/>）。
        /// 最后一个配置日不换天：只发日奖励，经营日不变，标记全部完成。
        /// </summary>
        private MergeRejection ClaimDayReward(MergeState state, List<MergeEvent> events)
        {
            if (!state.DayRewardReady)
                return MergeRejection.DayRewardNotReady;

            var finished = Rules.Days[state.Day - 1];
            state.DayRewardReady = false;
            if (state.Day == Rules.Days.Count)
            {
                state.AllDaysCompleted = true;
                events.Add(new MergeEvent(MergeEventKind.AllDaysCompleted, finished.Day, -1, 0, state.Day));
                Grant(state, finished.Rewards, -1, events);
                return MergeRejection.None;
            }

            state.Day++;
            state.AssistBoxesToday = 0;
            MergeOrders.Load(Rules, state);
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

        /// <summary>奖励、资源棋子和商城购买带来的体力可以超过自然恢复上限。</summary>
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
