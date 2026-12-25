using System;
using System.Threading;
using DGame;

namespace GameLogic
{
    /// <summary>订单卡上的一项需求：直接摆在托盘上的需求棋子图标（可点，打开它的详情页）、「已有/需要」，以及图标右下的小勾（整单未齐且这一项已够）或购物车（还缺且在售）；整单已齐、可交付时两者都不显示。</summary>
    public partial class MergeOrderRequirement
    {
        private Action<int> m_clicked;
        private int m_pieceId;

        /// <summary>需求棋子图标：点击时用需求棋子 ID 回调（打开详情页）。</summary>
        public void Init(Action<int> clicked) => m_clicked = clicked;

        /// <summary>显示一项需求；只要一个的需求不写数量。</summary>
        /// <param name="pieceId">需求棋子，图标取它的。</param>
        /// <param name="owned">显示的已有数量；不小于需要且整单未齐时显示小勾并隐藏购物车。</param>
        /// <param name="need">需要的数量。</param>
        /// <param name="shopBadge">该棋子在货架上在售；只在还缺时显示购物车。</param>
        /// <param name="ready">整单已齐（可交付）：小勾与购物车都隐藏，交付由交付按钮表示。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Set(int pieceId, int owned, int need, bool shopBadge, bool ready, CancellationToken token)
        {
            m_pieceId = pieceId;
            m_btnIcon.image.SetSprite(MergeIcons.Piece(pieceId), cancellationToken: token);
            m_textCount.gameObject.SetActive(need > 1);
            m_textCount.text = $"{owned}/{need}";
            bool enough = owned >= need;
            m_goCheck.SetActive(enough && !ready);
            m_goShopBadge.SetActive(shopBadge && !enough && !ready);
        }

        /// <summary>打开这项需求棋子的详情，和点它的图标一样。</summary>
        public void Open() => m_clicked(m_pieceId);

        private partial void OnClickIconBtn() => Open();
    }
}
