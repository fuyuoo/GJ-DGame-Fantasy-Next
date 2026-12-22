"""pre-merge red lines: shared gameplay core and Unity test sources."""

import unittest

from workflow_testing import TempProjectTestCase
from workflow_lib.core import Context, WorkflowError
from workflow_lib import redlines


class RedlineTests(TempProjectTestCase):
    def redline_project(self, runtime_code="class Clean { }\n"):
        context = Context(self.project())
        runtime = context.project / "Packages/com.dgame.shared-gameplay/Runtime"
        runtime.mkdir(parents=True)
        (runtime / "Core.cs").write_text(runtime_code, encoding="utf-8")
        tests = context.project / "Assets/Tests/PlayMode"
        tests.mkdir(parents=True)
        (tests / "Board.PlayModeTests.asmdef").write_text(
            '{ "name": "Board.PlayModeTests", "optionalUnityReferences": ["TestAssemblies"] }', encoding="utf-8")
        return context, runtime, tests

    def redline_report(self, context):
        with self.assertRaises(WorkflowError) as raised:
            redlines.scan(context)
        return str(raised.exception)

    def test_shared_gameplay_redlines_report_code_lines_only(self):
        context = Context(self.project())
        runtime = context.project / "Packages/com.dgame.shared-gameplay/Runtime"
        runtime.mkdir(parents=True)
        (runtime / "Clean.cs").write_text(
            "// float 和 DateTime.Now 只在注释里\n"
            'class Clean { const string Note = "double UnityEngine 1.5"; char Quote = \'"\';\n'
            "    long Scale(long value) => value * 2500 / 10000; }\n", encoding="utf-8")
        self.assertEqual(redlines.scan(context),
                         {"sharedFiles": 1, "testFiles": 0, "uiFiles": 0, "productionFiles": 0})

        (runtime / "Dirty.cs").write_text(
            "using UnityEngine;\n"
            "class Dirty {\n"
            "    float ratio;\n"
            "    long Now() => System.DateTime.UtcNow.Ticks;\n"
            "    int Roll() => new System.Random().Next();\n"
            "    long Half(long value) => (long)(value * 0.5);\n"
            "}\n", encoding="utf-8")
        message = self.redline_report(context)
        for line in (1, 3, 4, 5, 6):
            self.assertIn(f"Dirty.cs:{line}:", message)
        self.assertNotIn("Clean.cs", message)
        self.assertNotIn("Dirty.cs:2:", message)

    def test_redline_test_reflection_flags_non_public_member_lookup_on_one_line(self):
        context, _, tests = self.redline_project()
        (tests / "BoardTests.cs").write_text(
            "class BoardTests {\n"
            '    static FieldInfo s = typeof(A).GetField("s_x", BindingFlags.Static | BindingFlags.NonPublic);\n'
            '    static PropertyInfo q = typeof(A).GetProperty("Board", BindingFlags.Static | BindingFlags.NonPublic);\n'
            '    static MethodInfo m = typeof(A).GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic);\n'
            '    static FieldInfo p = typeof(A).GetField("Value", BindingFlags.Public | BindingFlags.Instance);\n'
            '    static PropertyInfo r = typeof(A).GetProperty("Count", BindingFlags.Public | BindingFlags.Instance);\n'
            '    static PropertyInfo t = typeof(A).GetProperty("HasPending");\n'
            '    static MethodInfo u = typeof(A).GetMethod("Load");\n'
            "    // GetProperty(name, BindingFlags.NonPublic) 和 GetMethod(name, BindingFlags.NonPublic) 只在注释里\n"
            '    const string Note = "GetMethod GetProperty BindingFlags.NonPublic";\n'
            "}\n", encoding="utf-8")
        message = self.redline_report(context)
        for line in (2, 3, 4):
            self.assertIn(f"GameUnity/Assets/Tests/PlayMode/BoardTests.cs:{line}: test reflection reads non-public member",
                          message)
        for line in range(5, 11):
            self.assertNotIn(f"BoardTests.cs:{line}:", message)

    def test_redline_ui_node_lookup_flags_path_queries_in_ui_and_play_mode(self):
        context, _, tests = self.redline_project()
        ui = context.project / "Assets/Scripts/HotFix/GameLogic/UI/Board"
        ui.mkdir(parents=True)
        (ui / "BoardUI.cs").write_text(
            "partial class BoardUI {\n"
            '    void A() => FindChildComponent<Text>("Design/Title");\n'
            '    void B() => transform.Find("ItemRoot/Item");\n'
            '    void C() => GameObject.Find ("MergeCell0");\n'
            "    void D() => transform.GetChild(0);\n"
            '    void E() => CreateWidget<Cell>(m_tfRoot, "Cell");\n'
            "    void F() => UnityUtil.FindChildByName(window.transform, name); // redline-ok: 引导按配置名找节点\n"
            "    void G() => FindChild(path); // redline-ok:\n"
            "    void H() => items.Find(IsReady);\n"
            "    void I() => items.Find(x => x.Ready);\n"
            "    void J() => items.Find((a) => a.Ready);\n"
            "    void K() => CreateWidget<Cell>(m_itemCell);\n"
            "    void L() => m_goRoot.GetComponentsInChildren<Image>(true);\n"
            '    // transform.Find("x") 只在注释里\n'
            "}\n", encoding="utf-8")
        (tests / "BoardTests.cs").write_text(
            "class BoardTests {\n"
            '    void A() => Find("MergeCell0").transform.Find("ItemRoot");\n'
            '    void B() => Find(Find("MergeCell0"), "lizi");\n'
            "}\n", encoding="utf-8")
        other = context.project / "Assets/Scripts/HotFix/GameLogic/Module"
        other.mkdir(parents=True)
        (other / "UIBase.cs").write_text('class UIBase { void A() => transform.Find("x"); }\n', encoding="utf-8")
        message = self.redline_report(context)
        for line in (2, 3, 4, 5, 6, 8, 9):
            self.assertIn(f"GameUnity/Assets/Scripts/HotFix/GameLogic/UI/Board/BoardUI.cs:{line}: "
                          "ui node lookup by path", message)
        for line in (7, 10, 11, 12, 13, 14):
            self.assertNotIn(f"BoardUI.cs:{line}:", message)
        self.assertIn("GameUnity/Assets/Tests/PlayMode/BoardTests.cs:2: ui node lookup by path", message)
        self.assertNotIn("BoardTests.cs:3:", message)
        self.assertNotIn("UIBase.cs", message)

    def test_redline_ui_node_lookup_passes_static_array_find_but_not_node_lookups_beside_it(self):
        context, _, tests = self.redline_project()
        ui = context.project / "Assets/Scripts/HotFix/GameLogic/UI/Board"
        ui.mkdir(parents=True)
        lines = (
            "    void A() => Array.Find(labels, x => x.Ok);\n",
            "    void B() => System.Array.Find(labels, IsReady);\n",
            "    void C() => items.Find(x => x.Ready);\n",
            '    void D() { Array.Find(labels, x => x.Ok); transform.Find("Title"); }\n',
            '    void E() { transform.Find("Title"); System.Array.Find(labels, IsReady); }\n',
            '    void F() => Array.Find(cells, c => c.transform.Find("Icon"));\n',
            '    void G() => System.Array.Find(cells, c => GameObject.Find("Icon"));\n',
            "    void H() => Array.Find(cells, c => c.GetChild(0));\n",
            "    void I() => MyArray.Find(labels, x => x.Ok);\n",
            '    void J() => obj.Array.Find("child");\n',
            '    void K() => obj.System.Array.Find("child");\n',
            "    void L() => items.Find(IsReady);\n",
            '    void M() => CreateWidget<Cell>(m_tfRoot, "Cell");\n',
            "    void N() => transform.GetChild(0);\n",
            '    void O() => FindChildComponent<Text>("Design/Title");\n',
            '    void P() => obj.Array.Find("child"); // redline-ok: 按配置名找窗口节点\n',
            '    // obj.Array.Find("child") 只在注释里\n',
            '    const string Note = "transform.Find(\\"x\\") System.Array.Find";\n',
        )
        passed = (2, 3, 4, 17, 18, 19)
        reported = (5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16)
        for name, root in (("BoardUI.cs", ui), ("BoardTests.cs", tests)):
            (root / name).write_text("partial class Board {\n" + "".join(lines) + "}\n", encoding="utf-8")
        message = self.redline_report(context)
        for path in ("GameUnity/Assets/Scripts/HotFix/GameLogic/UI/Board/BoardUI.cs",
                     "GameUnity/Assets/Tests/PlayMode/BoardTests.cs"):
            for line in reported:
                self.assertIn(f"{path}:{line}: ui node lookup by path", message)
            for line in passed:
                self.assertNotIn(f"{path}:{line}:", message)
        self.assertIn("BoardUI.cs:5: ui node lookup by path: .Find(", message)
        self.assertIn("BoardUI.cs:6: ui node lookup by path: .Find(", message)

    def test_redline_config_test_override_is_called_only_from_test_assemblies(self):
        context, _, tests = self.redline_project()
        logic = context.project / "Assets/Scripts/HotFix/GameLogic"
        logic.mkdir(parents=True)
        (logic / "Mgr.cs").write_text(
            "class Mgr {\n"
            "    internal static IDisposable OverrideForTests(Config config) => s_override.Begin(config);\n"
            "    internal static Scope<Config> OverrideForTests(int id) { return null; }\n"
            "    // Mgr.OverrideForTests(a) 只在注释里，<see cref=\"OverrideForTests\"/> 也不算\n"
            '    const string Note = "Mgr.OverrideForTests(a)";\n'
            "    void OverrideForTestsLater() => ApplyOverrideForTests();\n"
            "}\n", encoding="utf-8")
        editor = context.project / "Assets/Editor"
        editor.mkdir(parents=True)
        calls = (
            "    void A() { using var a = Mgr.OverrideForTests(config); }\n",
            "    void B() { using (GameLogic.Mgr.OverrideForTests(config)) { } }\n",
            "    void C() => OverrideForTests(config);\n",
            "    void D() { using (OverrideForTests(config)) { } }\n",
            "    IDisposable E() { return OverrideForTests(config); }\n",
            "    IDisposable F() => scope ?? OverrideForTests(config);\n",
            "        OverrideForTests(config);\n",
            "        .OverrideForTests(config);\n",
            "    Func<Config, IDisposable> G = Mgr.OverrideForTests;\n",
            "    internal static IDisposable OverrideForTests(Config config) => Mgr.OverrideForTests(config);\n",
            "    void H() => Mgr.OverrideForTests(config); // redline-ok: 不接受豁免\n",
        )
        for root in (logic, editor, tests):
            (root / "Caller.cs").write_text("using static Mgr;\n" + "".join(calls), encoding="utf-8")
        message = self.redline_report(context)
        for path in ("Scripts/HotFix/GameLogic", "Editor"):
            for line in range(2, len(calls) + 2):
                self.assertIn(f"GameUnity/Assets/{path}/Caller.cs:{line}: config test override outside tests", message)
        self.assertNotIn("Mgr.cs:", message)
        self.assertNotIn("PlayMode/Caller.cs", message)

    def test_redline_rules_fallback_flags_literal_or_enum_constant(self):
        context, _, _ = self.redline_project(
            "class Core {\n"
            "    int A() => Rules.MaxEnergy ?? 100;\n"
            "    CellState B(int i) => Rules.CellStates[i].NextState ?? CellState.DayMask;\n"
            "    CellState C(CellState masked) => Rules.CellStates[masked].NextState ?? masked;\n"
            "    int D(int? cap) => cap ?? 100;\n"
            "    CellState E(Config c) => c.States[0].Next ?? CellState.Locked;\n"
            "    bool F() => Rules.Enabled?.Value ?? true;\n"
            '    string G() => Rules.Title ?? "无";\n'
            "    int H(int? cap) => Foo(Rules.Cap, cap ?? 0);\n"
            "    int I(Game state) => state.Rules.Cap ?? 3;\n"
            "    CellState J() => Rules.Next ?? DGame.CellState.DayMask;\n"
            "    int K() => Rules.Cap ?? Other.Limits.Get();\n"
            "}\n")
        message = self.redline_report(context)
        for line in (2, 3, 7, 8, 11):
            self.assertIn(f"GameUnity/Packages/com.dgame.shared-gameplay/Runtime/Core.cs:{line}: "
                          "rules hardcoded fallback", message)
        for line in (4, 5, 6, 9, 10, 12):
            self.assertNotIn(f"Core.cs:{line}:", message)

    def test_redline_waiver_needs_reason_and_covers_only_the_new_patterns(self):
        context, runtime, tests = self.redline_project(
            "class Core {\n"
            "    int A() => Rules.Cap ?? 100; // redline-ok: 空表示不限\n"
            "    int B() => Rules.Cap ?? 100; // redline-ok:\n"
            "    int C() => Rules.Cap ?? 100; // redline-ok:   \n"
            "    float D; // redline-ok: 只做显示\n"
            "    long E() => System.DateTime.UtcNow.Ticks; // redline-ok: 日志\n"
            "    int F() => new System.Random().Next(); // redline-ok: 测试\n"
            "    object G() => UnityEngine.Time.frameCount; // redline-ok: 调试\n"
            '    int H() => Rules.Cap ?? 100 + Len("// redline-ok: 在字符串里");\n'
            "    int I() => Rules.Cap ?? 100; /* // redline-ok: 在块注释里 */\n"
            "}\n")
        (tests / "BoardTests.cs").write_text(
            "class BoardTests {\n"
            '    static FieldInfo a = typeof(A).GetField("s_x", BindingFlags.Static | BindingFlags.NonPublic); '
            "// redline-ok: 注入替身\n"
            '    static FieldInfo b = typeof(A).GetField("s_x", BindingFlags.Static | BindingFlags.NonPublic); '
            "// redline-ok:\n"
            '    static PropertyInfo c = typeof(A).GetProperty("Board", BindingFlags.Static | BindingFlags.NonPublic); '
            "// redline-ok: 取得被测会话\n"
            '    static MethodInfo d = typeof(A).GetMethod("Reset", BindingFlags.Static | BindingFlags.NonPublic); '
            "// redline-ok: 重置夹具\n"
            "}\n", encoding="utf-8")
        message = self.redline_report(context)
        self.assertNotIn("Core.cs:2:", message)
        for line in (2, 4, 5):
            self.assertNotIn(f"BoardTests.cs:{line}:", message)
        for line in range(3, 11):
            self.assertIn(f"Core.cs:{line}:", message)
        self.assertIn("BoardTests.cs:3:", message)

    def test_redline_report_explains_each_violated_rule_once(self):
        context, _, _ = self.redline_project(
            "class Core {\n"
            "    float a;\n"
            "    double b;\n"
            "    int C() => Rules.Cap ?? 100;\n"
            "}\n")
        message = self.redline_report(context)
        hit = {rule.id: rule for rule in redlines.RULES}
        floating, fallback = hit["floating point or decimal"], hit["rules hardcoded fallback"]
        self.assertEqual(message.count(floating.description), 1)
        self.assertIn(f"- {floating.id}：{floating.description}不可豁免。", message)
        self.assertIn(f"- {fallback.id}：{fallback.description}可在行尾加 `// redline-ok: <原因>` 豁免。", message)
        self.assertNotIn(hit["system time"].description, message)


if __name__ == "__main__":
    unittest.main()
