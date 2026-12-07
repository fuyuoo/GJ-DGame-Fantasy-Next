using System;
using DGame.SharedGameplay;

namespace GameLogic
{
    internal sealed class MergeBoardViewLogic : IDisposable
    {
        private readonly IMergeBoardSession m_session;
        private readonly IMergeBoardQuery m_board;
        private readonly Action<int, int, string[], string> m_render;

        public MergeBoardViewLogic(IMergeBoardSession session, Action<int, int, string[], string> render)
        {
            m_session = session;
            m_board = session.Board;
            m_render = render;
            m_session.ItemMerged += OnItemMerged;
        }

        public void Refresh() => Render("拖动两个 A 合成 B");

        public void Drag(int source, int target)
        {
            var rejection = m_session.Submit(new MergeCommand(source, target));
            if (rejection != MergeRejection.None)
            {
                Render(rejection switch
                {
                    MergeRejection.CellOutOfBounds => "请拖到棋盘格内",
                    MergeRejection.SameCell => "请选择另一个格子",
                    MergeRejection.EmptySource => "源格是空的",
                    MergeRejection.RecipeMismatch => "这两格无法合成",
                    _ => "合成失败"
                });
            }
        }

        private void OnItemMerged(MergeCompleted change) => Render($"已合成 {change.Item}");

        private void Render(string feedback)
        {
            var labels = new string[m_board.Cells.Count];
            for (int i = 0; i < labels.Length; i++)
            {
                var item = m_board.Cells[i];
                labels[i] = item == MergeItem.Empty ? "空" : item.ToString();
            }

            m_render(m_board.Width, m_board.Height, labels, feedback);
        }

        public void Dispose() => m_session.ItemMerged -= OnItemMerged;
    }
}
