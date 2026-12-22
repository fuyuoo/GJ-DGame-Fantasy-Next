using System;
using System.Globalization;
using System.IO;
using System.Linq;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 性能记录的结果：各段统计加设备信息，显示在结果页并存到本机，不上传，不含账号信息。
    /// 每个指标各读各的，读不到或接口不在安装包里时那一项显示“不可用”，不影响其他项。
    /// </summary>
    internal sealed class PerfRecordReport
    {
        private const int TEXT_DEVICE = 51000419;
        private const int TEXT_DISPLAY = 51000420;
        private const int TEXT_MEMORY = 51000421;
        private const int TEXT_SEGMENT = 51000422;
        private const int TEXT_UNAVAILABLE = 51000428;
        private const string DIRECTORY = "PerfRecord";

        // 各段的名字，顺序同 PerfRecordStep。
        private static readonly int[] s_stepNames = { 51000423, 51000424, 51000425, 51000426, 51000427, 51000001, 51000043 };

        public string Device { get; }
        public string Display { get; }
        public string Memory { get; }
        public string[] Segments { get; }

        /// <param name="stats">各段统计，顺序同 <see cref="PerfRecordStep"/>。</param>
        /// <param name="slowMilliseconds">慢帧门槛。</param>
        /// <param name="readMemoryMegabytes">读进程内存（MB）。</param>
        public PerfRecordReport(PerfRecordStats[] stats, int slowMilliseconds, Func<double> readMemoryMegabytes)
        {
            Device = G.R(TEXT_DEVICE, Read(() => SystemInfo.deviceModel), Read(() => SystemInfo.operatingSystem));
            Display = G.R(TEXT_DISPLAY, Read(() => $"{Screen.width}×{Screen.height}"),
                Read(() => Positive(Screen.currentResolution.refreshRateRatio.value, "0.#", " Hz")),
                Read(() => $"{Application.version} / {GameModule.ResourceModule.GetPackageVersion()}"));
            Memory = G.R(TEXT_MEMORY, Read(() => Positive(readMemoryMegabytes(), "0", " MB")));
            string none = G.R(TEXT_UNAVAILABLE);
            Segments = stats.Select((item, index) => G.R(TEXT_SEGMENT, StepName((PerfRecordStep)index),
                PerfRecordStats.Text(item.MainP95, " ms", none), PerfRecordStats.Text(item.MainP99, " ms", none),
                PerfRecordStats.Text(item.MainMax, " ms", none), slowMilliseconds,
                PerfRecordStats.Text(item.SlowPercent, "%", none), PerfRecordStats.Text(item.LongestStall, " ms", none))).ToArray();
        }

        public static string StepName(PerfRecordStep step) => G.R(s_stepNames[(int)step]);

        /// <summary>
        /// 进程内存：Android 系统统计的 PSS 总量（含贴图等图形内存）。只用安装包里已有的 Java 桥调用；其他平台没有这项。
        /// </summary>
        public static double ReadProcessMemory()
        {
            if (Application.platform != RuntimePlatform.Android)
                return 0;
            using var debug = new AndroidJavaClass("android.os.Debug");
            using var info = new AndroidJavaObject("android.os.Debug$MemoryInfo");
            debug.CallStatic("getMemoryInfo", info);
            return info.Call<int>("getTotalPss") / 1024.0;
        }

        /// <summary>存一份到本机 persistentDataPath/PerfRecord，返回文件路径；写不了时只记日志，结果页照常显示。</summary>
        public string Save()
        {
            try
            {
                string directory = Path.Combine(Application.persistentDataPath, DIRECTORY);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory,
                    $"perf-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.txt");
                File.WriteAllLines(path, new[] { Device, Display, Memory }.Concat(Segments));
                return path;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DLogger.Error("性能记录写本机文件失败：{0}", error.Message);
                return null;
            }
        }

        // 读不到的值有几种样子：抛错（含接口被裁剪）、空、Unity 的 n/a，以及不大于 0 的数；一律显示“不可用”，不显示 0。
        private static string Read(Func<string> read)
        {
            try
            {
                string value = read();
                if (!string.IsNullOrEmpty(value) && value != SystemInfo.unsupportedIdentifier)
                    return value;
            }
            catch (Exception error)
            {
                DLogger.Warning("性能记录有一项读不到：{0}", error.Message);
            }
            return G.R(TEXT_UNAVAILABLE);
        }

        private static string Positive(double value, string format, string unit) =>
            value > 0 ? value.ToString(format, CultureInfo.InvariantCulture) + unit : null;
    }
}
