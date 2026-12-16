using System;
using System.Threading;
using GameProto;
using UnityEngine;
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
        public MergeScheduleConfig Schedule;
        public bool PreviewOrders;
        public int OrderCount;
        /// <summary>结束回报，经 <see cref="Report"/> 只调一次：Timeline 自然播完、点跳过、播放出错或打开失败。</summary>
        public Action Finished;
        /// <summary>棋盘页的取消令牌：取消（跳到终态）后关窗不回报。</summary>
        public CancellationToken Token;
        /// <summary>按音效 ID 请求播放过场音效（测试接缝：用例替换它来卡音效时刻）。</summary>
        public Action<int> PlaySound = MergeSounds.PlayUI;

        private bool m_reported;

        /// <summary>回报结束：只回报一次，已取消时不回报。关窗与打开失败两条路径都调它。</summary>
        public void Report()
        {
            if (m_reported || Token.IsCancellationRequested)
                return;
            m_reported = true;
            Finished?.Invoke();
        }
    }

    /// <summary>
    /// 日程换日时展示次日活动和对白，普通换日保留日历。
    /// 沿用来源 Timeline fx_newday_group_timeline 的压暗、粒子、音效时机与跳过按钮，
    /// 写完天数后从头播放，照来源按游戏时间、播完即停（约 2.83 秒），停下就关窗。
    /// 跳过按钮只在 Timeline 让它可见时可点，点了停止 Timeline，走与自然播完相同的关窗路径。
    /// 两个过场音效照来源在 Timeline 时间 0.6 与 1.833 秒请求播放；只在 Timeline 播放中推进，停止或关闭后不补播。
    /// 不静音任何轨道，共享的 TimelineAsset 不被修改。打断由棋盘页直接关窗。Timeline 没起播或 OnCreate 中途出错时由框架关窗，照常回报。节点引用来自生成的 <c>MergeNewDayPopupUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeNewDayPopupUI
    {
        private const int TEXT_NEW_DAY = 51000152;
        internal const int TEXT_ORDERS = 51000718;
        internal const int TEXT_ORDER_COUNT = 51000719;
        internal const int TEXT_AGENDA_TITLE = 51000720;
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
            m_data = (MergeNewDayPopupData)UserData;
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_tmpNewDayTitle.text = G.R(TEXT_NEW_DAY);
            m_tmpOldDay.text = m_data.OldDay.ToString();
            m_tmpNewDay.text = m_data.NewDay.ToString();
            // 只隐去原日历图层，不动 Director 的绑定路径、粒子或跳过按钮。
            m_tmpNewDayTitle.GetComponentInParent<CanvasGroup>().alpha = m_data.PreviewOrders ? 0f : 1f;
            m_canvasGroupAgenda.gameObject.SetActive(m_data.PreviewOrders);
            if (m_data.PreviewOrders)
            {
                var next = m_data.Schedule;
                m_textAgendaTitle.text = G.R(TEXT_AGENDA_TITLE, m_data.NewDay, G.R(next?.TitleTextId ?? TEXT_ORDERS));
                m_textAgendaNote.text = next != null ? G.R(next.PreviewLineTextId) : G.R(TEXT_ORDER_COUNT, m_data.OrderCount);
                DrawAgenda(0f);
            }
            m_director = m_goNewDayDirector.GetComponent<PlayableDirector>();
            m_director.stopped += OnTimelineStopped;
            m_director.time = 0;
            m_director.Play();
            // 没起播（资源缺失等）就永远不会停下关窗：视同播放出错，抛给框架关窗，经 OnDestroy 回报。
            if (m_director.state != PlayState.Playing)
                throw new InvalidOperationException("新一天弹窗的 Timeline 没有开始播放");
            // 立即求值首帧：跳过按钮按曲线从透明开始，不露出 Prefab 上的默认不透明度。
            m_director.Evaluate();
        }

        protected override void OnUpdate()
        {
            if (m_director.state != PlayState.Playing)
                return;
            double time = m_director.time;
            if (m_data.PreviewOrders) DrawAgenda((float)time);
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

        // 使用同一个播放时钟，跳过或打断时不会残留独立补间或延迟回调。
        private void DrawAgenda(float time)
        {
            float enter = Mathf.SmoothStep(0f, 1f, time / .32f);
            float note = Mathf.SmoothStep(0f, 1f, (time - .44f) / .24f);
            float exit = Mathf.SmoothStep(0f, 1f, (time - 2.35f) / .34f);
            m_canvasGroupAgenda.alpha = enter * (1f - exit);
            m_imgAgendaRibbon.rectTransform.localScale = Vector3.one * (1f - .2f * (1f - enter));
            m_imgAgendaNote.rectTransform.localScale = Vector3.one * note;
            m_canvasGroupAgenda.transform.localPosition = Vector3.up * (68f * exit - 45f * (1f - enter));
        }

        // 不透明度由 Timeline 曲线驱动（0.317–2.5 秒可见），透明时点击无效。
        private partial void OnClickSkipNewDayBtn()
        {
            if (m_btnSkipNewDay.targetGraphic.color.a > 0f)
                m_director.Stop();
        }

        private void OnTimelineStopped(PlayableDirector director) => Close();

        // 关窗即回报：播完、跳过、被打断，以及 OnCreate 中途出错被框架关窗都走这里（Report 只回报一次、取消后不回报）。
        // 加载中就被关掉时没有走过 OnCreate（m_data 为空），由棋盘页按打开失败回报。
        protected override void OnDestroy()
        {
            if (m_director != null)
            {
                m_director.stopped -= OnTimelineStopped;
                m_director.Stop();
            }
            m_data?.Report();
        }
    }
}
