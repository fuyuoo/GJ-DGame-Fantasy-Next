using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    public class PlayerTextTests
    {
        private const string SOURCE_ROOT = "Assets/Scripts/HotFix/GameLogic/";
        private const string BASELINE_PATH = "Assets/Editor/Tests/PlayerTextBaseline.txt";

        // 基线每行“相对路径:文案”，同一文案出现几次就写几行；只许减少，不许新增。
        [Test]
        public void GameLogicAddsNoHardCodedPlayerText()
        {
            string project = Path.GetDirectoryName(Application.dataPath) + "/";
            var baseline = File.ReadAllLines(project + BASELINE_PATH).Where(l => l.Length > 0 && l[0] != '#').ToList();
            var added = new List<string>();
            int scanned = 0;
            foreach (string path in Directory.GetFiles(project + SOURCE_ROOT, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, System.StringComparer.Ordinal))
            {
                string relative = path.Substring((project + SOURCE_ROOT).Length).Replace('\\', '/');
                if (relative.Split('/').Any(part => part == "Editor" || part == "Gen")) continue;
                scanned++;
                foreach (var (line, text) in PlayerTextScanner.Find(File.ReadAllText(path)))
                {
                    string entry = relative + ":" + text.Replace("\r", "").Replace("\n", "\\n");
                    if (!baseline.Remove(entry)) added.Add(SOURCE_ROOT + relative + ":" + line + ": " + text);
                }
            }
            Assert.That(scanned, Is.GreaterThan(0), "没有扫描到 GameLogic 源码");
            Assert.That(added, Is.Empty, "新增玩家文案请走多语言表（TextDefine / 文本配置 ID），不要写中文常量：\n" + string.Join("\n", added));
            Assert.That(baseline, Is.Empty, "这些文案已不在源码中，请从 " + BASELINE_PATH + " 删除对应行：\n" + string.Join("\n", baseline));
        }

        [TestCase("label.text = \"\\u5f00\";", "开")]
        [TestCase("label.text = on ? \"开\" : @\"关\";", "开|关")]
        [TestCase("label.text += \"级\";", "级")]
        [TestCase("label.SetText($\"第{wave}波\");", "第|波")]
        [TestCase("label.SetText($\"{(on ? \"开\" : \"off\")}局\");", "开|局")]
        [TestCase("ui.ShowTipsUI(G.R(\"注册成功\"));", "注册成功")]
        [TestCase("ui?.ShowErrorTipsUI(\"网络不可用\");", "网络不可用")]
        [TestCase("ShowWaitingUI(1, \"正在重连\");", "正在重连")]
        [TestCase("ui.ShowComTipsUI(\"公告\", body);", "公告")]
        [TestCase("var names = new[] { G.R(\"推荐服务器\"), G.R(\"所有服务器\") };", "推荐服务器|所有服务器")]
        [TestCase("label.text = \"开\";", "开")]
        [TestCase("string Status() => m_status switch { A => \"加载中\", B => $\"待同步 {count}\", _ => m_notice };", "加载中|待同步 ")]
        [TestCase("string Title => \"背包\";", "背包")]
        [TestCase("void Write(string success) { Notice = G.R(success); }", "G.R(success)")]
        [TestCase("string format = Pick(); label.text = G.R(format, count);", "G.R(format)")]
        public void PlayerTextEntryLiteralsAreFound(string source, string expected) =>
            Assert.That(PlayerTextScanner.Find(source).Select(f => f.text), Is.EqualTo(expected.Split('|')));

        [TestCase("// label.text = \"注释\";")]
        [TestCase("/* label.text = \"注释\"; */")]
        [TestCase("Log.Error(\"诊断日志\"); Assert.AreEqual(\"测试期望\", value);")]
        [TestCase("label.text = G.R(TextDefine.ID_LABEL_SETTINGS_ON); label.SetText(\"{0}/{1}\", current, max);")]
        [TestCase("label.text = value; label.text = \"<color=#ffffff>1/2</color>\";")]
        [TestCase("if (label.text == \"开\") return; var c = '开'; next.name = \"关\";")]
        [TestCase("Other.R(\"别的接口\"); label.text = a; Foo(\"下一句\");")]
        [TestCase("void Write(int success) { Notice = G.R(success); Notice = G.R(TEXT_SAVED, count); }")]
        [TestCase("button.onClick.AddListener(() => DLogger.Info(\"诊断日志\")); string Key => \"merge-board\";")]
        public void OtherChineseLiteralsAreIgnored(string source) =>
            Assert.That(PlayerTextScanner.Find(source), Is.Empty);

        [Test]
        public void FindingsCarryTheirSourceLine() =>
            Assert.That(PlayerTextScanner.Find("a();\n/* 多行\n注释 */\nlabel.text = @\"跨\n行\" + \"尾\";\nui.ShowTipsUI(\"提示\");")
                .Select(f => f.line), Is.EqualTo(new[] { 4, 5, 6 }));
    }
}
