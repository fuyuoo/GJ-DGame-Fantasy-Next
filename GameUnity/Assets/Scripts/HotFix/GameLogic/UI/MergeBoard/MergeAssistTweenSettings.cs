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
        [SerializeField] private float m_ribbonGlintDelay = 0.22f;
        [SerializeField] private float m_ribbonGlintSeconds = 0.66f;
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
        [Header("解锁弹窗的“看看吧”：手指一次轻点、按钮一次发光")]
        [SerializeField] private float m_lookTapSeconds = 1.15f;
        [SerializeField] private float m_lookTapDistance = 10.8f;
        [SerializeField] private float m_lookTapScale = 0.92f;
        [SerializeField] private float m_lookGlowSeconds = 1.25f;
        [SerializeField] private float m_lookGlowFrom = 0.15f;
        [Header("领取后开盒：打开、归位、起飞的时刻和间隔在应援配置表")]
        [SerializeField] private float m_giftVeil = 0.6f;
        [SerializeField] private float m_giftEnterSeconds = 0.34f;
        [SerializeField] private float m_giftWidth = 386f;
        [SerializeField] private float m_giftReturnSeconds = 0.48f;
        [SerializeField] private float m_railSeconds = 0.24f;
        [Header("遮罩退场、向各订单飞星：在打开前多久开始（不早于领取）")]
        [SerializeField] private float m_veilLead = 0.71f;
        [SerializeField] private float m_veilSeconds = 0.54f;
        [SerializeField] private float m_orderStarLead = 0.75f;
        [SerializeField] private float m_orderStarSeconds = 0.42f;
        [SerializeField] private float m_orderStarInterval = 0.12f;
        [Header("礼盒弹出时的光圈、星点和彩纸：从领取算起，归位时一起淡掉")]
        [SerializeField] private float m_enterRingDelay = 0.04f;
        [SerializeField] private float m_enterRingSeconds = 0.52f;
        [SerializeField] private float m_enterRingFadeDelay = 0.07f;
        [SerializeField] private float m_enterSparkDelay = 0.06f;
        [SerializeField] private float m_enterSparkSeconds = 0.98f;
        [SerializeField] private float m_confettiDelay = 0.1f;
        [SerializeField] private float m_confettiDelaySpread = 0.21f;
        [SerializeField] private float m_confettiEnd = 1.32f;
        [SerializeField] private float m_confettiEndSpread = 0.65f;
        [Header("开盖、每件起飞时的脉冲、合盖和字幕")]
        [SerializeField] private float m_lidSeconds = 0.22f;
        [SerializeField] private float m_openSparkSeconds = 0.59f;
        [SerializeField] private float m_pulseSeconds = 0.105f;
        [SerializeField] private float m_closeDelay = 0.1f;
        [SerializeField] private float m_captionDelay = 0.14f;
        [SerializeField] private float m_captionFadeInSeconds = 0.18f;
        [SerializeField] private float m_captionFadeOutSeconds = 0.3f;
        [Header("一件奖励的飞行")]
        [SerializeField] private float m_flightSeconds = 0.58f;
        [SerializeField] private float m_flightFarSeconds = 0.09f;
        [SerializeField] private float m_flightRise = 175f;
        [SerializeField] private float m_flightDepotRise = 112f;
        [SerializeField] private float m_flightGrow = 36f;
        [Header("落地")]
        [SerializeField] private float m_landSeconds = 0.26f;
        [SerializeField] private float m_landGrow = 0.09f;
        [SerializeField] private float m_toolLandGrow = 0.2f;
        [SerializeField] private float m_settleSeconds = 0.29f;
        [SerializeField] private float m_toolSettleSeconds = 0.68f;
        [SerializeField] private float m_landRingSeconds = 0.3f;
        [Header("道具落地的闪光")]
        [SerializeField] private float m_toolFlashSeconds = 0.26f;
        [SerializeField] private float m_toolRingSeconds = 0.46f;
        [SerializeField] private float m_toolRaySeconds = 0.52f;
        [SerializeField] private float m_toolSparkSeconds = 0.65f;
        [SerializeField] private float m_toolGlintDelay = 0.06f;
        [SerializeField] private float m_toolGlintSeconds = 0.49f;
        [Header("从临时奖励仓取出：其余与上面三组共用；音量是绝对值，按音效表折算")]
        [SerializeField] private float m_takeFlightSeconds = 0.36f;
        [SerializeField] private float m_takeToolLandGrow = 0.19f;
        [SerializeField] private float m_takeLaunchVolume = 0.26f;
        [SerializeField] private float m_takeToolLandVolume = 0.66f;
        [Header("应援解锁演出：都从点“看看吧”算起，全长在棋盘引导配置表")]
        [SerializeField] private float m_unlockFirstStar = 1.16f;
        [SerializeField] private float m_unlockStarInterval = 0.19f;
        [SerializeField] private float m_unlockStarFlight = 0.55f;
        [SerializeField] private float m_unlockStarBurst = 0.61f;
        [SerializeField] private float m_unlockTurnFrom = 1.93f;
        [SerializeField] private float m_unlockTurnTo = 2.5f;
        [SerializeField] private float m_unlockCaptionSwap = 2.2f;
        [SerializeField] private float m_unlockFadeFrom = 3.25f;
        [SerializeField] private float m_unlockFadeTo = 3.7f;
        [SerializeField] private float m_unlockDockFrom = 3.35f;
        [SerializeField] private float m_unlockDockTo = 3.98f;
        [SerializeField] private float m_unlockEntryShown = 3.94f;
        [SerializeField] private float m_unlockStarSound = 1.1f;
        [SerializeField] private float m_unlockGiftSound = 2.33f;
        [Header("应援教学的音量：演出三处（开始、星星出发、转成礼盒）、第二句、第三句；绝对值，按音效表折算")]
        [SerializeField] private float m_unlockGlitterVolume = 0.42f;
        [SerializeField] private float m_unlockStarVolume = 0.4f;
        [SerializeField] private float m_unlockGiftVolume = 0.35f;
        [SerializeField] private float m_unlockOrderVolume = 0.38f;
        [SerializeField] private float m_unlockChimeVolume = 0.4f;

        internal MergeAssistRevealTimes RevealTimes => new()
        {
            FirstStar = m_unlockFirstStar, StarInterval = m_unlockStarInterval, StarFlight = m_unlockStarFlight, StarBurst = m_unlockStarBurst,
            TurnFrom = m_unlockTurnFrom, TurnTo = m_unlockTurnTo, CaptionSwap = m_unlockCaptionSwap, FadeFrom = m_unlockFadeFrom,
            FadeTo = m_unlockFadeTo, DockFrom = m_unlockDockFrom, DockTo = m_unlockDockTo, EntryShown = m_unlockEntryShown,
            StarSound = m_unlockStarSound, GiftSound = m_unlockGiftSound,
            GlitterVolume = m_unlockGlitterVolume, StarVolume = m_unlockStarVolume, GiftVolume = m_unlockGiftVolume,
            OrderVolume = m_unlockOrderVolume, ChimeVolume = m_unlockChimeVolume
        };

        internal MergeDepotTakeTimes TakeTimes => new()
        {
            Flight = m_takeFlightSeconds, Settle = m_settleSeconds, ToolSettle = m_toolSettleSeconds
        };

        public float TakeToolLandGrow => m_takeToolLandGrow;
        public float TakeLaunchVolume => m_takeLaunchVolume;
        public float TakeToolLandVolume => m_takeToolLandVolume;
        public float GiftVeil => m_giftVeil;
        public float GiftEnterSeconds => m_giftEnterSeconds;
        public float GiftWidth => m_giftWidth;
        public float GiftReturnSeconds => m_giftReturnSeconds;
        public float RailSeconds => m_railSeconds;
        public float VeilLead => m_veilLead;
        public float VeilSeconds => m_veilSeconds;
        public float OrderStarLead => m_orderStarLead;
        public float OrderStarSeconds => m_orderStarSeconds;
        public float OrderStarInterval => m_orderStarInterval;
        public float EnterRingDelay => m_enterRingDelay;
        public float EnterRingSeconds => m_enterRingSeconds;
        public float EnterRingFadeDelay => m_enterRingFadeDelay;
        public float EnterSparkDelay => m_enterSparkDelay;
        public float EnterSparkSeconds => m_enterSparkSeconds;
        public float ConfettiDelay => m_confettiDelay;
        public float ConfettiDelaySpread => m_confettiDelaySpread;
        public float ConfettiEnd => m_confettiEnd;
        public float ConfettiEndSpread => m_confettiEndSpread;
        public float LidSeconds => m_lidSeconds;
        public float OpenSparkSeconds => m_openSparkSeconds;
        public float PulseSeconds => m_pulseSeconds;
        public float CloseDelay => m_closeDelay;
        public float CaptionDelay => m_captionDelay;
        public float CaptionFadeInSeconds => m_captionFadeInSeconds;
        public float CaptionFadeOutSeconds => m_captionFadeOutSeconds;
        public float LandRingSeconds => m_landRingSeconds;
        public float ToolFlashSeconds => m_toolFlashSeconds;
        public float ToolRingSeconds => m_toolRingSeconds;
        public float ToolRaySeconds => m_toolRaySeconds;
        public float ToolSparkSeconds => m_toolSparkSeconds;
        public float ToolGlintDelay => m_toolGlintDelay;
        public float ToolGlintSeconds => m_toolGlintSeconds;
        public float RibbonGlintDelay => m_ribbonGlintDelay;
        public float RibbonGlintSeconds => m_ribbonGlintSeconds;
        public float FlightSeconds => m_flightSeconds;
        public float FlightFarSeconds => m_flightFarSeconds;
        public float FlightRise => m_flightRise;
        public float FlightDepotRise => m_flightDepotRise;
        public float FlightGrow => m_flightGrow;
        public float LandSeconds => m_landSeconds;
        public float LandGrow => m_landGrow;
        public float ToolLandGrow => m_toolLandGrow;
        public float SettleSeconds => m_settleSeconds;
        public float ToolSettleSeconds => m_toolSettleSeconds;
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
        public float LookTapSeconds => m_lookTapSeconds;
        public float LookTapDistance => m_lookTapDistance;
        public float LookTapScale => m_lookTapScale;
        public float LookGlowSeconds => m_lookGlowSeconds;
        public float LookGlowFrom => m_lookGlowFrom;
    }
}
