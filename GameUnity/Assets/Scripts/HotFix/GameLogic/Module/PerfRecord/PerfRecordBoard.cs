using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 性能记录用的固定棋盘，只从正式配置推导：正式初始棋盘揭开全部遮罩，有同伴可合的棋子和发射器留在原位，其余格子空出来给产物落地。
    /// 同一份配置每次得到同一个棋盘。不依赖 Unity，GameClientTests 编译同一份文件。
    /// </summary>
    public static class PerfRecordBoard
    {
        public static List<MergeInitialCell> Open(IReadOnlyList<MergeInitialCell> initial, IReadOnlyList<MergePiece> pieces)
        {
            var rules = pieces.ToDictionary(piece => piece.Id);
            var counts = initial.GroupBy(cell => cell.PieceId).ToDictionary(group => group.Key, group => group.Count());
            return initial.Select(cell =>
            {
                bool keep = cell.PieceId != 0 && (rules[cell.PieceId].Kind == PieceKind.Emitter ||
                                                  (rules[cell.PieceId].MergeResultId != 0 && counts[cell.PieceId] > 1));
                return new MergeInitialCell(cell.Id, cell.X, cell.Y, keep ? cell.PieceId : 0,
                    keep ? CellState.Normal : CellState.Empty, 0, Array.Empty<RewardEntry>());
            }).ToList();
        }
    }
}
