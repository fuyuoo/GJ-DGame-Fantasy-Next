using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DGame.Tests
{
    /// <summary>
    /// 热更程序集的登记与加载顺序约定，见 .agents/skills/dgame-dev/references/hotfix-workflow.md「程序集边界」。
    /// </summary>
    public static class HotUpdateAssemblyRules
    {
        public const string SHARED_GAMEPLAY = "DGame.SharedGameplay";
        private const string ENABLE_OBFUZ = "ENABLE_OBFUZ";
        private static readonly string[] s_sharedGameplayConsumers = { "GameProto", "GameLogic" };

        /// <param name="hotUpdate">HybridCLRSettings 的有序热更清单（不带 .dll），加载顺序以它为准。</param>
        /// <param name="updateSettingsHotUpdate">UpdateSettings.HotUpdateAssemblies（带 .dll）。</param>
        /// <param name="obfuscated">Obfuz 的 assembliesToObfuscate。</param>
        /// <param name="references">运行时程序集 → 它实际引用的程序集名，含热更与非热更程序集。</param>
        public static List<string> Violations(IReadOnlyList<string> hotUpdate, IReadOnlyList<string> updateSettingsHotUpdate,
            IEnumerable<string> obfuscated, IReadOnlyDictionary<string, IReadOnlyCollection<string>> references)
        {
            var violations = new List<string>();

            var expected = hotUpdate.Select(name => name + ".dll").ToList();
            if (!expected.SequenceEqual(updateSettingsHotUpdate))
                violations.Add("UpdateSettings.HotUpdateAssemblies 应与 HybridCLRSettings 同序为 [" + string.Join(", ", expected)
                               + "]，实际 [" + string.Join(", ", updateSettingsHotUpdate) + "]");

            violations.AddRange(obfuscated.Where(name => !hotUpdate.Contains(name)).Select(name => "Obfuz 混淆清单含非热更程序集 " + name));

            int sharedIndex = IndexOf(hotUpdate, SHARED_GAMEPLAY);
            foreach (string consumer in s_sharedGameplayConsumers)
            {
                int consumerIndex = IndexOf(hotUpdate, consumer);
                if (consumerIndex < 0)
                    violations.Add("热更清单缺少 " + consumer);
                else if (sharedIndex < 0 || sharedIndex > consumerIndex)
                    violations.Add(SHARED_GAMEPLAY + " 应排在 " + consumer + " 之前");
            }

            foreach (var pair in references.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                int index = IndexOf(hotUpdate, pair.Key);
                if (index < 0)
                    violations.AddRange(pair.Value.Where(hotUpdate.Contains).OrderBy(name => name, StringComparer.Ordinal)
                        .Select(referenced => "非热更程序集 " + pair.Key + " 引用了热更程序集 " + referenced));
                else
                    violations.AddRange(ReferencesLoadedLater(hotUpdate, index, pair.Value)
                        .Select(referenced => "热更程序集 " + pair.Key + " 引用的 " + referenced + " 应排在它之前"));
            }

            return violations;
        }

        /// <summary>从 bytes 只读出的程序集元数据。</summary>
        public sealed class AssemblyBytes
        {
            public readonly string Name;
            public readonly IReadOnlyCollection<string> References;
            public readonly IReadOnlyCollection<string> Types;

            public AssemblyBytes(string name, IReadOnlyCollection<string> references, IReadOnlyCollection<string> types)
            {
                Name = name;
                References = references;
                Types = types;
            }
        }

        public const string MERGE_GAME_TYPE = SHARED_GAMEPLAY + ".MergeGame";

        /// <summary>
        /// LoadAssemblyProcedure 可寻址时以清单条目名为地址，否则加载 bytesFolder/条目名+扩展名；YooAsset 按文件名去扩展名寻址。
        /// </summary>
        /// <param name="hotUpdate">UpdateSettings.HotUpdateAssemblies（带 .dll），加载顺序以它为准。</param>
        /// <param name="aotMeta">UpdateSettings.AOTMetaAssemblies（带 .dll）。</param>
        /// <param name="bytesFolder">Assets/ 加 UpdateSettings.AssemblyTextAssetPath。</param>
        /// <param name="extension">UpdateSettings.AssemblyTextAssetExtension。</param>
        /// <param name="dllCollectPaths">YooAsset DLL 收集组的收集路径。</param>
        /// <param name="collected">资源包里按文件名寻址的全部资源路径。</param>
        /// <param name="bytes">资源包里 bytes 路径 → 元数据；清单条目对应的路径不在其中即视为缺 bytes。</param>
        public static List<string> BytesViolations(IReadOnlyList<string> hotUpdate, IReadOnlyList<string> aotMeta, string bytesFolder,
            string extension, IReadOnlyCollection<string> dllCollectPaths, IReadOnlyCollection<string> collected,
            IReadOnlyDictionary<string, AssemblyBytes> bytes)
        {
            var violations = new List<string>();
            var entries = hotUpdate.Concat(aotMeta).ToList();
            violations.AddRange(entries.GroupBy(entry => entry, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1)
                .Select(group => "清单条目 " + group.Key + " 重复，地址不唯一"));

            var hotUpdateNames = hotUpdate.Select(AssemblyNameOf).ToList();
            foreach (string entry in entries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string path = bytesFolder + "/" + entry + extension;
                string address = Path.GetFileNameWithoutExtension(path);
                if (address != entry)
                    violations.Add(path + " 的地址为 " + address + "，与加载器使用的条目名 " + entry + " 不一致");
                if (!dllCollectPaths.Any(collectPath => path.StartsWith(collectPath.TrimEnd('/') + "/", StringComparison.Ordinal)))
                    violations.Add(path + " 不在 YooAsset DLL 收集组 [" + string.Join(", ", dllCollectPaths) + "] 内");
                var sameAddress = collected.Where(p => string.Equals(Path.GetFileNameWithoutExtension(p), address, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(p => p, StringComparer.Ordinal).ToList();
                if (sameAddress.Count > 1)
                    violations.Add("地址 " + address + " 不唯一：" + string.Join("、", sameAddress));

                if (!bytes.TryGetValue(path, out var assembly))
                {
                    violations.Add("缺少 " + entry + " 的 bytes：" + path);
                    continue;
                }

                string expectedName = AssemblyNameOf(entry);
                if (assembly.Name != expectedName)
                    violations.Add(path + " 的程序集名为 " + assembly.Name + "，应为 " + expectedName);

                int index = IndexOf(hotUpdateNames, expectedName);
                if (index < 0)
                    continue;

                if (expectedName == SHARED_GAMEPLAY)
                {
                    violations.AddRange(assembly.References.Where(name => !IsBaseLibrary(name)).OrderBy(name => name, StringComparer.Ordinal)
                        .Select(name => SHARED_GAMEPLAY + " 的 bytes 只能引用基础库，不应引用 " + name));
                    if (!assembly.Types.Contains(MERGE_GAME_TYPE))
                        violations.Add(SHARED_GAMEPLAY + " 的 bytes 缺少类型 " + MERGE_GAME_TYPE);
                    continue;
                }

                violations.AddRange(ReferencesLoadedLater(hotUpdateNames, index, assembly.References)
                    .Select(referenced => "热更 bytes " + expectedName + " 引用的 " + referenced + " 应排在它之前"));
            }

            return violations;
        }

        /// <summary>
        /// Obfuz 构建管线与 ENABLE_OBFUZ 一起开关：只开管线会混淆出包而运行时不装密钥，只开宏会装密钥却没有混淆。
        /// </summary>
        /// <param name="buildPipelineEnabled">ObfuzSettings 的 buildPipelineSettings.enable。</param>
        /// <param name="defineSymbols">Standalone 的脚本宏，分号分隔。</param>
        public static List<string> ObfuzSwitchViolations(bool buildPipelineEnabled, string defineSymbols)
        {
            bool defined = defineSymbols.Split(';').Any(symbol => symbol.Trim() == ENABLE_OBFUZ);
            if (buildPipelineEnabled == defined)
                return new List<string>();
            return new List<string>
            {
                "Obfuz 构建管线" + (buildPipelineEnabled ? "开启" : "关闭") + "，Standalone 宏" + (defined ? "含" : "不含") + " " + ENABLE_OBFUZ + "，两者须一起开关"
            };
        }

        /// <summary>
        /// 共享核心只引用基础库（netstandard、mscorlib、System、System.*）；当前 bytes 实际引用 mscorlib、System、System.Core。
        /// </summary>
        private static bool IsBaseLibrary(string name) =>
            name == "netstandard" || name == "mscorlib" || name == "System" || name.StartsWith("System.", StringComparison.Ordinal);

        /// <summary>
        /// 加载顺序：热更清单第 index 项引用的热更程序集须排在它之前；返回排在它之后的，按名字排序。
        /// </summary>
        private static IEnumerable<string> ReferencesLoadedLater(IReadOnlyList<string> hotUpdate, int index, IEnumerable<string> references) =>
            references.Where(name => IndexOf(hotUpdate, name) > index).OrderBy(name => name, StringComparer.Ordinal);

        private static string AssemblyNameOf(string entry) =>
            entry.EndsWith(".dll", StringComparison.Ordinal) ? entry.Substring(0, entry.Length - ".dll".Length) : entry;

        private static int IndexOf(IReadOnlyList<string> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == name)
                    return i;
            }

            return -1;
        }
    }
}
