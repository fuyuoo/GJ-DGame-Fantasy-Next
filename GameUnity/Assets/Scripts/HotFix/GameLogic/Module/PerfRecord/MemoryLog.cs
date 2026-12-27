using System;
using DGame;
using GameProto;
using UnityEngine;
using UnityEngine.Profiling;

namespace GameLogic
{
    /// <summary>
    /// 内测包日志里的内存记录（spec #715，定位 #688）：登录页打开、棋盘打开、棋盘关闭，以及离开棋盘后停在登录页的每满一分钟各一行。
    /// “在用”回落而“已申请”不回落，是没还给系统；“在用”也不回落，是没释放。
    /// </summary>
    internal static class MemoryLog
    {
        private const double BYTES_PER_MEGABYTE = 1024.0 * 1024.0;

        private static readonly MemoryLogTimer s_timer = new();

        public static void LoginOpened() => Write("登录页打开");

        public static void BoardOpened()
        {
            s_timer.BoardOpened();
            Write("棋盘打开");
        }

        public static void BoardClosed()
        {
            s_timer.BoardClosed(Time.realtimeSinceStartupAsDouble);
            Write("棋盘关闭");
        }

        /// <summary>登录页可见时每帧调用。</summary>
        public static void TickOnLogin()
        {
            int minute = s_timer.Tick(Time.realtimeSinceStartupAsDouble);
            if (minute > 0)
                Write($"离开棋盘 {minute} 分钟");
        }

        private static void Write(string moment)
        {
            if (!TbFuncParamConfig.InviteOnly)
                return;
            DLogger.Info($"[内存] {moment}：进程占用 {Read(PerfRecordReport.ReadProcessMemory)}，" +
                $"引擎已申请 {Read(() => Profiler.GetTotalReservedMemoryLong() / BYTES_PER_MEGABYTE)}，" +
                $"引擎在用 {Read(() => Profiler.GetTotalAllocatedMemoryLong() / BYTES_PER_MEGABYTE)}，" +
                $"脚本堆已申请 {Read(() => Profiler.GetMonoHeapSizeLong() / BYTES_PER_MEGABYTE)}，" +
                $"脚本堆在用 {Read(() => Profiler.GetMonoUsedSizeLong() / BYTES_PER_MEGABYTE)}");
        }

        // 各读各的：抛错（含接口被裁剪）或不大于 0 都写“不可用”，不影响其他项。
        private static string Read(Func<double> readMegabytes)
        {
            double? value = null;
            try
            {
                double megabytes = readMegabytes();
                if (megabytes > 0)
                    value = megabytes;
            }
            catch (Exception error)
            {
                DLogger.Warning("内存记录有一项读不到：{0}", error.Message);
            }
            return PerfRecordStats.Text(value, " MB", "不可用");
        }
    }
}
