using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的横向订单栏，从左到右是临时奖励仓入口、进度卡和订单卡。
    /// 每个单元都是从窗口的模板 <c>m_itemOrderBarCell</c> 克隆的 <see cref="MergeOrderBarCell"/>，只打开其中一种子块。
    /// 显示内容全部来自 <see cref="MergeBoardViewData"/>。
    /// </summary>
    internal sealed class MergeOrderBar
    {
        // 合成链详情页的订单状态底板。
        public const string ORDER_PARTIAL = "p_s_game_order_undone";
        public const string ORDER_READY = "p_s_game_order_finish";
        // 主稿 1080 宽度下，仓、礼盒、首单依次从 x=11、180、454 开始，订单步距 373（托盘宽 341、间距 32）。
        private const float LEFT = 11f;
        private const float GAP = 32f;
        private const float DEPOT_WIDTH = 160f;
        private const float PROGRESS_WIDTH = 270f;
        private const float CARD_WIDTH = 341f;
        private const float PITCH = CARD_WIDTH + GAP;
        // 奖励条右缘伸出托盘的宽度：卡片可见范围是托盘加它，内容总宽和进入视口的判定都按可见范围算。
        private const float CARD_OVERHANG = 17f;
        // 滑到完整露出时托盘离屏幕边的距离：策划版按卡宽 360 居中算。
        private const float REVEAL_MARGIN = 9.5f;
        // 交付后的补位；凑齐后的换位按 MergeOrderReorder。
        private const float SHIFT_SECONDS = 0.25f;
        private const float ENTER_SECONDS = 0.3f;
        private const float ENTER_STAGGER_SECONDS = 0.08f;
        private const float COMPLETE_POP_SECONDS = 0.2f;
        private const float COMPLETE_SHRINK_SECONDS = 0.2f;
        // 来源音效（spec #216）：今日进度显示值加一、进入可领取。
        private const int SOUND_PROGRESS = 1100057;
        private const int SOUND_CLAIMABLE = 1100058;
        // 策划先行版 orderReady（#625）：有订单凑齐、亮起绿勾。
        private const int SOUND_ORDER_READY = 1100398;

        private sealed class Card
        {
            public MergeOrderBarCell Widget;
            public RectTransform Cell;
            public RectTransform Body;
            /// <summary>整张卡的不透明度，见 <see cref="FadePassed"/>。</summary>
            public CanvasGroup Fade;
            /// <summary>卡片上次排到的位置，见 <see cref="Place"/>。</summary>
            public float X = float.NaN;
            /// <summary>卡片上次显示的内容；订单表的额外奖励不变、金币随需求变，所以比较需求、进度、可交付和货架在售标记。</summary>
            public MergeOrderViewData Shown;
            /// <summary>凑齐时日程窗口开着：之后滑到位、窗口已经关了也不补响。</summary>
            public bool Silent;
        }

        private readonly UIBase m_owner;
        private readonly MergeOrderBarCell m_template;
        private readonly RectTransform m_content;
        private readonly ScrollRect m_scroll;
        private readonly MergeOrderBarCell m_depot;
        private readonly CancellationToken m_destroyToken;
        private readonly Action<int> m_deliver;
        private readonly Action<int, int> m_openRequirement;
        // 按订单 ID 索引：同一天订单 ID 不重复。
        private readonly Dictionary<int, Card> m_cards = new();
        // 临时提到压暗层之上的订单卡，见 Raise。
        private readonly List<Canvas> m_raised = new();
        private readonly MergeOrderBarCell m_progress;
        // 进度卡上次显示的状态与已完成数：变化时才刷新，并按它判断是否播音效。
        private MergeProgressCard m_progressCard = MergeProgressCard.Hidden;
        private int m_progressDone = -1;
        private int m_progressTotal = -1;
        private bool m_diary;
        private int m_day;
        // 临时奖励仓入口上次显示的棋子，变了才换图。
        private int m_depotTopPiece;
        // 临时奖励仓入口和进度卡上次排到的位置，见 Place。
        private float m_depotX = float.NaN;
        private float m_progressX = float.NaN;
        // 第一张订单排到的位置。
        private float m_firstCardX;
        // 滑向引导目标的补间，还没滑过时为空；播完或被中断后再停它无效。
        private Tween m_slide;
        // 有订单刚变为可交付时，列表滑回最前的补间。
        private Tween m_toFront;
        private bool m_rendered;
        // 上一次显示的数据，“将到”时按它重新排位。
        private MergeBoardViewData m_last;
        // 奖励棋子快飞到临时奖励仓（来源 ShowIncoming）：仓空时入口以空仓外观提前出现，见 ShowDepotIncoming。
        private bool m_depotIncoming;
        // 换位中正往前走的卡，没有换位时为空；让位的补间以它为目标，见 FadePassed。
        private readonly List<Card> m_passing = new();
        // 它们此刻的位置，每帧重填。
        private readonly List<float> m_passingSlots = new();
        private static readonly EaseFunction s_reorderEase = (time, duration, _, _) => MergeOrderReorder.Ease(time / duration);

        /// <param name="owner">棋盘页窗口：订单栏单元 Widget 挂在它下面。</param>
        /// <param name="template">订单栏单元模板（窗口的 <c>m_itemOrderBarCell</c>）。</param>
        /// <param name="scroll">订单栏的滚动列表（窗口的 <c>m_rectOrderScroll</c>）：滚动时给新进入视口的卡加载角色，视口宽度取它。</param>
        /// <param name="content">滚动列表的内容节点，单元克隆到它下面。</param>
        /// <param name="destroyToken">棋盘页的销毁令牌：图标异步加载，窗口销毁后不再设置。</param>
        /// <param name="claimReward">点临时奖励仓入口：仓是栈，领取显示的那一个。</param>
        /// <param name="deliver">点订单卡上的交付按钮，参数是订单在当天序列里的位置。</param>
        /// <param name="tapProgress">点进度卡，去向由界面逻辑按进度卡状态决定。</param>
        /// <param name="openRequirement">点订单卡的需求图标，参数是订单 ID 和需求棋子 ID（打开详情页）。</param>
        public MergeOrderBar(UIBase owner, GameObject template, ScrollRect scroll, RectTransform content, CancellationToken destroyToken,
            Action claimReward, Action<int> deliver, Action tapProgress, Action<int, int> openRequirement)
        {
            m_owner = owner;
            m_template = owner.CreateWidget<MergeOrderBarCell>(template);
            m_content = content;
            m_destroyToken = destroyToken;
            m_deliver = deliver;
            m_openRequirement = openRequirement;
            // 来源运行态：列表内容贴视口左下角。
            m_content.anchorMin = m_content.anchorMax = m_content.pivot = Vector2.zero;
            m_content.anchoredPosition = Vector2.zero;
            m_content.sizeDelta = new Vector2(0f, m_template.rectTransform.rect.height);
            // 滚动（手滑、惯性、回到最前）时给新进入视口的订单卡加载角色。
            m_scroll = scroll;
            m_scroll.onValueChanged.AddListener(_ => ShowVisibleRoles(m_content.anchoredPosition.x));
            m_depot = CreateCell("MergeRewardDepot", DEPOT_WIDTH);
            m_depot.rectTransform.anchoredPosition = new Vector2(LEFT, 0f);
            m_depot.OpenDepot(claimReward);
            m_depot.gameObject.SetActive(false);
            m_progress = CreateCell("MergeProgressCard", PROGRESS_WIDTH);
            m_progress.OpenProgressCard(tapProgress);
            m_progress.gameObject.SetActive(false);
        }

        /// <summary>
        /// 临时奖励仓入口的栈顶棋子图标：入仓的奖励棋子飞向它，领取的棋子从它飞出。不取入口单元本身：单元轴心在左下角。
        /// </summary>
        public Transform Depot => m_depot.DepotTop.transform;

        /// <summary>订单卡的位置：交付的棋子飞向它，完成时它弹一下再缩小。卡片不在栏里时返回空。</summary>
        public Transform CardOf(int orderId) => m_cards.TryGetValue(orderId, out var card) ? card.Body : null;

        /// <summary>引导目标在订单栏里的节点：整张卡、交付按钮、第一项需求、仓入口或进度卡。订单不在栏里时为空，节点可能没有显示。</summary>
        public RectTransform GuideNode(MergeGuideTarget target)
        {
            switch (target.Kind)
            {
                case MergeGuideTargetKind.Depot:
                    return m_depot.DepotButton;
                case MergeGuideTargetKind.ProgressCard:
                    return m_progress.ProgressCard;
            }
            if (!m_cards.TryGetValue(target.Id, out var card))
                return null;
            return target.Kind switch
            {
                MergeGuideTargetKind.OrderDeliver => card.Widget.DeliverButton,
                MergeGuideTargetKind.OrderNeed => card.Widget.Requirements[0].rectTransform,
                _ => card.Body
            };
        }

        /// <summary>订单栏正在滑动：自动滑动、惯性或订单卡补位还没结束。</summary>
        public bool Sliding
        {
            get
            {
                // 按住再松手后，ScrollRect 会留着一个接近 0 的速度不清掉。
                if (Mathf.Abs(m_scroll.velocity.x) >= 1f || DOTween.IsTweening(m_content))
                    return true;
                foreach (var card in m_cards.Values)
                {
                    if (DOTween.IsTweening(card.Cell))
                        return true;
                }
                return false;
            }
        }

        /// <summary>屏幕上的这一点落在订单栏里。</summary>
        public bool Contains(Vector2 screenPoint, Camera camera) =>
            RectTransformUtility.RectangleContainsScreenPoint(m_scroll.viewport, screenPoint, camera);

        /// <summary>屏幕上这一点的订单卡的订单 ID，没有为 0；只认卡片在视口里露出的部分。</summary>
        public int OrderAt(Vector2 screenPoint, Camera camera)
        {
            if (!Contains(screenPoint, camera))
                return 0;
            foreach (var pair in m_cards)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(pair.Value.Body, screenPoint, camera))
                    return pair.Key;
            }
            return 0;
        }

        /// <summary>
        /// 整盘锁定（整段表现播放中）时手指滑不动订单栏，解锁后恢复。只停手指和惯性，程序的滑动照常，滚动部件也照常通知新进入视口的卡。
        /// </summary>
        public void Lock(bool locked)
        {
            if (m_scroll.horizontal != locked)
                return;
            m_scroll.horizontal = !locked;
            // 停用再启用一次，丢掉正在进行的拖动：否则解锁后手指再动，会按锁定前的起点跳过去。
            m_scroll.enabled = false;
            m_scroll.enabled = true;
        }

        /// <summary>
        /// 玩家按住了订单栏：滑向引导目标的就地停下，让给手指。整盘锁定时手指滑不动，不停。订单刚备齐时回到最前的那种滑动不受影响。
        /// </summary>
        public void StopSlide()
        {
            if (m_scroll.horizontal)
                m_slide?.Kill();
        }

        /// <summary>
        /// 滑到引导目标：订单滑到第一张订单平时的位置，临时奖励仓和进度卡滑回最前（策划版 scrollOrders）。已经在位时不动。
        /// </summary>
        public void SlideTo(MergeGuideTarget target, float seconds, Ease ease)
        {
            float offset = m_cards.TryGetValue(target.Id, out var card) ? card.X - m_firstCardX : 0f;
            float to = -Mathf.Clamp(offset, 0f, Mathf.Max(0f, m_content.rect.width - m_scroll.viewport.rect.width));
            if (Mathf.Abs(to - m_content.anchoredPosition.x) <= 1f)
                return;
            DOTween.Kill(m_content);
            m_scroll.StopMovement();
            m_slide = m_content.DOAnchorPosX(to, seconds).SetEase(ease).SetLink(m_content.gameObject);
        }

        /// <summary>立即回到最前，停下正在进行的滑动和惯性（策划版 scrollOrders(0)）。</summary>
        public void ReturnToFront()
        {
            DOTween.Kill(m_content);
            m_scroll.StopMovement();
            m_content.anchoredPosition = new Vector2(0f, m_content.anchoredPosition.y);
        }

        /// <summary>
        /// 这几张订单卡没有一张完整露出时，滑到最近的一张；已有一张完整露出时停在原处（策划版 focusButterflyOrders）。
        /// 刚变为可交付的订单正让订单栏滑回最前时不打断它。返回滑完后内容节点的位置。
        /// </summary>
        public float Reveal(IReadOnlyList<int> orderIds, float seconds, Ease ease)
        {
            if (m_toFront.IsActive())
                return 0f;

            // 惯性和引导的滑动停下，免得露出的卡又滑走。
            DOTween.Kill(m_content);
            m_scroll.StopMovement();
            var cards = m_cards.Where(pair => orderIds.Contains(pair.Key)).Select(pair => pair.Value.X).OrderBy(x => x);
            if (MergeOrderReveal.Target(cards, m_content.anchoredPosition.x, m_content.rect.width, m_scroll.viewport.rect.width, CARD_WIDTH,
                    REVEAL_MARGIN) is not { } to)
                return m_content.anchoredPosition.x;
            m_slide = m_content.DOAnchorPosX(to, seconds).SetEase(ease).SetLink(m_content.gameObject);
            return to;
        }

        /// <summary>订单卡上这种需求棋子的图标中心，世界坐标；订单或需求不在栏里时为空。</summary>
        public Vector3? RequirementOf(int orderId, int pieceId)
        {
            if (!m_cards.TryGetValue(orderId, out var card) || card.Shown == null)
                return null;
            for (int i = 0; i < card.Shown.Requirements.Count; i++)
            {
                if (card.Shown.Requirements[i].PieceId != pieceId)
                    continue;
                var rect = card.Widget.Requirements[i].rectTransform;
                return rect.TransformPoint(rect.rect.center);
            }
            return null;
        }

        /// <summary>
        /// 把这几张订单卡从 <paramref name="sortingOrder"/> 起各排一层，盖过棋盘页的压暗层，直到 <see cref="Lower"/>。期间卡片不接点击。
        /// 越靠近视口中间的越在上面：屏幕外的卡亮起时，光不会盖在露出的卡上。返回再往上一层的次序。
        /// </summary>
        /// <param name="content">内容节点停下时的位置，见 <see cref="Reveal"/>。</param>
        public int Raise(IReadOnlyList<int> orderIds, int sortingOrder, float content)
        {
            Lower();
            float middle = (m_scroll.viewport.rect.width - CARD_WIDTH) / 2 - content;
            foreach (var card in m_cards.Where(pair => orderIds.Contains(pair.Key)).Select(pair => pair.Value)
                         .OrderByDescending(card => Mathf.Abs(card.X - middle)))
            {
                var channels = card.Cell.GetComponentInParent<Canvas>().rootCanvas.additionalShaderChannels;
                var canvas = card.Cell.gameObject.AddComponent<Canvas>();
                canvas.overrideSorting = true;
                canvas.sortingOrder = sortingOrder++;
                canvas.additionalShaderChannels = channels;
                m_raised.Add(canvas);
            }
            return sortingOrder;
        }

        /// <summary>提起的订单卡放回原来的层次；没有提起时不变。</summary>
        public void Lower()
        {
            foreach (var canvas in m_raised)
            {
                // 立刻去掉：接连用两次时，同一帧里又要给同一张卡加上。
                if (canvas != null)
                    UnityEngine.Object.DestroyImmediate(canvas);
            }
            m_raised.Clear();
        }

        /// <summary>只有订单 <paramref name="orderId"/> 整张卡都能点开详情，为空时都只有需求图标能点。</summary>
        public void OpenWholeCard(int? orderId)
        {
            foreach (var pair in m_cards)
                pair.Value.Widget.SetWholeClick(pair.Key == orderId);
        }

        /// <summary>数据里各订单卡的根节点，按订单顺序；不在栏里的订单跳过。开局入场缩放它们。</summary>
        public List<RectTransform> CardBodies(MergeBoardViewData data)
        {
            var bodies = new List<RectTransform>();
            foreach (var order in data.Orders)
            {
                if (m_cards.TryGetValue(order.OrderId, out var card))
                    bodies.Add(card.Body);
            }
            return bodies;
        }

        public RectTransform DiaryCamera => m_progress.DiaryCamera;
        public RectTransform DiaryLens => m_diary && m_progress.gameObject.activeInHierarchy ? m_progress.DiaryLens : null;
        public void PlayDiaryHit() => m_progress.PlayDiaryHit();

        /// <summary>
        /// 订单卡上各奖励图标此刻的位置，按订单奖励顺序：订单完成时第 i 条奖励从第 i 个图标飞出。
        /// 卡片不在栏里时为空。
        /// </summary>
        public Vector3[] RewardIconsOf(int orderId)
        {
            if (!m_cards.TryGetValue(orderId, out var card) || card.Shown == null)
                return Array.Empty<Vector3>();
            var rewards = card.Widget.Rewards;
            var points = new Vector3[Math.Min(card.Shown.Rewards.Count, rewards.Count)];
            for (int i = 0; i < points.Length; i++)
                points[i] = rewards[i].Icon.position;
            return points;
        }

        /// <summary>
        /// 应援星从订单卡上起飞：收起卡上的星标，给出它的世界坐标和相对设计坐标的缩放。卡片不在栏里、没有星标或已经飞走时返回 false。
        /// </summary>
        public bool LaunchAssistStar(int orderId, out Vector3 from, out float scale)
        {
            from = default;
            scale = m_content.lossyScale.x / m_owner.rectTransform.lossyScale.x;
            return m_cards.TryGetValue(orderId, out var card) && card.Widget.LaunchAssistStar(out from);
        }

        /// <summary>栏里从左数第 <paramref name="index"/> 张订单卡上应援星标的世界坐标；没有这张卡、没有星标或卡片中心在视口外时返回 false。</summary>
        public bool AssistStarAt(int index, out Vector3 position)
        {
            position = default;
            if (m_last == null || index >= m_last.Orders.Count || !m_cards.TryGetValue(m_last.Orders[index].OrderId, out var card))
                return false;
            var view = m_scroll.viewport;
            float x = view.InverseTransformPoint(card.Body.position).x;
            return x >= view.rect.xMin && x <= view.rect.xMax && card.Widget.TryGetAssistStar(out position);
        }

        /// <summary>同 <see cref="AssistStarAt"/>，卡片在视口外也给出；应援解锁演出按星标自己的位置判断离没离屏。</summary>
        public bool AssistStarSpot(int index, out Vector3 position)
        {
            position = default;
            return m_last != null && index < m_last.Orders.Count && m_cards.TryGetValue(m_last.Orders[index].OrderId, out var card) &&
                card.Widget.TryGetAssistStar(out position);
        }

        /// <summary>
        /// 来源 RewardDepot ShowIncoming：奖励棋子快到临时奖励仓时，仓里没有显示的棋子就让入口以空仓外观提前出现
        /// （入口可见、栈顶图标与数量隐藏，按正常布局排位）；仓里已有显示的棋子时外观不变。
        /// 入口显示出棋子（落地后重新显示）或跳到终态时结束。
        /// </summary>
        public void ShowDepotIncoming()
        {
            if (m_depotIncoming)
                return;
            m_depotIncoming = true;
            if (m_last != null && m_last.DepotCount == 0)
                Layout(m_last, false);
        }

        /// <summary>
        /// 订单栏自己启动的补间（入场、滑动补位、列表回滚、完成长条收起）直接完成，可交付特效停下隐藏，下一次刷新各单元直接就位。
        /// 切后台、快照恢复、读档时订单栏按完整状态重建，不再播过渡。
        /// </summary>
        public void CompleteAnimations()
        {
            DOTween.Complete(m_content);
            DOTween.Complete(m_progress.ProgressAllDone);
            m_progress.ResetDiaryHit();
            foreach (var card in m_cards.Values)
            {
                DOTween.Complete(card.Cell);
                DOTween.Complete(card.Body);
                card.Widget.StopDeliverableEffects();
                card.Widget.StopRoleFeedback();
                card.Widget.ResetAssistStar();
            }
            StopPassing();
            m_rendered = false;
            m_depotIncoming = false;
        }

        private MergeOrderBarCell CreateCell(string name, float width)
        {
            var cell = m_owner.CreateWidgetByPrefab<MergeOrderBarCell>(m_template.gameObject, m_content);
            cell.gameObject.name = name;
            var rect = cell.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.sizeDelta = new Vector2(width, m_content.rect.height);
            return cell;
        }

        public void Render(MergeBoardViewData data)
        {
            m_last = data;
            if (data.DepotCount > 0)
                m_depotIncoming = false;
            Layout(data, true);
        }

        /// <param name="fresh">这次显示来自整体重算；为假时只按上次的数据重新排位（“将到”），不重播刚变为可交付和列表回滚。</param>
        private void Layout(MergeBoardViewData data, bool fresh)
        {
            bool incoming = m_depotIncoming && data.DepotCount == 0;
            bool depotVisible = data.DepotCount > 0 || incoming;
            m_depot.gameObject.SetActive(depotVisible);
            m_depot.DepotTop.gameObject.SetActive(!incoming);
            if (data.DepotCount > 0)
            {
                if (data.DepotTopPiece != m_depotTopPiece)
                {
                    m_depotTopPiece = data.DepotTopPiece;
                    m_depot.DepotTop.SetSprite(MergeIcons.Piece(data.DepotTopPiece), cancellationToken: m_destroyToken);
                }
                m_depot.DepotCount.text = data.DepotCount.ToString();
            }
            // 还没有棋盘状态时不排订单，也不显示进度卡。
            m_progress.gameObject.SetActive(data.ProgressCard is not (MergeProgressCard.Hidden or MergeProgressCard.Schedule));
            if (data.Cells.Length == 0)
                return;

            // 换天或整体重建：前一天的订单卡全部换掉。
            if (data.Day != m_day)
            {
                foreach (var card in m_cards.Values)
                    DestroyCard(card);
                m_cards.Clear();
                m_day = data.Day;
            }

            var shown = new HashSet<int>();
            float x = LEFT;
            if (depotVisible)
            {
                Place(m_depot.rectTransform, ref m_depotX, x, false);
                x += DEPOT_WIDTH + 9f;
            }

            if (data.ProgressCard != MergeProgressCard.Hidden)
            {
                ShowProgress(data);
                Place(m_progress.rectTransform, ref m_progressX, x, false);
                x += PROGRESS_WIDTH + 4f;
            }

            m_firstCardX = x;
            // 栏里已有的卡凑齐、换到前面：全部卡和订单栏按同一段时长滑到位，都已在位时为 0；不是换位时为空。
            float? reorder = fresh && m_rendered ? ReorderSeconds(data.Orders) : null;
            if (reorder != null)
                StopPassing();
            int entering = 0;
            bool scrollToFront = false;
            // 这次重算里刚变为可交付或交付刚被接受的卡：排位定下后，本次自动排位途中进入视口的让角色笑一次。
            var smiles = new List<Card>();
            // 滑到位再庆祝的卡：换位时刚凑齐的，上一次换位还没到位的，和整段表现途中亮起、现在才排到前面的。
            var forward = new List<Card>();
            // 提示音跟着光效走，几张一起亮只响一声。
            bool chimes = false;
            foreach (var order in data.Orders)
            {
                shown.Add(order.OrderId);
                bool created = !m_cards.TryGetValue(order.OrderId, out var card);
                if (created)
                    m_cards[order.OrderId] = card = CreateCard(order, data.OrderDayHasSchedule);
                bool became = fresh && order.BecameDeliverable;
                if (became)
                    card.Silent = StarScheduleUI.Showing;
                scrollToFront |= fresh && order.ComesForward && m_rendered;
                if (card.Shown == null || card.Shown.Ready != order.Ready || card.Shown.Deliverable != order.Deliverable ||
                    !card.Shown.Requirements.SequenceEqual(order.Requirements) || !card.Shown.Owned.SequenceEqual(order.Owned) ||
                    !card.Shown.ShopBadges.SequenceEqual(order.ShopBadges) || card.Shown.AssistStar != order.AssistStar ||
                    card.Shown.AssistStarHidden != order.AssistStarHidden)
                    Show(card, order);
                card.Widget.ShowDeliverable(order.Deliverable, order.Focused);
                if (reorder is { } glide && !created)
                    Reorder(card, x, glide);
                else
                    Place(card.Cell, ref card.X, x, !created);
                if (created && fresh && order.Entering)
                {
                    // 新一天的订单、补位和追加单依次弹出。
                    card.Body.localScale = Vector3.zero;
                    card.Body.DOScale(1f, ENTER_SECONDS).SetEase(Ease.OutBack).SetDelay(entering++ * ENTER_STAGGER_SECONDS)
                        .SetLink(card.Body.gameObject);
                }
                // 刚变为可交付只在这一次重算里为真：不用换位、刚进栏或还在弹出的在这里播一次（弹出中的卡不抖），要换位的等滑到位。
                // 整段表现途中亮起的不抖，没露出来的连光效也不播；它们等整段结束、滑到前面再抖一下、笑一次，
                // 没播过光效的补上（策划版 prepareOrders）。
                bool arrives = reorder != null && !created && !order.Focused && order.Deliverable &&
                    (became ? reorder > 0f && !DOTween.IsTweening(card.Body) : card.Widget.Arriving);
                if (arrives)
                    forward.Add(card);
                else if (became && !order.Focused)
                {
                    card.Widget.PlayBecameDeliverable();
                    chimes = true;
                }
                else if (became && InView(card, m_content.anchoredPosition.x))
                {
                    card.Widget.PlayReadyLight();
                    chimes = true;
                }
                else if (fresh && order.ComesForward)
                    forward.Add(card);
                if (became && !arrives || fresh && order.DeliveryAccepted)
                    smiles.Add(card);
                x += CARD_WIDTH + GAP;
            }
            if (chimes)
                Chime(SOUND_ORDER_READY);

            var gone = new List<int>();
            foreach (var pair in m_cards)
            {
                if (!shown.Contains(pair.Key))
                    gone.Add(pair.Key);
            }
            foreach (int orderId in gone)
            {
                DestroyCard(m_cards[orderId]);
                m_cards.Remove(orderId);
            }

            m_content.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, x - GAP + CARD_OVERHANG + LEFT);
            // 来源：有订单刚变为可交付时，列表回到最前面露出它（首次渲染不滑）。
            if (scrollToFront)
            {
                DOTween.Kill(m_content);
                m_toFront = m_content.DOAnchorPosX(0f, reorder ?? SHIFT_SECONDS).SetLink(m_content.gameObject);
                if (reorder != null)
                    m_toFront.SetEase(s_reorderEase);
            }
            if (reorder is { } passes && m_passing.Count > 0)
                FadePassed(passes);
            m_rendered = true;
            float contentTarget = scrollToFront ? 0f : m_content.anchoredPosition.x;
            ShowVisibleRoles(contentTarget);
            // 本次自动排位途中进不了视口的卡放弃这次微笑，之后手动滑入只待机；进得了的角色已请求加载，没加载完就在加载完成时笑。
            foreach (var card in smiles)
            {
                if (InView(card, contentTarget))
                    card.Widget.PlayRoleFeedback();
            }
            // 到位才播光效的卡，只让第一张带声；刚才已经响过、又不用再等的不重复。
            bool late = chimes && reorder == 0f;
            foreach (var card in forward)
            {
                if (!InView(card, contentTarget))
                    continue;
                bool chime = !late && !card.Widget.Lit && !card.Silent;
                late |= chime;
                card.Widget.PlayCameForward(reorder ?? 0f, chime ? () => Chime(SOUND_ORDER_READY) : null);
            }
        }

        /// <summary>
        /// 栏里已有的卡凑齐、要换到前面时，这次换位的时长，按移动最远的一张卡和订单栏滑回最前的距离算，都已在位时为 0；
        /// 不是换位时为空，只有刚进栏的卡凑齐也不算，其余卡按补位滑。
        /// </summary>
        private float? ReorderSeconds(List<MergeOrderViewData> orders)
        {
            bool forward = false;
            float farthest = Mathf.Abs(m_content.anchoredPosition.x);
            for (int i = 0; i < orders.Count; i++)
            {
                if (!m_cards.TryGetValue(orders[i].OrderId, out var card))
                    continue;
                forward |= orders[i].ComesForward;
                farthest = Mathf.Max(farthest, Mathf.Abs(card.Cell.anchoredPosition.x - (m_firstCardX + i * PITCH)));
            }
            return forward ? MergeOrderReorder.Seconds(farthest / PITCH) : null;
        }

        // 换位：从此刻的位置用 seconds 秒滑到 x，还在滑的重新起步，和其他卡同时到。往前走的画在最上面。
        private void Reorder(Card card, float x, float seconds)
        {
            card.X = x;
            DOTween.Kill(card.Cell);
            float from = card.Cell.anchoredPosition.x;
            if (Mathf.Abs(from - x) < 1f)
            {
                card.Cell.anchoredPosition = new Vector2(x, 0f);
                return;
            }
            if (from > x)
            {
                m_passing.Add(card);
                card.Cell.SetAsLastSibling();
            }
            card.Cell.DOAnchorPosX(x, seconds).SetEase(s_reorderEase).SetLink(card.Cell.gameObject);
        }

        // 换位期间每帧按距离让被越过的卡淡出、再淡入，免得两张卡的角色、奖励和绿勾叠在一起。比各卡的滑动晚创建，同一帧里取到的是新位置。
        private void FadePassed(float seconds)
        {
            Fade();
            DOVirtual.Float(0f, 1f, seconds, _ => Fade()).SetTarget(m_passing).SetLink(m_content.gameObject).OnKill(ShowPassed);

            void Fade()
            {
                m_passingSlots.Clear();
                foreach (var card in m_passing)
                    m_passingSlots.Add(card.Cell.anchoredPosition.x / PITCH);
                foreach (var card in m_cards.Values)
                {
                    card.Fade.alpha = m_passing.Contains(card) ? 1f
                        : MergeOrderReorder.Opacity(card.Cell.anchoredPosition.x / PITCH, m_passingSlots);
                }
            }
        }

        // 播完、被下一次换位取代或跳到终态：都恢复成不透明。
        private void ShowPassed()
        {
            m_passing.Clear();
            foreach (var card in m_cards.Values)
            {
                if (card.Fade != null)
                    card.Fade.alpha = 1f;
            }
        }

        private void StopPassing() => DOTween.Kill(m_passing);

        /// <summary>
        /// 只为进入订单视口的订单卡加载顾客角色（模板、仓、进度卡和从未进入视口的卡不加载），视口范围见 <see cref="InView"/>。
        /// 卡片第一次进入视口时请求一次，之后移位、滚出视口都保留到卡片销毁。
        /// </summary>
        private void ShowVisibleRoles(float contentTarget)
        {
            foreach (var pair in m_cards)
            {
                var card = pair.Value;
                if (!card.Widget.RoleRequested && InView(card, contentTarget))
                    card.Widget.ShowRole(pair.Key);
            }
        }

        /// <summary>
        /// 订单卡在本次排位途中会进入视口：卡片的横向范围取当前位置到排位目标之间，内容节点的范围取当前位置到
        /// <paramref name="contentTarget"/>（列表回滚的终点）之间。内容节点贴视口左下角，视口在内容坐标里是 [-内容 x, -内容 x + 视口宽]。
        /// </summary>
        private bool InView(Card card, float contentTarget)
        {
            float content = m_content.anchoredPosition.x;
            float left = -Mathf.Max(content, contentTarget);
            float right = -Mathf.Min(content, contentTarget) + m_scroll.viewport.rect.width;
            float x = card.Cell.anchoredPosition.x;
            return Mathf.Max(x, card.X) + CARD_WIDTH + CARD_OVERHANG > left && Mathf.Min(x, card.X) < right;
        }

        /// <summary>
        /// 单元移到自己的位置；已经在栏里的滑过去，新出现的直接就位。<paramref name="placed"/> 是这个单元上次排到的位置：
        /// 已经在那里或正滑向那里时不动，滑动途中再刷新不会从头重开。
        /// </summary>
        private void Place(RectTransform cell, ref float placed, float x, bool slide)
        {
            if (Mathf.Approximately(placed, x))
                return;

            placed = x;
            DOTween.Kill(cell);
            if (slide && m_rendered)
                cell.DOAnchorPosX(x, SHIFT_SECONDS).SetEase(Ease.OutQuad).SetLink(cell.gameObject);
            else
                cell.anchoredPosition = new Vector2(x, 0f);
        }

        /// <summary>
        /// 进度卡（spec #216 状态表）：滑条与“已完成 / 总数”；可领取时完成长条、发光与礼盒循环，离开可领取时发光与礼盒停下，
        /// 完成长条在领取中播收起（与奖励弹窗弹出同时开始），其余状态直接隐藏。
        /// 首次显示和跳到终态后的重建不播动画和音效；之后显示值加一、进入可领取各播一次来源音效。
        /// </summary>
        private void ShowProgress(MergeBoardViewData data)
        {
            var card = data.ProgressCard;
            int done = data.ProgressDone;
            bool diary = data.ProgressHasSchedule;
            if (card == m_progressCard && done == m_progressDone && data.ProgressTotal == m_progressTotal && diary == m_diary && m_rendered)
                return;

            bool animate = m_rendered && m_progressCard != MergeProgressCard.Hidden;
            if (animate && done > m_progressDone && card != MergeProgressCard.Released)
                Chime(SOUND_PROGRESS);
            if (diary != m_diary)
                m_progress.ResetDiaryHit();
            m_progress.ShowProgress(done, data.ProgressTotal, diary);
            if (card == MergeProgressCard.Claimable)
            {
                if (m_progressCard != MergeProgressCard.Claimable || !m_rendered)
                {
                    if (animate)
                        Chime(SOUND_CLAIMABLE);
                    m_progress.ShowClaimable(true, animate);
                }
            }
            else
            {
                m_progress.ShowClaimable(false, false);
                m_progress.CollapseAllDone(animate && card == MergeProgressCard.Claiming);
            }
            m_progressCard = card;
            m_progressDone = done;
            m_progressTotal = data.ProgressTotal;
            m_diary = diary;
        }

        // 订单栏的提示音；日程窗口开着时不响，关窗后不补。
        private static void Chime(int sound)
        {
            if (!StarScheduleUI.Showing)
                MergeSounds.PlayUI(sound);
        }

        private Card CreateCard(MergeOrderViewData order, bool showHeartReward)
        {
            var cell = CreateCell($"MergeOrder{order.Index}", CARD_WIDTH);
            int index = order.Index, orderId = order.OrderId;
            cell.OpenCard(() => m_deliver(index), piece => m_openRequirement(orderId, piece), showHeartReward);
            return new Card
            {
                Widget = cell, Cell = cell.rectTransform, Body = cell.Card, Fade = cell.gameObject.AddComponent<CanvasGroup>()
            };
        }

        private void DestroyCard(Card card)
        {
            m_passing.Remove(card);
            DOTween.Kill(card.Body);
            DOTween.Kill(card.Cell);
            card.Widget.Destroy();
        }

        private void Show(Card card, MergeOrderViewData order)
        {
            card.Shown = order;
            card.Widget.ShowAssistStar(order.AssistStar);
            card.Widget.HideAssistStar(order.AssistStarHidden);
            var requirements = card.Widget.Requirements;
            for (int i = 0; i < requirements.Count; i++)
            {
                bool used = i < order.Requirements.Count;
                requirements[i].Show(used);
                if (!used)
                    continue;

                var need = order.Requirements[i];
                // 整单未齐时，显示的数量够了的需求项右下出现小勾并隐藏购物车；整单可交付时两者都隐藏，由交付按钮表示。
                requirements[i].Set(need.PieceId,
                    order.Ready ? need.Count : Math.Min(order.Owned[i], need.Count), need.Count, order.ShopBadges[i],
                    order.Ready, m_destroyToken);
            }
            var rewards = card.Widget.Rewards;
            for (int i = 0; i < rewards.Count; i++)
            {
                bool used = i < order.Rewards.Count;
                rewards[i].Show(used);
                if (used)
                    rewards[i].Set(MergeIcons.Of(order.Rewards[i]), order.Rewards[i].Count, m_destroyToken);
            }
        }

        /// <summary>订单完成：卡片弹一下再缩小消失。</summary>
        /// <param name="body"><see cref="CardOf"/> 给出的订单卡。</param>
        public static Tween Complete(Transform body)
        {
            DOTween.Kill(body);
            body.localScale = Vector3.one;
            return DOTween.Sequence().SetTarget(body)
                .Append(body.DOPunchScale(Vector3.one * 0.12f, COMPLETE_POP_SECONDS, 1, 0f))
                .Append(body.DOScale(0f, COMPLETE_SHRINK_SECONDS).SetEase(Ease.InBack));
        }
    }
}
