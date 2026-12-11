using System;
using System.Collections.Generic;
using System.Linq;
using HybridCLR;
using NUnit.Framework;
using Obfuz.Settings;
using UnityEditor.Compilation;

namespace DGame.Tests
{
    public class HotUpdateAssemblyTests
    {
        private static readonly string[] s_hotUpdate = { "Net", HotUpdateAssemblyRules.SHARED_GAMEPLAY, "GameProto", "GameLogic" };

        private static Dictionary<string, IReadOnlyCollection<string>> References() => new Dictionary<string, IReadOnlyCollection<string>>
        {
            ["Net"] = new[] { "netstandard" },
            [HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new[] { "netstandard" },
            ["GameProto"] = new[] { "netstandard", "Net" },
            ["GameLogic"] = new[] { "netstandard", "Runtime", "Net", HotUpdateAssemblyRules.SHARED_GAMEPLAY, "GameProto" },
            ["Runtime"] = new[] { "netstandard" },
            ["Assembly-CSharp"] = new[] { "netstandard", "Runtime" }
        };

        private static List<string> Check(IReadOnlyList<string> hotUpdate = null, IReadOnlyList<string> updateSettings = null,
            IEnumerable<string> obfuscated = null, Dictionary<string, IReadOnlyCollection<string>> references = null)
        {
            hotUpdate = hotUpdate ?? s_hotUpdate;
            return HotUpdateAssemblyRules.Violations(hotUpdate, updateSettings ?? hotUpdate.Select(name => name + ".dll").ToList(),
                obfuscated ?? new[] { HotUpdateAssemblyRules.SHARED_GAMEPLAY, "GameLogic" }, references ?? References());
        }

        [Test]
        public void ProjectHotUpdateManifestFollowsRules()
        {
            var hotUpdate = SettingsUtil.HotUpdateAssemblyNamesExcludePreserved;
            Assert.That(hotUpdate, Is.Not.Empty, "HybridCLRSettings 没有热更程序集");
            var runtime = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(a => a.name).ToList();
            Assert.That(runtime, Does.Contain("Assembly-CSharp"));
            Assert.That(hotUpdate.Except(runtime), Is.Empty, "热更清单里有不是运行时程序集的名字");

            var loaded = AppDomain.CurrentDomain.GetAssemblies().GroupBy(a => a.GetName().Name).ToDictionary(g => g.Key, g => g.First());
            Assert.That(runtime.Where(name => !loaded.ContainsKey(name)), Is.Empty, "编辑器域里没有这些运行时程序集的编译产物");
            var references = runtime.ToDictionary(name => name,
                name => (IReadOnlyCollection<string>)loaded[name].GetReferencedAssemblies().Select(r => r.Name).ToList());

            var violations = HotUpdateAssemblyRules.Violations(hotUpdate, Settings.UpdateSettings.HotUpdateAssemblies,
                ObfuzSettings.Instance.assemblySettings.assembliesToObfuscate ?? Array.Empty<string>(), references);
            Assert.That(violations, Is.Empty, "热更程序集登记与顺序约定见 hotfix-workflow.md「程序集边界」：\n" + string.Join("\n", violations));
        }

        [Test]
        public void ConsistentManifestHasNoViolations()
        {
            Assert.That(Check(), Is.Empty);
        }

        [Test]
        public void UpdateSettingsListDifferingFromHybridClrIsReported()
        {
            Assert.That(Check(updateSettings: new[] { "Net.dll", "GameProto.dll", "DGame.SharedGameplay.dll", "GameLogic.dll" }), Is.EqualTo(new[]
            {
                "UpdateSettings.HotUpdateAssemblies 应与 HybridCLRSettings 同序为 [Net.dll, DGame.SharedGameplay.dll, GameProto.dll, GameLogic.dll]，"
                + "实际 [Net.dll, GameProto.dll, DGame.SharedGameplay.dll, GameLogic.dll]"
            }));
            Assert.That(Check(updateSettings: new[] { "Net.dll", "DGame.SharedGameplay.dll", "GameProto.dll", "GameLogic" }),
                Has.Count.EqualTo(1).And.Some.Contains("实际 [Net.dll, DGame.SharedGameplay.dll, GameProto.dll, GameLogic]"));
        }

        [Test]
        public void ObfuscatingNonHotUpdateAssemblyIsReported()
        {
            Assert.That(Check(obfuscated: new[] { "GameLogic", "Net", "GameProto" }), Is.Empty);
            Assert.That(Check(obfuscated: new[] { "GameLogic", "Runtime" }), Is.EqualTo(new[] { "Obfuz 混淆清单含非热更程序集 Runtime" }));
        }

        [Test]
        public void HotUpdateReferenceListedAfterReferrerIsReported()
        {
            Assert.That(Check(hotUpdate: new[] { HotUpdateAssemblyRules.SHARED_GAMEPLAY, "Net", "GameProto", "GameLogic" }), Is.Empty);
            Assert.That(Check(hotUpdate: new[] { HotUpdateAssemblyRules.SHARED_GAMEPLAY, "GameProto", "GameLogic", "Net" }), Is.EqualTo(new[]
            {
                "热更程序集 GameLogic 引用的 Net 应排在它之前",
                "热更程序集 GameProto 引用的 Net 应排在它之前"
            }));
        }

        [Test]
        public void SharedGameplayNotBeforeProtoAndLogicIsReported()
        {
            Assert.That(Check(hotUpdate: new[] { "Net", "GameProto", HotUpdateAssemblyRules.SHARED_GAMEPLAY, "GameLogic" }),
                Is.EqualTo(new[] { "DGame.SharedGameplay 应排在 GameProto 之前" }));

            var references = References();
            references.Remove(HotUpdateAssemblyRules.SHARED_GAMEPLAY);
            references["GameLogic"] = new[] { "Net", "GameProto" };
            Assert.That(Check(hotUpdate: new[] { "Net", "GameProto", "GameLogic" }, obfuscated: new[] { "GameLogic" }, references: references),
                Is.EqualTo(new[] { "DGame.SharedGameplay 应排在 GameProto 之前", "DGame.SharedGameplay 应排在 GameLogic 之前" }));
        }

        [Test]
        public void RuntimeAssemblyReferencingHotUpdateIsReported()
        {
            var references = References();
            references["Assembly-CSharp"] = new[] { "Runtime", "GameLogic" };
            references["Runtime"] = new[] { "Net" };
            Assert.That(Check(references: references), Is.EqualTo(new[]
            {
                "非热更程序集 Assembly-CSharp 引用了热更程序集 GameLogic",
                "非热更程序集 Runtime 引用了热更程序集 Net"
            }));
        }
    }
}
