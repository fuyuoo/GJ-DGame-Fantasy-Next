using System;
using System.Collections.Generic;

namespace DGame.SharedGameplay
{
    public static class MergeSample
    {
        public const string InitialStateId = "merge-sample-v1";
        public const int Width = 2;
        public const int Height = 2;
        public const int Seed = 12345;
        public const long FirstLogicalTick = 100;

        public static long LogicalTickForSequence(long sequence) => checked(sequence + (FirstLogicalTick - 1));

        public static MergeConfiguration Configuration { get; } = new MergeConfiguration("c1", MergeItem.A, MergeItem.B);

        public static IReadOnlyList<MergeItem> InitialCells { get; } = Array.AsReadOnly(new[]
        {
            MergeItem.A, MergeItem.A,
            MergeItem.A, MergeItem.A
        });

        public static MergeGame CreateGame()
        {
            return new MergeGame(Configuration, Width, Height, InitialCells, Seed);
        }
    }
}
