using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>棋盘格：来源工程的 Slot 与其中的棋子，按格子状态切换遮罩、半遮罩和气泡外观。节点引用来自 <c>MergeBoardCell_Gen.g.cs</c>。</summary>
    public partial class MergeBoardCell
    {
        // 来源 ItemViewMono.SetStatus：半遮罩棋子压暗。
        private static readonly Color s_halfMaskTint = new(0.666f, 0.666f, 0.666f, 1f);
        private const float HINT_PUNCH = 0.2f;
        private const float HINT_PUNCH_SECONDS = 1f;
        private const int HINT_PUNCH_VIBRATO = 6;
        private const float HINT_SECONDS = 1.5f;
        // 来源 fx_chesslauncher_jump_001.anim 的 m_LocalScale.x / .y 关键帧（时间、值、入切线、出切线）。
        private const float TAP_SECONDS = 0.23333333f;
        private static readonly AnimationCurve s_tapScaleX = new(new Keyframe(0f, 1f, 0f, 3.193836f),
            new Keyframe(0.083333336f, 1.1f, 0f, -2.2572424f), new Keyframe(TAP_SECONDS, 1f, 0f, 0f));
        private static readonly AnimationCurve s_tapScaleY = new(new Keyframe(0f, 1f, 0f, 3.3296008f),
            new Keyframe(0.083333336f, 1.1f, 0f, -2.236165f), new Keyframe(TAP_SECONDS, 1f, 0f, 0f));
        // 来源 Item.prefab 落地反馈 Play_2（fx_chess_levelup_002.anim）的 m_LocalScale.x / .y 关键帧，约 0.583 秒。
        private const float LANDED_SECONDS = 0.5833333f;
        private static readonly AnimationCurve s_landedScaleX = new(new Keyframe(0f, 1f, 0f, -1.743696f),
            new Keyframe(0.13333334f, 0.91112673f, 0f, 0.79986155f), new Keyframe(0.3f, 1.023579f, 0f, -0.10298272f),
            new Keyframe(0.55f, 1f, 0f, 0f), new Keyframe(LANDED_SECONDS, 1f, 0f, 0f));
        private static readonly AnimationCurve s_landedScaleY = new(new Keyframe(0f, 1f, 0f, -1.6780765f),
            new Keyframe(0.13333334f, 0.91112673f, 0f, 0.7552025f), new Keyframe(0.3f, 1.023579f, 0f, -0.08216092f),
            new Keyframe(0.55f, 1f, 0f, 0f), new Keyframe(LANDED_SECONDS, 1f, 0f, 0f));
        // 来源 ItemViewMono.PlayMergeHintShake：以 30 帧每秒（MergeBoardFlight.SOURCE_FRAME）为基准，2 帧放到 1.1 倍并转到 −10°，
        // 4 帧转到 +10°，1 帧回 0°，七帧一轮循环。
        private const float MERGE_HINT_SCALE = 1.1f;
        private const float MERGE_HINT_ANGLE = 10f;
        // 来源 ItemViewMono.DoShake：以 30 帧每秒（MergeBoardFlight.SOURCE_FRAME）为基准，1、1、4、2 帧把棋子缩放 1 → 0.70 → 0.50 → 1.15 → 1
        // （前两段线性、放大 OutQuad、回落 InQuad）；后层光晕与前层爆发各 1 秒、1.5 秒后收起（来源 BoardItemEffectPresentation）。
        private const float REBOUND_SQUASH = 0.7f;
        private const float REBOUND_PRESS = 0.5f;
        private const float REBOUND_PEAK = 1.15f;
        private const float MERGE_HALO_SECONDS = 1f;
        private const float MERGE_BURST_SECONDS = 1.5f;
        private Tween m_rebound;
        // 平时不显示的特效，第一次显示时才创建。来源运行时也是从池里挂到格子上的同一批挂点。
        private MergeCellEffects m_effects;
        private MergeCellEffect m_landingRing;
        private MergeCellEffect m_mergeHalo;
        private MergeCellEffect m_highTierLanding;
        private MergeCellEffect m_maxResourceRear;
        private MergeCellEffect m_maxResourceFront;
        private MergeCellEffect m_originHint;
        private MergeCellEffect m_canMerge;
        private MergeCellEffect m_mergeBurst;
        private MergeCellEffect m_toolTile;
        // 策划版 main.js 的 draw：合为一体的两台造型机左右各移 57 像素（一格 148）、各向外倾 0.26 弧度，大小从 1.08 变成 0.87。
        private const float TWIN_OFFSET = 57f / 148f;
        private const float TWIN_ANGLE = 0.26f * Mathf.Rad2Deg;
        private const float TWIN_SCALE = 0.87f / 1.08f;
        // 合为一体时右边那台，第一次用到时从模板克隆。
        private Image m_twinPiece;
        // 道具棋子的待机画面，代替图标显示：这一格第一次放道具、第一次合为一体时创建。
        private MergeToolIdleMotion m_idleMotion;
        private MergeToolIdle m_idle;
        private MergeToolIdle m_twinIdle;
        // 发射器角标粒子，这一格第一次放发射器时创建。
        private MergeCellEmitterBadge m_emitterBadge;
        // 图标的点按反馈（Play_3）或普通落地回弹（Play_2），同一时间只播一个。
        private Tween m_iconBounce;
        private Tween m_hintPunch;
        private Tween m_mergeHint;
        // 棋子挂在飞行层上的补间：松手后从可见位置收拢回格子中心，或产物飞入这一格；都没有为空。
        private Tween m_detachedMotion;
        // 合成吸引：棋子挂在飞行层上循环脉冲（或停止后补间复位）的补间，没有为空；当前进度（0 原位原大小，1 峰值）、
        // 峰值时相对原位的世界位移、挂上飞行层时的缩放与峰值倍数（播放起点量取，复位沿用）。
        private Tween m_attractMotion;
        private float m_attractProgress;
        private Vector3 m_attractOffset;
        private Vector3 m_attractRest;
        private float m_attractPeak;
        private Tween m_hintTimer;
        // 来源 ItemViewMono.YouyongquanFxDuration：高档落地粒子 1 秒后收起。
        private const float HIGH_TIER_LANDING_SECONDS = 1f;
        // 最近一次显示的棋子：换了棋子（被交换、合成、移走）时收起还在播的高档落地粒子。
        private int m_shownPiece;
        private SpriteAnim m_maskUnlockAnim;
        // 正在播的遮罩翻开动画的完成信号，没在播为空。
        private UniTaskCompletionSource m_maskUnlocked;
        private CanvasGroup m_canvasGroup;
        // 棋子在格子里的父节点：拖起时棋子挂到飞行层，松手时放回这里。
        private Transform m_itemParent;
        private bool m_dragging;
        // 这一格最近一次显示的内容有棋子（棋子节点不借给飞入时，节点按它显隐）。
        private bool m_pieceShown;
        // 本次拖动的参数、指针位置（飞行层局部坐标）、跟随速度和格子在飞行层里的宽高。
        private BoardGestureConfig m_dragConfig;
        private Vector2 m_dragTarget;
        private Vector2 m_dragVelocity;
        private Vector2 m_dragCell;
        private CancellationToken m_destroyToken;

        /// <summary>棋子节点：拖起和收拢时挂到飞行层，合成落地时在目标格回弹。</summary>
        public RectTransform Item => m_rectItem;
        /// <summary>订单底板：开局入场时跟着棋子缩放。</summary>
        public RectTransform OrderBadge => m_imgOrderBadge.rectTransform;
        /// <summary>盖住整格的遮罩，解开时隐藏。</summary>
        public RectTransform Mask => m_rectMask;
        /// <summary>罩在棋子上的气泡，释放或戳破时收起。</summary>
        public RectTransform Bubble => m_rectBubble;

        protected override void OnCreate()
        {
            m_maskUnlockAnim = m_goMaskUnlockAnim.GetComponent<SpriteAnim>();
            m_canvasGroup = m_rectItem.GetComponent<CanvasGroup>();
            m_itemParent = m_rectItem.parent;
            m_destroyToken = gameObject.GetCancellationTokenOnDestroy();
        }

        /// <summary>建格后、第一次显示前给出特效模板。同一挂点里按下面的先后从下往上画。</summary>
        internal void UseEffects(MergeCellEffects effects)
        {
            m_effects = effects;
            m_landingRing = new MergeCellEffect(effects.LandingRing, m_tfRearFX, null);
            m_mergeHalo = new MergeCellEffect(effects.MergeHalo, m_tfRearFX, m_landingRing);
            m_highTierLanding = new MergeCellEffect(effects.HighTierLanding, m_tfRearFX, m_mergeHalo);
            m_maxResourceRear = new MergeCellEffect(effects.MaxResourceRear, m_tfRearFX, m_highTierLanding);
            m_maxResourceFront = new MergeCellEffect(effects.MaxResourceFront, m_tfFX, null);
            m_originHint = new MergeCellEffect(effects.OriginHint, m_tfFX, m_maxResourceFront);
            m_canMerge = new MergeCellEffect(effects.CanMerge, m_tfFX, m_originHint);
            m_mergeBurst = new MergeCellEffect(effects.MergeBurst, m_tfFX, m_canMerge);
        }

        /// <summary>建格后、第一次显示前给出道具棋子的待机动效；不给时道具只显示图标。</summary>
        internal void UseIdle(MergeToolIdleMotion motion) => m_idleMotion = motion;

        // 道具棋子由待机画面代替图标，两者都在图标节点上：改图标缩放、旋转的动画照样作用。棋子换了、拿起、放下时调用。
        private void ShowIdle()
        {
            if (m_idleMotion == null)
                return;
            var kind = m_idleMotion.KindOf(m_shownPiece, m_dragging);
            ShowIdle(ref m_idle, m_imgPiece, kind);
            if (kind != MergeToolIdleKind.None)
                m_imgPiece.enabled = false;
        }

        private void ShowIdle(ref MergeToolIdle idle, Image piece, MergeToolIdleKind kind)
        {
            if (idle == null)
            {
                if (kind == MergeToolIdleKind.None)
                    return;
                idle = CreateWidgetByPrefab<MergeToolIdle>(m_idleMotion.Template, piece.transform, false);
                idle.gameObject.name = m_idleMotion.Template.name;
                idle.transform.SetAsFirstSibling();
            }
            idle.Show(m_idleMotion, kind);
            // 棋子拿起时已经按手势参数放大，道具另有自己的大小。
            idle.transform.localScale = Vector3.one * (m_dragging ? MergeToolIdleMotion.LiftOf(kind) / m_dragConfig.LiftScale : 1f);
        }

        /// <summary>建格时按行列设置音乐图案，四角只翻转底板，图案、天数和奖励保持正向。</summary>
        internal void SetMaskArtwork(int index, int width, int count, Sprite[] patterns, Sprite corner)
        {
            int row = index / width, column = index % width;
            m_imgMaskMotif.sprite = patterns[(row + column) % patterns.Length];
            bool right = column == width - 1, bottom = index >= count - width;
            if ((column == 0 || right) && (row == 0 || bottom))
            {
                m_imgMaskTile.sprite = corner;
                m_imgMaskTile.rectTransform.localScale = new Vector3(right ? -1 : 1, bottom ? -1 : 1, 1);
            }
        }

        // 棋子图标由棋盘格从图标缓存同步取图（落地当帧就有图），加载失败时不显示。
        // 奖励图标按地址异步设置：有没有图按地址判断显隐；不显示时只隐藏节点、不清图片，下次显示的请求替换旧图。

        /// <summary>这一格的订单标记：<see cref="MergeOrderBadge.Ready"/> 垫底板，<see cref="MergeOrderBadge.Tick"/> 在棋子右下角画绿勾。</summary>
        internal void ShowOrderBadge(MergeOrderBadge badge)
        {
            m_imgOrderBadge.gameObject.SetActive(badge == MergeOrderBadge.Ready);
            m_goOrderTick.SetActive(badge == MergeOrderBadge.Tick);
        }

        /// <param name="view">这一格的显示内容。</param>
        /// <param name="icon">棋子图标；没有棋子或加载失败为空。</param>
        /// <param name="rewardIcon">奖励遮罩的奖励图标地址，空为不显示奖励。</param>
        /// <param name="charge">发射器剩余充能时间占一个充能周期的比例，0 为没有在充能。</param>
        internal void Show(MergeCellView view, Sprite icon, string rewardIcon, float charge)
        {
            var state = view.State;
            if (view.EmitterBadge != MergeEmitterBadge.None && m_emitterBadge == null)
            {
                m_emitterBadge = CreateWidgetByPrefab<MergeCellEmitterBadge>(m_effects.EmitterBadge, m_tfTransmitter, false);
                m_emitterBadge.gameObject.name = m_effects.EmitterBadge.name;
            }
            m_emitterBadge?.Show(view.EmitterBadge);
            m_goMaxLevel.SetActive(view.MaxLevelMark != MergeMaxLevelMark.None);
            // 来源 RefreshMaxLevelParticles：资源链顶前后两层光效成组显隐，挂在棋子节点下，拖起时跟着走；循环粒子启用时自己起播。
            bool glow = view.MaxLevelMark == MergeMaxLevelMark.MarkAndGlow;
            m_maxResourceFront.SetActive(glow);
            m_maxResourceRear.SetActive(glow);
            ShowCharge(charge);
            if (view.Piece != m_shownPiece)
                m_highTierLanding.Stop();
            m_shownPiece = view.Piece;
            m_pieceShown = view.Piece != 0;
            Item.gameObject.SetActive(m_pieceShown);
            m_imgPiece.sprite = icon;
            m_imgPiece.enabled = icon != null;
            ShowIdle();
            m_rectBubble.gameObject.SetActive(state == CellState.Bubble);
            m_goHalfMask.SetActive(state == CellState.HalfMask);
            m_imgPiece.color = state == CellState.HalfMask ? s_halfMaskTint : Color.white;
            Mask.gameObject.SetActive(state is CellState.DayMask or CellState.NormalMask or CellState.RewardMask);
            m_imgMaskMotif.gameObject.SetActive(state == CellState.NormalMask);
            m_goDayMask.SetActive(state == CellState.DayMask && view.UnlockDay > 0);
            m_textUnlockDay.text = view.UnlockDay.ToString();
            m_goRewardMask.SetActive(state == CellState.RewardMask && rewardIcon != null);
            m_imgReward.SetSprite(rewardIcon, cancellationToken: m_destroyToken);
            int rewardCount = rewardIcon == null ? 0 : view.RewardCount;
            m_textRewardCount.gameObject.SetActive(rewardCount > 1);
            m_textRewardCount.text = rewardCount.ToString();
        }

        /// <summary>只更新充能遮罩：充能中显示时钟遮罩并按剩余比例填充。</summary>
        public void ShowCharge(float charge)
        {
            m_goCharge.SetActive(charge > 0f);
            m_imgChargeMask.fillAmount = charge;
        }

        /// <summary>来源 ShowLandingRingFx：发射器产物落到这一格时在棋子后层播一圈光环，播完收起；正在播时从头重播。</summary>
        public void PlayLandingRing() => m_landingRing.PlayOnce(m_effects.LandingRingSeconds);

        /// <summary>
        /// 来源 ItemViewMono.PlayYouyongquanFx：发射产物落地命中特殊落地组合时，在棋子后层追加高档粒子 BoardItemHighTierLandingEffect，
        /// 1 秒后收起；正在播时从头重播。跳到终态、格子换了棋子时提前收起。
        /// </summary>
        public void PlayHighTierLanding() => m_highTierLanding.PlayOnce(HIGH_TIER_LANDING_SECONDS);

        /// <summary>高档落地粒子在播。</summary>
        public bool PlaysHighTierLanding => m_highTierLanding.Active;

        /// <summary>
        /// 来源 ItemViewMono.DoPunch：详情页点数量角标或关回棋盘时提示这一格的棋子，缩放抖动一次（幅度 0.2、1 秒、6 次）
        /// 并播提示粒子 BoardItemOriginEmitterHintEffect，粒子 1.5 秒后收起（来源 HintDuration）；正在播时从头重播。
        /// </summary>
        public void PlayHint()
        {
            m_iconBounce?.Kill();
            StopHint();
            m_hintPunch = m_imgPiece.transform.DOPunchScale(Vector3.one * HINT_PUNCH, HINT_PUNCH_SECONDS, HINT_PUNCH_VIBRATO)
                .SetLink(gameObject).OnKill(() => m_imgPiece.transform.localScale = Vector3.one);
            // 提示粒子启用时自己起播。
            m_originHint.SetActive(true);
            m_hintTimer = DOVirtual.DelayedCall(HINT_SECONDS, StopHintParticles, false).SetTarget(m_originHint)
                .SetLink(gameObject);
        }

        /// <summary>
        /// 来源 ItemViewMono.DoShake + PlayMergeFx：合成结果落地后棋子回弹，同时起播后层光晕与前层爆发；正在播的从头重播。
        /// 返回回弹补间（调用方等它播完再继续队列），光晕与爆发到时各自收起，不随回弹结束。补间被杀掉时棋子回到 1 倍。
        /// </summary>
        public Tween PlayMergeRebound()
        {
            KillAttract();
            m_rebound?.Kill();
            m_iconBounce?.Kill();
            HideMergeHint();
            PlayHalo();
            m_mergeBurst.PlayOnce(MERGE_BURST_SECONDS);

            var item = Item;
            item.localScale = Vector3.one;
            Tween rebound = null;
            rebound = m_rebound = DOTween.Sequence()
                .Append(item.DOScale(REBOUND_SQUASH, MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.Linear))
                .Append(item.DOScale(REBOUND_PRESS, MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.Linear))
                .Append(item.DOScale(REBOUND_PEAK, 4 * MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.OutQuad))
                .Append(item.DOScale(1f, 2 * MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.InQuad))
                .SetTarget(item).SetLink(gameObject)
                .OnKill(() =>
                {
                    item.localScale = Vector3.one;
                    if (m_rebound == rebound)
                        m_rebound = null;
                });
            return rebound;
        }

        // 后层光晕从头起播，1 秒后收起（来源 PlayGuangyunFx）。
        private void PlayHalo() => m_mergeHalo.PlayOnce(MERGE_HALO_SECONDS);

        /// <summary>
        /// 停掉并收起这一格正在播的一次性特效（落地光环、高档落地粒子、遮罩翻开动画、提示、点击反馈与落地回弹、合成提示、合成回弹与光晕爆发），
        /// 收拢中、飞入中的棋子立即回到格子；没在播的不变。
        /// </summary>
        public void StopEffects()
        {
            m_iconBounce?.Kill();
            m_rebound?.Kill();
            m_mergeHalo.Stop();
            m_mergeBurst.Stop();
            m_landingRing.Stop();
            m_highTierLanding.Stop();
            StopMaskUnlock();
            StopHint();
            HideMergeHint();
            ReturnHome();
            Item.gameObject.SetActive(m_pieceShown);
        }

        private void StopHint()
        {
            StopHintPunch();
            StopHintParticles();
        }

        private void StopHintPunch()
        {
            m_hintPunch?.Kill();
            m_hintPunch = null;
        }

        private void StopHintParticles()
        {
            m_hintTimer?.Kill();
            m_hintTimer = null;
            m_originHint.SetActive(false);
        }

        /// <summary>
        /// 来源 SlotViewMono.PlayDayMaskUnlockAnimation：遮罩解开时在格子上播一次桌布翻开帧动画，播完收起；正在播时从头重播。
        /// 返回的任务在播完或被 <see cref="StopEffects"/> 停下时完成。
        /// </summary>
        public UniTask PlayMaskUnlockAsync()
        {
            StopMaskUnlock();
            var unlocked = m_maskUnlocked = new UniTaskCompletionSource();
            m_goMaskUnlockAnim.SetActive(true);
            m_maskUnlockAnim.PlayOnce(StopMaskUnlock);
            return unlocked.Task;
        }

        /// <summary>停掉并收起遮罩翻开动画，等它的任务随即完成；没在播时不变。</summary>
        private void StopMaskUnlock()
        {
            m_maskUnlockAnim.Stop();
            m_goMaskUnlockAnim.SetActive(false);
            var unlocked = m_maskUnlocked;
            m_maskUnlocked = null;
            unlocked?.TrySetResult();
        }

        /// <summary>
        /// 来源 Item.prefab 点击反馈 Play_3（fx_chesslauncher_jump_001）：图标缩放约 0.083 秒到 1.1 倍、约 0.233 秒回到 1 倍，
        /// 每次有效点按从头播；正在播的提示抖动先停掉（两者都改图标缩放），提示粒子照常。没有棋子或被遮罩盖住时不弹。
        /// </summary>
        public void PlayTap()
        {
            if (!m_pieceShown || Mask.gameObject.activeSelf)
                return;

            HideMergeHint();
            StopHintPunch();
            PlayIconBounce(s_tapScaleX, s_tapScaleY, TAP_SECONDS);
        }

        /// <summary>按住可以长按的发射器：图标按 <paramref name="scale"/>（秒 → 倍数）缩小并停在末尾，直到回弹、松开或拿起。</summary>
        public void PressEmitter(AnimationCurve scale)
        {
            PlayEmitterBounce(scale);
            m_iconBounce.SetAutoKill(false);
        }

        /// <summary>发射器发出一件或点按松手：图标按 <paramref name="scale"/>（秒 → 倍数）回弹一次。</summary>
        public void PlayEmitterBounce(AnimationCurve scale)
        {
            HideMergeHint();
            StopHintPunch();
            PlayIconBounce(scale, scale, scale[scale.length - 1].time);
        }

        /// <summary>按着的发射器没发就作废：图标直接回到 1 倍。</summary>
        public void ReleaseEmitter() => m_iconBounce?.Kill();

        /// <summary>
        /// 发射器产物落地（来源 BoardPresentation.PlayEmitterSuccess）：棋子后层播一圈光环，图标播普通落地回弹 Play_2（约 0.583 秒）。
        /// 两者都不锁格；回弹被新的点按、拿起或飞入打断。
        /// </summary>
        public void PlayEmitterLanded()
        {
            PlayLandingRing();
            PlayIconBounce(s_landedScaleX, s_landedScaleY, LANDED_SECONDS);
        }

        /// <summary>
        /// 从临时奖励仓取出的棋子落到这一格：图标按 <paramref name="scale"/>（落地后的秒数 → 倍数）放大一下。不锁格，打断同落地回弹。
        /// </summary>
        public void PlayTaken(Func<float, float> scale, float seconds) => PlayIconBounce(time =>
        {
            float size = scale(time);
            return new Vector3(size, size, 1f);
        }, seconds);

        // 图标按来源动画片段的 x、y 缩放曲线播一次。
        private void PlayIconBounce(AnimationCurve scaleX, AnimationCurve scaleY, float seconds) =>
            PlayIconBounce(time => new Vector3(scaleX.Evaluate(time), scaleY.Evaluate(time), 1f), seconds);

        // 替换正在播的点按反馈或落地回弹；停下时回到 1 倍。
        private void PlayIconBounce(Func<float, Vector3> scale, float seconds)
        {
            m_iconBounce?.Kill();
            var piece = m_imgPiece.transform;
            m_iconBounce = DOVirtual.Float(0f, seconds, seconds, time => piece.localScale = scale(time))
                .SetEase(Ease.Linear).SetTarget(piece).SetLink(gameObject).OnKill(() => piece.localScale = Vector3.one);
        }

        /// <summary>
        /// 有来源格的产物飞入这一格（来源 ItemViewMono.FlyFromWorldPos，轨迹与缩放见 <see cref="MergeBoardFlight"/>）：
        /// 从世界坐标 <paramref name="from"/>（来源格中心）出发，发射走抛物线，合成额外掉落走直线并在余程 25% 时起播光晕。
        /// 飞行中这一格还显示落地前的内容，棋子节点借来画产物（图标 <paramref name="icon"/>，<paramref name="bubble"/> 时罩着气泡，保持静止首姿），
        /// 挂在飞行层、不挡点击。补间被杀掉（播完、跳到终态、格子换内容）时棋子挂回格子、图标回到 1 倍，
        /// 恢复成落地前的显示，由落地的显示接手；被杀后不再改动棋子。
        /// </summary>
        public Tween FlyIn(Vector3 from, bool emitter, Sprite icon, bool bubble, RectTransform flyLayer)
        {
            ReturnHome();
            m_iconBounce?.Kill();
            Vector2 start = rectTransform.InverseTransformPoint(from) - rectTransform.InverseTransformPoint(m_itemParent.position);
            var size = rectTransform.rect.size;
            var flight = emitter
                ? MergeBoardFlight.Emitter(start.x, start.y, size.x, size.y)
                : MergeBoardFlight.Drop(start.x, start.y, flyLayer.lossyScale.x / rectTransform.lossyScale.x);

            var piece = m_imgPiece.transform;
            bool iconShown = m_imgPiece.enabled, bubbleShown = m_rectBubble.gameObject.activeSelf;
            var shownIcon = m_imgPiece.sprite;
            var shownColor = m_imgPiece.color;
            Item.gameObject.SetActive(true);
            m_imgPiece.sprite = icon;
            m_imgPiece.enabled = icon != null;
            m_imgPiece.color = Color.white;
            m_rectBubble.gameObject.SetActive(bubble);
            m_canvasGroup.blocksRaycasts = false;
            AttachFly(flyLayer);

            // 光晕已起播或这次飞行没有光晕。
            bool haloDone = flight.HaloSeconds < 0f;
            void Pose(float time)
            {
                var pose = flight.Sample(time);
                Item.position = m_itemParent.position + rectTransform.TransformVector(pose.X, pose.Y, 0f);
                piece.localScale = new Vector3(pose.Scale, pose.Scale, 1f);
                if (haloDone || time < flight.HaloSeconds)
                    return;
                haloDone = true;
                PlayHalo();
            }

            Pose(0f);
            Tween flying = null;
            flying = DOVirtual.Float(0f, flight.Seconds, flight.Seconds, Pose)
                .SetEase(Ease.Linear).SetTarget(m_itemParent).SetLink(gameObject)
                .OnKill(() =>
                {
                    if (m_detachedMotion == flying)
                        m_detachedMotion = null;
                    piece.localScale = Vector3.one;
                    AttachHome();
                    m_canvasGroup.blocksRaycasts = true;
                    // 光晕挂在棋子节点下、落地后接着播：在播时不收起节点，免得同帧再显示时粒子从头重播（落地的显示随后接手；
                    // 没有落地时由 StopEffects 按显示内容收起）。
                    Item.gameObject.SetActive(m_pieceShown || m_mergeHalo.Active);
                    m_imgPiece.sprite = shownIcon;
                    m_imgPiece.enabled = iconShown;
                    m_imgPiece.color = shownColor;
                    m_rectBubble.gameObject.SetActive(bubbleShown);
                });
            m_detachedMotion = flying;
            return flying;
        }

        /// <summary>
        /// 来源 ItemViewMono.ShowCanMergeFx：拖动中的棋子悬停在这一格、松手会合成时，显示合成提示粒子，
        /// 图标放大到 1.1 倍并左右摆动循环；已在提示时不重播。
        /// </summary>
        public void ShowMergeHint()
        {
            if (m_mergeHint != null)
                return;

            m_iconBounce?.Kill();
            StopHintPunch();
            var piece = m_imgPiece.transform;
            piece.localScale = Vector3.one;
            piece.localEulerAngles = Vector3.zero;
            m_canMerge.SetActive(true);
            m_mergeHint = DOTween.Sequence()
                .Append(piece.DOScale(MERGE_HINT_SCALE, 2 * MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.Linear))
                .Join(piece.DOLocalRotate(new Vector3(0f, 0f, -MERGE_HINT_ANGLE), 2 * MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.Linear))
                .Append(piece.DOLocalRotate(new Vector3(0f, 0f, MERGE_HINT_ANGLE), 4 * MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.Linear))
                .Append(piece.DOLocalRotate(Vector3.zero, MergeBoardFlight.SOURCE_FRAME).SetEase(Ease.Linear))
                .SetLoops(-1, LoopType.Restart).SetTarget(piece).SetLink(gameObject)
                .OnKill(() =>
                {
                    piece.localScale = Vector3.one;
                    piece.localEulerAngles = Vector3.zero;
                });
        }

        /// <summary>撤销合成提示：收起粒子，图标回到 1 倍、不旋转；没在提示时不变。</summary>
        public void HideMergeHint()
        {
            m_mergeHint?.Kill();
            m_mergeHint = null;
            m_canMerge.SetActive(false);
        }

        /// <summary>
        /// 拿起棋子（来源 ItemViewMono.OnBeginDrag）：棋子挂到飞行层画在其他格子上面，按 <paramref name="config"/> 放大，
        /// 拖动中不挡住指针，松手时才能命中下面的格子。参数只对这一次拖动生效。
        /// 收拢途中再抓时停掉收拢，从当前可见位置接手；停掉的收拢不再改动棋子。正在播的落地回弹随之停下。
        /// </summary>
        public void BeginDrag(RectTransform flyLayer, BoardGestureConfig config)
        {
            // 合成吸引正在播或复位：直接回到格子，从原位拿起。
            if (m_attractMotion != null)
                ReturnHome();
            StopSettle();
            m_iconBounce?.Kill();
            m_dragging = true;
            m_dragConfig = config;
            ShowIdle();
            m_dragVelocity = Vector2.zero;
            m_canvasGroup.blocksRaycasts = false;
            AttachFly(flyLayer);
            // 挂到飞行层后保持原来的显示大小（短屏棋盘整体缩小），再乘拿起倍数。
            Item.localScale *= config.LiftScale;
            var size = rectTransform.rect.size;
            m_dragCell = new Vector2(flyLayer.InverseTransformVector(rectTransform.TransformVector(size.x, 0f, 0f)).magnitude,
                flyLayer.InverseTransformVector(rectTransform.TransformVector(0f, size.y, 0f)).magnitude);
        }

        /// <summary>
        /// 拖动中的棋子中心追向指针（飞行层局部坐标），不保留抓取偏移：每次立即把落后限制在最大落后格数内，
        /// 其余由 <see cref="FollowDrag"/> 逐帧平滑。没有拖起时不动。
        /// </summary>
        public void DragTo(Vector2 pointer)
        {
            if (!m_dragging)
                return;

            m_dragTarget = pointer;
            FollowDrag(0f);
        }

        /// <summary>
        /// 来源 ItemViewMono.AdvanceDragVisual：按 SmoothDamp 平滑追向指针（平滑时间为 0 时直接跟手），
        /// 落后量按格子宽高换算成格数后限制在最大落后格数内。没有拖起时不动。
        /// </summary>
        public void FollowDrag(float deltaTime)
        {
            if (!m_dragging)
                return;

            float smooth = m_dragConfig.FollowSmoothSeconds;
            Vector2 next = m_dragTarget;
            if (smooth > 0f)
            {
                Vector2 current = Item.localPosition;
                next = deltaTime > 0f
                    ? Vector2.SmoothDamp(current, m_dragTarget, ref m_dragVelocity, smooth, Mathf.Infinity, deltaTime)
                    : current;
                var lag = Vector2.ClampMagnitude((next - m_dragTarget) / m_dragCell, m_dragConfig.FollowMaxLagCells);
                next = m_dragTarget + Vector2.Scale(lag, m_dragCell);
            }
            Item.localPosition = next;
        }

        /// <summary>道具瞄准时棋子下面的高亮底。</summary>
        /// <param name="template">高亮底的模板（<see cref="MergeToolPreview.Tile"/>）。</param>
        public void ShowToolTile(bool shown, GameObject template)
        {
            m_toolTile ??= new MergeCellEffect(template, m_tfRearFX, null);
            m_toolTile.SetActive(shown);
        }

        /// <summary>拿着的造型机与另一台合为一体：图标变成左右两台；为假时变回一台。</summary>
        /// <param name="template">右边那台的模板（<see cref="MergeToolPreview.TwinPiece"/>），大小与格子里的棋子相同。</param>
        public void ShowTwin(bool twin, Image template)
        {
            if (m_twinPiece == null)
            {
                if (!twin)
                    return;
                m_twinPiece = UnityEngine.Object.Instantiate(template, m_imgPiece.transform.parent, false);
                m_twinPiece.name = template.name;
                m_twinPiece.transform.SetSiblingIndex(m_imgPiece.transform.GetSiblingIndex() + 1);
            }
            m_twinPiece.sprite = m_imgPiece.sprite;
            m_twinPiece.gameObject.SetActive(twin);
            if (m_idleMotion != null)
            {
                m_twinPiece.enabled = false;
                ShowIdle(ref m_twinIdle, m_twinPiece, twin ? MergeToolIdleKind.HeldStyler : MergeToolIdleKind.None);
            }
            Pose(m_imgPiece.rectTransform, -1);
            Pose(m_twinPiece.rectTransform, 1);

            void Pose(RectTransform piece, int side)
            {
                piece.anchoredPosition = new Vector2(twin ? side * TWIN_OFFSET * rectTransform.rect.width : 0f, 0f);
                piece.localEulerAngles = new Vector3(0f, 0f, twin ? -side * TWIN_ANGLE : 0f);
                piece.localScale = Vector3.one * (twin ? TWIN_SCALE : 1f);
            }
        }

        /// <summary>这一格的造型机被拿走合为一体：棋子先不画，内容不变。</summary>
        public void HidePiece(bool hidden) => m_canvasGroup.alpha = hidden ? 0f : 1f;

        /// <summary>棋子在格子外（拖动中、收拢中或合成吸引中，挂在飞行层）。</summary>
        public bool Detached => Item.parent != m_itemParent;

        /// <summary>
        /// 松手后的收拢（来源 ItemViewMono.StartSlotSettle）：棋子以原大小从世界坐标 <paramref name="from"/>（松手前最后的可见位置）出发，
        /// 到格子中心的剩余距离按 <see cref="MergeBoardSettle"/> 衰减，到终止距离内对齐并挂回格子；起点已在终止距离内直接对齐。
        /// 收拢中画在飞行层、可以再抓（<see cref="BeginDrag"/> 接手）。速度和终止距离取开始时的 <paramref name="config"/>。
        /// </summary>
        public void SettleFrom(Vector3 from, RectTransform flyLayer, BoardGestureConfig config)
        {
            StopSettle();
            KillAttract();
            m_dragging = false;
            ShowIdle();
            m_dragConfig = null;
            m_canvasGroup.blocksRaycasts = true;
            // 先回到格子取原大小，再挂到飞行层保持显示大小。
            AttachHome();
            AttachFly(flyLayer);
            Item.position = from;
            Vector2 start = m_itemParent.InverseTransformPoint(from);
            float speed = config.SettleSpeed;
            float seconds = MergeBoardSettle.Seconds(start.magnitude, speed, config.SettleEndDistance);
            if (seconds <= 0f)
            {
                ReturnHome();
                return;
            }

            Tween settle = null;
            settle = DOVirtual.Float(0f, seconds, seconds,
                    time => Item.position = m_itemParent.TransformPoint(start * MergeBoardSettle.Remaining(speed, time)))
                .SetEase(Ease.Linear).SetTarget(m_itemParent).SetLink(gameObject)
                .OnComplete(() =>
                {
                    // 只有仍是当前收拢时才挂回：被新手势停掉或被新一次收拢替换的旧补间不再改动棋子。
                    if (m_detachedMotion == settle)
                        ReturnHome();
                });
            m_detachedMotion = settle;
        }

        private void StopSettle()
        {
            var settle = m_detachedMotion;
            m_detachedMotion = null;
            settle?.Kill();
        }

        /// <summary>合成吸引在播或正在复位（棋子挂在飞行层）。</summary>
        public bool Attracting => m_attractMotion != null;

        /// <summary>棋子在格子里时的世界位置（格子中心）。</summary>
        internal Vector3 RestPosition => m_itemParent.position;

        /// <summary>
        /// 合成吸引：棋子挂到飞行层（画在其他格子上面，格子本身不动），朝 <paramref name="other"/> 格子中心偏移“位移距离 × 格宽”并放大，
        /// 按 <see cref="MergeBoardAttract"/> 的曲线一轮一轮循环，直到 <see cref="StopAttract"/>。正在播或复位时从当前姿态重新起播；
        /// 拖动、收拢或飞入中的棋子不播。起播前先停掉图标的点按、提示补间和提示粒子，补间与吸引争同一个图标，粒子是吸引不放的一次性特效。
        /// </summary>
        public void PlayAttract(MergeBoardCell other, BoardAttractConfig config, RectTransform flyLayer)
        {
            if (m_dragging || (Detached && m_attractMotion == null))
                return;

            m_iconBounce?.Kill();
            StopHint();
            float from = m_attractProgress;
            if (m_attractMotion == null)
            {
                AttachFly(flyLayer);
                m_attractRest = Item.localScale;
                from = 0f;
            }
            else
                m_attractMotion.Kill();

            var cell = rectTransform;
            var toward = cell.InverseTransformPoint(other.RestPosition) - cell.InverseTransformPoint(RestPosition);
            toward.z = 0f;
            m_attractOffset = cell.TransformVector(toward.normalized * (config.MoveCellRatio * cell.rect.width));
            m_attractPeak = config.PeakScale;
            var seconds = new MergeAttractSeconds(config.PullSeconds, config.ReturnSeconds, config.PulseGapSeconds, config.TailSeconds);
            float round = MergeBoardAttract.RoundSeconds(seconds);
            m_attractMotion = DOVirtual.Float(0f, round, round, time => PoseAttract(MergeBoardAttract.Progress(seconds, time, from)))
                .SetEase(Ease.Linear).SetLoops(-1, LoopType.Restart).OnStepComplete(() => from = 0f)
                .SetUpdate(true).SetTarget(m_itemParent).SetLink(gameObject);
            PoseAttract(from);
        }

        /// <summary>
        /// 停止合成吸引：<paramref name="immediate"/> 为假且 <paramref name="seconds"/> 为正时，棋子从当前位置和大小补间回原位原大小，
        /// 复位期间仍画在其他格子上面，补间结束时挂回格子；否则直接回到格子。没有在播时无效。
        /// </summary>
        public void StopAttract(bool immediate, float seconds)
        {
            if (m_attractMotion == null)
                return;

            if (immediate || seconds <= 0f)
            {
                ReturnHome();
                return;
            }

            m_attractMotion.Kill();
            Tween reset = null;
            reset = m_attractMotion = DOVirtual.Float(m_attractProgress, 0f, seconds, PoseAttract)
                .SetEase(Ease.Linear).SetUpdate(true).SetTarget(m_itemParent).SetLink(gameObject)
                .OnComplete(() =>
                {
                    if (m_attractMotion == reset)
                        ReturnHome();
                });
        }

        // 按进度摆棋子：位置在格子中心上加峰值位移的 progress 倍，大小在原大小上放大到峰值倍数的 progress 处。
        private void PoseAttract(float progress)
        {
            m_attractProgress = progress;
            Item.position = m_itemParent.position + m_attractOffset * progress;
            Item.localScale = m_attractRest * (1f + (m_attractPeak - 1f) * progress);
        }

        private void KillAttract()
        {
            m_attractMotion?.Kill();
            m_attractMotion = null;
            m_attractProgress = 0f;
        }

        /// <summary>棋子立即回到自己的格子中心，恢复原大小并接收射线（拿起或收拢都结束）；已在格子里时不动。</summary>
        public void ReturnHome()
        {
            StopSettle();
            KillAttract();
            if (!m_dragging && !Detached)
                return;

            m_dragging = false;
            ShowIdle();
            m_dragConfig = null;
            AttachHome();
            m_canvasGroup.blocksRaycasts = true;
        }

        /// <summary>
        /// 棋子挂回格子并铺满（Prefab 里是拉伸锚点、零偏移）：挂到飞行层时保持世界大小改过尺寸差，
        /// 不恢复的话棋子的点击区会变成负尺寸或铺满飞行层。
        /// </summary>
        private void AttachHome()
        {
            Item.SetParent(m_itemParent, false);
            Item.SetSiblingIndex(0);
            Item.anchoredPosition = Vector2.zero;
            Item.sizeDelta = Vector2.zero;
            Item.localScale = Vector3.one;
        }

        /// <summary>棋子挂到飞行层最上面，保持世界位置与大小。</summary>
        private void AttachFly(RectTransform flyLayer)
        {
            Item.SetParent(flyLayer, true);
            Item.SetAsLastSibling();
        }
    }
}
