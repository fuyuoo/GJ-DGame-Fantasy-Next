using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace DGame.SharedGameplay
{
    public interface IMergeBoardQuery
    {
        int Width { get; }
        int Height { get; }
        IReadOnlyList<MergeItem> Cells { get; }
    }

    /// <summary>每个玩法实例由宿主按顺序提交指令。</summary>
    public sealed class MergeGame
    {
        public const string RuleVersion = "r1";
        public const string CommandVersion = "p1";

        private readonly MergeConfiguration _configuration;
        private readonly MergeItem[] _cells;

        public IMergeBoardQuery Board { get; }
        public string PlayVersion { get; }
        public int Seed { get; }

        public event Action<MergeCompleted> ItemMerged;

        public MergeGame(MergeConfiguration configuration, int width, int height,
            IReadOnlyList<MergeItem> initialCells, int seed)
        {
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            if (width <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0)
                throw new ArgumentOutOfRangeException(nameof(height));
            if (initialCells == null)
                throw new ArgumentNullException(nameof(initialCells));
            if ((long)width * height != initialCells.Count)
                throw new ArgumentException("The initial cells must match the board dimensions.", nameof(initialCells));

            _cells = new MergeItem[initialCells.Count];
            for (int i = 0; i < _cells.Length; i++)
            {
                var item = initialCells[i];
                if (item < MergeItem.Empty || item > MergeItem.B)
                    throw new ArgumentException("The board contains an unknown item.", nameof(initialCells));
                _cells[i] = item;
            }

            Board = new BoardQuery(width, height, _cells);
            PlayVersion = $"merge-{RuleVersion}-{configuration.Version}-{CommandVersion}";
            Seed = seed;
        }

        public string ComputeStateDigest(long confirmedSequence)
        {
            using var buffer = new MemoryStream();
            using (var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(PlayVersion);
                writer.Write(confirmedSequence);
                writer.Write(Seed);
                writer.Write(Board.Width);
                writer.Write(Board.Height);
                foreach (var item in _cells)
                    writer.Write((int)item);
            }

            using var sha256 = SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(buffer.ToArray())).Replace("-", string.Empty);
        }

        public MergeRejection Submit(MergeCommand command, long logicalTick)
        {
            var source = command.Source;
            var target = command.Target;
            if ((uint)source >= (uint)_cells.Length || (uint)target >= (uint)_cells.Length)
                return MergeRejection.CellOutOfBounds;
            if (source == target)
                return MergeRejection.SameCell;
            if (_cells[source] == MergeItem.Empty)
                return MergeRejection.EmptySource;
            if (_cells[source] != _configuration.Ingredient || _cells[target] != _configuration.Ingredient)
                return MergeRejection.RecipeMismatch;

            _cells[source] = MergeItem.Empty;
            _cells[target] = _configuration.Result;
            ItemMerged?.Invoke(new MergeCompleted(command, _configuration.Result, logicalTick));
            return MergeRejection.None;
        }

        private sealed class BoardQuery : IMergeBoardQuery
        {
            public int Width { get; }
            public int Height { get; }
            public IReadOnlyList<MergeItem> Cells { get; }

            public BoardQuery(int width, int height, MergeItem[] cells)
            {
                Width = width;
                Height = height;
                Cells = Array.AsReadOnly(cells);
            }
        }
    }
}
