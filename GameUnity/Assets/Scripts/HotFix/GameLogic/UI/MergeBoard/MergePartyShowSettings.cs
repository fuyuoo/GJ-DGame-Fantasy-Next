using UnityEngine;
using static GameLogic.MergePartyEase;

namespace GameLogic
{
    /// <summary>
    /// 升级派对画面的动效参数，初值照策划版。画面每帧现读，Play 中在 Inspector 改值立即生效。
    /// 声波和换图的时长在 <c>TbMergePartyShowConfig</c>，这里的时刻从派对开始、声波出发或声波走完算起，跟着配置移动。
    /// </summary>
    [CreateAssetMenu(menuName = "DGame/Tween/MergePartyShow", fileName = nameof(MergePartyShowSettings))]
    public sealed class MergePartyShowSettings : ScriptableObject
    {
        [Header("横幅入场：整个画面渐显、横幅从高出一段落到位并张开、标题和下方内容出现（x 开始，y 结束）")]
        [SerializeField] private float m_showSeconds = 0.28f;
        [SerializeField] private float m_riseSeconds = 0.45f;
        [SerializeField] private float m_riseDistance = 100f;
        [SerializeField] private Vector2 m_titleSpan = new(0.11f, 0.53f);
        [SerializeField] private Vector2 m_infoSpan = new(0.35f, 0.62f);
        [Header("横幅移到订单区：比声波出发早多少秒开始，用多少秒")]
        [SerializeField] private float m_bankLead = 1.11f;
        [SerializeField] private float m_bankSeconds = 0.56f;
        [Header("压暗：横幅居中时、移到订单区后；声波走完后几秒到几秒退去")]
        [SerializeField] private float m_veilAlpha = 0.53f;
        [SerializeField] private float m_veilBankedAlpha = 0.25f;
        [SerializeField] private Vector2 m_veilSpan = new(0.33f, 1.4f);
        [Header("触发的棋子：声波走完后几秒到几秒渐隐，负数为走完之前")]
        [SerializeField] private Vector2 m_triggerSpan = new(-0.2f, 0.86f);
        [Header("升级的棋子：跳起高度、落回时下沉；跳起、换图、落回时的缩放")]
        [SerializeField] private float m_jumpHeight = 48f;
        [SerializeField] private float m_sinkDepth = 5f;
        [SerializeField] private float m_jumpScale = 0.15f;
        [SerializeField] private float m_swapScale = 0.2f;
        [SerializeField] private float m_landScale = 0.1f;
        [Header("声波到达后：多久落回并交还棋盘格，之后渐隐多久，多久全部收起")]
        [SerializeField] private float m_settleSeconds = 0.64f;
        [SerializeField] private float m_fadeSeconds = 0.33f;
        [SerializeField] private float m_responseSeconds = 0.98f;
        [Header("收尾：结束前多少秒开始渐隐、横幅开始上移，提前多少秒收完；横幅上移的距离")]
        [SerializeField] private float m_hideLead = 0.6f;
        [SerializeField] private float m_leaveLead = 0.56f;
        [SerializeField] private float m_closeMargin = 0.03f;
        [SerializeField] private float m_leaveDistance = 207f;

        /// <summary>横幅从声波出发前这么多秒开始移动，声波不能比它更早。</summary>
        public float BankLead => m_bankLead;
        /// <summary>声波到达后，棋子跳起、换图、落回格子的时长；到点交还给棋盘格显示。</summary>
        public float SettleSeconds => m_settleSeconds;
        /// <summary>声波到达后，一件棋子的全部效果（含底光和角标渐隐）的时长。</summary>
        public float ResponseSeconds => m_responseSeconds;
        public float JumpHeight => m_jumpHeight;
        public float SinkDepth => m_sinkDepth;
        public float JumpScale => m_jumpScale;
        public float SwapScale => m_swapScale;
        public float LandScale => m_landScale;

        /// <summary>整个画面的不透明度：开始时渐显，结束前渐隐。</summary>
        internal float Focus(float t, in MergePartyTimes times) =>
            Smooth(0, m_showSeconds, t) * (1 - Smooth(times.Total - m_hideLead, times.Total - m_closeMargin, t));

        /// <summary>横幅落到位、张开的进度。</summary>
        internal float Rise(float t) => Out(Step(0, m_riseSeconds, t));

        /// <summary>横幅入场和收尾时高出原位的距离。</summary>
        internal float BannerShift(float t, in MergePartyTimes times) => m_riseDistance * (1 - Rise(t)) +
            m_leaveDistance * Smooth(times.Total - m_leaveLead, times.Total - m_closeMargin, t);

        /// <summary>横幅从屏幕中间移到订单区的进度。</summary>
        internal float Bank(float t, in MergePartyTimes times)
        {
            float start = times.WaveStart - m_bankLead;
            return Smooth(start, start + m_bankSeconds, t);
        }

        internal float Title(float t) => Spring(Step(m_titleSpan.x, m_titleSpan.y, t));

        internal float Info(float t) => Smooth(m_infoSpan.x, m_infoSpan.y, t);

        internal float Veil(float t, float bank, in MergePartyTimes times) =>
            Mix(m_veilAlpha, m_veilBankedAlpha, bank) * (1 - Smooth(times.WaveEnd + m_veilSpan.x, times.WaveEnd + m_veilSpan.y, t));

        /// <summary>触发的棋子剩下的不透明度。</summary>
        internal float Trigger(float t, in MergePartyTimes times) =>
            1 - Smooth(times.WaveEnd + m_triggerSpan.x, times.WaveEnd + m_triggerSpan.y, t);

        /// <summary>升级的棋子落回后剩下的不透明度。</summary>
        internal float PieceFade(float age) => 1 - Smooth(m_settleSeconds, m_settleSeconds + m_fadeSeconds, age);
    }
}
