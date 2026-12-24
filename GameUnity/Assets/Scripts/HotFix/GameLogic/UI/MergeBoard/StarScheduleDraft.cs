using Preferences = DGame.Utility.PlayerPrefsUtil;
using GameProto;
using DGame.SharedGameplay;
using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>仅保留拍照之前的选色和稳定节点。联机按区服与角色隔离，离线只随本次棋盘保留。</summary>
    internal sealed class StarScheduleDraft
    {
        /// <summary>用例运行时本机存储被隔离、写入丢弃；用例给一份字典代替它，重登后还能读到草稿。</summary>
        internal static Dictionary<string, object> StoreForTests;

        string m_key;
        int m_selection;
        internal ScheduleInk Ink { get; private set; }
        internal bool AtBottle { get; private set; }
        /// <summary>演唱会到过侧台：不用再训练，这时可能还没选颜色。</summary>
        internal bool AtWings { get; private set; }

        public void Bind(IMergeBoardSession session, MergeScheduleConfig row)
        {
            string role = session is OfflineMergeBoardSession ? "local" :
                $"{LoginDataMgr.Instance.CurServerInfo.ServerID}.{DataCenterSys.Instance.CurRoleID}";
            string key = $"StarDraft.{role}.{row.Day}.{row.Id}";
            if (m_key == key) return;
            m_key = key;
            Ink = null;
            AtBottle = !IsLocal && row.Template == MergeScheduleTemplate.Campaign && Has(key + ".bottle") && Number(key + ".bottle") == 1;
            AtWings = !IsLocal && row.Template == MergeScheduleTemplate.EncoreConcert && Has(key + ".wings") && Number(key + ".wings") == 1;
            if (row.RequiresInk && !IsLocal && Has(key + ".ink"))
            {
                string encoded = StoreForTests != null ? (string)StoreForTests[key + ".ink"] : Preferences.GetString(key + ".ink");
                var bytes = new byte[ScheduleInk.MaxBytes];
                if (encoded.Length <= (ScheduleInk.MaxBytes + 2) / 3 * 4 &&
                    Convert.TryFromBase64String(encoded, bytes, out int count))
                {
                    Array.Resize(ref bytes, count);
                    if (ScheduleInk.TryRead(bytes, out var ink)) Ink = ink;
                }
            }
            // 存储被隔离时 GetInt 返回 -1，正好也是第一色的取景草稿。仅在键存在时解释带符号色号。
            m_selection = !IsLocal && Has(key) ? Number(key) : 0;
        }

        bool IsLocal => m_key.StartsWith("StarDraft.local.", System.StringComparison.Ordinal);

        static bool Has(string key) => StoreForTests?.ContainsKey(key) ?? Preferences.HasKey(key);
        static int Number(string key) => StoreForTests != null ? (int)StoreForTests[key] : Preferences.GetInt(key);

        static void Save(string key, int value)
        {
            if (StoreForTests != null) StoreForTests[key] = value;
            else Preferences.SetInt(key, value);
        }

        static void Drop(string key)
        {
            if (StoreForTests != null) StoreForTests.Remove(key);
            else Preferences.DeleteKey(key);
        }

        public bool Resume(MergeScheduleConfig row, out int index, out bool camera)
        {
            camera = m_selection < 0;
            index = row.Choices.IndexOf(camera ? -m_selection : m_selection);
            if (index >= 0) return true;
            index = 0;
            return false;
        }

        // 有效选项为正。负号代表已经进入取景，0 表示没有草稿。
        public void Remember(int choice, bool camera)
        {
            m_selection = camera ? -choice : choice;
            if (!IsLocal) Save(m_key, m_selection);
        }

        internal void RememberInk(int choice, ScheduleInk ink, bool camera)
        {
            Ink = ink;
            if (!IsLocal)
            {
                string encoded = ink == null ? null : Convert.ToBase64String(ink.Copy());
                if (ink == null) Drop(m_key + ".ink");
                else if (StoreForTests != null) StoreForTests[m_key + ".ink"] = encoded;
                else Preferences.SetString(m_key + ".ink", encoded);
            }
            Remember(choice, camera);
        }

        internal void RememberShade(int choice, MergeShotStage stage)
        {
            AtBottle = stage == MergeShotStage.Bottle;
            if (!IsLocal)
            {
                if (AtBottle) Save(m_key + ".bottle", 1);
                else Drop(m_key + ".bottle");
            }
            Remember(choice, stage == MergeShotStage.Campaign);
        }

        /// <summary>到了侧台或取景；<paramref name="choice"/> 为 0 表示还没选颜色。</summary>
        internal void RememberWings(int choice, bool camera)
        {
            AtWings = true;
            if (!IsLocal) Save(m_key + ".wings", 1);
            Remember(choice, camera);
        }

        public void Clear()
        {
            if (m_key == null) return;
            m_selection = 0;
            AtBottle = AtWings = false;
            Ink = null;
            if (!IsLocal)
            {
                Drop(m_key);
                Drop(m_key + ".bottle");
                Drop(m_key + ".wings");
                Drop(m_key + ".ink");
            }
            m_key = null;
        }
    }
}
