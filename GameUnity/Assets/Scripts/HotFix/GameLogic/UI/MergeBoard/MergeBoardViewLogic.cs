using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>棋盘页一次完整刷新用的显示参数。格子和资源是界面当前该显示的值，不一定是最新逻辑值。</summary>
    internal sealed class MergeBoardViewData
    {
        public int Width;
        public int[] Pieces = Array.Empty<int>();
        public CellState[] States = Array.Empty<CellState>();
        public int Day;
        public int Stamina;
        public int Gold;
        public int Diamond;
        /// <summary>离下一点体力恢复还有多少秒；体力不低于上限时为 -1，不显示倒计时。</summary>
        public long StaminaCountdown = -1;
        /// <summary>每格是否显示发射器角标（普通格上的手动发射器）。</summary>
        public bool[] Emitters = Array.Empty<bool>();
        /// <summary>每格发射器的剩余充能时间占一个充能周期的比例，0 为没有在充能。</summary>
        public float[] Charges = Array.Empty<float>();
        /// <summary>临时奖励仓里已经落地的件数；为 0 时入口隐藏。</summary>
        public int DepotCount;
        /// <summary>最后入仓的棋子 ID。</summary>
        public int DepotTopPiece;
        /// <summary>选中的格子，-1 为没有选中。</summary>
        public int Selected = -1;
        /// <summary>信息栏标题，空为不显示标题行。</summary>
        public string Title;
        /// <summary>信息栏说明行：同步状态优先，其次是选中格的说明；空为不显示。</summary>
        public string Description;
        /// <summary>选中的是气泡：显示戳破按钮。</summary>
        public bool CanPopBubble;
        /// <summary>钻石释放气泡的价格；-1 为不显示按钮。</summary>
        public int ReleasePrice = -1;
        /// <summary>跳过充能的价格；-1 为不显示按钮。</summary>
        public int SkipPrice = -1;
        public bool CanInteract;
        public bool CanRetry;
    }

    internal interface IMergeBoardView
    {
        void Render(MergeBoardViewData data);

        /// <summary>
        /// 播放一条事件的表现。到达落地时刻时调用 <paramref name="land"/>（界面此时才显示这条事件的结果），
        /// 之后可以继续播收尾动画。取消后尽快返回。
        /// </summary>
        UniTask Play(MergeEvent item, Action land, CancellationToken token);

        /// <summary>把正在播放的补间直接完成。</summary>
        void CompleteAnimations();

        /// <summary>指令被拒绝时给玩家的一句提示。</summary>
        void ShowTip(string text);
    }

    /// <summary>
    /// 棋盘页的交互与表现任务队列。逻辑在提交时立即结算；每条指令的结果生成一个表现任务，
    /// 事件逐条播放，落地时才更新对应显示（格子、顶栏资源、临时奖励仓）。花费不延迟。
    /// 任务涉及的格子在播完前锁定，其余格子照常操作；涉及同一格的后续任务排在后面。
    /// </summary>
    internal sealed class MergeBoardViewLogic : IDisposable
    {
        private const int TEXT_NORMAL_MASK = 51000012;
        private const int TEXT_DAY_MASK = 51000013;
        private const int TEXT_REWARD_MASK = 51000014;
        private const int TEXT_BUBBLE = 51000015;
        private const int TEXT_CHARGING = 51000018;
        private const int TEXT_NO_STAMINA = 51000019;
        private const int TEXT_NO_DIAMOND = 51000020;
        private const int TEXT_BOARD_FULL = 51000021;

        private sealed class PresentationTask
        {
            public MergeEvent[] Events;
            public IMergeQuery After;
            public readonly HashSet<int> Cells = new();
            public bool Done;
        }

        private readonly IMergeBoardSession m_session;
        private readonly OnlineMergeBoardSession m_online;
        private readonly IMergeBoardView m_view;
        private readonly List<PresentationTask> m_tasks = new();
        // 已结算但还没落地的收益，下标为 RewardType；显示值 = 逻辑值 − 未落地收益。
        private readonly int[] m_pendingGains = new int[(int)RewardType.Diamond + 1];
        private int m_pendingDepot;
        private CancellationTokenSource m_cancel = new();
        // 界面当前显示的格子：只在事件落地和整体重建时改变。
        private int[] m_pieces = Array.Empty<int>();
        private CellState[] m_states = Array.Empty<CellState>();
        private int m_selected = -1;
        // 快照恢复后的一次性提示，下一次操作时清掉。
        private string m_notice;

        public MergeBoardViewLogic(IMergeBoardSession session, IMergeBoardView view)
        {
            m_session = session;
            m_online = session as OnlineMergeBoardSession;
            m_view = view;
        }

        private bool CanInteract => m_session.State != null && (m_online?.CanSubmit ?? true);

        /// <summary>
        /// 移动、交换、花费、跳过充能不延迟；气泡到期在指令之前已经按时间显示出来了。其余结果都要等表现落地。
        /// </summary>
        private static bool IsImmediate(MergeEvent item) =>
            item.Kind is MergeEventKind.PieceMoved or MergeEventKind.PiecesSwapped or MergeEventKind.ChargeSkipped ||
            (item.Kind == MergeEventKind.BubbleEnded && item.Value == 1) || IsCost(item);

        private static bool IsCost(MergeEvent item) => item.Kind == MergeEventKind.ResourceChanged && item.Value < 0;

        public bool IsLocked(int cell)
        {
            foreach (var task in m_tasks)
            {
                if (task.Cells.Contains(cell))
                    return true;
            }
            return false;
        }

        public void Refresh()
        {
            var state = m_session.State;
            if (state == null)
            {
                m_view.Render(new MergeBoardViewData { Description = StatusText(), CanRetry = m_online?.CanRetry ?? false });
                return;
            }

            // 没有表现在播时，格子按结算到当前时间的状态显示（气泡到期、充能恢复）。
            var now = m_session.Project();
            if (m_tasks.Count == 0 || m_pieces.Length != state.Cells.Count)
                ShowLatestCells(now);

            int depot = now.RewardDepot.Count - m_pendingDepot;
            var data = new MergeBoardViewData
            {
                Width = state.Width,
                Pieces = m_pieces,
                States = m_states,
                Day = now.Day,
                Stamina = now.Stamina - m_pendingGains[(int)RewardType.Stamina],
                Gold = now.Gold - m_pendingGains[(int)RewardType.Gold],
                Diamond = now.Diamond - m_pendingGains[(int)RewardType.Diamond],
                DepotCount = depot,
                DepotTopPiece = depot > 0 ? now.RewardDepot[depot - 1] : 0,
                Emitters = new bool[m_pieces.Length],
                Charges = new float[m_pieces.Length],
                Selected = m_selected,
                CanInteract = CanInteract,
                CanRetry = m_online?.CanRetry ?? false
            };
            var settings = m_session.Rules.Settings;
            if (now.Stamina < settings.StaminaMax)
                data.StaminaCountdown = now.StaminaAnchor + settings.StaminaRecoverSeconds - now.LogicalTime;
            for (int cell = 0; cell < m_pieces.Length; cell++)
            {
                if (!ShowsLogic(now, cell) || m_states[cell] != CellState.Normal)
                    continue;
                var piece = m_session.Rules.Pieces[m_pieces[cell]];
                data.Emitters[cell] = piece.Kind == PieceKind.Emitter && piece.SubType == MergeGame.ManualEmitter;
                long chargeEnd = now.ChargeEndTime(cell);
                if (chargeEnd != 0)
                    data.Charges[cell] = (float)(chargeEnd - now.LogicalTime) / piece.ChargeSeconds;
            }
            DescribeSelection(data, now);
            string status = StatusText();
            if (!string.IsNullOrEmpty(status))
                data.Description = status;
            m_view.Render(data);
        }

        public void Retry() => m_online?.Retry();

        /// <summary>界面上这一格显示的就是逻辑状态里的棋子（没有等待落地的表现）。</summary>
        private bool ShowsLogic(IMergeQuery logic, int cell) =>
            logic.Cells[cell] == m_pieces[cell] && logic.States[cell] == m_states[cell];

        /// <summary>
        /// 点选格子：有棋子或遮罩的格子被选中，点空格取消选中。
        /// 再点一次已选中的棋子是激活它：发射器产出，资源棋子收取。
        /// </summary>
        public void Tap(int cell)
        {
            if (m_session.State == null || (uint)cell >= (uint)m_pieces.Length)
                return;

            m_notice = null;
            if (cell == m_selected && m_states[cell] == CellState.Normal)
            {
                var piece = m_session.Rules.Pieces[m_pieces[cell]];
                if (piece.Kind == PieceKind.Emitter)
                    Submit(MergeCommand.TapEmitter(cell), cell);
                else if (piece.Kind == PieceKind.Resource)
                    Submit(MergeCommand.CollectResource(cell), cell);
                return;
            }

            m_selected = m_states[cell] == CellState.Empty ? -1 : cell;
            Refresh();
        }

        public void PopBubble() => Submit(MergeCommand.PopBubble(m_selected), m_selected);

        public void ReleaseBubble() => Submit(MergeCommand.ReleaseBubble(m_selected), m_selected);

        public void SkipCharge() => Submit(MergeCommand.SkipCharge(m_selected), m_selected);

        /// <summary>临时奖励仓是栈：领取入口上显示的那一个（最后入仓的）。</summary>
        public void ClaimReward()
        {
            var state = m_session.State;
            int depot = state == null ? 0 : state.RewardDepot.Count - m_pendingDepot;
            if (depot > 0 && CanInteract && m_session.TrySubmit(MergeCommand.ClaimReward(state.RewardDepot[depot - 1]), out var rejection))
                ShowRejection(rejection);
        }

        /// <summary>对一个格子提交指令；正在播放表现的格子暂时不能操作。</summary>
        private void Submit(MergeCommand command, int cell)
        {
            if (CanInteract && cell >= 0 && !IsLocked(cell) && m_session.TrySubmit(command, out var rejection))
                ShowRejection(rejection);
        }

        /// <summary>来源有提示的拒绝原因：充能中、体力不足、钻石不足、满盘。</summary>
        private void ShowRejection(MergeRejection rejection)
        {
            int text = rejection switch
            {
                MergeRejection.EmitterCharging => TEXT_CHARGING,
                MergeRejection.NotEnoughStamina => TEXT_NO_STAMINA,
                MergeRejection.NotEnoughDiamond => TEXT_NO_DIAMOND,
                MergeRejection.BoardFull => TEXT_BOARD_FULL,
                _ => 0
            };
            if (text != 0)
                m_view.ShowTip(G.R(text));
        }

        /// <summary>这一格的棋子现在能不能拖起来：格子状态允许拖拽，且没有在播放表现。</summary>
        public bool CanDrag(int cell) => CanInteract && !IsLocked(cell) && m_pieces[cell] != 0 &&
            m_session.Rules.CellStates[m_states[cell]].CanDrag;

        public void Drag(int source, int target)
        {
            // 正在播放表现的格子暂时不能操作。
            if (!CanInteract || target < 0 || IsLocked(source) || IsLocked(target))
                return;

            m_notice = null;
            m_session.TrySubmit(MergeCommand.Drag(source, target), out _);
        }

        public void OnCommitted(IMergeBoardSession session, MergeCommitted commit)
        {
            if (session != m_session)
                return;

            if (commit.Command.Kind == MergeCommandType.Drag)
                m_selected = commit.Command.B;
            else if (commit.Command.Kind == MergeCommandType.CollectResource)
                m_selected = -1;

            if (Array.TrueForAll(commit.Events, IsImmediate))
            {
                foreach (var item in commit.Events)
                    ShowCells(commit.After, item);
                Refresh();
                return;
            }

            var task = new PresentationTask { Events = commit.Events, After = commit.After };
            foreach (var item in commit.Events)
            {
                foreach (int cell in ChangedCells(item))
                    task.Cells.Add(cell);
                if (item.Kind == MergeEventKind.ResourceChanged && item.Value > 0)
                    m_pendingGains[item.Piece] += item.Value;
                else if (item.Kind == MergeEventKind.RewardStored)
                    m_pendingDepot += item.Value;
            }

            var earlier = m_tasks.FindAll(other => other.Cells.Overlaps(task.Cells));
            m_tasks.Add(task);
            Refresh();
            Play(task, earlier, m_cancel.Token).Forget();
        }

        private async UniTaskVoid Play(PresentationTask task, List<PresentationTask> earlier, CancellationToken token)
        {
            // 涉及同一格子的更早任务先播完。
            while (earlier.Exists(other => !other.Done))
            {
                await UniTask.Yield();
                if (token.IsCancellationRequested)
                    return;
            }

            foreach (var item in task.Events)
            {
                if (IsCost(item))
                    continue;

                // 界面没有在播放中途落地的，播完时落地；每条事件只落地一次。
                bool landed = false;
                void LandOnce()
                {
                    if (landed || token.IsCancellationRequested)
                        return;
                    landed = true;
                    Land(task, item);
                }

                await m_view.Play(item, LandOnce, token);
                if (token.IsCancellationRequested)
                    return;
                LandOnce();
            }

            task.Done = true;
            m_tasks.Remove(task);
            Refresh();
        }

        private void Land(PresentationTask task, MergeEvent item)
        {
            ShowCells(task.After, item);
            if (item.Kind == MergeEventKind.ResourceChanged)
                m_pendingGains[item.Piece] -= item.Value;
            else if (item.Kind == MergeEventKind.RewardStored)
                m_pendingDepot -= item.Value;
            Refresh();
        }

        /// <summary>
        /// 事件落地时显示会变的格子，也是播放期间锁定的格子。
        /// 发射器自己和发奖的遮罩格只是飞行的起点，不在其中，所以发射器可以连点。
        /// </summary>
        private static int[] ChangedCells(MergeEvent item) => item.Kind switch
        {
            MergeEventKind.PieceMoved or MergeEventKind.PiecesSwapped or MergeEventKind.PiecesMerged =>
                new[] { item.Source, item.Target },
            MergeEventKind.PieceCollected => new[] { item.Source },
            MergeEventKind.ResourceChanged or MergeEventKind.RewardStored or MergeEventKind.ChargeSkipped =>
                Array.Empty<int>(),
            _ => new[] { item.Target }
        };

        /// <summary>把事件改变的格子显示成该指令生效后的样子。</summary>
        private void ShowCells(IMergeQuery after, MergeEvent item)
        {
            foreach (int cell in ChangedCells(item))
            {
                m_pieces[cell] = after.Cells[cell];
                m_states[cell] = after.States[cell];
            }
        }

        private void ShowLatestCells(IMergeQuery state)
        {
            m_pieces = new int[state.Cells.Count];
            m_states = new CellState[m_pieces.Length];
            for (int i = 0; i < m_pieces.Length; i++)
            {
                m_pieces[i] = state.Cells[i];
                m_states[i] = state.States[i];
            }
            if (m_selected >= m_pieces.Length || (m_selected >= 0 && m_states[m_selected] == CellState.Empty))
                m_selected = -1;
        }

        /// <summary>
        /// 丢掉全部表现任务，界面直接显示最新逻辑状态。关闭界面、切后台、快照恢复、读档和清空时调用。
        /// </summary>
        public void SkipToLatest()
        {
            m_cancel.Cancel();
            m_cancel.Dispose();
            m_cancel = new CancellationTokenSource();
            m_view.CompleteAnimations();
            m_tasks.Clear();
            Array.Clear(m_pendingGains, 0, m_pendingGains.Length);
            m_pendingDepot = 0;
        }

        public void OnBoardChanged(IMergeBoardSession session)
        {
            if (session == m_session)
                Refresh();
        }

        public void OnStateRestored(IMergeBoardSession session)
        {
            if (session != m_session)
                return;

            SkipToLatest();
            m_selected = -1;
            m_notice = m_online == null ? null :
                m_online.NeedsReplay ? "已恢复服务器进度，请重做未同步操作" : "已恢复服务器进度";
            Refresh();
        }

        public void Dispose()
        {
            SkipToLatest();
            m_cancel.Dispose();
        }

        private void DescribeSelection(MergeBoardViewData data, IMergeQuery now)
        {
            if (m_selected < 0)
                return;

            if (ShowsLogic(now, m_selected) && !IsLocked(m_selected))
            {
                data.CanPopBubble = m_states[m_selected] == CellState.Bubble;
                data.ReleasePrice = MergeGame.BubbleReleasePrice(m_session.Rules, now, m_selected);
                data.SkipPrice = MergeGame.SkipChargePrice(m_session.Rules, now, m_selected);
            }

            switch (m_states[m_selected])
            {
                case CellState.NormalMask:
                    data.Description = G.R(TEXT_NORMAL_MASK);
                    break;
                case CellState.DayMask:
                    data.Description = G.R(TEXT_DAY_MASK, m_session.Rules.InitialBoard[m_selected].UnlockDay);
                    break;
                case CellState.RewardMask:
                    data.Description = G.R(TEXT_REWARD_MASK);
                    break;
                default:
                    var piece = TbMergePieceConfig.DataMap[m_pieces[m_selected]];
                    data.Title = G.R(piece.NameTextId);
                    // 来源：气泡的说明是固定文案。
                    data.Description = G.R(m_states[m_selected] == CellState.Bubble ? TEXT_BUBBLE : piece.DescTextId);
                    break;
            }
        }

        private string StatusText() => m_online?.Status switch
        {
            EOnlineMergeStatus.UpdateRequired => "玩法版本不匹配，请更新客户端",
            EOnlineMergeStatus.OpenFailed => "在线棋盘加载失败，请重试",
            EOnlineMergeStatus.Disconnected => $"断网续玩（待同步 {m_online.PendingCount}）",
            EOnlineMergeStatus.AwaitingCommandRetry => "操作尚未确认，请重试",
            EOnlineMergeStatus.Recovering => "正在恢复服务器进度",
            EOnlineMergeStatus.RecoveryFailed => $"恢复服务器进度失败（待同步 {m_online.PendingCount}）",
            EOnlineMergeStatus.Idle or EOnlineMergeStatus.Opening => "正在加载在线棋盘",
            _ => (m_session as OfflineMergeBoardSession)?.Notice ?? m_notice
        };
    }
}
