using System;
using System.Threading;
using DGame;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>进度弹窗里的一项日奖励：图标、数量；棋子奖励右上角有详情小按钮（来源 TodayProgressRewardItem 的 Img_detail_4）。</summary>
    public partial class MergeProgressReward
    {
        private int m_piece;
        private Action<int> m_openDetail;

        /// <param name="reward">日奖励。</param>
        /// <param name="openDetail">点详情小按钮时以棋子 ID 调用。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Set(RewardEntry reward, Action<int> openDetail, CancellationToken token)
        {
            m_imgIcon.SetSprite(MergeIcons.Of(reward), cancellationToken: token);
            m_textCount.text = reward.Count.ToString();
            m_piece = reward.Type == RewardType.Piece ? reward.PieceId : 0;
            m_openDetail = openDetail;
            m_btnRewardDetail.gameObject.SetActive(m_piece != 0);
        }

        private partial void OnClickRewardDetailBtn() => m_openDetail(m_piece);
    }
}
