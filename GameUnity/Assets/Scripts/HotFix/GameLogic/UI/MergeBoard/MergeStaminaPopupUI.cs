using System;
using DG.Tweening;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>提交一次买体力：先把体力图标的起飞点登记给表现层再提交，返回是否被接受，被拒时给出原因。</summary>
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
    /// 体力不足弹窗，按来源工程 UI_Energy_Recharge 还原：玩家点手动发射器因体力不足被拒时由棋盘页打开，可直接买一份体力。
    /// 两个吉祥物 Spine（身体在面板后、爪子在面板前）唤醒即播 idle；体力主视觉是静态图叠粒子光效。
    /// 开关动效照来源片段 fx_shop_energy_open / _close 与 fx_blackpage_close 用 DOTween 重做，开关不播音效（来源不播）。
    /// 点购买先播 1100037 再提交：接受就关窗，体力从吉祥物身体节点飞向顶栏（表现层负责）；钻石不足播 1100040、不关窗；
    /// 提示文字由棋盘页界面逻辑给出。显示参数由棋盘页给，切后台不关，快照恢复与关闭棋盘页时由棋盘页关掉。
    /// 节点引用来自生成的 <c>MergeStaminaPopupUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeStaminaPopupUI
    {
        private const int SOUND_BUY_CLICK = 1100037;
        private const int SOUND_CANNOT_BUY = 1100040;

        // 来源 fx_shop_energy_open：面板与两个 Spine 从 0 放大，0.2 秒到 (0.95, 1.05)，0.267 秒回到 1；关闭按钮 0.117 秒淡入。
        private const float OPEN_OVERSHOOT_SECONDS = 0.2f;
        private const float OPEN_SETTLE_SECONDS = 0.06666668f;
        private const float OPEN_CLOSE_BUTTON_SECONDS = 0.11666667f;
        private static readonly Vector3 s_openOvershoot = new(0.95f, 1.05f, 1f);
        // 来源 fx_shop_energy_close 与 fx_blackpage_close：0.167 秒内缩到 0、关闭按钮与身体淡出、压暗淡出，播完移除。
        private const float CLOSE_SECONDS = 0.16666667f;

        private MergeStaminaPopupData m_data;
        private bool m_closing;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_data = (MergeStaminaPopupData)UserData;
            m_data.Changed = Show;
            Show(m_data.View);
            PlayOpen();
        }

        private void Show(MergeBoardViewData data)
        {
            m_textStaminaRecovery.text = data.StaminaRecovery;
            m_textStaminaAmount.text = $"+{data.StaminaPerPurchase}";
            // 来源 UI_Energy_Recharge_Logic：免费时只显示“免费”；划线原价一排只在有原价时显示。
            m_textStaminaFree.gameObject.SetActive(data.StaminaFree);
            m_textStaminaPrice.gameObject.SetActive(!data.StaminaFree);
            m_imgStaminaPriceDiamond.gameObject.SetActive(!data.StaminaFree);
            m_textStaminaPrice.text = data.StaminaPrice.ToString();
            bool original = data.StaminaOriginalPrice >= 0;
            m_textStaminaOriginalPrice.gameObject.SetActive(original);
            m_imgStaminaOriginalDiamond.gameObject.SetActive(original);
            m_imgStaminaStrike.gameObject.SetActive(original);
            m_textStaminaOriginalPrice.text = data.StaminaOriginalPrice.ToString();
        }

        private partial void OnClickBuyStaminaBtn()
        {
            if (m_closing)
                return;

            SoundConfigMgr.Instance.Play(SOUND_BUY_CLICK, DGame.AudioType.UISound);
            if (m_data.Buy(m_goStaminaMascotBody.transform.position, out var rejection))
                PlayClose();
            else if (rejection == MergeRejection.NotEnoughDiamond)
                SoundConfigMgr.Instance.Play(SOUND_CANNOT_BUY, DGame.AudioType.UISound);
        }

        private partial void OnClickCloseStaminaPopupBtn()
        {
            if (!m_closing)
                PlayClose();
        }

        private void PlayOpen()
        {
            var sequence = DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject);
            foreach (var target in Scaled())
            {
                target.localScale = new Vector3(0f, 0f, 1f);
                sequence.Join(DOTween.Sequence()
                    .Append(target.DOScale(s_openOvershoot, OPEN_OVERSHOOT_SECONDS))
                    .Append(target.DOScale(Vector3.one, OPEN_SETTLE_SECONDS)));
            }
            var close = m_btnCloseStaminaPopup.image;
            close.color = new Color(close.color.r, close.color.g, close.color.b, 0f);
            sequence.Join(close.DOFade(1f, OPEN_CLOSE_BUTTON_SECONDS));
        }

        private void PlayClose()
        {
            m_closing = true;
            DOTween.Kill(rectTransform, complete: true);
            var sequence = DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject);
            foreach (var target in Scaled())
                sequence.Join(target.DOScale(new Vector3(0f, 0f, 1f), CLOSE_SECONDS));
            sequence.Join(m_btnCloseStaminaPopup.image.DOFade(0f, CLOSE_SECONDS))
                .Join(m_goStaminaMascotBody.GetComponent<Graphic>().DOFade(0f, CLOSE_SECONDS))
                .Join(m_goStaminaBlackPage.GetComponentInChildren<Image>().DOFade(0f, CLOSE_SECONDS))
                .OnComplete(Close);
        }

        private Transform[] Scaled() => new[]
        {
            m_rectStaminaPanel, m_goStaminaMascotBody.transform, m_goStaminaMascotPaw.transform
        };

        protected override void OnDestroy() => m_data.Changed = null;
    }
}
