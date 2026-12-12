using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameProto;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    public class PlayerTextTests
    {
        private const string SOURCE_ROOT = "Assets/Scripts/HotFix/GameLogic/";
        private const string BASELINE_PATH = "Assets/Editor/Tests/PlayerTextBaseline.txt";

        // #234 A2 固定双语标题，既有详情文案只约束格式参数。
        [TestCase(LocalAreaType.CN, "棋子详情")]
        [TestCase(LocalAreaType.EN, "Piece Details")]
        public void PieceDetailTextsKeepTitleAndFormatArguments(LocalAreaType language, string expectedTitle)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/tbtextconfig.bytes"));
            var texts = new TbTextConfig(new Luban.ByteBuf(bytes));
            int index = (int)language;
            var level = texts.Get(51000100);
            Assert.That(level.ArgNum, Is.EqualTo(1));
            Assert.That(string.Format(level.Content[index], 15), Does.Contain("15"));

            foreach (int id in new[] { 51000101, 51000102, 51000103, 51000200 })
            {
                var label = texts.GetOrDefaultNoStatic(id);
                Assert.That(label, Is.Not.Null, $"缺少界面文本 {id}");
                Assert.That(label.ArgNum, Is.Zero, $"界面文本 {id}");
                Assert.That(string.Format(label.Content[index], System.Array.Empty<object>()), Is.Not.Empty, $"界面文本 {id}");
            }
            Assert.That(texts.Get(51000200).Content[index], Is.EqualTo(expectedTitle));
        }

        // #254 A1：确认文案区分棋子替换和收取入账，保留原戳破和钻石释放入口。
        [TestCase(51000240, "打破气泡", "Pop Bubble")]
        [TestCase(51000241, "原格的棋子会变成金币棋子，收取后金币才会到账。", "A coin piece will replace this one on the same tile. Collect it to add coins to your balance.")]
        [TestCase(51000242, "此操作无法撤销，确定要打破气泡吗？", "This can't be undone. Pop the bubble?")]
        [TestCase(51000243, "本次登录不再提醒", "Don't ask again this session")]
        [TestCase(51000244, "取消", "Cancel")]
        [TestCase(51000245, "打破", "Pop")]
        [TestCase(51000007, "戳破", "Pop")]
        [TestCase(51000016, "免费", "Free")]
        [TestCase(51000017, "获取", "Get")]
        public void BubbleTextsDescribeConfirmationAndKeepBoardActions(int id, string chinese, string english)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/tbtextconfig.bytes"));
            var label = new TbTextConfig(new Luban.ByteBuf(bytes)).GetOrDefaultNoStatic(id);
            Assert.That(label, Is.Not.Null, $"缺少界面文本 {id}");
            Assert.That(label.ArgNum, Is.Zero);
            Assert.That(label.Content[(int)LocalAreaType.CN], Is.EqualTo(chinese));
            Assert.That(label.Content[(int)LocalAreaType.EN], Is.EqualTo(english));
        }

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
