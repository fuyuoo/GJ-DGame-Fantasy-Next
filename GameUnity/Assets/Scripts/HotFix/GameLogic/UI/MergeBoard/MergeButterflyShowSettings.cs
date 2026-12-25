using DG.Tweening;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 蝴蝶发夹表现的动效参数，初值照策划版 <c>butterfly-motion.js</c>。画面每帧现读，Play 中在 Inspector 改值立即生效。
    /// 起飞、停靠、命中这些要和声音对上的时刻在 <see cref="MergeToolButterflyPlan"/>。
    /// </summary>
    [CreateAssetMenu(menuName = "DGame/Tween/MergeButterflyShow", fileName = nameof(MergeButterflyShowSettings))]
    public sealed class MergeButterflyShowSettings : ScriptableObject
    {
        [Header("聚焦：压暗淡入、结束前淡出的秒数，棋盘上方和棋盘压暗多少")]
        [SerializeField] private float m_focusInSeconds = 0.28f;
        [SerializeField] private float m_focusOutSeconds = 0.34f;
        [SerializeField] private float m_veilAlpha = 0.56f;
        [SerializeField] private float m_shadeAlpha = 0.4f;
        [Header("目标订单都没完整露出时，订单栏滑动")]
        [SerializeField] private float m_slideSeconds = 0.26f;
        [SerializeField] private Ease m_slideEase = Ease.OutCubic;
        [Header("飞行的蝴蝶：平时的翼展（格）、途中再放大多少")]
        [SerializeField] private float m_flightSize = 1.07f;
        [SerializeField] private float m_flightSwell = 0.22f;
        [Header("命中：震动幅度（格）、补上的棋子弹起多少、飘字的字号（格）")]
        [SerializeField] private float m_shake = 0.095f;
        [SerializeField] private float m_bounce = 0.41f;
        [SerializeField] private float m_labelSize = 0.44f;

        public float VeilAlpha => m_veilAlpha;
        public float ShadeAlpha => m_shadeAlpha;
        public float SlideSeconds => m_slideSeconds;
        public Ease SlideEase => m_slideEase;
        public float FlightSize => m_flightSize;
        public float FlightSwell => m_flightSwell;
        public float Shake => m_shake;
        public float Bounce => m_bounce;
        public float LabelSize => m_labelSize;

        /// <summary>聚焦的进度，<paramref name="seconds"/> 是整段的秒数。</summary>
        internal float Focus(float t, float seconds) => MergeToolWindPlan.Out(MergeToolWindPlan.Step(0, m_focusInSeconds, t)) *
            (1 - MergeToolWindPlan.Smooth(seconds - m_focusOutSeconds, seconds, t));
    }
}
