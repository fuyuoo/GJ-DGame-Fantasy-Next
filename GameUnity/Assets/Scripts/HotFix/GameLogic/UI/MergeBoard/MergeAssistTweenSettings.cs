using DG.Tweening;
using UnityEngine;

namespace GameLogic
{
    /// <summary>应援礼盒入口与弹窗的动效参数，初值照策划版 <c>support-motion.js</c>、<c>board-motion.js</c>、<c>game.css</c>。每帧或起播时现读。气泡停留和轻晃周期在应援配置表。</summary>
    [CreateAssetMenu(menuName = "DGame/Tween/MergeAssist", fileName = nameof(MergeAssistTweenSettings))]
    public sealed class MergeAssistTweenSettings : ScriptableObject
    {
        [Header("待领：轻晃")]
        [SerializeField] private float m_shakeSeconds = 0.57f;
        [SerializeField] private float m_shakeRise = 5f;
        [SerializeField] private float m_shakeScale = 0.08f;
        [SerializeField] private float m_shakeTilt = 0.15f;
        [SerializeField] private float m_shakeSpeed = 22f;
        [Header("待领：刚满星时的光圈和星点")]
        [SerializeField] private float m_burstSeconds = 0.72f;
        [SerializeField] private float m_ringFrom = 155f;
        [SerializeField] private float m_ringGrow = 208f;
        [SerializeField] private float m_sparkDistance = 136f;
        [Header("气泡")]
        [SerializeField] private float m_noticePopSeconds = 0.32f;
        [SerializeField] private float m_noticePopFrom = 0.8f;
        [SerializeField] private float m_noticeFadeInSeconds = 0.16f;
        [SerializeField] private float m_noticeFadeOutSeconds = 0.38f;
        [Header("订单的星星飞到礼盒")]
        [SerializeField] private float m_starSeconds = 0.61f;
        [SerializeField] private float m_starRise = 112f;
        [SerializeField] private float m_starSize = 56f;
        [SerializeField] private float m_starGrow = 26f;
        [SerializeField] private float m_lastStarGrow = 52f;
        [Header("日程入口展开时下移")]
        [SerializeField] private float m_foldDelay = 0.05f;
        [SerializeField] private float m_foldSeconds = 0.51f;
        [SerializeField] private Ease m_foldEase = Ease.InOutSine;
        [Header("应援弹窗：面板与奖励预览弹出")]
        [SerializeField] private float m_popupSeconds = 0.22f;
        [SerializeField] private float m_previewSeconds = 0.16f;
        [SerializeField] private float m_popupFrom = 0.9f;
        [SerializeField] private float m_popupFadeFrom = 0.4f;
        [SerializeField] private Ease m_popupEase = Ease.OutSine;

        public float ShakeSeconds => m_shakeSeconds;
        public float ShakeRise => m_shakeRise;
        public float ShakeScale => m_shakeScale;
        public float ShakeTilt => m_shakeTilt;
        public float ShakeSpeed => m_shakeSpeed;
        public float BurstSeconds => m_burstSeconds;
        public float RingFrom => m_ringFrom;
        public float RingGrow => m_ringGrow;
        public float SparkDistance => m_sparkDistance;
        public float NoticePopSeconds => m_noticePopSeconds;
        public float NoticePopFrom => m_noticePopFrom;
        public float NoticeFadeInSeconds => m_noticeFadeInSeconds;
        public float NoticeFadeOutSeconds => m_noticeFadeOutSeconds;
        public float StarSeconds => m_starSeconds;
        public float StarRise => m_starRise;
        public float StarSize => m_starSize;
        public float StarGrow => m_starGrow;
        public float LastStarGrow => m_lastStarGrow;
        public float FoldDelay => m_foldDelay;
        public float FoldSeconds => m_foldSeconds;
        public Ease FoldEase => m_foldEase;
        public float PopupSeconds => m_popupSeconds;
        public float PreviewSeconds => m_previewSeconds;
        public float PopupFrom => m_popupFrom;
        public float PopupFadeFrom => m_popupFadeFrom;
        public Ease PopupEase => m_popupEase;
    }
}
