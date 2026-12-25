using System;
using System.Collections.Generic;
using System.Linq;

namespace DGame.SharedGameplay
{
    /// <summary>
    /// 粉丝应援：交单攒星、攒满领取应援礼盒。数值都在 <see cref="MergeAssistSettings"/>。
    /// 公开的是只读查询；加星和领取由 <see cref="MergeGame"/> 调用。
    /// </summary>
    public static class MergeAssist
    {
        /// <summary>已解锁且还没有全部完成：入口显示、可以攒星和领取。</summary>
        public static bool IsUnlocked(MergeRules rules, IMergeQuery state) =>
            state.Day >= rules.Assist.UnlockDay && !state.AllDaysCompleted;

        /// <summary>当前这一盒需要的星数：还没领过时是首盒的，之后是后续的。</summary>
        public static int Target(MergeRules rules, IMergeQuery state) =>
            state.AssistBoxes == 0 ? rules.Assist.FirstTarget : rules.Assist.LaterTarget;

        /// <summary>现在交付一单会加一颗星：已解锁且星数没到目标。</summary>
        public static bool EarnsStar(MergeRules rules, IMergeQuery state) =>
            IsUnlocked(rules, state) && state.AssistStars < Target(rules, state);

        /// <summary>今天已领到每日上限；没有配置上限的经营日总是 false。只限制领取，不影响攒星。</summary>
        public static bool IsDayLimitReached(MergeRules rules, IMergeQuery state)
        {
            foreach (var limit in rules.Assist.DayClaimLimits)
            {
                if (limit.Day == state.Day)
                    return state.AssistBoxesToday >= limit.Limit;
            }
            return false;
        }

        /// <summary>
        /// 现在领取礼盒会不会被拒，顺序：未解锁或已全部完成 → 今日已达上限 → 星数不够 → 没有可发的内容。
        /// 与领取指令的判定相同，但不取随机数，所以有一种情况查不出来：后续礼盒抽中的链没有抽中的那一级时，领取仍会被拒
        /// （见 <see cref="DrawLater"/>）。
        /// </summary>
        public static MergeRejection CheckClaim(MergeRules rules, IMergeQuery state)
        {
            var rejection = CheckStars(rules, state);
            if (rejection != MergeRejection.None)
                return rejection;
            int sources = state.AssistBoxes == 0
                ? FirstPieces(rules, state).Count
                : LaterChains(rules, state, MissingPieces(rules, state)).Count;
            return sources > 0 ? MergeRejection.None : MergeRejection.AssistNothingToGive;
        }

        private static MergeRejection CheckStars(MergeRules rules, IMergeQuery state)
        {
            if (!IsUnlocked(rules, state))
                return MergeRejection.AssistLocked;
            if (IsDayLimitReached(rules, state))
                return MergeRejection.AssistDayLimitReached;
            return state.AssistStars < Target(rules, state) ? MergeRejection.NotEnoughStars : MergeRejection.None;
        }

        /// <summary>存档里的应援状态与配置对得上。</summary>
        internal static bool IsValid(MergeRules rules, IMergeQuery state)
        {
            if (state.Day < rules.Assist.UnlockDay)
                return state.AssistStars == 0 && state.AssistBoxes == 0 && state.AssistBoxesToday == 0;
            return state.AssistBoxesToday >= 0 && state.AssistBoxesToday <= state.AssistBoxes &&
                   state.AssistStars >= 0 && state.AssistStars <= Target(rules, state) &&
                   (state.AssistBoxesToday == 0 || rules.Assist.DayClaimLimits.All(limit =>
                       limit.Day != state.Day || state.AssistBoxesToday <= limit.Limit));
        }

        /// <summary>加 <paramref name="count"/> 颗星，不超过目标。调用方已确认 <see cref="EarnsStar"/>。</summary>
        internal static void AddStars(MergeRules rules, MergeState state, int count, List<MergeEvent> events)
        {
            int target = Target(rules, state);
            state.AssistStars += Math.Min(count, target - state.AssistStars);
            events.Add(new MergeEvent(MergeEventKind.AssistStarAdded, -1, -1, state.AssistStars, target));
        }

        /// <summary>
        /// 领取应援礼盒，拒绝顺序见 <see cref="CheckClaim"/>。随机次序：先抽完材料，再抽道具。
        /// 依次放行优先第一个空格，放不下的进临时奖励仓。从“必须有缺件”那天起的后续礼盒，道具排在最后、入仓件倒序入仓
        /// （仓从末尾取，先发的先被取出）；首盒和之前的天，道具排在最前、按顺序入仓。
        /// </summary>
        internal static MergeRejection Claim(MergeRules rules, MergeState state, List<MergeEvent> events, ref MergeRandom random)
        {
            var rejection = CheckStars(rules, state);
            if (rejection != MergeRejection.None)
                return rejection;
            bool first = state.AssistBoxes == 0;
            var gifts = first ? DrawFirst(rules, state, ref random) : DrawLater(rules, state, ref random);
            if (gifts == null)
                return MergeRejection.AssistNothingToGive;

            bool toolLast = !first && NeedsMissing(rules, state);
            gifts.Insert(toolLast ? gifts.Count : 0, DrawTool(rules, state, ref random));

            state.AssistStars = 0;
            state.AssistBoxes = checked(state.AssistBoxes + 1);
            state.AssistBoxesToday++;
            events.Add(new MergeEvent(MergeEventKind.AssistBoxOpened, -1, -1, 0, state.AssistBoxes));
            var stored = new List<int>();
            for (int i = 0; i < gifts.Count; i++)
            {
                int cell = MergeCellAccess.FirstEmpty(state);
                if (cell >= 0)
                    state.Put(cell, gifts[i], CellState.Normal);
                else
                    stored.Add(gifts[i]);
                events.Add(new MergeEvent(MergeEventKind.AssistGiftGiven, -1, cell, gifts[i], i));
            }
            if (toolLast)
                stored.Reverse();
            state.RewardDepot.AddRange(stored);
            return MergeRejection.None;
        }

        /// <summary>已经到了“必须有缺件”那天：后续礼盒要有缺件才能领。</summary>
        public static bool NeedsMissing(MergeRules rules, IMergeQuery state) => state.Day >= rules.Assist.NeedMissingFromDay;

        /// <summary>首盒材料：从 <see cref="FirstPieces"/> 里等概率取，可重复；没有可发的为 null。</summary>
        private static List<int> DrawFirst(MergeRules rules, IMergeQuery state, ref MergeRandom random)
        {
            var pool = FirstPieces(rules, state);
            if (pool.Count == 0)
                return null;
            var gifts = new List<int>();
            for (int i = 0; i < rules.Assist.FirstMaterialCount; i++)
                gifts.Add(pool[random.Next(pool.Count)]);
            return gifts;
        }

        /// <summary>
        /// 后续材料：抽一次件数，再逐件抽等级、选链。等级不低于抽中等级的缺件里取一个的链，没有时从全部候选链里取。
        /// 没有候选链，或抽中的链没有这一级（规则配置校验只保证有普通产品的链等级齐全）时为 null。
        /// </summary>
        private static List<int> DrawLater(MergeRules rules, IMergeQuery state, ref MergeRandom random)
        {
            var assist = rules.Assist;
            var missing = MissingPieces(rules, state);
            var chains = LaterChains(rules, state, missing);
            if (chains.Count == 0)
                return null;
            int count = assist.LaterCounts[MergeGame.PickWeighted(assist.LaterCounts, item => item.Weight, ref random)].Value;
            var gifts = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int level = assist.LaterLevels[MergeGame.PickWeighted(assist.LaterLevels, item => item.Weight, ref random)].Value;
                var suitable = missing.FindAll(piece => piece.Level >= level);
                int chain = suitable.Count > 0 ? suitable[random.Next(suitable.Count)].ChainId : chains[random.Next(chains.Count)];
                int gift = rules.PieceAtLevel(chain, level);
                if (gift == 0)
                    return null;
                gifts.Add(gift);
            }
            return gifts;
        }

        /// <summary>道具：前几盒按固定列表，之后按权重抽。</summary>
        private static int DrawTool(MergeRules rules, IMergeQuery state, ref MergeRandom random)
        {
            var assist = rules.Assist;
            return state.AssistBoxes < assist.FixedTools.Count
                ? assist.FixedTools[state.AssistBoxes]
                : assist.ToolWeights[MergeGame.PickWeighted(assist.ToolWeights, item => item.Weight, ref random)].PieceId;
        }

        /// <summary>首盒可发的一级棋子：每个缺件所在的链一份，不去重；都取不到时改用发射器的链。本身就是缺件的不发。</summary>
        public static IReadOnlyList<int> FirstPieces(MergeRules rules, IMergeQuery state)
        {
            var missing = MissingPieces(rules, state);
            List<int> LevelOnes(IEnumerable<int> chains) => chains.Select(chain => rules.PieceAtLevel(chain, 1))
                .Where(piece => piece != 0 && missing.All(item => item.Id != piece)).ToList();
            var wanted = LevelOnes(missing.Select(piece => piece.ChainId));
            return wanted.Count > 0 ? wanted : LevelOnes(EmitterChains(rules, state));
        }

        /// <summary>后续礼盒的候选链：每个缺件一份；没有缺件时用发射器的链，从“必须有缺件”那天起为空。</summary>
        private static List<int> LaterChains(MergeRules rules, IMergeQuery state, List<MergePiece> missing)
        {
            if (missing.Count > 0)
                return missing.ConvertAll(piece => piece.ChainId);
            return NeedsMissing(rules, state) ? new List<int>() : EmitterChains(rules, state);
        }

        private static List<MergePiece> MissingPieces(MergeRules rules, IMergeQuery state) =>
            MergeOrders.Reserve(rules, state).Missing.Select(item => rules.Pieces[item.PieceId]).ToList();

        /// <summary>棋盘上可激活的发射器能产出的链，按格子下标、再按掉落袋次序；同一台内去重，不同台之间不去重。</summary>
        private static List<int> EmitterChains(MergeRules rules, IMergeQuery state)
        {
            var chains = new List<int>();
            for (int cell = 0; cell < state.Cells.Count; cell++)
            {
                if (MergeCellAccess.CheckEmitter(rules, state, cell) == MergeRejection.None)
                    chains.AddRange(rules.Pieces[state.Cells[cell]].Emitter.DropBag
                        .Select(drop => rules.Pieces[drop.PieceId].ChainId).Distinct());
            }
            return chains;
        }
    }
}
