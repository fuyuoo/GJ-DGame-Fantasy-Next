using System;
using System.Globalization;

namespace GameLogic
{
    /// <summary>一段的统计结果；没有取到样本的项为空，界面显示“不可用”。时间单位毫秒，占比单位 %。</summary>
    public readonly struct PerfRecordStats
    {
        public double? MainP95 { get; }
        public double? MainP99 { get; }
        public double? MainMax { get; }
        /// <summary>帧间隔超过门槛的帧占比。</summary>
        public double? SlowPercent { get; }
        /// <summary>最长的一次帧间隔。</summary>
        public double? LongestStall { get; }

        public PerfRecordStats(double? mainP95, double? mainP99, double? mainMax, double? slowPercent, double? longestStall)
        {
            MainP95 = mainP95;
            MainP99 = mainP99;
            MainMax = mainMax;
            SlowPercent = slowPercent;
            LongestStall = longestStall;
        }

        /// <summary>带单位的数值；为空时返回 <paramref name="unavailable"/>。</summary>
        public static string Text(double? value, string unit, string unavailable) =>
            value.HasValue ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) + unit : unavailable;
    }

    /// <summary>
    /// 性能记录一段的样本：每帧的主线程耗时和帧间隔，各记各的，一项没有样本不影响另一项。
    /// 数组预先分配，记样本不产生内存分配。不依赖 Unity，GameClientTests 编译同一份文件。
    /// </summary>
    public sealed class PerfRecordSeries
    {
        /// <summary>预留的帧数：最长的一段 60 秒、60 帧，留出一倍以上余量；超出时才扩容。</summary>
        private const int CAPACITY = 8192;

        private double[] m_main = new double[CAPACITY];
        private double[] m_intervals = new double[CAPACITY];
        private int m_mainCount;
        private int m_intervalCount;

        public void Clear()
        {
            m_mainCount = 0;
            m_intervalCount = 0;
        }

        public void AddMain(double milliseconds) => Add(ref m_main, ref m_mainCount, milliseconds);

        public void AddInterval(double milliseconds) => Add(ref m_intervals, ref m_intervalCount, milliseconds);

        /// <param name="slowMilliseconds">帧间隔超过它算慢帧。</param>
        public PerfRecordStats Stats(double slowMilliseconds)
        {
            Array.Sort(m_main, 0, m_mainCount);
            Array.Sort(m_intervals, 0, m_intervalCount);
            int slow = 0;
            while (slow < m_intervalCount && m_intervals[m_intervalCount - 1 - slow] > slowMilliseconds)
                slow++;
            return new PerfRecordStats(Percentile(m_main, m_mainCount, 95), Percentile(m_main, m_mainCount, 99),
                Percentile(m_main, m_mainCount, 100),
                m_intervalCount == 0 ? null : 100.0 * slow / m_intervalCount, Percentile(m_intervals, m_intervalCount, 100));
        }

        // 最近排名法：不小于 percent% 样本的最小样本，100 即最大值。
        private static double? Percentile(double[] sorted, int count, int percent) =>
            count == 0 ? null : sorted[(count * percent + 99) / 100 - 1];

        private static void Add(ref double[] values, ref int count, double value)
        {
            if (count == values.Length)
                Array.Resize(ref values, count * 2);
            values[count++] = value;
        }
    }
}
