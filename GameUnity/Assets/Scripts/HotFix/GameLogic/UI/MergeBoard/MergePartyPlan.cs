using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>升级派对的时长（秒），取 <c>TbMergePartyShowConfig</c>；除 <see cref="StartDelay"/> 外都从派对开始算。</summary>
    internal readonly struct MergePartyTimes
    {
        /// <summary>合成起播到派对开始。</summary>
        public readonly float StartDelay;
        /// <summary>派对全长。</summary>
        public readonly float Total;
        /// <summary>声波从触发格出发的时刻。</summary>
        public readonly float WaveStart;
        /// <summary>声波走到最远棋盘角的时长。</summary>
        public readonly float Wave;
        /// <summary>声波到达一格后换图的延迟。</summary>
        public readonly float SwapDelay;

        public MergePartyTimes(float startDelay, float total, float waveStart, float wave, float swapDelay)
        {
            StartDelay = startDelay;
            Total = total;
            WaveStart = waveStart;
            Wave = wave;
            SwapDelay = swapDelay;
        }
    }

    /// <summary>要升级的一件棋子。</summary>
    internal readonly struct MergePartyItem
    {
        public readonly int Cell;
        public readonly int From;
        public readonly int To;

        public MergePartyItem(int cell, int from, int to)
        {
            Cell = cell;
            From = from;
            To = to;
        }
    }

    /// <summary>
    /// 升级派对的排期：声波半径和每件棋子的响应时刻共用同一个距离。
    /// 坐标照策划版画布：每格 148 像素，第 0 格中心在 (96, 900)，向下为正。不引用 Unity，由 GameClientTests 覆盖。
    /// </summary>
    internal sealed class MergePartyPlan
    {
        public const float CELL = 148f;
        /// <summary>第 0 格中心。</summary>
        public const float FIRST_X = 96f, FIRST_Y = 900f;
        /// <summary>棋盘格区域的左缘和上缘。</summary>
        public const float BOARD_LEFT = FIRST_X - CELL / 2, BOARD_TOP = FIRST_Y - CELL / 2;
        /// <summary>声波到达后，棋子跳起、换图、落回格子的时长；到点交还给棋盘格显示。</summary>
        public const float SETTLE = 0.64f;
        /// <summary>声波到达后，一件棋子的全部效果（含底光和角标渐隐）的时长。</summary>
        public const float RESPONSE = 0.98f;

        /// <summary>一件棋子的响应。</summary>
        public readonly struct Response
        {
            /// <summary>在传入列表里的下标。</summary>
            public readonly int Index;
            public readonly MergePartyItem Item;
            public readonly float X, Y;
            /// <summary>声波到达的时刻。</summary>
            public readonly float Arrival;

            public Response(int index, MergePartyItem item, float x, float y, float arrival)
            {
                Index = index;
                Item = item;
                X = x;
                Y = y;
                Arrival = arrival;
            }
        }

        public MergePartyTimes Times { get; }
        /// <summary>触发格中心。</summary>
        public float X { get; }
        public float Y { get; }
        /// <summary>触发格到最远棋盘角的距离，声波用 <see cref="MergePartyTimes.Wave"/> 走完。</summary>
        public float Radius { get; }
        /// <summary>棋盘格区域的右缘和下缘。</summary>
        public float BoardRight { get; }
        public float BoardBottom { get; }
        /// <summary>按声波到达的先后排列。</summary>
        public IReadOnlyList<Response> Responses { get; }

        public MergePartyPlan(MergePartyTimes times, int columns, int rows, int source, IReadOnlyList<MergePartyItem> items)
        {
            Times = times;
            (X, Y) = Center(source, columns);
            BoardRight = BOARD_LEFT + CELL * columns;
            BoardBottom = BOARD_TOP + CELL * rows;
            Radius = Distance(Math.Max(X - BOARD_LEFT, BoardRight - X), Math.Max(Y - BOARD_TOP, BoardBottom - Y));
            Responses = items.Select((item, index) =>
            {
                var (x, y) = Center(item.Cell, columns);
                return new Response(index, item, x, y, times.WaveStart + times.Wave * Distance(x - X, y - Y) / Radius);
            }).OrderBy(response => response.Arrival).ToArray();
        }

        /// <summary>派对开始 <paramref name="age"/> 秒时已换成新棋子的件数。</summary>
        public int CountAt(float age)
        {
            int count = 0;
            while (count < Responses.Count && age >= Responses[count].Arrival + Times.SwapDelay)
                count++;
            return count;
        }

        /// <summary>
        /// 派对之前的一条事件（合成、解遮罩、掉落）落地后，它涉及的格子在中间棋盘上的样子，交给 <see cref="IMergeStageRun.Play"/>：
        /// 合成后源格空着，等掉落飞来；解开或掉落的棋子还要升级时，先显示升级前的。
        /// </summary>
        public static MergeStageCell[] BoardAfter(IReadOnlyList<MergeEvent> events, int index)
        {
            var item = events[index];
            if (item.Kind == MergeEventKind.PiecesMerged)
                return new[] { MergeStageCell.Empty(item.Source), new MergeStageCell(item.Target, item.Piece) };
            return events.Where(other => other.Kind == MergeEventKind.PartyPieceUpgraded && other.Target == item.Target)
                .Select(other => new MergeStageCell(other.Target, other.UpgradedFrom)).ToArray();
        }

        private static (float X, float Y) Center(int cell, int columns) =>
            (FIRST_X + CELL * (cell % columns), FIRST_Y + CELL * (cell / columns));

        private static float Distance(float x, float y) => (float)Math.Sqrt(x * x + y * y);
    }

    /// <summary>策划版动画共用的缓动函数（<c>src/base.js</c> 第 60 行、<c>src/v3/motion.js</c> 的 <c>spring</c>）。</summary>
    internal static class MergePartyEase
    {
        private static readonly float[] s_noise = Enumerable.Range(0, 256)
            .Select(i => (float)((Math.Sin(i * 345.618 + 15) * 4528.14 % 1 + 1) % 1)).ToArray();

        /// <summary>从 <paramref name="from"/> 到 <paramref name="to"/> 的线性进度，夹在 0 到 1。</summary>
        public static float Step(float from, float to, float at) => Math.Clamp((at - from) / (to - from), 0f, 1f);

        /// <summary>同 <see cref="Step"/>，首尾平滑。</summary>
        public static float Smooth(float from, float to, float at)
        {
            float t = Step(from, to, at);
            return t * t * (3 - 2 * t);
        }

        /// <summary>三次缓出。</summary>
        public static float Out(float t) => 1 - (1 - t) * (1 - t) * (1 - t);

        /// <summary>冲过头再回到 1。</summary>
        public static float Spring(float t) => 1 + 2.55f * (t - 1) * (t - 1) * (t - 1) + 1.55f * (t - 1) * (t - 1);

        /// <summary>0 到 1 之间起落一次。</summary>
        public static float Pulse(float t) => (float)Math.Sin(Math.PI * t);

        public static float Mix(float from, float to, float t) => from + (to - from) * t;

        /// <summary>第 <paramref name="i"/> 个固定的伪随机数，0 到 1；只用于摆放装饰。</summary>
        public static float Noise(int i) => s_noise[i];
    }
}
