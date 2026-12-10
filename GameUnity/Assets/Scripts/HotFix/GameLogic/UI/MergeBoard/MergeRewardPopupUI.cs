using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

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
    /// 全屏压暗挡住下面的界面；入场（礼盒、白光、横幅、麦穗、标题、烟花）由来源 Timeline 播放，Director 唤醒即播，
    /// 曲线按路径驱动的节点保留来源名。只负责展示，奖励在打开前已经结算。
    /// 节点引用来自生成的 <c>MergeRewardPopupUI_Gen.g.cs</c>，奖励项见 <see cref="MergePopupReward"/>。
    /// </summary>
    public partial class MergeRewardPopupUI
    {
        /// <summary>Timeline 里入场那一组根轨道的名字（来源 fx_reward_group_Timeline）。</summary>
        private const string OPEN_GROUP = "open";

        private const float CLOSE_SECONDS = 0.2f;

        private CanvasGroup m_canvasGroupWindow;
        private MergeRewardPopupData m_data;
        private Sequence m_sequence;
        private bool m_closing;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            m_canvasGroupWindow = gameObject.GetComponent<CanvasGroup>();
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_data = (MergeRewardPopupData)UserData;
            m_textCalendarDay.text = m_textPopupDay.text = m_data.Day.ToString();
            var destroyToken = gameObject.GetCancellationTokenOnDestroy();
            foreach (var reward in m_data.Rewards)
            {
                var item = CreateWidgetByPrefab<MergePopupReward>(m_itemPopupReward, m_itemPopupReward.transform.parent);
                item.gameObject.name = "MergePopupReward";
                item.Set(MergeIcons.Of(reward), reward.Count, destroyToken);
            }
            m_itemPopupReward.SetActive(false);
            EnableClaimAfterOpen(destroyToken).Forget();
        }

        private partial void OnClickClaimRewardBtn() => PlayClose();

        /// <summary>
        /// Director 唤醒即播入场；<see cref="OPEN_GROUP"/> 组的动画轨道播完之前不能点领取。
        /// 之后的循环特效（约 90 秒）不等。
        /// </summary>
        private async UniTaskVoid EnableClaimAfterOpen(CancellationToken token)
        {
            m_btnClaimReward.interactable = false;
            var director = m_goPopupDirector.GetComponent<PlayableDirector>();
            double openEnd = OpenEnd((TimelineAsset)director.playableAsset);
            await UniTask.WaitUntil(() => director.time >= openEnd || director.state != PlayState.Playing,
                cancellationToken: token);
            m_btnClaimReward.interactable = true;
        }

        /// <summary><see cref="OPEN_GROUP"/> 组里动画轨道片段的最晚结束时间（秒）。</summary>
        private static double OpenEnd(TimelineAsset timeline) => timeline.GetRootTracks()
            .Single(track => track.name == OPEN_GROUP).GetChildTracks().OfType<AnimationTrack>()
            .SelectMany(track => track.GetClips()).Max(clip => clip.end);

        /// <summary>整窗淡出后关窗（#142 换成来源 Timeline 的 touch-close）。</summary>
        private void PlayClose()
        {
            if (m_closing)
                return;

            m_closing = true;
            m_canvasGroupWindow.interactable = false;
            m_sequence = DOTween.Sequence().SetTarget(this).SetLink(gameObject)
                .Append(m_canvasGroupWindow.DOFade(0f, CLOSE_SECONDS))
                .OnComplete(Close);
        }

        protected override void OnDestroy()
        {
            m_sequence?.Kill();
            m_data.Closed?.Invoke();
        }
    }
}
