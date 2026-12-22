using System;
using System.IO;
using System.Linq;
using System.Reflection;
using GameLogic;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>#496 棋盘吸引单例：生成代码逐字段读回受控输入，生产 Binary 与 JSON 一致且在 spec #495 配置节的范围内，测试覆盖按作用域生效。</summary>
    public class BoardAttractConfigTests
    {
        [Serializable]
        private class Row
        {
            public float CheckIntervalSeconds;
            public float MoveCellRatio;
            public float PeakScale;
            public float PullSeconds;
            public float ReturnSeconds;
            public float PulseGapSeconds;
            public float TailSeconds;
            public float StopSeconds;
        }

        [Serializable]
        private class Rows
        {
            public Row[] rows;
        }

        // 两组受控输入每个字段都不同，且组内字段值互不相同，字段错位或漏读都会失败。
        private static readonly Row ControlledA = new Row
        {
            CheckIntervalSeconds = 1.5f, MoveCellRatio = 0f, PeakScale = 0.5f, PullSeconds = 0.25f,
            ReturnSeconds = 0.75f, PulseGapSeconds = 0f, TailSeconds = 2f, StopSeconds = 3f
        };

        private static readonly Row ControlledB = new Row
        {
            CheckIntervalSeconds = 40f, MoveCellRatio = 0.3f, PeakScale = 1.8f, PullSeconds = 0.6f,
            ReturnSeconds = 0.45f, PulseGapSeconds = 0.35f, TailSeconds = 0.9f, StopSeconds = 0.05f
        };

        private static string ProductionBinaryPath => Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/tbboardattractconfig.bytes");

        [TearDown]
        public void ResetTable() => TbBoardAttractConfig.ResetCache();

        [Test]
        public void BoardAttractConfigReadsEveryFieldFromControlledInputs()
        {
            var a = Read(ControlledA);
            var b = Read(ControlledB);
            AssertSame(ControlledA, a);
            AssertSame(ControlledB, b);
            Assert.That(a.CheckIntervalSeconds, Is.Not.EqualTo(b.CheckIntervalSeconds));
            Assert.That(a.StopSeconds, Is.Not.EqualTo(b.StopSeconds));
        }

        [Test]
        public void BoardAttractConfigProductionBinaryMatchesJsonWithinRanges()
        {
            var config = new TbBoardAttractConfig(new ByteBuf(File.ReadAllBytes(ProductionBinaryPath))).Data;
            string json = File.ReadAllText(Path.Combine(Application.dataPath, "../Configs/Json/tbboardattractconfig.json"));
            var rows = JsonUtility.FromJson<Rows>("{\"rows\":" + json + "}").rows;

            Assert.That(rows, Has.Length.EqualTo(1));
            AssertSame(rows[0], config);
            Assert.That(config.CheckIntervalSeconds, Is.GreaterThan(0f), "CheckIntervalSeconds");
            Assert.That(config.MoveCellRatio, Is.GreaterThanOrEqualTo(0f), "MoveCellRatio");
            Assert.That(config.PeakScale, Is.GreaterThan(0f), "PeakScale");
            Assert.That(config.PullSeconds, Is.GreaterThan(0f), "PullSeconds");
            Assert.That(config.ReturnSeconds, Is.GreaterThan(0f), "ReturnSeconds");
            Assert.That(config.PulseGapSeconds, Is.GreaterThanOrEqualTo(0f), "PulseGapSeconds");
            Assert.That(config.TailSeconds, Is.GreaterThanOrEqualTo(0f), "TailSeconds");
            Assert.That(config.StopSeconds, Is.GreaterThanOrEqualTo(0f), "StopSeconds");
        }

        [Test]
        public void BoardAttractConfigTestOverrideIsScoped()
        {
            // 生产表用生产 Binary 装进单例缓存（EditMode 没有资源模块，ConfigSystem 不可用）。
            var production = new TbBoardAttractConfig(new ByteBuf(File.ReadAllBytes(ProductionBinaryPath)));
            typeof(TbBoardAttractConfig).GetField("m_instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, production); // redline-ok: 注入夹具，EditMode 没有资源模块
            // EditMode 没有单例系统：绕过构造函数直接放进单例缓存，只验证 Config 的取值顺序。
            var mgr = (BoardAttractConfigMgr)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(BoardAttractConfigMgr));
            var a = ToConfig(ControlledA);
            var b = ToConfig(ControlledB);
            Assert.That(mgr.Config, Is.SameAs(production.Data), "未覆盖时读生产值");

            using (BoardAttractConfigMgr.OverrideForTests(a))
            {
                Assert.That(mgr.Config, Is.SameAs(a), "覆盖期间读覆盖值");
                using (BoardAttractConfigMgr.OverrideForTests(b))
                    Assert.That(mgr.Config, Is.SameAs(b), "内层覆盖优先");
                Assert.That(mgr.Config, Is.SameAs(a), "内层离开后回到外层覆盖");
            }

            Assert.That(mgr.Config, Is.SameAs(production.Data), "离开作用域后读回生产值");
        }

        [Test]
        public void BoardAttractConfigTestOverrideIsNotCalledByProductionCode()
        {
            string scripts = Path.Combine(Application.dataPath, "Scripts");
            var callers = Directory.EnumerateFiles(scripts, "*.cs", SearchOption.AllDirectories)
                .Where(path => File.ReadAllText(path).Contains("BoardAttractConfigMgr.OverrideForTests"))
                .Select(path => Path.GetFileName(path))
                .ToArray();
            Assert.That(callers, Is.Empty, "生产代码不得调用测试覆盖入口");
        }

        private static BoardAttractConfig ToConfig(Row row) => new BoardAttractConfig
        {
            CheckIntervalSeconds = row.CheckIntervalSeconds, MoveCellRatio = row.MoveCellRatio, PeakScale = row.PeakScale,
            PullSeconds = row.PullSeconds, ReturnSeconds = row.ReturnSeconds, PulseGapSeconds = row.PulseGapSeconds,
            TailSeconds = row.TailSeconds, StopSeconds = row.StopSeconds
        };

        private static BoardAttractConfig Read(Row row)
        {
            var buf = new ByteBuf();
            buf.WriteSize(1);
            buf.WriteFloat(row.CheckIntervalSeconds);
            buf.WriteFloat(row.MoveCellRatio);
            buf.WriteFloat(row.PeakScale);
            buf.WriteFloat(row.PullSeconds);
            buf.WriteFloat(row.ReturnSeconds);
            buf.WriteFloat(row.PulseGapSeconds);
            buf.WriteFloat(row.TailSeconds);
            buf.WriteFloat(row.StopSeconds);
            var table = new TbBoardAttractConfig(buf);
            Assert.That(buf.Remaining, Is.Zero, "生成代码应读完受控输入的全部字段");
            return table.Data;
        }

        private static void AssertSame(Row expected, BoardAttractConfig actual)
        {
            Assert.That(actual.CheckIntervalSeconds, Is.EqualTo(expected.CheckIntervalSeconds), "CheckIntervalSeconds");
            Assert.That(actual.MoveCellRatio, Is.EqualTo(expected.MoveCellRatio), "MoveCellRatio");
            Assert.That(actual.PeakScale, Is.EqualTo(expected.PeakScale), "PeakScale");
            Assert.That(actual.PullSeconds, Is.EqualTo(expected.PullSeconds), "PullSeconds");
            Assert.That(actual.ReturnSeconds, Is.EqualTo(expected.ReturnSeconds), "ReturnSeconds");
            Assert.That(actual.PulseGapSeconds, Is.EqualTo(expected.PulseGapSeconds), "PulseGapSeconds");
            Assert.That(actual.TailSeconds, Is.EqualTo(expected.TailSeconds), "TailSeconds");
            Assert.That(actual.StopSeconds, Is.EqualTo(expected.StopSeconds), "StopSeconds");
        }
    }
}
