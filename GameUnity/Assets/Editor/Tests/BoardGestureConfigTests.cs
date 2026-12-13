using System;
using System.IO;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>#268 棋盘操作单例：生成代码逐字段读回受控输入，生产 Binary 与 JSON 一致且在 spec #266 配置节的范围内。</summary>
    public class BoardGestureConfigTests
    {
        [Serializable]
        private class Row
        {
            public int DragThresholdPixels;
            public float FollowSmoothSeconds;
            public float FollowMaxLagCells;
            public float LiftScale;
            public float TargetResponseRatio;
            public float TargetEdgePadding;
            public float MergeExtraDistance;
            public float SettleSpeed;
            public float SettleEndDistance;
        }

        [Serializable]
        private class Rows
        {
            public Row[] rows;
        }

        // 两组受控输入每个字段都不同，且组内字段值互不相同，字段错位或漏读都会失败。
        private static readonly Row ControlledA = new Row
        {
            DragThresholdPixels = 0, FollowSmoothSeconds = 0f, FollowMaxLagCells = 0f, LiftScale = 0.5f, TargetResponseRatio = 0.25f,
            TargetEdgePadding = 0.75f, MergeExtraDistance = 2f, SettleSpeed = 3f, SettleEndDistance = 4f
        };

        private static readonly Row ControlledB = new Row
        {
            DragThresholdPixels = 24, FollowSmoothSeconds = 0.35f, FollowMaxLagCells = 0.6f, LiftScale = 1.4f, TargetResponseRatio = 1.8f,
            TargetEdgePadding = 12f, MergeExtraDistance = 45f, SettleSpeed = 20f, SettleEndDistance = 2.5f
        };

        [Test]
        public void BoardGestureConfigReadsEveryFieldFromControlledInputs()
        {
            var a = Read(ControlledA);
            var b = Read(ControlledB);
            AssertSame(ControlledA, a);
            AssertSame(ControlledB, b);
            Assert.That(a.DragThresholdPixels, Is.Not.EqualTo(b.DragThresholdPixels));
            Assert.That(a.SettleSpeed, Is.Not.EqualTo(b.SettleSpeed));
        }

        [Test]
        public void BoardGestureConfigProductionBinaryMatchesJsonWithinRanges()
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/tbboardgestureconfig.bytes"));
            var config = new TbBoardGestureConfig(new ByteBuf(bytes)).Data;
            string json = File.ReadAllText(Path.Combine(Application.dataPath, "../Configs/Json/tbboardgestureconfig.json"));
            var rows = JsonUtility.FromJson<Rows>("{\"rows\":" + json + "}").rows;

            Assert.That(rows, Has.Length.EqualTo(1));
            AssertSame(rows[0], config);
            Assert.That(config.DragThresholdPixels, Is.GreaterThanOrEqualTo(0), "DragThresholdPixels");
            Assert.That(config.FollowSmoothSeconds, Is.GreaterThanOrEqualTo(0f), "FollowSmoothSeconds");
            Assert.That(config.FollowMaxLagCells, Is.GreaterThanOrEqualTo(0f), "FollowMaxLagCells");
            Assert.That(config.LiftScale, Is.GreaterThan(0f), "LiftScale");
            Assert.That(config.TargetResponseRatio, Is.GreaterThan(0f), "TargetResponseRatio");
            Assert.That(config.TargetEdgePadding, Is.GreaterThanOrEqualTo(0f), "TargetEdgePadding");
            Assert.That(config.MergeExtraDistance, Is.GreaterThanOrEqualTo(0f), "MergeExtraDistance");
            Assert.That(config.SettleSpeed, Is.GreaterThan(0f), "SettleSpeed");
            Assert.That(config.SettleEndDistance, Is.GreaterThan(0f), "SettleEndDistance");
        }

        private static BoardGestureConfig Read(Row row)
        {
            var buf = new ByteBuf();
            buf.WriteSize(1);
            buf.WriteInt(row.DragThresholdPixels);
            buf.WriteFloat(row.FollowSmoothSeconds);
            buf.WriteFloat(row.FollowMaxLagCells);
            buf.WriteFloat(row.LiftScale);
            buf.WriteFloat(row.TargetResponseRatio);
            buf.WriteFloat(row.TargetEdgePadding);
            buf.WriteFloat(row.MergeExtraDistance);
            buf.WriteFloat(row.SettleSpeed);
            buf.WriteFloat(row.SettleEndDistance);
            var table = new TbBoardGestureConfig(buf);
            Assert.That(buf.Remaining, Is.Zero, "生成代码应读完受控输入的全部字段");
            return table.Data;
        }

        private static void AssertSame(Row expected, BoardGestureConfig actual)
        {
            Assert.That(actual.DragThresholdPixels, Is.EqualTo(expected.DragThresholdPixels), "DragThresholdPixels");
            Assert.That(actual.FollowSmoothSeconds, Is.EqualTo(expected.FollowSmoothSeconds), "FollowSmoothSeconds");
            Assert.That(actual.FollowMaxLagCells, Is.EqualTo(expected.FollowMaxLagCells), "FollowMaxLagCells");
            Assert.That(actual.LiftScale, Is.EqualTo(expected.LiftScale), "LiftScale");
            Assert.That(actual.TargetResponseRatio, Is.EqualTo(expected.TargetResponseRatio), "TargetResponseRatio");
            Assert.That(actual.TargetEdgePadding, Is.EqualTo(expected.TargetEdgePadding), "TargetEdgePadding");
            Assert.That(actual.MergeExtraDistance, Is.EqualTo(expected.MergeExtraDistance), "MergeExtraDistance");
            Assert.That(actual.SettleSpeed, Is.EqualTo(expected.SettleSpeed), "SettleSpeed");
            Assert.That(actual.SettleEndDistance, Is.EqualTo(expected.SettleEndDistance), "SettleEndDistance");
        }
    }
}
