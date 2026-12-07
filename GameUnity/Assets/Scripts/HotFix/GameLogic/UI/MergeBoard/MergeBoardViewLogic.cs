using System;
using DGame.SharedGameplay;

namespace GameLogic
{
    internal sealed class MergeBoardViewLogic : IDisposable
    {
        private readonly IMergeBoardSession m_session;
        private readonly OnlineMergeBoardSession m_online;
        private readonly Action<int, int, string[], string, bool, bool> m_render;
        private string m_feedback = "拖动两个 A 合成 B";

        public MergeBoardViewLogic(IMergeBoardSession session, Action<int, int, string[], string, bool, bool> render)
        {
            m_session = session;
            m_online = session as OnlineMergeBoardSession;
            m_render = render;
            m_session.ItemMerged += OnItemMerged;
            if (m_online != null)
            {
                m_online.Changed += Refresh;
                m_online.StateRestored += OnStateRestored;
            }
        }

        public void Refresh()
        {
            var feedback = m_online?.Status switch
            {
                OnlineMergeStatus.UpdateRequired => "玩法版本不匹配，请更新客户端",
                OnlineMergeStatus.OpenFailed => "在线棋盘加载失败，请重试",
                OnlineMergeStatus.AwaitingCommandRetry => "操作尚未确认，请重试",
                OnlineMergeStatus.Recovering => "正在恢复服务器进度",
                OnlineMergeStatus.RecoveryFailed => "恢复服务器进度失败，请重试",
                OnlineMergeStatus.Idle or OnlineMergeStatus.Opening => "正在加载在线棋盘",
                _ when m_online?.HasPending == true => $"{m_feedback}（待确认）",
                _ => m_feedback
            };

            var board = m_session.Board;
            var labels = new string[board?.Cells.Count ?? 0];
            for (int i = 0; i < labels.Length; i++)
            {
                var item = board.Cells[i];
                labels[i] = item == MergeItem.Empty ? "空" : item.ToString();
            }

            m_render(board?.Width ?? 0, board?.Height ?? 0, labels, feedback,
                m_online?.CanSubmit ?? true, m_online?.CanRetry ?? false);
        }

        public void Retry() => m_online?.Retry();

        public void Drag(int source, int target)
        {
            if (m_session.TrySubmit(new MergeCommand(source, target), out var rejection) && rejection != MergeRejection.None)
            {
                m_feedback = rejection switch
                {
                    MergeRejection.CellOutOfBounds => "请拖到棋盘格内",
                    MergeRejection.SameCell => "请选择另一个格子",
                    MergeRejection.EmptySource => "源格是空的",
                    MergeRejection.RecipeMismatch => "这两格无法合成",
                    _ => "合成失败"
                };
                Refresh();
            }
        }

        private void OnItemMerged(MergeCompleted change)
        {
            m_feedback = $"已合成 {change.Item}";
            Refresh();
        }

        private void OnStateRestored()
        {
            m_feedback = "已恢复服务器进度";
            Refresh();
        }

        public void Dispose()
        {
            m_session.ItemMerged -= OnItemMerged;
            if (m_online != null)
            {
                m_online.Changed -= Refresh;
                m_online.StateRestored -= OnStateRestored;
            }
        }
    }
}
