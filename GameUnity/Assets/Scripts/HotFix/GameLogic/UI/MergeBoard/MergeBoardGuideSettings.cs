using DG.Tweening;
using UnityEngine;

namespace GameLogic
{
    /// <summary>棋盘引导画面的动效参数，初值照策划版。画面每帧现读，Play 中在 Inspector 改值立即生效。</summary>
    [CreateAssetMenu(menuName = "DGame/Tween/MergeBoardGuide", fileName = nameof(MergeBoardGuideSettings))]
    public sealed class MergeBoardGuideSettings : ScriptableObject
    {
        [Header("出现")]
        [SerializeField] private float m_fadeSeconds = 0.2f;
        [SerializeField] private float m_riseSeconds = 0.22f;
        [SerializeField] private float m_riseDistance = 12f;
        [SerializeField] private Ease m_riseEase = Ease.OutCubic;
        [Header("压暗：先浓后淡，拖动时更淡")]
        [SerializeField] private float m_veilAlpha = 0.48f;
        [SerializeField] private float m_veilSettledAlpha = 0.31f;
        [SerializeField] private float m_veilSettleFrom = 3f;
        [SerializeField] private float m_veilSettleTo = 5f;
        [SerializeField] private float m_veilDragAlpha = 0.14f;
        [Header("描边呼吸与箭头")]
        [SerializeField] private float m_pulseSpeed = 4.5f;
        [SerializeField] private float m_pulseWidth = 3f;
        [SerializeField] private float m_arrowSway = 10f;
        [SerializeField] private float m_dashSpeed = 52f;
        [Header("手指轻点")]
        [SerializeField] private float m_tapSeconds = 1.15f;
        [SerializeField] private float m_tapDistance = 10.8f;
        [SerializeField] private float m_tapScale = 0.92f;
        [Header("示范时手指滑到目标：一轮多久，从第几秒滑到第几秒")]
        [SerializeField] private float m_slideSeconds = 2.25f;
        [SerializeField] private float m_slideFrom = 0.48f;
        [SerializeField] private float m_slideTo = 1.58f;
        [Header("订单栏滑到目标；玩家滑走后停手多久滑回来")]
        [SerializeField] private float m_railSeconds = 0.24f;
        [SerializeField] private Ease m_railEase = Ease.OutCubic;
        [SerializeField] private float m_railReturnSeconds = 2f;

        public float FadeSeconds => m_fadeSeconds;
        public float VeilDragAlpha => m_veilDragAlpha;
        public float PulseWidth => m_pulseWidth;
        public float ArrowSway => m_arrowSway;
        public float DashSpeed => m_dashSpeed;
        public float TapSeconds => m_tapSeconds;
        public float TapDistance => m_tapDistance;
        public float TapScale => m_tapScale;
        public float RailSeconds => m_railSeconds;
        public Ease RailEase => m_railEase;
        public float RailReturnSeconds => m_railReturnSeconds;

        /// <summary>一句显示了 <paramref name="age"/> 秒时，对话还差多少升到位。</summary>
        public float RiseLeft(float age) =>
            m_riseDistance * (1f - DOVirtual.EasedValue(0f, 1f, Mathf.Clamp01(age / m_riseSeconds), m_riseEase));

        /// <summary>一句显示了 <paramref name="age"/> 秒时的压暗浓度。</summary>
        public float Veil(float age) =>
            Mathf.SmoothStep(m_veilAlpha, m_veilSettledAlpha, Mathf.InverseLerp(m_veilSettleFrom, m_veilSettleTo, age));

        /// <summary>描边呼吸的进度，0～1。</summary>
        public float Pulse(float age) => (1f + Mathf.Sin(age * m_pulseSpeed)) * 0.5f;

        /// <summary>手指从道具滑到目标的进度，0～1。</summary>
        public float Slide(float age) => MergeBoardGuideLayout.Slide(age, m_slideSeconds, m_slideFrom, m_slideTo);

        /// <summary>手指轻点的进度：0 为抬起，1 为按下。</summary>
        public float Tap(float age) => Mathf.SmoothStep(0f, 1f, Mathf.PingPong(age / m_tapSeconds * 2f, 1f));
    }
}
