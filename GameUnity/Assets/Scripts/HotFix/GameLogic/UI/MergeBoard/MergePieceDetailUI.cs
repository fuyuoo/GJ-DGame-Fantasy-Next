using System;
using System.Collections.Generic;
using DG.Tweening;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>详情页链卡直购 <paramref name="pieceId"/>：<paramref name="icon"/> 是链卡图标，购买飞行从它克隆起飞。</summary>
    internal delegate bool MergeDetailBuy(int pieceId, RectTransform icon, out MergeRejection rejection);

    /// <summary>棋盘页打开合成链详情页时给的东西；页面的返回栈与内容都在棋盘页界面逻辑里，窗口只显示和转发点击。</summary>
    internal sealed class MergePieceDetailPage
    {
        /// <summary>栈顶这一层的最新显示参数。</summary>
        public MergePieceDetailData Detail;
        /// <summary>棋盘页的图标缓存，卡片同步取图。</summary>
        public MergeIconCache Icons;
        /// <summary>点链卡：当前这一层换成那颗棋子。</summary>
        public Action<int> ShowPiece;
        /// <summary>点来源发射器：压一层。</summary>
        public Action OpenSource;
        /// <summary>点关闭：关一层。</summary>
        public Action Close;
        /// <summary>点数量角标：关一层，按来源提示同种棋子。</summary>
        public Action<int> Hint;
        /// <summary>点链卡的购买按钮：直购这颗棋子，链卡图标是飞行起点。</summary>
        public MergeDetailBuy Buy;
        /// <summary>点“在商城中查看”：关掉全部详情层并打开商城。</summary>
        public Action GoShop;
        /// <summary>打开着的窗口；没开或已销毁为空。</summary>
        public MergePieceDetailUI Window;
    }

    /// <summary>
    /// 音乐主题合成链详情页（#234）。固定标题、棋子和底部操作区，链与产物共用滚动区。
    /// 保留来源 Legacy 动画 fx_Itemdetail_open / _close，打开播 1100046，
    /// 点关闭与数量角标播 1100044。链卡在售时显示购买按钮与价格（点击播 1100037 直购，被拒播 1100040）；
    /// “在商城中查看”按显示参数显示，点击关掉详情页并打开商城。
    /// 显示参数和返回栈由棋盘页界面逻辑给，切后台不关；快照恢复与关闭棋盘页时由棋盘页直接关掉。
    /// 节点引用来自生成的 <c>MergePieceDetailUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergePieceDetailUI
    {
        private const string ANIM_OPEN = "fx_Itemdetail_open";
        private const string ANIM_CLOSE = "fx_Itemdetail_close";
        // 原稿 1080×2400：唱片高出面板 80，底部留白 76。短屏收缩滚动区，保留上下各 80 的安全边距。
        private const float TITLE_OVERHANG = 80f;
        private const float SCREEN_MARGIN = 80f;
        private const float PANEL_PADDING = 76f;

        private MergePieceDetailPage m_page;
        private MergeBackpackUI m_backpack;
        private int m_bagHintPiece;
        private Animation m_animation;
        private readonly List<MergeDetailCardItem> m_chainCards = new();
        private readonly List<MergeDetailCardItem> m_productCards = new();
        private float m_viewportLimit;
        private float m_chainRowHeight;
        private float m_productRowHeight;
        private int m_depth;
        private Tween m_closeTimer;

        /// <summary>正在播关闭动画，播完就关窗。</summary>
        internal bool Closing { get; private set; }

        public override bool CanEscClose => false;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_animation = m_goDetailPage.GetComponent<Animation>();
            m_viewportLimit = m_rectDetailMid.rect.height;
            m_chainRowHeight = m_rectDetailChain.rect.height;
            m_productRowHeight = m_rectDetailProducts.rect.height;
            m_page = (MergePieceDetailPage)UserData;
            m_page.Window = this;
            if (m_page.Detail.Context == MergeDetailContext.Backpack)
            {
                m_backpack = GameModule.UIModule.GetWindow<MergeBackpackUI>() as MergeBackpackUI;
                m_backpack?.SetDetailOpen(true);
                SetEscCloseLastOneWindowCallback(OnClickCloseDetailBtn);
            }
            // 窗口可能在语言切换后才创建，初次打开也按当前语言刷新固定标题和操作文案。
            foreach (var label in m_goDetailPage.GetComponentsInChildren<UITextIDBinder>(true))
                label.SetText(Array.Empty<object>());
            Show(m_page.Detail);
            // 开场第一帧根节点缩放为零，此时 ScrollRect 无法计算边界，会把长链推到底。
            m_scrollDetail.enabled = false;
            m_animation.Play(ANIM_OPEN);
            MergeSounds.PlayUI(MergeSounds.PopupOpen);
        }

        protected override void OnUpdate()
        {
            if (!m_scrollDetail.enabled && (!m_animation.IsPlaying(ANIM_OPEN) || m_animation[ANIM_OPEN].time > 0f))
                m_scrollDetail.enabled = true;
        }

        /// <summary>按栈顶这一层的最新显示参数刷新；棋盘页每次整体重算后调用。</summary>
        internal void Show(MergePieceDetailData data)
        {
            var icons = m_page.Icons;
            m_textDetailName.text = data.Name;
            m_textDetailLevel.text = data.Level;
            m_imgDetailIcon.sprite = icons.Get(MergeIcons.Piece(data.PieceId));
            m_imgDetailMax.gameObject.SetActive(data.MaxLevel);

            AdjustItemNum(m_chainCards, data.Chain.Count, m_gridDetailChain.transform, m_itemDetailCard);
            for (int i = 0; i < data.Chain.Count; i++)
            {
                var card = data.Chain[i];
                bool selected = card.PieceId == data.PieceId;
                bool arrow = i + 1 < data.Chain.Count && (i + 1) % m_gridDetailChain.constraintCount != 0;
                m_chainCards[i].Show(card, icons, selected, arrow, clickable: !selected, m_page);
            }
            AdjustItemNum(m_productCards, data.ShowsProducts ? data.Products.Count : 0, m_gridDetailProducts.transform,
                m_itemDetailCard);
            for (int i = 0; i < m_productCards.Count; i++)
                m_productCards[i].Show(data.Products[i], icons, selected: false, arrow: false, clickable: false, m_page);

            m_rectDetailBottom.gameObject.SetActive(data.ShowsBottom);
            bool source = data.SourceEmitter != 0;
            m_imgDetailFrom.gameObject.SetActive(source);
            m_btnDetailSource.gameObject.SetActive(source);
            if (source)
                m_btnDetailSource.image.sprite = icons.Get(MergeIcons.Piece(data.SourceEmitter));
            m_textDetailExplanation.gameObject.SetActive(!string.IsNullOrEmpty(data.Explanation));
            m_textDetailExplanation.text = data.Explanation ?? string.Empty;
            m_btnDetailGoShop.gameObject.SetActive(data.GoShop);

            Layout(data);
        }

        private void Layout(MergePieceDetailData data)
        {
            float chain = GroupHeight(m_gridDetailChain, m_chainCards.Count, m_chainRowHeight);
            float products = GroupHeight(m_gridDetailProducts, m_productCards.Count, m_productRowHeight);
            m_rectDetailProducts.gameObject.SetActive(products > 0f);
            m_rectDetailChain.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, chain);
            m_rectDetailProducts.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, products);
            m_rectDetailProducts.anchoredPosition = Vector2.down * chain;
            float content = chain + products;
            m_rectDetailContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, content);

            float header = -m_rectDetailMid.anchoredPosition.y;
            var shop = (RectTransform)m_btnDetailGoShop.transform;
            float button = data.GoShop ? shop.rect.height - shop.anchoredPosition.y : 0;
            float bottom = data.ShowsBottom ? m_rectDetailBottom.rect.height : 0;
            float fixedHeight = header + button + bottom + PANEL_PADDING;
            var safe = Screen.safeArea;
            float scale = m_rectDesign.rect.height / Screen.height;
            float available = safe.height * scale - 2 * SCREEN_MARGIN - TITLE_OVERHANG - fixedHeight;
            float height = Mathf.Min(Mathf.Min(content, m_viewportLimit), Mathf.Max(m_chainRowHeight, available));
            m_rectDetailMid.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            m_rectDetailBottom.anchoredPosition = Vector2.down * (header + height + button);
            var panel = m_imgDetailPanel.rectTransform;
            panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, fixedHeight + height);
            panel.anchoredPosition = Vector2.up * ((safe.center.y - Screen.height * 0.5f) * scale - TITLE_OVERHANG * 0.5f);

            // 进入新一层或返回时确保选中的链卡可见。同层重算不打断正在浏览产物的滚动。
            if (m_depth != data.Depth)
            {
                m_depth = data.Depth;
                m_scrollDetail.StopMovement();
                int index = data.Chain.FindIndex(card => card.PieceId == data.PieceId);
                float selectedBottom = GroupHeight(m_gridDetailChain, index + 1, m_chainRowHeight);
                m_rectDetailContent.anchoredPosition = Vector2.up * Mathf.Max(0f, selectedBottom - height);
            }
        }

        // 每个分组的 Prefab 保留一行的完整占位（含标题与留白），其余行只加格高与行距。
        private static float GroupHeight(GridLayoutGroup grid, int count, float firstRow)
        {
            if (count == 0)
                return 0f;
            int extraRows = (count - 1) / grid.constraintCount;
            return firstRow + extraRows * (grid.cellSize.y + grid.spacing.y);
        }

        /// <summary>播关闭动画，播完关窗；棋盘页在返回栈清空时调用。</summary>
        internal void PlayClose()
        {
            if (Closing)
                return;

            Closing = true;
            m_animation.Play(ANIM_CLOSE);
            m_closeTimer = DOVirtual.DelayedCall(m_animation[ANIM_CLOSE].length, FinishClose, false).SetLink(gameObject);
        }

        internal void HintPiece(int pieceId)
        {
            m_page.Hint(pieceId);
            // 退回上一层只刷新卡片，退回背包才会开始关窗。
            if (Closing && m_backpack != null)
                m_bagHintPiece = pieceId;
        }

        // 只有正常播完关窗动画才提示。快照恢复、销毁棋盘直接关窗，不走这里。
        private void FinishClose()
        {
            if (m_bagHintPiece != 0 && m_backpack is { IsDestroyed: false })
                m_backpack.HintPiece(m_bagHintPiece);
            Close();
        }

        private partial void OnClickCloseDetailBtn()
        {
            if (Closing)
                return;

            MergeSounds.PlayUI(MergeSounds.PopupClose);
            m_page.Close();
        }

        private partial void OnClickDetailSourceBtn()
        {
            if (!Closing)
                m_page.OpenSource();
        }

        private partial void OnClickDetailGoShopBtn()
        {
            if (!Closing)
                m_page.GoShop();
        }

        protected override void OnDestroy()
        {
            m_closeTimer?.Kill();
            if (m_backpack is { IsDestroyed: false })
                m_backpack.SetDetailOpen(false);
            if (m_page?.Window == this)
                m_page.Window = null;
        }
    }

    /// <summary>详情页的一张棋子卡（来源 ItemDetailItem）：链卡可点（当前棋子除外），产物卡不可点；两者均可点数量提示同种棋子。</summary>
    public partial class MergeDetailCardItem
    {
        // 来源 OrderRequirementBackground：箭头不改 Image.color，而是复制材质设 _Color（分量超过 1 的照原样写）。
        private static readonly Color s_arrowEnough = new(109f / 188f, 153f / 211f, 33f / 224f, 1f);
        private static readonly Color s_arrowReady = new(168f / 188f, 255f / 211f, 99f / 224f, 1f);
        private Sprite m_defaultBackground;
        private Material m_defaultArrow;
        private Material m_orderArrow;
        private MergePieceDetailPage m_page;
        private int m_pieceId;
        private bool m_clickable;

        protected override void OnCreate()
        {
            m_defaultBackground = m_imgDetailCardBg.sprite;
            m_defaultArrow = m_imgDetailCardArrow.material;
        }

        internal void Show(MergeDetailCard card, MergeIconCache icons, bool selected, bool arrow, bool clickable,
            MergePieceDetailPage page)
        {
            m_page = page;
            m_pieceId = card.PieceId;
            m_clickable = clickable;
            m_btnDetailCard.image.sprite = icons.Get(MergeIcons.Piece(card.PieceId));
            m_imgDetailCardSelected.gameObject.SetActive(selected);
            m_imgDetailCardArrow.gameObject.SetActive(arrow);
            m_btnDetailCardCount.gameObject.SetActive(card.Count > 0);
            m_textDetailCardCount.text = card.Count.ToString();
            m_btnDetailCardBuy.gameObject.SetActive(card.OnSale);
            if (card.OnSale)
                m_textDetailCardPrice.text = card.Sale.Price.ToString();

            m_imgDetailCardBg.sprite = card.Order switch
            {
                MergeDetailOrderStatus.OrderReady => icons.Get(MergeOrderBar.ORDER_READY),
                MergeDetailOrderStatus.Enough => icons.Get(MergeOrderBar.ORDER_PARTIAL),
                _ => m_defaultBackground
            };
            if (card.Order == MergeDetailOrderStatus.None)
                m_imgDetailCardArrow.material = m_defaultArrow;
            else
            {
                m_orderArrow ??= new Material(m_defaultArrow);
                m_orderArrow.SetColor("_Color", card.Order == MergeDetailOrderStatus.OrderReady ? s_arrowReady : s_arrowEnough);
                m_imgDetailCardArrow.material = m_orderArrow;
            }
        }

        private partial void OnClickDetailCardBtn()
        {
            if (m_clickable && m_page.Window is { Closing: false })
                m_page.ShowPiece(m_pieceId);
        }

        private partial void OnClickDetailCardCountBtn()
        {
            if (m_page.Window is not { Closing: false })
                return;

            MergeSounds.PlayUI(MergeSounds.PopupClose);
            m_page.Window.HintPiece(m_pieceId);
        }

        // 来源 UI_ItemDetail：点购买播购买点击音效直购，链卡图标是飞行起点；被拒时播不可购买音效（提示文字由界面逻辑给出）。
        private partial void OnClickDetailCardBuyBtn()
        {
            if (m_page.Window is not { Closing: false })
                return;

            MergeSounds.PlayUI(MergeSounds.BuyClick);
            m_page.Buy(m_pieceId, m_btnDetailCard.image.rectTransform, out var rejection);
            if (rejection != MergeRejection.None)
                MergeSounds.PlayUI(MergeSounds.CannotBuy);
        }

        protected override void OnDestroy()
        {
            if (m_orderArrow != null)
                UnityEngine.Object.Destroy(m_orderArrow);
        }
    }
}
