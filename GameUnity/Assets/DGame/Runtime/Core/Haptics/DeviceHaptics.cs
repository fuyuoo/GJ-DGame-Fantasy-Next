using System;
using UnityEngine.Scripting;

namespace DGame
{
    /// <summary>设备能做到的单次震动。</summary>
    public enum HapticCapability
    {
        /// <summary>Editor、非 Android 或设备没有马达。</summary>
        None,

        /// <summary>只能控制时长。</summary>
        DurationOnly,

        /// <summary>能同时控制时长与幅度。</summary>
        Amplitude
    }

    /// <summary>一次震动请求的实际结果。</summary>
    public enum HapticOutcome
    {
        /// <summary>按请求的时长与幅度提交给设备。</summary>
        Committed,

        /// <summary>设备不支持幅度，只按时长提交。</summary>
        Downgraded,

        /// <summary>调用方关闭了触感，未请求设备。</summary>
        Disabled,

        /// <summary>Editor、非 Android 或设备没有马达，未请求设备。</summary>
        Unavailable,

        /// <summary>设备调用抛错，已吞掉，不重试。</summary>
        Failed
    }

    /// <summary>震动设备。测试或内测诊断可替换为记录端，见 <see cref="DeviceHaptics.Device"/>。</summary>
    public interface IHapticDevice
    {
        HapticCapability Capability { get; }

        /// <summary>单次震动。<paramref name="amplitude"/> 为 1–255，或 <see cref="DeviceHaptics.DEFAULT_AMPLITUDE"/> 表示只控制时长。</summary>
        void Vibrate(int durationMs, int amplitude);
    }

    /// <summary>一次震动请求的诊断记录，不含身份数据。</summary>
    public readonly struct HapticReport
    {
        public HapticReport(long sequence, string level, int durationMs, int amplitude, HapticCapability capability,
            HapticOutcome outcome, string error)
        {
            Sequence = sequence;
            Level = level;
            DurationMs = durationMs;
            Amplitude = amplitude;
            Capability = capability;
            Outcome = outcome;
            Error = error;
        }

        /// <summary>调用方的操作序号。</summary>
        public long Sequence { get; }

        /// <summary>调用方的档位标签，本层不解释。</summary>
        public string Level { get; }

        public int DurationMs { get; }

        /// <summary>请求的幅度；降级时设备实际收到 <see cref="DeviceHaptics.DEFAULT_AMPLITUDE"/>。</summary>
        public int Amplitude { get; }

        public HapticCapability Capability { get; }
        public HapticOutcome Outcome { get; }

        /// <summary>失败时的异常类型与消息。</summary>
        public string Error { get; }

        public override string ToString()
            => $"[Haptics] seq={Sequence} level={Level} durationMs={DurationMs} amplitude={Amplitude} capability={Capability} outcome={Outcome}"
               + (Error == null ? string.Empty : $" error={Error}");
    }

    /// <summary>
    /// 系统单次震动。时长与幅度由调用方按本次请求传入，本层不做档位映射，也不补默认值；
    /// 关闭、无设备时静默，设备调用失败只记录，不向调用方抛错，也不重试。原无参能力见 <see cref="Utility.PlatformUtil.Vibrate"/>。
    /// </summary>
    [Preserve]
    public static class DeviceHaptics
    {
        /// <summary>Android VibrationEffect.DEFAULT_AMPLITUDE：只控制时长。</summary>
        public const int DEFAULT_AMPLITUDE = -1;

        /// <summary>当前设备：Android Player 为系统 Vibrator，其余为 null（静默）。可替换为记录端。</summary>
        public static IHapticDevice Device
        {
            [Preserve] get;
            [Preserve] set;
        } = CreatePlatformDevice();

        /// <summary>请求一次震动并返回诊断记录（同时写一条 Info 日志）。</summary>
        /// <param name="sequence">调用方的操作序号。</param>
        /// <param name="level">调用方的档位标签。</param>
        /// <param name="enabled">调用方的触感开关。</param>
        [Preserve]
        public static HapticReport Request(long sequence, string level, bool enabled, int durationMs, int amplitude)
        {
            var device = Device;
            var capability = HapticCapability.None;
            HapticOutcome outcome;
            string error = null;
            try
            {
                capability = device?.Capability ?? HapticCapability.None;
                if (!enabled)
                    outcome = HapticOutcome.Disabled;
                else if (capability == HapticCapability.None)
                    outcome = HapticOutcome.Unavailable;
                else if (capability == HapticCapability.Amplitude)
                {
                    device.Vibrate(durationMs, amplitude);
                    outcome = HapticOutcome.Committed;
                }
                else
                {
                    device.Vibrate(durationMs, DEFAULT_AMPLITUDE);
                    outcome = HapticOutcome.Downgraded;
                }
            }
            catch (Exception e)
            {
                outcome = HapticOutcome.Failed;
                error = $"{e.GetType().Name}: {e.Message}";
            }

            var report = new HapticReport(sequence, level, durationMs, amplitude, capability, outcome, error);
            DLogger.Info(report.ToString());
            return report;
        }

        private static IHapticDevice CreatePlatformDevice() =>
#if UNITY_ANDROID && !UNITY_EDITOR
            new AndroidHapticDevice();
#else
            null;
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    /// <summary>Android 系统 Vibrator。需要 android.permission.VIBRATE；API 26 起用 VibrationEffect.createOneShot。</summary>
    [Preserve]
    internal sealed class AndroidHapticDevice : IHapticDevice
    {
        private const int API_VIBRATION_EFFECT = 26;
        private HapticCapability? m_capability;
        private UnityEngine.AndroidJavaObject m_vibrator;
        private int m_sdk;

        /// <summary>首次访问时探测；探测抛错后按无设备处理，不再探测。</summary>
        public HapticCapability Capability
        {
            get
            {
                if (m_capability.HasValue)
                    return m_capability.Value;
                m_capability = HapticCapability.None;
                m_capability = Probe();
                return m_capability.Value;
            }
        }

        private HapticCapability Probe()
        {
            using (var version = new UnityEngine.AndroidJavaClass("android.os.Build$VERSION"))
                m_sdk = version.GetStatic<int>("SDK_INT");
            using (var player = new UnityEngine.AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<UnityEngine.AndroidJavaObject>("currentActivity"))
                m_vibrator = activity.Call<UnityEngine.AndroidJavaObject>("getSystemService", "vibrator");
            if (m_vibrator == null || !m_vibrator.Call<bool>("hasVibrator"))
                return HapticCapability.None;
            return m_sdk >= API_VIBRATION_EFFECT && m_vibrator.Call<bool>("hasAmplitudeControl")
                ? HapticCapability.Amplitude
                : HapticCapability.DurationOnly;
        }

        public void Vibrate(int durationMs, int amplitude)
        {
            if (m_sdk < API_VIBRATION_EFFECT)
            {
                m_vibrator.Call("vibrate", (long)durationMs);
                return;
            }
            using (var effects = new UnityEngine.AndroidJavaClass("android.os.VibrationEffect"))
            using (var effect = effects.CallStatic<UnityEngine.AndroidJavaObject>("createOneShot", (long)durationMs, amplitude))
                m_vibrator.Call("vibrate", effect);
        }
    }
#endif
}
