using Preferences = DGame.Utility.PlayerPrefsUtil;
using GameProto;
using DGame.SharedGameplay;
using System;

namespace GameLogic
{
    /// <summary>仅保留拍照之前的选色和稳定节点。联机按区服与角色隔离，离线只随本次棋盘保留。</summary>
    internal sealed class StarScheduleDraft
    {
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
            AtBottle = !IsLocal && row.Template == MergeScheduleTemplate.Campaign && Preferences.HasKey(key + ".bottle") &&
                Preferences.GetInt(key + ".bottle") == 1;
            AtWings = !IsLocal && row.Template == MergeScheduleTemplate.EncoreConcert && Preferences.HasKey(key + ".wings") &&
                Preferences.GetInt(key + ".wings") == 1;
            if (row.RequiresInk && !IsLocal && Preferences.HasKey(key + ".ink"))
            {
                string encoded = Preferences.GetString(key + ".ink");
                var bytes = new byte[ScheduleInk.MaxBytes];
                if (encoded.Length <= (ScheduleInk.MaxBytes + 2) / 3 * 4 &&
                    Convert.TryFromBase64String(encoded, bytes, out int count))
                {
                    Array.Resize(ref bytes, count);
                    if (ScheduleInk.TryRead(bytes, out var ink)) Ink = ink;
                }
            }
            // 存储被隔离时 GetInt 返回 -1，正好也是第一色的取景草稿。仅在键存在时解释带符号色号。
            m_selection = !IsLocal && Preferences.HasKey(key) ? Preferences.GetInt(key) : 0;
        }

        bool IsLocal => m_key.StartsWith("StarDraft.local.", System.StringComparison.Ordinal);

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
            if (!IsLocal) Preferences.SetInt(m_key, m_selection);
        }

        internal void RememberInk(int choice, ScheduleInk ink, bool camera)
        {
            Ink = ink;
            if (!IsLocal)
            {
                if (ink == null) Preferences.DeleteKey(m_key + ".ink");
                else Preferences.SetString(m_key + ".ink", Convert.ToBase64String(ink.Copy()));
            }
            Remember(choice, camera);
        }

        internal void RememberShade(int choice, MergeShotStage stage)
        {
            AtBottle = stage == MergeShotStage.Bottle;
            if (!IsLocal)
            {
                if (AtBottle) Preferences.SetInt(m_key + ".bottle", 1);
                else Preferences.DeleteKey(m_key + ".bottle");
            }
            Remember(choice, stage == MergeShotStage.Campaign);
        }

        /// <summary>到了侧台或取景；<paramref name="choice"/> 为 0 表示还没选颜色。</summary>
        internal void RememberWings(int choice, bool camera)
        {
            AtWings = true;
            if (!IsLocal) Preferences.SetInt(m_key + ".wings", 1);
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
                Preferences.DeleteKey(m_key);
                Preferences.DeleteKey(m_key + ".bottle");
                Preferences.DeleteKey(m_key + ".wings");
                Preferences.DeleteKey(m_key + ".ink");
            }
            m_key = null;
        }
    }
}
