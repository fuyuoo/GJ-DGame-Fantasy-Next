using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 派对之前的事件（合成、解遮罩、发奖、掉落）的播放，与派对画面重叠：逐条播，连续的遮罩变化同时起播、全部播完再播下一条，与平时相同。
    /// 声波先到的格子交给派对画面，它还没播的遮罩和掉落不再播，正在飞来的掉落立即停下，同一格不会出现两件棋子。
    /// 不引用 Unity，由 GameClientTests 覆盖。
    /// </summary>
    internal sealed class MergePartyPrelude
    {
        private readonly IMergeStageRun m_run;
        private readonly int m_end;
        private readonly Action<int> m_stopDrop;
        private readonly HashSet<int> m_lifted = new();
        // 正在飞来的掉落的落点格，没有时为 -1。
        private int m_dropping = -1;

        /// <param name="end">派对开始事件的下标，它之前的都由这里播。</param>
        /// <param name="stopDrop">停下正飞向这一格的掉落；停下后它按平时那样落地。</param>
        public MergePartyPrelude(IMergeStageRun run, int end, Action<int> stopDrop)
        {
            m_run = run;
            m_end = end;
            m_stopDrop = stopDrop;
        }

        public void Play() => PlayFrom(0);

        /// <summary>声波到达 <paramref name="cell"/>：棋盘格收起棋子，由派对画面接着画。</summary>
        public void Lift(int cell)
        {
            m_lifted.Add(cell);
            if (m_dropping == cell)
                m_stopDrop(cell);
            m_run.Show(MergeStageCell.Empty(cell));
        }

        private void PlayFrom(int index)
        {
            if (index >= m_end)
                return;
            int end = index + 1;
            while (m_run.Events[index].Kind == MergeEventKind.CellStateChanged && end < m_end &&
                   m_run.Events[end].Kind == MergeEventKind.CellStateChanged)
                end++;
            int playing = end - index;
            for (int i = index; i < end; i++)
                PlayEvent(i, () =>
                {
                    if (--playing == 0)
                        PlayFrom(end);
                });
        }

        private void PlayEvent(int index, Action done)
        {
            var item = m_run.Events[index];
            if (m_lifted.Contains(item.Target))
            {
                m_run.Land(index, MergeStageCell.Empty(item.Target));
                done();
                return;
            }
            if (item.Kind == MergeEventKind.PieceSpawned)
                m_dropping = item.Target;
            m_run.Play(index, () =>
            {
                m_dropping = -1;
                done();
            }, BoardAfter(item));
        }

        /// <summary>
        /// 一条事件落地后，它涉及的格子在中间棋盘上的样子：合成后源格空着，等掉落飞来；解开或掉落的棋子还要升级时，先显示升级前的。
        /// </summary>
        private MergeStageCell[] BoardAfter(MergeEvent item)
        {
            if (item.Kind == MergeEventKind.PiecesMerged)
                return new[] { MergeStageCell.Empty(item.Source), new MergeStageCell(item.Target, item.Piece) };
            return m_run.Events.Where(other => other.Kind == MergeEventKind.PartyPieceUpgraded && other.Target == item.Target)
                .Select(other => new MergeStageCell(other.Target, other.UpgradedFrom)).ToArray();
        }
    }
}
