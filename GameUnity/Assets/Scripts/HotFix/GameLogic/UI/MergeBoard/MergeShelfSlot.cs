using System;
using System.Threading;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 商城货架一格（来源 UI_Shop_Merge 的 EnergyGoodsItem_03/ShopItem_N），显隐照来源 ShopViewAdapter：图标、“剩余：N”始终显示；
    /// 有余量写当前价，售罄写“售罄”、隐藏钻石图并换灰按钮；首购折扣还在时显示“-X%”角标（带来源闪光粒子）。
    /// 右上“i”与订单关系底框在 Prefab 里隐藏，留给合成链详情页 spec。点击交给商城窗口。
    /// </summary>
    public partial class MergeShelfSlot
    {
        private const int TEXT_REMAINING = 51000047;
        private const int TEXT_SOLD_OUT = 51000048;
        private const int TEXT_DISCOUNT = 51000049;
        // 来源售罄时换 UI_Shop_Merge/Img/bt_s_game_grey，有余量还原 Prefab 原图。
        private const string BUTTON_NORMAL = "bt_s_game_jump2";
        private const string BUTTON_SOLD_OUT = "bt_s_game_grey";

        private Action<MergeShelfSlot> m_clicked;
        /// <summary>上次显示的棋子，变了才换图。</summary>
        private int m_piece;
        private bool m_soldOut;

        /// <summary>货架格下标（0–5）。</summary>
        public int Index { get; private set; }

        /// <summary>图标节点：购买飞行从这里克隆起飞。</summary>
        public RectTransform Icon => m_imgShelfIcon.rectTransform;

        /// <summary>购买按钮：点击时播来源商品卡的按下反馈。</summary>
        public Transform BuyButton => m_btnBuyShelf.transform;

        public void Init(int index, Action<MergeShelfSlot> clicked)
        {
            Index = index;
            m_clicked = clicked;
        }

        /// <param name="token">图标与按钮底图异步加载，窗口销毁后不再设置。</param>
        internal void Show(in MergeShelfSlotView view, CancellationToken token)
        {
            m_imgShelfIcon.gameObject.SetActive(view.Piece != 0);
            if (view.Piece != 0 && view.Piece != m_piece)
            {
                m_piece = view.Piece;
                m_imgShelfIcon.SetSprite(MergeIcons.Piece(view.Piece), cancellationToken: token);
            }
            m_textShelfRemaining.text = G.R(TEXT_REMAINING, view.Remaining);
            m_goShelfDiscount.SetActive(view.Discounted);
            m_textShelfDiscount.text = G.R(TEXT_DISCOUNT, view.DiscountOff);
            m_textShelfPrice.text = view.SoldOut ? G.R(TEXT_SOLD_OUT) : view.Price.ToString();
            m_imgShelfDiamond.gameObject.SetActive(!view.SoldOut);
            if (m_soldOut != view.SoldOut)
            {
                m_soldOut = view.SoldOut;
                m_btnBuyShelf.image.SetSprite(m_soldOut ? BUTTON_SOLD_OUT : BUTTON_NORMAL, cancellationToken: token);
            }
        }

        private partial void OnClickBuyShelfBtn() => m_clicked(this);
    }
}
