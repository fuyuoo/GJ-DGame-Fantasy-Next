using System;
using System.Collections.Generic;
using DG.Tweening;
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
        // 这两张底板也垫在棋盘格上：被订单需要、所在订单已经凑齐。
        public const string ORDER_PARTIAL = "p_s_game_order_undone";
        public const string ORDER_READY = "p_s_game_order_finish";
        // 来源运行态（dump-order-01）：单元离左边 33、间距 25，礼包单元宽 205，订单卡单元宽 388，列表高 650。
        private const float LEFT = 33f;
        private const float GAP = 25f;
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
            public readonly List<(GameObject Root, Image Background, Image Icon, Text Count)> Requirements = new();
            public readonly List<(GameObject Root, Image Icon, Text Count)> Rewards = new();
        }

        private readonly GameObject m_template;
        private readonly RectTransform m_content;
        private readonly RectTransform m_depot;
        private readonly Func<string, Sprite> m_icon;
        private readonly Action<int> m_deliver;
        // 按订单 ID 索引：同一天订单 ID 不重复。
        private readonly Dictionary<int, Card> m_cards = new();
        private readonly RectTransform m_claim;
        private readonly RectTransform m_claimButton;
        private readonly RectTransform m_claimBubble;
        private int m_day;
        private bool m_rendered;

        /// <param name="depot">临时奖励仓入口单元，由棋盘页创建，这里只管它的位置。</param>
        /// <param name="deliver">点订单卡上的交付按钮，参数是订单在当天序列里的位置。</param>
        public MergeOrderBar(GameObject template, RectTransform content, RectTransform depot, Func<string, Sprite> icon,
            Action<int> deliver, Action claim)
        {
            m_template = template;
            m_content = content;
            m_depot = depot;
            m_icon = icon;
            m_deliver = deliver;
            m_claim = CreateCell("MergeDayRewardEntry", CLAIM_WIDTH, "TodayReward");
            m_claimButton = (RectTransform)m_claim.Find("TodayReward/Img_daygift_button");
            m_claimBubble = (RectTransform)m_claim.Find("TodayReward/alldone_Group_1");
            m_claimButton.GetComponent<Button>().onClick.AddListener(() => claim());
            m_claim.gameObject.SetActive(false);
        }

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

        public void Render(MergeBoardViewData data, bool depotVisible)
        {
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
                Place(m_depot, x, false);
                x += m_depot.sizeDelta.x + GAP;
            }

            ShowClaim(data.CanClaimDay);
            if (data.CanClaimDay)
            {
                Place(m_claim, x, false);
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
                Show(card, order);
                Place(card.Cell, x, !created);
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

        /// <summary>单元移到自己的位置；已经在栏里的滑过去，新出现的直接就位。</summary>
        private void Place(RectTransform cell, float x, bool slide)
        {
            if (Mathf.Approximately(cell.anchoredPosition.x, x))
                return;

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
                // 数量文字在两个需求项里的节点名不同（GameText、GameText_1）。
                card.Requirements.Add((item.gameObject, background.GetComponent<Image>(),
                    background.Find("requirementItem").GetComponent<Image>(),
                    background.GetChild(background.childCount - 1).GetComponent<Text>()));
            }
            foreach (Transform reward in body.Find("Rewards"))
                card.Rewards.Add((reward.gameObject, reward.Find("rewardType").GetComponent<Image>(),
                    reward.Find("rewardNumber").GetComponent<Text>()));
            return card;
        }

        private void Show(Card card, MergeOrderViewData order)
        {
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
                slot.Background.sprite = m_icon(order.Ready ? ORDER_READY
                    : order.Owned[i] >= need.Count ? ORDER_PARTIAL
                    : ORDER_NEEDED);
                slot.Icon.sprite = m_icon(TbMergePieceConfig.DataMap[need.PieceId].Icon);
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
                slot.Icon.sprite = m_icon(MergeIcons.Of(reward));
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
