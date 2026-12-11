using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using dnlib.DotNet;
using HybridCLR;
using NUnit.Framework;
using Obfuz.Settings;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Compilation;
using YooAsset.Editor;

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
        public void SharedGameplayConsumerMissingFromManifestIsReported()
        {
            var references = References();
            references.Remove("GameProto");
            references["GameLogic"] = new[] { "Net", HotUpdateAssemblyRules.SHARED_GAMEPLAY };
            Assert.That(Check(hotUpdate: new[] { "Net", HotUpdateAssemblyRules.SHARED_GAMEPLAY, "GameLogic" }, references: references),
                Is.EqualTo(new[] { "热更清单缺少 GameProto" }));
        }

        [Test]
        public void ProjectObfuzPipelineSwitchesWithDefine()
        {
            var violations = HotUpdateAssemblyRules.ObfuzSwitchViolations(ObfuzSettings.Instance.buildPipelineSettings.enable,
                PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Standalone));
            Assert.That(violations, Is.Empty, "改 Obfuz.asset 的 buildPipelineSettings.enable 或用 DGame Tools/HybridCLR/启用Obfuz、禁用Obfuz 让两者一致：\n"
                                              + string.Join("\n", violations));
        }

        [Test]
        public void ObfuzPipelineAndDefineOutOfStepIsReported()
        {
            Assert.That(HotUpdateAssemblyRules.ObfuzSwitchViolations(false, "ENABLE_DGAME_LOG;ENABLE_HYBRIDCLR"), Is.Empty);
            Assert.That(HotUpdateAssemblyRules.ObfuzSwitchViolations(true, "ENABLE_HYBRIDCLR; ENABLE_OBFUZ"), Is.Empty);

            Assert.That(HotUpdateAssemblyRules.ObfuzSwitchViolations(true, "ENABLE_HYBRIDCLR;ENABLE_OBFUZ_OLD"), Is.EqualTo(new[]
            {
                "Obfuz 构建管线开启，Standalone 宏不含 ENABLE_OBFUZ，两者须一起开关"
            }));
            Assert.That(HotUpdateAssemblyRules.ObfuzSwitchViolations(false, "ENABLE_OBFUZ;ENABLE_HYBRIDCLR"), Is.EqualTo(new[]
            {
                "Obfuz 构建管线关闭，Standalone 宏含 ENABLE_OBFUZ，两者须一起开关"
            }));
        }

        private const string BYTES_FOLDER = "Assets/BundleAssets/DLL";
        private static readonly string[] s_hotUpdateEntries = { "Net.dll", "DGame.SharedGameplay.dll", "GameProto.dll", "GameLogic.dll" };
        private static readonly string[] s_aotMetaEntries = { "mscorlib.dll", "UniTask.dll" };

        private static HotUpdateAssemblyRules.AssemblyBytes Bytes(string name, params string[] references) =>
            new HotUpdateAssemblyRules.AssemblyBytes(name, references, new[] { name + ".Entry" });

        /// <summary>文件名（不含 .dll 与扩展名）→ 元数据；Assembly-CSharp 是不在清单里的旧 bytes。</summary>
        private static Dictionary<string, HotUpdateAssemblyRules.AssemblyBytes> Assemblies() => new Dictionary<string, HotUpdateAssemblyRules.AssemblyBytes>
        {
            ["Net"] = Bytes("Net", "netstandard"),
            [HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new HotUpdateAssemblyRules.AssemblyBytes(HotUpdateAssemblyRules.SHARED_GAMEPLAY,
                new[] { "netstandard" }, new[] { HotUpdateAssemblyRules.MERGE_GAME_TYPE, "DGame.SharedGameplay.MergeRules" }),
            ["GameProto"] = Bytes("GameProto", "netstandard", "Net"),
            ["GameLogic"] = Bytes("GameLogic", "netstandard", "UnityEngine.CoreModule", "Net", HotUpdateAssemblyRules.SHARED_GAMEPLAY, "GameProto"),
            ["mscorlib"] = Bytes("mscorlib"),
            ["UniTask"] = Bytes("UniTask", "netstandard", "UnityEngine.CoreModule"),
            ["Assembly-CSharp"] = Bytes("Assembly-CSharp", "netstandard", "GameLogic")
        };

        private static List<string> BytesCheck(IReadOnlyList<string> hotUpdate = null, IReadOnlyList<string> aotMeta = null,
            Dictionary<string, HotUpdateAssemblyRules.AssemblyBytes> assemblies = null, string extension = ".bytes",
            string[] dllCollectPaths = null, string otherCollected = null)
        {
            var bytes = (assemblies ?? Assemblies()).ToDictionary(pair => BYTES_FOLDER + "/" + pair.Key + ".dll" + extension, pair => pair.Value);
            var collected = bytes.Keys.Append("Assets/BundleAssets/UI/MainUI.prefab").ToList();
            if (otherCollected != null)
                collected.Add(otherCollected);
            return HotUpdateAssemblyRules.BytesViolations(hotUpdate ?? s_hotUpdateEntries, aotMeta ?? s_aotMetaEntries, BYTES_FOLDER, extension,
                dllCollectPaths ?? new[] { BYTES_FOLDER }, collected, bytes);
        }

        private static HotUpdateAssemblyRules.AssemblyBytes ReadMetadata(string path)
        {
            using (var module = ModuleDefMD.Load(File.ReadAllBytes(path)))
            {
                return new HotUpdateAssemblyRules.AssemblyBytes(module.Assembly?.Name.String,
                    module.GetAssemblyRefs().Select(r => r.Name.String).ToList(), module.GetTypes().Select(t => t.FullName).ToList());
            }
        }

        [Test]
        public void ProjectAssemblyBytesMatchManifests()
        {
            var settings = Settings.UpdateSettings;
            Assert.That(settings.HotUpdateAssemblies, Is.Not.Empty, "UpdateSettings 没有热更程序集");
            Assert.That(settings.AOTMetaAssemblies, Is.Not.Empty, "UpdateSettings 没有 AOT 补充元数据程序集");
            var package = AssetBundleCollectorSettingData.Setting.Packages.Single(p => p.PackageName == settings.PackageName);
            Assert.That(package.EnableAddressable || !settings.EnableAddressable, Is.True,
                "UpdateSettings 按地址加载 DLL，资源包 " + package.PackageName + " 却没有开启可寻址");

            var dllCollectPaths = package.Groups.Single(group => group.GroupName == "DLL").Collectors.Select(c => c.CollectPath).ToList();
            var collected = BundleAssetTests.CollectedPaths(package);
            string folder = "Assets/" + settings.AssemblyTextAssetPath;
            var bytes = collected.Where(path => path.StartsWith(folder + "/", StringComparison.Ordinal)
                                                && path.EndsWith(settings.AssemblyTextAssetExtension, StringComparison.Ordinal))
                .ToDictionary(path => path, ReadMetadata);

            var violations = HotUpdateAssemblyRules.BytesViolations(settings.HotUpdateAssemblies, settings.AOTMetaAssemblies, folder,
                settings.AssemblyTextAssetExtension, dllCollectPaths, collected, bytes);
            Assert.That(violations, Is.Empty, "先执行 DGame Tools/Build/Build Dll And CopyTo AssemblyTextAssetPath，约定见 hotfix-workflow.md「DLL 加载流程」：\n"
                                              + string.Join("\n", violations));
        }

        [Test]
        public void ConsistentAssemblyBytesHaveNoViolations()
        {
            Assert.That(BytesCheck(), Is.Empty);
        }

        [Test]
        public void MissingBytesIsReported()
        {
            var assemblies = Assemblies();
            assemblies.Remove("Assembly-CSharp");
            Assert.That(BytesCheck(assemblies: assemblies), Is.Empty);

            assemblies.Remove("GameLogic");
            assemblies.Remove("UniTask");
            Assert.That(BytesCheck(assemblies: assemblies), Is.EqualTo(new[]
            {
                "缺少 GameLogic.dll 的 bytes：Assets/BundleAssets/DLL/GameLogic.dll.bytes",
                "缺少 UniTask.dll 的 bytes：Assets/BundleAssets/DLL/UniTask.dll.bytes"
            }));
        }

        [Test]
        public void BytesAssemblyNameDifferentFromEntryIsReported()
        {
            var assemblies = Assemblies();
            assemblies["GameProto"] = Bytes("GameProto", "Net");
            Assert.That(BytesCheck(assemblies: assemblies), Is.Empty);

            assemblies["GameProto"] = Bytes("GameProto.Old", "Net");
            assemblies["UniTask"] = Bytes("UniTask2");
            Assert.That(BytesCheck(assemblies: assemblies), Is.EqualTo(new[]
            {
                "Assets/BundleAssets/DLL/GameProto.dll.bytes 的程序集名为 GameProto.Old，应为 GameProto",
                "Assets/BundleAssets/DLL/UniTask.dll.bytes 的程序集名为 UniTask2，应为 UniTask"
            }));
        }

        [Test]
        public void HotUpdateBytesReferenceListedAfterReferrerIsReported()
        {
            Assert.That(BytesCheck(hotUpdate: new[] { "DGame.SharedGameplay.dll", "Net.dll", "GameProto.dll", "GameLogic.dll" }), Is.Empty);
            Assert.That(BytesCheck(hotUpdate: new[] { "DGame.SharedGameplay.dll", "GameProto.dll", "GameLogic.dll", "Net.dll" }), Is.EqualTo(new[]
            {
                "热更 bytes GameProto 引用的 Net 应排在它之前",
                "热更 bytes GameLogic 引用的 Net 应排在它之前"
            }));
        }

        [Test]
        public void SharedGameplayBytesReferencingUnityOrHotUpdateIsReported()
        {
            var assemblies = Assemblies();
            assemblies[HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new HotUpdateAssemblyRules.AssemblyBytes(HotUpdateAssemblyRules.SHARED_GAMEPLAY,
                new[] { "netstandard", "System.Core" }, new[] { HotUpdateAssemblyRules.MERGE_GAME_TYPE });
            Assert.That(BytesCheck(assemblies: assemblies), Is.Empty);

            assemblies[HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new HotUpdateAssemblyRules.AssemblyBytes(HotUpdateAssemblyRules.SHARED_GAMEPLAY,
                new[] { "netstandard", "UnityEngine.CoreModule", "Net" }, new[] { HotUpdateAssemblyRules.MERGE_GAME_TYPE });
            Assert.That(BytesCheck(assemblies: assemblies), Is.EqualTo(new[]
            {
                "DGame.SharedGameplay 的 bytes 只能引用基础库，不应引用 Net",
                "DGame.SharedGameplay 的 bytes 只能引用基础库，不应引用 UnityEngine.CoreModule"
            }));
        }

        [Test]
        public void SharedGameplayBytesReferencingNonBaseLibraryIsReported()
        {
            var assemblies = Assemblies();
            assemblies[HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new HotUpdateAssemblyRules.AssemblyBytes(HotUpdateAssemblyRules.SHARED_GAMEPLAY,
                new[] { "mscorlib", "System", "System.Core", "System.Runtime", "netstandard" }, new[] { HotUpdateAssemblyRules.MERGE_GAME_TYPE });
            Assert.That(BytesCheck(assemblies: assemblies), Is.Empty);

            assemblies[HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new HotUpdateAssemblyRules.AssemblyBytes(HotUpdateAssemblyRules.SHARED_GAMEPLAY,
                new[] { "mscorlib", "DGame.Runtime", "SystemExtensions", "Newtonsoft.Json" }, new[] { HotUpdateAssemblyRules.MERGE_GAME_TYPE });
            Assert.That(BytesCheck(assemblies: assemblies), Is.EqualTo(new[]
            {
                "DGame.SharedGameplay 的 bytes 只能引用基础库，不应引用 DGame.Runtime",
                "DGame.SharedGameplay 的 bytes 只能引用基础库，不应引用 Newtonsoft.Json",
                "DGame.SharedGameplay 的 bytes 只能引用基础库，不应引用 SystemExtensions"
            }));
        }

        [Test]
        public void SharedGameplayBytesWithoutMergeGameIsReported()
        {
            var assemblies = Assemblies();
            assemblies[HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new HotUpdateAssemblyRules.AssemblyBytes(HotUpdateAssemblyRules.SHARED_GAMEPLAY,
                new[] { "netstandard" }, new[] { "GameLogic.MergeGame", HotUpdateAssemblyRules.MERGE_GAME_TYPE });
            Assert.That(BytesCheck(assemblies: assemblies), Is.Empty);

            assemblies[HotUpdateAssemblyRules.SHARED_GAMEPLAY] = new HotUpdateAssemblyRules.AssemblyBytes(HotUpdateAssemblyRules.SHARED_GAMEPLAY,
                new[] { "netstandard" }, new[] { "DGame.SharedGameplay.MergeRules", "GameLogic.MergeGame" });
            Assert.That(BytesCheck(assemblies: assemblies), Is.EqualTo(new[] { "DGame.SharedGameplay 的 bytes 缺少类型 DGame.SharedGameplay.MergeGame" }));
        }

        [Test]
        public void DuplicateBytesAddressIsReported()
        {
            Assert.That(BytesCheck(otherCollected: "Assets/BundleAssets/UI/GameLogic.prefab"), Is.Empty);
            Assert.That(BytesCheck(otherCollected: "Assets/BundleAssets/Configs/GameLogic.dll.json"), Is.EqualTo(new[]
            {
                "地址 GameLogic.dll 不唯一：Assets/BundleAssets/Configs/GameLogic.dll.json、Assets/BundleAssets/DLL/GameLogic.dll.bytes"
            }));
            Assert.That(BytesCheck(aotMeta: new[] { "mscorlib.dll", "UniTask.dll", "gamelogic.dll" }), Is.EqualTo(new[]
            {
                "清单条目 GameLogic.dll 重复，地址不唯一"
            }));
        }

        [Test]
        public void BytesOutsideDllCollectorIsReported()
        {
            Assert.That(BytesCheck(dllCollectPaths: new[] { "Assets/BundleAssets/Configs", "Assets/BundleAssets/DLL/" }), Is.Empty);
            var violations = BytesCheck(dllCollectPaths: new[] { "Assets/BundleAssets/DLLs" });
            Assert.That(violations, Has.Count.EqualTo(6));
            Assert.That(violations, Has.Some.EqualTo("Assets/BundleAssets/DLL/GameLogic.dll.bytes 不在 YooAsset DLL 收集组 [Assets/BundleAssets/DLLs] 内"));
            Assert.That(violations, Has.All.Contains("不在 YooAsset DLL 收集组"));
        }

        [Test]
        public void FileAddressDifferentFromLoaderAddressIsReported()
        {
            Assert.That(BytesCheck(extension: ".txt"), Is.Empty);
            var violations = BytesCheck(extension: ".dll.bytes");
            Assert.That(violations, Has.Count.EqualTo(6));
            Assert.That(violations, Has.Some.EqualTo("Assets/BundleAssets/DLL/GameLogic.dll.dll.bytes 的地址为 GameLogic.dll.dll，与加载器使用的条目名 GameLogic.dll 不一致"));
            Assert.That(violations, Has.All.Contains("与加载器使用的条目名"));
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
