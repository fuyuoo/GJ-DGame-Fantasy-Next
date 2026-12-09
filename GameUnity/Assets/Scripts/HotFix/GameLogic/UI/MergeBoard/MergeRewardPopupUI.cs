using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>奖励弹窗要展示的一次奖励。</summary>
    internal sealed class MergeRewardPopupData
    {
        /// <summary>日历和「您已成功经营 N 天」里的天数。</summary>
        public int Day;
        /// <summary>图标资源地址和数量，资源与棋子都可以。</summary>
        public List<(string Icon, int Count)> Rewards = new();
        /// <summary>弹窗关掉之后调用一次：点了领取，或者被外部直接关闭。</summary>
        public Action Closed;
    }

    /// <summary>
    /// 奖励弹窗，按来源工程 UI_PopTodayReward 还原：展示一次获得的资源与棋子，点「领取」关闭。
    /// 全屏压暗底挡住下面的界面；入场和关闭动效用 DOTween。只负责展示，奖励在打开前已经结算。
    /// </summary>
    public sealed class MergeRewardPopupUI : UIWindow
    {
        private const string GROUP = "Design/Root/levelup_Group/";
        private const float GIFT_IN_SECONDS = 0.3f;
        private const float GIFT_HOLD_SECONDS = 0.25f;
        private const float GIFT_OPEN_SECONDS = 0.25f;
        private const float BANNER_SECONDS = 0.3f;
        private const float CONTENT_SECONDS = 0.25f;
        private const float CLOSE_SECONDS = 0.2f;

        private Button m_btnClaim;
        private Image m_imgMask;
        private RectTransform m_rectBanner;
        private RectTransform m_rectGiftClosed;
        private Image m_imgGiftOpen;
        private CanvasGroup m_content;
        private CanvasGroup m_window;
        private Text m_textCalendarDay;
        private Text m_textDay;
        private GameObject m_goRewardTemplate;
        private readonly List<Sprite> m_sprites = new();
        private MergeRewardPopupData m_data;
        private Sequence m_sequence;
        private bool m_closing;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void ScriptGenerator()
        {
            m_btnClaim = FindChildComponent<Button>(GROUP + "Btn_green1");
            m_imgMask = FindChildComponent<Image>("Design/maskBg");
            m_rectBanner = (RectTransform)FindChild(GROUP + "BigBg_trail4");
            m_rectGiftClosed = (RectTransform)FindChild("Design/Root/gift/BigBg_giftoff");
            m_imgGiftOpen = FindChildComponent<Image>("Design/Root/gift/BigBg_giftopen");
            m_textCalendarDay = FindChildComponent<Text>(GROUP + "BigBg_calendar2/day_text");
            m_textDay = FindChildComponent<Text>(GROUP + "TXT_2_1_72_8_0");
            m_goRewardTemplate = FindChild(GROUP + "ItemGrid/PopTodayRewardItem").gameObject;
            m_btnClaim.onClick.AddListener(PlayClose);
        }

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform);
            m_data = (MergeRewardPopupData)UserData;
            m_textCalendarDay.text = m_textDay.text = m_data.Day.ToString();
            foreach (var (icon, count) in m_data.Rewards)
            {
                var item = UnityEngine.Object.Instantiate(m_goRewardTemplate, m_goRewardTemplate.transform.parent).transform;
                item.name = "MergePopupReward";
                var sprite = GameModule.ResourceModule.LoadAsset<Sprite>(icon);
                m_sprites.Add(sprite);
                item.Find("Img_stamina5").GetComponent<Image>().sprite = sprite;
                item.Find("TXT_1_1_100_6_0").GetComponent<Text>().text = count.ToString();
            }
            m_goRewardTemplate.SetActive(false);
            PlayOpen();
        }

        /// <summary>
        /// 来源的入场顺序：压暗 → 礼盒出现 → 开盖 → 横幅从左滑入，日历、麦穗、标题、奖励和领取按钮出现。
        /// 横幅以外的内容在同一个节点下，整体淡入。
        /// </summary>
        private void PlayOpen()
        {
            m_window = gameObject.AddComponent<CanvasGroup>();
            var group = m_rectBanner.parent;
            m_content = group.gameObject.AddComponent<CanvasGroup>();
            m_content.alpha = 0f;
            // 入场播完之前不能点领取。
            m_content.interactable = false;
            var maskColor = m_imgMask.color;
            m_imgMask.color = new Color(maskColor.r, maskColor.g, maskColor.b, 0f);
            m_rectGiftClosed.localScale = Vector3.zero;
            m_imgGiftOpen.gameObject.SetActive(true);
            m_imgGiftOpen.color = new Color(1f, 1f, 1f, 0f);

            m_sequence = DOTween.Sequence().SetTarget(this).SetLink(gameObject)
                .Append(m_imgMask.DOFade(maskColor.a, GIFT_IN_SECONDS))
                .Join(m_rectGiftClosed.DOScale(1f, GIFT_IN_SECONDS).SetEase(Ease.OutBack))
                .AppendInterval(GIFT_HOLD_SECONDS)
                .Append(m_rectGiftClosed.GetComponent<Image>().DOFade(0f, GIFT_OPEN_SECONDS))
                .Join(m_imgGiftOpen.DOFade(1f, GIFT_OPEN_SECONDS))
                .Append(m_imgGiftOpen.DOFade(0f, BANNER_SECONDS))
                // 横幅在 Prefab 里停在屏幕左外，滑到中间。
                .Join(m_rectBanner.DOAnchorPosX(0f, BANNER_SECONDS).SetEase(Ease.OutCubic))
                .Join(m_content.DOFade(1f, CONTENT_SECONDS))
                .Join(group.DOScale(1f, CONTENT_SECONDS).From(0.9f).SetEase(Ease.OutBack))
                .OnComplete(() => m_content.interactable = true);
        }

        private void PlayClose()
        {
            if (m_closing)
                return;

            m_closing = true;
            m_sequence.Kill(complete: true);
            m_window.interactable = false;
            m_sequence = DOTween.Sequence().SetTarget(this).SetLink(gameObject)
                .Append(m_window.DOFade(0f, CLOSE_SECONDS))
                .OnComplete(Close);
        }

        protected override void OnDestroy()
        {
            m_sequence.Kill();
            foreach (var sprite in m_sprites)
                GameModule.ResourceModule.UnloadAsset(sprite);
            m_data.Closed?.Invoke();
        }
    }
}
