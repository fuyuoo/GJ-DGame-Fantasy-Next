using System.IO;
using System.Linq;
using GameLogic;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>#589 应援配置里只导客户端的字段，和本功能的界面文本；参与规则的字段由 Headless 的 config-assist-* 检查。</summary>
    public class MergeAssistConfigTests
    {
        private const int FirstText = 51000820;
        private const int LastText = 51000845;

        private static ByteBuf Binary(string table) =>
            new ByteBuf(File.ReadAllBytes(Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/" + table + ".bytes")));

        // 发奖按开盒 → 归位 → 起飞的先后播放，每件间隔起飞。
        [Test]
        public void GiftTimelineRunsInOrder()
        {
            var config = new TbMergeAssistConfig(Binary("tbmergeassistconfig")).Data;

            Assert.That(config.OpenSeconds, Is.GreaterThan(0f), "OpenSeconds");
            Assert.That(config.DockSeconds, Is.GreaterThanOrEqualTo(config.OpenSeconds), "DockSeconds");
            Assert.That(config.LaunchSeconds, Is.GreaterThanOrEqualTo(config.DockSeconds), "LaunchSeconds");
            Assert.That(config.LaunchIntervalSeconds, Is.GreaterThan(0f), "LaunchIntervalSeconds");
            Assert.That(config.NoticeSeconds, Is.GreaterThan(0f), "NoticeSeconds");
            Assert.That(config.ShakeCycleSeconds, Is.GreaterThan(0f), "ShakeCycleSeconds");
        }

        // 落地按起飞的次序处理：间隔不小于两件飞行时长最多能差的量，后起飞的才不会先到、停在目标上等前一件。
        [Test]
        public void GiftsLandInLaunchOrder()
        {
            var config = new TbMergeAssistConfig(Binary("tbmergeassistconfig")).Data;
            var settings = AssetDatabase.LoadAssetAtPath<MergeAssistTweenSettings>("Assets/BundleAssets/UI/MergeAssistTweenSettings.asset");

            Assert.That(config.LaunchIntervalSeconds, Is.GreaterThanOrEqualTo(settings.FlightFarSeconds));
        }

        [Test]
        public void PreviewPiecesAreProducts()
        {
            var config = new TbMergeAssistConfig(Binary("tbmergeassistconfig")).Data;
            var pieces = new TbMergePieceConfig(Binary("tbmergepiececonfig"));

            Assert.That(config.PreviewPieceIds, Is.Not.Empty);
            foreach (int id in config.PreviewPieceIds)
                Assert.That(pieces.GetOrDefaultNoStatic(id)?.Kind, Is.EqualTo(MergePieceKind.Product), $"PreviewPieceIds {id}");
        }

        // 中英文都要用到声明的每个参数，漏写会让界面少显示数字。
        [Test]
        public void AssistTextsUseEveryArgumentInBothLanguages()
        {
            var texts = new TbTextConfig(Binary("tbtextconfig"));
            for (int id = FirstText; id <= LastText; id++)
            {
                var row = texts.GetOrDefaultNoStatic(id);
                Assert.That(row, Is.Not.Null, $"缺少界面文本 {id}");
                foreach (var language in new[] { LocalAreaType.CN, LocalAreaType.EN })
                {
                    string content = row.Content[(int)language];
                    Assert.That(content, Is.Not.Empty, $"界面文本 {id} {language}");
                    var arguments = Enumerable.Range(0, row.ArgNum).Select(index => (object)$"<{index}>").ToArray();
                    string shown = string.Format(content, arguments);
                    foreach (string argument in arguments)
                        Assert.That(shown, Does.Contain(argument), $"界面文本 {id} {language}");
                }
            }
        }
    }
}
