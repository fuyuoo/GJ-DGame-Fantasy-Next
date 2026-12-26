using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    // 按数量生成的子块：选项和拍点、后台的造型、结算的奖励、领取时飞的棋子。间距取自策划版，整排居中，放不下时等比缩小。
    public partial class StarScheduleUI
    {
        // 选项名称比点击范围宽，按它算一项的宽度。
        private const float OPTION_WIDTH = 285;
        // 前四天奖励图标在左、数量在右；第 5、6 天另有名称，按名称算宽度。
        private const float PRIZE_GAP = 295, PRIZE_WIDTH = 278, POLAROID_PRIZE_GAP = 320, POLAROID_PRIZE_WIDTH = 310;

        readonly List<StarOptionSlot> m_options = new();
        readonly List<StarIconSlot> m_looks = new(), m_flyers = new();
        readonly List<StarPrizeSlot> m_prizes = new();
        StarRow m_optionRow, m_lookRow, m_prizeRow;
        // 正在飞的棋子各是第几项奖励。
        int[] m_flying = { };

        static void PlaceSlot(UIWidget slot, in StarRow row, int i, float y)
        {
            slot.rectTransform.anchoredPosition = new Vector2(row.Offset(i), 1200 - y);
            slot.rectTransform.localScale = Vector3.one * row.Scale;
        }

        /// <summary>铺一排选项或拍点，<paramref name="y"/> 是色球中心的高度。点了交给 <see cref="Choose"/>。</summary>
        void LayOptions(int count, float gap, float y)
        {
            int before = m_options.Count;
            AdjustItemNum(m_options, count, m_rectOptions, m_itemStarOption);
            for (int i = before; i < count; i++)
            {
                int index = i;
                m_options[i].Init(i, () => Choose(index));
            }
            m_optionRow = new StarRow(count, gap, OPTION_WIDTH);
            for (int i = 0; i < count; i++) PlaceSlot(m_options[i], m_optionRow, i, y);
            m_rectOptions.gameObject.SetActive(true);
        }

        /// <summary>按日程表的选项铺一排，写上名称。</summary>
        void LayChoices(float gap, float y)
        {
            LayOptions(m_row.Choices.Count, gap, y);
            for (int i = 0; i < m_options.Count; i++) m_options[i].Label.text = G.R(m_row.NameTextIds[i]);
        }

        // 后台的道具：当天每一单要的第一种棋子。
        void ShowLooks(bool visible)
        {
            m_rectLooks.gameObject.SetActive(visible);
            if (!visible) return;
            var ids = Session.Rules.Days[m_day - 1].OrderIds;
            AdjustItemNum(m_looks, ids.Count, m_rectLooks, m_itemStarLook);
            m_lookRow = new StarRow(ids.Count, LOOK_GAP, StarLights.LOOK_FRAME * StarLights.LOOK_SCALE);
            for (int i = 0; i < ids.Count; i++)
            {
                PlaceSlot(m_looks[i], m_lookRow, i, StarLights.LOOK_Y);
                var icon = m_looks[i].Icon;
                icon.name = "StarLook" + i;
                icon.rectTransform.sizeDelta = Vector2.one * (LOOK_SIZE * StarLights.LOOK_SCALE);
                // 第一单的帽子排在最后。
                icon.sprite = m_assets.Get(MergeIcons.Piece(MergeOrders.Needs(Session.Rules, Session.State, ids[(i + 1) % ids.Count])[0].PieceId));
            }
        }

        // 当天的奖励。前四天图标在左、数量在右为一组，第 5、6 天下面还有名称。
        void ShowPrizes(bool visible)
        {
            m_rectPrizes.gameObject.SetActive(visible);
            if (!visible) return;
            var rewards = Session.Rules.Days[m_day - 1].Rewards;
            int before = m_prizes.Count;
            AdjustItemNum(m_prizes, rewards.Count, m_rectPrizes, m_itemStarPrize);
            for (int i = before; i < rewards.Count; i++) m_prizes[i].Init(i);
            bool polaroid = Polaroid;
            m_prizeRow = polaroid ? new StarRow(rewards.Count, POLAROID_PRIZE_GAP, POLAROID_PRIZE_WIDTH) : new StarRow(rewards.Count, PRIZE_GAP, PRIZE_WIDTH);
            for (int i = 0; i < rewards.Count; i++)
            {
                var (prize, reward) = (m_prizes[i], rewards[i]);
                var sprite = m_assets.Get(MergeIcons.Of(reward));
                PlaceSlot(prize, m_prizeRow, i, polaroid ? 1621 : 1655);
                if (polaroid)
                {
                    prize.ShowIcon(sprite, new Vector2(-48, 0), 135);
                    prize.ShowCount(reward.Count, new Vector2(79, -3), 52);
                    prize.ShowName(G.R(reward.Type == RewardType.Piece
                        ? TbMergePieceConfig.DataMap[reward.PieceId].NameTextId
                        : MergeIcons.Resource(reward.Type).NameTextId));
                    continue;
                }
                var look = m_template.Result;
                prize.ShowIcon(sprite, new Vector2(-71, 0), 130);
                prize.ShowCount(reward.Count, new Vector2(71, 1655 - look.CountY + StarFont.CountRise(look.CountSize)), look.CountSize);
                prize.ShowName(null);
            }
        }

        // 领取时只有棋子飞进临时奖励仓，露不露出仓库也看有没有棋子。
        void ShowFlyers()
        {
            var rewards = Session.Rules.Days[m_day - 1].Rewards;
            m_flying = Enumerable.Range(0, rewards.Count).Where(i => rewards[i].Type == RewardType.Piece).ToArray();
            AdjustItemNum(m_flyers, m_flying.Length, m_rectFlyers, m_itemStarFlyer);
            for (int i = 0; i < m_flying.Length; i++)
            {
                var icon = m_flyers[i].Icon;
                icon.name = "StarFlyer" + m_flying[i];
                icon.sprite = m_assets.Get(MergeIcons.Of(rewards[m_flying[i]]));
            }
            m_imgClaimDepot.gameObject.SetActive(m_flying.Length > 0);
        }

        /// <summary>第 <paramref name="i"/> 项奖励的图标在窗口里的位置，棋子从这里起飞。</summary>
        Vector2 PrizePlace(int i) => m_prizes[i].rectTransform.anchoredPosition + m_prizes[i].Icon.anchoredPosition * m_prizeRow.Scale;
    }
}
