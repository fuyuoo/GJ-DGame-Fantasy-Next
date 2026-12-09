using System;
using System.Collections.Generic;
using System.IO;

namespace DGame.SharedGameplay
{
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
        public int Stamina { get; set; }
        public int Gold { get; set; }
        public int Diamond { get; set; }
        public long StaminaAnchor { get; set; }
        public List<int> RewardDepot { get; } = new List<int>();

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
        }

        public void Put(int cell, int piece, CellState state)
        {
            Pieces[cell] = piece;
            States[cell] = state;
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
                StaminaAnchor = StaminaAnchor
            };
            Array.Copy(Pieces, copy.Pieces, Pieces.Length);
            Array.Copy(States, copy.States, States.Length);
            copy.RewardDepot.AddRange(RewardDepot);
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
                }
                writer.Write(RewardDepot.Count);
                foreach (int piece in RewardDepot)
                    writer.Write(piece);
            }

            return buffer.ToArray();
        }

        public static MergeState Read(byte[] saved)
        {
            using var reader = new BinaryReader(new MemoryStream(saved, writable: false));
            int width = reader.ReadInt32();
            int height = reader.ReadInt32();
            // 先核对长度，避免按损坏的尺寸分配大数组。
            if (width <= 0 || height <= 0 || (long)width * height * 5 > saved.Length)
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
            }
            int stored = reader.ReadInt32();
            if (stored < 0 || (long)stored * 4 != saved.Length - reader.BaseStream.Position)
                throw new ArgumentException("The saved reward depot is invalid.", nameof(saved));
            for (int i = 0; i < stored; i++)
                state.RewardDepot.Add(reader.ReadInt32());
            return state;
        }
    }
}
