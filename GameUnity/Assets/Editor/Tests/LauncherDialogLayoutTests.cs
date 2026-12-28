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
    /// 中英文的对话框连同最后一行编号都看得全，按钮和进度文字一行放得下，进度文字不被“先进游戏”按钮压住。
    /// </summary>
    public class LauncherDialogLayoutTests
    {
        private GameObject m_root;
        private bool m_useChinese;

        [SetUp]
        public void SetUp()
        {
            m_root = new GameObject("UICanvas", typeof(RectTransform));
            ((RectTransform)m_root.transform).sizeDelta = new Vector2(750, 1334);
            m_useChinese = UpdateUIDefine.Instance.UseChinese;
            UpdateUIDefine.Instance.UseChinese = true;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_root);
            UpdateUIDefine.Instance.UseChinese = m_useChinese;
        }

        private static readonly string[] DIALOGS =
        {
            "Update_Available_Tips", "Update_Disconnected_Tips", "Update_Incomplete_Tips", "Update_No_Space_Tips", "Update_Not_Saved_Tips",
            "Patch_Host_Outdated_Tips", "Patch_Boot_Failed_Tips", "Builtin_Boot_Failed_Tips", "Boot_Low_Storage_Tips", "Load_Failed_Tips",
        };

        [Test]
        public void DialogTextsAndTheCodeOnTheLastLineAreFullyVisible([ValueSource(nameof(DIALOGS))] string field, [Values] bool chinese)
        {
            UpdateUIDefine.Instance.UseChinese = chinese;
            string text = string.Format(TextOf(field), 1024f);
            string tips = Procedure.ProcedureBase.FailureTips(text, PatchStage.Download, PatchReason.Network);
            var window = Open<LoadTipsUI>(tips);
            AssertLastLineVisible(TextNamed(window, "m_textDesc"), tips);
        }

        [Test]
        public void ButtonTextsFitOnOneLine([Values] bool chinese)
        {
            UpdateUIDefine.Instance.UseChinese = chinese;
            var window = Open<LoadTipsUI>("正文");
            var button = TextNamed(window, "m_textConfirm");
            foreach (var field in typeof(TextDefine).GetFields().Where(field => field.Name.StartsWith("Dialog_")))
            {
                AssertFitsOnOneLine(button, TextOf(field.Name), 200);
            }
        }

        [Test]
        public void ProgressTextsFitOnOneLineAndThePlayNowButtonDoesNotCoverThem([Values] bool chinese)
        {
            UpdateUIDefine.Instance.UseChinese = chinese;
            string progress = Procedure.DownloadFileProcedure.ProgressTips(new PatchProgress(100 * 1048576L, 125 * 1048576L), 492);
            Assert.That(progress, Is.EqualTo(chinese ? "正在下载 100.0 / 125.0 MB，约剩 2:03" : "Downloading 100.0 / 125.0 MB, about 2:03 left"));
            var window = Open<LoadUpdateUI>(progress);
            var desc = TextNamed(window, "m_textUpdateDesc");
            AssertLastLineVisible(desc, progress);
            foreach (string text in new[]
            {
                progress, TextOf("Create_Downloader_Begin_Tips"), TextOf("Patch_Entry_Unreachable_Tips"), TextOf("Download_Over_Tips"),
                TextOf("Patch_Trial_Recovered_Tips"), TextOf("Preparing_Tips"), TextOf("Preload_Loading_Tips"),
            })
            {
                AssertFitsOnOneLine(desc, text, desc.rectTransform.rect.width);
            }

            var button = window.GetComponentsInChildren<Button>(true).Single(b => b.name == "m_btnPlayNow");
            var bar = window.GetComponentInChildren<Scrollbar>(true);
            foreach (var other in new[] { desc.rectTransform, (RectTransform)bar.transform })
            {
                Assert.That(ScreenRect((RectTransform)button.transform).Overlaps(ScreenRect(other)), Is.False, $"按钮压住 {other.name}");
            }
        }

        [TestCase(750, 1000, TestName = "BackgroundCoversTheScreen(宽屏 3:4)")]
        [TestCase(750, 1334, TestName = "BackgroundCoversTheScreen(9:16)")]
        [TestCase(750, 1800, TestName = "BackgroundCoversTheScreen(长屏 9:21.6)")]
        public void BackgroundCoversTheScreen(float width, float height)
        {
            ((RectTransform)m_root.transform).sizeDelta = new Vector2(width, height);
            var window = Open<LoadUpdateUI>("正文");
            var background = window.GetComponentsInChildren<Image>(true).Single(image => image.name == "m_imgBg").rectTransform;
            Assert.That(background.rect.width, Is.GreaterThanOrEqualTo(width - 0.01f));
            Assert.That(background.rect.height, Is.GreaterThanOrEqualTo(height - 0.01f));
            Assert.That(background.rect.width / background.rect.height, Is.EqualTo(0.48f).Within(0.001f), "不拉伸");
        }

        private static string TextOf(string field) => ((LauncherText)typeof(TextDefine).GetField(field).GetValue(UpdateUIDefine.Instance)).Text;

        private static void AssertFitsOnOneLine(Text label, string text, float width) =>
            Assert.That(label.cachedTextGeneratorForLayout.GetPreferredWidth(text, label.GetGenerationSettings(Vector2.zero)), Is.LessThan(width), text);

        [Test]
        public void RemainingTimeIsUnknownUntilTheFirstBytesArrive() =>
            Assert.That(Procedure.DownloadFileProcedure.ProgressTips(new PatchProgress(0, 1048576), 5), Is.EqualTo("正在下载 0.0 / 1.0 MB，约剩 --:--"));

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
