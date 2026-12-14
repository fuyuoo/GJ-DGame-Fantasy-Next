using System;
using System.Threading;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 商城货架一格。图片和信息按钮打开详情，只有价格按钮触发购买。
    /// 首购折扣、订单底框、余量及售价跟随当前批次，售罄后商品仍可查看。
    /// </summary>
    public partial class MergeShelfSlot
    {
        private const int TEXT_REMAINING = 51000047;
        private const int TEXT_SOLD_OUT = 51000048;
        private const int TEXT_DISCOUNT = 51000049;

        private Action<MergeShelfSlot> m_clicked;
        private Action<MergeShelfSlot> m_infoClicked;
        /// <summary>本格当前请求的棋子。</summary>
        private int m_piece;

        /// <summary>货架格下标（0–5）。</summary>
        public int Index { get; private set; }

        /// <summary>图标节点：购买飞行从这里克隆起飞。</summary>
        public RectTransform Icon => m_imgShelfIcon.rectTransform;

        /// <summary>购买按钮：点击时播来源商品卡的按下反馈。</summary>
        public Transform BuyButton => m_btnBuyShelf.transform;

        /// <param name="clicked">点购买按钮。</param>
        /// <param name="infoClicked">点图片或信息按钮。</param>
        public void Init(int index, Action<MergeShelfSlot> clicked, Action<MergeShelfSlot> infoClicked)
        {
            Index = index;
            m_clicked = clicked;
            m_infoClicked = infoClicked;
        }

        /// <param name="token">窗口销毁时终止图标加载。</param>
        internal void Show(in MergeShelfSlotView view, CancellationToken token)
        {
            int piece = view.Piece;
            m_imgShelfIcon.gameObject.SetActive(piece != 0);
            m_btnShelfInfo.gameObject.SetActive(piece != 0);
            m_goShelfOrderFrame.SetActive(view.OrderFrame);
            if (piece != m_piece)
            {
                m_piece = piece;
                // SetSprite 只接受该 Image 的最后一次请求，同一棋子的报价刷新不重启加载。
                m_imgShelfIcon.enabled = false;
                if (piece != 0)
                    m_imgShelfIcon.SetSprite(MergeIcons.Piece(piece), callback: image =>
                    {
                        if (m_piece != piece || image.sprite == null)
                            return;
                        image.enabled = true;
                        m_btnBuyShelf.interactable = true;
                    }, cancellationToken: token);
            }
            // 换图期间不可盲买；售罄格只播不可购买音效。
            m_btnBuyShelf.interactable = view.SoldOut || (piece != 0 && m_imgShelfIcon.enabled);
            m_textShelfRemaining.text = G.R(TEXT_REMAINING, view.Remaining);
            m_goShelfDiscount.SetActive(view.Discounted);
            m_textShelfDiscount.text = G.R(TEXT_DISCOUNT, view.DiscountOff);
            m_textShelfPrice.text = view.SoldOut ? G.R(TEXT_SOLD_OUT) : view.Price.ToString();
            m_imgShelfDiamond.gameObject.SetActive(!view.SoldOut);
            m_btnBuyShelf.image.SetGray(view.SoldOut);
        }

        private partial void OnClickBuyShelfBtn() => m_clicked(this);

        private partial void OnClickShelfInfoBtn() => m_infoClicked(this);
    }
}
