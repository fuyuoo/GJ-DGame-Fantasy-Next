using System;
using DG.Tweening;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>提交一次买体力，体力图标的起飞点随这次提交交给表现层；返回是否被接受，被拒时给出原因。</summary>
    internal delegate bool MergeStaminaBuy(Vector3 origin, out MergeRejection rejection);

    /// <summary>棋盘页打开体力不足弹窗时给的东西。</summary>
    internal sealed class MergeStaminaPopupData
    {
        /// <summary>棋盘页最近一次的显示参数，弹窗只用其中的体力商品字段。</summary>
        public MergeBoardViewData View;
        public MergeStaminaBuy Buy;
        /// <summary>弹窗打开期间由弹窗设置：棋盘页每次整体重算后用新的显示参数调用；关闭时清空。</summary>
        public Action<MergeBoardViewData> Changed;
    }

    /// <summary>
    /// 体力不足弹窗，玩家点手动发射器因体力不足被拒时由棋盘页打开，可直接买一份体力。
    /// 主图为三枚闪电叠粒子光效，前景闪电中心同时作为奖励飞行起点。
    /// 开关动效照来源片段 fx_shop_energy_open / _close 与 fx_blackpage_close 用 DOTween 重做，开关不播音效（来源不播）。
    /// 点购买先播 1100037 再提交：接受就关窗，体力从闪电主图飞向顶栏（表现层负责）；钻石不足播 1100040、不关窗；
    /// 提示文字由棋盘页界面逻辑给出。显示参数由棋盘页给，切后台不关，快照恢复与关闭棋盘页时由棋盘页关掉。
    /// 节点引用来自生成的 <c>MergeStaminaPopupUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeStaminaPopupUI
    {
        // 来源 fx_shop_energy_open：面板从 0 放大，0.2 秒到 (0.95, 1.05)，0.267 秒回到 1；关闭按钮 0.117 秒淡入。
        private const float OPEN_OVERSHOOT_SECONDS = 0.2f;
        private const float OPEN_SETTLE_SECONDS = 0.06666668f;
        private const float OPEN_CLOSE_BUTTON_SECONDS = 0.11666667f;
        private static readonly Vector3 s_openOvershoot = new(0.95f, 1.05f, 1f);
        // 来源 fx_shop_energy_close 与 fx_blackpage_close：0.167 秒内缩到 0、关闭按钮淡出、压暗淡出，播完移除。
        private const float CLOSE_SECONDS = 0.16666667f;

        private MergeStaminaPopupData m_data;
        private bool m_closing;
        private float m_coverAlpha;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            // 遮罩只拦射线，方向键只能在两个按钮之间移动。
            m_btnBuyStamina.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit, selectOnUp = m_btnCloseStaminaPopup, selectOnRight = m_btnCloseStaminaPopup
            };
            m_btnCloseStaminaPopup.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit, selectOnDown = m_btnBuyStamina, selectOnLeft = m_btnBuyStamina
            };
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_coverAlpha = m_canvasGroupStaminaBlackPage.alpha;
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnApplicationPause);
        }

        protected override void OnRefresh()
        {
            // GM 棋盘可以盖在在线棋盘之上。复用时，报价、刷新和购买都归本次开窗的棋盘。
            EventSystem.current.SetSelectedGameObject(null);
            if (m_data != null)
            {
                m_data.Changed = null;
                DOTween.Kill(rectTransform);
                m_closing = false;
                m_canvasGroupStaminaBlackPage.alpha = m_coverAlpha;
            }
            m_data = (MergeStaminaPopupData)UserData;
            m_data.Changed = Show;
            m_textStaminaTitle.text = G.R(m_textStaminaTitle.GetComponent<UITextIDBinder>().TextID);
            Show(m_data.View);
            PlayOpen();
        }

        private void Show(MergeBoardViewData data)
        {
            if (m_closing)
                return;

            m_textStaminaRecovery.text = data.StaminaRecovery;
            m_textStaminaAmount.text = $"+{data.StaminaPerPurchase}";
            m_textStaminaFree.gameObject.SetActive(data.StaminaFree);
            if (data.StaminaFree)
                m_textStaminaFree.text = G.R(m_textStaminaFree.GetComponent<UITextIDBinder>().TextID);
            else
                m_textStaminaFree.text = string.Empty;

            ShowPrice(m_textStaminaPrice, m_imgStaminaPriceDiamond, data.StaminaFree ? -1 : data.StaminaPrice);
            float width = ShowPrice(m_textStaminaOriginalPrice, m_imgStaminaOriginalDiamond, data.StaminaOriginalPrice);
            m_imgStaminaStrike.gameObject.SetActive(width > 0);
            m_imgStaminaStrike.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        }

        // 以图标和实际数字宽度一起居中，长价在预留的文本框内缩字号。
        private static float ShowPrice(Text label, Image diamond, int price)
        {
            bool visible = price >= 0;
            label.gameObject.SetActive(visible);
            diamond.gameObject.SetActive(visible);
            label.text = visible ? price.ToString() : string.Empty;
            if (!visible)
                return 0;

            var icon = diamond.rectTransform;
            float digits = Mathf.Min(label.preferredWidth, label.rectTransform.rect.width);
            icon.anchoredPosition = new Vector2(digits / 2, icon.anchoredPosition.y);
            return digits + icon.rect.width;
        }

        private partial void OnClickBuyStaminaBtn()
        {
            if (m_closing)
                return;

            MergeSounds.PlayUI(MergeSounds.BuyClick);
            // 提交会同步刷新棋盘，收起时保留本次报价，避免免费领取后闪出下一档钻石价。
            m_closing = true;
            if (m_data.Buy(m_imgStaminaBolt.transform.position, out var rejection))
            {
                PlayClose();
                return;
            }

            m_closing = false;
            Show(m_data.View);
            if (rejection == MergeRejection.NotEnoughDiamond)
                MergeSounds.PlayUI(MergeSounds.CannotBuy);
        }

        private partial void OnClickCloseStaminaPopupBtn()
        {
            if (m_closing)
                return;

            m_closing = true;
            PlayClose();
        }

        private void PlayOpen()
        {
            var sequence = DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject);
            m_rectStaminaPanel.localScale = new Vector3(0f, 0f, 1f);
            sequence.Append(m_rectStaminaPanel.DOScale(s_openOvershoot, OPEN_OVERSHOOT_SECONDS))
                .Append(m_rectStaminaPanel.DOScale(Vector3.one, OPEN_SETTLE_SECONDS));
            var close = m_btnCloseStaminaPopup.image;
            close.color = new Color(close.color.r, close.color.g, close.color.b, 0f);
            sequence.Insert(0f, close.DOFade(1f, OPEN_CLOSE_BUTTON_SECONDS));
        }

        private void PlayClose()
        {
            DOTween.Kill(rectTransform, complete: true);
            var sequence = DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject);
            sequence.Append(m_rectStaminaPanel.DOScale(new Vector3(0f, 0f, 1f), CLOSE_SECONDS));
            sequence.Join(m_btnCloseStaminaPopup.image.DOFade(0f, CLOSE_SECONDS))
                .Join(m_canvasGroupStaminaBlackPage.DOFade(0f, CLOSE_SECONDS))
                .OnComplete(Close);
        }

        // 切后台时只完成当前开关动效。开窗保留报价，已购买的收起动效完成后立即关窗。
        private void OnApplicationPause(bool paused)
        {
            if (paused)
                DOTween.Complete(rectTransform);
        }

        protected override void OnDestroy()
        {
            DGame.Utility.UnityUtil.RemoveOnApplicationPauseListener(OnApplicationPause);
            if (m_data != null)
                m_data.Changed = null;
            if (m_btnBuyStamina == null)
                return;
            m_btnBuyStamina.onClick.RemoveListener(OnClickBuyStaminaBtn);
            m_btnCloseStaminaPopup.onClick.RemoveListener(OnClickCloseStaminaPopupBtn);
        }
    }
}
