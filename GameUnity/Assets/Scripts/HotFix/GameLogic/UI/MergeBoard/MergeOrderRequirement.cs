using System;
using System.Threading;
using DGame;

namespace GameLogic
{
    /// <summary>订单卡上的一项需求：底板、需求棋子图标（可点，打开它的详情页）、「已有/需要」和「商城可购」角标。</summary>
    public partial class MergeOrderRequirement
    {
        private Action<int> m_clicked;
        private int m_pieceId;

        /// <summary>需求棋子图标：点击时用需求棋子 ID 回调（打开详情页）。</summary>
        public void Init(Action<int> clicked) => m_clicked = clicked;

        /// <summary>显示一项需求；只要一个的需求不写数量。</summary>
        /// <param name="background">底板图：整单凑齐、这一项够了或还差。</param>
        /// <param name="pieceId">需求棋子，图标取它的。</param>
        /// <param name="owned">显示的已有数量。</param>
        /// <param name="need">需要的数量。</param>
        /// <param name="shopBadge">「商城可购」角标：该棋子在货架上在售（只看在售，需求已够时照样显示）。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Set(string background, int pieceId, int owned, int need, bool shopBadge, CancellationToken token)
        {
            m_pieceId = pieceId;
            m_imgBackground.SetSprite(background, cancellationToken: token);
            m_btnIcon.image.SetSprite(MergeIcons.Piece(pieceId), cancellationToken: token);
            m_textCount.gameObject.SetActive(need > 1);
            m_textCount.text = $"{owned}/{need}";
            m_goShopBadge.SetActive(shopBadge);
        }

        private partial void OnClickIconBtn() => m_clicked(m_pieceId);
    }
}
