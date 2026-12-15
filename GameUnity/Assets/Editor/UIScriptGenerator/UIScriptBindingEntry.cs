using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameLogic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DGame
{
    /// <summary>
    /// 无人值守的绑定入口（供 script_eval 与 Inspector 共用）：按节点名重建 UIBindComponent 组件列表并写出
    /// &lt;genCodePath&gt;/&lt;className&gt;_Gen.g.cs，两者来自同一次遍历；不经菜单、不写剪贴板。
    /// 只处理属于本 Prefab 的绑定组件，嵌套 Prefab 实例上的由其源 Prefab 自己生成与检查。
    /// </summary>
    public partial class UIScriptGenerator
    {
        private const string BUNDLE_ASSETS = "Assets/BundleAssets";

        private sealed class BindingPlan
        {
            public UIBindComponent Bind;
            public string Where;
            public string ClassName;
            public string FilePath;
            public string Code;
            public List<Component> Components;
        }

        /// <summary>给 Prefab 内名为 nodeName 的节点（根节点用自身名字）挂 UIBindComponent（已有则复用），写入类名与 UI 类型并保存。</summary>
        public static void ConfigureBinding(string prefabPath, string nodeName, string className, string uiType)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var nodes = root.GetComponentsInChildren<Transform>(true).Where(t => t.name == nodeName).ToArray();
                if (nodes.Length != 1)
                {
                    throw new InvalidOperationException($"{prefabPath} 里名为 {nodeName} 的节点有 {nodes.Length} 个，需要恰好 1 个");
                }

                ConfigureBinding(nodes[0].gameObject, className, uiType);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>给已加载层级里的节点挂 UIBindComponent（已有则复用），写入类名、UI 类型与默认生成路径，不保存。</summary>
        internal static UIBindComponent ConfigureBinding(GameObject node, string className, string uiType)
        {
            if (string.IsNullOrWhiteSpace(className))
            {
                throw new ArgumentException("类名不能为空", nameof(className));
            }
            if (UIScriptGeneratorSettings.GetUIGenType(uiType) == null)
            {
                throw new ArgumentException($"UI 类型 {uiType} 不在设置的 uiGenTypes 里（可选：" +
                    $"{string.Join("、", UIScriptGeneratorSettings.Instance.UIGenTypes.Select(t => t.uiTypeName))}）", nameof(uiType));
            }

            if (!node.TryGetComponent<UIBindComponent>(out var bind))
            {
                bind = node.AddComponent<UIBindComponent>();
            }
            var so = new SerializedObject(bind);
            so.FindProperty("className").stringValue = className;
            so.FindProperty("uiType").stringValue = uiType;
            var genCodePath = so.FindProperty("genCodePath");
            if (string.IsNullOrEmpty(genCodePath.stringValue))
            {
                genCodePath.stringValue = UIScriptGeneratorSettings.GetGenCodePath();
            }
            var impCodePath = so.FindProperty("impCodePath");
            if (string.IsNullOrEmpty(impCodePath.stringValue))
            {
                impCodePath.stringValue = UIScriptGeneratorSettings.GetImpCodePath();
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            return bind;
        }

        /// <summary>
        /// 对 Prefab 内每个属于本 Prefab 的 UIBindComponent 重建组件列表、写出 _Gen.g.cs，列表有变化时保存 Prefab。
        /// 返回写过的文件路径（Prefab 与 .cs），全都没变时为空。节点缺组件、字段重名、同类名生成结果不同、
        /// 缺类名或 UI 类型时抛异常且不写任何文件。写到 Assets/ 下的 .cs 已导入，调用方随后 script_recompile。
        /// </summary>
        public static IReadOnlyList<string> GenerateBindings(string prefabPath)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var plans = PlanOrThrow(root, prefabPath);
                if (plans.Count == 0)
                {
                    throw new InvalidOperationException($"{prefabPath} 里没有属于本 Prefab 的 UIBindComponent，先调用 ConfigureBinding");
                }

                var written = ApplyPlans(plans, out bool listChanged);
                if (listChanged)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                    written.Insert(0, prefabPath);
                }
                return written;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>只读：返回 Prefab 的组件列表、_Gen.g.cs 与生成器当前输出的不一致描述，空表示一致。</summary>
        public static IReadOnlyList<string> CheckBindings(string prefabPath)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                return Check(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>只读：检查已加载的 Prefab 层级（如 LoadPrefabContents 的结果），不保存。</summary>
        public static IReadOnlyList<string> CheckBindings(GameObject prefabRoot) => Check(prefabRoot, prefabRoot.name);

        /// <summary>只读：检查 Assets/BundleAssets 下全部带 UIBindComponent 的 Prefab。</summary>
        public static IReadOnlyList<string> CheckAllBindings()
        {
            var result = new List<string>();
            var paths = AssetDatabase.FindAssets("t:Prefab", new[] { BUNDLE_ASSETS })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal);
            foreach (var path in paths)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset.GetComponentsInChildren<UIBindComponent>(true).Length > 0)
                {
                    result.AddRange(CheckBindings(path));
                }
            }
            return result;
        }

        /// <summary>
        /// Inspector 按钮用：在 Prefab Mode 里就地生成并标脏（由用户保存）；选中 Prefab 资源或其场景实例时按资源路径生成，
        /// 场景实例上的覆盖不参与（见 <see cref="BindingSource"/>）。
        /// </summary>
        public static IReadOnlyList<string> GenerateBindings(UIBindComponent bind)
        {
            var stage = PrefabStageUtility.GetPrefabStage(bind.gameObject);
            GameObject root;
            string label;
            if (stage != null)
            {
                root = stage.prefabContentsRoot;
                label = stage.assetPath;
            }
            else
            {
                var assetPath = SourceAssetPath(bind);
                if (!string.IsNullOrEmpty(assetPath))
                {
                    return GenerateBindings(assetPath);
                }
                root = bind.transform.root.gameObject;
                label = root.name;
            }

            var written = ApplyPlans(PlanOrThrow(root, label), out bool listChanged);
            if (listChanged)
            {
                EditorSceneManager.MarkSceneDirty(root.scene);
            }
            return written;
        }

        /// <summary>Prefab Mode 外，节点所在 Prefab 资源的路径（资源本身或场景实例的最近实例根）；不属于任何 Prefab 时为空。</summary>
        private static string SourceAssetPath(Component node)
        {
            if (PrefabStageUtility.GetPrefabStage(node.gameObject) != null)
            {
                return null;
            }
            var assetPath = AssetDatabase.GetAssetPath(node);
            return string.IsNullOrEmpty(assetPath) && PrefabUtility.IsPartOfPrefabInstance(node)
                ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(node)
                : assetPath;
        }

        /// <summary>
        /// 生成实际读取的节点：场景里的 Prefab 实例取源 Prefab 资源里的对应节点（实例上的覆盖不算），
        /// Prefab Mode、Prefab 资源和不属于 Prefab 的节点取自身。
        /// </summary>
        private static Transform BindingSource(Transform node)
        {
            var assetPath = SourceAssetPath(node);
            return string.IsNullOrEmpty(assetPath) || !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(node))
                ? node
                : PrefabUtility.GetCorrespondingObjectFromSourceAtPath(node, assetPath) ?? node;
        }

        private static List<BindingPlan> PlanOrThrow(GameObject root, string label)
        {
            var errors = new List<string>();
            var plans = PlanBindings(root, label, errors);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException($"生成绑定失败，未写任何文件：\n{string.Join("\n", errors)}");
            }
            return plans;
        }

        private static List<BindingPlan> PlanBindings(GameObject root, string label, List<string> errors)
        {
            var plans = new List<BindingPlan>();
            foreach (var bind in root.GetComponentsInChildren<UIBindComponent>(true))
            {
                // 嵌套 Prefab 实例上的绑定组件归源 Prefab 处理
                if (PrefabUtility.GetCorrespondingObjectFromSource(bind) != null)
                {
                    continue;
                }

                var plan = PlanBinding(bind, label, errors);
                if (plan != null)
                {
                    plans.Add(plan);
                }
            }

            foreach (var group in plans.GroupBy(plan => plan.ClassName))
            {
                if (group.Select(plan => plan.Code).Distinct().Count() > 1)
                {
                    errors.Add($"{label}：类名 {group.Key} 的 {group.Count()} 个绑定组件生成结果不同（" +
                        $"{string.Join("、", group.Select(plan => plan.Where))}），同一 Widget 类的模板结构须一致");
                }
            }
            return plans;
        }

        private static BindingPlan PlanBinding(UIBindComponent bind, string label, List<string> errors)
        {
            var so = new SerializedObject(bind);
            string className = so.FindProperty("className").stringValue;
            string uiType = so.FindProperty("uiType").stringValue;
            string genCodePath = so.FindProperty("genCodePath").stringValue;
            string widgetTypeName = so.FindProperty("widgetTypeName").stringValue;
            string dataTypeName = so.FindProperty("dataTypeName").stringValue;
            string where = $"{label} 节点 {GetNodePath(bind.transform)}";

            var uiGenType = UIScriptGeneratorSettings.GetUIGenType(uiType);
            if (string.IsNullOrWhiteSpace(className) || uiGenType == null || string.IsNullOrWhiteSpace(genCodePath))
            {
                errors.Add($"{where}：UIBindComponent 缺类名、生成路径或有效的 UI 类型（className={className}，uiType={uiType}，genCodePath={genCodePath}）");
                return null;
            }
            if (uiGenType.bothGeneric && (string.IsNullOrWhiteSpace(widgetTypeName) || string.IsNullOrWhiteSpace(dataTypeName)))
            {
                errors.Add($"{where}：UI 类型 {uiType} 需要 Widget 类型和数据类型");
                return null;
            }

            var components = new List<Component>();
            string code = BuildScript(bind.transform, label, true, false, className,
                GetUITypeName(uiType, className, widgetTypeName, dataTypeName), components, errors);
            return new BindingPlan
            {
                Bind = bind,
                Where = where,
                ClassName = className,
                FilePath = $"{genCodePath.Replace("\\", "/").TrimEnd('/')}/{className}_Gen.g.cs",
                Code = code,
                Components = components,
            };
        }

        private static List<string> ApplyPlans(List<BindingPlan> plans, out bool listChanged)
        {
            listChanged = false;
            foreach (var plan in plans)
            {
                var so = new SerializedObject(plan.Bind);
                var list = so.FindProperty("m_components");
                if (FirstListDifference(list, plan.Components) == null)
                {
                    continue;
                }

                list.arraySize = plan.Components.Count;
                for (int i = 0; i < plan.Components.Count; i++)
                {
                    list.GetArrayElementAtIndex(i).objectReferenceValue = plan.Components[i];
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                listChanged = true;
            }

            var written = new List<string>();
            foreach (var plan in plans.GroupBy(plan => plan.FilePath).Select(group => group.First()))
            {
                if (File.Exists(plan.FilePath) && SameCode(File.ReadAllText(plan.FilePath), plan.Code))
                {
                    continue;
                }

                WriteGenFile(plan.FilePath, plan.Code);
                written.Add(plan.FilePath);
            }
            return written;
        }

        private static IReadOnlyList<string> Check(GameObject root, string label)
        {
            var result = new List<string>();
            var plans = PlanBindings(root, label, result);
            foreach (var plan in plans)
            {
                var difference = FirstListDifference(new SerializedObject(plan.Bind).FindProperty("m_components"), plan.Components);
                if (difference != null)
                {
                    result.Add($"{plan.Where}：组件列表与按节点名重建的结果不一致，{difference}");
                }

                if (!File.Exists(plan.FilePath))
                {
                    result.Add($"{plan.Where}：缺生成文件 {plan.FilePath}");
                }
                else if (!SameCode(File.ReadAllText(plan.FilePath), plan.Code))
                {
                    result.Add($"{plan.Where}：{plan.FilePath} 与生成器当前输出不一致，{FirstLineDifference(File.ReadAllText(plan.FilePath), plan.Code)}");
                }
            }
            return result;
        }

        /// <summary>现有列表与期望列表的第一处差异，一致时为 null：先比长度（尾部空引用也算一项），等长再逐项比引用。</summary>
        private static string FirstListDifference(SerializedProperty list, List<Component> expected)
        {
            if (list.arraySize != expected.Count)
            {
                return $"长度不同：现 {list.arraySize} 项，应 {expected.Count} 项";
            }
            for (int i = 0; i < expected.Count; i++)
            {
                var actual = list.GetArrayElementAtIndex(i).objectReferenceValue as Component;
                if (actual != expected[i])
                {
                    return $"第 {i} 项现为 {Describe(actual)}，应为 {Describe(expected[i])}";
                }
            }
            return null;
        }

        private static string Describe(Component component) =>
            component == null ? "空" : $"{component.gameObject.name}({component.GetType().Name})";

        private static string NormalizeCode(string code) => code.TrimStart((char)0xFEFF).Replace("\r\n", "\n");

        /// <summary>忽略 BOM 与换行符差异比较生成代码。</summary>
        private static bool SameCode(string a, string b) => NormalizeCode(a) == NormalizeCode(b);

        private static string FirstLineDifference(string actual, string expected)
        {
            var actualLines = NormalizeCode(actual).Split('\n');
            var expectedLines = NormalizeCode(expected).Split('\n');
            for (int i = 0; i < Math.Max(actualLines.Length, expectedLines.Length); i++)
            {
                var a = i < actualLines.Length ? actualLines[i] : "(无)";
                var e = i < expectedLines.Length ? expectedLines[i] : "(无)";
                if (a != e)
                {
                    return $"第 {i + 1} 行现为「{a.Trim()}」，应为「{e.Trim()}」";
                }
            }
            return string.Empty;
        }

        /// <summary>写出生成文件（UTF-8 带 BOM、LF、只读）；Assets/ 下的立即导入，其余路径只写文件。</summary>
        private static void WriteGenFile(string filePath, string code)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath));
            if (File.Exists(filePath))
            {
                File.SetAttributes(filePath, File.GetAttributes(filePath) & ~FileAttributes.ReadOnly);
            }
            File.WriteAllText(filePath, code, new UTF8Encoding(true));
            File.SetAttributes(filePath, File.GetAttributes(filePath) | FileAttributes.ReadOnly);
            if (filePath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                AssetDatabase.ImportAsset(filePath);
            }
        }
    }
}
