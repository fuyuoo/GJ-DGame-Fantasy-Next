using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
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
        /// <summary>
        /// 点「领取」时调用一次，紧接着开始收起：参数是各奖励图标的世界坐标，与 <see cref="Rewards"/> 一一对应。
        /// 没点领取就被关掉时不调用。
        /// </summary>
        public Action<IReadOnlyList<Vector3>> Claimed;
        /// <summary>弹窗关掉之后调用一次：领取后收起播完，或者被外部直接关闭。</summary>
        public Action Closed;
    }

    /// <summary>
    /// 奖励弹窗，按来源工程 UI_PopTodayReward 还原：展示一次获得的资源与棋子，点「领取」收起后关闭。
    /// 全屏压暗挡住下面的界面；入场（礼盒、白光、横幅、麦穗、标题、烟花）与领取后的收起都由来源 Timeline 播放，
    /// Director 唤醒即播，曲线按路径驱动的节点保留来源名。只负责展示，奖励在打开前已经结算。
    /// 节点引用来自生成的 <c>MergeRewardPopupUI_Gen.g.cs</c>，奖励项见 <see cref="MergePopupReward"/>。
    /// </summary>
    public partial class MergeRewardPopupUI
    {
        /// <summary>Timeline 里入场那一组根轨道的名字（来源 fx_reward_group_Timeline）。</summary>
        private const string OPEN_GROUP = "open";

        /// <summary>Timeline 里领取后收起那一组根轨道的名字；平时静音，只在领取后单独建图播放。</summary>
        private const string CLOSE_GROUP = "touch-close";

        private MergeRewardPopupData m_data;
        private PlayableDirector m_director;
        private readonly List<MergePopupReward> m_rewards = new();
        /// <summary>
        /// 窗口关闭（<see cref="OnDestroy"/>）时取消：等入场、等收起都不再推进。
        /// 不用 destroy 令牌：<c>UIWindow.Destroy</c> 调完 <see cref="OnDestroy"/> 才 <c>Object.Destroy</c>，destroy 令牌要到帧末才触发，
        /// 期间 <see cref="CloseAfter"/> 还会推进；奖励项图标只用于显示，用 destroy 令牌即可。
        /// </summary>
        private readonly CancellationTokenSource m_lifetime = new();

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_data = (MergeRewardPopupData)UserData;
            m_director = m_goPopupDirector.GetComponent<PlayableDirector>();
            m_tmpCalendarDay.text = m_textPopupDay.text = m_data.Day.ToString();
            var destroyToken = gameObject.GetCancellationTokenOnDestroy();
            foreach (var reward in m_data.Rewards)
            {
                var item = CreateWidgetByPrefab<MergePopupReward>(m_itemPopupReward, m_itemPopupReward.transform.parent);
                item.gameObject.name = "MergePopupReward";
                item.Set(MergeIcons.Of(reward), reward.Count, destroyToken);
                m_rewards.Add(item);
            }
            m_itemPopupReward.SetActive(false);
            EnableClaimAfterOpen(m_lifetime.Token).Forget();
        }

        /// <summary>
        /// 领取：先强制重建奖励栏布局，按奖励顺序冻结各奖励图标的世界坐标交给 <see cref="MergeRewardPopupData.Claimed"/>（放行，奖励从这里飞出），
        /// 同一刻开始收起。收起会停 Director、重播 Timeline，所以坐标在它之前取。
        /// </summary>
        private partial void OnClickClaimRewardBtn()
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)m_itemPopupReward.transform.parent);
            m_data.Claimed?.Invoke(m_rewards.Select(item => item.IconPosition).ToArray());
            PlayClose();
        }

        /// <summary>
        /// Director 唤醒即播入场；<see cref="OPEN_GROUP"/> 组的动画轨道播完之前不能点领取。
        /// 之后的循环特效（约 90 秒）不等。
        /// </summary>
        private async UniTaskVoid EnableClaimAfterOpen(CancellationToken token)
        {
            m_btnClaimReward.interactable = false;
            double openEnd = OpenAnimationEnd((TimelineAsset)m_director.playableAsset);
            await UniTask.WaitUntil(() => m_director.time >= openEnd || m_director.state != PlayState.Playing,
                cancellationToken: token);
            m_btnClaimReward.interactable = true;
        }

        /// <summary>
        /// <see cref="OPEN_GROUP"/> 组下一层动画轨道片段的最晚结束时间（秒）。spec #135 Q14：入场只等动画轨道，
        /// 烟花等粒子轨道和约 90 秒的循环特效不等。缺 open 组属于资源错误，直接抛出。
        /// </summary>
        private static double OpenAnimationEnd(TimelineAsset timeline) => timeline.GetRootTracks()
            .Single(track => track.name == OPEN_GROUP).GetChildTracks().OfType<AnimationTrack>()
            .SelectMany(track => track.GetClips()).Max(clip => clip.end);

        /// <summary>轨道及其各层子轨道里所有片段的最晚结束时间（秒），没有片段为 0。spec #135 Q15：收起等整组播完。</summary>
        private static double LatestClipEnd(TrackAsset track) => track.GetClips().Select(clip => clip.end)
            .Concat(track.GetChildTracks().Select(LatestClipEnd)).DefaultIfEmpty(0).Max();

        /// <summary>
        /// 照来源：领取按钮不可点，停 Director，只让 <see cref="CLOSE_GROUP"/> 组生效、从 0 按不受 timeScale 影响的时间重播，
        /// 播到该组结束时关窗。静音开关在共享的 TimelineAsset 上，建图后在 finally 里还原，任何退出路径都不留下改动。
        /// 找不到该组、时长为 0 或建图抛异常时记错误日志并直接关窗，不重试。
        /// </summary>
        private void PlayClose()
        {
            m_btnClaimReward.interactable = false;
            var roots = ((TimelineAsset)m_director.playableAsset).GetRootTracks().ToArray();
            var close = roots.FirstOrDefault(track => track.name == CLOSE_GROUP);
            double closeEnd = close == null ? 0 : LatestClipEnd(close);
            if (closeEnd <= 0)
            {
                DLogger.Error($"奖励弹窗 Timeline 没有 {CLOSE_GROUP} 组或时长为 0，直接关闭");
                Close();
                return;
            }

            var muted = roots.Select(track => track.muted).ToArray();
            try
            {
                m_director.Stop();
                foreach (var track in roots)
                    track.muted = track != close;
                m_director.time = 0;
                m_director.timeUpdateMode = DirectorUpdateMode.UnscaledGameTime;
                m_director.extrapolationMode = DirectorWrapMode.Hold;
                m_director.RebuildGraph();
                m_director.Play();
            }
            catch (Exception exception)
            {
                DLogger.Error($"奖励弹窗 {CLOSE_GROUP} 播放失败，直接关闭：{exception}");
                Close();
                return;
            }
            finally
            {
                for (int i = 0; i < roots.Length; i++)
                    roots[i].muted = muted[i];
            }
            CloseAfter(closeEnd, m_lifetime.Token).Forget();
        }

        private async UniTaskVoid CloseAfter(double closeEnd, CancellationToken token)
        {
            await UniTask.WaitUntil(() => m_director.time >= closeEnd, PlayerLoopTiming.LastPostLateUpdate, token);
            m_director.Pause();
            Close();
        }

        protected override void OnDestroy()
        {
            m_lifetime.Cancel();
            m_lifetime.Dispose();
            m_director.Stop();
            m_data.Closed?.Invoke();
        }
    }
}
