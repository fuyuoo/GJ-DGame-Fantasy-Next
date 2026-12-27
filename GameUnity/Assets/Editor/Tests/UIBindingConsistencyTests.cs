using System.Linq;
using GameLogic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static DGame.Tests.UIScriptGeneratorApi;

namespace DGame.Tests
{
    /// <summary>界面 Prefab 的 UIBindComponent 组件列表与 _Gen.g.cs 必须是生成器同一次生成的结果。</summary>
    public class UIBindingConsistencyTests
    {
        [Test]
        public void BundlePrefabBindingsMatchTheGenerator()
        {
            var issues = CheckAllBindings();
            Assert.That(issues, Is.Empty, "改 Prefab 后用 DGame.UIScriptGenerator.GenerateBindings(<Prefab 路径>) 重新生成再编译：\n" +
                string.Join("\n", issues));
        }

        [Test]
        public void ReorderedComponentListIsReported()
        {
            var path = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/BundleAssets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .First(prefab => AssetDatabase.LoadAssetAtPath<GameObject>(prefab).TryGetComponent<UIBindComponent>(out var bind) &&
                    BoundNames(bind).Length >= 2);
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Assert.That(CheckBindings(root), Is.Empty, $"{path} 调换前一致");
                var so = new SerializedObject(root.GetComponent<UIBindComponent>());
                so.FindProperty("m_components").MoveArrayElement(0, 1);
                so.ApplyModifiedPropertiesWithoutUndo();

                Assert.That(CheckBindings(root), Has.Some.Contains(root.name).And.Some.Contains("组件列表"),
                    $"{path} 调换组件列表前两项后报出该 Prefab");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
