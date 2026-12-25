using System;
using System.Collections.Generic;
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
    /// <summary>#571、#618 棋盘引导单例：生成代码逐字段读回受控输入，生产 Binary 与 JSON 一致且在 spec #570、#615 配置节的范围内，测试覆盖按作用域生效。</summary>
    public class BoardGuideConfigTests
    {
        [Serializable]
        private class Row
        {
            public int HandLastDay;
            public float[] EmitterHandWaitSeconds;
            public float DepotHandIdleSeconds;
            public float BoardFullIdleSeconds;
            public float FirstOrderTipSeconds;
            public float NewBagTipSeconds;
            public int[] OpeningPieceIds;
            public int SuitcaseId;
            public int DoubleSuitcaseId;
            public int FirstBagId;
            public int[] HatPieceIds;
            public int[] BrushPieceIds;
            public int MakeupPouchId;
            public float ToolNoticeSeconds;
            public float ToolDemoSeconds;
            public float MagnetDemoDistance;
            public int StylerDemoReadyWeight;
            public int StylerDemoValueWeight;
            public float StylerDemoDistanceCap;
            public float AssistRevealSeconds;
            public float AssistTapDelaySeconds;
        }

        [Serializable]
        private class Rows
        {
            public Row[] rows;
        }

        // 两组受控输入每个字段都不同，且组内字段值互不相同，字段错位或漏读都会失败。
        private static readonly Row ControlledA = new Row
        {
            HandLastDay = 2, EmitterHandWaitSeconds = new[] { 1.5f }, DepotHandIdleSeconds = 0.5f, BoardFullIdleSeconds = 0.25f,
            FirstOrderTipSeconds = 0.75f, NewBagTipSeconds = 3f, OpeningPieceIds = new[] { 11, 12, 13 }, SuitcaseId = 14,
            DoubleSuitcaseId = 15, FirstBagId = 16, HatPieceIds = new[] { 17, 18 }, BrushPieceIds = new[] { 19, 20, 21 }, MakeupPouchId = 22,
            ToolNoticeSeconds = 5.5f, ToolDemoSeconds = 6.5f, MagnetDemoDistance = 7.5f, StylerDemoReadyWeight = 23,
            StylerDemoValueWeight = 24, StylerDemoDistanceCap = 8.5f, AssistRevealSeconds = 9.5f, AssistTapDelaySeconds = 10.5f
        };

        private static readonly Row ControlledB = new Row
        {
            HandLastDay = 9, EmitterHandWaitSeconds = new[] { 7f, 2.5f, 30f, 12f }, DepotHandIdleSeconds = 6f, BoardFullIdleSeconds = 1.25f,
            FirstOrderTipSeconds = 4.5f, NewBagTipSeconds = 0.125f, OpeningPieceIds = new[] { 53, 52, 51 }, SuitcaseId = 50,
            DoubleSuitcaseId = 49, FirstBagId = 48, HatPieceIds = new[] { 47, 46 }, BrushPieceIds = new[] { 45, 44, 43 }, MakeupPouchId = 42,
            ToolNoticeSeconds = 18.5f, ToolDemoSeconds = 17.5f, MagnetDemoDistance = 16.5f, StylerDemoReadyWeight = 41,
            StylerDemoValueWeight = 40, StylerDemoDistanceCap = 15.5f, AssistRevealSeconds = 14.5f, AssistTapDelaySeconds = 13.5f
        };

        private static string BinaryPath(string table) => Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/" + table + ".bytes");

        [TearDown]
        public void ResetTable() => TbBoardGuideConfig.ResetCache();

        [Test]
        public void BoardGuideConfigReadsEveryFieldFromControlledInputs()
        {
            AssertSame(ControlledA, Read(ControlledA));
            AssertSame(ControlledB, Read(ControlledB));
        }

        [Test]
        public void BoardGuideConfigProductionBinaryMatchesJsonWithinRanges()
        {
            var config = new TbBoardGuideConfig(new ByteBuf(File.ReadAllBytes(BinaryPath("tbboardguideconfig")))).Data;
            string json = File.ReadAllText(Path.Combine(Application.dataPath, "../Configs/Json/tbboardguideconfig.json"));
            var rows = JsonUtility.FromJson<Rows>("{\"rows\":" + json + "}").rows;

            Assert.That(rows, Has.Length.EqualTo(1));
            AssertSame(rows[0], config);
            Assert.That(config.HandLastDay, Is.GreaterThanOrEqualTo(1), "HandLastDay");
            Assert.That(config.EmitterHandWaitSeconds, Is.Not.Empty.And.All.GreaterThan(0f), "EmitterHandWaitSeconds");
            Assert.That(config.DepotHandIdleSeconds, Is.GreaterThan(0f), "DepotHandIdleSeconds");
            Assert.That(config.BoardFullIdleSeconds, Is.GreaterThan(0f), "BoardFullIdleSeconds");
            Assert.That(config.FirstOrderTipSeconds, Is.GreaterThan(0f), "FirstOrderTipSeconds");
            Assert.That(config.NewBagTipSeconds, Is.GreaterThan(0f), "NewBagTipSeconds");
            Assert.That(config.OpeningPieceIds, Has.Count.EqualTo(3), "OpeningPieceIds");
            Assert.That(config.HatPieceIds, Has.Count.EqualTo(2), "HatPieceIds");
            Assert.That(config.BrushPieceIds, Has.Count.EqualTo(3), "BrushPieceIds");
            Assert.That(config.ToolNoticeSeconds, Is.GreaterThan(0f), "ToolNoticeSeconds");
            Assert.That(config.ToolDemoSeconds, Is.GreaterThan(0f), "ToolDemoSeconds");
            Assert.That(config.MagnetDemoDistance, Is.GreaterThanOrEqualTo(0f), "MagnetDemoDistance");
            Assert.That(config.StylerDemoReadyWeight, Is.GreaterThanOrEqualTo(0), "StylerDemoReadyWeight");
            Assert.That(config.StylerDemoValueWeight, Is.GreaterThanOrEqualTo(0), "StylerDemoValueWeight");
            Assert.That(config.StylerDemoDistanceCap, Is.GreaterThanOrEqualTo(0f), "StylerDemoDistanceCap");
            Assert.That(config.AssistRevealSeconds, Is.GreaterThan(0f), "AssistRevealSeconds");
            Assert.That(config.AssistTapDelaySeconds, Is.GreaterThanOrEqualTo(0f), "AssistTapDelaySeconds");
        }

        // 引导按“合成这一级得到下一级”推出下一步，配置的棋子必须在同一条链上首尾相接。
        [Test]
        public void BoardGuideConfigPiecesFollowTheMergeChains()
        {
            var config = new TbBoardGuideConfig(new ByteBuf(File.ReadAllBytes(BinaryPath("tbboardguideconfig")))).Data;
            var pieces = new TbMergePieceConfig(new ByteBuf(File.ReadAllBytes(BinaryPath("tbmergepiececonfig"))));

            AssertChain(pieces, config.OpeningPieceIds.Concat(new[] { config.SuitcaseId, config.DoubleSuitcaseId }).ToList());
            AssertChain(pieces, config.HatPieceIds);
            AssertChain(pieces, config.BrushPieceIds.Concat(new[] { config.MakeupPouchId }).ToList());
            Assert.That(pieces.GetOrDefaultNoStatic(config.FirstBagId), Is.Not.Null, $"FirstBagId {config.FirstBagId}");
        }

        [Test]
        public void BoardGuideConfigTestOverrideIsScoped()
        {
            // 生产表用生产 Binary 装进单例缓存（EditMode 没有资源模块，ConfigSystem 不可用）。
            var production = new TbBoardGuideConfig(new ByteBuf(File.ReadAllBytes(BinaryPath("tbboardguideconfig"))));
            typeof(TbBoardGuideConfig).GetField("m_instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, production); // redline-ok: 注入夹具，EditMode 没有资源模块
            // EditMode 没有单例系统：绕过构造函数直接放进单例缓存，只验证 Config 的取值顺序。
            var mgr = (BoardGuideConfigMgr)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(BoardGuideConfigMgr));
            var a = Read(ControlledA);
            var b = Read(ControlledB);
            Assert.That(mgr.Config, Is.SameAs(production.Data), "未覆盖时读生产值");

            using (BoardGuideConfigMgr.OverrideForTests(a))
            {
                Assert.That(mgr.Config, Is.SameAs(a), "覆盖期间读覆盖值");
                using (BoardGuideConfigMgr.OverrideForTests(b))
                    Assert.That(mgr.Config, Is.SameAs(b), "内层覆盖优先");
                Assert.That(mgr.Config, Is.SameAs(a), "内层离开后回到外层覆盖");
            }

            Assert.That(mgr.Config, Is.SameAs(production.Data), "离开作用域后读回生产值");
        }

        private static void AssertChain(TbMergePieceConfig pieces, IReadOnlyList<int> ids)
        {
            for (int i = 0; i + 1 < ids.Count; i++)
                Assert.That(pieces.Get(ids[i]).MergeResultId, Is.EqualTo(ids[i + 1]), $"棋子 {ids[i]} 的下一级");
        }

        private static BoardGuideConfig Read(Row row)
        {
            var buf = new ByteBuf();
            buf.WriteSize(1);
            buf.WriteInt(row.HandLastDay);
            buf.WriteSize(row.EmitterHandWaitSeconds.Length);
            foreach (float seconds in row.EmitterHandWaitSeconds) buf.WriteFloat(seconds);
            buf.WriteFloat(row.DepotHandIdleSeconds);
            buf.WriteFloat(row.BoardFullIdleSeconds);
            buf.WriteFloat(row.FirstOrderTipSeconds);
            buf.WriteFloat(row.NewBagTipSeconds);
            WriteIds(buf, row.OpeningPieceIds);
            buf.WriteInt(row.SuitcaseId);
            buf.WriteInt(row.DoubleSuitcaseId);
            buf.WriteInt(row.FirstBagId);
            WriteIds(buf, row.HatPieceIds);
            WriteIds(buf, row.BrushPieceIds);
            buf.WriteInt(row.MakeupPouchId);
            buf.WriteFloat(row.ToolNoticeSeconds);
            buf.WriteFloat(row.ToolDemoSeconds);
            buf.WriteFloat(row.MagnetDemoDistance);
            buf.WriteInt(row.StylerDemoReadyWeight);
            buf.WriteInt(row.StylerDemoValueWeight);
            buf.WriteFloat(row.StylerDemoDistanceCap);
            buf.WriteFloat(row.AssistRevealSeconds);
            buf.WriteFloat(row.AssistTapDelaySeconds);
            var table = new TbBoardGuideConfig(buf);
            Assert.That(buf.Remaining, Is.Zero, "生成代码应读完受控输入的全部字段");
            return table.Data;
        }

        private static void WriteIds(ByteBuf buf, int[] ids)
        {
            buf.WriteSize(ids.Length);
            foreach (int id in ids) buf.WriteInt(id);
        }

        private static void AssertSame(Row expected, BoardGuideConfig actual)
        {
            Assert.That(actual.HandLastDay, Is.EqualTo(expected.HandLastDay), "HandLastDay");
            Assert.That(actual.EmitterHandWaitSeconds, Is.EqualTo(expected.EmitterHandWaitSeconds), "EmitterHandWaitSeconds");
            Assert.That(actual.DepotHandIdleSeconds, Is.EqualTo(expected.DepotHandIdleSeconds), "DepotHandIdleSeconds");
            Assert.That(actual.BoardFullIdleSeconds, Is.EqualTo(expected.BoardFullIdleSeconds), "BoardFullIdleSeconds");
            Assert.That(actual.FirstOrderTipSeconds, Is.EqualTo(expected.FirstOrderTipSeconds), "FirstOrderTipSeconds");
            Assert.That(actual.NewBagTipSeconds, Is.EqualTo(expected.NewBagTipSeconds), "NewBagTipSeconds");
            Assert.That(actual.OpeningPieceIds, Is.EqualTo(expected.OpeningPieceIds), "OpeningPieceIds");
            Assert.That(actual.SuitcaseId, Is.EqualTo(expected.SuitcaseId), "SuitcaseId");
            Assert.That(actual.DoubleSuitcaseId, Is.EqualTo(expected.DoubleSuitcaseId), "DoubleSuitcaseId");
            Assert.That(actual.FirstBagId, Is.EqualTo(expected.FirstBagId), "FirstBagId");
            Assert.That(actual.HatPieceIds, Is.EqualTo(expected.HatPieceIds), "HatPieceIds");
            Assert.That(actual.BrushPieceIds, Is.EqualTo(expected.BrushPieceIds), "BrushPieceIds");
            Assert.That(actual.MakeupPouchId, Is.EqualTo(expected.MakeupPouchId), "MakeupPouchId");
            Assert.That(actual.ToolNoticeSeconds, Is.EqualTo(expected.ToolNoticeSeconds), "ToolNoticeSeconds");
            Assert.That(actual.ToolDemoSeconds, Is.EqualTo(expected.ToolDemoSeconds), "ToolDemoSeconds");
            Assert.That(actual.MagnetDemoDistance, Is.EqualTo(expected.MagnetDemoDistance), "MagnetDemoDistance");
            Assert.That(actual.StylerDemoReadyWeight, Is.EqualTo(expected.StylerDemoReadyWeight), "StylerDemoReadyWeight");
            Assert.That(actual.StylerDemoValueWeight, Is.EqualTo(expected.StylerDemoValueWeight), "StylerDemoValueWeight");
            Assert.That(actual.StylerDemoDistanceCap, Is.EqualTo(expected.StylerDemoDistanceCap), "StylerDemoDistanceCap");
            Assert.That(actual.AssistRevealSeconds, Is.EqualTo(expected.AssistRevealSeconds), "AssistRevealSeconds");
            Assert.That(actual.AssistTapDelaySeconds, Is.EqualTo(expected.AssistTapDelaySeconds), "AssistTapDelaySeconds");
        }
    }
}
