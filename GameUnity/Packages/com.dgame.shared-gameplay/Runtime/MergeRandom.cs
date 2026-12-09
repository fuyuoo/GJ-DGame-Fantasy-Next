namespace DGame.SharedGameplay
{
    /// <summary>
    /// 整数伪随机流（SplitMix64）。每条指令用存档种子和指令序号派生自己的流，结果不依赖之前抽过多少次。
    /// </summary>
    public struct MergeRandom
    {
        private const ulong Increment = 0x9E3779B97F4A7C15UL;
        private ulong _state;

        public MergeRandom(ulong state)
        {
            _state = state;
        }

        public static MergeRandom ForCommand(int seed, long sequence)
        {
            var seeded = new MergeRandom(unchecked((ulong)seed));
            return new MergeRandom(seeded.NextUInt64() ^ unchecked((ulong)sequence * Increment));
        }

        public ulong NextUInt64()
        {
            unchecked
            {
                ulong z = _state += Increment;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>返回 [0, bound) 内的整数，<paramref name="bound"/> 须为正数。</summary>
        public int Next(int bound) => (int)(NextUInt64() % (ulong)bound);
    }
}
