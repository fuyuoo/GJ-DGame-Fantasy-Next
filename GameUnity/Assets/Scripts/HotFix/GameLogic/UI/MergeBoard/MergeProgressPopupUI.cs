using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    /// <summary>棋盘页打开进度弹窗时给的东西。</summary>
    internal sealed class MergeProgressPopupData
    {
        /// <summary>棋盘页最近一次的进度弹窗显示参数。</summary>
        public MergeProgressPopupViewData View;
        /// <summary>弹窗打开期间由弹窗设置：棋盘页每次整体重算后用新的显示参数调用；关闭时清空。</summary>
        public Action<MergeProgressPopupViewData> Changed;
        /// <summary>点棋子奖励的详情小按钮：以棋子 ID 打开合成链详情页（经营日奖励上下文）。</summary>
        public Action<int> OpenDetail;
        public Action OpenAlbum;
    }

    /// <summary>
    /// 进度弹窗，按来源工程 UI_PopTodayProgress 还原：第几天、今日目标、目标说明、x/y 进度条、日奖励列表与礼包按钮（切换奖励区，默认展开）。
    /// 只读，不提交指令；显示参数由棋盘页给，今日进度变化时跟着刷新，全部完成后隐藏目标说明、奖励区和礼包按钮。
    /// 开关照来源播迁入的 Legacy 片段：打开 Root 的 Recorded_2；关闭 Root 的 Recorded_3 与整页透明度 fx_ani_yjcl_close 同时播，都播完才移除；
    /// 奖励区展开 Recorded_5、收起 Recorded_6 后隐藏。音效打开 1100046、关闭 1100044（来源 DefaultOperatingDayProgressPageHost）。
    /// 切后台不关；快照恢复与关闭棋盘页时由棋盘页直接关掉。节点引用来自生成的 <c>MergeProgressPopupUI_Gen.g.cs</c>，奖励项见 <see cref="MergeProgressReward"/>。
    /// 棋子奖励的详情小按钮打开的详情页叠在弹窗之上，关掉回到弹窗；详情页里点“前往商城”时棋盘页把弹窗一并关掉。
    /// </summary>
    public partial class MergeProgressPopupUI
    {
        private const string OPEN = "Recorded_2";
        private const string CLOSE = "Recorded_3";
        private const string REWARDS_OPEN = "Recorded_5";
        private const string REWARDS_CLOSE = "Recorded_6";
        private const string PAGE_CLOSE = "fx_ani_yjcl_close";
        // 来源 UI_PopTodayProgress_Logic：奖励不超过 2 条用紧凑高度 262，否则 441；只有 1 条时少一列宽，右边缘不变。
        private const int COMPACT_REWARD_COUNT = 2;
        private const float COMPACT_REWARDS_HEIGHT = 262f;
        private const float EXPANDED_REWARDS_HEIGHT = 441f;

        private MergeProgressPopupData m_data;
        private Animation m_rootAnimation;
        private Animation m_rewardsAnimation;
        private Animation m_pageAnimation;
        private readonly List<MergeProgressReward> m_rewards = new();
        private IReadOnlyList<RewardEntry> m_shownRewards;
        // Prefab 上两列奖励框的宽度。
        private float m_fullRewardsWidth;
        private bool m_rewardsExpanded = true;
        private bool m_closing;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_data = (MergeProgressPopupData)UserData;
            m_btnStarAlbum.gameObject.SetActive(m_data.OpenAlbum != null);
            m_textStarAlbum.text = G.R(StarScheduleUI.TEXT_ALBUM);
            m_rootAnimation = m_goProgressPopupRoot.GetComponent<Animation>();
            m_rewardsAnimation = m_rectProgressRewards.GetComponent<Animation>();
            m_pageAnimation = gameObject.GetComponent<Animation>();
            // 片段播完停在末帧：开窗后各节点保持完全显示，关窗时等末帧再移除。
            foreach (var animation in new[] { m_rootAnimation, m_rewardsAnimation, m_pageAnimation })
                foreach (AnimationState state in animation)
                    state.wrapMode = WrapMode.ClampForever;
            m_fullRewardsWidth = m_rectProgressRewards.rect.width;
            m_itemProgressReward.SetActive(false);
            m_data.Changed = Show;
            Show(m_data.View);
            MergeSounds.PlayUI(MergeSounds.PopupOpen);
            m_rootAnimation.Play(OPEN);
            m_rootAnimation.Sample();
        }

        private void Show(MergeProgressPopupViewData view)
        {
            m_tmpProgressDay.text = view.Day.ToString();
            m_textProgressPopup.text = $"{view.Done}/{view.Total}";
            m_sliderProgressPopup.maxValue = view.Total;
            m_sliderProgressPopup.value = view.Done;
            m_textProgressGoal.gameObject.SetActive(view.ShowsReward);
            m_btnProgressPopupGift.gameObject.SetActive(view.ShowsReward);
            if (!view.ShowsReward)
                m_rectProgressRewards.gameObject.SetActive(false);
            if (!ReferenceEquals(view.Rewards, m_shownRewards))
                ShowRewards(view.Rewards);
        }

        private void ShowRewards(IReadOnlyList<RewardEntry> rewards)
        {
            m_shownRewards = rewards;
            AdjustItemNum(m_rewards, rewards.Count, m_gridProgressReward.transform, m_itemProgressReward);
            var token = gameObject.GetCancellationTokenOnDestroy();
            for (int i = 0; i < rewards.Count; i++)
            {
                m_rewards[i].gameObject.name = "MergeProgressReward";
                m_rewards[i].Set(rewards[i], m_data.OpenDetail, token);
            }

            float column = m_gridProgressReward.cellSize.x + m_gridProgressReward.spacing.x;
            float rightEdge = m_rectProgressRewards.offsetMax.x;
            m_rectProgressRewards.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                rewards.Count == 1 ? m_fullRewardsWidth - column : m_fullRewardsWidth);
            m_rectProgressRewards.anchoredPosition += Vector2.right * (rightEdge - m_rectProgressRewards.offsetMax.x);
            m_rectProgressRewards.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                rewards.Count <= COMPACT_REWARD_COUNT ? COMPACT_REWARDS_HEIGHT : EXPANDED_REWARDS_HEIGHT);
        }

        // 礼包按钮切换奖励区：展开先显示再播展开片段，收起播完收起片段后隐藏（中途又展开则不隐藏）。
        private partial void OnClickProgressPopupGiftBtn()
        {
            if (m_closing)
                return;

            m_rewardsExpanded = !m_rewardsExpanded;
            if (m_rewardsExpanded)
            {
                m_rectProgressRewards.gameObject.SetActive(true);
                m_rewardsAnimation.Play(REWARDS_OPEN);
                return;
            }
            m_rewardsAnimation.Play(REWARDS_CLOSE);
            HideRewardsAfterClose(gameObject.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid HideRewardsAfterClose(CancellationToken token)
        {
            await UniTask.WaitUntil(() => !m_rewardsAnimation.IsPlaying(REWARDS_CLOSE) || Ended(m_rewardsAnimation, REWARDS_CLOSE),
                cancellationToken: token);
            if (!m_rewardsExpanded)
                m_rectProgressRewards.gameObject.SetActive(false);
        }

        // 照来源：先停奖励区未播完的片段，Root 关闭与整页淡出同时播，两段都到末帧后移除。
        private partial void OnClickStarAlbumBtn()
        {
            var open = m_data.OpenAlbum;
            Close();
            open?.Invoke();
        }

        private partial void OnClickCloseProgressPopupBtn()
        {
            if (m_closing)
                return;

            m_closing = true;
            MergeSounds.PlayUI(MergeSounds.PopupClose);
            m_rewardsAnimation.Stop();
            m_rootAnimation.Play(CLOSE);
            m_pageAnimation.Play(PAGE_CLOSE);
            CloseAfterAnimations(gameObject.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid CloseAfterAnimations(CancellationToken token)
        {
            await UniTask.WaitUntil(() => Ended(m_rootAnimation, CLOSE) && Ended(m_pageAnimation, PAGE_CLOSE),
                cancellationToken: token);
            Close();
        }

        private static bool Ended(Animation animation, string clip) => animation[clip].time >= animation[clip].length;

        protected override void OnDestroy() => m_data.Changed = null;
    }
}
