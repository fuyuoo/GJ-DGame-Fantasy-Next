using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using GameLogic;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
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
            Node("m_textNested", nestedSource, typeof(Text));
            var nestedAsset = Save(nestedSource, "NestedSource");

            var root = Node("TestBindRoot");
            AddBind(root, "TestBindRoot", "UIWindow", m_genDir);
            Node("m_textTitle", root, typeof(Text));
            Node("m_btnOk", Node("Plain", root), typeof(Image), typeof(Button));
            var template = Node("m_itemCell", root);
            AddBind(template, "TestBindCell", "UIWidget", m_genDir);
            Node("m_textInside", template, typeof(Text));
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
                var rootBind = loaded.GetComponent<UIBindComponent>();
                Assert.That(BoundNames(rootBind), Is.EqualTo(new[] { "m_textTitle", "m_btnOk", "m_itemCell", "m_textNested", "m_goTail" }),
                    "按层级顺序只收带前缀的节点：无前缀的 Plain 不进列表，m_item 模板只收自身、不收其子树");
                AssertCodeMatchesList(rootFile, rootBind);

                var cellBind = Named(loaded, "m_itemCell").GetComponent<UIBindComponent>();
                Assert.That(BoundNames(cellBind), Is.EqualTo(new[] { "m_textInside" }));
                AssertCodeMatchesList(cellFile, cellBind);

                Assert.That(BoundNames(Named(loaded, "NestedPart").GetComponent<UIBindComponent>()), Is.Empty,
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
            Node("m_tmpPrice", root, typeof(TextMeshProUGUI));
            var template = Node("m_itemPlain", root);
            AddBind(template, "TestBindPlain", "UIWidget", m_genDir);
            Node("m_textPlain", template, typeof(Text));
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindTmp"));

            GenerateBindings(path);
            string rootFile = $"{m_genDir}/TestBindTmp_Gen.g.cs", plainFile = $"{m_genDir}/TestBindPlain_Gen.g.cs";
            var loaded = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var rootBind = loaded.GetComponent<UIBindComponent>();
                Assert.That(BoundNames(rootBind), Is.EqualTo(new[] { "m_tmpPrice", "m_itemPlain" }));
                Assert.That(BoundComponent(rootBind, 0), Is.InstanceOf(typeof(TextMeshProUGUI)), "m_tmp 前缀绑定 TextMeshProUGUI");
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
            Node("m_textGood", root, typeof(Text));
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
            Node("m_textLabel", first, typeof(Text));
            var second = Node("m_itemSecond", twins);
            AddBind(second, "TestBindTwinItem", "UIWidget", m_genDir);
            Node("m_imgLabel", second, typeof(Image));
            var twinsPath = AssetDatabase.GetAssetPath(Save(twins, "TestBindTwins"));

            error = Assert.Throws<InvalidOperationException>(() => GenerateBindings(twinsPath));
            Assert.That(error.Message, Does.Contain("TestBindTwinItem").And.Contain("m_itemFirst").And.Contain("m_itemSecond"),
                "同一类名两份模板结构不同");
            Assert.That(Directory.Exists(m_genDir), Is.False, "生成目录未被写");
        }

        /// <summary>
        /// 组件列表先比长度再逐项比引用：尾部空引用、缺项、空表、换序、等长空引用都由两种 CheckBindings 报出且检查不写盘，
        /// GenerateBindings 修正后重新加载列表正确，再生成零写入。
        /// </summary>
        [Test]
        public void ListDifferencesAreReportedThenRepaired()
        {
            var root = Node("TestBindList");
            AddBind(root, "TestBindList", "UIWindow", m_genDir);
            var row = Node("m_itemRow", root);
            AddBind(row, "TestBindRow", "UIWidget", m_genDir);
            Node("m_textFirst", row, typeof(Text));
            Node("m_imgSecond", row, typeof(Image));
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindList"));
            GenerateBindings(path);
            Assert.That(CheckBindings(path), Is.Empty, "生成后的正常列表通过");
            string[] genFiles = { $"{m_genDir}/TestBindList_Gen.g.cs", $"{m_genDir}/TestBindRow_Gen.g.cs" };

            // 列表按正确列表的序号重排，-1 为空引用；根绑定的正确列表只有 m_itemRow 一项
            var cases = new (string Name, string Node, int[] List, string Difference)[]
            {
                ("一项加尾部空引用", "TestBindList", new[] { 0, -1 }, "长度不同：现 2 项，应 1 项"),
                ("末端多个空引用", "TestBindList/m_itemRow", new[] { 0, 1, -1, -1 }, "长度不同：现 4 项，应 2 项"),
                ("缺项", "TestBindList/m_itemRow", new[] { 0 }, "长度不同：现 1 项，应 2 项"),
                ("整表为空", "TestBindList/m_itemRow", new int[0], "长度不同：现 0 项，应 2 项"),
                ("等长换序", "TestBindList/m_itemRow", new[] { 1, 0 }, "第 0 项现为 m_imgSecond(Image)，应为 m_textFirst(Text)"),
                ("等长空引用", "TestBindList/m_itemRow", new[] { 0, -1 }, "第 1 项现为 空，应为 m_imgSecond(Image)"),
            };
            foreach (var (name, node, list, difference) in cases)
            {
                var expected = SetList(path, node, list);
                var prefabBefore = File.ReadAllText(path);
                var genBefore = genFiles.Select(File.ReadAllText).ToArray();

                var issues = CheckBindings(path);
                Assert.That(issues, Has.Count.EqualTo(1), name);
                Assert.That(issues[0], Does.StartWith($"{path} 节点 {node}：").And.Contain(difference), name);

                var loaded = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var bind = Named(loaded, node.Split('/').Last()).GetComponent<UIBindComponent>();
                    var namesBefore = BoundNames(bind);
                    issues = CheckBindings(loaded);
                    Assert.That(issues, Has.Count.EqualTo(1), name);
                    Assert.That(issues[0], Does.StartWith($"TestBindList 节点 {node}：").And.Contain(difference), name);
                    Assert.That(BoundNames(bind), Is.EqualTo(namesBefore), $"{name}：检查不改已加载的列表");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(loaded);
                }
                Assert.That(File.ReadAllText(path), Is.EqualTo(prefabBefore), $"{name}：检查不写 Prefab");
                Assert.That(genFiles.Select(File.ReadAllText), Is.EqualTo(genBefore), $"{name}：检查不写生成文件");

                Assert.That(GenerateBindings(path), Is.EqualTo(new[] { path }), $"{name}：只重写 Prefab 列表，生成文件不变");
                loaded = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var bind = Named(loaded, node.Split('/').Last()).GetComponent<UIBindComponent>();
                    Assert.That(BoundNames(bind), Is.EqualTo(expected), $"{name}：重新加载后列表顺序正确且无空项");
                    Assert.That(Enumerable.Range(0, expected.Length).Select(i => BoundComponent(bind, i).GetType().Name),
                        Is.EqualTo(node == "TestBindList" ? new[] { "RectTransform" } : new[] { "Text", "Image" }), $"{name}：组件类型正确");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(loaded);
                }
                Assert.That(GenerateBindings(path), Is.Empty, $"{name}：修正后再生成零写入");
                Assert.That(CheckBindings(path), Is.Empty, $"{name}：修正后检查通过");
            }
        }

        /// <summary>
        /// 只读滑条（源 Prefab 序列化的 interactable 关闭）只生成字段、取值、列表项与序号，监听注册、回调声明、首次实现桩都省去；
        /// 切换为交互后三处恢复。按钮、开关与交互滑条的运行时禁用、父级 CanvasGroup 与节点激活不改变生成结果。
        /// </summary>
        [Test]
        public void ReadOnlySliderBindsOnlyTheField()
        {
            var root = Node("TestBindSlider");
            AddBind(root, "TestBindSlider", "UIWindow", m_genDir);
            SetInteractable(Node("m_sliderShow", root, typeof(Slider)), false);
            var hidden = Node("Hidden", root, typeof(CanvasGroup));
            hidden.GetComponent<CanvasGroup>().interactable = false;
            hidden.SetActive(false);
            Node("m_sliderDrag", hidden, typeof(Slider));
            SetInteractable(Node("m_btnGo", root, typeof(Image), typeof(Button)), false);
            SetInteractable(Node("m_toggleOn", root, typeof(Toggle)), false);
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindSlider"));
            string genFile = $"{m_genDir}/TestBindSlider_Gen.g.cs";

            Assert.That(GenerateBindings(path), Is.EquivalentTo(new[] { path, genFile }));
            var loaded = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var bind = loaded.GetComponent<UIBindComponent>();
                Assert.That(BoundNames(bind), Is.EqualTo(new[] { "m_sliderShow", "m_sliderDrag", "m_btnGo", "m_toggleOn" }),
                    "只读滑条照常进列表，序号不变");
                AssertCodeMatchesList(genFile, bind);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(loaded);
            }
            var code = File.ReadAllText(genFile);
            Assert.That(code, Does.Contain("private Slider m_sliderShow;"), "只读滑条保留字段");
            AssertCallbacks(code, "生成文件", Output.Declared, Sliders.Drag);

            PointImpPathToTemp(path);
            Assert.That(GenerateImpCSharpScript(RootBind(path)), Is.True, "首次写实现类");
            AssertCallbacks(File.ReadAllText(ImpFile()), "实现桩", Output.Stub, Sliders.Drag);
            File.WriteAllText(ImpFile(), "// 手写实现");
            Assert.That(GenerateImpCSharpScript(RootBind(path)), Is.False, "实现类已存在时不写");
            Assert.That(File.ReadAllText(ImpFile()), Is.EqualTo("// 手写实现"), "不覆盖已有实现");

            EditPrefab(path, prefab =>
            {
                SetInteractable(Named(prefab, "m_btnGo").gameObject, true);
                SetInteractable(Named(prefab, "m_toggleOn").gameObject, true);
                Named(prefab, "Hidden").GetComponent<CanvasGroup>().interactable = true;
                Named(prefab, "Hidden").gameObject.SetActive(true);
            });
            Assert.That(GenerateBindings(path), Is.Empty, "运行时禁用、父级 CanvasGroup 与节点激活不改变生成结果");

            EditPrefab(path, prefab => SetInteractable(Named(prefab, "m_sliderShow").gameObject, true));
            Assert.That(GenerateBindings(path), Is.EqualTo(new[] { genFile }), "切换为交互只改生成文件，列表不变");
            AssertCallbacks(File.ReadAllText(genFile), "切换后的生成文件", Output.Declared, Sliders.Both);
            File.Delete(ImpFile());
            Assert.That(GenerateImpCSharpScript(RootBind(path)), Is.True);
            AssertCallbacks(File.ReadAllText(ImpFile()), "切换后的实现桩", Output.Stub, Sliders.Both);
        }

        /// <summary>
        /// 带监听与不带监听、标准与 UniTask 四个剪贴板入口（取 ClipboardScript 内容）与写文件共用判定；场景实例相对源 Prefab 开启或关闭交互时，
        /// 剪贴板、Inspector 的生成与首次实现桩都按源 Prefab 判定。
        /// </summary>
        [Test]
        public void SceneInstanceOverridesDoNotChangeTheListenerRule()
        {
            var root = Node("TestBindOverride");
            AddBind(root, "TestBindOverride", "UIWindow", m_genDir);
            SetInteractable(Node("m_sliderShow", root, typeof(Slider)), false);
            Node("m_sliderDrag", root, typeof(Slider));
            Node("m_btnGo", root, typeof(Image), typeof(Button));
            Node("m_toggleOn", root, typeof(Toggle));
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindOverride"));
            string genFile = $"{m_genDir}/TestBindOverride_Gen.g.cs";
            PointImpPathToTemp(path);
            GenerateBindings(path);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            try
            {
                foreach (var show in new[] { false, true })
                {
                    if (show)
                    {
                        EditPrefab(path, prefab =>
                        {
                            SetInteractable(Named(prefab, "m_sliderShow").gameObject, true);
                            SetInteractable(Named(prefab, "m_sliderDrag").gameObject, false);
                        });
                        Assert.That(GenerateBindings(path), Is.EqualTo(new[] { genFile }), "源 Prefab 切换交互后重新生成");
                    }
                    // 实例上的覆盖与源相反
                    SetInteractable(Named(instance, "m_sliderShow").gameObject, !show);
                    SetInteractable(Named(instance, "m_sliderDrag").gameObject, show);
                    string label = show ? "源开启、实例关闭" : "源关闭、实例开启";
                    var sliders = show ? Sliders.Show : Sliders.Drag;

                    var instanceBind = instance.GetComponent<UIBindComponent>();
                    Assert.That(GenerateBindings(instanceBind), Is.Empty, $"{label}：Inspector 生成按源 Prefab，不改写");
                    AssertCallbacks(File.ReadAllText(genFile), $"{label}：生成文件", Output.Declared, sliders);
                    if (show)
                    {
                        File.Delete(ImpFile("TestBindOverride"));
                    }
                    Assert.That(GenerateImpCSharpScript(instanceBind), Is.True);
                    AssertCallbacks(File.ReadAllText(ImpFile("TestBindOverride")), $"{label}：实现桩", Output.Stub, sliders);

                    foreach (var variant in s_clipboardVariants)
                    {
                        var copied = ClipboardScript(instance.transform, variant.IncludeListener, variant.IsUniTask);
                        string entry = $"{label}：剪贴板（{variant.Name}）";
                        AssertCallbacks(copied, entry, variant.IncludeListener ? Output.Declared : Output.ListenerOnly, sliders);
                        Assert.That(copied, Does.Contain(variant.IsUniTask ? "AddListener(UniTask.UnityAction(OnClickGoBtn))" : "AddListener(OnClickGoBtn)"), entry);
                        if (variant.IncludeListener && !variant.IsUniTask)
                        {
                            Assert.That(copied, Is.EqualTo(File.ReadAllText(genFile)), $"{entry}与写出的生成文件相同");
                        }
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        /// 写实现桩的公开入口遇到缺组件、字段重名时抛出与生成绑定相同的错误，且不写文件。
        /// </summary>
        [Test]
        public void StubRejectsBrokenPlan()
        {
            var cases = new (string Name, Action<GameObject> Build, string Node)[]
            {
                ("缺组件", root => Node("m_textBad", Node("Plain", root)), "Plain/m_textBad"),
                ("字段重名", root =>
                {
                    Node("m_textSame", root, typeof(Text));
                    Node("m_textSame", Node("Plain", root), typeof(Text));
                }, "Plain/m_textSame"),
            };
            for (int i = 0; i < cases.Length; i++)
            {
                var (name, build, node) = cases[i];
                var className = $"TestBindStub{i}";
                var root = Node(className);
                AddBind(root, className, "UIWindow", m_genDir);
                Node("m_btnGo", root, typeof(Image), typeof(Button));
                build(root);
                var path = AssetDatabase.GetAssetPath(Save(root, className));
                PointImpPathToTemp(path);

                var generateError = Assert.Throws<InvalidOperationException>(() => GenerateBindings(path), name);
                var stubError = Assert.Throws<InvalidOperationException>(() => GenerateImpCSharpScript(RootBind(path)), name);
                Assert.That(stubError.Message, Does.StartWith("生成绑定失败，未写任何文件：").And.Contain($"{className}/{node}"), name);
                Assert.That(stubError.Message, Is.EqualTo(generateError.Message), $"{name}：与生成绑定的报错相同");
                Assert.That(File.Exists(ImpFile(className)), Is.False, $"{name}：不写实现桩");
                Assert.That(Directory.Exists(m_genDir), Is.False, $"{name}：生成目录未被写");
            }
        }

        /// <summary>
        /// GenerateFromInspector 只认源 Prefab 组件：场景实例上 isGenImpClass、类名、实现路径的覆盖都不参与。
        /// </summary>
        [Test]
        public void InspectorUsesSourceOnce()
        {
            var root = Node("TestBindInspector");
            AddBind(root, "TestBindInspector", "UIWindow", m_genDir);
            Node("m_btnGo", root, typeof(Image), typeof(Button));
            var path = AssetDatabase.GetAssetPath(Save(root, "TestBindInspector"));
            PointImpPathToTemp(path);
            SetSourceGenImpClass(path, true);
            string genFile = $"{m_genDir}/TestBindInspector_Gen.g.cs", stubFile = ImpFile("TestBindInspector");

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            try
            {
                var instanceBind = instance.GetComponent<UIBindComponent>();
                OverrideInstance(instanceBind, false);

                var written = GenerateFromInspector(instanceBind);
                Assert.That(written, Is.EquivalentTo(new[] { path, genFile, stubFile }), "源开启、实例关闭：按源写实现桩");
                Assert.That(File.ReadAllText(stubFile), Does.Contain("private partial void OnClickGoBtn()"), "实现桩按源 Prefab 的节点生成");
                Assert.That(File.Exists($"{m_genDir}/TestBindOverridden_Gen.g.cs"), Is.False, "生成文件的类名取自源");
                Assert.That(Directory.Exists($"{m_genDir}/other"), Is.False, "实现路径取自源");

                File.Delete(stubFile);
                SetSourceGenImpClass(path, false);
                OverrideInstance(instanceBind, true);
                Assert.That(GenerateFromInspector(instanceBind), Is.Empty, "源关闭、实例开启：不写实现桩，绑定已是最新");
                Assert.That(File.Exists(stubFile), Is.False, "源关闭时不写实现桩");
                Assert.That(Directory.Exists($"{m_genDir}/other"), Is.False, "实例的实现路径不参与");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        /// GameObject/ScriptGenerator 下的生成菜单只剩四个绑定组件剪贴板菜单，路径式菜单已删除；
        /// 另有一项 About（前缀规则表窗口，不生成代码）。
        /// </summary>
        [Test]
        public void NoPathMenus()
        {
            var menus = GeneratorAssembly.GetTypes()
                .SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .SelectMany(method => method.GetCustomAttributes<MenuItem>(false))
                .Select(menu => menu.menuItem)
                .Where(menu => menu.StartsWith("GameObject/ScriptGenerator/", StringComparison.Ordinal))
                .Distinct()
                .OrderBy(menu => menu, StringComparer.Ordinal);
            Assert.That(menus, Is.EqualTo(new[]
            {
                "GameObject/ScriptGenerator/About",
                "GameObject/ScriptGenerator/UIPropertyAndListenerBindComponent",
                "GameObject/ScriptGenerator/UIPropertyAndListenerBindComponentUniTask - UniTask",
                "GameObject/ScriptGenerator/UIPropertyBindComponent",
                "GameObject/ScriptGenerator/UIPropertyBindComponent - UniTask",
            }));
        }

        /// <summary>剪贴板四种变体：标准 / UniTask × 带监听 / 不带监听。</summary>
        private static readonly (string Name, bool IncludeListener, bool IsUniTask)[] s_clipboardVariants =
        {
            ("不带监听，标准", false, false),
            ("不带监听，UniTask", false, true),
            ("带监听，标准", true, false),
            ("带监听，UniTask", true, true),
        };

        /// <summary>检查的产物：带回调声明的代码（生成文件、带监听剪贴板）、只有监听注册的代码（不带监听剪贴板）、实现桩。</summary>
        private enum Output
        {
            Declared,
            ListenerOnly,
            Stub,
        }

        /// <summary>哪些滑条可交互（生成监听与回调）：m_sliderShow、m_sliderDrag。</summary>
        [Flags]
        private enum Sliders
        {
            Drag = 1,
            Show = 2,
            Both = Drag | Show,
        }

        /// <summary>
        /// 回调的三处（监听注册、回调声明、实现桩）：可交互的滑条出现，按钮与开关总在；
        /// 只有监听注册的代码不写回调声明，监听注册照旧；实现桩只看实现。
        /// </summary>
        private static void AssertCallbacks(string code, string label, Output output, Sliders interactive)
        {
            var expected = new (string Name, string Parameters, bool Present)[]
            {
                ("OnSliderShowChange", "float value", interactive.HasFlag(Sliders.Show)),
                ("OnSliderDragChange", "float value", interactive.HasFlag(Sliders.Drag)),
                ("OnClickGoBtn", "", true),
                ("OnToggleOnChange", "bool isOn", true),
            };
            foreach (var (name, parameters, present) in expected)
            {
                if (output != Output.Stub)
                {
                    Assert.That(code.Contains($"AddListener({name})") || code.Contains($"AddListener(UniTask.UnityAction({name}))"),
                        Is.EqualTo(present), $"{label}：{name} 的监听注册");
                }
                if (output == Output.ListenerOnly)
                {
                    Assert.That(code, Does.Not.Contain("private partial"), $"{label}：不带监听时不写回调声明");
                    continue;
                }
                var declaration = new Regex($@"private partial (?:void|UniTaskVoid) {name}\({parameters}\)");
                Assert.That(declaration.IsMatch(code), Is.EqualTo(present), $"{label}：{name} 的{(output == Output.Stub ? "实现桩" : "回调声明")}");
            }
            if (!interactive.HasFlag(Sliders.Show))
            {
                Assert.That(code, Does.Not.Contain("OnSliderShowChange"), $"{label}：只读滑条没有任何回调代码");
            }
        }

        /// <summary>改写并保存 Prefab 资源根绑定组件的 isGenImpClass。</summary>
        private static void SetSourceGenImpClass(string path, bool isGenImpClass)
        {
            EditPrefab(path, prefab =>
            {
                var so = new SerializedObject(prefab.GetComponent<UIBindComponent>());
                so.FindProperty("isGenImpClass").boolValue = isGenImpClass;
                so.ApplyModifiedPropertiesWithoutUndo();
            });
        }

        /// <summary>场景实例上覆盖 isGenImpClass，类名与实现路径改成与源不同的值。</summary>
        private void OverrideInstance(UIBindComponent instanceBind, bool isGenImpClass)
        {
            var so = new SerializedObject(instanceBind);
            so.FindProperty("isGenImpClass").boolValue = isGenImpClass;
            so.FindProperty("className").stringValue = "TestBindOverridden";
            so.FindProperty("impCodePath").stringValue = $"{m_genDir}/other";
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private string ImpFile(string className = "TestBindSlider") => $"{m_genDir}/imp/{className}.cs";

        /// <summary>改写并保存 Prefab 资源根绑定组件的实现类路径，指向临时目录。</summary>
        private void PointImpPathToTemp(string path)
        {
            EditPrefab(path, prefab =>
            {
                var so = new SerializedObject(prefab.GetComponent<UIBindComponent>());
                so.FindProperty("impCodePath").stringValue = $"{m_genDir}/imp";
                so.ApplyModifiedPropertiesWithoutUndo();
            });
        }

        /// <summary>Prefab 资源上的根绑定组件。</summary>
        private static UIBindComponent RootBind(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<UIBindComponent>();

        private static void SetInteractable(GameObject node, bool interactable)
        {
            var so = new SerializedObject(node.GetComponent<Selectable>());
            so.FindProperty("m_Interactable").boolValue = interactable;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void EditPrefab(string path, Action<GameObject> edit)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                edit(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>把 node 上绑定组件的列表改成正确列表按 order 重排（-1 为空引用）并保存，返回正确列表的节点名。</summary>
        private static string[] SetList(string path, string node, int[] order)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var bind = Named(root, node.Split('/').Last()).GetComponent<UIBindComponent>();
                var correct = Enumerable.Range(0, BoundNames(bind).Length).Select(i => BoundComponent(bind, i)).ToArray();
                var so = new SerializedObject(bind);
                var list = so.FindProperty("m_components");
                list.arraySize = order.Length;
                for (int i = 0; i < order.Length; i++)
                {
                    list.GetArrayElementAtIndex(i).objectReferenceValue = order[i] < 0 ? null : correct[order[i]];
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return correct.Select(component => component.gameObject.name).ToArray();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>生成文件里每个字段取的序号，正好指向列表里同名节点上的同类组件，且字段数等于列表长度。</summary>
        private static void AssertCodeMatchesList(string file, UIBindComponent bind)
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
