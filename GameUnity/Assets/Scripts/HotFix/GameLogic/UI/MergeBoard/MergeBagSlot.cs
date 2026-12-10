using System;
using System.Threading;
using DGame;

namespace GameLogic
{
    /// <summary>背包格：已解锁或未解锁底、棋子和扩容按钮。来源格上的锁文字、数量和信息按钮不用。</summary>
    public partial class MergeBagSlot
    {
        private Action m_onTake;
        private Action m_onExpand;
        /// <summary>上次显示的棋子，变了才换图。</summary>
        private int m_piece;

        protected override void OnCreate()
        {
            m_goLockText.SetActive(false);
            m_goCountText.SetActive(false);
            m_goInfo.SetActive(false);
        }

        /// <param name="onTake">点棋子：取回棋盘。</param>
        /// <param name="onExpand">点扩容价：扩容一格。</param>
        public void Init(Action onTake, Action onExpand)
        {
            m_onTake = onTake;
            m_onExpand = onExpand;
        }

        /// <param name="unlocked">格子已解锁。</param>
        /// <param name="filled">格里有棋子；空格只隐藏，不清图片。</param>
        /// <param name="piece">格里的棋子，<paramref name="filled"/> 为假时不用。</param>
        /// <param name="expandable">这一格显示扩容按钮。</param>
        /// <param name="price">扩容价。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Show(bool unlocked, bool filled, int piece, bool expandable, int price, CancellationToken token)
        {
            m_goUnlocked.SetActive(unlocked);
            m_goLocked.SetActive(!unlocked);
            m_btnPiece.gameObject.SetActive(filled);
            if (filled && m_piece != piece)
            {
                m_piece = piece;
                m_btnPiece.image.SetSprite(MergeIcons.Piece(piece), cancellationToken: token);
            }
            m_btnExpand.gameObject.SetActive(expandable);
            m_textExpandPrice.text = price.ToString();
        }

        private partial void OnClickPieceBtn() => m_onTake?.Invoke();

        private partial void OnClickExpandBtn() => m_onExpand?.Invoke();
    }
}
