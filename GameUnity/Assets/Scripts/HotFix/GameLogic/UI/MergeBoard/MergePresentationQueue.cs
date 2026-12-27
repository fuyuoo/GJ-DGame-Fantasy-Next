using System;
using System.Collections.Generic;
using System.Threading;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的表现任务队列。每条要等表现落地的指令是一个任务：任务涉及的格子和完成的订单卡在播完前锁定，
    /// 已结算但没落地的收益和临时奖励仓件数记在这里，显示值 = 逻辑值 − 未落地部分。
    /// 涉及同一格的任务按提交顺序播放，其余并行：更早的同格任务播完时，在同一次调用里开始等它的任务。
    /// 事件逐条交给界面播放，到落地时刻回调 <c>land</c>，播完回调后才播下一条；连续的遮罩变化
    /// 同时交给界面、同时翻开，整批播完才播下一条，每格在自己那条播完后解锁。
    /// 换天（领日奖励）例外：它的 <c>land</c> 是“放行”（玩家在奖励弹窗点了领取），队列在同一次调用里按事件顺序
    /// 同时起播这条指令的其余全部事件（日奖励收益、经营日遮罩），各自落地时各自兑现或显示；换天的表现没放行就播完时
    /// 视为放行加播完。放行即把进度卡切到新一天（<see cref="DayReleased"/>）；它和其余事件全部播完后请求界面播放新一天弹窗，
    /// 界面回报完成时换天自己的其余显示变化（经营日、新一天订单与入场、解除模态）才落地。
    /// 交付得到的应援星与订单完成同时起播，自己落地，不挡后面的奖励；它也播完任务才结束。
    /// 指令带整段表现（<see cref="IMergeStage"/>）时，全部事件的起播与落地由它决定，还可以锁住整盘、推迟可交付反馈；
    /// 任务从队列移除（播完、出错、<see cref="Skip"/>）时两者一起解除。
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
            /// <summary>每条事件的反馈，顺序同 <see cref="Events"/>；整条没有反馈时为 null。</summary>
            public MergeFeedback?[] Feedback;
            public readonly HashSet<int> Cells = new();
            /// <summary>开始播放时的取消令牌，没开始时为默认值；<see cref="Skip"/> 后它被取消，这个任务的回调全部作废。</summary>
            public CancellationToken Token;
            /// <summary>已经交给界面开始播放（之前可能在等同格的更早任务）。</summary>
            public bool Started => Token != default;
            /// <summary>每条事件是否已经落地，顺序同 <see cref="Events"/>；每条事件只落地一次。</summary>
            public bool[] Landed;
            /// <summary>每条事件的表现是否已经播完，顺序同 <see cref="Events"/>；遮罩格在涉及它的事件都播完后提前解锁。</summary>
            public bool[] Played;
            /// <summary>与订单完成同时起播的加星事件下标，-1 为没有。</summary>
            public int Star = -1;
            /// <summary>其余事件都播完了，只等 <see cref="Star"/> 播完。</summary>
            public bool AwaitsStar;
            /// <summary>任务已经结束；同批其他事件之后的回调一律忽略。</summary>
            public bool Ended;
            /// <summary>换天已经放行（玩家点了领取，或弹窗没放行就关掉）。</summary>
            public bool DayReleased;
            /// <summary>最后一次落地的重新显示已经按任务结束、格子解锁算，结束时不再重新显示。</summary>
            public bool ShownFinished;
            /// <summary>整段表现，按事件顺序逐条播放的任务为 null。</summary>
            public IMergeStage Stage;
            /// <summary>整段表现的这次播放，开始后才有。</summary>
            public StageRun Run;
        }

        /// <summary>交给整段表现的播放入口；任务结束或 <see cref="Skip"/> 之后全部忽略。</summary>
        private sealed class StageRun : IMergeStageRun
        {
            private readonly MergePresentationQueue m_queue;
            private readonly PresentationTask m_task;
            private readonly CancellationTokenSource m_stop;
            // 蝴蝶补件里还没放行的各件。
            private readonly List<MergeEvent> m_fills;

            public StageRun(MergePresentationQueue queue, PresentationTask task)
            {
                m_queue = queue;
                m_task = task;
                m_fills = new List<MergeEvent>(Array.FindAll(task.Events, item => item.Kind == MergeEventKind.ButterflyFilled));
                m_stop = CancellationTokenSource.CreateLinkedTokenSource(task.Token);
                Token = m_stop.Token;
            }

            public MergeCommand Command => m_task.Command;
            public IReadOnlyList<MergeEvent> Events => m_task.Events;
            public CancellationToken Token { get; }

            public void Play(int index, Action done, params MergeStageCell[] board)
            {
                if (Running(m_task))
                    m_queue.PlayEvent(m_task, index, 0, () => m_queue.LandWithFeedback(m_task, index, board), () =>
                    {
                        if (Running(m_task))
                            done?.Invoke();
                    });
            }

            public void Land(int index, params MergeStageCell[] board)
            {
                if (Running(m_task))
                    m_queue.LandOrAbort(m_task, 0, () => m_queue.LandOnce(m_task, index, board));
            }

            public void Show(params MergeStageCell[] board)
            {
                if (Running(m_task))
                    m_queue.LandOrAbort(m_task, 0, () =>
                    {
                        m_queue.ShowUnsettled(UnsettledCells(m_task, -1), board);
                        m_queue.m_refresh();
                    });
            }

            public void ReleaseOrder(int orderId, int piece)
            {
                if (!Running(m_task) || !m_task.Stage.DelaysDeliverable)
                    return;
                int fill = m_fills.FindIndex(item => item.Value == orderId && item.Piece == piece);
                if (fill >= 0)
                    m_fills.RemoveAt(fill);
                else if (Array.Exists(m_task.Events, item => item.Kind == MergeEventKind.ButterflyFilled && item.Value == orderId))
                    return;
                bool last = !m_fills.Exists(item => item.Value == orderId);
                m_queue.LandOrAbort(m_task, 0, () => m_queue.m_release?.Invoke(orderId, piece, last));
            }

            public void Complete()
            {
                if (Running(m_task))
                    m_queue.LandOrAbort(m_task, 0, () => m_queue.LandRestAndFinish(m_task, 0));
            }

            public void Stop()
            {
                m_stop.Cancel();
                m_stop.Dispose();
            }
        }

        /// <summary>重算合并：队列把哪次重新显示并掉，不表示画面何时落地。整段表现不合并。</summary>
        private enum RefreshMerge
        {
            /// <summary>不合并。</summary>
            None,
            /// <summary>排在最前时，入队的重新显示并进开始播放时的落地。没有当场落地也只是晚到播放开始之后。</summary>
            IntoStart,
            /// <summary>排在最后时，任务结束的重新显示并进落地：落地的那次已经按任务结束算。</summary>
            IntoLanding
        }

        /// <summary>一条事件对表现意味着什么，由 <see cref="Classify"/> 给出。</summary>
        private readonly struct EventPresentation
        {
            /// <summary>落地时显示会变的格子，也是播放期间锁定的格子。</summary>
            public readonly int[] Cells;
            /// <summary>这条事件把哪次重新显示并掉。</summary>
            public readonly RefreshMerge Refresh;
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
            /// <summary>落地才显示的应援星。</summary>
            public readonly int Star;

            public EventPresentation(int[] cells, RefreshMerge refresh, bool immediate, bool cost = false,
                RewardType gainType = default, int gain = 0, int depot = 0, int orderIndex = -1, int star = 0)
            {
                Star = star;
                Cells = cells;
                Refresh = refresh;
                Immediate = immediate;
                Cost = cost;
                GainType = gainType;
                Gain = gain;
                Depot = depot;
                OrderIndex = orderIndex;
            }
        }

        private readonly IMergeBoardView m_view;
        private readonly Action<IMergeQuery, MergeEvent, IReadOnlyCollection<int>> m_land;
        private readonly Action<IReadOnlyList<MergeStageCell>> m_show;
        private readonly Action m_refresh;
        private readonly Action<int, int, bool> m_release;
        private readonly List<PresentationTask> m_tasks = new();
        // 已结算但还没落地的收益，下标为 RewardType。
        private readonly int[] m_pendingGains = new int[(int)RewardType.Diamond + 1];
        private CancellationTokenSource m_cancel = new();
        // 入队的重新显示并入随即的落地，还没有落地。
        private bool m_refreshDue;

        /// <param name="land">
        /// 一条事件落地，只改显示状态，随后由队列重新显示：参数是该指令生效后的逻辑状态、这条事件，以及还没到最终内容的格子
        /// （同一指令里没落地的事件还要改它们，这次不能显示成最终内容）；未落地收益已先扣掉。
        /// </param>
        /// <param name="show">
        /// 给出中间棋盘，只改显示状态，在 <paramref name="land"/> 之前调用：逐条播放时，后面才生成棋子的落点格先显示为空格
        /// （例如合成掉落落在腾空的源格）；整段表现时是它自己给的内容。
        /// </param>
        /// <param name="refresh">任务入队、事件落地或任务播完后重新显示。</param>
        /// <param name="release">
        /// 整段表现放行一件（<see cref="IMergeStageRun.ReleaseOrder"/>），由它自己重新显示：订单 ID、棋子 ID、这条指令补给这张订单的各件是否都已放行。
        /// </param>
        public MergePresentationQueue(IMergeBoardView view, Action<IMergeQuery, MergeEvent, IReadOnlyCollection<int>> land,
            Action<IReadOnlyList<MergeStageCell>> show, Action refresh, Action<int, int, bool> release = null)
        {
            m_release = release;
            m_view = view;
            m_land = land;
            m_show = show;
            m_refresh = refresh;
        }

        /// <summary>没有任务在播。</summary>
        public bool Idle => m_tasks.Count == 0;

        /// <summary>有订单交付的表现还在播。</summary>
        public bool PlaysOrder => m_tasks.Exists(task => task.OrderIndex >= 0);

        /// <summary>领日奖励已经放行、换天还没生效：进度卡此刻显示新一天（来源点领取即收起完成长条），其余换天显示仍推迟。</summary>
        public bool DayReleased => m_tasks.Exists(task => task.DayReleased);

        /// <summary>有整段表现要求锁住整盘（见 <see cref="IMergeStage.LocksBoard"/>）。</summary>
        public bool LocksBoard => m_tasks.Exists(task => task.Stage is { LocksBoard: true });

        /// <summary>有整段表现要求推迟可交付反馈（见 <see cref="IMergeStage.DelaysDeliverable"/>）。</summary>
        public bool DelaysDeliverable => m_tasks.Exists(task => task.Stage is { DelaysDeliverable: true });

        /// <summary>推迟可交付反馈的整段表现正在给这张订单补件（蝴蝶补件）。</summary>
        public bool Fills(int orderId) => m_tasks.Exists(task => task.Stage is { DelaysDeliverable: true } &&
            Array.Exists(task.Events, item => item.Kind == MergeEventKind.ButterflyFilled && item.FilledOrderId == orderId));

        /// <summary>还没落地的临时奖励仓件数。</summary>
        public int PendingDepot { get; private set; }

        /// <summary>还没落地的应援星数。</summary>
        public int PendingStars { get; private set; }

        /// <summary>礼盒发到棋盘、还没落地的件数；<paramref name="piece"/> 不为 0 时只数这种棋子。</summary>
        public int PendingGifts(int piece = 0)
        {
            int count = 0;
            foreach (var task in m_tasks)
            {
                for (int i = 0; i < task.Events.Length; i++)
                {
                    var item = task.Events[i];
                    if (item.Kind == MergeEventKind.AssistGiftGiven && item.Target >= 0 && !task.Landed[i] && (piece == 0 || item.Piece == piece))
                        count++;
                }
            }
            return count;
        }

        /// <summary>还没落地的某种资源收益。</summary>
        public int PendingGain(RewardType type) => m_pendingGains[(int)type];

        /// <summary>有资源收益还没落地。</summary>
        public bool HasPendingGain => Array.Exists(m_pendingGains, gain => gain != 0);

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

        /// <summary>
        /// 把一条已提交的指令排成任务：锁格、锁订单卡、记下未落地收益，重新显示后开始播放；
        /// 第一条表现的重算并进开始播放的（<see cref="RefreshMerge.IntoStart"/>）只在落地时重新显示一次。返回前一定已经重新显示过。
        /// <paramref name="feedback"/> 是各条事件的反馈（顺序同事件，可为 null），在那条事件开始播放时交给界面。
        /// <paramref name="stage"/> 不为 null 时全部事件交给这段整段表现。
        /// </summary>
        public void Enqueue(MergeCommitted commit, MergeFeedback?[] feedback = null, IMergeStage stage = null)
        {
            var task = new PresentationTask
            {
                Command = commit.Command, Events = commit.Events, Presentations = Array.ConvertAll(commit.Events, Classify),
                After = commit.After, Feedback = feedback, Landed = new bool[commit.Events.Length],
                Played = new bool[commit.Events.Length], Stage = stage
            };
            foreach (var presentation in task.Presentations)
            {
                task.Cells.UnionWith(presentation.Cells);
                if (presentation.OrderIndex >= 0)
                    task.OrderIndex = presentation.OrderIndex;
                if (presentation.Gain != 0)
                    m_pendingGains[(int)presentation.GainType] += presentation.Gain;
                PendingDepot += presentation.Depot;
                PendingStars += presentation.Star;
            }

            m_tasks.Add(task);
            int first = NextPlayed(task, 0);
            m_refreshDue = stage == null && first < task.Events.Length &&
                task.Presentations[first].Refresh == RefreshMerge.IntoStart;
            if (!m_refreshDue)
                m_refresh();
            try
            {
                StartReady();
            }
            finally
            {
                // 在等同格的更早任务，或界面没有当场落地：补上入队的重新显示。
                if (m_refreshDue)
                {
                    m_refreshDue = false;
                    m_refresh();
                }
            }
        }

        /// <summary>从 <paramref name="index"/> 起第一条要播放的事件（跳过花费和已经起播的加星），没有时为事件条数。</summary>
        private static int NextPlayed(PresentationTask task, int index)
        {
            while (index < task.Events.Length && (task.Presentations[index].Cost || index == task.Star))
                index++;
            return index;
        }

        /// <summary>
        /// 开始所有还没开始、且前面没有涉及同一格子的任务。播放的回调可能同步结束任务并重入这里，
        /// 所以每开始一个都重新从头找。
        /// </summary>
        private void StartReady()
        {
            for (var task = NextReady(); task != null; task = NextReady())
            {
                task.Token = m_cancel.Token;
                if (task.Stage == null)
                {
                    PlayFrom(task, 0);
                    continue;
                }
                task.Run = new StageRun(this, task);
                LandOrAbort(task, 0, () => task.Stage.Play(task.Run));
            }
        }

        private PresentationTask NextReady()
        {
            for (int i = 0; i < m_tasks.Count; i++)
            {
                var task = m_tasks[i];
                if (task.Started)
                    continue;
                bool waits = false;
                for (int earlier = 0; earlier < i && !waits; earlier++)
                    waits = m_tasks[earlier].Cells.Overlaps(task.Cells);
                if (!waits)
                    return task;
            }
            return null;
        }

        /// <summary>
        /// 从第 <paramref name="index"/> 条事件起播放：花费在提交时已经显示，跳过；界面没有在播放中途落地的，播完时落地。
        /// 连续的遮罩变化是一批，在这次调用里全部开始，每格播完即按 <see cref="Release"/> 解锁，整批播完才进入下一条。
        /// 换天按 <see cref="PlayDayAdvance"/> 播到任务结束。
        /// 播完正常进入下一条；表现出错或播完时落地出错，还没落地的事件直接落地并结束任务，格子不会一直锁着。
        /// 每条事件只落地一次（由 <see cref="PresentationTask.Landed"/> 保证），每条表现的回调只认一次完成；
        /// 任务结束或 <see cref="Skip"/> 之后旧回调一律忽略。
        /// </summary>
        private void PlayFrom(PresentationTask task, int index)
        {
            if (!Running(task))
                return;
            index = NextPlayed(task, index);
            if (index == task.Events.Length)
            {
                task.AwaitsStar = task.Star >= 0 && !task.Played[task.Star];
                if (!task.AwaitsStar)
                    Finish(task);
                return;
            }

            if (task.Events[index].Kind == MergeEventKind.OrderDelivered)
            {
                PlayStar(task, index);
                if (!Running(task))
                    return;
            }

            if (task.Events[index].Kind is MergeEventKind.DayAdvanced or MergeEventKind.AllDaysCompleted)
            {
                PlayDayAdvance(task, index);
                return;
            }

            bool masks = task.Events[index].Kind == MergeEventKind.CellStateChanged;
            int end = index + 1;
            while (masks && end < task.Events.Length && task.Events[end].Kind == MergeEventKind.CellStateChanged)
                end++;
            int playing = end - index;
            for (int i = index; i < end && Running(task); i++)
            {
                int current = i;
                PlayEvent(task, current, index, () => LandWithFeedback(task, current), () =>
                {
                    if (--playing == 0)
                        PlayFrom(task, end);
                });
            }
        }

        /// <summary>
        /// 订单完成（第 <paramref name="index"/> 条）起播前先起播这条指令的加星：星星从还没收起的订单卡上飞出（策划版 board-motion.js 的 orderItemEnd），
        /// 播完时其余事件已经播完就结束任务。出错时从订单完成起直接落地。没有加星时什么也不做。
        /// </summary>
        private void PlayStar(PresentationTask task, int index)
        {
            int star = Array.FindIndex(task.Events, index, item => item.Kind == MergeEventKind.AssistStarAdded);
            if (star < 0)
                return;
            task.Star = star;
            PlayEvent(task, star, index, () => LandOnce(task, star), () =>
            {
                if (task.AwaitsStar)
                    Finish(task);
            });
        }

        /// <summary>
        /// 换天（第 <paramref name="index"/> 条）先单独播；放行（它的 <c>land</c>，或没放行就播完）时先重新显示（进度卡切到已放行），
        /// 再在同一次调用里按事件顺序起播其余全部事件，各自落地；刷新出错也照样起播。
        /// 换天和其余事件全部播完（谁先谁后都一样）后请求界面播放新一天弹窗，界面回报完成才落地换天并结束任务；
        /// 只认第一次回报，任务结束或 <see cref="Skip"/> 之后的回报一律忽略。表现出错时按 <see cref="PlayEvent"/> 直接落地，不请求新一天弹窗。
        /// 全部完成（最后一个配置日的领取）走同样的放行与兑现，没有下一天，播完直接落地、不请求新一天弹窗，任务结束后请求界面收尾。
        /// </summary>
        private void PlayDayAdvance(PresentationTask task, int index)
        {
            int playing = 0;
            for (int i = index; i < task.Events.Length; i++)
            {
                if (!task.Presentations[i].Cost)
                    playing++;
            }

            void StartRest()
            {
                if (task.DayReleased || !Running(task))
                    return;
                task.DayReleased = true;
                try
                {
                    m_refresh();
                }
                finally
                {
                    for (int i = index + 1; i < task.Events.Length && Running(task); i++)
                    {
                        if (task.Presentations[i].Cost)
                            continue;
                        int current = i;
                        PlayEvent(task, current, index, () => LandOnce(task, current), Done);
                    }
                }
            }

            void Done()
            {
                if (--playing > 0 || !Running(task))
                    return;
                var item = task.Events[index];
                bool completed = false;
                void End()
                {
                    if (completed || !Running(task))
                        return;
                    completed = true;
                    LandOrAbort(task, index, () => LandOnce(task, index));
                    Finish(task);
                }

                if (item.Kind == MergeEventKind.AllDaysCompleted)
                {
                    End();
                    m_view.ShowFinale(item.FinishedDay);
                }
                else
                    m_view.PlayNewDay(item.FinishedDay, item.Day, End, task.Token);
            }

            PlayEvent(task, index, index, StartRest, Done);
        }

        /// <summary>
        /// 把第 <paramref name="current"/> 条事件交给界面：界面的落地回调和正常播完都执行 <paramref name="land"/>，
        /// 播完后遮罩格按 <see cref="Release"/> 解锁，再执行 <paramref name="done"/>。表现出错或 <paramref name="land"/> 在播完时出错，
        /// 从本批第 <paramref name="batchStart"/> 条起还没落地的事件直接落地、任务结束，异常照旧抛出。
        /// 这条事件有反馈时先交给界面（起飞、回弹的时点）；发射产物落地时再给落地反馈（见 <see cref="LandWithFeedback"/>）。
        /// </summary>
        private void PlayEvent(PresentationTask task, int current, int batchStart, Action land, Action done)
        {
            if (task.Feedback?[current] is { } feedback)
                m_view.Feedback(feedback);
            bool completed = false;
            m_view.Play(task.Events[current], task.Command, land, faulted =>
            {
                if (completed || !Running(task))
                    return;
                completed = true;
                if (faulted)
                {
                    LandRestAndFinish(task, batchStart);
                    return;
                }

                LandOrAbort(task, batchStart, land);
                task.Played[current] = true;
                try
                {
                    if (task.Events[current].Kind == MergeEventKind.CellStateChanged)
                        Release(task, current);
                }
                finally
                {
                    done();
                }
            }, task.Token);
        }

        /// <summary>任务还在播：没有结束，也没有被 <see cref="Skip"/> 作废。</summary>
        private static bool Running(PresentationTask task) => !task.Ended && !task.Token.IsCancellationRequested;

        /// <summary>
        /// 一批遮罩里的一格播完：本任务还没播完的事件都不涉及的格子解锁，重新显示后开始等它的任务；刷新出错也照样开始。
        /// </summary>
        private void Release(PresentationTask task, int index)
        {
            bool released = false;
            foreach (int cell in task.Presentations[index].Cells)
            {
                bool stillPlays = false;
                for (int other = 0; other < task.Events.Length && !stillPlays; other++)
                    stillPlays = !task.Played[other] && Array.IndexOf(task.Presentations[other].Cells, cell) >= 0;
                if (!stillPlays)
                    released |= task.Cells.Remove(cell);
            }
            if (!released)
                return;
            try
            {
                m_refresh();
            }
            finally
            {
                StartReady();
            }
        }

        /// <summary>
        /// 执行 <paramref name="land"/>；落地（界面刷新）出错同表现出错：从第 <paramref name="batchStart"/> 条起还没落地的事件
        /// 直接落地、任务结束、格子解锁，异常照旧抛出。
        /// </summary>
        private void LandOrAbort(PresentationTask task, int batchStart, Action land)
        {
            try
            {
                land();
            }
            catch
            {
                LandRestAndFinish(task, batchStart);
                throw;
            }
        }

        /// <summary>出错兜底：从第 <paramref name="index"/> 条起还没落地的事件直接落地，再结束任务。</summary>
        private void LandRestAndFinish(PresentationTask task, int index)
        {
            for (int rest = index; rest < task.Events.Length; rest++)
            {
                if (!task.Presentations[rest].Cost)
                    LandOnce(task, rest);
            }
            Finish(task);
        }

        /// <summary>
        /// 任务结束：解锁、重新显示（最后一次落地已经按结束显示过的不重复），再开始等它的任务；刷新出错也照样开始等它的任务。
        /// </summary>
        private void Finish(PresentationTask task)
        {
            if (!Running(task))
                return;
            task.Ended = true;
            m_tasks.Remove(task);
            try
            {
                task.Run?.Stop();
            }
            finally
            {
                try
                {
                    if (!task.ShownFinished)
                        m_refresh();
                }
                finally
                {
                    StartReady();
                }
            }
        }

        /// <summary>
        /// 表现里的落地（界面在播放中途回调，或播完时落地）：落地后，发射产物的这条事件把落地反馈交给界面（<see cref="MergeFeedback.Landed"/>）。
        /// 已经落地、任务作废或落地出错时不给；出错兜底的直接落地不经这里，也不给。
        /// </summary>
        private void LandWithFeedback(PresentationTask task, int index, MergeStageCell[] board = null)
        {
            if (LandOnce(task, index, board) && task.Feedback?[index] is { Kind: MergeFeedbackKind.Emit } feedback)
                m_view.Feedback(feedback.Landed());
        }

        /// <param name="board">整段表现给的中间棋盘，见 <see cref="IMergeStageRun"/>。</param>
        /// <returns>这次调用落地了这条事件（之前没落地、任务没作废）。</returns>
        private bool LandOnce(PresentationTask task, int index, MergeStageCell[] board = null)
        {
            if (task.Landed[index] || task.Token.IsCancellationRequested)
                return false;
            task.Landed[index] = true;
            var presentation = task.Presentations[index];
            if (presentation.Gain != 0)
                m_pendingGains[(int)presentation.GainType] -= presentation.Gain;
            PendingDepot -= presentation.Depot;
            PendingStars -= presentation.Star;
            var unsettled = UnsettledCells(task, index);
            bool last = task.Stage == null && presentation.Refresh == RefreshMerge.IntoLanding &&
                NextPlayed(task, index + 1) == task.Events.Length;
            // 先解锁再落地，只重新显示一次；等它的任务仍到播完时（Finish）才开始。
            if (last)
                m_tasks.Remove(task);
            ShowUnsettled(unsettled, task.Stage == null ? Array.ConvertAll(presentation.Cells, MergeStageCell.Empty) : board);
            m_land(task.After, task.Events[index], unsettled);
            m_refreshDue = false;
            m_refresh();
            task.ShownFinished = last;
            return true;
        }

        /// <summary>
        /// 还没到最终内容的格子。逐条播放时是第 <paramref name="index"/> 条之后没落地的生成事件的落点格；
        /// 整段表现不按顺序落地，是全部没落地事件涉及的格子。
        /// </summary>
        private static HashSet<int> UnsettledCells(PresentationTask task, int index)
        {
            var cells = new HashSet<int>();
            for (int other = task.Stage == null ? index + 1 : 0; other < task.Events.Length; other++)
            {
                if (!task.Landed[other] && (task.Stage != null || task.Events[other].Kind == MergeEventKind.PieceSpawned))
                    cells.UnionWith(task.Presentations[other].Cells);
            }
            return cells;
        }

        /// <summary>给出中间棋盘，只采用还没到最终内容的格子。</summary>
        private void ShowUnsettled(HashSet<int> unsettled, MergeStageCell[] board)
        {
            var cells = board == null ? null : Array.FindAll(board, item => unsettled.Contains(item.Cell));
            if (cells is { Length: > 0 })
                m_show(cells);
        }

        /// <summary>事件落地时显示会变的格子，也是播放期间锁定的格子。</summary>
        public static int[] ChangedCells(MergeEvent item) => Classify(item).Cells;

        /// <summary>
        /// 每种事件对表现意味着什么，新增事件类型改这里；重算合并（<see cref="RefreshMerge"/>）每种都要填，没有列出的类型直接报错。
        /// 移动、交换、花费、跳过充能、撤销、入包、出包、扩容、货架刷新和打开礼盒不延迟，其余结果都要等表现落地。发射器自己和发奖的遮罩格只是飞行的起点，不在变化的格子里，所以发射器可以连点。
        /// </summary>
        private static EventPresentation Classify(MergeEvent item) => item.Kind switch
        {
            MergeEventKind.PieceMoved or MergeEventKind.PiecesSwapped => Now(RefreshMerge.None, item.Source, item.Target),
            MergeEventKind.PiecesMerged => Later(RefreshMerge.IntoStart, item.Source, item.Target),
            MergeEventKind.PieceSpawned or MergeEventKind.EmitterDepleted => Later(RefreshMerge.IntoLanding, item.Target),
            MergeEventKind.CellStateChanged or MergeEventKind.BubbleReleased or MergeEventKind.BubblePopped
                or MergeEventKind.RewardClaimed => Later(RefreshMerge.None, item.Target),
            MergeEventKind.PieceCollected or MergeEventKind.PieceDisposed => Later(RefreshMerge.None, item.Source),
            MergeEventKind.PieceRestored or MergeEventKind.PieceTaken => Now(RefreshMerge.None, item.Target),
            MergeEventKind.PieceStored => Now(RefreshMerge.None, item.Source),
            MergeEventKind.ChargeSkipped or MergeEventKind.BagExpanded or MergeEventKind.ShelfRefreshed => Now(RefreshMerge.None),
            // 交付从背包扣的棋子不涉及棋盘格。
            MergeEventKind.PieceDelivered => item.Source < 0
                ? Later(RefreshMerge.IntoStart)
                : Later(RefreshMerge.IntoStart, item.Source),
            MergeEventKind.SchedulePhotoRecorded => Now(RefreshMerge.None),
            MergeEventKind.DayRewardReady or MergeEventKind.DayAdvanced or MergeEventKind.AllDaysCompleted =>
                Later(RefreshMerge.None),
            MergeEventKind.ResourceChanged => item.Amount < 0
                ? new EventPresentation(Array.Empty<int>(), RefreshMerge.None, immediate: true, cost: true)
                : new EventPresentation(Array.Empty<int>(), RefreshMerge.None, immediate: false, gainType: item.ResourceType,
                    gain: item.Amount),
            MergeEventKind.RewardStored =>
                new EventPresentation(Array.Empty<int>(), RefreshMerge.None, immediate: false, depot: item.Amount),
            // 每次交付只加一颗；GM 一次加几颗时没有飞行，当场落地，记几颗看不出来。
            MergeEventKind.AssistStarAdded =>
                new EventPresentation(Array.Empty<int>(), RefreshMerge.None, immediate: false, star: 1),
            MergeEventKind.AssistBoxOpened => Now(RefreshMerge.None),
            // 礼盒发到棋盘的一件改它的落点格，放不下的计入待入仓件数。
            MergeEventKind.AssistGiftGiven => item.Target >= 0
                ? Later(RefreshMerge.None, item.Target)
                : new EventPresentation(Array.Empty<int>(), RefreshMerge.None, immediate: false, depot: 1),
            MergeEventKind.OrderDelivered =>
                new EventPresentation(Array.Empty<int>(), RefreshMerge.None, immediate: false, orderIndex: item.OrderIndex),
            // 道具：用掉的道具和卷入的棋子变它们所在的格，落点格由合成、卷入、产物、蝴蝶补件各自给出；进临时奖励仓的产物按入仓一件算。
            MergeEventKind.ToolUsed or MergeEventKind.SecondToolUsed or MergeEventKind.PieceSwept =>
                Later(RefreshMerge.None, item.Source),
            MergeEventKind.ToolMerged => Later(RefreshMerge.None, item.Source, item.Target),
            MergeEventKind.ToolProduced or MergeEventKind.ButterflyFilled => item.Target < 0
                ? new EventPresentation(Array.Empty<int>(), RefreshMerge.None, immediate: false, depot: 1)
                : Later(RefreshMerge.None, item.Target),
            MergeEventKind.PartyStarted => Later(RefreshMerge.None),
            MergeEventKind.PartyPieceUpgraded => Later(RefreshMerge.None, item.Target),
            _ => throw new ArgumentOutOfRangeException(nameof(item), item.Kind, "事件类型没有表现分类")
        };

        private static EventPresentation Now(RefreshMerge refresh, params int[] cells) => new(cells, refresh, immediate: true);

        private static EventPresentation Later(RefreshMerge refresh, params int[] cells) => new(cells, refresh, immediate: false);

        /// <summary>丢掉全部任务和未落地的收益，正在播放的补间直接完成；之后由调用方按最新状态重建显示。</summary>
        public void Skip()
        {
            m_cancel.Cancel();
            m_cancel.Dispose();
            m_cancel = new CancellationTokenSource();
            m_view.CompleteAnimations();
            foreach (var task in m_tasks)
                task.Run?.Stop();
            m_tasks.Clear();
            Array.Clear(m_pendingGains, 0, m_pendingGains.Length);
            PendingDepot = PendingStars = 0;
        }

        public void Dispose()
        {
            Skip();
            m_cancel.Dispose();
        }
    }
}
