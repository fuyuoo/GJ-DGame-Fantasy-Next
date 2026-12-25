using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>发奖表现的时刻（秒），都从领取那一刻算。前四项取应援配置表，其余取 <c>MergeAssistTweenSettings</c>。</summary>
    internal struct MergeAssistGiftTimes
    {
        /// <summary>礼盒打开。</summary>
        public float Open;
        /// <summary>回到右上角。</summary>
        public float Dock;
        /// <summary>第一件起飞。</summary>
        public float Launch;
        /// <summary>两件起飞的间隔。</summary>
        public float Interval;
        /// <summary>从中央回到右上角用的时长。</summary>
        public float Return;
        /// <summary>一件飞行的时长；落点每低 <see cref="FarDistance"/> 再加 <see cref="FlightFar"/>，最多加这么多。</summary>
        public float Flight;
        public float FlightFar;
        public float FarDistance;
        /// <summary>最后一件落地后多久结束；落到棋盘的道具带闪光，更久。</summary>
        public float Settle;
        public float ToolSettle;
    }

    /// <summary>
    /// 发奖飞行的排期，照策划版 <c>support-motion.js</c> 的 <c>startGiftSequence</c>。
    /// 坐标照策划版画布，向下为正。不引用 Unity，由 GameClientTests 覆盖。
    /// </summary>
    internal sealed class MergeAssistGiftPlan
    {
        /// <summary>一件奖励。</summary>
        public readonly struct Gift
        {
            /// <summary>对应的发放事件在这条指令里的下标。</summary>
            public readonly int Event;
            /// <summary>目标格，-1 为临时奖励仓。</summary>
            public readonly int Cell;
            public readonly int Piece;
            /// <summary>落到棋盘的道具，落地有闪光和提示音。</summary>
            public readonly bool Tool;
            public readonly float Launch, Land;

            public Gift(int index, int cell, int piece, bool tool, float launch, float land)
            {
                Event = index;
                Cell = cell;
                Piece = piece;
                Tool = tool;
                Launch = launch;
                Land = land;
            }

            /// <summary>落地效果播完的时刻；道具带闪光，更久。</summary>
            public float End(float settle, float toolSettle) => Land + (Tool ? toolSettle : settle);
        }

        public MergeAssistGiftTimes Times { get; }
        /// <summary>按发放次序，也是起飞次序。</summary>
        public IReadOnlyList<Gift> Gifts { get; }
        /// <summary>整段结束的时刻。</summary>
        public float End { get; }
        /// <summary>进临时奖励仓的件数。</summary>
        public int Stored { get; }

        /// <param name="fromY">礼盒在右上角时的中心。</param>
        /// <param name="targetY">目标格（-1 为临时奖励仓）的中心。</param>
        public MergeAssistGiftPlan(MergeAssistGiftTimes times, MergeRules rules, IReadOnlyList<MergeEvent> events, float fromY,
            Func<int, float> targetY)
        {
            Times = times;
            var gifts = new List<Gift>();
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Kind != MergeEventKind.AssistGiftGiven)
                    continue;
                int cell = events[i].Target, piece = events[i].Piece;
                bool tool = cell >= 0 && rules.Pieces[piece].Kind == PieceKind.Tool;
                float launch = times.Launch + gifts.Count * times.Interval;
                float land = launch + times.Flight + times.FlightFar * Math.Clamp((targetY(cell) - fromY) / times.FarDistance, 0f, 1f);
                var gift = new Gift(i, cell, piece, tool, launch, land);
                gifts.Add(gift);
                End = Math.Max(End, gift.End(times.Settle, times.ToolSettle));
                if (cell < 0)
                    Stored++;
            }
            Gifts = gifts;
        }
    }
}
