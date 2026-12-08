using System;
using System.Linq;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    internal static class MergeBoardTables
    {
        private static readonly Lazy<MergeSample> s_sample = new(() =>
        {
            var board = TbMergeBoardConfig.DataList.Single();
            var recipe = TbMergeRecipeConfig.DataList.Single();
            return new MergeSample(board.StateId, board.Version, board.Width, board.Height, board.Seed,
                board.FirstLogicalTick, board.InitialPieces, recipe.PieceId, recipe.ResultPieceId);
        });

        public static MergeSample Sample => s_sample.Value;
    }
}
