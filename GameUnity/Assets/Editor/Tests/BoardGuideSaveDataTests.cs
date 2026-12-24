using System.Reflection;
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

        // PlayMode 夹具关掉的玩家存储到下次进 Play 或域重载才恢复；同一个 Editor 里先跑过 PlayMode 时，这里自己打开，结束后还原。
        private static readonly FieldInfo s_isolated =
            typeof(Utility.PlayerPrefsUtil).GetField("s_isolated", BindingFlags.NonPublic | BindingFlags.Static); // redline-ok: 测试夹具

        private bool m_wasIsolated;

        [SetUp]
        public void OpenStorage()
        {
            m_wasIsolated = (bool)s_isolated.GetValue(null);
            s_isolated.SetValue(null, false);
            PlayerPrefs.DeleteKey(KEY);
        }

        [TearDown]
        public void RestoreStorage()
        {
            PlayerPrefs.DeleteKey(KEY);
            s_isolated.SetValue(null, m_wasIsolated);
        }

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
            records.CountHand(2);
            MergeGuideRecords.Offline(first).Mark(MergeGuideFact.MadeFirstBag);
            first.GuideOn = false;
            first.Save();
            Assert.That(PlayerPrefs.HasKey(KEY), Is.True, "已落盘");

            var second = Load();
            Assert.That(second.GuideOn, Is.False, "开关");
            var again = MergeGuideRecords.Online(second, 1, 7);
            Assert.That(again.Has(MergeGuideFact.UsedBag) && !again.Has(MergeGuideFact.MadeFirstBag), Is.True, "账号的记录");
            Assert.That(again.HandCount(2), Is.EqualTo(1), "当天手指次数");
            Assert.That(MergeGuideRecords.Online(second, 1, 8).Has(MergeGuideFact.UsedBag), Is.False, "别的账号");

            var offline = MergeGuideRecords.Offline(second);
            Assert.That(offline.Has(MergeGuideFact.MadeFirstBag), Is.True, "离线棋盘的记录");
            offline.Clear();
            var third = Load();
            Assert.That(MergeGuideRecords.Offline(third).Has(MergeGuideFact.MadeFirstBag), Is.False, "清空后不再有");
            Assert.That(MergeGuideRecords.Online(third, 1, 7).Has(MergeGuideFact.UsedBag), Is.True, "清空离线记录不影响账号");
        }
    }
}
