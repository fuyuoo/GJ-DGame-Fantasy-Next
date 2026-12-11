using System;
using System.Collections.Generic;
using System.Linq;

namespace DGame.Tests
{
    /// <summary>
    /// 热更程序集的登记与加载顺序约定，见 .agents/skills/dgame-dev/references/hotfix-workflow.md「程序集边界」。
    /// </summary>
    public static class HotUpdateAssemblyRules
    {
        public const string SHARED_GAMEPLAY = "DGame.SharedGameplay";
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
                if (sharedIndex < 0 || sharedIndex > IndexOf(hotUpdate, consumer))
                    violations.Add(SHARED_GAMEPLAY + " 应排在 " + consumer + " 之前");
            }

            foreach (var pair in references.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                int index = IndexOf(hotUpdate, pair.Key);
                foreach (string referenced in pair.Value.Where(hotUpdate.Contains).OrderBy(name => name, StringComparer.Ordinal))
                {
                    if (index < 0)
                        violations.Add("非热更程序集 " + pair.Key + " 引用了热更程序集 " + referenced);
                    else if (IndexOf(hotUpdate, referenced) > index)
                        violations.Add("热更程序集 " + pair.Key + " 引用的 " + referenced + " 应排在它之前");
                }
            }

            return violations;
        }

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
