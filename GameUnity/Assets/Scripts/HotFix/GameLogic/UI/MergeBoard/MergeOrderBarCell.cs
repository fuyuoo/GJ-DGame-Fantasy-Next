using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 订单栏单元：临时奖励仓入口、进度卡和订单卡共用一个模板，每个实例只打开其中一种子块（见 <see cref="MergeOrderBar"/>）。
    /// 三种子块的按钮都转给同一个点击回调；订单卡的需求图标另有回调（打开详情页）。
    /// </summary>
    public partial class MergeOrderBarCell
    {
        // 来源 OrdeItem_Logic 的动效按 30fps 的帧数写。
        private const float FRAME_SECONDS = 1f / 30f;
        private static readonly Vector3 s_shakeScale = new(1.15f, 1.3f, 1f);
        private static readonly float[] s_deliverJumps = { 1.2f, 0.8f, 1.1f, 0.9f, 1.05f, 1f };
        private const float DELIVER_JUMP_PAUSE_SECONDS = 2f;

        // 来源 TodayReward 的动画片段（#217 取图说明 7.4）：礼盒循环、完成长条展开与收起。
        private const string GIFT_IDLE = "Img_daygift_idle";
        private const string ALL_DONE_OPEN = "fx_bubble_b_open";
        private const string ALL_DONE_CLOSE = "fx_bubble_b_close";

        private Action m_onClick;
        private Animation m_giftAnimation;
        private Animation m_allDoneAnimation;
        private Vector2 m_giftProgressPosition;
        private Vector2 m_giftProgressSize;
        private Color m_giftProgressColor;
        private int m_giftProgressFontSize;
        private Vector2 m_diaryPlusPosition;
        private MergeOrderRequirement[] m_requirements;
        private MergeOrderReward[] m_rewards;
        // 整张订单卡的触区和点击，见 SetWholeClick。
        private EmptyGraph m_wholeHit;
        private Button m_wholeButton;
        // 显示参数要不要应援星标，和星星是不是已经从这张卡飞走。
        private bool m_assistStar, m_starLaunched, m_starHidden;
        private ParticleSystem[] m_readyParticles;
        // 这次可交付播过光效。
        private bool m_lit;
        // 等着到位庆祝的延时，没有在等时为空或已失效。
        private Tween m_arrival;
        // 绿勾的显隐，见 PlayCameForward；打开订单卡时创建。
        private CanvasGroup m_deliverFade;
        // 只有订单卡有：OpenCard 时创建，销毁时归还骨骼数据引用。
        private MergeOrderRoleSpine m_role;
        private RoleState m_roleState;
        // 角色属于哪一单：异步加载完成时据此核对身份。
        private int m_roleOrderId;
        // 角色加载中收到的反馈只记最新一次，加载完成时兑现。
        private bool m_feedbackPending;

        private enum RoleState
        {
            None,
            Loading,
            Ready,
            Failed
        }

        /// <summary>订单卡：交付的棋子飞向它，完成时弹一下再缩小。</summary>
        public RectTransform Card => m_rectCard;

        /// <summary>这次可交付已经播过光效。</summary>
        public bool Lit => m_lit;

        /// <summary>正滑向前面，到位才庆祝，见 <see cref="PlayCameForward"/>。</summary>
        public bool Arriving => m_arrival.IsActive();

        /// <summary>订单卡的交付按钮（绿勾），不可交付时停用。</summary>
        public RectTransform DeliverButton => (RectTransform)m_btnDeliver.transform;

        /// <summary>临时奖励仓入口的按钮。</summary>
        public RectTransform DepotButton => (RectTransform)m_btnDepot.transform;

        /// <summary>进度卡。</summary>
        public RectTransform ProgressCard => (RectTransform)m_goProgressCard.transform;

        /// <summary>订单卡的需求项，按模板顺序。</summary>
        public IReadOnlyList<MergeOrderRequirement> Requirements => m_requirements;

        /// <summary>订单卡的奖励项，按模板顺序。</summary>
        public IReadOnlyList<MergeOrderReward> Rewards => m_rewards;

        /// <summary>临时奖励仓入口显示的栈顶棋子图标。</summary>
        public Image DepotTop => m_imgDepotTop;

        /// <summary>临时奖励仓入口角标上的数量。</summary>
        public Text DepotCount => m_textDepotCount;

        /// <summary>进度卡的完成长条（来源 <c>alldone_Group_1</c>）：收起补间以它为目标，跳到终态时直接完成。</summary>
        public Transform ProgressAllDone => m_goProgressAllDone.transform;
        public RectTransform DiaryCamera => (RectTransform)m_btnDiaryCamera.transform;
        public RectTransform DiaryLens => m_rectDiaryLens;

        protected override void OnCreate()
        {
            m_requirements = new[]
            {
                CreateWidget<MergeOrderRequirement>(m_itemRequirement0),
                CreateWidget<MergeOrderRequirement>(m_itemRequirement1)
            };
            m_rewards = new[] { CreateWidget<MergeOrderReward>(m_itemReward0), CreateWidget<MergeOrderReward>(m_itemReward1) };
            m_readyParticles = m_goOrderReadyGlow.GetComponentsInChildren<ParticleSystem>(true)
                .Concat(m_goOrderReadyBurst.GetComponentsInChildren<ParticleSystem>(true)).ToArray();
        }

        /// <summary>
        /// 来源 SetFinishBtnActive：可交付时显示交付按钮并循环纵向跳动；不可交付时停跳复位，两个可交付特效一起隐藏。
        /// 特效只由 <see cref="PlayBecameDeliverable"/> 打开，打开页面、恢复后已可交付的卡不补播（同来源门禁）。
        /// </summary>
        /// <param name="still">按钮先不跳：整段表现途中亮起的卡在聚焦，等整段结束再跳。</param>
        public void ShowDeliverable(bool deliverable, bool still)
        {
            var button = m_btnDeliver.transform;
            bool jumps = deliverable && !still;
            if (deliverable == button.gameObject.activeSelf && jumps == DOTween.IsTweening(button))
                return;

            DOTween.Kill(button);
            button.localScale = Vector3.one;
            button.gameObject.SetActive(deliverable);
            if (!deliverable)
            {
                // 还没到位的抖动和微笑也停下，不落到正在交付的卡上。
                DOTween.Kill(m_rectCard);
                m_rectCard.localScale = Vector3.one;
                m_lit = false;
                HideDeliverButton(false);
                StopDeliverableEffects();
                // 失去可交付（含交付锁定）：凑齐的微笑停下回待机；交付锁定时订单栏随后让角色再笑一次。
                StopRoleFeedback();
                return;
            }
            if (still)
                return;

            // 来源 StartFinishBtnLoop：6 段各 4 帧，停 2 秒再循环。
            var jump = DOTween.Sequence().SetTarget(button);
            foreach (float scale in s_deliverJumps)
                jump.Append(button.DOScaleY(scale, 4 * FRAME_SECONDS));
            jump.AppendInterval(DELIVER_JUMP_PAUSE_SECONDS).SetLoops(-1).SetLink(button.gameObject);
        }

        /// <summary>
        /// 来源 PresentFinishableAppearance：订单刚变为可交付时从头播一次光晕彩带与爆光（来源实例两者都不循环），
        /// 再照来源 DoShake 抖一下卡片；卡片还在入场弹出时不抖，不打断弹出。
        /// </summary>
        public void PlayBecameDeliverable()
        {
            PlayReadyLight();
            if (!DOTween.IsTweening(m_rectCard))
                Shake(0);
        }

        /// <summary>整段表现途中亮起：只播光效，卡片在聚焦，不抖。</summary>
        public void PlayReadyLight()
        {
            m_lit = true;
            StopDeliverableEffects();
            // 粒子启用时自己起播。
            m_goOrderReadyGlow.SetActive(true);
            m_goOrderReadyBurst.SetActive(true);
        }

        /// <summary>
        /// 凑齐的卡换到前面，先滑到位再庆祝（策划版 <c>prepareOrders</c>）：角色先回待机，<paramref name="delay"/> 秒后到位，抖一下、笑一次；
        /// 没播过光效的这时播，并调用 <paramref name="lit"/>，绿勾也到位才淡入、才能点。整段表现途中亮起、已经播过光效的不重播。还没到位时再次调用按新的时间等。
        /// </summary>
        public void PlayCameForward(float delay, Action lit)
        {
            DOTween.Kill(m_rectCard);
            Shake(delay);
            StopRoleFeedback();
            bool hides = delay > 0f && !m_lit;
            HideDeliverButton(hides);
            if (hides)
                DOTween.Sequence().SetTarget(m_rectCard).AppendInterval(delay)
                    .Append(m_deliverFade.DOFade(1f, MergeOrderReorder.BUTTON_SECONDS))
                    .OnComplete(() => HideDeliverButton(false)).SetLink(m_rectCard.gameObject);
            m_arrival = DOVirtual.DelayedCall(delay, () =>
            {
                if (!m_lit)
                {
                    PlayReadyLight();
                    lit?.Invoke();
                }
                PlayRoleFeedback();
            }, false).SetTarget(m_rectCard).SetLink(m_rectCard.gameObject);
        }

        private void HideDeliverButton(bool hidden)
        {
            m_deliverFade.alpha = hidden ? 0f : 1f;
            m_deliverFade.blocksRaycasts = !hidden;
        }

        private void Shake(float delay)
        {
            m_rectCard.localScale = Vector3.one;
            DOTween.Sequence().SetTarget(m_rectCard).AppendInterval(delay)
                .Append(m_rectCard.DOScale(s_shakeScale, 6 * FRAME_SECONDS))
                .Append(m_rectCard.DOScale(Vector3.one, 10 * FRAME_SECONDS))
                .SetLink(m_rectCard.gameObject);
        }

        /// <summary>停下并隐藏两个可交付特效：不可交付时，以及跳到终态（恢复、切后台、服务器纠正）时。</summary>
        public void StopDeliverableEffects()
        {
            foreach (var particle in m_readyParticles)
                particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            m_goOrderReadyGlow.SetActive(false);
            m_goOrderReadyBurst.SetActive(false);
        }

        /// <summary>打开临时奖励仓入口；来源的倒计时文字不用。</summary>
        public void OpenDepot(Action onClick)
        {
            m_onClick = onClick;
            m_goDepot.SetActive(true);
            m_goDepotCountdown.SetActive(false);
        }

        /// <summary>打开进度卡（来源 TodayReward），点礼盒时回调。</summary>
        public void OpenProgressCard(Action onClick)
        {
            m_onClick = onClick;
            m_goProgressCard.SetActive(true);
            m_giftAnimation = m_btnProgressGift.GetComponent<Animation>();
            m_allDoneAnimation = m_goProgressAllDone.GetComponent<Animation>();
            m_giftProgressPosition = m_textProgress.rectTransform.anchoredPosition;
            m_giftProgressSize = m_textProgress.rectTransform.sizeDelta;
            m_giftProgressColor = m_textProgress.color;
            m_giftProgressFontSize = m_textProgress.fontSize;
            m_diaryPlusPosition = m_textDiaryPlus.rectTransform.anchoredPosition;
            m_textDiaryPlus.gameObject.SetActive(false);
        }

        /// <summary>来源 TodayReward_Logic：滑条与“已完成 / 总数”，进度夹在 0..总数。</summary>
        public void ShowProgress(int done, int total, bool diary)
        {
            float fraction = total > 0 ? Mathf.Clamp01((float)done / total) : 0f;
            m_goDailyGift.SetActive(!diary);
            m_goDiaryProgress.SetActive(diary);
            m_textProgress.rectTransform.anchoredPosition = diary ? new Vector2(19, -117) : m_giftProgressPosition;
            m_textProgress.rectTransform.sizeDelta = diary ? new Vector2(171, 50) : m_giftProgressSize;
            m_textProgress.color = diary ? Color.white : m_giftProgressColor;
            m_textProgress.fontSize = diary ? 36 : m_giftProgressFontSize;
            m_sliderProgress.value = fraction;
            m_imgDiaryProgressFill.fillAmount = fraction;
            m_textProgress.text = $"{done}/{total}";
        }

        public void PlayDiaryHit()
        {
            ResetDiaryHit();
            m_textDiaryPlus.gameObject.SetActive(true);
            m_textDiaryPlus.color = Color.white;
            DOTween.Sequence().SetTarget(DiaryCamera).SetLink(gameObject)
                .Append(DiaryCamera.DOPunchScale(Vector3.one * .13f, .34f, 1, .3f))
                .Join(m_textDiaryPlus.rectTransform.DOAnchorPos(m_diaryPlusPosition + Vector2.up * 40, .42f))
                .Join(m_textDiaryPlus.DOFade(0, .42f).SetEase(Ease.InQuad))
                .OnComplete(() => m_textDiaryPlus.gameObject.SetActive(false));
        }

        public void ResetDiaryHit()
        {
            DOTween.Kill(DiaryCamera);
            DiaryCamera.localScale = Vector3.one;
            m_textDiaryPlus.rectTransform.anchoredPosition = m_diaryPlusPosition;
            m_textDiaryPlus.gameObject.SetActive(false);
        }

        /// <summary>
        /// 可领取表现：完成长条、礼盒发光与礼盒循环动画（来源片段 <c>Img_daygift_idle</c>）一起显隐。
        /// <paramref name="animate"/> 为真时完成长条播来源展开片段，否则直接展开（恢复、重建）。
        /// 关闭时发光与礼盒循环停下复位；完成长条由 <see cref="CollapseAllDone"/> 收起。
        /// </summary>
        public void ShowClaimable(bool claimable, bool animate)
        {
            m_goProgressGlow.SetActive(claimable);
            var gift = m_btnProgressGift.transform;
            if (claimable)
            {
                m_giftAnimation.Play(GIFT_IDLE);
                DOTween.Kill(m_goProgressAllDone.transform);
                m_goProgressAllDone.SetActive(true);
                m_allDoneAnimation.Stop();
                m_goProgressAllDone.transform.localScale = Vector3.one;
                if (animate)
                    m_allDoneAnimation.Play(ALL_DONE_OPEN);
                return;
            }
            m_giftAnimation.Stop();
            gift.localScale = Vector3.one;
        }

        /// <summary>
        /// 收起完成长条：<paramref name="animate"/> 为真时播来源收起片段，播完隐藏（以完成长条为目标挂一个按游戏时间计时的延时补间，
        /// 跳到终态时由 <see cref="MergeOrderBar.CompleteAnimations"/> 直接完成）；否则直接隐藏。已隐藏时不动。
        /// </summary>
        public void CollapseAllDone(bool animate)
        {
            var allDone = m_goProgressAllDone.transform;
            if (!m_goProgressAllDone.activeSelf || DOTween.IsTweening(allDone))
                return;

            m_allDoneAnimation.Stop();
            if (!animate)
            {
                m_goProgressAllDone.SetActive(false);
                return;
            }
            m_allDoneAnimation.Play(ALL_DONE_CLOSE);
            // 与 Legacy 片段一样按游戏时间计时（不忽略时间缩放），调速时也在片段播完时隐藏。
            DOVirtual.DelayedCall(m_allDoneAnimation[ALL_DONE_CLOSE].length, () => m_goProgressAllDone.SetActive(false), false)
                .SetTarget(allDone).SetLink(m_goProgressAllDone);
        }

        /// <summary>打开订单卡，点交付按钮时回调 <paramref name="onDeliver"/>，点需求图标时用需求棋子 ID 回调 <paramref name="onRequirement"/>。</summary>
        public void OpenCard(Action onDeliver, Action<int> onRequirement, bool showHeartReward)
        {
            m_onClick = onDeliver;
            m_deliverFade = m_btnDeliver.gameObject.AddComponent<CanvasGroup>();
            foreach (var requirement in m_requirements)
                requirement.Init(onRequirement);
            // 挂点上停用的 Image 不绘制，只由模板带上 SkeletonGraphic 材质（直通 alpha）；骨骼数据按订单运行时加载。
            m_role = new MergeOrderRoleSpine(m_imgRole.rectTransform, m_imgRole.material);
            m_goOrderHeartReward.SetActive(showHeartReward);
            m_rectCard.gameObject.SetActive(true);
        }

        /// <summary>奖励后面的应援星标；已经飞走的不再出现。</summary>
        public void ShowAssistStar(bool shown)
        {
            m_assistStar = shown;
            m_goOrderAssistStar.SetActive(shown && !m_starLaunched);
        }

        /// <summary>星标占着位置但看不见，位置照样有效；只改渲染器的不透明度。</summary>
        public void HideAssistStar(bool hidden)
        {
            if (hidden == m_starHidden)
                return;
            m_starHidden = hidden;
            foreach (var graphic in m_goOrderAssistStar.GetComponentsInChildren<Graphic>(true))
                graphic.canvasRenderer.SetAlpha(hidden ? 0f : 1f);
        }

        /// <summary>星标飞走：收起它，给出图标的世界坐标；没有星标时返回 false。</summary>
        public bool LaunchAssistStar(out Vector3 from)
        {
            if (!TryGetAssistStar(out from))
                return false;
            m_starLaunched = true;
            ShowAssistStar(m_assistStar);
            return true;
        }

        /// <summary>星标图标的世界坐标；没有星标时返回 false。</summary>
        public bool TryGetAssistStar(out Vector3 position)
        {
            position = m_imgOrderAssistStar.transform.position;
            return m_goOrderAssistStar.activeSelf;
        }

        /// <summary>跳到终态：交付被撤回时这张卡还在，星标照显示参数恢复。</summary>
        public void ResetAssistStar()
        {
            m_starLaunched = false;
            ShowAssistStar(m_assistStar);
        }

        /// <summary>
        /// 打开时，点订单卡上没有按钮的地方（角色、托盘、奖励）也打开第一项需求的详情，需求图标和交付按钮照旧；
        /// 平时这些地方不接点击。第一次打开时才加触区。
        /// </summary>
        public void SetWholeClick(bool on)
        {
            if (m_wholeButton == null)
            {
                if (!on)
                    return;
                m_wholeHit = m_rectCard.gameObject.AddComponent<EmptyGraph>();
                m_wholeButton = m_rectCard.gameObject.AddComponent<Button>();
                m_wholeButton.transition = Selectable.Transition.None;
                m_wholeButton.onClick.AddListener(m_requirements[0].Open);
            }
            m_wholeHit.enabled = m_wholeButton.enabled = on;
        }

        /// <summary>已为某一单请求过角色（加载中、已显示或失败）：订单栏据此只在卡片第一次进入视口时请求。</summary>
        public bool RoleRequested => m_roleState != RoleState.None;

        /// <summary>
        /// 加载订单 <paramref name="orderId"/> 的顾客角色并循环待机；同一单重复调用不重载，换成别的单时旧结果作废。
        /// 配置或资源有错时不显示角色（错误日志由查表或加载处记一条，写明订单、角色与失败项），需求与交付照常可用；
        /// 卡片销毁后晚到的加载结果直接归还。
        /// </summary>
        public void ShowRole(int orderId)
        {
            if (RoleRequested && orderId == m_roleOrderId)
                return;
            m_roleOrderId = orderId;
            LoadRole(orderId).Forget();
        }

        private async UniTaskVoid LoadRole(int orderId)
        {
            m_feedbackPending = false;
            var role = MergeOrderRoleConfigMgr.Instance.Of(orderId);
            if (role == null)
            {
                m_role.Clear();
                m_roleState = RoleState.Failed;
                return;
            }

            m_roleState = RoleState.Loading;
            bool loaded = await m_role.LoadAsync(role, $"订单 {orderId}", gameObject.GetCancellationTokenOnDestroy());
            // 异步完成后核对身份：卡片期间换成了别的单，这次结果已由 LoadAsync 归还，状态归新的请求。
            if (orderId != m_roleOrderId)
                return;
            m_roleState = loaded ? RoleState.Ready : RoleState.Failed;
            if (loaded && m_feedbackPending)
            {
                m_feedbackPending = false;
                m_role.PlayFeedback();
            }
        }

        /// <summary>
        /// 顾客角色从头播一次反馈（微笑），播完回待机：订单刚变为可交付、交付刚被本地接受时由订单栏调用。
        /// 角色还在加载时只记下这一次，加载完成时播；没有请求加载或加载失败时不播。
        /// </summary>
        public void PlayRoleFeedback()
        {
            if (m_roleState == RoleState.Ready)
                m_role.PlayFeedback();
            else
                m_feedbackPending = m_roleState == RoleState.Loading;
        }

        /// <summary>停下没播完的反馈并回待机，丢掉加载中记下的反馈：失去可交付、跳到终态（恢复、切后台、纠正）时。只用于订单卡。</summary>
        public void StopRoleFeedback()
        {
            m_feedbackPending = false;
            m_role.StopFeedback();
        }

        // 仓入口、进度卡和模板没有角色。
        protected override void OnDestroy() => m_role?.Clear();

        private partial void OnClickDeliverBtn() => m_onClick();

        private partial void OnClickDepotBtn() => m_onClick();

        private partial void OnClickProgressGiftBtn() => m_onClick();
        private partial void OnClickDiaryCameraBtn() => m_onClick();
    }
}
