using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static DGame.Tests.UIScriptGeneratorApi;
using Object = UnityEngine.Object;

namespace DGame.Tests
{
    /// <summary>
    /// 生成器入口 GenerateBindings：组件列表与 _Gen.g.cs 来自同一次遍历，出错时不写任何文件。
    /// 临时 Prefab 放在 Assets 下的临时目录，生成目录放工程 Temp/ 下（不触发编译），用后都删除。
    /// </summary>
    public class UIScriptGeneratorTests
    {
        private const string ASSET_FOLDER = "Assets/__UIScriptGeneratorTests";
        private static readonly Regex s_bindLine =
            new Regex(@"(\w+) = (?:CreateWidget<\w+>\()?m_bindComponent\.GetComponent<(\w+)>\((\d+)\)");

        private string m_genDir;

        [SetUp]
        public void SetUp()
        {
            // 上次中断留下的目录先删掉，否则 CreateFolder 会另建“… 1”，TearDown 删不到它。
            if (AssetDatabase.IsValidFolder(ASSET_FOLDER))
            {
                AssetDatabase.DeleteAsset(ASSET_FOLDER);
            }
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(ASSET_FOLDER));
            m_genDir = $"Temp/UIScriptGeneratorTests_{Guid.NewGuid():N}";
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(ASSET_FOLDER);
            if (!Directory.Exists(m_genDir))
            {
                return;
            }
            foreach (var file in Directory.GetFiles(m_genDir))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(m_genDir, true);
        }

        [Test]
        public void GenerateBindingsWritesListAndCodeTogether()
        {
            var nestedSource = Node("NestedSource");
            AddBind(nestedSource, "TestBindNested", "UIWidget", m_genDir);
            Node("m_textNested", nestedSource, TextType);
            var nestedAsset = Save(nestedSource, "NestedSource");

            var root = Node("TestBindRoot");
            AddBind(root, "TestBindRoot", "UIWindow", m_genDir);
            Node("m_textTitle", root, TextType);
            Node("m_btnOk", Node("Plain", root), ImageType, ButtonType);
            var template = Node("m_itemCell", root);
            AddBind(template, "TestBindCell", "UIWidget", m_genDir);
            Node("m_textInside", template, TextType);
            var nested = (GameObject)PrefabUtility.InstantiatePrefab(nestedAsset);
            nested.name = "NestedPart";
            nested.transform.SetParent(root.transform, false);
            Node("m_goTail", root);
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindRoot"));

            var written = GenerateBindings(path);
            string rootFile = $"{m_genDir}/TestBindRoot_Gen.g.cs", cellFile = $"{m_genDir}/TestBindCell_Gen.g.cs";
            Assert.That(written, Is.EquivalentTo(new[] { path, rootFile, cellFile }), "写出 Prefab 和两个绑定组件的生成文件");
            Assert.That(File.Exists($"{m_genDir}/TestBindNested_Gen.g.cs"), Is.False, "嵌套实例上的绑定组件不生成");

            var loaded = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var rootBind = loaded.GetComponent(BindType);
                Assert.That(BoundNames(rootBind), Is.EqualTo(new[] { "m_textTitle", "m_btnOk", "m_itemCell", "m_textNested", "m_goTail" }),
                    "按层级顺序只收带前缀的节点：无前缀的 Plain 不进列表，m_item 模板只收自身、不收其子树");
                AssertCodeMatchesList(rootFile, rootBind);

                var cellBind = Named(loaded, "m_itemCell").GetComponent(BindType);
                Assert.That(BoundNames(cellBind), Is.EqualTo(new[] { "m_textInside" }));
                AssertCodeMatchesList(cellFile, cellBind);

                Assert.That(BoundNames(Named(loaded, "NestedPart").GetComponent(BindType)), Is.Empty,
                    "嵌套实例上的绑定组件未被处理");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(loaded);
            }

            Assert.That(GenerateBindings(path), Is.Empty, "列表与代码都没变时不写盘");
        }

        [Test]
        public void TmpPrefixBindsTextMeshProAndWritesUsingOnlyWhenNeeded()
        {
            var root = Node("TestBindTmp");
            AddBind(root, "TestBindTmp", "UIWindow", m_genDir);
            Node("m_tmpPrice", root, TmpType);
            var template = Node("m_itemPlain", root);
            AddBind(template, "TestBindPlain", "UIWidget", m_genDir);
            Node("m_textPlain", template, TextType);
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindTmp"));

            GenerateBindings(path);
            string rootFile = $"{m_genDir}/TestBindTmp_Gen.g.cs", plainFile = $"{m_genDir}/TestBindPlain_Gen.g.cs";
            var loaded = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var rootBind = loaded.GetComponent(BindType);
                Assert.That(BoundNames(rootBind), Is.EqualTo(new[] { "m_tmpPrice", "m_itemPlain" }));
                Assert.That(BoundComponent(rootBind, 0), Is.InstanceOf(TmpType), "m_tmp 前缀绑定 TextMeshProUGUI");
                AssertCodeMatchesList(rootFile, rootBind);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(loaded);
            }

            Assert.That(File.ReadAllText(rootFile), Does.Contain("using TMPro;"), "有 TMP 字段的生成文件写 using TMPro");
            Assert.That(File.ReadAllText(plainFile), Does.Not.Contain("using TMPro;"), "没有 TMP 字段的生成文件不写");
        }

        [Test]
        public void GenerateBindingsRejectsMismatch()
        {
            var root = Node("TestBindBad");
            AddBind(root, "TestBindBad", "UIWindow", m_genDir);
            Node("m_textGood", root, TextType);
            Node("m_textBad", Node("Plain", root));
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindBad"));
            var before = File.ReadAllText(path);

            var error = Assert.Throws<InvalidOperationException>(() => GenerateBindings(path));
            Assert.That(error.Message, Does.Contain(path).And.Contain("TestBindBad/Plain/m_textBad"), "报错信息含 Prefab 与节点路径");
            Assert.That(File.ReadAllText(path), Is.EqualTo(before), "Prefab 未被写");
            Assert.That(Directory.Exists(m_genDir), Is.False, "生成目录未被写");

            var twins = Node("TestBindTwins");
            AddBind(twins, "TestBindTwins", "UIWindow", m_genDir);
            var first = Node("m_itemFirst", twins);
            AddBind(first, "TestBindTwinItem", "UIWidget", m_genDir);
            Node("m_textLabel", first, TextType);
            var second = Node("m_itemSecond", twins);
            AddBind(second, "TestBindTwinItem", "UIWidget", m_genDir);
            Node("m_imgLabel", second, ImageType);
            var twinsPath = AssetDatabase.GetAssetPath(Save(twins, "TestBindTwins"));

            error = Assert.Throws<InvalidOperationException>(() => GenerateBindings(twinsPath));
            Assert.That(error.Message, Does.Contain("TestBindTwinItem").And.Contain("m_itemFirst").And.Contain("m_itemSecond"),
                "同一类名两份模板结构不同");
            Assert.That(Directory.Exists(m_genDir), Is.False, "生成目录未被写");
        }

        /// <summary>生成文件里每个字段取的序号，正好指向列表里同名节点上的同类组件，且字段数等于列表长度。</summary>
        private static void AssertCodeMatchesList(string file, Component bind)
        {
            var bindings = s_bindLine.Matches(File.ReadAllText(file)).Cast<Match>().ToArray();
            var names = BoundNames(bind);
            Assert.That(bindings.Select(m => int.Parse(m.Groups[3].Value)), Is.EqualTo(Enumerable.Range(0, names.Length)), file);
            foreach (var binding in bindings)
            {
                var component = BoundComponent(bind, int.Parse(binding.Groups[3].Value));
                Assert.That(component.gameObject.name, Is.EqualTo(binding.Groups[1].Value), file);
                Assert.That(component.GetType().Name, Is.EqualTo(binding.Groups[2].Value), file);
            }
        }

        private static GameObject Node(string name, GameObject parent = null, params Type[] components)
        {
            var node = new GameObject(name, typeof(RectTransform));
            if (parent != null)
            {
                node.transform.SetParent(parent.transform, false);
            }
            foreach (var type in components)
            {
                node.AddComponent(type);
            }
            return node;
        }

        private static Transform Named(GameObject root, string name) =>
            root.GetComponentsInChildren<Transform>(true).Single(node => node.name == name);

        private static GameObject Save(GameObject root, string name)
        {
            var asset = PrefabUtility.SaveAsPrefabAsset(root, $"{ASSET_FOLDER}/{name}.prefab");
            Object.DestroyImmediate(root);
            return asset;
        }
    }
}
