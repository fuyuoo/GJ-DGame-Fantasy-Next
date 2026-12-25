using GameLogic;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// #573 棋盘引导的本机存档真的写进 PlayerPrefs 再读回。PlayMode 用例隔离了玩家存储，只走内存里的同一份对象，这里补上落盘这一段。
    /// 用单独的键，不碰玩家的存档，用完删掉。
    /// </summary>
    public class BoardGuideSaveDataTests
    {
        private const string KEY = "BoardGuideSaveDataTests";

        [SetUp]
        [TearDown]
        public void ClearKey() => PlayerPrefs.DeleteKey(KEY);

        private static BoardGuideSaveData Load()
        {
            var save = new BoardGuideSaveData();
            save.Init(KEY, ClientSaveDataStorageMode.PlayerPrefs);
            return save;
        }

        [Test]
        public void SwitchAndRecordsSurviveAReload()
        {
            var first = Load();
            Assert.That(first.GuideOn, Is.True, "默认开");
            Assert.That(((IMergeGuideStorage)first).Load("没有存过"), Is.Zero, "没有存过返回 0");

            var records = MergeGuideRecords.Online(first, 1, 7);
            records.Mark(MergeGuideFact.UsedBag);
            records.Mark(MergeGuideFact.TaughtAssist);
            records.Mark(MergeGuideFact.IntroducedStyler);
            records.CountHand(2);
            MergeGuideRecords.Offline(first).Mark(MergeGuideFact.MadeFirstBag);
            MergeGuideRecords.Offline(first).Mark(MergeGuideFact.TaughtMagnet);
            first.GuideOn = false;
            first.Save();
            Assert.That(PlayerPrefs.HasKey(KEY), Is.True, "已落盘");

            var second = Load();
            Assert.That(second.GuideOn, Is.False, "开关");
            var again = MergeGuideRecords.Online(second, 1, 7);
            Assert.That(again.Has(MergeGuideFact.UsedBag) && !again.Has(MergeGuideFact.MadeFirstBag), Is.True, "账号的记录");
            Assert.That(again.Has(MergeGuideFact.TaughtAssist) && again.Has(MergeGuideFact.IntroducedStyler), Is.True, "应援教过、造型机说明过");
            Assert.That(again.Has(MergeGuideFact.TaughtStyler), Is.False, "造型机还没教完");
            Assert.That(again.HandCount(2), Is.EqualTo(1), "当天手指次数");
            Assert.That(MergeGuideRecords.Online(second, 1, 8).Has(MergeGuideFact.UsedBag), Is.False, "别的账号");

            var offline = MergeGuideRecords.Offline(second);
            Assert.That(offline.Has(MergeGuideFact.MadeFirstBag) && offline.Has(MergeGuideFact.TaughtMagnet), Is.True, "离线棋盘的记录");
            offline.Clear();
            var third = Load();
            Assert.That(MergeGuideRecords.Offline(third).Has(MergeGuideFact.MadeFirstBag | MergeGuideFact.TaughtMagnet), Is.False, "清空后不再有");
            Assert.That(MergeGuideRecords.Online(third, 1, 7).Has(MergeGuideFact.UsedBag), Is.True, "清空离线记录不影响账号");
        }
    }
}
