using System;
using System.Collections.Generic;
using System.IO;

namespace DGame.SharedGameplay
{
    /// <summary>一个发射器用过之后的状态。没有这份状态的发射器是全新的：每层次数都满，掉落袋也是满的。</summary>
    internal sealed class EmitterState
    {
        /// <summary>每层剩余次数。</summary>
        public int[] Uses;
        /// <summary>每层恢复满次数的逻辑时间；0 为这一层没有在充能。</summary>
        public long[] ChargeEnds;
        /// <summary>掉落袋每一项的剩余个数，顺序同棋子表；null 为满袋。</summary>
        public int[] Bag;

        public EmitterState Clone() => new EmitterState
        {
            Uses = (int[])Uses.Clone(),
            ChargeEnds = (long[])ChargeEnds.Clone(),
            Bag = (int[])Bag?.Clone()
        };
    }

    /// <summary>玩家玩法状态。只由 <see cref="MergeGame"/> 修改；宿主通过 <see cref="IMergeQuery"/> 读取。</summary>
    internal sealed class MergeState : IMergeQuery
    {
        public int Width { get; }
        public int Height { get; }
        public int Seed { get; set; }
        public long LogicalTime { get; set; }
        public int Day { get; set; }
        public int[] Pieces { get; }
        public CellState[] States { get; }
        public EmitterState[] Emitters { get; }
        public int Stamina { get; set; }
        public int Gold { get; set; }
        public int Diamond { get; set; }
        public long StaminaAnchor { get; set; }
        public List<int> RewardDepot { get; } = new List<int>();
        public int SkipChargeCount { get; set; }
        public int BackpackCapacity { get; set; }
        public List<int> Backpack { get; } = new List<int>();
        /// <summary>最近一次出售或删除的棋子，0 为没有可撤销的处置。</summary>
        public int UndoPiece { get; set; }
        public int UndoCell { get; set; }
        /// <summary>那次处置得到的金币，撤销时扣回；删除为 0。</summary>
        public int UndoGold { get; set; }
        /// <summary>当天订单是否已完成，顺序同日奖励表当天的订单序列。</summary>
        public bool[] OrderDone { get; set; } = Array.Empty<bool>();
        /// <summary>当天各单定下的可变需求棋子，0 为需求固定；与 <see cref="OrderDone"/> 等长同序。</summary>
        public int[] OrderFirstNeeds { get; set; } = Array.Empty<int>();
        public bool DayRewardReady { get; set; }
        public bool AllDaysCompleted { get; set; }
        public bool FirstEmissionUsed { get; set; }
        public List<SchedulePhoto> Photos { get; private set; } = new List<SchedulePhoto>();
        IReadOnlyList<SchedulePhoto> IMergeQuery.Photos => Photos;
        public int StaminaFreeUsed { get; set; }
        public int StaminaPriceTier { get; set; }
        public long StaminaPriceDay { get; set; }
        public int ShelfRevision { get; set; }
        public long ShelfRefreshPoint { get; set; }
        public int ShelfPaidRefreshes { get; set; }
        /// <summary>货架每格的棋子 ID，固定 <see cref="MergeShopSettings.ShelfSlots"/> 格；没生成过为 0。</summary>
        public int[] ShelfPieces { get; } = new int[MergeShopSettings.ShelfSlots];
        public int[] ShelfRemaining { get; } = new int[MergeShopSettings.ShelfSlots];
        public int[] ShelfFirstDiscounts { get; } = new int[MergeShopSettings.ShelfSlots];
        public int AssistStars { get; set; }
        public int AssistBoxes { get; set; }
        public int AssistBoxesToday { get; set; }

        /// <summary>已经触发过升级派对的等级，按触发先后。</summary>
        public List<int> PartyLevels { get; } = new List<int>();

        IReadOnlyList<int> IMergeQuery.PartyLevels => PartyLevels;
        IReadOnlyList<int> IMergeQuery.ShelfPieces => ShelfPieces;
        IReadOnlyList<int> IMergeQuery.ShelfRemaining => ShelfRemaining;
        IReadOnlyList<int> IMergeQuery.ShelfFirstDiscounts => ShelfFirstDiscounts;
        IReadOnlyList<bool> IMergeQuery.OrderDone => OrderDone;
        IReadOnlyList<int> IMergeQuery.OrderFirstNeeds => OrderFirstNeeds;
        IReadOnlyList<int> IMergeQuery.Backpack => Backpack;
        IReadOnlyList<int> IMergeQuery.Cells => Pieces;
        IReadOnlyList<CellState> IMergeQuery.States => States;
        IReadOnlyList<int> IMergeQuery.RewardDepot => RewardDepot;

        public MergeState(int width, int height)
        {
            if (width <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0)
                throw new ArgumentOutOfRangeException(nameof(height));

            Width = width;
            Height = height;
            Pieces = new int[checked(width * height)];
            States = new CellState[Pieces.Length];
            Emitters = new EmitterState[Pieces.Length];
        }

        public long ChargeEndTime(int cell)
        {
            var emitter = Emitters[cell];
            if (emitter == null)
                return 0;

            long earliest = long.MaxValue;
            for (int layer = 0; layer < emitter.Uses.Length; layer++)
            {
                if (emitter.Uses[layer] > 0)
                    return 0;
                earliest = Math.Min(earliest, emitter.ChargeEnds[layer]);
            }
            return earliest;
        }

        /// <summary>在格子上放一个新棋子（或清空）：发射器是全新的。</summary>
        public void Put(int cell, int piece, CellState state)
        {
            Pieces[cell] = piece;
            States[cell] = state;
            Emitters[cell] = null;
        }

        /// <summary>两格互换棋子，格子状态和发射器状态跟着棋子走。</summary>
        public void Swap(int a, int b)
        {
            (Pieces[a], Pieces[b]) = (Pieces[b], Pieces[a]);
            (States[a], States[b]) = (States[b], States[a]);
            (Emitters[a], Emitters[b]) = (Emitters[b], Emitters[a]);
        }

        public MergeState Clone()
        {
            var copy = new MergeState(Width, Height)
            {
                Seed = Seed,
                LogicalTime = LogicalTime,
                Day = Day,
                Stamina = Stamina,
                Gold = Gold,
                Diamond = Diamond,
                StaminaAnchor = StaminaAnchor,
                SkipChargeCount = SkipChargeCount,
                BackpackCapacity = BackpackCapacity,
                UndoPiece = UndoPiece,
                UndoCell = UndoCell,
                UndoGold = UndoGold,
                OrderDone = (bool[])OrderDone.Clone(),
                OrderFirstNeeds = (int[])OrderFirstNeeds.Clone(),
                DayRewardReady = DayRewardReady,
                AllDaysCompleted = AllDaysCompleted,
                FirstEmissionUsed = FirstEmissionUsed,
                Photos = new List<SchedulePhoto>(Photos),
                StaminaFreeUsed = StaminaFreeUsed,
                StaminaPriceTier = StaminaPriceTier,
                StaminaPriceDay = StaminaPriceDay,
                ShelfRevision = ShelfRevision,
                ShelfRefreshPoint = ShelfRefreshPoint,
                ShelfPaidRefreshes = ShelfPaidRefreshes,
                AssistStars = AssistStars,
                AssistBoxes = AssistBoxes,
                AssistBoxesToday = AssistBoxesToday
            };
            Array.Copy(ShelfPieces, copy.ShelfPieces, ShelfPieces.Length);
            Array.Copy(ShelfRemaining, copy.ShelfRemaining, ShelfRemaining.Length);
            Array.Copy(ShelfFirstDiscounts, copy.ShelfFirstDiscounts, ShelfFirstDiscounts.Length);
            copy.Backpack.AddRange(Backpack);
            Array.Copy(Pieces, copy.Pieces, Pieces.Length);
            Array.Copy(States, copy.States, States.Length);
            for (int i = 0; i < Emitters.Length; i++)
                copy.Emitters[i] = Emitters[i]?.Clone();
            copy.RewardDepot.AddRange(RewardDepot);
            copy.PartyLevels.AddRange(PartyLevels);
            return copy;
        }

        /// <summary>
        /// 全部玩法状态的确定序列化，存档、快照和摘要共用。
        /// 新增状态字段时同时改 <see cref="Read"/> 和 <see cref="Clone"/>。
        /// </summary>
        public byte[] Write()
        {
            using var buffer = new MemoryStream();
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(Width);
                writer.Write(Height);
                writer.Write(Seed);
                writer.Write(LogicalTime);
                writer.Write(Day);
                writer.Write(Stamina);
                writer.Write(Gold);
                writer.Write(Diamond);
                writer.Write(StaminaAnchor);
                for (int i = 0; i < Pieces.Length; i++)
                {
                    writer.Write(Pieces[i]);
                    writer.Write((byte)States[i]);
                    var emitter = Emitters[i];
                    writer.Write(emitter != null);
                    if (emitter == null)
                        continue;

                    writer.Write(emitter.Uses.Length);
                    for (int layer = 0; layer < emitter.Uses.Length; layer++)
                    {
                        writer.Write(emitter.Uses[layer]);
                        writer.Write(emitter.ChargeEnds[layer]);
                    }
                    writer.Write(emitter.Bag?.Length ?? 0);
                    foreach (int left in emitter.Bag ?? Array.Empty<int>())
                        writer.Write(left);
                }
                writer.Write(Photos.Count);
                foreach (var photo in Photos)
                {
                    writer.Write(photo.Day);
                    writer.Write(photo.Choice);
                    byte[] ink = photo.Ink?.Copy();
                    writer.Write(ink?.Length ?? 0);
                    if (ink != null) writer.Write(ink);
                }
                writer.Write(RewardDepot.Count);
                foreach (int piece in RewardDepot)
                    writer.Write(piece);
                writer.Write(SkipChargeCount);
                writer.Write(BackpackCapacity);
                writer.Write(Backpack.Count);
                foreach (int piece in Backpack)
                    writer.Write(piece);
                writer.Write(UndoPiece);
                writer.Write(UndoCell);
                writer.Write(UndoGold);
                writer.Write(OrderDone.Length);
                for (int i = 0; i < OrderDone.Length; i++)
                {
                    writer.Write(OrderDone[i]);
                    writer.Write(OrderFirstNeeds[i]);
                }
                writer.Write(DayRewardReady);
                writer.Write(AllDaysCompleted);
                writer.Write(FirstEmissionUsed);
                writer.Write(StaminaFreeUsed);
                writer.Write(StaminaPriceTier);
                writer.Write(StaminaPriceDay);
                writer.Write(ShelfRevision);
                writer.Write(ShelfRefreshPoint);
                writer.Write(ShelfPaidRefreshes);
                for (int slot = 0; slot < ShelfPieces.Length; slot++)
                {
                    writer.Write(ShelfPieces[slot]);
                    writer.Write(ShelfRemaining[slot]);
                    writer.Write(ShelfFirstDiscounts[slot]);
                }
                writer.Write(PartyLevels.Count);
                foreach (int level in PartyLevels)
                    writer.Write(level);
                writer.Write(AssistStars);
                writer.Write(AssistBoxes);
                writer.Write(AssistBoxesToday);
            }

            return buffer.ToArray();
        }

        public static MergeState Read(byte[] saved)
        {
            using var reader = new BinaryReader(new MemoryStream(saved, writable: false));
            long Left() => saved.Length - reader.BaseStream.Position;
            // 先核对长度再分配数组，避免按损坏的数量分配大数组。
            int Count(int bytesEach)
            {
                int count = reader.ReadInt32();
                if (count < 0 || (long)count * bytesEach > Left())
                    throw new ArgumentException("The saved state holds an invalid count.", nameof(saved));
                return count;
            }

            int width = reader.ReadInt32();
            int height = reader.ReadInt32();
            if (width <= 0 || height <= 0 || (long)width * height * 6 > saved.Length)
                throw new ArgumentException("The saved board size is invalid.", nameof(saved));

            var state = new MergeState(width, height)
            {
                Seed = reader.ReadInt32(),
                LogicalTime = reader.ReadInt64(),
                Day = reader.ReadInt32(),
                Stamina = reader.ReadInt32(),
                Gold = reader.ReadInt32(),
                Diamond = reader.ReadInt32(),
                StaminaAnchor = reader.ReadInt64()
            };
            for (int i = 0; i < state.Pieces.Length; i++)
            {
                state.Pieces[i] = reader.ReadInt32();
                state.States[i] = (CellState)reader.ReadByte();
                if (!reader.ReadBoolean())
                    continue;

                int layers = Count(12);
                var emitter = state.Emitters[i] = new EmitterState { Uses = new int[layers], ChargeEnds = new long[layers] };
                for (int layer = 0; layer < layers; layer++)
                {
                    emitter.Uses[layer] = reader.ReadInt32();
                    emitter.ChargeEnds[layer] = reader.ReadInt64();
                }
                int entries = Count(4);
                if (entries == 0)
                    continue;
                emitter.Bag = new int[entries];
                for (int entry = 0; entry < entries; entry++)
                    emitter.Bag[entry] = reader.ReadInt32();
            }
            int photos = Count(3 * sizeof(int));
            for (int i = 0; i < photos; i++)
            {
                int day = reader.ReadInt32(), choice = reader.ReadInt32(), length = Count(1);
                if (length > ScheduleInk.MaxBytes || !ScheduleInk.TryRead(reader.ReadBytes(length), out var ink))
                    throw new ArgumentException("Invalid schedule ink.", nameof(saved));
                state.Photos.Add(new SchedulePhoto(day, choice, ink));
            }
            int stored = Count(4);
            for (int i = 0; i < stored; i++)
                state.RewardDepot.Add(reader.ReadInt32());
            state.SkipChargeCount = reader.ReadInt32();
            state.BackpackCapacity = reader.ReadInt32();
            int packed = Count(4);
            for (int i = 0; i < packed; i++)
                state.Backpack.Add(reader.ReadInt32());
            state.UndoPiece = reader.ReadInt32();
            state.UndoCell = reader.ReadInt32();
            state.UndoGold = reader.ReadInt32();
            state.OrderDone = new bool[Count(5)];
            state.OrderFirstNeeds = new int[state.OrderDone.Length];
            for (int i = 0; i < state.OrderDone.Length; i++)
            {
                state.OrderDone[i] = reader.ReadBoolean();
                state.OrderFirstNeeds[i] = reader.ReadInt32();
            }
            state.DayRewardReady = reader.ReadBoolean();
            state.AllDaysCompleted = reader.ReadBoolean();
            state.FirstEmissionUsed = reader.ReadBoolean();
            state.StaminaFreeUsed = reader.ReadInt32();
            state.StaminaPriceTier = reader.ReadInt32();
            state.StaminaPriceDay = reader.ReadInt64();
            state.ShelfRevision = reader.ReadInt32();
            state.ShelfRefreshPoint = reader.ReadInt64();
            state.ShelfPaidRefreshes = reader.ReadInt32();
            for (int slot = 0; slot < state.ShelfPieces.Length; slot++)
            {
                state.ShelfPieces[slot] = reader.ReadInt32();
                state.ShelfRemaining[slot] = reader.ReadInt32();
                state.ShelfFirstDiscounts[slot] = reader.ReadInt32();
            }
            int parties = Count(4);
            for (int i = 0; i < parties; i++)
                state.PartyLevels.Add(reader.ReadInt32());
            state.AssistStars = reader.ReadInt32();
            state.AssistBoxes = reader.ReadInt32();
            state.AssistBoxesToday = reader.ReadInt32();
            if (Left() != 0)
                throw new ArgumentException("The saved state has trailing bytes.", nameof(saved));
            return state;
        }
    }
}
