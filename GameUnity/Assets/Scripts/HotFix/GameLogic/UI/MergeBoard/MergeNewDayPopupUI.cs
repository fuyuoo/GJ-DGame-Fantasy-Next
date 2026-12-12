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
        /// <summary>弹窗关掉时调用一次：Timeline 自然播完、点跳过，或者被外部直接关闭。</summary>
        public Action Finished;
        /// <summary>按音效 ID 请求播放过场音效。</summary>
        public Action<int> PlaySound = soundId => SoundConfigMgr.Instance.Play(soundId, DGame.AudioType.UISound);
    }

    /// <summary>
    /// 新一天弹窗，按来源工程 UI_PopNewDay 还原：日历显示旧天数、翻页露出新天数与「新的一天」，日历在原地淡出。
    /// 全部画面由来源 Timeline fx_newday_group_timeline 驱动（日历与文字曲线、翻页、压暗、Control 轨道粒子、跳过按钮的淡入淡出），
    /// 写完天数后从头播放，照来源按游戏时间、播完即停（约 2.83 秒），停下就关窗。
    /// 跳过按钮只在 Timeline 让它可见时可点，点了停止 Timeline，走与自然播完相同的关窗路径。
    /// 两个过场音效照来源在 Timeline 时间 0.6 与 1.833 秒请求播放；只在 Timeline 播放中推进，停止或关闭后不补播。
    /// 不静音任何轨道，共享的 TimelineAsset 不被修改。打断由棋盘页直接关窗。节点引用来自生成的 <c>MergeNewDayPopupUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeNewDayPopupUI
    {
        private const int TEXT_NEW_DAY = 51000152;
        private const int SOUND_CALENDAR_FLIP = 1100062;
        private const int SOUND_DAY_START = 1100063;
        // fx_newday_group_timeline：翻页开始与新日标题淡入完成的时间（照来源 UI_PopNewDay_Logic）。
        private const double CALENDAR_FLIP_TIME = 0.6d;
        private const double DAY_START_TIME = 1.833333333d;

        private MergeNewDayPopupData m_data;
        private PlayableDirector m_director;
        private bool m_calendarFlipPlayed;
        private bool m_dayStartPlayed;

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
            // 立即求值首帧：跳过按钮按曲线从透明开始，不露出 Prefab 上的默认不透明度。
            m_director.Evaluate();
        }

        protected override void OnUpdate()
        {
            if (m_director.state != PlayState.Playing)
                return;
            double time = m_director.time;
            if (!m_calendarFlipPlayed && time >= CALENDAR_FLIP_TIME)
            {
                m_calendarFlipPlayed = true;
                m_data.PlaySound(SOUND_CALENDAR_FLIP);
            }
            if (!m_dayStartPlayed && time >= DAY_START_TIME)
            {
                m_dayStartPlayed = true;
                m_data.PlaySound(SOUND_DAY_START);
            }
        }

        // 不透明度由 Timeline 曲线驱动（0.317–2.5 秒可见），透明时点击无效。
        private partial void OnClickSkipNewDayBtn()
        {
            if (m_btnSkipNewDay.targetGraphic.color.a > 0f)
                m_director.Stop();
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
