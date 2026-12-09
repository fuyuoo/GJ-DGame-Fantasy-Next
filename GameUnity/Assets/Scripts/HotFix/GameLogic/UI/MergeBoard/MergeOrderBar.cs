using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的订单栏，按来源工程 UI_ItemBoard 的 OrderPart 还原：横向列表，从左到右是临时奖励仓入口、领取日奖励入口和订单卡。
    /// 每个单元都从同一个 TaskItem 模板实例化，只打开其中一个子节点。显示内容全部来自 <see cref="MergeBoardViewData"/>。
    /// </summary>
    internal sealed class MergeOrderBar
    {
        private const string ORDER_NEEDED = "p_s_decorate_order2";
        private const string DEPOT = "RewardDepot/Rewards/Kuang/";
        // 这两张底板也垫在棋盘格上：被订单需要、所在订单已经凑齐。
        public const string ORDER_PARTIAL = "p_s_game_order_undone";
        public const string ORDER_READY = "p_s_game_order_finish";
        // 来源运行态（dump-order-01）：单元离左边 33、间距 25，临时奖励仓入口单元宽 187.6，礼包单元宽 205，
        // 订单卡单元宽 388，列表高 650。
        private const float LEFT = 33f;
        private const float GAP = 25f;
        private const float DEPOT_WIDTH = 187.6f;
        private const float CLAIM_WIDTH = 205f;
        private const float CARD_WIDTH = 388f;
        private const float HEIGHT = 650f;
        private const float SHIFT_SECONDS = 0.25f;
        private const float ENTER_SECONDS = 0.3f;
        private const float ENTER_STAGGER_SECONDS = 0.08f;
        private const float COMPLETE_POP_SECONDS = 0.2f;
        private const float COMPLETE_SHRINK_SECONDS = 0.2f;
        private const float CLAIM_BREATH = 1.08f;
        private const float CLAIM_BREATH_SECONDS = 0.6f;

        private sealed class Card
        {
            public RectTransform Cell;
            public RectTransform Body;
            public GameObject Deliver;
            /// <summary>卡片上次排到的位置，见 <see cref="Place"/>。</summary>
            public float X = float.NaN;
            /// <summary>卡片上次显示的内容；需求、奖励只随订单 ID 变，所以只比较进度和可交付。</summary>
            public MergeOrderViewData Shown;
            public readonly List<(GameObject Root, Image Background, Image Icon, Text Count)> Requirements = new();
            public readonly List<(GameObject Root, Image Icon, Text Count)> Rewards = new();
        }

        private readonly GameObject m_template;
        private readonly RectTransform m_content;
        private readonly RectTransform m_depot;
        private readonly Image m_imgDepotTop;
        private readonly Text m_textDepotCount;
        private readonly CancellationToken m_destroyToken;
        private readonly Action<int> m_deliver;
        // 按订单 ID 索引：同一天订单 ID 不重复。
        private readonly Dictionary<int, Card> m_cards = new();
        private readonly RectTransform m_claim;
        private readonly RectTransform m_claimButton;
        private readonly RectTransform m_claimBubble;
        private int m_day;
        // 临时奖励仓入口上次显示的棋子，变了才换图。
        private int m_depotTopPiece;
        // 临时奖励仓入口和领取入口上次排到的位置，见 Place。
        private float m_depotX = float.NaN;
        private float m_claimX = float.NaN;
        private bool m_rendered;

        /// <param name="destroyToken">棋盘页的销毁令牌：图标异步加载，窗口销毁后不再设置。</param>
        /// <param name="claimReward">点临时奖励仓入口：仓是栈，领取显示的那一个。</param>
        /// <param name="deliver">点订单卡上的交付按钮，参数是订单在当天序列里的位置。</param>
        /// <param name="claim">点领取日奖励入口。</param>
        public MergeOrderBar(GameObject template, RectTransform content, CancellationToken destroyToken, Action claimReward,
            Action<int> deliver, Action claim)
        {
            m_template = template;
            m_content = content;
            m_destroyToken = destroyToken;
            m_deliver = deliver;
            // 来源运行态：列表内容贴视口左下角。
            m_content.anchorMin = m_content.anchorMax = m_content.pivot = Vector2.zero;
            m_content.anchoredPosition = Vector2.zero;
            m_content.sizeDelta = new Vector2(0f, HEIGHT);
            m_depot = CreateCell("MergeRewardDepot", DEPOT_WIDTH, "RewardDepot");
            m_depot.anchoredPosition = new Vector2(LEFT, 0f);
            m_depot.Find(DEPOT + "CountdownTimeTxt").gameObject.SetActive(false);
            m_imgDepotTop = m_depot.Find(DEPOT + "Reward").GetComponent<Image>();
            m_textDepotCount = m_depot.Find(DEPOT + "RedDot/GameText").GetComponent<Text>();
            m_depot.Find("RewardDepot/Rewards").GetComponent<Button>().onClick.AddListener(() => claimReward());
            m_depot.gameObject.SetActive(false);
            m_claim = CreateCell("MergeDayRewardEntry", CLAIM_WIDTH, "TodayReward");
            m_claimButton = (RectTransform)m_claim.Find("TodayReward/Img_daygift_button");
            m_claimBubble = (RectTransform)m_claim.Find("TodayReward/alldone_Group_1");
            m_claimButton.GetComponent<Button>().onClick.AddListener(() => claim());
            m_claim.gameObject.SetActive(false);
        }

        /// <summary>临时奖励仓入口的位置：入仓的奖励棋子飞向它，领取的棋子从它飞出。</summary>
        public Transform Depot => m_depot;

        /// <summary>订单卡的位置：交付的棋子飞向它，订单奖励从它飞出。卡片不在栏里时返回空。</summary>
        public Transform CardOf(int orderId) => m_cards.TryGetValue(orderId, out var card) ? card.Body : null;

        /// <summary>
        /// 订单栏自己启动的补间（入场、滑动补位、列表回滚、领取提示气泡）直接完成，下一次刷新各单元直接就位。
        /// 切后台、快照恢复、读档时订单栏按完整状态重建，不再播过渡。
        /// </summary>
        public void CompleteAnimations()
        {
            DOTween.Complete(m_content);
            DOTween.Complete(m_claimBubble);
            foreach (var card in m_cards.Values)
            {
                DOTween.Complete(card.Cell);
                DOTween.Complete(card.Body);
            }
            m_rendered = false;
        }

        private RectTransform CreateCell(string name, float width, string child)
        {
            var cell = (RectTransform)UnityEngine.Object.Instantiate(m_template, m_content).transform;
            cell.name = name;
            cell.anchorMin = cell.anchorMax = cell.pivot = Vector2.zero;
            cell.sizeDelta = new Vector2(width, HEIGHT);
            cell.Find(child).gameObject.SetActive(true);
            return cell;
        }

        public void Render(MergeBoardViewData data)
        {
            bool depotVisible = data.DepotCount > 0;
            m_depot.gameObject.SetActive(depotVisible);
            if (depotVisible)
            {
                if (data.DepotTopPiece != m_depotTopPiece)
                {
                    m_depotTopPiece = data.DepotTopPiece;
                    m_imgDepotTop.SetSprite(TbMergePieceConfig.DataMap[data.DepotTopPiece].Icon,
                        cancellationToken: m_destroyToken);
                }
                m_textDepotCount.text = data.DepotCount.ToString();
            }
            // 还没有棋盘状态时不排订单。
            if (data.Cells.Length == 0)
                return;

            // 换天或整体重建：前一天的订单卡全部换掉。
            if (data.Day != m_day)
            {
                foreach (var card in m_cards.Values)
                    UnityEngine.Object.Destroy(card.Cell.gameObject);
                m_cards.Clear();
                m_day = data.Day;
            }

            var shown = new HashSet<int>();
            float x = LEFT;
            if (depotVisible)
            {
                Place(m_depot, ref m_depotX, x, false);
                x += DEPOT_WIDTH + GAP;
            }

            ShowClaim(data.CanClaimDay);
            if (data.CanClaimDay)
            {
                Place(m_claim, ref m_claimX, x, false);
                x += CLAIM_WIDTH + GAP;
            }

            int entering = 0;
            bool scrollToFront = false;
            foreach (var order in data.Orders)
            {
                shown.Add(order.OrderId);
                bool created = !m_cards.TryGetValue(order.OrderId, out var card);
                if (created)
                    m_cards[order.OrderId] = card = CreateCard(order);
                scrollToFront |= order.Deliverable && !card.Deliver.activeSelf && m_rendered;
                if (card.Shown == null || card.Shown.Ready != order.Ready || card.Shown.Deliverable != order.Deliverable ||
                    !card.Shown.Owned.SequenceEqual(order.Owned))
                    Show(card, order);
                Place(card.Cell, ref card.X, x, !created);
                if (created && data.OrdersEntering)
                {
                    // 新一天的订单依次弹出。
                    card.Body.localScale = Vector3.zero;
                    card.Body.DOScale(1f, ENTER_SECONDS).SetEase(Ease.OutBack).SetDelay(entering++ * ENTER_STAGGER_SECONDS)
                        .SetLink(card.Body.gameObject);
                }
                x += CARD_WIDTH + GAP;
            }

            var gone = new List<int>();
            foreach (var pair in m_cards)
            {
                if (!shown.Contains(pair.Key))
                    gone.Add(pair.Key);
            }
            foreach (int orderId in gone)
            {
                DOTween.Kill(m_cards[orderId].Body);
                DOTween.Kill(m_cards[orderId].Cell);
                UnityEngine.Object.Destroy(m_cards[orderId].Cell.gameObject);
                m_cards.Remove(orderId);
            }

            m_content.sizeDelta = new Vector2(x - GAP + LEFT, HEIGHT);
            // 来源：有订单变成可交付时，列表回到最前面露出它。
            if (scrollToFront)
            {
                DOTween.Kill(m_content);
                m_content.DOAnchorPosX(0f, SHIFT_SECONDS).SetLink(m_content.gameObject);
            }
            m_rendered = true;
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

        private void ShowClaim(bool visible)
        {
            if (visible == m_claim.gameObject.activeSelf)
                return;

            DOTween.Kill(m_claimButton);
            DOTween.Kill(m_claimBubble);
            m_claim.gameObject.SetActive(visible);
            if (!visible)
                return;

            // 来源：气泡弹出，礼包循环提示可以领取。
            m_claimButton.localScale = Vector3.one;
            m_claimButton.DOScale(CLAIM_BREATH, CLAIM_BREATH_SECONDS).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo)
                .SetLink(m_claimButton.gameObject);
            m_claimBubble.localScale = m_rendered ? Vector3.zero : Vector3.one;
            if (m_rendered)
                m_claimBubble.DOScale(1f, ENTER_SECONDS).SetEase(Ease.OutBack).SetLink(m_claimBubble.gameObject);
        }

        private Card CreateCard(MergeOrderViewData order)
        {
            var cell = CreateCell($"MergeOrder{order.Index}", CARD_WIDTH, "OrdeItem");
            var body = (RectTransform)cell.Find("OrdeItem");
            var card = new Card { Cell = cell, Body = body, Deliver = body.Find("GameButton").gameObject };
            int index = order.Index;
            card.Deliver.GetComponent<Button>().onClick.AddListener(() => m_deliver(index));
            foreach (Transform item in body.Find("Requirements"))
            {
                var background = item.Find("requirementbg");
                card.Requirements.Add((item.gameObject, background.GetComponent<Image>(),
                    background.Find("requirementItem").GetComponent<Image>(),
                    background.Find("RequirementCount").GetComponent<Text>()));
            }
            foreach (Transform reward in body.Find("Rewards"))
                card.Rewards.Add((reward.gameObject, reward.Find("rewardType").GetComponent<Image>(),
                    reward.Find("rewardNumber").GetComponent<Text>()));
            return card;
        }

        private void Show(Card card, MergeOrderViewData order)
        {
            card.Shown = order;
            card.Deliver.SetActive(order.Deliverable);
            for (int i = 0; i < card.Requirements.Count; i++)
            {
                var slot = card.Requirements[i];
                bool used = i < order.Requirements.Count;
                slot.Root.SetActive(used);
                if (!used)
                    continue;

                var need = order.Requirements[i];
                // 来源 OrderRequirementBackground：整单凑齐是绿色，只有这一项够了是部分满足，否则是蓝色。
                slot.Background.SetSprite(order.Ready ? ORDER_READY
                    : order.Owned[i] >= need.Count ? ORDER_PARTIAL
                    : ORDER_NEEDED, cancellationToken: m_destroyToken);
                slot.Icon.SetSprite(TbMergePieceConfig.DataMap[need.PieceId].Icon, cancellationToken: m_destroyToken);
                // 只要一个的需求不写数量。
                slot.Count.gameObject.SetActive(need.Count > 1);
                slot.Count.text = $"{(order.Ready ? need.Count : Math.Min(order.Owned[i], need.Count))}/{need.Count}";
            }
            for (int i = 0; i < card.Rewards.Count; i++)
            {
                var slot = card.Rewards[i];
                bool used = i < order.Rewards.Count;
                slot.Root.SetActive(used);
                if (!used)
                    continue;

                var reward = order.Rewards[i];
                slot.Icon.SetSprite(MergeIcons.Of(reward), cancellationToken: m_destroyToken);
                slot.Count.text = $"+{reward.Count}";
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
