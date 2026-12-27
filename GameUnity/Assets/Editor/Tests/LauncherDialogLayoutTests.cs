using System.Linq;
using DGame.Patch;
using Launcher;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace DGame.Tests
{
    /// <summary>
    /// 启动层对话框与下载进度的排版（#299 M02、M09）：按 UIRoot 的参考分辨率 750×1334 排版，
    /// 长错误详情下最后一行操作提示仍在可见行里，下载进度一行放得下、不被“先进游戏”按钮压住，按钮是随包启动文本。
    /// </summary>
    public class LauncherDialogLayoutTests
    {
        // M09 设备日志里的原文：主地址断网、备地址解析失败。
        private const string M09_DETAIL =
            "defaultpackage_assets_bundleassets_fonts_79105cb4b0960400491ab57e37f79ad4.bundle 读取失败：Offline Failed to receive data；Offline Cannot resolve destination host";

        private GameObject m_root;

        [SetUp]
        public void SetUp()
        {
            m_root = new GameObject("UICanvas", typeof(RectTransform));
            ((RectTransform)m_root.transform).sizeDelta = new Vector2(750, 1334);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(m_root);

        [TestCase(PatchStage.Download, "Download_File_Error_Tips")]
        [TestCase(PatchStage.Entry, "Patch_Check_Failed_Tips")]
        [TestCase(PatchStage.Assembly, "Patch_Boot_Failed_Tips")]
        public void LongFailureDetailKeepsTheActionHintOnTheLastVisibleLine(PatchStage stage, string field)
        {
            string template = (string)typeof(TextDefine).GetField(field).GetValue(UpdateUIDefine.Instance);
            foreach (string detail in new[] { M09_DETAIL, M09_DETAIL + "；" + M09_DETAIL })
            {
                string tips = Procedure.ProcedureBase.FailureTips(template, stage, detail);
                var window = Open<LoadTipsUI>(tips);
                AssertLastLineVisible(TextNamed(window, "m_textDesc"), tips);
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void DialogButtonsUseTheBundledLaunchTexts()
        {
            var window = Open<LoadTipsUI>("正文");
            Assert.That(TextNamed(window, "m_textConfirm").text, Is.EqualTo("确定"));
            Assert.That(TextNamed(window, "m_textCancel").text, Is.EqualTo("取消"));
            var bundled = JsonUtility.FromJson<TextDefine>(Resources.Load<TextAsset>("Config/UpdateUIDefine").text);
            Assert.That(bundled.Dialog_Confirm_Text, Is.EqualTo("确定"), "随包启动文本已重新生成");
            Assert.That(bundled.Dialog_Cancel_Text, Is.EqualTo("取消"));
        }

        [Test]
        public void DownloadProgressFitsOnOneLineAndThePlayNowButtonDoesNotCoverIt()
        {
            string text = Procedure.DownloadFileProcedure.ProgressTips(new PatchProgress(75, 156, 100 * 1048576L, 125 * 1048576L), 492);
            Assert.That(text, Is.EqualTo("正在下载 100.0 / 125.0 MB，约剩 2:03"));
            var window = Open<LoadUpdateUI>(text);
            var desc = TextNamed(window, "m_textUpdateDesc");
            AssertLastLineVisible(desc, text);
            Assert.That(desc.cachedTextGeneratorForLayout.GetPreferredWidth(text, desc.GetGenerationSettings(Vector2.zero)), Is.LessThan(desc.rectTransform.rect.width));

            var button = window.GetComponentsInChildren<Button>(true).Single(b => b.name == "m_btnPlayNow");
            var bar = window.GetComponentInChildren<Scrollbar>(true);
            foreach (var other in new[] { desc.rectTransform, (RectTransform)bar.transform })
            {
                Assert.That(ScreenRect((RectTransform)button.transform).Overlaps(ScreenRect(other)), Is.False, $"按钮压住 {other.name}");
            }
        }

        [Test]
        public void RemainingTimeIsUnknownUntilTheFirstBytesArrive() =>
            Assert.That(Procedure.DownloadFileProcedure.ProgressTips(new PatchProgress(0, 3, 0, 1048576), 5), Is.EqualTo("正在下载 0.0 / 1.0 MB，约剩 --:--"));

        private static Rect ScreenRect(RectTransform transform)
        {
            var corners = new Vector3[4];
            transform.GetWorldCorners(corners);
            return new Rect(corners[0], corners[2] - corners[0]);
        }

        private GameObject Open<T>(string param) where T : UIBase, new()
        {
            var window = Object.Instantiate(Resources.Load<GameObject>($"UIWindow/{typeof(T).Name}"), m_root.transform, false);
            ((RectTransform)window.transform).sizeDelta = Vector2.zero;
            var ui = new T { gameObject = window };
            ui.CallScriptGenerator();
            ui.OnInit(param);
            return window;
        }

        private static Text TextNamed(GameObject window, string name) =>
            window.GetComponentsInChildren<Text>(true).Single(text => text.name == name);

        /// <summary>按控件自己的排版设置（含 bestFit、截断）生成文字，最后一个可见行要从正文最后一行之后开始。</summary>
        private static void AssertLastLineVisible(Text text, string expected)
        {
            Assert.That(text.text, Is.EqualTo(expected));
            var rect = text.rectTransform.rect;
            Assert.That(rect.height, Is.GreaterThan(0), $"{text.name} 有排版区域");
            var generator = new TextGenerator();
            generator.Populate(text.text, text.GetGenerationSettings(rect.size));
            int lastLineStart = expected.LastIndexOf('\n') + 1;
            Assert.That(generator.lineCount, Is.GreaterThan(0));
            Assert.That(generator.lines[generator.lineCount - 1].startCharIdx, Is.GreaterThanOrEqualTo(lastLineStart),
                $"{text.name} 最后一行被裁掉（{rect.size}，{generator.lineCount} 行）：{expected}");
        }
    }
}
