using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 合成吸引的选对与计时：什么时候检查、播哪一对、什么时候停，变化时才通知界面（<see cref="IMergeBoardView.PlayAttract"/>、
    /// <see cref="IMergeBoardView.StopAttract"/>）。能不能播（可操作、前台、手势、入场）由界面逻辑判断，不能播时调 <see cref="Interrupt"/>。
    /// “会不会合成”（含格子有没有被表现队列锁定）只用构造时给的判定，与拖动合成提示、松手提交是同一个；
    /// 状态投影和订单标记由界面逻辑查好传入。
    /// </summary>
    internal sealed class MergeAttractWatch
    {
        private readonly IMergeBoardView m_view;
        private readonly Func<IMergeQuery, int, int, bool> m_merges;
        // 距上次检查累计的秒数。
        private float m_elapsed;
        // 下一次取对的序号，只属于这次页面会话。
        private int m_cursor;
        // 界面正在播的一对，没有在播为 null。
        private (int First, int Second)? m_playing;
        private readonly List<(int First, int Second)> m_priority = new();
        private readonly List<(int First, int Second)> m_normal = new();
        // 一次检查用的分组：每一格的同组下一格（没有为 -1），和分组时每组当前最前的一格。
        private int[] m_next = Array.Empty<int>();
        private readonly Dictionary<long, int> m_heads = new();

        /// <param name="merges">在给定状态上，把第一个格子拖到第二个格子会不会合成。</param>
        public MergeAttractWatch(IMergeBoardView view, Func<IMergeQuery, int, int, bool> merges)
        {
            m_view = view;
            m_merges = merges;
        }

        /// <summary>有一对在播，从开始到下一次检查；中间的尾停也算。</summary>
        public bool Playing => m_playing != null;

        /// <summary>累计一帧；满 <paramref name="interval"/> 秒时清零并返回真，由界面逻辑接着调 <see cref="Check"/>。</summary>
        public bool Advance(float deltaSeconds, float interval)
        {
            m_elapsed += deltaSeconds;
            if (m_elapsed < interval)
                return false;

            m_elapsed = 0;
            return true;
        }

        /// <summary>累计清零，再满一个间隔才检查；不影响在播的一对。</summary>
        public void Restart() => m_elapsed = 0;

        /// <summary>累计清零，并让在播的一对补间复位。</summary>
        public void Interrupt()
        {
            Restart();
            Stop(false);
        }

        /// <summary>通知界面停止；没有在播时不通知。<paramref name="immediate"/> 为真时界面直接到终态（关页、恢复、重建），否则补间复位。</summary>
        public void Stop(bool immediate)
        {
            if (m_playing == null)
                return;

            m_playing = null;
            m_view.StopAttract(immediate);
        }

        /// <summary>最近一次 <see cref="Collect"/> 找到了可合成的一对，与是否在播无关。</summary>
        public bool HasPairs => Pairs.Count > 0;

        /// <summary>
        /// 现在轮到的一对，两次播放之间也有，没有时为空：在播的，没有在播时是下一次检查会播的。按最近一次 <see cref="Collect"/> 的结果，
        /// 在播的一对已经不成立时不算。
        /// </summary>
        public (int First, int Second)? Turn =>
            m_playing is { } playing && (m_priority.Contains(playing) || m_normal.Contains(playing)) ? playing
            : HasPairs ? Pairs[m_cursor % Pairs.Count] : null;

        // 要播的那一级。
        private List<(int First, int Second)> Pairs => m_priority.Count > 0 ? m_priority : m_normal;

        /// <summary>
        /// 一次检查：重新找出全部一对，在要播的那一级里取游标所指的一对通知界面播放，游标加一；
        /// 没有可播的一对时游标归零，并停掉还在播的一对。
        /// </summary>
        public void Check(IMergeQuery now, MergeRules rules, IReadOnlyList<MergeOrderBadge> badges)
        {
            Collect(now, rules, badges);
            var pairs = Pairs;
            if (pairs.Count == 0)
            {
                m_cursor = 0;
                Stop(false);
                return;
            }

            int index = m_cursor % pairs.Count;
            m_cursor = index + 1;
            m_playing = pairs[index];
            m_view.PlayAttract(pairs[index].First, pairs[index].Second);
        }

        /// <summary>
        /// 按同一个投影找出全部一对（两格任一方向会合成，无向，有订单标记的格子不参与），
        /// 按（小格下标，大格下标）升序排列；任一枚在半遮罩格或是发射器的是优先组合，有优先组合时只播优先组合。只找，不影响播放。
        /// </summary>
        public void Collect(IMergeQuery now, MergeRules rules, IReadOnlyList<MergeOrderBadge> badges)
        {
            m_priority.Clear();
            m_normal.Clear();
            GroupCells(now, rules, badges);
            int count = now.Cells.Count;
            for (int first = 0; first < count; first++)
            {
                for (int second = m_next[first]; second >= 0; second = m_next[second])
                {
                    if (!Merges(now, first, second))
                        continue;

                    bool priority = now.States[first] == CellState.HalfMask || now.States[second] == CellState.HalfMask ||
                        rules.Pieces[now.Cells[first]].Emitter != null || rules.Pieces[now.Cells[second]].Emitter != null;
                    (priority ? m_priority : m_normal).Add((first, second));
                }
            }
        }

        /// <summary>两格任一方向会合成。</summary>
        public bool Merges(IMergeQuery now, int first, int second) =>
            m_merges(now, first, second) || m_merges(now, second, first);

        /// <summary>一次检查，只播引导正在教的这一对（顺序不限）；它现在不能合成（如格子在播表现）时停播。不动游标。</summary>
        public void PlayOnly(IMergeQuery now, int from, int to)
        {
            if (!Merges(now, from, to))
            {
                Stop(false);
                return;
            }

            var pair = (First: Math.Min(from, to), Second: Math.Max(from, to));
            m_playing = pair;
            m_view.PlayAttract(pair.First, pair.Second);
        }

        /// <summary>状态变了：在播的一对不再成立时停掉，仍成立时不打断。</summary>
        public void Recheck(IMergeQuery now, IReadOnlyList<MergeOrderBadge> badges)
        {
            if (m_playing is { } pair && !IsPair(now, badges, pair.First, pair.Second))
                Stop(false);
        }

        // 两格都有棋子且没有订单标记（底板或绿勾），任一方向会合成。
        private bool IsPair(IMergeQuery now, IReadOnlyList<MergeOrderBadge> badges, int first, int second) =>
            Attractable(now, badges, first) && Attractable(now, badges, second) && Merges(now, first, second);

        /// <summary>
        /// 把参与的格子按棋子的链和等级分组：只有同链同级才可能合成，不同组的不用逐对问。
        /// 填好 <see cref="m_next"/> 后，从每一格沿它往后走就是同组里下标更大的格子，配对顺序仍是升序。
        /// </summary>
        private void GroupCells(IMergeQuery now, MergeRules rules, IReadOnlyList<MergeOrderBadge> badges)
        {
            int count = now.Cells.Count;
            if (m_next.Length != count)
                m_next = new int[count];
            m_heads.Clear();
            for (int cell = count - 1; cell >= 0; cell--)
            {
                m_next[cell] = -1;
                if (!Attractable(now, badges, cell))
                    continue;

                var piece = rules.Pieces[now.Cells[cell]];
                long group = ((long)piece.ChainId << 32) | (uint)piece.Level;
                if (m_heads.TryGetValue(group, out int next))
                    m_next[cell] = next;
                m_heads[group] = cell;
            }
        }

        private static bool Attractable(IMergeQuery now, IReadOnlyList<MergeOrderBadge> badges, int cell) =>
            now.Cells[cell] != 0 && !(cell < badges.Count && badges[cell] != MergeOrderBadge.None);
    }
}
