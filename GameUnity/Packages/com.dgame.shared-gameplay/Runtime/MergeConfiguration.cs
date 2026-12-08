using System;
using System.Collections.Generic;

namespace DGame.SharedGameplay
{
    public sealed class MergeConfiguration
    {
        private readonly IReadOnlyDictionary<int, int> _mergeResults;

        public string Version { get; }

        /// <param name="mergeResults">每个棋子 ID 对应两个同 ID 棋子合成的结果，0 为链顶。</param>
        public MergeConfiguration(string version, IReadOnlyDictionary<int, int> mergeResults)
        {
            if (string.IsNullOrWhiteSpace(version))
                throw new ArgumentException("A configuration version is required.", nameof(version));

            Version = version;
            _mergeResults = mergeResults ?? throw new ArgumentNullException(nameof(mergeResults));
        }

        public bool IsPiece(int pieceId) => _mergeResults.ContainsKey(pieceId);

        public int MergeResultOf(int pieceId) => _mergeResults.TryGetValue(pieceId, out int result) ? result : 0;
    }
}
