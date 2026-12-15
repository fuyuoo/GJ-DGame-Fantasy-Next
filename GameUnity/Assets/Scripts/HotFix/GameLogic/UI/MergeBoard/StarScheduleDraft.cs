using Preferences = DGame.Utility.PlayerPrefsUtil;
using GameProto;

namespace GameLogic
{
    /// <summary>仅保留拍照之前的选色和稳定节点。联机按区服与角色隔离，离线只随本次棋盘保留。</summary>
    internal sealed class StarScheduleDraft
    {
        string m_key;
        int m_selection;

        public void Bind(IMergeBoardSession session, MergeScheduleConfig row)
        {
            string role = session is OfflineMergeBoardSession ? "local" :
                $"{LoginDataMgr.Instance.CurServerInfo.ServerID}.{DataCenterSys.Instance.CurRoleID}";
            string key = $"StarDraft.{role}.{row.Day}.{row.Id}.{row.ResultVersion}";
            if (m_key == key) return;
            m_key = key;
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

        public void Clear()
        {
            if (m_key == null) return;
            m_selection = 0;
            if (!IsLocal) Preferences.DeleteKey(m_key);
            m_key = null;
        }
    }
}
