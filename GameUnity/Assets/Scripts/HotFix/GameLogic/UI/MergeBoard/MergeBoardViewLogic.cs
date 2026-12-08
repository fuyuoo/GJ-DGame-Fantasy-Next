using DGame.SharedGameplay;

namespace GameLogic
{
    internal sealed class MergeBoardViewLogic
    {
        public delegate void RenderBoard(int width, int height, string[] labels, string feedback,
            bool canDrag, bool canRetry);

        private readonly IMergeBoardSession m_session;
        private readonly OnlineMergeBoardSession m_online;
        private readonly RenderBoard m_render;
        private string m_feedback = "拖动棋子合成";

        public MergeBoardViewLogic(IMergeBoardSession session, RenderBoard render)
        {
            m_session = session;
            m_online = session as OnlineMergeBoardSession;
            m_render = render;
        }

        public void Refresh()
        {
            var feedback = m_online?.Status switch
            {
                EOnlineMergeStatus.UpdateRequired => "玩法版本不匹配，请更新客户端",
                EOnlineMergeStatus.OpenFailed => "在线棋盘加载失败，请重试",
                EOnlineMergeStatus.Disconnected => $"断网续玩（待同步 {m_online.PendingCount}）",
                EOnlineMergeStatus.AwaitingCommandRetry => "操作尚未确认，请重试",
                EOnlineMergeStatus.Recovering => "正在恢复服务器进度",
                EOnlineMergeStatus.RecoveryFailed => $"恢复服务器进度失败（待同步 {m_online.PendingCount}）",
                EOnlineMergeStatus.Idle or EOnlineMergeStatus.Opening => "正在加载在线棋盘",
                _ when m_online?.HasPending == true => $"{m_feedback}（待确认）",
                _ => (m_session as OfflineMergeBoardSession)?.Notice ?? m_feedback
            };

            var board = m_session.Board;
            var labels = new string[board?.Cells.Count ?? 0];
            for (int i = 0; i < labels.Length; i++)
            {
                var item = board.Cells[i];
                labels[i] = item == MergeItem.Empty ? "空" : item.ToString();
            }

            m_render(width: board?.Width ?? 0, height: board?.Height ?? 0, labels: labels,
                feedback: feedback, canDrag: m_online?.CanSubmit ?? true, canRetry: m_online?.CanRetry ?? false);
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

        public void OnItemMerged(IMergeBoardSession session, MergeCompleted change)
        {
            if (session != m_session)
                return;

            m_feedback = $"已合成 {change.Item}";
            Refresh();
        }

        public void OnBoardChanged(IMergeBoardSession session)
        {
            if (session == m_session)
                Refresh();
        }

        public void OnStateRestored(IMergeBoardSession session)
        {
            if (session != m_session)
                return;

            m_feedback = m_online.NeedsReplay ? "已恢复服务器进度，请重做未同步操作" : "已恢复服务器进度";
            Refresh();
        }

    }
}
