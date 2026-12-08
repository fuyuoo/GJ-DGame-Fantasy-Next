using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace DGame.SharedGameplay
{
    public sealed class MergeSample
    {
        public string InitialStateId { get; }
        public int Width { get; }
        public int Height { get; }
        public int Seed { get; }
        public long FirstLogicalTick { get; }
        public long MaxSequence => long.MaxValue - Math.Max(1L, FirstLogicalTick - 1);
        public IReadOnlyList<MergeItem> InitialCells { get; }
        public MergeConfiguration Configuration { get; }
        public string PlayVersion { get; }

        public MergeSample(string stateId, string version, int width, int height, int seed, long firstLogicalTick,
            int[] cells, int ingredient, int result)
        {
            if (string.IsNullOrWhiteSpace(stateId) || string.IsNullOrWhiteSpace(version) || firstLogicalTick <= 0)
                throw new ArgumentException("A board requires a state ID, version and positive logical time.");
            InitialStateId = stateId;
            Width = width;
            Height = height;
            Seed = seed;
            FirstLogicalTick = firstLogicalTick;
            InitialCells = Array.AsReadOnly(Array.ConvertAll(cells, cell => (MergeItem)cell));

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(stateId);
            writer.Write(version);
            writer.Write(width);
            writer.Write(height);
            writer.Write(seed);
            writer.Write(firstLogicalTick);
            writer.Write(ingredient);
            writer.Write(result);
            foreach (var cell in cells)
                writer.Write(cell);
            using var sha = SHA256.Create();
            string fingerprint = BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-", string.Empty);
            Configuration = new MergeConfiguration(version + "-" + fingerprint, (MergeItem)ingredient, (MergeItem)result);
            PlayVersion = CreateGame().PlayVersion;
        }

        public long LogicalTickForSequence(long sequence) => checked(sequence + (FirstLogicalTick - 1));

        public MergeGame CreateGame()
        {
            return new MergeGame(Configuration, Width, Height, InitialCells, Seed);
        }
    }
}
