using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// #277 AOT 层单次震动 <see cref="DeviceHaptics"/>：换成记录端后核对每条分支的设备请求与诊断记录。
    /// 真实 Android 分支（Vibrator、VibrationEffect、VIBRATE 权限）只能在 B 线最终包验证。
    /// </summary>
    public class BoardHapticsTests
    {
        private IHapticDevice m_original;

        [SetUp]
        public void SaveDevice() => m_original = DeviceHaptics.Device;

        [TearDown]
        public void RestoreDevice() => DeviceHaptics.Device = m_original;

        /// <summary>生产轻档、中档预设原样到达设备（预设的生产值在 BoardFeedbackConfigTests 对照 spec #274）。</summary>
        [Test]
        public void BoardHapticsProductionPresetsReachDevice()
        {
            var config = new TbBoardFeedbackConfig(new ByteBuf(File.ReadAllBytes(
                Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/tbboardfeedbackconfig.bytes")))).Data;
            var device = Use(HapticCapability.Amplitude);
            var light = (config.LightHaptic.DurationMs, config.LightHaptic.Amplitude);
            var medium = (config.MediumHaptic.DurationMs, config.MediumHaptic.Amplitude);

            Request(1, "Light", light.DurationMs, light.Amplitude);
            Request(2, "Medium", medium.DurationMs, medium.Amplitude);

            Assert.That(device.Calls, Is.EqualTo(new[] { light, medium }));
        }

        /// <summary>两组受控输入每项都不同，设备收到的就是本次请求的数值。</summary>
        [Test]
        public void BoardHapticsControlledInputsReachDevice()
        {
            foreach (var (duration, amplitude) in new[] { (5, 255), (300, 1) })
            {
                var device = Use(HapticCapability.Amplitude);
                var report = Request(7, "Light", duration, amplitude);
                Assert.That(device.Calls, Is.EqualTo(new[] { (duration, amplitude) }), $"{duration}/{amplitude}");
                Assert.That((report.DurationMs, report.Amplitude, report.Outcome),
                    Is.EqualTo((duration, amplitude, HapticOutcome.Committed)), "诊断记录请求值");
            }
        }

        /// <summary>只支持时长：设备收到时长与默认幅度，诊断记录保留请求幅度并标为降级。</summary>
        [Test]
        public void BoardHapticsDurationOnlyKeepsDuration()
        {
            var device = Use(HapticCapability.DurationOnly);
            var report = Request(3, "Medium", 40, 120);

            Assert.That(device.Calls, Is.EqualTo(new[] { (40, DeviceHaptics.DEFAULT_AMPLITUDE) }));
            Assert.That((report.Amplitude, report.Capability, report.Outcome),
                Is.EqualTo((120, HapticCapability.DurationOnly, HapticOutcome.Downgraded)));
        }

        /// <summary>关闭、无马达、未设置设备和 Editor 默认设备都不请求设备，各自留下可辨别的诊断记录。</summary>
        [Test]
        public void BoardHapticsDisabledAndUnavailableAreSilent()
        {
            var device = Use(HapticCapability.Amplitude);
            var disabled = DeviceHaptics.Request(4, "Light", false, 20, 40);
            Assert.That((disabled.Capability, disabled.Outcome), Is.EqualTo((HapticCapability.Amplitude, HapticOutcome.Disabled)), "关闭");

            var noMotor = Use(HapticCapability.None);
            Assert.That(Request(5, "Light", 20, 40).Outcome, Is.EqualTo(HapticOutcome.Unavailable), "无马达");

            DeviceHaptics.Device = null;
            Assert.That(Request(6, "Light", 20, 40).Outcome, Is.EqualTo(HapticOutcome.Unavailable), "未设置设备");

            Assert.That(m_original, Is.Null, "Editor 默认没有设备");
            Assert.That(device.Calls.Concat(noMotor.Calls), Is.Empty, "都没有请求设备");
        }

        /// <summary>设备调用或能力探测抛错：不向调用方抛出、只调用一次不重试，下一次请求照常提交。</summary>
        [Test]
        public void BoardHapticsDeviceFailureIsSwallowedWithoutRetry()
        {
            var device = Use(HapticCapability.Amplitude);
            device.ThrowOnVibrate = true;
            HapticReport failed = default;
            Assert.That(() => failed = Request(8, "Medium", 40, 120), Throws.Nothing);
            Assert.That((failed.Outcome, failed.Capability), Is.EqualTo((HapticOutcome.Failed, HapticCapability.Amplitude)));
            Assert.That(failed.Error, Does.Contain(nameof(InvalidOperationException)), "记录异常类型");
            Assert.That(device.Attempts, Is.EqualTo(1), "不重试");

            device.ThrowOnVibrate = false;
            Assert.That(Request(9, "Medium", 40, 120).Outcome, Is.EqualTo(HapticOutcome.Committed), "失败后仍可继续");
            Assert.That(device.Calls, Is.EqualTo(new[] { (40, 120) }));

            device.ThrowOnCapability = true;
            Assert.That(Request(10, "Light", 20, 40).Outcome, Is.EqualTo(HapticOutcome.Failed), "能力探测抛错");
            Assert.That(device.Attempts, Is.EqualTo(2), "探测失败不请求设备");
        }

        /// <summary>诊断记录分字段给出序号、档位、时长、请求幅度、设备能力与结果；本层不依赖热更程序集。</summary>
        [Test]
        public void BoardHapticsReportAndAssemblyBoundary()
        {
            Use(HapticCapability.DurationOnly);
            var report = Request(42, "Medium", 40, 120);
            Assert.That((report.Sequence, report.Level, report.DurationMs, report.Amplitude, report.Capability, report.Outcome),
                Is.EqualTo((42L, "Medium", 40, 120, HapticCapability.DurationOnly, HapticOutcome.Downgraded)));
            Assert.That(report.ToString(), Is.EqualTo(
                "[Haptics] seq=42 level=Medium durationMs=40 amplitude=120 capability=DurationOnly outcome=Downgraded"));

            var references = typeof(DeviceHaptics).Assembly.GetReferencedAssemblies().Select(name => name.Name);
            Assert.That(references.Intersect(new[] { "GameLogic", "GameProto", "Fantasy-Next.Unity" }), Is.Empty, "AOT 不依赖热更程序集");
        }

        private static HapticReport Request(long sequence, string level, int duration, int amplitude)
            => DeviceHaptics.Request(sequence, level, true, duration, amplitude);

        private static RecordingDevice Use(HapticCapability capability)
        {
            var device = new RecordingDevice(capability);
            DeviceHaptics.Device = device;
            return device;
        }

        private sealed class RecordingDevice : IHapticDevice
        {
            private readonly HapticCapability m_capability;

            public RecordingDevice(HapticCapability capability) => m_capability = capability;

            public List<(int, int)> Calls { get; } = new List<(int, int)>();
            public int Attempts { get; private set; }
            public bool ThrowOnVibrate { get; set; }
            public bool ThrowOnCapability { get; set; }

            public HapticCapability Capability
                => ThrowOnCapability ? throw new InvalidOperationException("探测失败") : m_capability;

            public void Vibrate(int durationMs, int amplitude)
            {
                Attempts++;
                if (ThrowOnVibrate)
                    throw new InvalidOperationException("设备失败");
                Calls.Add((durationMs, amplitude));
            }
        }
    }
}
