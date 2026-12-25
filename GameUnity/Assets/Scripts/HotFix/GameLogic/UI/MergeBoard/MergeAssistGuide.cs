using System;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>应援教学进行到哪一步。</summary>
    internal enum MergeAssistGuideStage
    {
        /// <summary>没有在教。</summary>
        None,
        /// <summary>解锁弹窗开着。</summary>
        Popup,
        /// <summary>解锁演出。</summary>
        Reveal,
        /// <summary>第一句：礼盒入口。</summary>
        Entry,
        /// <summary>第二句：第一张订单卡。</summary>
        Order,
        /// <summary>第三句：只能点礼盒。</summary>
        Gift
    }

    /// <summary>应援教学用到的数值。</summary>
    internal sealed class MergeAssistGuideParameters
    {
        /// <summary>解锁演出全长（秒）。</summary>
        public float RevealSeconds;
        /// <summary>每句话出现后多久才接受点击（秒）。</summary>
        public float TapDelaySeconds;
        /// <summary>演出的各个时刻和教学的音量，每次开始演出时取一次。</summary>
        public Func<MergeAssistRevealTimes> Times = () => new MergeAssistRevealTimes();
    }

    /// <summary>
    /// 应援教学（spec #615，策划版 <c>fan-guide.js</c>）：第 3 天开工弹出解锁弹窗 → 演出 → 三句话。
    /// 这里管出现条件、走到哪一步、每句说什么、点击延迟和记录；能不能弹、挡住别的操作、开弹窗由界面逻辑负责，本身不提交任何指令。
    /// 看完、跳过或关掉弹窗记为教过；被打断的不记，重新满足条件时从弹窗重来。不引用 Unity。
    /// </summary>
    internal sealed class MergeAssistGuide
    {
        private const int TEXT_ENTRY_LEAD = 51000895;
        private const int TEXT_ENTRY = 51000896;
        private const int TEXT_ORDER_LEAD = 51000897;
        private const int TEXT_ORDER = 51000898;
        private const int TEXT_GIFT_LEAD = 51000899;
        private const int TEXT_GIFT = 51000900;

        private static readonly MergeGuideTarget s_entry = new(MergeGuideTargetKind.AssistEntry);

        private readonly MergeAssistGuideParameters m_parameters;
        private readonly MergeGuideRecords m_records;
        private readonly IMergeBoardTexts m_texts;
        private readonly Action<int, float> m_play;
        // 开始教时的目标星数和第一张订单；教学期间不能操作，不会变。
        private int m_target, m_order;

        /// <param name="play">播一处声音：音效 ID 和策划版的音量。</param>
        public MergeAssistGuide(MergeAssistGuideParameters parameters, MergeGuideRecords records, IMergeBoardTexts texts,
            Action<int, float> play)
        {
            m_parameters = parameters;
            m_records = records;
            m_texts = texts;
            m_play = play;
        }

        public MergeAssistGuideStage Stage { get; private set; }

        /// <summary>这一步过了多少秒。</summary>
        public float Age { get; private set; }

        /// <summary>教学进行中，含解锁弹窗：棋盘不接受别的操作，自动提交也暂停。</summary>
        public bool Active => Stage != MergeAssistGuideStage.None;

        /// <summary>演出或三句话进行中：信息栏、背包入口和右下角的按钮收起。</summary>
        public bool Playing => Stage > MergeAssistGuideStage.Popup;

        /// <summary>现在说的一句，演出和弹窗期间为空。同一句始终是同一个对象。</summary>
        public MergeGuideLine Line { get; private set; }

        /// <summary>这次演出的排期，没有演过时为空。</summary>
        public MergeAssistRevealPlan Plan { get; private set; }

        /// <summary>演出里礼盒还没飞到：右上角入口先藏起来。</summary>
        public bool HidesEntry => Stage == MergeAssistGuideStage.Reveal && Age < Plan.Times.EntryShown;

        /// <summary>演出里第 <paramref name="index"/> 张订单卡（从左数）的星星还没落到：星标先藏起来。</summary>
        public bool HidesStar(int index) => Stage == MergeAssistGuideStage.Reveal && index >= Plan.Landed(Age);

        /// <summary>该教了：应援解锁那天，还没教过，当天没交过单，星数和已领盒数都是 0。</summary>
        public bool Due(MergeRules rules, IMergeQuery now)
        {
            if (Active || m_records.Has(MergeGuideFact.TaughtAssist) || now.Day != rules.Assist.UnlockDay || now.AllDaysCompleted ||
                now.AssistStars != 0 || now.AssistBoxes != 0)
                return false;
            for (int i = 0; i < now.OrderDone.Count; i++)
            {
                if (now.OrderDone[i])
                    return false;
            }
            return true;
        }

        /// <summary>弹出解锁弹窗。</summary>
        /// <param name="target">领一盒要的星数。</param>
        /// <param name="order">订单栏第一张订单的 ID。</param>
        public void Offer(int target, int order)
        {
            m_target = target;
            m_order = order;
            Enter(MergeAssistGuideStage.Popup);
        }

        /// <summary>点了弹窗的“看看吧”：开始演出。</summary>
        public bool Look()
        {
            if (Stage != MergeAssistGuideStage.Popup)
                return false;
            Plan = new MergeAssistRevealPlan(m_parameters.Times());
            Enter(MergeAssistGuideStage.Reveal);
            PlayDueSounds();
            return true;
        }

        /// <summary>推进计时。返回棋盘页上要显示的东西变了：换了一步、又落下一颗星标，或入口出现。</summary>
        public bool Advance(float deltaSeconds)
        {
            if (!Playing)
                return false;
            if (Stage != MergeAssistGuideStage.Reveal)
            {
                Age += deltaSeconds;
                return false;
            }
            int landed = Plan.Landed(Age);
            bool hidden = HidesEntry;
            Age += deltaSeconds;
            PlayDueSounds();
            if (Age < m_parameters.RevealSeconds)
                return landed != Plan.Landed(Age) || hidden != HidesEntry;
            Enter(MergeAssistGuideStage.Entry);
            return true;
        }

        /// <summary>点了礼盒以外的任意处：前两句换到下一句，第三句和演出没有反应。返回有没有换。</summary>
        public bool Next()
        {
            if (!TakesTaps || Stage == MergeAssistGuideStage.Gift)
                return false;
            Enter(Stage + 1);
            if (Stage == MergeAssistGuideStage.Order)
                m_play(MergeAssistRevealPlan.SOUND_STAR, Plan.Times.OrderVolume);
            else
                m_play(MergeAssistRevealPlan.SOUND_CHIME, Plan.Times.ChimeVolume);
            return true;
        }

        /// <summary>第三句里点了礼盒，算看完。返回这次点击有没有效。</summary>
        public bool TapGift()
        {
            if (!TakesTaps || Stage != MergeAssistGuideStage.Gift)
                return false;
            Finish();
            return true;
        }

        /// <summary>看完、跳过，或关着引导时到了该教的时候：记为教过。</summary>
        public void Finish()
        {
            m_records.Mark(MergeGuideFact.TaughtAssist);
            Interrupt();
        }

        /// <summary>中途打断：当场结束，不记。</summary>
        public void Interrupt() => Enter(MergeAssistGuideStage.None);

        private bool TakesTaps => Stage >= MergeAssistGuideStage.Entry && Age >= m_parameters.TapDelaySeconds;

        private void Enter(MergeAssistGuideStage stage)
        {
            Stage = stage;
            Age = 0f;
            Line = stage switch
            {
                MergeAssistGuideStage.Entry => EntryLine("AssistEntry", m_texts.Text(TEXT_ENTRY_LEAD), m_texts.Text(TEXT_ENTRY)),
                MergeAssistGuideStage.Order => new MergeGuideLine
                {
                    Key = "AssistOrder", Lead = m_texts.Text(TEXT_ORDER_LEAD), Text = m_texts.Text(TEXT_ORDER),
                    Focus = new[] { new MergeGuideTarget(MergeGuideTargetKind.Order, m_order) }, NextMark = true
                },
                // 教之前一颗星都没有，还差的就是整盒要的。
                MergeAssistGuideStage.Gift => EntryLine("AssistGift", m_texts.Text(TEXT_GIFT_LEAD, m_target), m_texts.Text(TEXT_GIFT), cheer: true),
                _ => null
            };
        }

        private static MergeGuideLine EntryLine(string key, string lead, string text, bool cheer = false) => new()
        {
            Key = key, Lead = lead, Text = text, Cheer = cheer, Focus = new[] { s_entry }, Hand = s_entry, DialogueLeft = true
        };

        private void PlayDueSounds()
        {
            while (Plan.NextSound(Age) is { } due)
                m_play(due.Sound, due.Volume);
        }
    }
}
