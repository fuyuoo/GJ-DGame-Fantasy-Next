using System;
using System.Threading;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 商城货架一格（来源 UI_Shop_Merge 的 EnergyGoodsItem_03/ShopItem_N），显隐照来源 ShopViewAdapter：图标、“剩余：N”始终显示；
    /// 有余量写当前价，售罄写“售罄”、隐藏钻石图并换灰按钮；首购折扣还在时显示“-X%”角标（带来源闪光粒子）。
    /// 右上“!”（来源蓝色“i”）有棋子就显示，点击打开这颗棋子的详情页；订单关系底框（来源订单缺口项的 cp_s_lattice3）
    /// 只在棋子是订单栏里未完成订单的需求棋子时显示（spec #208：其余不显示，不迁来源的 cp_s_lattice1 常显底框）。
    /// 购买与“!”的点击交给商城窗口。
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
        private Action<MergeShelfSlot> m_infoClicked;
        /// <summary>上次显示的棋子，变了才换图。</summary>
        private int m_piece;
        private bool m_soldOut;

        /// <summary>货架格下标（0–5）。</summary>
        public int Index { get; private set; }

        /// <summary>图标节点：购买飞行从这里克隆起飞。</summary>
        public RectTransform Icon => m_imgShelfIcon.rectTransform;

        /// <summary>购买按钮：点击时播来源商品卡的按下反馈。</summary>
        public Transform BuyButton => m_btnBuyShelf.transform;

        /// <param name="clicked">点购买按钮。</param>
        /// <param name="infoClicked">点“!”。</param>
        public void Init(int index, Action<MergeShelfSlot> clicked, Action<MergeShelfSlot> infoClicked)
        {
            Index = index;
            m_clicked = clicked;
            m_infoClicked = infoClicked;
        }

        /// <param name="token">图标与按钮底图异步加载，窗口销毁后不再设置。</param>
        internal void Show(in MergeShelfSlotView view, CancellationToken token)
        {
            m_imgShelfIcon.gameObject.SetActive(view.Piece != 0);
            m_btnShelfInfo.gameObject.SetActive(view.Piece != 0);
            m_goShelfOrderFrame.SetActive(view.OrderFrame);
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

        private partial void OnClickShelfInfoBtn() => m_infoClicked(this);
    }
}
