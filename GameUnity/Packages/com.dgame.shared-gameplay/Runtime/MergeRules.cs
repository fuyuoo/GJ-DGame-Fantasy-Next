using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace DGame.SharedGameplay
{
    /// <summary>棋盘表的一行，由宿主从 Luban 生成表逐字段复制。</summary>
    public sealed class MergeBoardRow
    {
        public int Id { get; }
        public int Width { get; }
        public int Height { get; }
        public int[] InitialPieces { get; }
        public string StateId { get; }
        public string Version { get; }
        public int Seed { get; }
        public long FirstLogicalTick { get; }

        public MergeBoardRow(int id, int width, int height, int[] initialPieces, string stateId, string version,
            int seed, long firstLogicalTick)
        {
            Id = id;
            Width = width;
            Height = height;
            InitialPieces = initialPieces;
            StateId = stateId;
            Version = version;
            Seed = seed;
            FirstLogicalTick = firstLogicalTick;
        }
    }

    /// <summary>配方表的一行。</summary>
    public readonly struct MergeRecipeRow
    {
        public int PieceId { get; }
        public int ResultPieceId { get; }

        public MergeRecipeRow(int pieceId, int resultPieceId)
        {
            PieceId = pieceId;
            ResultPieceId = resultPieceId;
        }
    }

    public enum MergeRuleProblemKind
    {
        MissingTable,
        InvalidRowCount,
        MissingField,
        BadReference
    }

    /// <summary>规则配置的一处缺项，定位到表、行和字段。</summary>
    public readonly struct MergeRuleProblem
    {
        public MergeRuleProblemKind Kind { get; }
        public string Table { get; }
        public string Location { get; }

        public MergeRuleProblem(MergeRuleProblemKind kind, string table, string location)
        {
            Kind = kind;
            Table = table;
            Location = location;
        }

        public override string ToString() => $"{Kind} {Table}{Location}";
    }

    public sealed class MergeRulesException : Exception
    {
        public IReadOnlyList<MergeRuleProblem> Problems { get; }

        public MergeRulesException(IReadOnlyList<MergeRuleProblem> problems)
            : base("Merge rules are incomplete: " + string.Join("; ", problems))
        {
            Problems = problems;
        }
    }

    /// <summary>二合玩法的只读规则配置。三端宿主都从生成表经 <see cref="FromTables"/> 装配。</summary>
    public sealed class MergeRules
    {
        public const string BoardTable = "TbMergeBoardConfig";
        public const string RecipeTable = "TbMergeRecipeConfig";

        public string InitialStateId { get; }
        public int Width { get; }
        public int Height { get; }
        public int Seed { get; }
        public long FirstLogicalTick { get; }
        public long MaxSequence => long.MaxValue - Math.Max(1L, FirstLogicalTick - 1);
        public IReadOnlyList<MergeItem> InitialCells { get; }
        public MergeConfiguration Configuration { get; }
        public string PlayVersion { get; }

        /// <summary>表不存在时传 null。有缺项时抛出 <see cref="MergeRulesException"/>，不返回部分装配的配置。</summary>
        public static MergeRules FromTables(IReadOnlyList<MergeBoardRow> boards, IReadOnlyList<MergeRecipeRow> recipes)
        {
            var problems = new List<MergeRuleProblem>();
            if (HasSingleRow(boards?.Count, BoardTable, problems))
                CheckBoard(boards[0], problems);
            if (HasSingleRow(recipes?.Count, RecipeTable, problems))
            {
                var recipe = recipes[0];
                CheckPiece(recipe.PieceId, RecipeTable, $"[{recipe.PieceId}].PieceId", problems);
                CheckPiece(recipe.ResultPieceId, RecipeTable, $"[{recipe.PieceId}].ResultPieceId", problems);
            }

            if (problems.Count > 0)
                throw new MergeRulesException(problems);
            return new MergeRules(boards[0], recipes[0]);
        }

        private static bool HasSingleRow(int? count, string table, List<MergeRuleProblem> problems)
        {
            if (count == 1)
                return true;
            problems.Add(count == null
                ? new MergeRuleProblem(MergeRuleProblemKind.MissingTable, table, string.Empty)
                : new MergeRuleProblem(MergeRuleProblemKind.InvalidRowCount, table, $" rows={count}"));
            return false;
        }

        private static void CheckBoard(MergeBoardRow board, List<MergeRuleProblem> problems)
        {
            void Missing(string field)
                => problems.Add(new MergeRuleProblem(MergeRuleProblemKind.MissingField, BoardTable, $"[{board.Id}].{field}"));

            if (board.Width <= 0)
                Missing(nameof(board.Width));
            if (board.Height <= 0)
                Missing(nameof(board.Height));
            if (string.IsNullOrWhiteSpace(board.StateId))
                Missing(nameof(board.StateId));
            if (string.IsNullOrWhiteSpace(board.Version))
                Missing(nameof(board.Version));
            if (board.FirstLogicalTick <= 0)
                Missing(nameof(board.FirstLogicalTick));

            var pieces = board.InitialPieces;
            if (pieces == null || (board.Width > 0 && board.Height > 0 && pieces.Length != (long)board.Width * board.Height))
                Missing(nameof(board.InitialPieces));
            for (int i = 0; pieces != null && i < pieces.Length; i++)
            {
                if (pieces[i] != (int)MergeItem.Empty)
                    CheckPiece(pieces[i], BoardTable, $"[{board.Id}].{nameof(board.InitialPieces)}[{i}]", problems);
            }
        }

        private static void CheckPiece(int piece, string table, string location, List<MergeRuleProblem> problems)
        {
            if (piece == (int)MergeItem.Empty)
                problems.Add(new MergeRuleProblem(MergeRuleProblemKind.MissingField, table, location));
            else if (piece < (int)MergeItem.A || piece > (int)MergeItem.B)
                problems.Add(new MergeRuleProblem(MergeRuleProblemKind.BadReference, table, $"{location}={piece}"));
        }

        private MergeRules(MergeBoardRow board, MergeRecipeRow recipe)
        {
            InitialStateId = board.StateId;
            Width = board.Width;
            Height = board.Height;
            Seed = board.Seed;
            FirstLogicalTick = board.FirstLogicalTick;
            InitialCells = Array.AsReadOnly(Array.ConvertAll(board.InitialPieces, cell => (MergeItem)cell));

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(board.StateId);
            writer.Write(board.Version);
            writer.Write(board.Width);
            writer.Write(board.Height);
            writer.Write(board.Seed);
            writer.Write(board.FirstLogicalTick);
            writer.Write(recipe.PieceId);
            writer.Write(recipe.ResultPieceId);
            foreach (var cell in board.InitialPieces)
                writer.Write(cell);
            using var sha = SHA256.Create();
            string fingerprint = BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-", string.Empty);
            Configuration = new MergeConfiguration(board.Version + "-" + fingerprint,
                (MergeItem)recipe.PieceId, (MergeItem)recipe.ResultPieceId);
            PlayVersion = CreateGame().PlayVersion;
        }

        public long LogicalTickForSequence(long sequence) => checked(sequence + (FirstLogicalTick - 1));

        public MergeGame CreateGame()
        {
            return new MergeGame(Configuration, Width, Height, InitialCells, Seed);
        }
    }
}
