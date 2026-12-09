using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的表现任务队列。每条要等表现落地的指令是一个任务：任务涉及的格子和完成的订单卡在播完前锁定，
    /// 已结算但没落地的收益和临时奖励仓件数记在这里，显示值 = 逻辑值 − 未落地部分。
    /// 涉及同一格的任务按提交顺序播放，其余并行；事件逐条交给界面播放，到落地时刻回调 <c>land</c>。
    /// </summary>
    internal sealed class MergePresentationQueue : IDisposable
    {
        private sealed class PresentationTask
        {
            public MergeCommand Command;
            /// <summary>这条指令完成的订单在当天序列里的位置，-1 为没有；播完前这张订单卡锁定。</summary>
            public int OrderIndex = -1;
            public MergeEvent[] Events;
            /// <summary>每条事件的表现分类，顺序同 <see cref="Events"/>。</summary>
            public EventPresentation[] Presentations;
            public IMergeQuery After;
            public readonly HashSet<int> Cells = new();
            public bool Done;
        }

        /// <summary>一条事件对表现意味着什么，由 <see cref="Classify"/> 给出。</summary>
        private readonly struct EventPresentation
        {
            /// <summary>落地时显示会变的格子，也是播放期间锁定的格子。</summary>
            public readonly int[] Cells;
            /// <summary>不延迟：不用排队，提交时直接显示。</summary>
            public readonly bool Immediate;
            /// <summary>花费：提交时已经显示，不播放也不落地。</summary>
            public readonly bool Cost;
            /// <summary>落地才兑现的资源收益：资源类型和数量，数量 0 为没有。</summary>
            public readonly RewardType GainType;
            public readonly int Gain;
            /// <summary>落地才显示的临时奖励仓件数。</summary>
            public readonly int Depot;
            /// <summary>完成的订单在当天序列里的位置，-1 为没有。</summary>
            public readonly int OrderIndex;

            public EventPresentation(int[] cells, bool immediate, bool cost = false, RewardType gainType = default,
                int gain = 0, int depot = 0, int orderIndex = -1)
            {
                Cells = cells;
                Immediate = immediate;
                Cost = cost;
                GainType = gainType;
                Gain = gain;
                Depot = depot;
                OrderIndex = orderIndex;
            }
        }

        private readonly IMergeBoardView m_view;
        private readonly Action<IMergeQuery, MergeEvent> m_land;
        private readonly Action m_refresh;
        private readonly List<PresentationTask> m_tasks = new();
        // 已结算但还没落地的收益，下标为 RewardType。
        private readonly int[] m_pendingGains = new int[(int)RewardType.Diamond + 1];
        private CancellationTokenSource m_cancel = new();

        /// <param name="land">一条事件落地：参数是该指令生效后的逻辑状态和这条事件；未落地收益已先扣掉。</param>
        /// <param name="refresh">任务入队或播完后重新显示。</param>
        public MergePresentationQueue(IMergeBoardView view, Action<IMergeQuery, MergeEvent> land, Action refresh)
        {
            m_view = view;
            m_land = land;
            m_refresh = refresh;
        }

        /// <summary>没有任务在播。</summary>
        public bool Idle => m_tasks.Count == 0;

        /// <summary>有订单交付的表现还在播。</summary>
        public bool PlaysOrder => m_tasks.Exists(task => task.OrderIndex >= 0);

        /// <summary>还没落地的临时奖励仓件数。</summary>
        public int PendingDepot { get; private set; }

        /// <summary>还没落地的某种资源收益。</summary>
        public int PendingGain(RewardType type) => m_pendingGains[(int)type];

        public bool IsLocked(int cell)
        {
            foreach (var task in m_tasks)
            {
                if (task.Cells.Contains(cell))
                    return true;
            }
            return false;
        }

        public bool IsOrderLocked(int index)
        {
            foreach (var task in m_tasks)
            {
                if (task.OrderIndex == index)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 这批事件可以直接显示、不用排队：全是不延迟的结果，而且不落在正在播放表现的格子上
        /// （落在上面的排到那条表现后面，免得被它的落地盖掉）。
        /// </summary>
        public bool ShowsAtOnce(MergeEvent[] events) => Array.TrueForAll(events, item =>
        {
            var presentation = Classify(item);
            return presentation.Immediate && !Array.Exists(presentation.Cells, IsLocked);
        });

        /// <summary>把一条已提交的指令排成任务：锁格、锁订单卡、记下未落地收益，重新显示后开始播放。</summary>
        public void Enqueue(MergeCommitted commit)
        {
            var task = new PresentationTask
            {
                Command = commit.Command, Events = commit.Events, Presentations = Array.ConvertAll(commit.Events, Classify),
                After = commit.After
            };
            foreach (var presentation in task.Presentations)
            {
                task.Cells.UnionWith(presentation.Cells);
                if (presentation.OrderIndex >= 0)
                    task.OrderIndex = presentation.OrderIndex;
                if (presentation.Gain != 0)
                    m_pendingGains[(int)presentation.GainType] += presentation.Gain;
                PendingDepot += presentation.Depot;
            }

            var earlier = m_tasks.FindAll(other => other.Cells.Overlaps(task.Cells));
            m_tasks.Add(task);
            m_refresh();
            Play(task, earlier, m_cancel.Token).Forget();
        }

        private async UniTaskVoid Play(PresentationTask task, List<PresentationTask> earlier, CancellationToken token)
        {
            // 正在播放的事件下标，以及它是否已经落地；每条事件只落地一次。
            int index = 0;
            bool landed = false;
            void LandOnce()
            {
                if (landed || token.IsCancellationRequested)
                    return;
                landed = true;
                Land(task, index);
            }

            try
            {
                // 涉及同一格子的更早任务先播完。
                while (earlier.Exists(other => !other.Done))
                {
                    await UniTask.Yield();
                    if (token.IsCancellationRequested)
                        return;
                }

                for (; index < task.Events.Length; index++, landed = false)
                {
                    // 花费在提交时已经显示。
                    if (task.Presentations[index].Cost)
                        continue;

                    // 界面没有在播放中途落地的，播完时落地。
                    await m_view.Play(task.Events[index], task.Command, LandOnce, token);
                    if (token.IsCancellationRequested)
                        return;
                    LandOnce();
                }
            }
            finally
            {
                // 取消时任务已由 Skip 清掉。表现抛出异常时（由 UniTask 记录），
                // 还没落地的事件直接落地并结束任务，格子不会一直锁着。
                if (!token.IsCancellationRequested)
                {
                    for (; index < task.Events.Length; index++, landed = false)
                    {
                        if (!task.Presentations[index].Cost)
                            LandOnce();
                    }

                    task.Done = true;
                    m_tasks.Remove(task);
                    m_refresh();
                }
            }
        }

        private void Land(PresentationTask task, int index)
        {
            var presentation = task.Presentations[index];
            if (presentation.Gain != 0)
                m_pendingGains[(int)presentation.GainType] -= presentation.Gain;
            PendingDepot -= presentation.Depot;
            m_land(task.After, task.Events[index]);
        }

        /// <summary>事件落地时显示会变的格子，也是播放期间锁定的格子。</summary>
        public static int[] ChangedCells(MergeEvent item) => Classify(item).Cells;

        /// <summary>
        /// 每种事件对表现意味着什么，新增事件类型只改这里；没有列出的类型直接报错。
        /// 移动、交换、花费、跳过充能、撤销、入包、出包、扩容不延迟；气泡到期在指令之前已经按时间显示出来了。
        /// 其余结果都要等表现落地。发射器自己和发奖的遮罩格只是飞行的起点，不在变化的格子里，所以发射器可以连点。
        /// </summary>
        private static EventPresentation Classify(MergeEvent item) => item.Kind switch
        {
            MergeEventKind.PieceMoved or MergeEventKind.PiecesSwapped => Now(item.Source, item.Target),
            MergeEventKind.PiecesMerged => Later(item.Source, item.Target),
            MergeEventKind.CellStateChanged or MergeEventKind.PieceSpawned or MergeEventKind.BubbleReleased
                or MergeEventKind.RewardClaimed or MergeEventKind.EmitterDepleted => Later(item.Target),
            MergeEventKind.BubbleEnded => item.Expired ? Now(item.Target) : Later(item.Target),
            MergeEventKind.PieceCollected or MergeEventKind.PieceDisposed => Later(item.Source),
            MergeEventKind.PieceRestored or MergeEventKind.PieceTaken => Now(item.Target),
            MergeEventKind.PieceStored => Now(item.Source),
            MergeEventKind.ChargeSkipped or MergeEventKind.BagExpanded => Now(),
            // 交付从背包扣的棋子不涉及棋盘格。
            MergeEventKind.PieceDelivered => item.Source < 0 ? Later() : Later(item.Source),
            MergeEventKind.DayRewardReady or MergeEventKind.DayAdvanced => Later(),
            MergeEventKind.ResourceChanged => item.Amount < 0
                ? new EventPresentation(Array.Empty<int>(), immediate: true, cost: true)
                : new EventPresentation(Array.Empty<int>(), immediate: false, gainType: item.ResourceType,
                    gain: item.Amount),
            MergeEventKind.RewardStored => new EventPresentation(Array.Empty<int>(), immediate: false, depot: item.Amount),
            MergeEventKind.OrderDelivered =>
                new EventPresentation(Array.Empty<int>(), immediate: false, orderIndex: item.OrderIndex),
            _ => throw new ArgumentOutOfRangeException(nameof(item), item.Kind, "事件类型没有表现分类")
        };

        private static EventPresentation Now(params int[] cells) => new(cells, immediate: true);

        private static EventPresentation Later(params int[] cells) => new(cells, immediate: false);

        /// <summary>丢掉全部任务和未落地的收益，正在播放的补间直接完成；之后由调用方按最新状态重建显示。</summary>
        public void Skip()
        {
            m_cancel.Cancel();
            m_cancel.Dispose();
            m_cancel = new CancellationTokenSource();
            m_view.CompleteAnimations();
            m_tasks.Clear();
            Array.Clear(m_pendingGains, 0, m_pendingGains.Length);
            PendingDepot = 0;
        }

        public void Dispose()
        {
            Skip();
            m_cancel.Dispose();
        }
    }
}
