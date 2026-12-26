using Preferences = DGame.Utility.PlayerPrefsUtil;
using GameProto;
using DGame.SharedGameplay;
using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>选色、签名和稳定节点，保留到领取成功：照片被服务器纠正后还能接着拍。联机按区服与角色隔离，离线只随本次棋盘保留。</summary>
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
            AtBottle = !IsLocal && row.Template == MergeScheduleTemplate.Campaign && Store.Has(key + ".bottle") && Store.Number(key + ".bottle") == 1;
            AtWings = !IsLocal && row.Template == MergeScheduleTemplate.EncoreConcert && Store.Has(key + ".wings") && Store.Number(key + ".wings") == 1;
            if (row.RequiresInk && !IsLocal && Store.Has(key + ".ink"))
            {
                string encoded = Store.Text(key + ".ink");
                var bytes = new byte[ScheduleInk.MaxBytes];
                if (encoded.Length <= (ScheduleInk.MaxBytes + 2) / 3 * 4 &&
                    Convert.TryFromBase64String(encoded, bytes, out int count))
                {
                    Array.Resize(ref bytes, count);
                    if (ScheduleInk.TryRead(bytes, out var ink)) Ink = ink;
                }
            }
            // 存储被隔离时 GetInt 返回 -1，正好也是第一色的取景草稿。仅在键存在时解释带符号色号。
            m_selection = !IsLocal && Store.Has(key) ? Store.Number(key) : 0;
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
            if (!IsLocal) Store.Save(m_key, m_selection);
        }

        internal void RememberInk(int choice, ScheduleInk ink, bool camera)
        {
            Ink = ink;
            if (!IsLocal)
            {
                if (ink == null) Store.Drop(m_key + ".ink");
                else Store.Save(m_key + ".ink", Convert.ToBase64String(ink.Copy()));
            }
            Remember(choice, camera);
        }

        internal void RememberShade(int choice, MergeShotStage stage)
        {
            AtBottle = stage == MergeShotStage.Bottle;
            if (!IsLocal)
            {
                if (AtBottle) Store.Save(m_key + ".bottle", 1);
                else Store.Drop(m_key + ".bottle");
            }
            Remember(choice, stage == MergeShotStage.Campaign);
        }

        /// <summary>到了侧台或取景；<paramref name="choice"/> 为 0 表示还没选颜色。</summary>
        internal void RememberWings(int choice, bool camera)
        {
            AtWings = true;
            if (!IsLocal) Store.Save(m_key + ".wings", 1);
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
                Store.Drop(m_key);
                Store.Drop(m_key + ".bottle");
                Store.Drop(m_key + ".wings");
                Store.Drop(m_key + ".ink");
            }
            m_key = null;
        }

        /// <summary>草稿的本机存储。用例运行时本机存储被隔离、写入丢弃，要在重登后读到草稿的用例换成一份内存字典。</summary>
        internal static class Store
        {
            static readonly ConfigTestOverride<Dictionary<string, object>> s_override = new();

            /// <summary>受控测试换成空的内存存储，作用域释放时换回之前的。</summary>
            internal static IDisposable OverrideForTests() => s_override.Begin(new Dictionary<string, object>());

            public static bool Has(string key) => s_override.Value?.ContainsKey(key) ?? Preferences.HasKey(key);
            public static int Number(string key) => s_override.Value != null ? (int)s_override.Value[key] : Preferences.GetInt(key);
            public static string Text(string key) => s_override.Value != null ? (string)s_override.Value[key] : Preferences.GetString(key);

            public static void Save(string key, int value)
            {
                if (s_override.Value != null) s_override.Value[key] = value;
                else Preferences.SetInt(key, value);
            }

            public static void Save(string key, string value)
            {
                if (s_override.Value != null) s_override.Value[key] = value;
                else Preferences.SetString(key, value);
            }

            public static void Drop(string key)
            {
                if (s_override.Value != null) s_override.Value.Remove(key);
                else Preferences.DeleteKey(key);
            }
        }
    }
}
