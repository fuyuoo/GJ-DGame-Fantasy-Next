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
        /// <summary>点数量角标：关一层并提示棋盘上的这种棋子。</summary>
        public Action<int> Hint;
        /// <summary>点链卡的购买按钮：直购这颗棋子，链卡图标是飞行起点。</summary>
        public MergeDetailBuy Buy;
        /// <summary>点“在商城中查看”：关掉全部详情层并打开商城。</summary>
        public Action GoShop;
        /// <summary>打开着的窗口；没开或已销毁为空。</summary>
        public MergePieceDetailUI Window;
    }

    /// <summary>
    /// 合成链详情页，按来源工程 UI_ItemDetail 还原：头部（图标、名称、等级、满级标）、链网格（每行 4 个、箭头、选中框、数量角标、
    /// 订单两种底图与箭头色）、发射器的产物分组、底部区（来源发射器或资源说明）。
    /// 面板高度随内容变化，算法照来源 RefreshPanelHeightForContent：顶部固定，滚动区按分组高度收放（超过 Prefab 里的高度时滚动），
    /// 底部区接在滚动区下方，底板覆盖整栈。开关照来源播 Legacy 动画 fx_Itemdetail_open / _close，打开播 1100046，
    /// 点关闭与数量角标播 1100044。链卡在售时显示购买按钮与价格（点击播 1100037 直购，被拒播 1100040）；
    /// “在商城中查看”按显示参数显示，点击关掉详情页并打开商城。
    /// 显示参数和返回栈由棋盘页界面逻辑给，切后台不关；快照恢复与关闭棋盘页时由棋盘页直接关掉。
    /// 节点引用来自生成的 <c>MergePieceDetailUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergePieceDetailUI
    {
        private const int SOUND_OPEN = 1100046;
        internal const int SOUND_CLOSE = 1100044;
        private const string ANIM_OPEN = "fx_Itemdetail_open";
        private const string ANIM_CLOSE = "fx_Itemdetail_close";
        // 来源 UI_ItemDetail_Logic 的分组高度：带标题的分组在网格之外加的余量，以及按钮与底部区的堆叠间距。
        private const float GROUP_TITLE_EXTRA = 150f;
        private const float VIEWPORT_TO_BUTTON_GAP = 10f;
        private const float BUTTON_TO_BOTTOM_GAP = 10f;
        private const float BOTTOM_TO_PANEL_PAD = 35f;

        private MergePieceDetailPage m_page;
        private Animation m_animation;
        private readonly List<MergeDetailCardItem> m_chainCards = new();
        private readonly List<MergeDetailCardItem> m_productCards = new();
        // 来源 CachePanelBaseMetrics：打开时从 Prefab 快照的面板基准几何。
        private float m_baseMidHeight;
        private float m_baseMidTop;
        private float m_basePanelTop;
        private float m_goShopHeight;
        private float m_bottomAbove;
        private float m_bottomBelow;
        private float m_groupChrome;
        private float m_cellHeight;
        private float m_rowSpacing;
        private int m_columns;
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
            CacheMetrics();
            m_page = (MergePieceDetailPage)UserData;
            m_page.Window = this;
            Show(m_page.Detail);
            m_animation.Play(ANIM_OPEN);
            SoundConfigMgr.Instance.Play(SOUND_OPEN, DGame.AudioType.UISound);
        }

        private void CacheMetrics()
        {
            m_baseMidHeight = m_rectDetailMid.rect.height;
            m_baseMidTop = m_rectDetailMid.anchoredPosition.y + (1f - m_rectDetailMid.pivot.y) * m_baseMidHeight;
            var panel = m_imgDetailPanel.rectTransform;
            m_basePanelTop = panel.anchoredPosition.y + (1f - panel.pivot.y) * panel.rect.height;
            m_goShopHeight = ((RectTransform)m_btnDetailGoShop.transform).rect.height;
            // 底部区是 100 高的容器，可见美术在子节点上：上下占位取自身与全部子节点相对中线的联合边界。
            m_bottomAbove = m_bottomBelow = m_rectDetailBottom.rect.height * 0.5f;
            foreach (RectTransform child in m_rectDetailBottom)
            {
                m_bottomAbove = Mathf.Max(m_bottomAbove, child.anchoredPosition.y + (1f - child.pivot.y) * child.rect.height);
                m_bottomBelow = Mathf.Max(m_bottomBelow, child.pivot.y * child.rect.height - child.anchoredPosition.y);
            }
            m_cellHeight = m_gridDetailChain.cellSize.y;
            m_rowSpacing = m_gridDetailChain.spacing.y;
            m_columns = m_gridDetailChain.constraintCount;
            m_groupChrome = m_rectDetailChain.rect.height - m_cellHeight;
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
                m_chainCards[i].Show(card, icons, selected, arrow: i < data.Chain.Count - 1, clickable: !selected, m_page);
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
            // 来源 ItemInfo 文本节点始终在，有来源发射器的棋子没有说明。
            m_textDetailExplanation.text = data.Explanation ?? string.Empty;
            m_btnDetailGoShop.gameObject.SetActive(data.GoShop);

            Layout(data);
        }

        /// <summary>
        /// 来源 RefreshPanelHeightForContent：内容高 = 各非空分组高度之和，滚动区高 = Clamp(内容高, 一个分组模板高, 基准高)，顶边不动；
        /// “在商城中查看”贴滚动区底边，底部区排在它下面，底板从原顶边覆盖到底部区下方留白。
        /// </summary>
        private void Layout(MergePieceDetailData data)
        {
            float chain = GroupHeight(data.Chain.Count, false);
            float products = m_productCards.Count > 0 ? GroupHeight(m_productCards.Count, true) : 0f;
            m_rectDetailProducts.gameObject.SetActive(products > 0f);
            m_rectDetailChain.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, chain);
            m_rectDetailProducts.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, products);
            m_rectDetailProducts.anchoredPosition = new Vector2(m_rectDetailProducts.anchoredPosition.x, -chain);
            float content = chain + products;
            m_rectDetailContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, content);

            float height = Mathf.Clamp(content, Mathf.Min(m_groupChrome + m_cellHeight, m_baseMidHeight), m_baseMidHeight);
            m_rectDetailMid.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            m_rectDetailMid.anchoredPosition = new Vector2(m_rectDetailMid.anchoredPosition.x,
                m_baseMidTop - (1f - m_rectDetailMid.pivot.y) * height);

            float viewportBottom = m_baseMidTop - height;
            bool goShop = m_btnDetailGoShop.gameObject.activeSelf;
            float button = goShop ? VIEWPORT_TO_BUTTON_GAP + m_goShopHeight + BUTTON_TO_BOTTOM_GAP : 0f;
            float bottom = data.ShowsBottom ? m_bottomAbove + m_bottomBelow : 0f;
            if (data.ShowsBottom)
                m_rectDetailBottom.anchoredPosition = new Vector2(m_rectDetailBottom.anchoredPosition.x,
                    viewportBottom - button - m_bottomAbove);

            var panel = m_imgDetailPanel.rectTransform;
            float panelHeight = m_basePanelTop - m_baseMidTop + height + button + bottom + BOTTOM_TO_PANEL_PAD;
            panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, panelHeight);
            panel.anchoredPosition = new Vector2(panel.anchoredPosition.x,
                m_basePanelTop - (1f - panel.pivot.y) * panelHeight);
        }

        /// <summary>来源 CalcListGroupSize：分组留白 + 行高 × 行数 + 行距 ×（行数 − 1），带标题再加标题余量。</summary>
        private float GroupHeight(int count, bool titled)
        {
            int rows = Mathf.Max(1, (count + m_columns - 1) / m_columns);
            return m_groupChrome + rows * m_cellHeight + (rows - 1) * m_rowSpacing + (titled ? GROUP_TITLE_EXTRA : 0f);
        }

        /// <summary>播关闭动画，播完关窗；棋盘页在返回栈清空时调用。</summary>
        internal void PlayClose()
        {
            if (Closing)
                return;

            Closing = true;
            m_animation.Play(ANIM_CLOSE);
            m_closeTimer = DOVirtual.DelayedCall(m_animation[ANIM_CLOSE].length, Close, false).SetLink(gameObject);
        }

        private partial void OnClickCloseDetailBtn()
        {
            if (Closing)
                return;

            SoundConfigMgr.Instance.Play(SOUND_CLOSE, DGame.AudioType.UISound);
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
            if (m_page.Window == this)
                m_page.Window = null;
        }
    }

    /// <summary>详情页的一张棋子卡（来源 ItemDetailItem）：链卡可点（当前棋子除外），产物卡不可点；数量角标点了提示棋盘上的同种棋子。</summary>
    public partial class MergeDetailCardItem
    {
        private const int SOUND_BUY_CLICK = 1100037;
        private const int SOUND_CANNOT_BUY = 1100040;
        // 来源 OrderRequirementBackground：箭头不改 Image.color，而是复制材质设 _Color（分量超过 1 的照原样写）。
        private static readonly Color s_arrowEnough = new(109f / 188f, 153f / 211f, 33f / 224f, 1f);
        private static readonly Color s_arrowReady = new(168f / 188f, 255f / 211f, 99f / 224f, 1f);
        private Sprite m_defaultBackground;
        private Material m_defaultArrow;
        private Material m_orderArrow;
        private MergePieceDetailPage m_page;
        private int m_pieceId;
        private bool m_clickable;
        private int m_priceFontSize;
        // 价格文字最多能占的宽度：购买按钮宽减去钻石图与布局间距。
        private float m_priceMaxWidth;

        protected override void OnCreate()
        {
            m_defaultBackground = m_imgDetailCardBg.sprite;
            m_defaultArrow = m_imgDetailCardArrow.material;
            m_priceFontSize = m_textDetailCardPrice.fontSize;
            m_priceMaxWidth = ((RectTransform)m_btnDetailCardBuy.transform).rect.width -
                              m_btnDetailCardBuy.GetComponent<HorizontalLayoutGroup>().spacing -
                              m_imgDetailCardDiamond.rectTransform.rect.width;
        }

        // 来源 PriceText 是固定 55 号字、宽度随文字（ContentSizeFitter），四五位价会超出 160 宽的按钮；
        // 这里照来源字号显示，放不下时按比例缩小字号，让价格和钻石图都留在按钮内。
        private void ShowPrice(int price)
        {
            m_textDetailCardPrice.fontSize = m_priceFontSize;
            m_textDetailCardPrice.text = price.ToString();
            float width = m_textDetailCardPrice.preferredWidth;
            if (width > m_priceMaxWidth)
                m_textDetailCardPrice.fontSize = Mathf.FloorToInt(m_priceFontSize * m_priceMaxWidth / width);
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
                ShowPrice(card.Sale.Price);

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

            SoundConfigMgr.Instance.Play(MergePieceDetailUI.SOUND_CLOSE, DGame.AudioType.UISound);
            m_page.Hint(m_pieceId);
        }

        // 来源 UI_ItemDetail：点购买播购买点击音效直购，链卡图标是飞行起点；被拒时播不可购买音效（提示文字由界面逻辑给出）。
        private partial void OnClickDetailCardBuyBtn()
        {
            if (m_page.Window is not { Closing: false })
                return;

            SoundConfigMgr.Instance.Play(SOUND_BUY_CLICK, DGame.AudioType.UISound);
            m_page.Buy(m_pieceId, m_btnDetailCard.image.rectTransform, out var rejection);
            if (rejection != MergeRejection.None)
                SoundConfigMgr.Instance.Play(SOUND_CANNOT_BUY, DGame.AudioType.UISound);
        }

        protected override void OnDestroy()
        {
            if (m_orderArrow != null)
                UnityEngine.Object.Destroy(m_orderArrow);
        }
    }
}
