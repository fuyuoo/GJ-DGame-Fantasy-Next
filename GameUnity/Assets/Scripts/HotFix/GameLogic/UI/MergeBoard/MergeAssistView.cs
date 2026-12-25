using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>棋盘右上角应援礼盒入口的显示参数（策划版 <c>board.js</c> 的 <c>supportHud</c>）。</summary>
    internal readonly struct MergeAssistView
    {
        public const int TEXT_NEED_ORDERS = 51000822;
        public const int TEXT_LOCKED = 51000837;
        public const int TEXT_DAY_LIMIT = 51000838;
        public const int TEXT_NOT_ENOUGH_STARS = 51000839;
        public const int TEXT_NO_MISSING = 51000840;
        public const int TEXT_NO_FIRST_PIECE = 51000841;
        public const int TEXT_NO_EMITTER = 51000842;

        /// <summary>显示入口：已解锁，且还没有全部完成。</summary>
        public readonly bool Shown;
        /// <summary>已经落到礼盒上的星数，不含还在飞的。</summary>
        public readonly int Stars;
        public readonly int Target;
        /// <summary>待领：星满、没到当日上限、不缺可发的内容。点礼盒直接领取。</summary>
        public readonly bool Ready;

        private MergeAssistView(int stars, int target, bool ready)
        {
            Shown = true;
            Stars = stars;
            Target = target;
            Ready = ready;
        }

        /// <param name="shownDay">界面显示的经营日，换天的表现播完前仍是前一天。</param>
        /// <param name="finished">界面已经显示全部完成。</param>
        /// <param name="pendingStars">还在飞的星数。</param>
        /// <param name="previous">上一次的显示；换天的表现播完前待领状态照旧。</param>
        public static MergeAssistView Of(MergeRules rules, IMergeQuery now, int shownDay, bool finished, int pendingStars,
            in MergeAssistView previous)
        {
            if (shownDay < rules.Assist.UnlockDay || finished)
                return default;
            int target = MergeAssist.Target(rules, now);
            int stars = now.AssistStars - pendingStars;
            return new MergeAssistView(stars, target,
                shownDay == now.Day && !now.AllDaysCompleted ? stars >= target && Claims(rules, now) : previous.Ready);
        }

        /// <summary>
        /// 星满后要不要催领取。没有缺件、礼盒留到下一批时不催；首盒和“必须有缺件”之前没有可发的内容，策划版照样显示待领，点了才提示原因。
        /// </summary>
        private static bool Claims(MergeRules rules, IMergeQuery now) => MergeAssist.CheckClaim(rules, now) switch
        {
            MergeRejection.None => true,
            MergeRejection.AssistNothingToGive => !WaitsForMissing(rules, now),
            _ => false
        };

        /// <summary>
        /// 这颗星（<see cref="MergeEventKind.AssistStarAdded"/>）攒满了今天还能领的一盒，飞行时画得更大、带光。
        /// 星数取事件自带的：连交两单时，前一颗起飞那一刻最新状态已经满了。
        /// </summary>
        public static bool FillsBox(MergeRules rules, IMergeQuery now, in MergeEvent star) =>
            star.AssistStars >= star.AssistTarget && !MergeAssist.IsDayLimitReached(rules, now);

        /// <summary>领取被拒的提示文本；不是应援的拒绝时为 0。</summary>
        public static int RejectionText(MergeRules rules, IMergeQuery now, MergeRejection rejection) => rejection switch
        {
            MergeRejection.AssistLocked => TEXT_LOCKED,
            MergeRejection.AssistDayLimitReached => TEXT_DAY_LIMIT,
            MergeRejection.NotEnoughStars => TEXT_NOT_ENOUGH_STARS,
            MergeRejection.AssistNothingToGive when now.AssistBoxes == 0 => TEXT_NO_FIRST_PIECE,
            MergeRejection.AssistNothingToGive => WaitsForMissing(rules, now) ? TEXT_NO_MISSING : TEXT_NO_EMITTER,
            _ => 0
        };

        private static bool WaitsForMissing(MergeRules rules, IMergeQuery now) =>
            now.AssistBoxes > 0 && MergeAssist.NeedsMissing(rules, now);
    }
}
