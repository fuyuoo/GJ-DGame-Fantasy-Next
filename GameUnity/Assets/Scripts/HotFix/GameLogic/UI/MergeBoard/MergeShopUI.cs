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
        public MergeStaminaBuy Buy;
        public MergeShelfBuy BuyShelf;
        /// <summary>付费刷新货架。</summary>
        public MergeSubmit RefreshShelf;
        /// <summary>点货架格的“!”：打开这颗棋子的详情页（商城上下文）。</summary>
        public Action<int> OpenDetail;
        /// <summary>商城打开期间由商城设置：棋盘页每次整体重算后用新的显示参数调用；关闭时清空。</summary>
        public Action<MergeBoardViewData> Changed;
        /// <summary>商城打开期间由商城设置：逻辑时间走到新的一秒、只更新倒计时时调用；关闭时清空。</summary>
        public Action<MergeBoardViewData> Ticked;
        /// <summary>商城创建时用商城窗口调用、销毁时用 null 调用：棋盘页据此隐藏商店按钮、把顶栏排到商城之上。</summary>
        public Action<MergeShopUI> Shown;
    }

    /// <summary>
    /// 商城窗口，按来源工程 UI_Shop_Merge 的体力页还原（非全屏，底图盖满整屏，顶栏由棋盘页排在它之上）：标题、能量横幅和一个体力商品格，
    /// 以及货架区（取图说明 11.6 方案 A）：道具格只留标题横幅写刷新倒计时，6 个棋子格 <see cref="MergeShelfSlot"/>（“!”打开详情页）和“更换商品”按钮，
    /// 界面显示的经营日没到解锁日、或解锁后货架还没生成时整块隐藏；列表可纵向滚动。来源的页签栏、体力宝箱格、两个道具格不迁。
    /// 开关动效照来源片段 fx_ani_shop_open_500 / _close_500 与 fx_ani_shop_tab_open_500 / _close_500 用 DOTween 重做；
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
        private const int SOUND_BUY_CLICK = 1100037;
        private const int SOUND_CANNOT_BUY = 1100040;

        // 来源 fx_ani_shop_open_500（ShopPanel，0.433 秒）：标题从 y 162.7 经 109.8（0.1 秒）落到 90（0.333 秒）、0.267 秒淡入；
        // 两条分隔线 0.1 秒内从 0 放大并淡入。fx_ani_shop_tab_open_500（Viewport）：商品区 0.267 秒从 x −268 缓出滑到 0。
        private const float SHOP_NAME_Y = 90f;
        private const float OPEN_NAME_START_Y = 162.69995f;
        private const float OPEN_NAME_MID_Y = 109.83716f;
        private const float OPEN_NAME_DROP_SECONDS = 0.1f;
        private const float OPEN_NAME_SETTLE_SECONDS = 0.23333334f;
        private const float OPEN_NAME_FADE_SECONDS = 0.26666668f;
        private const float OPEN_LINE_SECONDS = 0.1f;
        private const float OPEN_GOODS_FROM_X = -268f;
        private const float OPEN_GOODS_SECONDS = 0.26666668f;
        // 来源 fx_ani_shop_close_500（0.3 秒，播完移除页面）：标题升到 y 129，0.067–0.267 秒淡出；分隔线 0.033–0.267 秒淡出。
        // fx_ani_shop_tab_close_500（0.233 秒）：商品区缩到 0.9，透明度 0.1 秒到 0.2、0.233 秒到 0。
        private const float CLOSE_SECONDS = 0.3f;
        private const float CLOSE_NAME_TO_Y = 129f;
        private const float CLOSE_NAME_FADE_DELAY = 0.06666667f;
        private const float CLOSE_NAME_FADE_SECONDS = 0.2f;
        private const float CLOSE_LINE_FADE_DELAY = 0.033333335f;
        private const float CLOSE_LINE_FADE_SECONDS = 0.23333333f;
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
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_destroyToken = gameObject.GetCancellationTokenOnDestroy();
            m_slots = new[] { m_itemShelfSlot1, m_itemShelfSlot2, m_itemShelfSlot3, m_itemShelfSlot4, m_itemShelfSlot5,
                m_itemShelfSlot6 }.Select((node, index) =>
            {
                var slot = CreateWidget<MergeShelfSlot>(node);
                slot.Init(index, OnClickShelfSlot, OnClickShelfInfo);
                return slot;
            }).ToArray();
            m_data = (MergeShopData)UserData;
            m_data.Changed = Show;
            m_data.Ticked = ShowCountdown;
            Show(m_data.View);
            m_data.Shown?.Invoke(this);
            PlayOpen();
        }

        // 来源 ShopViewAdapter：免费时按钮写“免费”、隐藏钻石图；有价写当前价；数量大于 1 才显示数量。
        // 货架区（道具格横幅与货架块）随解锁一起显隐。
        private void Show(MergeBoardViewData data)
        {
            m_data.View = data;
            m_textShopStaminaAmount.gameObject.SetActive(data.StaminaPerPurchase > 1);
            m_textShopStaminaAmount.text = data.StaminaPerPurchase.ToString();
            m_textShopStaminaPrice.text = data.StaminaFree ? G.R(TEXT_FREE) : data.StaminaPrice.ToString();
            m_imgShopStaminaDiamond.gameObject.SetActive(!data.StaminaFree);

            m_goShelfCountdown.SetActive(data.ShelfShown);
            m_goShelf.SetActive(data.ShelfShown);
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

        // 来源 ShopInteractionAdapter：点“!”打开这一格棋子的详情页，详情页叠在商城之上。
        private void OnClickShelfInfo(MergeShelfSlot slot)
        {
            if (!m_closing)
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
                SoundConfigMgr.Instance.Play(SOUND_CANNOT_BUY, DGame.AudioType.UISound);
        }

        private partial void OnClickCloseShopBtn()
        {
            if (m_closing)
                return;

            SoundConfigMgr.Instance.Play(SOUND_CLOSE, DGame.AudioType.UISound);
            PlayClose();
        }

        // 购买点击音效 1100037 加按下反馈。
        private void PlayPress(Transform button)
        {
            SoundConfigMgr.Instance.Play(SOUND_BUY_CLICK, DGame.AudioType.UISound);
            button.DOKill(complete: true);
            button.localScale = Vector3.one;
            DOTween.Sequence().SetTarget(button).SetLink(gameObject)
                .Append(button.DOScale(BUY_PRESS_SCALE, BUY_PRESS_SECONDS))
                .Append(button.DOScale(1f, BUY_RELEASE_SECONDS));
        }

        private void PlayOpen()
        {
            var name = (RectTransform)m_canvasGroupShopName.transform;
            var goods = (RectTransform)m_canvasGroupShopGoods.transform;
            name.anchoredPosition = new Vector2(name.anchoredPosition.x, OPEN_NAME_START_Y);
            m_canvasGroupShopName.alpha = 0f;
            goods.anchoredPosition = new Vector2(OPEN_GOODS_FROM_X, goods.anchoredPosition.y);
            var sequence = DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject)
                .Join(DOTween.Sequence()
                    .Append(name.DOAnchorPosY(OPEN_NAME_MID_Y, OPEN_NAME_DROP_SECONDS))
                    .Append(name.DOAnchorPosY(SHOP_NAME_Y, OPEN_NAME_SETTLE_SECONDS).SetEase(Ease.OutQuad)))
                .Join(m_canvasGroupShopName.DOFade(1f, OPEN_NAME_FADE_SECONDS))
                .Join(goods.DOAnchorPosX(0f, OPEN_GOODS_SECONDS).SetEase(Ease.OutQuad));
            foreach (var line in new[] { m_imgShopLineRight, m_imgShopLineLeft })
            {
                var scale = line.rectTransform.localScale;
                line.rectTransform.localScale = Vector3.zero;
                line.color = new Color(line.color.r, line.color.g, line.color.b, 0f);
                sequence.Join(line.rectTransform.DOScale(scale, OPEN_LINE_SECONDS)).Join(line.DOFade(1f, OPEN_LINE_SECONDS));
            }
        }

        private void PlayClose()
        {
            m_closing = true;
            DOTween.Kill(rectTransform, complete: true);
            var goods = m_canvasGroupShopGoods.transform;
            var sequence = DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject)
                .Join(((RectTransform)m_canvasGroupShopName.transform).DOAnchorPosY(CLOSE_NAME_TO_Y, CLOSE_SECONDS)
                    .SetEase(Ease.InQuad))
                .Insert(CLOSE_NAME_FADE_DELAY, m_canvasGroupShopName.DOFade(0f, CLOSE_NAME_FADE_SECONDS))
                .Insert(CLOSE_LINE_FADE_DELAY, m_imgShopLineRight.DOFade(0f, CLOSE_LINE_FADE_SECONDS))
                .Insert(CLOSE_LINE_FADE_DELAY, m_imgShopLineLeft.DOFade(0f, CLOSE_LINE_FADE_SECONDS))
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
