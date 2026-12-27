using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>此刻影响信息栏短句的情况，由 <see cref="MergeBoardViewLogic"/> 每次取短句时给出。</summary>
    internal struct MergeInfoBarScene
    {
        /// <summary>正从临时奖励仓取出的棋子，没有为 0。</summary>
        public int Taken;
        /// <summary>拿着的道具的瞄准，没有拿着道具时为空。</summary>
        public MergeToolAim Aim;
        /// <summary>现在显示着的引导，没有时为空。</summary>
        public MergeGuideLine Line;
        /// <summary>玩家拿着棋子拖拽中。</summary>
        public bool Dragging;
        /// <summary>开局入场已经结束。</summary>
        public bool IntroIdle;
        /// <summary>玩家按着、拖动、有弹窗、整盘不可操作或交付动画播放：常驻提示不教生产和合成。</summary>
        public bool Paused;
    }

    /// <summary>
    /// 棋盘页底部信息栏的文字：选中棋子的说明、撤销提示、会话状态文字、一次性恢复提示、引导短句和常驻提示，同一时间只显示一种。
    /// 整条换成短句的先后写在 <see cref="Note"/>；没有短句时显示说明，会话状态盖过选中棋子的说明和撤销提示，
    /// 引导还可能换掉选中棋子的说明（<see cref="GuideSelectedNote"/>）。
    /// 道具播放时的说明和礼盒名称在界面层，排在这些之前。要不要整体重算由 <see cref="MergeBoardViewLogic"/> 决定。不引用 Unity。
    /// </summary>
    internal sealed class MergeInfoBar
    {
        private const int TEXT_NORMAL_MASK = 51000012;
        private const int TEXT_DAY_MASK = 51000013;
        private const int TEXT_REWARD_MASK = 51000014;
        private const int TEXT_BUBBLE = 51000015;
        private const int TEXT_UNDO_SELL = 51000022;
        private const int TEXT_UNDO_DELETE = 51000023;
        private const int TEXT_OPENING = 51000028;
        private const int TEXT_DISCONNECTED = 51000031;
        private const int TEXT_AWAITING_RETRY = 51000032;
        private const int TEXT_RECOVERING = 51000033;
        private const int TEXT_RECOVERY_FAILED = 51000034;
        private const int TEXT_RESTORED = 51000035;
        private const int TEXT_RESTORED_REPLAY = 51000036;
        private const int TEXT_SAVED_RESUMED = 51000403;
        private const int TEXT_SAVED_LOST = 51000404;

        private readonly IMergeBoardSession m_session;
        private readonly MergeBoardViewData m_data;
        private readonly MergeBoardShownState m_shown;
        private readonly MergePresentationQueue m_queue;
        private readonly IMergeBoardTexts m_texts;
        // 棋盘引导，没有启用时为空。
        private readonly MergeGuideWatch m_guide;
        // 引导启用时最末位的一句。
        private readonly MergeBoardTip m_tip;
        // 登录接着同步、快照恢复后的一次性提示，任一玩家操作（点格子，或提交一条玩家指令，不论接受还是拒绝）时清掉。
        private string m_notice;
        // 上一次整体重算时会话是否同步得慢；变化了就重算状态文字。
        private bool m_syncDelayed;
        // 上次重算时的会话状态文字，没有时为空。
        private string m_status;

        /// <param name="data">棋盘页的显示参数，每次整体重算复用的同一个实例。</param>
        /// <param name="guide">棋盘引导，没有启用时为空。</param>
        public MergeInfoBar(IMergeBoardSession session, MergeBoardViewData data, MergeBoardShownState shown,
            MergePresentationQueue queue, IMergeBoardTexts texts, MergeGuideWatch guide, MergeAttractWatch attract)
        {
            m_session = session;
            m_data = data;
            m_shown = shown;
            m_queue = queue;
            m_texts = texts;
            m_guide = guide;
            m_tip = new MergeBoardTip(texts, attract);
            m_notice = session.SavedProgress switch
            {
                null => null,
                { Resumed: true } saved => texts.Text(TEXT_SAVED_RESUMED, saved.Steps),
                { Steps: int steps } => texts.Text(TEXT_SAVED_LOST, steps),
                _ => texts.Text(TEXT_RESTORED_REPLAY)
            };
        }

        /// <summary>会话是否同步得慢和上一次整体重算时不同，要整体重算。</summary>
        public bool SyncChanged => m_session.SyncDelayed != m_syncDelayed;

        /// <summary>会话还没有棋盘状态：说明行只写会话状态，不影响短句的取舍。</summary>
        public void ShowWithoutState() => m_data.Description = StatusText();

        /// <summary>选中棋子（没有选中时是撤销）的标题、说明和按钮。引导判断要读其中的详情棋子和能否点破泡泡，所以在它之前调用。</summary>
        public void ShowSelection(IMergeQuery now)
        {
            var data = m_data;
            int selected = m_shown.Selected;
            if (selected < 0)
            {
                // 来源：出售或删除后信息栏留着被处置棋子的名称，说明行写撤销的代价，按钮换成撤销。
                if (now.UndoPiece != 0)
                {
                    data.Title = m_texts.PieceName(now.UndoPiece);
                    data.DetailPiece = now.UndoPiece;
                    data.Description = now.UndoGold > 0 ? m_texts.Text(TEXT_UNDO_SELL, now.UndoGold) : m_texts.Text(TEXT_UNDO_DELETE);
                    data.CanUndo = !m_queue.IsLocked(now.UndoCell);
                }
                return;
            }

            var state = m_shown.States[selected];
            if (m_shown.ShowsLogic(now, selected) && !m_queue.IsLocked(selected))
            {
                data.CanSell = MergeCellAccess.CanDispose(m_session.Rules, now, selected, PieceDisposal.Sell);
                data.CanDelete = MergeCellAccess.CanDispose(m_session.Rules, now, selected, PieceDisposal.Delete);
                data.CanPopBubble = state == CellState.Bubble;
                data.ReleasePrice = MergeGame.BubbleReleasePrice(m_session.Rules, now, selected);
                data.SkipPrice = MergeGame.SkipChargePrice(m_session.Rules, now, selected);
            }

            switch (state)
            {
                case CellState.NormalMask:
                    data.Description = m_texts.Text(TEXT_NORMAL_MASK);
                    break;
                case CellState.DayMask:
                    data.Description = m_texts.Text(TEXT_DAY_MASK, m_session.Rules.InitialBoard[selected].UnlockDay);
                    break;
                case CellState.RewardMask:
                    data.Description = m_texts.Text(TEXT_REWARD_MASK);
                    break;
                default:
                    int piece = m_shown.Pieces[selected];
                    data.Title = m_texts.PieceName(piece);
                    data.DetailPiece = MergePieceDetail.Exists(m_session.Rules, piece) ? piece : 0;
                    data.Description = state == CellState.Bubble
                        ? m_texts.Text(TEXT_BUBBLE, m_session.Rules.Settings.BubblePopGold)
                        : m_texts.PieceDescription(piece);
                    break;
            }
        }

        /// <summary>会话状态文字，有就盖过选中棋子的说明，所以在 <see cref="ShowSelection"/> 之后、渲染之前调用。</summary>
        public void ShowStatus()
        {
            m_syncDelayed = m_session.SyncDelayed;
            m_status = StatusText();
            if (HasStatus)
                m_data.Description = m_status;
        }

        /// <summary>换成常驻提示的新输入，轮到它时才取文字；渲染之前调用。</summary>
        public void JudgeTip(IMergeQuery now) => m_tip.Judge(now, m_session.Rules, m_data, m_shown.AllDaysCompleted);

        /// <summary>清掉一次性恢复提示，返回原来有没有；有时要整体重算。</summary>
        public bool ClearNotice()
        {
            bool had = m_notice != null;
            m_notice = null;
            return had;
        }

        /// <summary>棋盘状态整个换掉了：快照恢复、服务器纠正时写一次性恢复提示，读档和清空时没有。</summary>
        public void OnRestored() =>
            m_notice = m_session.NeedsReplay is bool replay ? m_texts.Text(replay ? TEXT_RESTORED_REPLAY : TEXT_RESTORED) : null;

        /// <summary>
        /// 信息栏整条换成的短句，没有时为空，自上而下取第一条：
        /// 正从临时奖励仓取出的棋子名称、拿着道具瞄准的提示、会话状态（写在说明里，这里为空）、升级派对的 <paramref name="stageNote"/>、
        /// 引导短句（<see cref="GuideNote"/>）、常驻提示。选中棋子的说明和撤销提示写在说明里，
        /// 排在 <see cref="MergeGuideLine.NoteFirst"/> 的引导短句之后、其他引导短句之前。
        /// </summary>
        public string Note(string stageNote, in MergeInfoBarScene scene)
        {
            if (scene.Taken != 0)
                return m_texts.PieceName(scene.Taken);
            if (scene.Aim?.Message is { } aiming)
                return aiming;
            return HasStatus ? null : stageNote ?? GuideNote(scene.Line, scene.Dragging) ?? Tip(scene);
        }

        /// <summary>
        /// 引导的短句，没有或要让开时为空。会话状态、选中的棋子和撤销提示优先，<see cref="MergeGuideLine.NoteFirst"/> 的只让给会话状态。
        /// 教道具时拿着别的棋子，说明收起。
        /// </summary>
        public string GuideNote(MergeGuideLine guide, bool dragging) => guide is { Note: { } note } line && !HasStatus &&
            (line.NoteFirst || Free) && !(line.Tool != 0 && dragging) ? note : null;

        /// <summary>选中棋子的说明被引导换成的一句，不用换时为空。</summary>
        public string GuideSelectedNote(MergeGuideLine guide) => HasStatus ? null : guide?.SelectedNote;

        private bool HasStatus => !string.IsNullOrEmpty(m_status);

        /// <summary>
        /// 没有选中棋子，也没有撤销提示要显示。撤销的原格又有了棋子就撤不了，提示让给短句（策划版 bottom）；
        /// 没有启用引导、没有短句时照旧显示。
        /// </summary>
        private bool Free => m_data.Selected < 0 &&
            m_session.State is { } state && (state.UndoPiece == 0 || state.Cells[state.UndoCell] != 0);

        /// <summary>
        /// 常驻提示（见 <see cref="MergeBoardTip"/>）：引导开着，没有选中的棋子和撤销提示时总有一句，否则为空。
        /// 开局入场期间，接下来要教开局三步的就先显示它的短句（策划版 bottom 的 guided）。
        /// </summary>
        private string Tip(in MergeInfoBarScene scene)
        {
            if (m_guide is not { Enabled: true } || !Free)
                return null;
            if (!scene.IntroIdle && m_guide is { Opening: not null, Line: { Note: { } opening } })
                return opening;
            int hand = scene.Line is { Text: null, Hand: { Kind: MergeGuideTargetKind.Cell } target } ? target.Id : -1;
            return m_tip.Text(hand, m_guide.AttractPair, scene.Paused);
        }

        private string StatusText() => SessionFailure.Describe(m_session, m_texts.Text) ?? m_session.Status switch
        {
            // 换规则期间断线不能接着玩：有积压时提示已保留，没有时只提示在重连。
            EMergeSessionStatus.Disconnected or EMergeSessionStatus.RecoveryFailed when m_session.SwitchPaused && m_session.PendingCount > 0 =>
                m_texts.Text(PatchTexts.RECONNECT_KEPT, m_session.PendingCount),
            EMergeSessionStatus.Disconnected when m_session.SwitchPaused => m_texts.Text(TEXT_RECOVERY_FAILED, 0),
            EMergeSessionStatus.Disconnected => m_texts.Text(TEXT_DISCONNECTED, m_session.PendingCount),
            EMergeSessionStatus.AwaitingCommandRetry => m_texts.Text(TEXT_AWAITING_RETRY, m_session.PendingCount),
            EMergeSessionStatus.Recovering => m_texts.Text(TEXT_RECOVERING),
            EMergeSessionStatus.RecoveryFailed => m_texts.Text(TEXT_RECOVERY_FAILED, m_session.PendingCount),
            EMergeSessionStatus.Idle or EMergeSessionStatus.Opening => m_texts.Text(TEXT_OPENING),
            _ when m_session.SwitchPaused => m_texts.Text(PatchTexts.SETTLE_WAITING),
            _ when m_syncDelayed => m_texts.Text(TEXT_AWAITING_RETRY, m_session.PendingCount),
            _ => m_session.Notice ?? m_notice
        };
    }
}
