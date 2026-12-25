using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using Luban;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using NUnit.Framework.Internal.Builders;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// 服务端玩法候选的 Unity 同源回放（#304）：用同一批次的隔离客户端表和 Unity 编译的共享规则，执行候选快测报告里的同一份存档、
    /// 序号、逻辑时间和指令，逐条对照候选模块给出的拒绝码、事件、完整状态与摘要。
    /// 输入由 <c>dotnet run --project GameServer/Tests/GameplayCandidateCheck</c> 写到 .agents/runs/gameplay-candidate/unity/&lt;样本&gt;/；
    /// 没有这批输入时不生成对照用例，只剩 <see cref="FormalTablesReplayTheSame"/>；它不涉及候选。
    /// </summary>
    [OmitReplayWithoutBatch]
    public class GameplayCandidateReplayTests
    {
        /// <summary>来源为空时 Unity 自带的 NUnit 会给参数化用例补一条必失败的占位（No arguments were provided），这里去掉它。</summary>
        [AttributeUsage(AttributeTargets.Class)]
        private sealed class OmitReplayWithoutBatchAttribute : NUnitAttribute, IFixtureBuilder
        {
            public IEnumerable<TestSuite> BuildFrom(ITypeInfo typeInfo)
            {
                var fixture = new NUnitTestFixtureBuilder().BuildFrom(typeInfo);
                if (!Samples().Any())
                    fixture.Tests.Remove(fixture.Tests.Single(test => test.Name == nameof(UnityMatchesTheCandidateStepByStep)));
                yield return fixture;
            }
        }

        private const long OpeningTime = 1_700_000_000;

        private static string BatchRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "../../.agents/runs/gameplay-candidate/unity"));

        private static IEnumerable<string> Samples() => Directory.Exists(BatchRoot)
            ? Directory.GetDirectories(BatchRoot).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal)
            : Array.Empty<string>();

        [TestCaseSource(nameof(Samples))]
        public void UnityMatchesTheCandidateStepByStep(string sample)
        {
            string root = Path.Combine(BatchRoot, sample);
            var report = JObject.Parse(File.ReadAllText(Path.Combine(root, "report.json")));
            var tables = Load(Path.Combine(root, "client"));
            var rules = Rules(tables);
            Assert.That(rules.PlayVersion, Is.EqualTo((string)report["candidate"]["playVersion"]), "客户端表与候选是同一版规则");
            Assert.That(Fingerprint((JObject)report["input"]), Is.EqualTo((string)report["inputFingerprint"]), "输入指纹");

            byte[] opening = Convert.FromBase64String((string)report["input"]["initialState"]);
            var operations = (JArray)report["input"]["operations"];
            var expected = (JArray)report["trace"]["steps"];
            Assert.That(expected.Count, Is.EqualTo(operations.Count).And.GreaterThan(0));
            Assert.That(MergeGame.Restore(rules, opening).ComputeStateDigest(0), Is.EqualTo((string)report["trace"]["openingDigest"]), "开局摘要");

            int taps = 0;
            string last = null;
            // 跑两次：连续执行，以及每条之后存档再恢复。
            foreach (bool resume in new[] { false, true })
            {
                var game = MergeGame.Restore(rules, opening);
                for (int i = 0; i < operations.Count; i++)
                {
                    var command = Command(operations[i]);
                    long sequence = (long)operations[i]["sequence"];
                    var outcome = game.Submit(command, sequence, (long)operations[i]["logicalTime"], allowGm: true);
                    string step = $"{sample} 第 {i + 1} 条 {command.Kind}（{(resume ? "逐条恢复" : "连续执行")}）";
                    last = game.ComputeStateDigest(sequence);
                    Assert.That((int)outcome.Rejection, Is.EqualTo((int)expected[i]["rejection"]), step + "的拒绝码");
                    Assert.That(outcome.Events.Select(Row), Is.EqualTo(expected[i]["events"].Select(Row)), step + "的事件顺序");
                    Assert.That(Convert.ToBase64String(game.SaveState()), Is.EqualTo((string)expected[i]["saved"]), step + "后的完整状态");
                    Assert.That(last, Is.EqualTo((string)expected[i]["digest"]), step + "后的摘要");
                    if (command.Kind == MergeCommandType.TapEmitter && outcome.Accepted)
                    {
                        taps++;
                        int spent = -outcome.Events.Where(item => item.Kind == MergeEventKind.ResourceChanged && item.ResourceType == RewardType.Stamina)
                            .Sum(item => item.Amount);
                        Assert.That(spent, Is.EqualTo(tables.TbGameConfig.Data.EmitterStaminaCost), step + "的体力花费取本版表值");
                    }
                    if (resume)
                        game = MergeGame.Restore(rules, game.SaveState());
                }
            }

            Assert.That(taps, Is.GreaterThan(0), "场景里有成功的手动发射");
            // 写进 Editor 日志，供留证时与快测输出对照。
            Debug.Log($"候选回放 {sample}：{rules.PlayVersion}，指令 {operations.Count} 条，手动发射体力 {tables.TbGameConfig.Data.EmitterStaminaCost}，" +
                $"输入指纹 {(string)report["inputFingerprint"]}，Unity 末尾摘要 {last}，候选末尾摘要 {(string)expected[expected.Count - 1]["digest"]}");
        }

        /// <summary>正式客户端表开局，第一对可合成的棋子提交两次（第二次被拒绝）：连续执行与逐条恢复的结果相同。</summary>
        [Test]
        public void FormalTablesReplayTheSame()
        {
            var rules = Rules(Load(Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary")));
            byte[] opening = MergeGame.Create(rules, OpeningTime).SaveState();
            var state = MergeGame.Restore(rules, opening).State;
            var cells = Enumerable.Range(0, state.Cells.Count).ToArray();
            var pair = cells.SelectMany(source => cells.Select(target => (source, target)))
                .First(item => MergeCellAccess.CanMerge(rules, state, item.source, item.target));

            var continuous = MergeGame.Restore(rules, opening);
            for (int sequence = 1; sequence <= 2; sequence++)
            {
                var drag = MergeCommand.Drag(pair.source, pair.target);
                var resumed = MergeGame.Restore(rules, continuous.SaveState());
                var expected = continuous.Submit(drag, sequence, OpeningTime + sequence);
                var actual = resumed.Submit(drag, sequence, OpeningTime + sequence);
                Assert.That(expected.Accepted, Is.EqualTo(sequence == 1));
                Assert.That(actual.Rejection, Is.EqualTo(expected.Rejection));
                Assert.That(actual.Events, Is.EqualTo(expected.Events));
                Assert.That(resumed.ComputeStateDigest(sequence), Is.EqualTo(continuous.ComputeStateDigest(sequence)));
            }
        }

        private static Tables Load(string root) => new Tables(file => new ByteBuf(File.ReadAllBytes(Path.Combine(root, file + ".bytes"))));

        private static MergeRules Rules(Tables tables) => MergeRules.FromTables(new MergeRuleSources
        {
            Boards = tables.TbMergeBoardConfig.dataList.ConvertAll(MergeRuleRows.Board),
            Settings = MergeRuleRows.Settings(tables.TbGameConfig.Data),
            Pieces = tables.TbMergePieceConfig.dataList.ConvertAll(MergeRuleRows.Piece),
            CellStates = tables.TbMergeCellStateConfig.dataList.ConvertAll(MergeRuleRows.CellStateRule),
            InitialCells = tables.TbMergeInitialBoardConfig.dataList.ConvertAll(MergeRuleRows.InitialCell),
            BackpackExpansions = tables.TbMergeBackpackExpandConfig.dataList.ConvertAll(MergeRuleRows.BackpackExpansion),
            Orders = tables.TbMergeOrderConfig.dataList.ConvertAll(MergeRuleRows.Order),
            Schedules = tables.TbMergeScheduleConfig.dataList.ConvertAll(MergeRuleRows.Schedule),
            Days = tables.TbMergeDayRewardConfig.dataList.ConvertAll(MergeRuleRows.Day),
            Shop = MergeRuleRows.Shop(tables.TbMergeShopConfig.Data),
            Tools = MergeRuleRows.Tools(tables.TbMergeToolConfig.Data),
            Assist = MergeRuleRows.Assist(tables.TbMergeAssistConfig.Data)
        });

        private static MergeCommand Command(JToken item) => MergeCommand.Create(Kind(item), (int)item["a"], (int)item["b"], (int)item["c"], Ink(item));

        private static MergeCommandType Kind(JToken item) => (MergeCommandType)Enum.Parse(typeof(MergeCommandType), (string)item["kind"]);

        private static byte[] Ink(JToken item) => (string)item["ink"] is { } ink ? Convert.FromBase64String(ink) : null;

        private static (int, int, int, int, int) Row(MergeEvent item) => ((int)item.Kind, item.Source, item.Target, item.Piece, item.Value);

        private static (int, int, int, int, int) Row(JToken item) =>
            ((int)item["kind"], (int)item["source"], (int)item["target"], (int)item["piece"], (int)item["value"]);

        // 写法与 GameHeadless/CandidateRun.cs 的 Fingerprint 相同。
        private static string Fingerprint(JObject input)
        {
            var lines = input["operations"].Select(item => $"{(long)item["sequence"]}|{(long)item["logicalTime"]}|{(int)Kind(item)}|" +
                $"{(int)item["a"]}|{(int)item["b"]}|{(int)item["c"]}|{Convert.ToBase64String(Ink(item) ?? Array.Empty<byte>())}");
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines.Prepend((string)input["initialState"])))).Select(b => b.ToString("x2")));
        }
    }
}
