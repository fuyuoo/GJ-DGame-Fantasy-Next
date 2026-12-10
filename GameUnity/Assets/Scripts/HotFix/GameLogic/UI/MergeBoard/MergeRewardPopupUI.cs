using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>奖励弹窗要展示的一次奖励。</summary>
    internal sealed class MergeRewardPopupData
    {
        /// <summary>日历和「您已成功经营 N 天」里的天数。</summary>
        public int Day;
        /// <summary>要展示的奖励，资源与棋子都可以。</summary>
        public IReadOnlyList<RewardEntry> Rewards = Array.Empty<RewardEntry>();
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
        private CanvasGroup m_canvasGroupContent;
        private CanvasGroup m_canvasGroupWindow;
        private Text m_textCalendarDay;
        private Text m_textDay;
        private GameObject m_goRewardTemplate;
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
            m_textDay = FindChildComponent<Text>(GROUP + "DayText");
            m_goRewardTemplate = FindChild(GROUP + "ItemGrid/PopTodayRewardItem").gameObject;
            m_canvasGroupWindow = gameObject.GetComponent<CanvasGroup>();
            m_canvasGroupContent = FindChildComponent<CanvasGroup>("Design/Root/levelup_Group");
            m_btnClaim.onClick.AddListener(PlayClose);
        }

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, (RectTransform)rectTransform.Find("Design")); // #130 改为生成字段
            m_data = (MergeRewardPopupData)UserData;
            m_textCalendarDay.text = m_textDay.text = m_data.Day.ToString();
            var destroyToken = gameObject.GetCancellationTokenOnDestroy();
            foreach (var reward in m_data.Rewards)
            {
                var item = UnityEngine.Object.Instantiate(m_goRewardTemplate, m_goRewardTemplate.transform.parent).transform;
                item.name = "MergePopupReward";
                item.Find("RewardIcon").GetComponent<Image>()
                    .SetSprite(MergeIcons.Of(reward), cancellationToken: destroyToken);
                item.Find("RewardCount").GetComponent<Text>().text = reward.Count.ToString();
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
            var group = m_rectBanner.parent;
            m_canvasGroupContent.alpha = 0f;
            // 入场播完之前不能点领取。
            m_canvasGroupContent.interactable = false;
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
                .Join(m_canvasGroupContent.DOFade(1f, CONTENT_SECONDS))
                .Join(group.DOScale(1f, CONTENT_SECONDS).From(0.9f).SetEase(Ease.OutBack))
                .OnComplete(() => m_canvasGroupContent.interactable = true);
        }

        private void PlayClose()
        {
            if (m_closing)
                return;

            m_closing = true;
            m_sequence.Kill(complete: true);
            m_canvasGroupWindow.interactable = false;
            m_sequence = DOTween.Sequence().SetTarget(this).SetLink(gameObject)
                .Append(m_canvasGroupWindow.DOFade(0f, CLOSE_SECONDS))
                .OnComplete(Close);
        }

        protected override void OnDestroy()
        {
            m_sequence.Kill();
            m_data.Closed?.Invoke();
        }
    }
}
