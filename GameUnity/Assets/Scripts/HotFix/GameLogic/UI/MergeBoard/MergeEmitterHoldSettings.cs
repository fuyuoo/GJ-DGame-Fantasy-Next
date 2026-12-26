using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 长按发射器连续发射的时长和画面参数，初值照策划版 <c>input.js</c> 的 <c>holdDelayMs</c>、<c>holdFillMs</c>、<c>repeatMs</c>，
    /// <c>board-motion.js</c> 的 <c>startHoldRing</c>、<c>emitterPulse</c> 和 <c>game.css</c> 的 <c>#holdRing</c>。
    /// 每帧现读，Play 中在 Inspector 改值立即生效。
    /// </summary>
    [CreateAssetMenu(menuName = "DGame/Tween/MergeEmitterHold", fileName = nameof(MergeEmitterHoldSettings))]
    public sealed class MergeEmitterHoldSettings : ScriptableObject
    {
        [Header("时长（秒）：按住多久开始显示进度圈，进度圈多久走满并发第一件，之后隔多久一件")]
        [SerializeField] private float m_delaySeconds = 0.18f;
        [SerializeField] private float m_fillSeconds = 0.42f;
        [SerializeField] private float m_repeatSeconds = 0.18f;
        [Header("触屏按住发射器时滑多远才算拖动，连发后滑多远就停（设计像素，屏宽 1080）；鼠标和其他棋子用棋盘操作配置表的起拖阈值")]
        [SerializeField] private float m_touchDragDistance = 30;
        [Header("进度圈：淡入的秒数，走动的快慢（横轴时间、纵轴圈的比例），直径和离棋子中心的距离（一格为 1，最右一列横向取反）")]
        [SerializeField] private float m_fadeSeconds = 0.055f;
        [SerializeField] private AnimationCurve m_fillCurve = new(new Keyframe(0, 0, 0.6f, 0.6f), new Keyframe(1, 1, 0.6f, 0.6f));
        [SerializeField] private float m_ringSize = 90f / 148f;
        [SerializeField] private Vector2 m_ringOffset = new(74f / 148f, 86f / 148f);
        [Header("按下时棋子缩小（秒 → 倍数），发出一件或松手后回弹（秒 → 倍数）")]
        [SerializeField] private AnimationCurve m_press = new(new Keyframe(0, 0.96f, -4, -4), new Keyframe(0.06f, 0.84f, 0, 0));
        [SerializeField] private AnimationCurve m_rebound = new(new Keyframe(0, 0.84f, 0, 0), new Keyframe(0.105f, 1.09f, 0, 0),
            new Keyframe(0.205f, 0.97f, 0, 0), new Keyframe(0.31f, 1, 0, 0));

        internal MergeHoldTimes Times => new(m_delaySeconds, m_fillSeconds, m_repeatSeconds);
        public float TouchDragDistance => m_touchDragDistance;
        public float FillSeconds=> m_fillSeconds;
        public float FadeSeconds => m_fadeSeconds;
        public AnimationCurve FillCurve => m_fillCurve;
        public float RingSize => m_ringSize;
        public Vector2 RingOffset => m_ringOffset;
        public AnimationCurve Press => m_press;
        public AnimationCurve Rebound => m_rebound;
    }
}
