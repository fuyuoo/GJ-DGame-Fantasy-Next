using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    /// <summary>买货架一格：<paramref name="icon"/> 是被点格子的图标，购买飞行从它克隆起飞。</summary>
    internal delegate bool MergeShelfBuy(int slot, RectTransform icon, out MergeRejection rejection);

    /// <summary>经界面逻辑提交一条指令（如付费刷新货架）：返回是否被接受，<paramref name="rejection"/> 给出被拒原因。</summary>
    internal delegate bool MergeSubmit(out MergeRejection rejection);

    /// <summary>棋盘页打开商城时给的东西。</summary>
    internal sealed class MergeShopData
    {
        /// <summary>棋盘页最近一次的显示参数，商城只用其中的体力商品与货架字段。</summary>
        public MergeBoardViewData View;
        public float TopBarHeight;
        public MergeStaminaBuy Buy;
        public MergeShelfBuy BuyShelf;
        /// <summary>付费刷新货架。</summary>
        public MergeSubmit RefreshShelf;
        /// <summary>点货架图片或信息按钮打开商城来源的棋子详情。</summary>
        public Action<int> OpenDetail;
        /// <summary>商城打开期间由商城设置：棋盘页每次整体重算后用新的显示参数调用；关闭时清空。</summary>
        public Action<MergeBoardViewData> Changed;
        /// <summary>商城打开期间由商城设置：逻辑时间走到新的一秒、只更新倒计时时调用；关闭时清空。</summary>
        public Action<MergeBoardViewData> Ticked;
        /// <summary>商城创建时用商城窗口调用、销毁时用 null 调用：棋盘页据此隐藏商店按钮、把顶栏排到商城之上。</summary>
        public Action<MergeShopUI> Shown;
        /// <summary>商城的层级变化时调用：棋盘页把顶栏重新排到商城之上。</summary>
        public Action Resorted;
    }

    /// <summary>
    /// 顶栏下的商城。体力舞台单独展示时居中，货架可见时随列表上移，购买和详情仍由棋盘页处理。
    /// 打开音效由棋盘页的入口播（来源顶栏代码），关闭按钮播 1100051。
    /// 点体力商品或有余量的货架格播 1100037 和商品卡的按下反馈（来源 fx_ani_shop_buy_500），以商品图标为起飞点提交；
    /// 点售罄格（界面逻辑判定）只播 1100040、不提交；点“更换商品”播 1100037 与按钮按下（来源 fx_ani_shop_refresh_500）再提交；钻石不足另播 1100040，
    /// 提示文字由棋盘页界面逻辑给出。显示参数由棋盘页给，切后台不关，快照恢复与关闭棋盘页时由棋盘页关掉。
    /// 节点引用来自生成的 <c>MergeShopUI_Gen.g.cs</c> 与 <c>MergeShelfSlot_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeShopUI
    {
        private const int TEXT_FREE = 51000016;
        private const int TEXT_REFRESH = 51000050;
        private const int TEXT_COUNTDOWN = 51000051;
        private const int SOUND_CLOSE = 1100051;

        // 沿用 fx_ani_shop_open_500 / close_500 的标题位移与淡入淡出节奏，终点取舞台标题的排版位置。
        private const float OPEN_NAME_START_Y = 72.69995f;
        private const float OPEN_NAME_MID_Y = 19.83716f;
        private const float OPEN_NAME_DROP_SECONDS = 0.1f;
        private const float OPEN_NAME_SETTLE_SECONDS = 0.23333334f;
        private const float OPEN_NAME_FADE_SECONDS = 0.26666668f;
        private const float OPEN_GOODS_FROM_X = -268f;
        private const float OPEN_GOODS_SECONDS = 0.26666668f;
        // 商品区缩到 0.9，透明度 0.1 秒到 0.2、0.233 秒到 0。
        private const float CLOSE_SECONDS = 0.3f;
        private const float CLOSE_NAME_RISE = 39f;
        private const float CLOSE_NAME_FADE_DELAY = 0.06666667f;
        private const float CLOSE_NAME_FADE_SECONDS = 0.2f;
        private const float CLOSE_GOODS_SECONDS = 0.23333333f;
        private const float CLOSE_GOODS_DIM_SECONDS = 0.1f;
        private const float CLOSE_GOODS_DIM_ALPHA = 0.2f;
        private const float CLOSE_GOODS_SCALE = 0.9f;
        // 来源 fx_ani_shop_buy_500（商品卡 Play_1）与 fx_ani_shop_refresh_500（货架区 Play_1）：按钮 0.067 秒缩到 0.75，0.233 秒回到 1。
        private const float BUY_PRESS_SECONDS = 0.06666667f;
        private const float BUY_RELEASE_SECONDS = 0.16666666f;
        private const float BUY_PRESS_SCALE = 0.75f;

        private MergeShopData m_data;
        private bool m_closing;
        private MergeShelfSlot[] m_slots;
        private CancellationToken m_destroyToken;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            m_data = (MergeShopData)UserData;
            MergeDesign.Fit(rectTransform, m_rectDesign);
            var safe = Screen.safeArea;
            float scale = m_rectDesign.rect.height / Screen.height;
            var close = (RectTransform)m_btnCloseShop.transform;
            close.anchoredPosition += Vector2.down * ((Screen.height - safe.yMax) * scale);
            m_rectShopPanel.offsetMax = Vector2.down * Mathf.Max(m_data.TopBarHeight, -close.offsetMin.y);
            m_rectShopPanel.offsetMin += Vector2.up * (safe.yMin * scale);
            // 语言可能在开店前已切换，初次显示按当前语言刷新分区标题。
            m_canvasGroupEnergyTitle.GetComponent<UITextIDBinder>().SetText(Array.Empty<object>());
            m_destroyToken = gameObject.GetCancellationTokenOnDestroy();
            m_slots = new[] { m_itemShelfSlot1, m_itemShelfSlot2, m_itemShelfSlot3, m_itemShelfSlot4, m_itemShelfSlot5,
                m_itemShelfSlot6 }.Select((node, index) =>
            {
                var slot = CreateWidget<MergeShelfSlot>(node);
                slot.Init(index, OnClickShelfSlot, OnClickShelfInfo);
                return slot;
            }).ToArray();
            m_data.Changed = Show;
            m_data.Ticked = ShowCountdown;
            Show(m_data.View);
            m_data.Shown?.Invoke(this);
            PlayOpen();
        }

        protected override void OnSortingOrderChange() => m_data.Resorted?.Invoke();

        internal void ReturnToStage()
        {
            if (m_closing || !m_data.View.ShelfShown)
                return;

            m_scrollShop.StopMovement();
            m_scrollShop.verticalNormalizedPosition = 1f;
        }

        // 数量和价格来自当前报价。货架是否展示由棋盘页按显示经营日和批次统一判定。
        private void Show(MergeBoardViewData data)
        {
            m_data.View = data;
            m_textShopStaminaAmount.text = data.StaminaPerPurchase.ToString();
            m_textShopStaminaPrice.text = data.StaminaFree ? G.R(TEXT_FREE) : data.StaminaPrice.ToString();
            m_imgShopStaminaDiamond.gameObject.SetActive(!data.StaminaFree);

            // 切换时同时改变锚点和轴心，让内容自适应视口高度。相同布局下的报价刷新保留滚动位置。
            var goods = (RectTransform)m_canvasGroupShopGoods.transform;
            float y = data.ShelfShown ? 1f : 0.5f;
            if (goods.pivot.y != y)
            {
                m_scrollShop.StopMovement();
                goods.anchorMin = new Vector2(0f, y);
                goods.anchorMax = new Vector2(1f, y);
                goods.pivot = new Vector2(0.5f, y);
                goods.anchoredPosition = new Vector2(goods.anchoredPosition.x, 0f);
            }
            if (m_goShelf.activeSelf != data.ShelfShown)
            {
                m_goShelfCountdown.SetActive(data.ShelfShown);
                m_goShelf.SetActive(data.ShelfShown);
                // 隐藏时收不到语言事件，且首次激活时 Binder.Awake 会写入默认语言。
                if (data.ShelfShown)
                    m_goShelfCountdown.GetComponentInChildren<UITextIDBinder>().SetText(Array.Empty<object>());
            }
            if (!data.ShelfShown)
                return;
            ShowCountdown(data);
            m_textShelfRefreshPrice.text = G.R(TEXT_REFRESH, data.ShelfRefreshPrice);
            for (int slot = 0; slot < m_slots.Length; slot++)
                m_slots[slot].Show(data.ShelfSlots[slot], m_destroyToken);
        }

        // 来源 ShopViewAdapter：“距离商品刷新：{时}时{分}分”，向下取整。
        private void ShowCountdown(MergeBoardViewData data)
        {
            if (data.ShelfShown)
                m_textShelfCountdown.text = G.R(TEXT_COUNTDOWN, data.ShelfCountdown / 3600, data.ShelfCountdown % 3600 / 60);
        }

        private partial void OnClickBuyShopStaminaBtn()
        {
            if (m_closing)
                return;

            PlayPress(m_btnBuyShopStamina.transform);
            m_data.Buy(m_imgShopStaminaIcon.transform.position, out var rejection);
            PlayCannotBuy(rejection);
        }

        // 来源 ShopInteractionAdapter：点售罄格只播不可购买音效，不提交、不提示。售罄由界面逻辑判定（给出已售罄、不提交），
        // 所以先提交、再按结果选反馈。
        private void OnClickShelfSlot(MergeShelfSlot slot)
        {
            if (m_closing)
                return;

            m_data.BuyShelf(slot.Index, slot.Icon, out var rejection);
            if (rejection != MergeRejection.SoldOut)
                PlayPress(slot.BuyButton);
            PlayCannotBuy(rejection);
        }

        // 图片和信息按钮共用入口，按当前批次取被点击的棋子。
        private void OnClickShelfInfo(MergeShelfSlot slot)
        {
            if (m_closing)
                return;

            m_scrollShop.StopMovement();
            m_data.OpenDetail(m_data.View.ShelfSlots[slot.Index].Piece);
        }

        private partial void OnClickRefreshShelfBtn()
        {
            if (m_closing)
                return;

            PlayPress(m_btnRefreshShelf.transform);
            m_data.RefreshShelf(out var rejection);
            PlayCannotBuy(rejection);
        }

        // 钻石不足或点了售罄格时播不可购买音效；提示文字由界面逻辑给出（售罄格不提示）。
        private static void PlayCannotBuy(MergeRejection rejection)
        {
            if (rejection is MergeRejection.NotEnoughDiamond or MergeRejection.SoldOut)
                MergeSounds.PlayUI(MergeSounds.CannotBuy);
        }

        private partial void OnClickCloseShopBtn()
        {
            if (m_closing)
                return;

            MergeSounds.PlayUI(SOUND_CLOSE);
            PlayClose();
        }

        // 购买点击音效 1100037 加按下反馈。
        private void PlayPress(Transform button)
        {
            MergeSounds.PlayUI(MergeSounds.BuyClick);
            button.DOKill(complete: true);
            button.localScale = Vector3.one;
            DOTween.Sequence().SetTarget(button).SetLink(gameObject)
                .Append(button.DOScale(BUY_PRESS_SCALE, BUY_PRESS_SECONDS))
                .Append(button.DOScale(1f, BUY_RELEASE_SECONDS));
        }

        private void PlayOpen()
        {
            var title = (RectTransform)m_canvasGroupEnergyTitle.transform;
            float rest = title.anchoredPosition.y;
            var goods = (RectTransform)m_canvasGroupShopGoods.transform;
            title.anchoredPosition = new Vector2(title.anchoredPosition.x, rest + OPEN_NAME_START_Y);
            m_canvasGroupEnergyTitle.alpha = 0f;
            goods.anchoredPosition = new Vector2(OPEN_GOODS_FROM_X, goods.anchoredPosition.y);
            DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject)
                .Join(DOTween.Sequence()
                    .Append(title.DOAnchorPosY(rest + OPEN_NAME_MID_Y, OPEN_NAME_DROP_SECONDS))
                    .Append(title.DOAnchorPosY(rest, OPEN_NAME_SETTLE_SECONDS).SetEase(Ease.OutQuad)))
                .Join(m_canvasGroupEnergyTitle.DOFade(1f, OPEN_NAME_FADE_SECONDS))
                .Join(goods.DOAnchorPosX(0f, OPEN_GOODS_SECONDS).SetEase(Ease.OutQuad));
        }

        private void PlayClose()
        {
            m_closing = true;
            DOTween.Kill(rectTransform, complete: true);
            var goods = m_canvasGroupShopGoods.transform;
            var title = (RectTransform)m_canvasGroupEnergyTitle.transform;
            var sequence = DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject)
                .Join(title.DOAnchorPosY(title.anchoredPosition.y + CLOSE_NAME_RISE, CLOSE_SECONDS).SetEase(Ease.InQuad))
                .Insert(CLOSE_NAME_FADE_DELAY, m_canvasGroupEnergyTitle.DOFade(0f, CLOSE_NAME_FADE_SECONDS))
                .Insert(0f, goods.DOScale(CLOSE_GOODS_SCALE, CLOSE_GOODS_SECONDS))
                .Insert(0f, DOTween.Sequence()
                    .Append(m_canvasGroupShopGoods.DOFade(CLOSE_GOODS_DIM_ALPHA, CLOSE_GOODS_DIM_SECONDS))
                    .Append(m_canvasGroupShopGoods.DOFade(0f, CLOSE_GOODS_SECONDS - CLOSE_GOODS_DIM_SECONDS)));
            sequence.AppendInterval(Mathf.Max(0f, CLOSE_SECONDS - sequence.Duration())).OnComplete(Close);
        }

        protected override void OnDestroy()
        {
            m_data.Changed = null;
            m_data.Ticked = null;
            m_data.Shown?.Invoke(null);
        }
    }
}
