using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 三种道具棋子待机的动效参数，初值照策划版 <c>butterfly-motion.js</c> 的 <c>token</c>、<c>magnet-motion.js</c> 的 <c>special</c>
    /// 和 <c>v3/motion.js</c> 的 <c>windMachine</c>。每帧现读，Play 中在 Inspector 改值立即生效。角度是弧度，速度是每秒弧度。
    /// </summary>
    [CreateAssetMenu(menuName = "DGame/Tween/MergeToolIdle", fileName = nameof(MergeToolIdleSettings))]
    public sealed class MergeToolIdleSettings : ScriptableObject
    {
        [Header("金色光环：三段亮弧转动的速度")]
        [SerializeField] private float m_ringSpeed = 2f;
        [Header("蝴蝶发夹：扇翅膀的快慢和幅度（1 是飞行时的全速、全幅），身体摇摆的幅度和速度，星光大小起伏的速度")]
        [SerializeField] private float m_flapSpeed = 0.48f;
        [SerializeField] private float m_flapAmount = 0.38f;
        [SerializeField] private float m_wingSway = 0.065f;
        [SerializeField] private float m_wingSwaySpeed = 4f;
        [SerializeField] private float m_wingStarSpeed = 6f;
        [Header("爱心磁铁：大小起伏和摇摆的幅度、速度，星光绕行和大小起伏的速度")]
        [SerializeField] private float m_magnetBreath = 0.04f;
        [SerializeField] private float m_magnetBreathSpeed = 5f;
        [SerializeField] private float m_magnetSway = 0.05f;
        [SerializeField] private float m_magnetSwaySpeed = 4f;
        [SerializeField] private float m_magnetStarOrbit = 0.93f;
        [SerializeField] private float m_magnetStarSpeed = 7f;
        [Header("星风造型机：晃动的速度、上下的像素（一格 148）、左右摇的幅度，闪星移动的像素和自转的速度")]
        [SerializeField] private float m_stylerSpeed = 5f;
        [SerializeField] private float m_stylerLift = 6f;
        [SerializeField] private float m_stylerSway = 0.1f;
        [SerializeField] private float m_stylerStarReach = 62f;
        [SerializeField] private float m_stylerStarSpin = 2f;

        public float RingSpeed => m_ringSpeed;
        public float FlapSpeed => m_flapSpeed;
        public float FlapAmount => m_flapAmount;
        public float WingSway => m_wingSway;
        public float WingSwaySpeed => m_wingSwaySpeed;
        public float WingStarSpeed => m_wingStarSpeed;
        public float MagnetBreath => m_magnetBreath;
        public float MagnetBreathSpeed => m_magnetBreathSpeed;
        public float MagnetSway => m_magnetSway;
        public float MagnetSwaySpeed => m_magnetSwaySpeed;
        public float MagnetStarOrbit => m_magnetStarOrbit;
        public float MagnetStarSpeed => m_magnetStarSpeed;
        public float StylerSpeed => m_stylerSpeed;
        public float StylerLift => m_stylerLift;
        public float StylerSway => m_stylerSway;
        public float StylerStarReach => m_stylerStarReach;
        public float StylerStarSpin => m_stylerStarSpin;
    }
}
