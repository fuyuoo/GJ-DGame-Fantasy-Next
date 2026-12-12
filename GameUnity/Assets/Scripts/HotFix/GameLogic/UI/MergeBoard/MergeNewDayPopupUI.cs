using System;
using UnityEngine.Playables;

namespace GameLogic
{
    /// <summary>新一天弹窗要显示的天数与结束回报。</summary>
    internal sealed class MergeNewDayPopupData
    {
        /// <summary>翻走的那一页（刚完成的一天）。</summary>
        public int OldDay;
        /// <summary>翻出来的新一天。</summary>
        public int NewDay;
        /// <summary>弹窗关掉时调用一次：Timeline 自然播完，或者被外部直接关闭。</summary>
        public Action Finished;
    }

    /// <summary>
    /// 新一天弹窗，按来源工程 UI_PopNewDay 还原：日历显示旧天数、翻页露出新天数与「新的一天」，日历在原地淡出。
    /// 全部画面由来源 Timeline fx_newday_group_timeline 驱动（日历与文字曲线、翻页、压暗、Control 轨道粒子），
    /// 写完天数后从头播放，照来源按游戏时间、播完即停（约 2.83 秒），停下就关窗。
    /// 不静音任何轨道，共享的 TimelineAsset 不被修改。跳过与打断由棋盘页直接关窗。节点引用来自生成的 <c>MergeNewDayPopupUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeNewDayPopupUI
    {
        private const int TEXT_NEW_DAY = 51000152;

        private MergeNewDayPopupData m_data;
        private PlayableDirector m_director;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_data = (MergeNewDayPopupData)UserData;
            m_tmpNewDayTitle.text = G.R(TEXT_NEW_DAY);
            m_tmpOldDay.text = m_data.OldDay.ToString();
            m_tmpNewDay.text = m_data.NewDay.ToString();
            m_director = m_goNewDayDirector.GetComponent<PlayableDirector>();
            m_director.stopped += OnTimelineStopped;
            m_director.time = 0;
            m_director.Play();
        }

        private void OnTimelineStopped(PlayableDirector director) => Close();

        // 加载中就被关掉时没有走过 OnCreate：不回报，由棋盘页在打开失败时回报。
        protected override void OnDestroy()
        {
            if (m_director == null)
                return;
            m_director.stopped -= OnTimelineStopped;
            m_director.Stop();
            m_data.Finished?.Invoke();
        }
    }
}
