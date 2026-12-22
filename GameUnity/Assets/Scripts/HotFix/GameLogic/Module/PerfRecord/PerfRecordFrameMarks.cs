using System;
using System.Diagnostics;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace GameLogic
{
    /// <summary>
    /// 每帧主线程耗时的两个打点，插在 Unity 的帧循环里：Initialization 开头（等上一帧上屏和限帧的等待在它之前，不算在内）
    /// 到 PostLateUpdate.PlayerEmitCanvasGeometry 之后（布局、网格重建和画布合批都已做完，相机渲染还没开始）。
    /// 只在记录期间安装。打点只读时钟、写预留数组，不分配内存。
    /// </summary>
    internal static class PerfRecordFrameMarks
    {
        // 帧循环里各子系统靠类型辨认，卸载时按它们移除。
        private struct FrameBegin
        {
        }

        private struct CanvasEnd
        {
        }

        private static long s_begin;

        /// <summary>正在取样的一段；为空时只打点不记。</summary>
        public static PerfRecordSeries Target { get; set; }

        public static double Milliseconds(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

        public static void Install()
        {
            Uninstall();
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                ref var phase = ref loop.subSystemList[i];
                if (phase.type == typeof(Initialization))
                    Insert(ref phase, 0, typeof(FrameBegin), OnFrameBegin);
                else if (phase.type == typeof(PostLateUpdate))
                {
                    int canvas = Array.FindIndex(phase.subSystemList,
                        system => system.type == typeof(PostLateUpdate.PlayerEmitCanvasGeometry));
                    if (canvas >= 0)
                        Insert(ref phase, canvas + 1, typeof(CanvasEnd), OnCanvasEnd);
                }
            }
            PlayerLoop.SetPlayerLoop(loop);
        }

        public static void Uninstall()
        {
            Target = null;
            s_begin = 0;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                ref var phase = ref loop.subSystemList[i];
                if (phase.subSystemList != null)
                    phase.subSystemList = Array.FindAll(phase.subSystemList,
                        system => system.type != typeof(FrameBegin) && system.type != typeof(CanvasEnd));
            }
            PlayerLoop.SetPlayerLoop(loop);
        }

        internal static void OnFrameBegin() => s_begin = Stopwatch.GetTimestamp();

        internal static void OnCanvasEnd()
        {
            if (Target != null && s_begin != 0)
                Target.AddMain(Milliseconds(s_begin, Stopwatch.GetTimestamp()));
        }

        private static void Insert(ref PlayerLoopSystem phase, int index, Type type, PlayerLoopSystem.UpdateFunction update)
        {
            var systems = new PlayerLoopSystem[phase.subSystemList.Length + 1];
            Array.Copy(phase.subSystemList, 0, systems, 0, index);
            systems[index] = new PlayerLoopSystem { type = type, updateDelegate = update };
            Array.Copy(phase.subSystemList, index, systems, index + 1, phase.subSystemList.Length - index);
            phase.subSystemList = systems;
        }
    }
}
