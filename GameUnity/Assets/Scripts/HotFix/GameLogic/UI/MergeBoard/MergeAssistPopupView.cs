using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>应援弹窗的显示参数（策划版 <c>panels.js</c> 的 <c>openSupport</c>、<c>toolPreview</c>）。</summary>
    internal sealed class MergeAssistPopupView
    {
        public const int TEXT_FIRST_READY = 51000823;
        public const int TEXT_LATER_READY = 51000824;
        public const int TEXT_CLAIMED_TODAY = 51000825;
        public const int TEXT_ORDERS_SET = 51000826;
        public const int TEXT_FIRST_TOOL = 51000827;
        public const int TEXT_FIXED_TOOL = 51000828;
        public const int TEXT_EQUAL_TOOLS = 51000829;
        public const int TEXT_WEIGHTED_TOOLS = 51000830;
        public const int TEXT_FIRST_MATERIALS = 51000831;
        public const int TEXT_MATERIALS = 51000832;
        public const int TEXT_MATERIAL_RANGE = 51000833;
        public const int TEXT_UNLOCK = 51000891;
        // 首盒材料最多摆几种示意图标。
        private const int MAX_SAMPLES = 3;

        public int Stars { get; private set; }
        public int Target { get; private set; }
        /// <summary>主按钮是领取；否则是“知道了”，只关窗。</summary>
        public bool Ready { get; private set; }
        /// <summary>解锁弹窗：标题、说明和主按钮换掉，主按钮开始应援教学的演出。</summary>
        public bool Unlock { get; private set; }
        public string Intro { get; private set; }
        /// <summary>这一盒的道具：按盒数固定的是一件，随机的是全部抽得到的。</summary>
        public IReadOnlyList<int> Tools { get; private set; }
        public string ToolLabel { get; private set; }
        /// <summary>材料的示意图标：首盒是真的会发的前几种，之后是配置的示意棋子。</summary>
        public IReadOnlyList<int> Materials { get; private set; }
        public string MaterialLabel { get; private set; }

        /// <param name="entry">右上角入口此刻的显示，进度和能不能领取与它一致。</param>
        /// <param name="samples">首盒之后的示意棋子（应援配置表的客户端字段）。</param>
        /// <param name="unlock">第 3 天开工的解锁弹窗。</param>
        public static MergeAssistPopupView Of(MergeRules rules, IMergeQuery now, in MergeAssistView entry, IMergeBoardTexts texts,
            IReadOnlyList<int> samples, bool unlock = false)
        {
            var assist = rules.Assist;
            bool first = now.AssistBoxes == 0;
            var view = new MergeAssistPopupView
            {
                Stars = entry.Stars,
                Target = entry.Target,
                Ready = entry.Ready,
                Unlock = unlock,
                Intro = unlock ? texts.Text(TEXT_UNLOCK) : MergeAssist.IsDayLimitReached(rules, now) ? texts.Text(TEXT_CLAIMED_TODAY)
                    : entry.Ready ? first ? texts.Text(TEXT_FIRST_READY, assist.FirstMaterialCount) : texts.Text(TEXT_LATER_READY)
                    : entry.Stars >= entry.Target ? texts.Text(TEXT_ORDERS_SET)
                    : texts.Text(MergeAssistView.TEXT_NEED_ORDERS, entry.Target - entry.Stars)
            };
            view.ShowTools(assist, now.AssistBoxes, texts);
            if (first)
            {
                view.Materials = MergeAssist.FirstPieces(rules, now).Distinct().Take(MAX_SAMPLES).ToArray();
                view.MaterialLabel = texts.Text(TEXT_FIRST_MATERIALS, assist.FirstMaterialCount);
            }
            else
            {
                var counts = assist.LaterCounts.Where(item => item.Weight > 0).Select(item => item.Value).ToArray();
                int min = counts.Min(), max = counts.Max();
                view.Materials = samples;
                view.MaterialLabel = min == max ? texts.Text(TEXT_MATERIALS, min) : texts.Text(TEXT_MATERIAL_RANGE, min, max);
            }
            return view;
        }

        private void ShowTools(MergeAssistSettings assist, int boxes, IMergeBoardTexts texts)
        {
            if (boxes < assist.FixedTools.Count)
            {
                int tool = assist.FixedTools[boxes];
                Tools = new[] { tool };
                ToolLabel = boxes == 0 ? texts.Text(TEXT_FIRST_TOOL, texts.PieceName(tool))
                    : texts.Text(TEXT_FIXED_TOOL, boxes + 1, texts.PieceName(tool));
                return;
            }

            var drawn = assist.ToolWeights.Where(item => item.Weight > 0).ToArray();
            Tools = Array.ConvertAll(drawn, item => item.PieceId);
            ToolLabel = drawn.All(item => item.Weight == drawn[0].Weight) ? texts.Text(TEXT_EQUAL_TOOLS)
                : texts.Text(TEXT_WEIGHTED_TOOLS, string.Join("∶", drawn.Select(item => item.Weight)));
        }

        /// <summary>
        /// 这次交付把星攒满，之后要自动弹一次弹窗（策划版 <c>base.js:238</c>）：当日到上限不弹；从“必须有缺件”那天起，当天最后一单不弹。
        /// 委托全备齐、暂不能领时策划版照样弹，说明里写明星星已保留。
        /// </summary>
        public static bool OpensAfter(MergeRules rules, MergeCommitted commit)
        {
            var now = commit.After;
            return commit.Command.Kind == MergeCommandType.DeliverOrder &&
                Array.Exists(commit.Events, item => item.Kind == MergeEventKind.AssistStarAdded) && IsFull(rules, now) &&
                (!MergeAssist.NeedsMissing(rules, now) ||MergeOrders.Active(rules, now).Count > 0);
        }

        /// <summary>星满、没到当日上限：轮到自动弹出时再核对一次。</summary>
        public static bool IsFull(MergeRules rules, IMergeQuery now) => MergeAssist.IsUnlocked(rules, now) &&
            now.AssistStars >= MergeAssist.Target(rules, now) && !MergeAssist.IsDayLimitReached(rules, now);
    }
}
