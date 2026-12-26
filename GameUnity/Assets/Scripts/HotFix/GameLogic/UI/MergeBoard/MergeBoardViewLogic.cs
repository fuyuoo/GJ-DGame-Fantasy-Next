using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DGame.SharedGameplay;

namespace GameLogic
{
    internal interface IMergeBoardView
    {
        void Render(MergeBoardViewData data);

        /// <summary>逐逻辑秒的定时更新：只改体力倒计时、充能遮罩和跳过价格，其余显示不动。</summary>
        void ShowTimers(MergeBoardViewData data);

        /// <summary>
        /// 开始播放一条事件的表现，立即返回。到达落地时刻时调用 <paramref name="land"/>（界面此时才显示这条事件的结果），
        /// 之后可以继续播收尾动画；播完调用 <paramref name="complete"/>，参数为是否出错。两个回调都可以在本方法返回前同步调用。
        /// 取消后尽快结束，回调调不调都会被忽略。
        /// 产物出现（<see cref="MergeEventKind.PieceSpawned"/>）和发射器耗尽换棋（<see cref="MergeEventKind.EmitterDepleted"/>）落地就是播完：
        /// 排在最后时落地即解锁格子，<paramref name="land"/> 之后要在同一次调用里 <paramref name="complete"/>，不能再等收尾动画。
        /// 换天（<see cref="MergeEventKind.DayAdvanced"/>，奖励弹窗）的 <paramref name="land"/> 是“放行”：玩家点下领取时调用，
        /// 队列在这次调用里起播这条指令的其余全部事件（日奖励收益、经营日遮罩）；没放行就 <paramref name="complete"/> 视为放行加播完。
        /// 换天的显示变化不随它落地：换天与其余事件全部播完后队列再请求 <see cref="PlayNewDay"/>，回报完成才生效。
        /// </summary>
        /// <param name="command">产生这条事件的指令：订单奖励从订单卡飞出，日奖励从奖励弹窗飞出。</param>
        void Play(MergeEvent item, MergeCommand command, Action land, Action<bool> complete, CancellationToken token);

        /// <summary>
        /// 这条已提交指令的整段表现，没有时为 null，按事件顺序逐条 <see cref="Play"/>。
        /// 领取日奖励不问：换天有自己的放行、模态和新一天弹窗。
        /// </summary>
        IMergeStage StageOf(MergeCommitted commit);

        /// <summary>
        /// 成功操作的反馈时点：表现队列在把发射器产物（起飞）或合成结果（回弹）交给 <see cref="Play"/> 之前调用，每条事件最多一次；
        /// 发射器产物在 <c>land</c> 里落地之后再调用一次（<see cref="MergeFeedbackKind.Land"/>，落点已显示产物）。
        /// 界面按客户端配置播音效、请求触感、追加特殊落地表现，声音、设备或特效出错自己兜住、不抛出（调用发生在会话提交或落地的回调里）。
        /// </summary>
        void Feedback(MergeFeedback feedback);

        /// <summary>
        /// 一条不随表现时点的声音意图：拒绝（充能中、满盘、满包）、前台自然恢复、跳过充能（见 <see cref="MergeSoundCause"/>），当下给出、不震。
        /// 界面按客户端配置换成音效，出错自己兜住、不抛出。
        /// </summary>
        /// <param name="operation">跳过充能为本页被接受的操作序号；拒绝与自然恢复不是被接受的操作，为 0。</param>
        void Cue(MergeSoundCause cause, long operation);

        /// <summary>
        /// 播放新一天弹窗（日历从 <paramref name="oldDay"/> 翻到 <paramref name="newDay"/>），立即返回。领日奖励的其余表现全部播完、
        /// 奖励弹窗已关后由队列请求；自然结束、跳过、打开失败或播放出错都调用一次 <paramref name="complete"/>（可以在本方法返回前同步调用），
        /// 换天的显示变化（经营日、新一天订单入场、解除整盘模态）这时才生效。取消（跳到终态）后关窗、不再回报（迟到的回报也会被忽略）。
        /// </summary>
        void PlayNewDay(int oldDay, int newDay, Action complete, CancellationToken token);

        /// <summary>
        /// 最后一个配置日的领取表现全部播完、棋盘已经可以操作后请求一次：<paramref name="finishedDay"/> 有明星日程时打开收齐的相册。
        /// 表现被打断（切后台、快照恢复、关页）或出错时不请求。
        /// </summary>
        void ShowFinale(int finishedDay);

        /// <summary>把正在播放的补间直接完成。</summary>
        void CompleteAnimations();

        /// <summary>指令被拒绝时给玩家的一句提示。</summary>
        void ShowTip(string text);

        /// <summary>阿律的对话正显示着，没有被点掉。</summary>
        bool DialogueShown { get; }

        /// <summary>玩家点击发射器因体力不足被拒：打开体力不足弹窗（显示参数在 <see cref="MergeBoardViewData"/> 的体力商品字段）。</summary>
        void OpenStaminaPopup();

        /// <summary>详情页点“前往商城”：详情页已随这次整体重算关闭，打开商城。</summary>
        void OpenShop();

        /// <summary>点进行中或已完结的进度卡、或点头像星标，打开进度弹窗（显示参数在 <see cref="MergeBoardViewData.ProgressPopup"/>）。</summary>
        void OpenProgressPopup();

        /// <summary>打开应援弹窗，内容取 <see cref="MergeBoardViewLogic.AssistPopup"/>。</summary>
        void OpenAssistPopup();
        void OpenSchedule();

        /// <summary>
        /// 合成吸引：播放 <paramref name="first"/> 与 <paramref name="second"/>（格子下标，first 小于 second）这一对，立即返回；
        /// 上一对还在播时先停掉它。同一对再次到来（检查间隔到点）从头重播。
        /// </summary>
        void PlayAttract(int first, int second);

        /// <summary>停止合成吸引：<paramref name="immediate"/> 为假时棋子按补间复位，为真时直接到终态。没有在播时无效。</summary>
        void StopAttract(bool immediate);
    }

    /// <summary>棋盘页文本来源：界面逻辑只经它取文本，不直接读文本模块和棋子表。</summary>
    internal interface IMergeBoardTexts
    {
        /// <summary>按文本 ID 取文本，<paramref name="args"/> 填进文本里的占位。</summary>
        string Text(int id, params object[] args);

        string PieceName(int pieceId);

        string PieceDescription(int pieceId);
    }

    /// <summary>
    /// 棋盘页的界面逻辑：交互入口、拒绝提示、显示参数组装和同步状态文字。逻辑在提交时立即结算；
    /// 每条指令的结果交给 <see cref="MergePresentationQueue"/> 播放，落地时才更新 <see cref="MergeBoardShownState"/>
    /// 里界面当前显示的内容（格子、顶栏资源、临时奖励仓）。花费不延迟。
    /// 订单栏同样延迟：订单在完成动画播完后才从栏里消失、今日进度才加一，当天所有订单的表现都播完进度卡才可领取；
    /// 领取后到整条领取表现（奖励弹窗、日奖励收益、经营日遮罩，之后的新一天弹窗）播完前整个棋盘不可操作，播完才显示新一天的订单。
    /// 棋盘空闲时自动提交非玩家输入的商城结算与自动补位（见 <see cref="SubmitIdleCommands"/>）。
    /// 商城和体力不足弹窗不算模态：开着时表现任务、商城结算与自动补位照常。
    /// 本页自己提交的点击发射器、自动补位和拖拽合成按提交前的状态推算反馈意图（<see cref="MergeFeedback"/>），随任务在起飞、回弹时交给界面。
    /// 拒绝声、跳过充能声和前台可见区间里的自然恢复声（<see cref="MergeChargeWatch"/>）当下经 <see cref="IMergeBoardView.Cue"/> 给出。
    /// 玩家停手时的合成吸引由 <see cref="MergeAttractWatch"/> 选对和计时；这里判断能不能播，并给出“会合成”判定、投影和订单底板。
    /// 棋盘引导该说哪一句、开局教学哪一对由 <see cref="MergeGuideWatch"/> 判断；这里判断能不能显示，并挡下开局教学以外的操作。
    /// 应援教学走到哪一步由 <see cref="MergeAssistGuide"/> 判断；这里决定什么时候弹，教学期间挡下全部操作。
    /// </summary>
    internal sealed class MergeBoardViewLogic : IDisposable
    {
        private const int TEXT_NORMAL_MASK = 51000012;
        private const int TEXT_DAY_MASK = 51000013;
        private const int TEXT_REWARD_MASK = 51000014;
        private const int TEXT_BUBBLE = 51000015;
        private const int TEXT_CHARGING = 51000018;
        private const int TEXT_NO_DIAMOND = 51000020;
        private const int TEXT_BOARD_FULL = 51000021;
        private const int TEXT_UNDO_SELL = 51000022;
        private const int TEXT_UNDO_DELETE = 51000023;
        private const int TEXT_BAG_FULL = 51000024;
        private const int TEXT_NO_GOLD = 51000025;
        private const int TEXT_UNDO_OCCUPIED = 51000026;
        private const int TEXT_CANNOT_STORE = 51000027;
        private const int TEXT_OPENING = 51000028;
        private const int TEXT_OPEN_FAILED = 51000030;
        private const int TEXT_DISCONNECTED = 51000031;
        private const int TEXT_AWAITING_RETRY = 51000032;
        private const int TEXT_RECOVERING = 51000033;
        private const int TEXT_RECOVERY_FAILED = 51000034;
        private const int TEXT_RESTORED = 51000035;
        private const int TEXT_RESTORED_REPLAY = 51000036;
        private const int TEXT_STAMINA_CAP = 51000045;
        private const int TEXT_STAMINA_RECOVERY = 51000046;
        private const int TEXT_SOLD_OUT = 51000052;
        private const int TEXT_SHELF_CHANGED = 51000053;
        private const int TEXT_SAVED_RESUMED = 51000403;
        private const int TEXT_SAVED_LOST = 51000404;
        private const int TEXT_STYLER_NO_EFFECT = 51000807;
        private const int TEXT_MAGNET_NO_EFFECT = 51000808;
        private const int TEXT_TOOL_WAIT = 51000809;
        private const int TEXT_STYLER_SELECTED = 51000810;
        private const int TEXT_MAGNET_SELECTED = 51000811;
        private const int TEXT_BUTTERFLY_NO_MISSING = 51000865;
        private const int TEXT_BUTTERFLY_NO_MERGE_MATERIAL = 51000866;
        private const int TEXT_BUTTERFLY_NO_AREA = 51000867;
        private const int TEXT_BUTTERFLY_NO_MATERIAL = 51000868;
        // 后一条在信息栏没有写原因时用。
        private const int TEXT_CANNOT_OPERATE_WHY = 51000936;
        private const int TEXT_CANNOT_OPERATE = 51000937;

        private readonly IMergeBoardSession m_session;
        private readonly IMergeBoardView m_view;
        private readonly IMergeBoardTexts m_texts;
        private readonly MergePresentationQueue m_queue;
        private readonly MergeBoardShownState m_shown = new();
        private readonly MergeBoardViewData m_data = new();
        // 登录接着同步、快照恢复后的一次性提示，任一玩家操作（点格子，或提交一条玩家指令，不论接受还是拒绝）时清掉。
        private string m_notice;
        // 上一次显示用的逻辑时间（秒）；逻辑时间走到新的一秒才更新倒计时。
        private long m_shownTime;
        // 上一次整体重算时会话是否同步得慢；变化了就重算状态文字。
        private bool m_syncDelayed;
        // 下一个时间驱动的变化点（体力恢复、最早的充能结束、下一个业务日起点），每次整体重算时求出；
        // 还没有按棋盘状态重算过时为最小值，有状态后的第一次计时就整体重算。
        private long m_nextChange = long.MinValue;
        // 下一点体力恢复的时间，体力不低于上限时为 -1。
        private long m_staminaRecoverAt = -1;
        // 显示充能遮罩的格子的充能结束时间，0 为不显示。
        private long[] m_chargeEnds = Array.Empty<long>();
        // 货架倒计时的目标时间：货架已过期时为整体重算时的逻辑时间（倒计时停在 0），不显示货架时为 -1。
        private long m_shelfRefreshAt = -1;
        // 整体重算（或松手、打开商城）后还没判过空闲提交：下一帧的 Tick 里判一次，不在重算内部提交。
        private bool m_idleSubmitDue;
        // 玩家拿着棋子拖拽中（拿起到松手之间），这期间不提交商城结算与自动补位。
        private bool m_dragging;
        // “刚变为可交付”的门禁（来源 OrderViewAdapter）：上一次整体重算里可交付或已交付的订单 ID，每次重算换成这次的。
        // 跳到终态不清空，恢复后仍可交付的不重标；第一次有状态的重算只登记。
        private HashSet<int> m_deliverableOrders = new();
        private HashSet<int> m_nextDeliverableOrders = new();
        // “交付刚被接受”的门禁：上一次整体重算里锁定（完成动画排队或在播）的订单 ID，每次重算换成这次的。
        private HashSet<int> m_lockedOrders = new();
        private HashSet<int> m_nextLockedOrders = new();
        private bool m_ordersRegistered;
        // 应援礼盒入口最近一次的显示。
        private MergeAssistView m_assist;
        // 交付刚把星攒满，等交付和收益播完、没有别的弹窗时自动弹一次应援弹窗。
        private bool m_assistPopupDue;
        // 交付时加了星、完成动画还没播完的订单 ID：卡上的星标留着，等它飞出。
        private readonly HashSet<int> m_starOrders = new();
        // 上一次整体重算时订单栏里的订单 ID，新出现的播放入场；打开页面和跳到终态后为空，那次重算只登记。
        private HashSet<int> m_barOrders;
        // 各订单最近一次按逻辑状态算出的已有数量和是否凑齐，整段表现推迟可交付反馈期间照它显示。
        private readonly Dictionary<int, (IReadOnlyList<int> Owned, bool Complete)> m_orderProgress = new();
        // 推迟期间因放行而凑齐的订单（见 ReleaseOrder）：卡上已经亮起，排序仍按没凑齐算；不再推迟时清空。
        private readonly HashSet<int> m_releasedOrders = new();
        // 订单保留的格子各自的标记，只对这一个逻辑状态成立；状态随指令整个换掉，时间结算不改棋子和订单。
        // 整段表现推迟可交付反馈期间还随放行变，不能沿用。
        private readonly List<(int Cell, MergeOrderBadge Badge)> m_badges = new();
        private IMergeQuery m_badgeState;
        private bool m_badgesDelayed;
        // 订单栏排列用：第几次重算，以及各订单是否凑齐、从第几次重算起是这样、是否先显示为没凑齐再凑齐（见 SortOrders）。
        private long m_orderRefresh;
        private readonly Dictionary<int, (bool Ready, long Since, bool Promoted)> m_orderReady = new();
        // 合成链详情页的返回栈、内容与链卡直购状态；开着时随每次整体重算重填，提交结果与入仓落地经它核销。
        private readonly MergePieceDetail m_detail;
        // 待发出的提示格，下一次整体重算交给界面后清空。
        private readonly List<int> m_hints = new();
        // 本页自己提交期间的提交前状态（会话在提交内同步回调 OnCommitted），推算这次操作的反馈；不在提交中为空。
        private IMergeQuery m_before;
        // 本页被本地接受的操作数，作反馈的操作序号。
        private long m_operations;
        // 前台可见区间里的自然恢复；页面可见且在前台时才观察。
        private readonly MergeChargeWatch m_charges = new();
        private bool m_foreground = true;
        private readonly MergeAttractWatch m_attract;
        // 棋盘格手势进行中（按下到手势结束，含按住不拖），这期间不播合成吸引。
        private bool m_pressing;
        // 已判过“会合成”的目标格，只对这一个逻辑状态、逻辑时间和源格成立（见 CanMerge）。
        private readonly Dictionary<int, bool> m_judged = new();
        private (IMergeQuery State, long LogicalTime, int Source) m_judgedKey;
        // 棋盘引导，没有启用时为空。
        private readonly MergeGuideWatch m_guide;
        // 应援教学，没有启用引导时为空；它在教时先于 m_guide 说话，并挡住别的操作。
        private readonly MergeAssistGuide m_assistGuide;
        // 引导启用时信息栏最末位的一句。
        private readonly MergeBoardTip m_tip;
        // 上一帧宿主的情况：开局入场已经结束；上面开着弹窗、全屏窗口或开场视频。
        private bool m_introIdle, m_overlayOpen;
        // 画面任意处有手指按着；订单栏在滑动；临时奖励仓入口完整可见。都由画面告知，只给引导用。
        private bool m_pointerDown, m_railSliding, m_depotVisible;
        // 上次重算时信息栏里的会话状态文字，没有时为空。
        private string m_status;

        /// <param name="guide">棋盘引导；为空时不启用，操作和表现与没有引导时完全相同。</param>
        /// <param name="assistGuide">应援教学，跟着 <paramref name="guide"/> 的开关；为空时不教。</param>
        public MergeBoardViewLogic(IMergeBoardSession session, IMergeBoardView view, IMergeBoardTexts texts,
            IMergePieceDetailConfig detailConfig, MergeGuideWatch guide = null, MergeAssistGuide assistGuide = null)
        {
            m_guide = guide;
            m_assistGuide = assistGuide;
            m_session = session;
            m_view = view;
            m_texts = texts;
            m_notice = session.SavedProgress switch
            {
                null => null,
                { Resumed: true } saved => texts.Text(TEXT_SAVED_RESUMED, saved.Steps),
                { Steps: int steps } => texts.Text(TEXT_SAVED_LOST, steps),
                _ => texts.Text(TEXT_RESTORED_REPLAY)
            };
            m_detail = new MergePieceDetail(detailConfig, texts);
            m_attract = new MergeAttractWatch(view, Merges);
            m_tip = new MergeBoardTip(texts, m_attract);
            m_queue = new MergePresentationQueue(view, (after, item, unsettled) =>
            {
                m_shown.Land(after, item, m_session.Rules, unsettled);
                if (item.Kind == MergeEventKind.RewardStored)
                    m_detail.Land(after);
            }, m_shown.Show, Refresh, ReleaseOrder);
        }

        public IMergeBoardSession Session => m_session;

        /// <summary>整段表现没有锁住整盘，应援教学也没有在教：可以打开背包、商城和体力入口。界面打开这些窗口前先问。</summary>
        public bool CanOpenPanels => !m_queue.LocksBoard && !TeachesAssist;

        /// <summary>应援教学在教（含解锁弹窗）：棋盘的全部操作没有反应也不提示，合成吸引、自动补位和商城结算暂停。</summary>
        public bool TeachesAssist => m_assistGuide is { Active: true };

        private bool CanBrowse => m_session.State != null && !m_shown.Modal && CanOpenPanels && PendingBubble == null;
        private bool CanInteract => CanBrowse && m_session.CanSubmit;

        /// <summary>
        /// 玩家点了要提交的操作：可操作时为真。只是会话不能提交（要重新登录、更新等）时提示一句，信息栏写着原因就让玩家看那里；
        /// 换天、整段表现等锁住棋盘时不提示。
        /// </summary>
        private bool AcceptsOperation()
        {
            if (CanInteract)
                return true;
            if (CanBrowse)
                m_view.ShowTip(m_texts.Text(ReasonShown ? TEXT_CANNOT_OPERATE_WHY : TEXT_CANNOT_OPERATE));
            return false;
        }

        /// <summary>
        /// 信息栏此刻写着会话不能提交的原因：会话正常时没有（如服务器分歧，等快照恢复的一瞬），
        /// 被弹窗、商城、详情页盖住或换成刚取出的棋子名称时看不到。
        /// </summary>
        private bool ReasonShown => m_session.Status != EMergeSessionStatus.Ready && !m_overlayOpen && !m_detail.IsOpen &&
            DepotTakes.Piece == 0;

        /// <summary>空闲：表现任务全部播完（没有锁定的格子和订单卡），棋盘接受输入。只读，不影响显示和操作。</summary>
        public bool Idle => CanInteract && m_queue.Idle;

        /// <summary>
        /// 现在要显示的引导，没有时为空：表现播放中、换天过场、开局入场、有弹窗或全屏窗口、页面不在前台时都不显示，结束后恢复。
        /// 界面每帧 <see cref="Tick"/> 之后取一次交给画面部件；同一句的 <see cref="MergeGuideLine.Key"/> 不变。
        /// 只有手指提示时 <see cref="MergeGuideLine.Text"/> 为空。教道具时拿着道具，换成跟着落点的一句。应援教学在教时只说它的。
        /// </summary>
        public MergeGuideLine GuideLine => TeachesAssist ? m_assistGuide.Line
            : !GuideClear || !GuideSettled ? null
            : ToolAim != null && m_guide?.Line is { Tool: not 0 } ? m_guide.Follow(ToolAim)
            : m_guide?.Line;

        /// <summary>
        /// 引导显示时底部信息栏换成的短句（策划版 board.js bottom），没有时为空、信息栏照旧。
        /// 会话状态、选中的棋子和撤销提示优先，新包袋那一句和道具教学只让给会话状态（<see cref="MergeGuideLine.NoteFirst"/>）。
        /// 教道具时拿着别的棋子，说明和“跳过”一起收起。
        /// </summary>
        public string GuideNote => GuideLine is { Note: { } note } line && string.IsNullOrEmpty(m_status) &&
            (line.NoteFirst || InfoBarFree) && !(line.Tool != 0 && m_dragging) ? note : null;

        /// <summary>
        /// 没有选中棋子，也没有撤销提示要显示。撤销的原格又有了棋子就撤不了，提示让给短句（策划版 bottom）；
        /// 没有启用引导、没有短句时照旧显示。
        /// </summary>
        private bool InfoBarFree => m_data.Selected < 0 &&
            m_session.State is { } state && (state.UndoPiece == 0 || state.Cells[state.UndoCell] != 0);

        /// <summary>
        /// 常驻提示（见 <see cref="MergeBoardTip"/>）：引导开着，信息栏没有会话状态、选中的棋子和撤销提示时总有一句，否则为空。
        /// 开局入场期间，接下来要教开局三步的就先显示它的短句（策划版 bottom 的 guided）。
        /// </summary>
        private string BoardTip
        {
            get
            {
                if (m_guide is not { Enabled: true } || !string.IsNullOrEmpty(m_status) || !InfoBarFree)
                    return null;
                if (!m_introIdle && m_guide is { Opening: not null, Line: { Note: { } opening } })
                    return opening;
                // 交付动画播放时也不教生产和合成（策划版 hintsPaused 的 locked）。
                bool paused = !CanInteract || m_overlayOpen || m_detail.IsOpen || m_dragging || m_pressing || m_pointerDown ||
                    m_queue.PlaysOrder;
                int hand = GuideLine is { Text: null, Hand: { Kind: MergeGuideTargetKind.Cell } target } ? target.Id : -1;
                return m_tip.Text(hand, m_guide.AttractPair, paused);
            }
        }

        /// <summary>信息栏正显示道具教学的说明，旁边要有“跳过”按钮；点了调 <see cref="SkipToolGuide"/>。</summary>
        public bool CanSkipToolGuide => GuideLine is { Tool: not 0 } && GuideNote != null && ToolAim?.Message == null;

        /// <summary>点“跳过”：正在教的这种道具不再教，别的照旧；按钮没显示时无效。</summary>
        public void SkipToolGuide()
        {
            if (CanSkipToolGuide)
                m_guide.SkipTool();
        }

        /// <summary>
        /// 信息栏整条换成的短句，没有时为空：从临时奖励仓取出的棋子起飞，到落地效果全部播完，是最近取出那件的名称，
        /// 先后同发奖说明（策划版 bottom 的 bonus）；拿着道具瞄准时是它的提示；其次是会话状态文字（此时为空），再次是升级派对的 <paramref name="stageNote"/>，
        /// 然后是 <see cref="GuideNote"/>，最后是常驻提示。可以每帧调用。
        /// </summary>
        public string InfoNote(string stageNote) => DepotTakes.Piece is not 0 and var taken ? m_texts.PieceName(taken)
            : ToolAim?.Message ?? (string.IsNullOrEmpty(m_status) ? stageNote ?? GuideNote ?? BoardTip : null);

        /// <summary>引导显示时，选中棋子的说明换成这一句，标题和按钮不变（策划版 bottom）；不用换时为空。</summary>
        public string GuideSelectedNote => string.IsNullOrEmpty(m_status) ? GuideLine?.SelectedNote : null;

        /// <summary>棋盘可操作，上面没有挡住引导的东西；不管表现有没有播完。</summary>
        private bool GuideClear => CanInteract && HostClear && m_foreground && !m_detail.IsOpen;

        /// <summary>
        /// 引导看来表现已播完：表现队列空了，从临时奖励仓取出的棋子连落地效果也播完（策划版 locked 含 bonus）。只让提示让开，不影响操作。
        /// </summary>
        private bool GuideSettled => m_queue.Idle && !DepotTakes.Active;

        // 上一帧宿主没有挡住引导的东西；还没有过一帧时按挡住算。
        private bool HostClear => m_introIdle && !m_overlayOpen;

        /// <summary>按当前逻辑时间整体重算显示参数，并求出下一个时间驱动的变化点。</summary>
        public void Refresh() => Refresh(bagHintPiece: 0);

        private void Refresh(int bagHintPiece)
        {
            var data = m_data;
            var state = m_session.State;
            if (state == null)
            {
                PendingBubble = null;
                m_assist = default;
                m_detail.Clear();
                m_hints.Clear();
                data.Reset(0, 0);
                data.Description = StatusText();
                data.CanRetry = m_session.CanRetry;
                m_nextChange = long.MinValue;
                m_guide?.Clear();
                m_assistGuide?.Interrupt();
                m_view.Render(data);
                m_attract.Stop(false);
                return;
            }

            // 没有表现在播时，格子按结算到当前时间的状态显示（充能恢复）。
            var now = m_session.Project();
            if (m_queue.Idle || m_shown.Pieces.Length != state.Cells.Count)
                m_shown.ShowLatest(now);
            if (PendingBubble != null && (!m_session.CanSubmit || m_shown.Modal || m_queue.LocksBoard || !PendingBubble.Matches(now)))
                PendingBubble = null;

            var pieces = m_shown.Pieces;
            var states = m_shown.States;
            int depot = now.RewardDepot.Count - m_queue.PendingDepot;
            data.Reset(state.Width, pieces.Length);
            data.Day = m_shown.Day;
            data.Stamina = now.Stamina - m_queue.PendingGain(RewardType.Stamina);
            data.Gold = now.Gold - m_queue.PendingGain(RewardType.Gold);
            data.Diamond = now.Diamond - m_queue.PendingGain(RewardType.Diamond);
            data.BagCount = now.Backpack.Count;
            data.BagCapacity = now.BackpackCapacity;
            data.DepotCount = depot;
            data.DepotTopPiece = depot > 0 ? now.RewardDepot[depot - 1] : 0;
            data.Selected = m_shown.Selected;
            data.CanInteract = CanInteract;
            data.CanRetry = m_session.CanRetry;
            data.Assist = m_assist = MergeAssistView.Of(m_session.Rules, now, m_shown.Day, m_shown.AllDaysCompleted,
                m_queue.PendingStars, m_assist);
            ShowProgress(data);
            ShowOrders(data, now);
            var rules = m_session.Rules;
            var settings = rules.Settings;
            m_shownTime = now.LogicalTime;
            m_staminaRecoverAt = now.Stamina < settings.StaminaMax ? now.StaminaAnchor + settings.StaminaRecoverSeconds : -1;
            // 下一个业务日起点：体力商品的阶梯价在那一刻回第一档，商城或弹窗开着时价格随之更新。
            var shop = rules.Shop;
            long nextBusinessDay = MergeGame.NextBusinessDayStart(shop, m_shownTime);
            m_nextChange = m_staminaRecoverAt >= 0 ? Math.Min(m_staminaRecoverAt, nextBusinessDay) : nextBusinessDay;
            if (m_staminaRecoverAt >= 0)
                data.StaminaCountdown = m_staminaRecoverAt - m_shownTime;
            var offer = MergeGame.StaminaOffer(rules, now);
            data.StaminaPerPurchase = shop.StaminaPerPurchase;
            data.StaminaFree = offer.Free;
            data.StaminaPrice = offer.Price;
            data.StaminaOriginalPrice = offer.OriginalPrice;
            data.StaminaRecovery = m_texts.Text(TEXT_STAMINA_RECOVERY, settings.StaminaRecoverSeconds / 60);
            ShowShelf(data, now);
            if (m_chargeEnds.Length != pieces.Length)
                m_chargeEnds = new long[pieces.Length];
            else
                Array.Clear(m_chargeEnds, 0, m_chargeEnds.Length);
            for (int cell = 0; cell < pieces.Length; cell++)
            {
                // 变化点按逻辑状态求，不管界面是否已经显示到这一格。
                long chargeEnd = now.ChargeEndTime(cell);
                if (chargeEnd != 0)
                    m_nextChange = Math.Min(m_nextChange, chargeEnd);

                // 遮罩上的解锁日和奖励数量按会话规则的初始棋盘（Y × 宽 + X 排序，下标即格子）。
                var initial = rules.InitialBoard[cell];
                int unlockDay = 0, rewardCount = 0;
                if (states[cell] == CellState.DayMask && initial.UnlockDay > m_shown.Day)
                    unlockDay = initial.UnlockDay;
                else if (states[cell] == CellState.RewardMask && initial.Rewards.Count > 0)
                    rewardCount = initial.Rewards[0].Count;

                // 满级标按显示的棋子与格子状态判定：产品或资源棋子处在链顶，格子为普通状态（发射器、前置物不显示）。
                // 资源链顶另加资源满级光效。
                var top = states[cell] == CellState.Normal && rules.Pieces[pieces[cell]] is { MergeResultId: 0 } piece ? piece : null;
                var maxLevelMark = top?.Kind switch
                {
                    PieceKind.Resource => MergeMaxLevelMark.MarkAndGlow,
                    PieceKind.Product => MergeMaxLevelMark.Mark,
                    _ => MergeMaxLevelMark.None
                };
                var emitterBadge = MergeEmitterBadge.None;
                // 角标和充能遮罩只显示在可激活的发射器上，充能中只有遮罩；手动发射器星星加体力，自动发射器只有星星。
                if (m_shown.ShowsLogic(now, cell) && MergeCellAccess.CanActivate(rules, now, cell))
                {
                    m_chargeEnds[cell] = chargeEnd;
                    data.Charges[cell] = ChargeLeft(cell);
                    if (chargeEnd == 0 && rules.Pieces[pieces[cell]].Emitter is { } emitter)
                        emitterBadge = emitter.Mode == EmitMode.Auto ? MergeEmitterBadge.Star : MergeEmitterBadge.StarAndStamina;
                }
                data.Cells[cell] = new MergeCellView(pieces[cell], states[cell], unlockDay, rewardCount, maxLevelMark, emitterBadge);
            }
            DescribeSelection(data, now);
            // 详情页不暂停棋盘：开着时按最新逻辑状态重填当前这一层。
            if (m_detail.IsOpen)
            {
                data.Detail = m_detail.Build(rules, now, data.Orders, new MergeDetailShelf(
                    MergeGame.IsShelfUnlocked(shop, m_shown.Day), data.ShelfShown));
            }
            data.BagHintPiece = bagHintPiece;
            data.Hints.AddRange(m_hints);
            m_hints.Clear();
            m_syncDelayed = m_session.SyncDelayed;
            m_status = StatusText();
            if (!string.IsNullOrEmpty(m_status))
                data.Description = m_status;
            m_guide?.Judge(now, state, rules, data);
            m_tip.Judge(now, rules, data, m_shown.AllDaysCompleted);
            m_view.Render(data);
            m_idleSubmitDue = true;
            if (CanInteract)
                m_attract.Recheck(now, m_data.OrderBadges);
            else
                m_attract.Stop(false);
        }

        /// <summary>
        /// 货架区：界面显示的经营日到了解锁经营日、且货架生成过（版本不为 0）才显示；解锁后第一次商城结算被接受前不显示。
        /// 每格按最新逻辑状态给出棋子、当前价、折扣角标与剩余，以及订单关系底框（棋子是订单栏里某张订单的需求棋子）；
        /// 下次刷新时间是时间变化点，到点整体重算，空闲时提交商城结算。货架区显示时同时填订单栏需求项的在售标记（<see cref="ShowShopBadges"/>）。
        /// </summary>
        private void ShowShelf(MergeBoardViewData data, IMergeQuery now)
        {
            var rules = m_session.Rules;
            m_shelfRefreshAt = -1;
            if (!MergeGame.IsShelfUnlocked(rules.Shop, m_shown.Day) || now.ShelfRevision == 0)
                return;

            ShowShopBadges(data, now);
            var needed = new HashSet<int>();
            foreach (var order in data.Orders)
            {
                foreach (var requirement in order.Requirements)
                    needed.Add(requirement.PieceId);
            }

            long next = MergeGame.NextShelfRefreshTime(rules.Shop, m_shownTime);
            m_nextChange = Math.Min(m_nextChange, next);
            m_shelfRefreshAt = MergeGame.IsShelfExpired(rules, now) ? m_shownTime : next;
            data.ShelfShown = true;
            data.ShelfRevision = now.ShelfRevision;
            data.ShelfCountdown = m_shelfRefreshAt - m_shownTime;
            data.ShelfRefreshPrice = MergeGame.ShelfRefreshPrice(rules, now);
            for (int slot = 0; slot < data.ShelfSlots.Length; slot++)
            {
                int piece = now.ShelfPieces[slot];
                data.ShelfSlots[slot] = new MergeShelfSlotView(piece, MergeGame.ShelfSlotPrice(rules, now, slot).Price,
                    now.ShelfFirstDiscounts[slot], now.ShelfRemaining[slot], needed.Contains(piece));
            }
        }

        /// <summary>
        /// 订单栏需求项的“商城可购”标记：按最新逻辑状态的在售判定填上。只在货架区显示时调用（同 <see cref="ShowShelf"/> 的前提），
        /// 否则标记保持为假。
        /// </summary>
        private void ShowShopBadges(MergeBoardViewData data, IMergeQuery now)
        {
            foreach (var order in data.Orders)
            {
                for (int i = 0; i < order.Requirements.Count; i++)
                    order.ShopBadges[i] = MergeGame.TryFindShelfSale(m_session.Rules, now, order.Requirements[i].PieceId, out _);
            }
        }

        /// <summary>
        /// 每帧调用。上一次整体重算（或打开商城）后先判一次空闲提交（每帧最多提交一条）。
        /// 逻辑时间走到新的一秒时只更新体力与货架倒计时和充能遮罩（选中充能中的发射器时连同按剩余时间计价的跳过价格）；
        /// 到达下一个变化点，或会话开始、不再同步得慢时整体重算一次。合成吸引的可播条件成立时累计帧间隔，满 <paramref name="attractCheckInterval"/> 秒检查一次
        /// （见 <see cref="MergeAttractWatch.Check"/>）；不成立时停掉在播的一对并把累计清零，恢复后从零累计。
        /// 对白或发射器手指显示时停播，只有第 2 天教合手提衣箱时播那一对；开局教学的对白没显示时也只播教学的一对；
        /// 临时奖励仓手指该出现时和它轮流，各占一个检查间隔。
        /// </summary>
        /// <param name="deltaSeconds">这一帧的间隔（不受时间缩放）。</param>
        /// <param name="attractCheckInterval">合成吸引的检查间隔（秒），由宿主从配置读出。</param>
        /// <param name="introIdle">开局入场没有在藏起来或播放（入场状态在宿主侧，界面逻辑拿不到）。</param>
        /// <param name="overlayOpen">棋盘页上面开着弹窗、全屏窗口或开场视频，这期间不显示引导；不影响合成吸引。</param>
        public void Tick(float deltaSeconds, float attractCheckInterval, bool introIdle, bool overlayOpen)
        {
            m_introIdle = introIdle;
            m_overlayOpen = overlayOpen;
            if (m_session.State == null)
            {
                m_attract.Interrupt();
                return;
            }

            WatchCharges();
            AdvanceAssistGuide(deltaSeconds);
            if (m_idleSubmitDue)
            {
                m_idleSubmitDue = false;
                SubmitIdleCommands();
            }
            OpenDueAssistPopup();
            m_guide?.Tick(deltaSeconds, settled: GuideSettled, clear: GuideClear, touching: m_dragging || m_pressing || m_pointerDown,
                m_railSliding, m_depotVisible);

            // 可播条件：棋盘可操作、没有棋子在拖动、没有棋盘格手势在进行、页面在前台、开局入场已结束，没有正从临时奖励仓取出的棋子，
            // 没有显示对白（教合手提衣箱的除外）或发射器手指。
            if (CanInteract && !DepotTakes.Active && !m_dragging && !m_pressing && m_foreground && introIdle &&
                (m_guide is { AttractsWhileTalking: true } ||
                 GuideLine is null or { Text: null, Hand: { Kind: MergeGuideTargetKind.Depot } }))
            {
                if (m_attract.Advance(deltaSeconds, attractCheckInterval))
                {
                    if (m_guide?.AttractPair is { } pair)
                        m_attract.PlayOnly(m_session.Project(), pair.From, pair.To);
                    else if (m_attract.Playing && m_guide is { DepotHandDue: true })
                        m_attract.Stop(false);
                    else
                        m_attract.Check(m_session.Project(), m_session.Rules, m_data.OrderBadges);
                }
            }
            else
                m_attract.Interrupt();
            m_guide?.OnAttract(m_attract.Playing);

            if (m_session.SyncDelayed != m_syncDelayed)
            {
                Refresh();
                return;
            }

            long now = m_session.LogicalTime;
            if (now == m_shownTime)
                return;
            if (now >= m_nextChange)
            {
                Refresh();
                return;
            }

            m_shownTime = now;
            var data = m_data;
            if (m_staminaRecoverAt >= 0)
                data.StaminaCountdown = m_staminaRecoverAt - now;
            if (m_shelfRefreshAt >= 0)
                data.ShelfCountdown = Math.Max(0, m_shelfRefreshAt - now);
            for (int cell = 0; cell < m_chargeEnds.Length; cell++)
                data.Charges[cell] = ChargeLeft(cell);
            if (data.SkipPrice >= 0)
                data.SkipPrice = MergeGame.SkipChargePrice(m_session.Rules, m_session.Project(), m_shown.Selected);
            m_view.ShowTimers(data);
        }

        /// <summary>
        /// 商城结算与自动补位不是玩家输入（不清快照恢复提示，被拒不提示、不重试，等下一次整体重算）：
        /// 棋盘空闲（表现播完、可操作）、玩家没有拿着棋子时，按结算到当前逻辑时间的状态最多提交一条——
        /// 货架已解锁且过期时提交商城结算，否则有可补位的自动发射器时提交自动补位。
        /// 结算不延迟，接受后的整体重算再判自动补位；补位的产物表现让棋盘不空闲，全部落地后的那次重算再判。
        /// 判定时机是每次整体重算（进入棋盘页、表现落地与播完、到达货架刷新点）、松手和打开商城之后的下一帧。
        /// </summary>
        private void SubmitIdleCommands()
        {
            if (!Idle || m_dragging)
                return;

            var rules = m_session.Rules;
            var now = m_session.Project();
            if (MergeGame.IsShelfUnlocked(rules, now) && MergeGame.IsShelfExpired(rules, now))
                TrySubmit(MergeCommand.SettleShop(), out _);
            else if (MergeCellAccess.CanAutoEmit(rules, now))
                TrySubmit(MergeCommand.AutoEmit(), out _);
        }

        /// <summary>交给会话提交；提交期间记下提交前的状态，供这次提交的反馈推算发射器与合成源。返回值同会话。</summary>
        private bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            m_before = m_session.Project();
            try
            {
                return m_session.TrySubmit(command, out rejection);
            }
            finally
            {
                m_before = null;
            }
        }

        /// <summary>
        /// 页面是否在前台可见（窗口没被全屏窗口盖住、应用没切到后台）。每次变化都结束当前观察区间；
        /// 回到前台后从那时的逻辑时间开始新区间，隐藏期间到期的不补。
        /// </summary>
        public void SetForeground(bool foreground)
        {
            if (m_foreground == foreground)
                return;

            m_foreground = foreground;
            m_charges.Stop();
            // 被盖住时不再有每帧调用，这里先停。
            m_attract.Interrupt();
            m_guide?.OnHidden();
        }

        /// <summary>
        /// 前台可见时把自然恢复推进到当前逻辑时间，到期的各给一条恢复声；还没在观察（开页、回前台、恢复之后）时从现在开始新区间。
        /// </summary>
        private void WatchCharges()
        {
            if (!m_foreground || m_session.State == null)
                return;

            if (!m_charges.Observing)
            {
                m_charges.Start(m_session.Project());
                return;
            }
            for (int due = m_charges.Advance(m_session.LogicalTime); due > 0; due--)
                m_view.Cue(MergeSoundCause.ChargeRecovered, 0);
        }

        /// <summary>棋盘格的拖拽钩子：拿起时为真，松手时为假；松手后再判一次空闲提交。</summary>
        public void SetDragging(bool dragging)
        {
            m_dragging = dragging;
            m_idleSubmitDue |= !dragging;
        }

        /// <summary>按下任意棋盘格（点击或拖动的开始，不论格上有没有棋子）：停掉在播的一对，累计清零，手势结束前不累计。</summary>
        public void OnCellPressed()
        {
            m_pressing = true;
            m_attract.Interrupt();
            m_guide?.OnPressed();
        }

        /// <summary>棋盘格手势结束（点按抬起；拖动放下、回源、入包、被中断）：累计清零，再满一个间隔才检查。</summary>
        public void OnGestureEnded()
        {
            m_pressing = false;
            m_attract.Restart();
        }

        /// <summary>
        /// 画面任意处按下或全部抬起（含订单栏、按钮；棋盘格另有 <see cref="OnCellPressed"/>，两边都告知也可以）：
        /// 按下立刻藏起引导的手指并重新计停手，抬起前不弹应援解锁弹窗。只影响引导。
        /// </summary>
        public void SetPointerDown(bool down)
        {
            m_pointerDown = down;
            if (down)
                m_guide?.OnPressed();
        }

        /// <summary>订单栏的现状，每帧 <see cref="Tick"/> 之前告知；只影响引导的手指。</summary>
        /// <param name="sliding">在滑动：两种手指都让开。</param>
        /// <param name="depotVisible">临时奖励仓入口完整露出；没告知过时按没有，不出现指向它的手指。</param>
        public void SetOrderBar(bool sliding, bool depotVisible)
        {
            m_railSliding = sliding;
            m_depotVisible = depotVisible;
        }

        /// <summary>画面上引导的手指真的出现了，发射器手指据此计次；手指还在时重复告知不多算。</summary>
        public void OnGuideHandShown()
        {
            if (!TeachesAssist && GuideLine != null)
                m_guide.OnHandShown();
        }

        /// <summary>商城打开：下一帧判一次空闲提交（货架过期时提交商城结算）。</summary>
        public void OnShopOpened() => m_idleSubmitDue = true;

        /// <summary>一格发射器的剩余充能时间占一个充能周期的比例，0 为没有在充能。</summary>
        private float ChargeLeft(int cell)
        {
            long end = m_chargeEnds[cell];
            return end == 0 ? 0f
                : (float)(end - m_shownTime) / m_session.Rules.Pieces[m_shown.Pieces[cell]].Emitter.ChargeSeconds;
        }

        public void Retry() => m_session.Retry();

        /// <summary>
        /// 订单栏显示的是按 <see cref="MergeBoardShownState.Done"/> 算出的在场订单，候场的不显示、不亮订单底板；
        /// 交付的完成表现落地后才补位。需求、已有数量和能否交付按最新逻辑状态算，
        /// 所以棋子还在飞向格子时就能点交付，交付的表现排在那条表现后面；例外是礼盒发到棋盘的件，落地才计入。
        /// 上一次重算时不在栏里的订单标“刚进入”，打开页面和跳到终态后的第一次重算只登记不标。
        /// 可交付而上一次重算时既不可交付也没交付（或不在当天订单里）的订单标“刚变为可交付”，打开页面后第一次有状态的重算只登记不标。
        /// 锁定而上一次重算时没锁定的订单标“交付刚被接受”：交付指令入队的那次重算，跳到终态会丢掉表现任务，不会再标。
        /// 整段表现推迟可交付反馈期间，已有数量和是否凑齐停在它提交前的值，排序随之不变，结束后的重算才标“刚变为可交付”；
        /// 逐件放行的订单（<see cref="ReleaseOrder"/>）先更新数量，凑齐时先标，排序仍不变。
        /// 棋盘格的订单底板照策划版不推迟，只有蝴蝶正在补的订单例外，见 <see cref="JudgeOrderBadges"/>。
        /// </summary>
        private void ShowOrders(MergeBoardViewData data, IMergeQuery now)
        {
            var rules = m_session.Rules;
            var orderIds = rules.Days[m_shown.Day - 1].OrderIds;
            var done = m_shown.Done;
            // 换天的表现还没落地时，栏里是前一天的订单，逻辑状态已经是新一天：这时不再统计。
            bool current = now.Day == m_shown.Day;
            bool earnsStar = current && MergeAssist.EarnsStar(rules, now);
            bool giftsFlying = m_queue.PendingGifts() > 0;
            if (m_queue.Idle)
                m_starOrders.Clear();
            // 已交付的单（完成动画在播或已离栏）也留在门禁里：交付表现中途恢复到交付前时不重标。
            for (int index = 0; index < done.Length; index++)
            {
                if (done[index])
                    m_nextDeliverableOrders.Add(orderIds[index]);
            }
            var bar = new HashSet<int>();
            foreach (int index in MergeOrders.Active(rules, m_shown.Day, done))
            {
                var order = rules.Orders[orderIds[index]];
                bar.Add(order.Id);
                var needs = MergeOrders.Needs(rules, now, order.Id);
                IReadOnlyList<int> owned = new int[needs.Count];
                bool complete = false;
                if (current)
                {
                    var progress = MergeGame.OrderProgress(rules, now, order.Id);
                    if (!m_queue.DelaysDeliverable)
                        m_orderProgress[order.Id] = giftsFlying ? WithoutFlyingGifts(needs, progress) : (progress.Owned, progress.Deliverable);
                    // 推迟期间才出现的订单没有记录，先按什么都没有显示。
                    if (m_orderProgress.TryGetValue(order.Id, out var shown))
                        (owned, complete) = shown;
                }

                bool locked = m_queue.IsOrderLocked(index);
                // 正在播放完成动画的订单留在原来的位置，不能再点。
                bool deliverable = complete && !locked;
                bool became = deliverable && m_ordersRegistered && !m_deliverableOrders.Contains(order.Id);
                if (deliverable || locked)
                    m_nextDeliverableOrders.Add(order.Id);
                if (locked)
                    m_nextLockedOrders.Add(order.Id);
                data.Orders.Add(new MergeOrderViewData
                {
                    Index = index,
                    OrderId = order.Id,
                    Requirements = needs,
                    Owned = owned,
                    ShopBadges = new bool[needs.Count],
                    Rewards = MergeOrders.Rewards(rules, now, order.Id),
                    AssistStar = locked ? m_starOrders.Contains(order.Id) : earnsStar,
                    Entering = m_barOrders != null && !m_barOrders.Contains(order.Id),
                    Deliverable = deliverable,
                    BecameDeliverable = became,
                    // 途中放行凑齐的，等不再推迟、重新排序时才算。
                    ComesForward = !m_queue.DelaysDeliverable &&
                        (became || deliverable && m_ordersRegistered && m_releasedOrders.Contains(order.Id)),
                    Focused = m_queue.Fills(order.Id) || m_queue.DelaysDeliverable && m_releasedOrders.Contains(order.Id),
                    DeliveryAccepted = locked && m_ordersRegistered && !m_lockedOrders.Contains(order.Id),
                    Ready = complete || locked
                });
            }
            (m_deliverableOrders, m_nextDeliverableOrders) = (m_nextDeliverableOrders, m_deliverableOrders);
            m_nextDeliverableOrders.Clear();
            (m_lockedOrders, m_nextLockedOrders) = (m_nextLockedOrders, m_lockedOrders);
            m_nextLockedOrders.Clear();
            m_barOrders = bar;
            m_ordersRegistered = true;

            if (!m_queue.DelaysDeliverable)
                m_releasedOrders.Clear();
            SortOrders(data.Orders, orderIds);
            for (int i = 0; TeachesAssist && i < data.Orders.Count; i++)
                data.Orders[i].AssistStarHidden = m_assistGuide.HidesStar(i);
            if (current)
                ShowOrderBadges(data, now);
        }

        /// <summary>
        /// 棋盘格的订单底板：只标订单保留（<see cref="MergeOrders.Reserve"/>）的格子，标哪些格子始终按最新逻辑状态；
        /// 显示的棋子还没换成逻辑上的棋子的格子先不标，换图后的那次重算再标。逻辑状态没变时沿用上次算好的，
        /// 整段表现推迟可交付反馈期间会逐件放行，每次都重新算，结束后的那次也重新算。
        /// </summary>
        private void ShowOrderBadges(MergeBoardViewData data, IMergeQuery now)
        {
            bool delayed = m_queue.DelaysDeliverable;
            if (delayed || m_badgesDelayed || !ReferenceEquals(m_badgeState, m_session.State))
            {
                m_badgesDelayed = delayed;
                m_badgeState = m_session.State;
                m_badges.Clear();
                JudgeOrderBadges(now);
            }
            foreach (var (cell, badge) in m_badges)
            {
                if (m_shown.ShowsLogic(now, cell))
                    data.OrderBadges[cell] = badge;
            }
        }

        /// <summary>
        /// 保留的格子垫底；一共要两件、只齐了一件的订单，那一件改画勾（策划版 <c>board.js</c> 的 <c>partialOrderCells</c>）。
        /// 同款被几张订单要时，按分配次序先把底给已经可交付的订单，数量用完后剩下的才画勾。
        /// 齐了几件按最新逻辑状态；蝴蝶正在补的订单按卡上显示的进度，放行后才从画勾换成垫底。
        /// </summary>
        private void JudgeOrderBadges(IMergeQuery now)
        {
            var rules = m_session.Rules;
            var orderIds = rules.Days[now.Day - 1].OrderIds;
            var plates = new Dictionary<int, int>();
            var halves = new HashSet<int>();
            foreach (int index in MergeOrders.Active(rules, now))
            {
                var needs = MergeOrders.Needs(rules, now, orderIds[index]);
                var latest = MergeGame.OrderProgress(rules, now, orderIds[index]);
                (IReadOnlyList<int> Owned, bool Complete) progress = (latest.Owned, latest.Deliverable);
                if (m_queue.Fills(orderIds[index]) && m_orderProgress.TryGetValue(orderIds[index], out var shown))
                    progress = shown;
                int needed = 0, present = 0, half = 0;
                for (int i = 0; i < needs.Count; i++)
                {
                    var need = needs[i];
                    if (progress.Complete)
                        plates[need.PieceId] = plates.GetValueOrDefault(need.PieceId) + need.Count;
                    // 两个需求项是同一种棋子时，已有的先算给前一项。
                    int owned = progress.Owned[i];
                    for (int earlier = 0; earlier < i; earlier++)
                        owned -= needs[earlier].PieceId == need.PieceId ? needs[earlier].Count : 0;
                    needed += need.Count;
                    if (owned <= 0)
                        continue;
                    present += Math.Min(owned, need.Count);
                    half = need.PieceId;
                }
                if (needed == 2 && present == 1)
                    halves.Add(half);
            }
            foreach (int cell in MergeOrders.Reserve(rules, now).Cells)
            {
                int piece = now.Cells[cell];
                int left = plates.GetValueOrDefault(piece);
                bool tick = halves.Contains(piece) && left == 0;
                if (left > 0)
                    plates[piece] = left - 1;
                m_badges.Add((cell, tick ? MergeOrderBadge.Tick : MergeOrderBadge.Ready));
            }
        }

        /// <summary>
        /// 整段表现放行一件（见 <see cref="IMergeStageRun.ReleaseOrder"/>）：只改这张订单被推迟的进度，再整体重算。
        /// <paramref name="last"/> 为假时还有补给它的件没放行，数量够了也先不算凑齐（卡上的数量含给别的订单留着的）。
        /// </summary>
        private void ReleaseOrder(int orderId, int piece, bool last)
        {
            var state = m_session.State;
            var order = m_data.Orders.Find(item => item.OrderId == orderId);
            if (order == null || state.Day != m_shown.Day)
                return;

            var needs = order.Requirements;
            var latest = MergeGame.OrderProgress(m_session.Rules, state, orderId);
            m_orderProgress.TryGetValue(orderId, out var shown);
            var owned = new int[needs.Count];
            bool complete = last && latest.Deliverable;
            for (int i = 0; i < owned.Length; i++)
            {
                owned[i] = shown.Owned?[i] ?? 0;
                if (needs[i].PieceId == piece && owned[i] < latest.Owned[i])
                    owned[i]++;
                // 两个需求项是同一种棋子时，数量合起来算。
                int needed = 0;
                foreach (var need in needs)
                    needed += need.PieceId == needs[i].PieceId ? need.Count : 0;
                complete &= owned[i] >= needed;
            }
            if (complete && !shown.Complete)
                m_releasedOrders.Add(orderId);
            m_orderProgress[orderId] = (owned, shown.Complete || complete);
            Refresh();
        }

        /// <summary>扣掉礼盒还没飞到棋盘的件：落一件，订单的已有数量才加一件，凑齐时标“刚变为可交付”（策划版 <c>visualReady</c>）。</summary>
        private (IReadOnlyList<int> Owned, bool Complete) WithoutFlyingGifts(IReadOnlyList<PieceCount> needs, MergeOrderProgress progress)
        {
            var owned = new int[needs.Count];
            bool complete = progress.Deliverable;
            for (int i = 0; i < owned.Length; i++)
            {
                int piece = needs[i].PieceId;
                owned[i] = progress.Owned[i] - m_queue.PendingGifts(piece);
                int wanted = 0;
                foreach (var need in needs)
                    wanted += need.PieceId == piece ? need.Count : 0;
                complete &= owned[i] >= wanted;
            }
            return (owned, complete);
        }

        /// <summary>
        /// 订单栏的排列（策划版 <c>board.js</c> 的 <c>orderedRequests</c>）：平时凑齐的在前，同类内保持当天订单序列。
        /// 刚解锁的追加单（前置单是最后交付的那张）排最前，之后才凑齐的订单再排到它前面，后凑齐的更靠前；
        /// 追加单自己凑齐或又缺时重新算起，回到最前。再交付别的订单后恢复平时的排列；没有交付先后（<see cref="MergeBoardShownState.LastDone"/>）时也按平时排。
        /// 只管显示，共享规则里在场订单和订单保留的顺序不变。
        /// </summary>
        private void SortOrders(List<MergeOrderViewData> orders, IReadOnlyList<int> orderIds)
        {
            m_orderRefresh++;
            foreach (var order in orders)
            {
                bool sorted = order.Ready && !m_releasedOrders.Contains(order.OrderId);
                if (!m_orderReady.TryGetValue(order.OrderId, out var seen))
                    m_orderReady[order.OrderId] = (sorted, m_orderRefresh, false);
                else if (seen.Ready != sorted)
                    m_orderReady[order.OrderId] = (sorted, m_orderRefresh, sorted);
            }

            int last = m_shown.LastDone < 0 ? 0 : orderIds[m_shown.LastDone];
            bool Unlocked(MergeOrderViewData order) => last != 0 && m_session.Rules.Orders[order.OrderId].AfterOrderId == last;
            long front = long.MaxValue;
            foreach (var order in orders)
            {
                if (Unlocked(order))
                    front = Math.Min(front, m_orderReady[order.OrderId].Since);
            }
            long Priority(MergeOrderViewData order)
            {
                var (ready, since, promoted) = m_orderReady[order.OrderId];
                if (Unlocked(order) || promoted && since >= front)
                    return since;
                return ready ? 0 : -1;
            }
            // List.Sort 不稳定，用位置作第二键。
            orders.Sort((a, b) =>
            {
                int result = Priority(b).CompareTo(Priority(a));
                return result != 0 ? result : a.Index.CompareTo(b.Index);
            });
        }

        /// <summary>交付订单栏里的一张订单；它的完成动画还在播放时不能再点。</summary>
        public void DeliverOrder(int index)
        {
            if (!CanBrowse || (uint)index >= (uint)m_shown.Done.Length || m_shown.Done[index] ||
                m_queue.IsOrderLocked(index) || m_session.State.Day != m_shown.Day)
                return;

            Submit(MergeCommand.DeliverOrder(m_session.Rules.Days[m_shown.Day - 1].OrderIds[index]));
        }

        /// <summary>
        /// 应援礼盒的待领提醒可以开始计时：上面没有弹窗、全屏窗口或开局入场，也不在换天（策划版 drawReadyGift 的 active、mode、dayIntro）。
        /// 只看上一次 <see cref="Tick"/> 告知的情况。
        /// </summary>
        public bool AssistAwake => HostClear && !m_shown.Modal;

        /// <summary>
        /// 待领气泡现在可以露出来：交单、整段表现、换天播放中，日程入口展开或引导在说话时让开（策划版 drawReadyGift 的 locked、ceremony、focusPlan）。
        /// </summary>
        public bool AssistNoticeClear => m_assist.Ready && AssistAwake && CanBrowse && !m_queue.PlaysOrder &&
            ProgressCard != MergeProgressCard.Schedule && GuideLine is not { Text: not null };

        /// <summary>
        /// 点应援礼盒、领取按钮或气泡：待领时直接提交领取，其余时候打开应援弹窗说明还差几单或今天为什么不能领。
        /// </summary>
        public void TapAssist()
        {
            if (!CanBrowse || !m_assist.Shown)
                return;
            if (m_assist.Ready)
                ClaimAssist();
            else
                m_view.OpenAssistPopup();
        }

        /// <summary>提交领取应援礼盒；返回是否被接受，应援弹窗被接受后才关。</summary>
        public bool ClaimAssist() => Submit(MergeCommand.ClaimAssistBox());

        /// <summary>应援弹窗此刻的内容：打开时和开着期间每次整体重算后取。</summary>
        /// <param name="samples">首盒之后的示意棋子，由宿主从配置读出。</param>
        public MergeAssistPopupView AssistPopup(IReadOnlyList<int> samples) =>
            MergeAssistPopupView.Of(m_session.Rules, m_session.Project(), m_assist, m_texts, samples,
                unlock: m_assistGuide is { Stage: MergeAssistGuideStage.Popup });

        /// <summary>应援教学，画面照它的进度演；没有启用引导时为空。操作走下面几个方法。</summary>
        public MergeAssistGuide AssistGuide => m_assistGuide;

        /// <summary>
        /// 每帧推进应援教学：该教时等棋盘空闲、没有弹窗、玩家没有按着才弹解锁弹窗；引导关着时不弹，直接记为教过。
        /// 弹窗没点“看看吧”就关掉等于跳过；会话不能提交（如要重新登录）时当场结束、不记，恢复后从弹窗重来。
        /// </summary>
        private void AdvanceAssistGuide(float deltaSeconds)
        {
            if (m_assistGuide == null)
                return;
            if (!TeachesAssist)
            {
                if (!GuideClear || !GuideSettled || m_dragging || m_pressing || m_pointerDown || m_data.Orders.Count == 0 ||
                    !m_assistGuide.Due(m_session.Rules, m_session.State))
                    return;
                if (!m_guide.Enabled)
                {
                    m_assistGuide.Finish();
                    return;
                }
                m_assistGuide.Offer(m_assist.Target, m_data.Orders[0].OrderId);
                m_shown.Selected = -1;
                Refresh();
                m_view.OpenAssistPopup();
                m_overlayOpen = true;
            }
            else if (!m_assistGuide.Playing)
            {
                if (!m_overlayOpen)
                    SkipAssistGuide();
            }
            else if (!m_session.CanSubmit)
            {
                m_assistGuide.Interrupt();
                Refresh();
            }
            else if (!m_overlayOpen && m_assistGuide.Advance(deltaSeconds))
                Refresh();
        }

        /// <summary>解锁弹窗点了“看看吧”：开始演出，弹窗由界面关掉。</summary>
        public void StartAssistReveal()
        {
            if (m_assistGuide?.Look() == true)
                Refresh();
        }

        /// <summary>应援教学期间点了礼盒和“跳过”以外的任意处：前两句换到下一句。</summary>
        public void NextAssistLine()
        {
            if (m_assistGuide?.Next() == true)
                Refresh();
        }

        /// <summary>应援教学第三句里点了礼盒：教完，打开应援弹窗看进度。</summary>
        public void TapAssistGuideGift()
        {
            if (m_assistGuide?.TapGift() != true)
                return;
            Refresh();
            m_view.OpenAssistPopup();
            m_overlayOpen = true;
        }

        /// <summary>应援教学点了“跳过”或系统返回：结束并记为教过，之后不再出现。没有在教时无效。</summary>
        public void SkipAssistGuide()
        {
            if (!TeachesAssist)
                return;
            m_assistGuide.Finish();
            Refresh();
        }

        /// <summary>应援弹窗正显示着此刻的内容：打开时和开着期间每次换内容时由界面告知。已经显示满星就不再另外自动弹。</summary>
        public void AssistPopupShown() => m_assistPopupDue &= m_assist.Stars < m_assist.Target;

        // 攒满后等交付（含星星）和资源收益播完、整盘没有锁住、上面没有弹窗、玩家没有按着棋盘时弹一次（策划版 base.js:357）；
        // 发射器产物、合成等其余表现还在播也照弹。等待期间已经领掉就不弹。
        private void OpenDueAssistPopup()
        {
            if (!m_assistPopupDue || m_queue.PlaysOrder || m_queue.HasPendingGain || !AssistAwake || !CanBrowse || m_dragging || m_pressing)
                return;

            m_assistPopupDue = false;
            if (!MergeAssistPopupView.IsFull(m_session.Rules, m_session.State))
                return;
            m_view.OpenAssistPopup();
            // 这一帧起上面就有弹窗了：待领提醒关掉弹窗后才从头计时。
            m_overlayOpen = true;
        }

        /// <summary>
        /// 进度卡状态，按显示状态给出：领取后整盘模态期间以放行为界分领取中与已放行；否则可领取已经落地、
        /// 没有订单的表现还在播时可领取（各单并行播放，要等最慢的一单）；最后一个配置日的奖励领取后为已完结（放行即切，没有新一天可显示）；其余为进行中。
        /// </summary>
        private MergeProgressCard ProgressCard
        {
            get
            {
                if (m_session.State == null)
                    return MergeProgressCard.Hidden;
                if (m_shown.Modal && !m_queue.DayReleased)
                    return MergeProgressCard.Claiming;
                if (m_shown.Modal)
                    return m_session.State.AllDaysCompleted ? MergeProgressCard.Finished : MergeProgressCard.Released;
                if (!m_queue.PlaysOrder && m_shown.Day == m_session.State.Day &&
                    MergeGame.SchedulePrepared(m_session.Rules, m_session.State) && Array.TrueForAll(m_shown.Done, d => d))
                    return MergeProgressCard.Schedule;
                if (m_shown.DayRewardReady && !m_queue.PlaysOrder)
                    return MergeProgressCard.Claimable;
                return m_shown.AllDaysCompleted ? MergeProgressCard.Finished : MergeProgressCard.InProgress;
            }
        }

        /// <summary>
        /// 今日进度按落地的订单完成计数；放行后进度卡已是新一天（逻辑经营日）的 0 / N，订单栏与经营日仍是旧值。
        /// 进度弹窗跟订单栏显示的经营日，全部完成后不显示说明与奖励。
        /// </summary>
        private void ShowProgress(MergeBoardViewData data)
        {
            var days = m_session.Rules.Days;
            int done = 0;
            foreach (bool item in m_shown.Done)
                done += item ? 1 : 0;
            var popup = data.ProgressPopup;
            popup.Day = m_shown.Day;
            popup.Done = done;
            popup.Total = m_shown.Done.Length;
            popup.ShowsReward = !m_shown.AllDaysCompleted;
            if (popup.ShowsReward)
                popup.Rewards = days[m_shown.Day - 1].Rewards;

            data.ProgressCard = ProgressCard;
            var schedules = m_session.Rules.Schedules;
            data.OrderDayHasSchedule = schedules.ContainsKey(m_shown.Day);
            data.ProgressHasSchedule = data.ProgressCard == MergeProgressCard.Released
                ? schedules.ContainsKey(m_session.State.Day)
                : data.OrderDayHasSchedule;
            data.ProgressDone = done;
            data.ProgressTotal = m_shown.Done.Length;
            if (data.ProgressCard == MergeProgressCard.Released)
            {
                data.ProgressDone = 0;
                data.ProgressTotal = days[m_session.State.Day - 1].OrderIds.Count;
            }
        }

        /// <summary>
        /// 点进度卡：进行中与已完结打开进度弹窗；可领取时提交领取日奖励（不可提交时无效）；领取中、已放行无效。
        /// </summary>
        public void TapProgressCard(Action preview = null)
        {
            if (!CanBrowse)
                return;

            switch (ProgressCard)
            {
                case MergeProgressCard.InProgress when preview != null:
                    preview();
                    break;
                case MergeProgressCard.InProgress or MergeProgressCard.Finished:
                    m_view.OpenProgressPopup();
                    break;
                case MergeProgressCard.Schedule:
                    m_view.OpenSchedule();
                    break;
                case MergeProgressCard.Claimable:
                    Submit(MergeCommand.ClaimDayReward());
                    break;
            }
        }

        /// <summary>点头像星标查看经营日进度。日程未解锁时，棋盘可以提供拍摄预告。</summary>
        public void TapDay(Action preview = null)
        {
            if (!CanBrowse)
                return;
            if (preview != null)
                preview();
            else
                m_view.OpenProgressPopup();
        }

        /// <summary>
        /// 点选格子：有棋子或遮罩的格子被选中，点空格取消选中。
        /// 再点一次已选中、显示已是最新的可激活棋子是激活它：发射器产出一件，资源棋子收取。
        /// 返回这次点按是否有效（棋盘可浏览且格子在棋盘内），界面只给有效的点按播点击反馈。
        /// 开局教学期间有棋子的格子只能点教学的两格，先后点选两格就是合成。
        /// 点蝴蝶发夹（<see cref="TapsButterfly"/>）、选中磁铁后点别的棋子（<see cref="TapsMagnet"/>）是使用，没有点击反馈，返回假。
        /// </summary>
        public bool Tap(int cell)
        {
            if (!CanBrowse || (uint)cell >= (uint)m_shown.Pieces.Length)
                return false;

            if (m_guide?.Opening is { } pair && m_shown.States[cell] != CellState.Empty)
            {
                if (cell != pair.From && cell != pair.To)
                {
                    StressGuide();
                    return false;
                }
                if (m_shown.Selected == (cell == pair.From ? pair.To : pair.From))
                    return Drag(pair.From, pair.To);
            }

            // 点在有效格上就是一次操作，即使随后的激活因为格子在播放被挡下。
            ClearNotice();
            var now = m_session.Project();
            int user = TapsButterfly(now, cell) ? SelectedTool(now) ?? cell : TapsMagnet(now, cell) ? m_shown.Selected : -1;
            if (user >= 0)
            {
                var aim = new MergeToolAim(m_session.Rules, m_texts, user, now.Cells[user]);
                aim.TapOn(cell, m_session.State, m_session.Project);
                UseTool(aim);
                return false;
            }
            var piece = m_shown.ShowsLogic(now, cell) && MergeCellAccess.CanActivate(m_session.Rules, now, cell)
                ? m_session.Rules.Pieces[now.Cells[cell]] : null;
            if (piece?.Kind == PieceKind.Emitter)
                m_guide?.OnEmitterTapped();
            if (cell == m_shown.Selected && piece != null)
            {
                Submit(piece.Kind == PieceKind.Resource ? MergeCommand.CollectResource(cell) : MergeCommand.TapEmitter(cell), cell);
                return true;
            }

            // 点道具时提示怎么用，正在教这种道具时不提示；再点一次选中的磁铁是取消（策划版 input.js 的 onTap）。
            var tools = m_session.Rules.Tools;
            int shown = m_shown.States[cell] == CellState.Normal ? m_shown.Pieces[cell] : 0;
            bool magnet = shown != 0 && shown == tools.MagnetPieceId;
            bool cancels = magnet && m_shown.Selected == cell;
            bool taught = shown != 0 && GuideLine?.Tool == shown;
            m_shown.Selected = cancels || m_shown.States[cell] == CellState.Empty ? -1 : cell;
            Refresh();
            if (taught)
                return true;
            if (magnet && !cancels)
                m_view.ShowTip(m_texts.Text(TEXT_MAGNET_SELECTED));
            else if (shown != 0 && shown == tools.StylerPieceId)
                m_view.ShowTip(m_texts.Text(TEXT_STYLER_SELECTED));
            return true;
        }

        /// <summary>
        /// 现在可以长按连发的手动发射器和会话的同步状态，不能长按时棋子为 0：要能操作、没盖着弹窗、在前台、不在开局教学，
        /// 这一格显示已是最新，发射器没有在充能。长按期间结果变了就是换了发射器或断线。
        /// </summary>
        public (int Piece, EMergeSessionStatus Status) HoldTarget(int cell)
        {
            if (!GuideClear || m_guide?.Opening != null || m_queue.IsLocked(cell))
                return default;
            var now = m_session.Project();
            return m_shown.ShowsLogic(now, cell) && MergeCellAccess.CanActivate(m_session.Rules, now, cell) &&
                m_session.Rules.Pieces[now.Cells[cell]].Emitter?.Mode == EmitMode.Manual && now.ChargeEndTime(cell) == 0
                ? (now.Cells[cell], m_session.Status) : default;
        }

        /// <summary>
        /// 长按发出一件：选中这一格再提交点击发射，返回是否被接受。
        /// 发完棋盘满了或体力不够下一件时当场提示，和点按被拒时相同（策划版 updateEmitterHold）。
        /// </summary>
        /// <param name="more">可以接着发。</param>
        public bool EmitHeld(int cell, out bool more)
        {
            more = false;
            m_guide?.OnEmitterTapped();
            if (m_shown.Selected != cell)
            {
                m_shown.Selected = cell;
                Refresh();
            }
            var command = MergeCommand.TapEmitter(cell);
            if (!Submit(command, cell))
                return false;

            var now = m_session.Project();
            var next = !now.States.Contains(CellState.Empty) ? MergeRejection.BoardFull
                : now.Stamina < m_session.Rules.Settings.EmitterStaminaCost ? MergeRejection.NotEnoughStamina
                : MergeRejection.None;
            more = next == MergeRejection.None;
            ReportRejection(command, next);
            return true;
        }

        /// <summary>点到蝴蝶发夹：先选中了另一件道具时两件组合，否则直接使用。不可操作时照常选中。</summary>
        private bool TapsButterfly(IMergeQuery now, int cell) => CanInteract && m_shown.ShowsLogic(now, cell) &&
            now.States[cell] == CellState.Normal && now.Cells[cell] == m_session.Rules.Tools.Butterfly.PieceId;

        /// <summary>选中的道具棋子所在的格，选中的不是道具时为空。</summary>
        private int? SelectedTool(IMergeQuery now)
        {
            int selected = m_shown.Selected;
            return selected >= 0 && m_shown.ShowsLogic(now, selected) && now.States[selected] == CellState.Normal &&
                m_session.Rules.Pieces[now.Cells[selected]].Kind == PieceKind.Tool ? selected : null;
        }

        /// <summary>先选中了磁铁再点别的棋子，或先选中了造型机再点磁铁：点选等于拖过去松手。</summary>
        private bool TapsMagnet(IMergeQuery now, int cell)
        {
            int selected = m_shown.Selected;
            if (selected < 0 || selected == cell || m_shown.States[cell] == CellState.Empty || !m_shown.ShowsLogic(now, selected) ||
                now.States[selected] != CellState.Normal)
                return false;
            var tools = m_session.Rules.Tools;
            int piece = now.Cells[selected];
            return tools.MagnetPieceId != 0 && (piece == tools.MagnetPieceId ||
                piece == tools.StylerPieceId && m_shown.Pieces[cell] == tools.MagnetPieceId);
        }

        /// <summary>
        /// 拿着的道具棋子的瞄准，没有拿着道具时为空。棋盘格拿起时 <see cref="LiftTool"/>，移动时 <see cref="AimTool"/>，
        /// 每帧 <see cref="HoldTool"/>，松手时 <see cref="DropTool"/>，手势结束或中断时 <see cref="ReleaseTool"/>。
        /// </summary>
        public MergeToolAim ToolAim { get; private set; }

        /// <summary>拿起 <paramref name="cell"/> 的棋子；是道具时开始瞄准，不是时 <see cref="ToolAim"/> 为空。</summary>
        public void LiftTool(int cell)
        {
            var now = m_session.Project();
            int piece = now.Cells[cell];
            var tools = m_session.Rules.Tools;
            ToolAim = now.States[cell] == CellState.Normal && piece != 0 &&
                (piece == tools.StylerPieceId || piece == tools.MagnetPieceId || piece == tools.Butterfly.PieceId)
                ? new MergeToolAim(m_session.Rules, m_texts, cell, piece) : null;
        }

        /// <summary>
        /// 拿着的道具移到 <paramref name="target"/> 格上，不在棋盘上为 -1；不提交任何指令。
        /// <paramref name="orderId"/> 是手指下面的订单卡，没有为 <see cref="MergeCommand.AnyOrder"/>；不在订单栏里的订单（候场）不算落点。
        /// </summary>
        public void AimTool(int target, double time, int orderId = MergeCommand.AnyOrder)
        {
            bool onBar = orderId != MergeCommand.AnyOrder && m_data.Orders.Exists(order => order.OrderId == orderId);
            ToolAim?.MoveTo(target, m_session.State, m_session.Project, time, onBar ? orderId : MergeCommand.AnyOrder);
        }

        /// <summary>造型机停在另一台上的计时，<paramref name="holdSeconds"/> 是合为一体要停的秒数。</summary>
        public void HoldTool(double time, float holdSeconds) => ToolAim?.Hold(time, holdSeconds);

        /// <summary>
        /// 拿着的道具在 <paramref name="target"/> 格或订单卡 <paramref name="orderId"/> 上松手（参数同 <see cref="AimTool"/>）：
        /// 有效果就提交，返回是否用掉。没有落点、磁铁或发夹放回原格时什么也不发生；
        /// 别的表现还在播、没有效果时不提交，只提示。
        /// </summary>
        public bool DropTool(int target, double time, int orderId = MergeCommand.AnyOrder)
        {
            AimTool(target, time, orderId);
            var aim = ToolAim;
            ReleaseTool();
            return aim is { Plan: not null } && UseTool(aim);
        }

        /// <summary>不再瞄准，道具留在原格。</summary>
        public void ReleaseTool() => ToolAim = null;

        private bool UseTool(MergeToolAim aim)
        {
            if (!AcceptsOperation())
                return false;
            // 要等时选中不变，落稳后再点一次就能用（策划版 input.js 的 useMagnet、useButterfly）。
            if (!m_queue.Idle)
            {
                m_view.ShowTip(m_texts.Text(TEXT_TOOL_WAIT));
                return false;
            }
            bool magnetic = MergeToolAim.Magnetic(aim.Plan.Effect), winged = MergeToolAim.Winged(aim.Plan.Effect);
            // 磁铁和发夹有没有效果都取消选中，免得下一次点选误用；发夹没有效果时改为选中它，看得到名称和说明。
            if (magnetic || winged)
            {
                bool keeps = !aim.Plan.Effective && m_session.State.Cells[aim.Source] == m_session.Rules.Tools.Butterfly.PieceId;
                int selected = keeps ? aim.Source : -1;
                if (m_shown.Selected != selected)
                {
                    m_shown.Selected = selected;
                    Refresh();
                }
            }
            if (aim.Plan.Effective)
                return Submit(aim.Command);
            m_view.ShowTip(m_texts.Text(winged ? ButterflyTip(aim.Plan.Rejection)
                : magnetic ? TEXT_MAGNET_NO_EFFECT : TEXT_STYLER_NO_EFFECT));
            return false;
        }

        private static int ButterflyTip(MergeRejection rejection) => rejection switch
        {
            MergeRejection.ToolNoMissing => TEXT_BUTTERFLY_NO_MISSING,
            MergeRejection.ToolNoMergeMaterial => TEXT_BUTTERFLY_NO_MERGE_MATERIAL,
            MergeRejection.ToolNoWindArea => TEXT_BUTTERFLY_NO_AREA,
            _ => TEXT_BUTTERFLY_NO_MATERIAL
        };

        /// <summary>一次戳破的目标和回调。弹窗保留这次请求，迟到的回调不能操作下一个目标。</summary>
        public sealed class BubbleConfirmation
        {
            private readonly MergeBoardViewLogic m_owner;
            public int Cell { get; }
            public int Piece { get; }

            public BubbleConfirmation(MergeBoardViewLogic owner, int cell, IMergeQuery now)
            {
                m_owner = owner;
                Cell = cell;
                Piece = now.Cells[cell];
            }

            internal bool Matches(IMergeQuery now) =>
                m_owner.m_shown.Selected == Cell && now.States[Cell] == CellState.Bubble && now.Cells[Cell] == Piece;

            internal bool AffectedBy(MergeEvent item) =>
                Array.IndexOf(MergePresentationQueue.ChangedCells(item), Cell) >= 0;

            public void Confirm(bool skipReminder) => m_owner.FinishBubble(this, true, skipReminder);
            public void Cancel() => m_owner.FinishBubble(this, false, false);
        }

        public BubbleConfirmation PendingBubble { get; private set; }

        public void RequestPopBubble()
        {
            int cell = m_shown.Selected;
            if (cell < 0 || m_queue.IsLocked(cell) || !AcceptsOperation())
                return;

            var now = m_session.Project();
            if (now.States[cell] != CellState.Bubble || !m_shown.ShowsLogic(now, cell))
                return;

            if (m_session.SkipBubbleConfirmation)
            {
                Submit(MergeCommand.PopBubble(cell), cell);
                return;
            }

            PendingBubble = new BubbleConfirmation(this, cell, now);
            Refresh();
        }

        private void FinishBubble(BubbleConfirmation request, bool confirm, bool skipReminder)
        {
            if (PendingBubble != request)
                return;

            PendingBubble = null;
            if (confirm && CanInteract && request.Matches(m_session.Project()) &&
                Submit(MergeCommand.PopBubble(request.Cell), request.Cell))
                m_session.SkipBubbleConfirmation = skipReminder;
            else
                Refresh();
        }

        public void ReleaseBubble() => Submit(MergeCommand.ReleaseBubble(m_shown.Selected), m_shown.Selected);

        public void SkipCharge() => Submit(MergeCommand.SkipCharge(m_shown.Selected), m_shown.Selected);

        public void Sell() => Submit(MergeCommand.Sell(m_shown.Selected), m_shown.Selected);

        public void Delete() => Submit(MergeCommand.Delete(m_shown.Selected), m_shown.Selected);

        /// <summary>撤销最近一次出售或删除；原格的出售表现还没播完时先不能撤。</summary>
        public void Undo()
        {
            var state = m_session.State;
            if (state != null && state.UndoPiece != 0)
                Submit(MergeCommand.Undo(), state.UndoCell);
        }

        /// <summary>
        /// 把棋盘上的棋子拖进背包；返回是否入包（满包、不能入包或格子在播放时为假，棋子留在原格）。
        /// 开局教学期间不入包，也不提示（策划版 canvas.onpointerup）。
        /// </summary>
        public bool StoreToBag(int cell) => m_guide?.Opening == null && Submit(MergeCommand.StoreToBag(cell), cell);

        /// <summary>把背包里的棋子取到行优先第一个空格。</summary>
        public void TakeFromBag(int bagIndex) => Submit(MergeCommand.TakeFromBag(bagIndex));

        public void ExpandBag() => Submit(MergeCommand.ExpandBag());

        /// <summary>
        /// 买体力：商城体力格与体力不足弹窗共用。扣钻立即显示，体力随表现落地；飞行起点由调用方随这次提交交给表现层。
        /// 返回是否被接受（弹窗买成功才关）；<paramref name="rejection"/> 是被拒的原因（钻石不足时弹窗另播不可购买音效），没提交时为 None。
        /// </summary>
        public bool BuyStamina(out MergeRejection rejection) =>
            Submit(MergeCommand.BuyStamina(m_session.Rules.Shop.StaminaProductId), out rejection);

        /// <summary>
        /// 买货架第 <paramref name="slot"/> 格，带界面看到的货架版本。点的是显示为已售罄的格子时不提交、不提示，
        /// <paramref name="rejection"/> 给 <see cref="MergeRejection.SoldOut"/>，由界面据此只播不可购买音效（售罄只在这里判定）。
        /// 扣钻立即显示，棋子随入仓表现落地；飞行起点由调用方随这次提交交给表现层。返回是否被接受。
        /// </summary>
        public bool BuyShelfPiece(int slot, out MergeRejection rejection)
        {
            if ((uint)slot < (uint)m_data.ShelfSlots.Length && m_data.ShelfSlots[slot].SoldOut)
            {
                rejection = MergeRejection.SoldOut;
                return false;
            }
            return Submit(MergeCommand.BuyShelfPiece(m_data.ShelfRevision, slot), out rejection);
        }

        /// <summary>付费刷新货架（“更换商品”），带界面看到的货架版本；扣钻立即显示，新的一批随即显示。返回是否被接受。</summary>
        public bool RefreshShelf(out MergeRejection rejection) =>
            Submit(MergeCommand.RefreshShelf(m_data.ShelfRevision), out rejection);

        /// <summary>详情页入口可响应：有状态，不在换天或气泡确认模态，不在恢复中。</summary>
        private bool CanOpenDetail => CanBrowse && m_session.Status != EMergeSessionStatus.Recovering;

        /// <summary>这种棋子有详情页；道具棋子没有合成链，信息栏和背包都不显示它的详情按钮。</summary>
        public bool HasDetail(int pieceId) =>
            m_session.Rules.Pieces.TryGetValue(pieceId, out var piece) && piece.Kind != PieceKind.Tool;

        /// <summary>从入口打开 <paramref name="pieceId"/> 的详情页（清空返回栈）；入口不可响应或没有详情页时不打开。</summary>
        public void OpenDetail(int pieceId, MergeDetailContext context)
        {
            if (!CanOpenDetail || !HasDetail(pieceId))
                return;

            m_detail.Open(pieceId, context);
            Refresh();
        }

        /// <summary>从订单栏点开订单 <paramref name="orderId"/> 的需求棋子 <paramref name="pieceId"/>；开局教学期间不打开。</summary>
        public void OpenOrderDetail(int orderId, int pieceId)
        {
            if (!CanOpenDetail)
                return;
            if (m_guide?.Opening != null)
            {
                StressGuide();
                return;
            }

            m_guide?.OnOrderOpened(orderId);
            OpenDetail(pieceId, MergeDetailContext.Order);
        }

        /// <summary>信息栏的详情按钮：打开按钮对应的棋子（见 <see cref="MergeBoardViewData.DetailPiece"/>）。</summary>
        public void OpenSelectedDetail()
        {
            if (m_data.DetailPiece != 0)
                OpenDetail(m_data.DetailPiece, MergeDetailContext.InfoBar);
        }

        /// <summary>点链卡：当前这一层换成那颗棋子，不加层。</summary>
        public void ShowDetailPiece(int pieceId)
        {
            if (!m_detail.IsOpen || !m_session.Rules.Pieces.ContainsKey(pieceId))
                return;

            m_detail.Replace(pieceId);
            Refresh();
        }

        /// <summary>点来源发射器：压一层，进入它的详情。</summary>
        public void OpenDetailSource()
        {
            int source = m_detail.IsOpen ? m_detail.SourceEmitter(m_session.Rules, m_detail.Current) : 0;
            if (source == 0)
                return;

            m_detail.Push(source);
            Refresh();
        }

        /// <summary>
        /// 关一层；从栈底关回棋盘、且入口是信息栏或订单时，提示棋盘上来源链全部发射器的可用实例。
        /// </summary>
        public void CloseDetail()
        {
            if (!m_detail.IsOpen)
                return;

            int piece = m_detail.Current;
            if (m_detail.Pop() && m_detail.Context is MergeDetailContext.InfoBar or MergeDetailContext.Order)
            {
                foreach (int emitter in m_detail.SourceEmitters(m_session.Rules, piece))
                    AddHints(emitter);
            }
            Refresh();
        }

        /// <summary>点数量角标只退一层。背包入口由背包在详情关窗后提示，其他入口提示棋盘上的可用实例。</summary>
        public void HintDetailPiece(int pieceId)
        {
            if (!m_detail.IsOpen)
                return;

            bool returned = m_detail.Pop();
            bool fromBag = m_detail.Context == MergeDetailContext.Backpack;
            if (!fromBag)
                AddHints(pieceId);
            Refresh(bagHintPiece: fromBag && returned ? pieceId : 0);
        }

        /// <summary>
        /// 链卡的购买按钮：按这张卡显示的在售格提交买货架棋子（货架版本、格下标）；飞行起点由调用方随这次提交交给表现层。
        /// 被拒时按原因提示并整体重算，<paramref name="rejection"/> 给出原因（界面据此播不可购买音效）；
        /// 被接受时立即显示扣钻；链卡的报价随重算按显示批次逐卡更新，查不到在售时暂留到直购全部落地（见 <see cref="MergePieceDetail.Build"/>）。
        /// 卡不在售时不提交。返回是否被接受。
        /// </summary>
        public bool BuyDetailPiece(int pieceId, out MergeRejection rejection)
        {
            bool accepted = m_detail.Buy(pieceId, (MergeCommand command, out MergeRejection result) => Submit(command, out result),
                out rejection);
            if (rejection != MergeRejection.None)
                Refresh();
            return accepted;
        }

        /// <summary>“前往商城”：关闭全部详情层（不发关闭后的提示），再打开商城。</summary>
        public void GoShop()
        {
            if (!CanOpenPanels || m_data.Detail is not { GoShop: true })
                return;

            m_detail.Clear();
            Refresh();
            m_view.OpenShop();
        }

        /// <summary>把棋盘上这种棋子的可用实例（已经显示出来的）加进待发提示，保持下标升序。</summary>
        private void AddHints(int pieceId)
        {
            var now = m_session.Project();
            foreach (int cell in MergePieceDetail.UsableCells(m_session.Rules, now, pieceId))
            {
                if (m_shown.ShowsLogic(now, cell))
                    m_hints.Add(cell);
            }
            m_hints.Sort();
        }

        /// <summary>点临时奖励仓入口：把仓顶那一件（最后入仓、入口上正显示的，不含还在飞向仓的）领取到棋盘空格。</summary>
        public void ClaimReward()
        {
            var state = m_session.State;
            int depot = state == null ? 0 : state.RewardDepot.Count - m_queue.PendingDepot;
            if (depot > 0)
                Submit(MergeCommand.ClaimReward(state.RewardDepot[depot - 1]));
        }

        /// <summary>正从临时奖励仓取出的各件；界面每帧推进，照着画。</summary>
        public MergeDepotTakes DepotTakes { get; } = new();

        /// <summary>
        /// 界面播放“从临时奖励仓取出”（<paramref name="item"/>）时调用：这件现在起飞。落地时调用一次 <paramref name="landed"/>，
        /// 参数为它是不是道具，界面在其中报告这条表现播完；跳到终态的不调用。
        /// </summary>
        public void TakeFromDepot(MergeEvent item, MergeDepotTakeTimes times, Action<bool> landed)
        {
            bool tool = m_session.Rules.Pieces[item.Piece].Kind == PieceKind.Tool;
            DepotTakes.Launch(item.Target, item.Piece, tool, times, () => landed(tool));
        }

        /// <summary>
        /// 玩家指令的唯一提交入口：可操作（有状态、可提交、无模态，见 <see cref="AcceptsOperation"/>）且涉及的格子都不在播放时，
        /// 清掉快照恢复提示、提交，被拒绝时按原因提示；阿律的对话显示着时，满盘既不提示也不响（策划版 base.js 的 command）。
        /// 被挡下的不算操作，提示保留。返回指令是否被接受。
        /// </summary>
        /// <param name="cells">指令涉及的棋盘格；没有选中（-1）时不提交。</param>
        public bool Photograph(int day, int choice, ScheduleInk ink = null) => ProgressCard == MergeProgressCard.Schedule && CanInteract &&
            Submit(MergeCommand.RecordSchedulePhoto(day, choice, ink));

        public bool ClaimSchedule() => ProgressCard == MergeProgressCard.Schedule && CanInteract &&
            m_session.PendingCount == 0 && Submit(MergeCommand.ClaimDayReward());

        /// <summary>有已经收藏的日程照片、没有未确认的操作时可以打开相册；当天待领取的那张不算收藏。</summary>
        public bool CanOpenAlbum => m_session.PendingCount == 0 && m_session.State is { } state &&
            state.Photos.Count > (MergeGame.HasPendingPhoto(state) ? 1 : 0);

        private bool Submit(MergeCommand command, params int[] cells) => Submit(command, out _, cells);

        /// <inheritdoc cref="Submit(MergeCommand, int[])"/>
        /// <param name="rejection">被拒的原因；接受或没提交时为 None。</param>
        private bool Submit(MergeCommand command, out MergeRejection rejection, params int[] cells)
        {
            rejection = MergeRejection.None;
            if (!AcceptsOperation())
                return false;
            if (m_guide != null && m_guide.Blocks(command))
            {
                StressGuide();
                return false;
            }
            foreach (int cell in cells)
            {
                if (cell < 0 || m_queue.IsLocked(cell))
                    return false;
            }

            ClearNotice();
            if (!TrySubmit(command, out rejection))
            {
                rejection = MergeRejection.None;
                return false;
            }
            ReportRejection(command, rejection);
            // 货架已变化：随即按最新状态整体重算（货架过期时下一帧在空闲时提交商城结算）。
            if (rejection == MergeRejection.ShelfChanged)
                Refresh();
            return rejection == MergeRejection.None;
        }

        /// <summary>告诉玩家为什么不行：提示或弹窗、声音，满盘时让引导接着教；阿律说着话时满盘不提示也不响。</summary>
        private void ReportRejection(MergeCommand command, MergeRejection rejection)
        {
            if (rejection != MergeRejection.BoardFull || !m_view.DialogueShown)
            {
                ShowRejection(rejection);
                CueRejection(command, rejection);
            }
            if (rejection == MergeRejection.BoardFull)
                m_guide?.OnBoardFull();
        }

        /// <summary>开局教学挡下一次操作：把当前这句再提示一遍（同策划版），对话收起或表现播放中也看得到。</summary>
        private void StressGuide() => m_view.ShowTip(m_guide.Line.Text);

        /// <summary>清掉快照恢复提示并立即重新显示：被拒绝的提交不会触发整体重算。</summary>
        private void ClearNotice()
        {
            if (m_notice == null)
                return;

            m_notice = null;
            Refresh();
        }

        /// <summary>
        /// 给玩家一句提示的拒绝原因：充能中、钻石或金币不足、满盘、满包、撤销的原格被占、不能入包、买完体力超过上限、
        /// 应援礼盒领不了的各种原因、货架已售罄、货架已变化（随后的整体重算在 <see cref="Submit(MergeCommand, out MergeRejection, int[])"/> 里）。
        /// 体力不足（只有点击发射器会因它被拒）不提示，改为打开体力不足弹窗；商城结算与自动补位不经这里，被拒也不打开。
        /// 其余拒绝（含拖拽、交付订单、领日奖励的全部拒绝，以及商品不存在、货架未解锁、无需结算）不提示。
        /// </summary>
        private void ShowRejection(MergeRejection rejection)
        {
            if (rejection == MergeRejection.NotEnoughStamina)
            {
                m_view.OpenStaminaPopup();
                return;
            }

            int textId = rejection switch
            {
                MergeRejection.EmitterCharging => TEXT_CHARGING,
                MergeRejection.NotEnoughDiamond => TEXT_NO_DIAMOND,
                MergeRejection.BoardFull => TEXT_BOARD_FULL,
                MergeRejection.BagFull => TEXT_BAG_FULL,
                MergeRejection.NotEnoughGold => TEXT_NO_GOLD,
                MergeRejection.CellOccupied => TEXT_UNDO_OCCUPIED,
                MergeRejection.CannotStore => TEXT_CANNOT_STORE,
                MergeRejection.StaminaCapReached => TEXT_STAMINA_CAP,
                MergeRejection.SoldOut => TEXT_SOLD_OUT,
                MergeRejection.ShelfChanged => TEXT_SHELF_CHANGED,
                _ => MergeAssistView.RejectionText(m_session.Rules, m_session.State, rejection)
            };
            if (textId != 0)
                m_view.ShowTip(textId == MergeAssistView.TEXT_LOCKED
                    ? m_texts.Text(textId, m_session.Rules.Assist.UnlockDay) : m_texts.Text(textId));
        }

        /// <summary>
        /// 拒绝声按原指令与原因一起认，每次被拒的提交一条（提示的去重不影响它）：点击发射器充能中；点击发射器、背包取出、
        /// 临时奖励仓领取满盘；拖入背包满包。其余拒绝（含体力不足、不能入包、其他指令的满盘）不加声音。
        /// </summary>
        private void CueRejection(MergeCommand command, MergeRejection rejection)
        {
            MergeSoundCause? cause = (command.Kind, rejection) switch
            {
                (MergeCommandType.TapEmitter, MergeRejection.EmitterCharging) => MergeSoundCause.ChargingRejected,
                (MergeCommandType.TapEmitter or MergeCommandType.TakeFromBag or MergeCommandType.ClaimReward, MergeRejection.BoardFull) =>
                    MergeSoundCause.BoardFullRejected,
                (MergeCommandType.StoreToBag, MergeRejection.BagFull) => MergeSoundCause.BagFullRejected,
                _ => null
            };
            if (cause != null)
                m_view.Cue(cause.Value, 0);
        }

        /// <summary>这一格的棋子现在能不能拖起来：可拖起，且没有在播放表现；开局教学的目标格是半遮罩也能拿起，往源格拖。</summary>
        public bool CanDrag(int cell) => CanInteract && !m_queue.IsLocked(cell) &&
            (m_guide?.Opening?.To == cell || MergeCellAccess.CanDrag(m_session.Rules, m_session.Project(), cell));

        /// <summary>
        /// 拿起这一格时棋子跟着手指走。开局教学第三步的半遮罩格不跟手：棋子留在原位，只认拖到源格上的手势（策划版 canvas.onpointerup）。
        /// </summary>
        public bool Floats(int cell) => m_shown.States[cell] != CellState.HalfMask;

        /// <summary>
        /// 把 <paramref name="source"/> 拖到 <paramref name="target"/> 现在会合成：可操作，两格都没有在播放表现，且共享核心判定会合成
        /// （半遮罩格可作目标，链顶、气泡目标、遮罩不合成）。拖动中的合成提示与松手提交用同一个判定。
        /// 拖动时每次移动都问，核心判定按目标格记住：逻辑状态换了、逻辑时间走到新的一秒或换了源格才重判；可操作与锁格每次看当前值。
        /// </summary>
        public bool CanMerge(int source, int target)
        {
            if (!CanInteract || AnyLocked(source, target))
                return false;
            // 开局教学期间只有教学的一对会合成，两个方向都算。
            if (m_guide?.Opening is { } pair)
                return (source, target) == pair || (target, source) == pair;

            var key = (m_session.State, m_session.LogicalTime, source);
            if (!key.Equals(m_judgedKey))
            {
                m_judgedKey = key;
                m_judged.Clear();
            }
            if (!m_judged.TryGetValue(target, out bool merges))
                m_judged[target] = merges = Merges(m_session.Project(), source, target);
            return merges;
        }

        private bool AnyLocked(int source, int target) => m_queue.IsLocked(source) || m_queue.IsLocked(target);

        /// <summary>在已投影的状态 <paramref name="now"/> 上判定 <see cref="CanMerge"/>（不含可操作）；吸引一次检查的全部配对共用同一个投影。</summary>
        private bool Merges(IMergeQuery now, int source, int target) => !AnyLocked(source, target) &&
            MergeCellAccess.CanMerge(m_session.Rules, now, source, target);

        /// <summary>
        /// 提交拖拽（移动、合成或交换）；返回是否被接受。目标为 -1、格子在播放或被拒时为假，玩法不变。
        /// 开局教学的一对反向拖时按正向提交；没有拖到别的格子时只是放回，不提示。
        /// </summary>
        public bool Drag(int source, int target)
        {
            if (m_guide?.Opening is { } pair)
            {
                if (target < 0 || target == source)
                    return false;
                if ((target, source) == pair)
                    (source, target) = pair;
            }
            return Submit(MergeCommand.Drag(source, target), source, target);
        }

        public void OnCommitted(IMergeBoardSession session, MergeCommitted commit)
        {
            if (session != m_session)
                return;

            // 本页自己提交的操作才有序号与反馈（GM 等直接经会话提交的没有提交前状态）。
            long operation = m_before == null ? 0 : ++m_operations;
            // 截止秒不晚于这条提交的恢复先报（截止秒当秒的点击或自动补位，恢复声先于这次起飞），再按生效后的状态重新跟踪。
            WatchCharges();
            m_guide?.OnCommitted(commit);
            m_charges.Track(commit.After);
            foreach (var item in commit.Events)
            {
                if (operation != 0 && item.Kind == MergeEventKind.ChargeSkipped)
                    m_view.Cue(MergeSoundCause.ChargeSkipped, operation);
                if (item.Kind == MergeEventKind.AssistStarAdded && commit.Command.Kind == MergeCommandType.DeliverOrder)
                    m_starOrders.Add(commit.Command.A);
            }
            m_assistPopupDue |= MergeAssistPopupView.OpensAfter(m_session.Rules, commit);

            // 两个相同气泡交换时，原格的状态和棋子完全没变。按事件立即撤销旧目标。
            if (PendingBubble != null && Array.Exists(commit.Events, PendingBubble.AffectedBy))
                PendingBubble = null;

            if (commit.Command.Kind == MergeCommandType.Drag)
                // 开局教学合成反着拖时按正向结算，合成结果不在指令的目标格。
                m_shown.Selected = Array.Find(commit.Events, item => item.Kind == MergeEventKind.PiecesMerged) is
                    { Kind: MergeEventKind.PiecesMerged } merged ? merged.Target : commit.Command.B;
            else if (commit.Command.Kind is MergeCommandType.CollectResource or MergeCommandType.Sell
                     or MergeCommandType.Delete or MergeCommandType.StoreToBag or MergeCommandType.PopBubble
                     or MergeCommandType.UseStyler or MergeCommandType.UseMagnet or MergeCommandType.UseButterfly
                     or MergeCommandType.ClaimAssistBox)
                m_shown.Selected = -1;

            var stage = commit.Command.AdvancesDay ? null : m_view.StageOf(commit);
            if (stage == null && m_queue.ShowsAtOnce(commit.Events))
            {
                foreach (var item in commit.Events)
                    m_shown.ShowCells(commit.After, item);
                Refresh();
            }
            else
            {
                // 领取日奖励：整条领取表现播完（换天生效）前整个棋盘不可操作。
                m_shown.Modal |= commit.Command.AdvancesDay;
                // 链卡直购先登记再入队：入队引发的同步重算或落地已按待落地直购暂留报价。
                m_detail.TrackDirectBuy(commit);
                m_queue.Enqueue(commit, operation == 0 ? null : MergeFeedback.Of(m_session.Rules, m_before, commit, operation), stage);
            }
        }

        /// <summary>
        /// 丢掉全部表现任务，界面直接显示最新逻辑状态（含订单栏；奖励弹窗由界面关掉）。
        /// 关闭界面、切后台、快照恢复、读档和清空时调用。应援教学的演出和三句话当场结束、不记；解锁弹窗切后台不关，照旧开着。
        /// </summary>
        public void SkipToLatest()
        {
            PendingBubble = null;
            ReleaseTool();
            if (m_assistGuide is { Playing: true })
                m_assistGuide.Interrupt();
            m_attract.Stop(true);
            // 被推迟的可交付反馈不补播：下一次重算只登记。
            m_ordersRegistered &= !m_queue.DelaysDeliverable && m_queue.PendingGifts() == 0;
            m_queue.Skip();
            DepotTakes.Cut();
            m_detail.SkipToLatest();
            m_shown.Modal = false;
            m_barOrders = null;
        }

        /// <summary>会话通知棋盘已变化（同步状态、待确认数量或提示）：整体重算。提交不发这条，<see cref="OnCommitted"/> 自己重算。</summary>
        public void OnBoardChanged(IMergeBoardSession session)
        {
            if (session != m_session)
                return;

            m_guide?.OnPendingChanged(m_session.PendingCount);
            Refresh();
        }

        public void OnStateRestored(IMergeBoardSession session)
        {
            if (session != m_session)
                return;

            SkipToLatest();
            // 解锁弹窗由界面关掉；重新满足条件时再弹。
            m_assistGuide?.Interrupt();
            // 恢复、读档、清空：之前的观察作废，从恢复后的时间重新开始，已错过的恢复不补。
            m_charges.Stop();
            m_guide?.OnRestored(discarded: m_session.NeedsReplay == true);
            m_shown.Selected = -1;
            // 快照恢复（有分歧）、服务器纠正：详情页关闭、清空返回栈，不发关闭后的提示。
            m_detail.Clear();
            m_hints.Clear();
            m_assistPopupDue = false;
            m_notice = m_session.NeedsReplay is bool replay ? m_texts.Text(replay ? TEXT_RESTORED_REPLAY : TEXT_RESTORED) : null;
            Refresh();
        }

        public void Dispose()
        {
            PendingBubble = null;
            m_attract.Stop(true);
            m_queue.Dispose();
            DepotTakes.Cut();
        }

        private void DescribeSelection(MergeBoardViewData data, IMergeQuery now)
        {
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
                    data.DetailPiece = HasDetail(piece) ? piece : 0;
                    data.Description = state == CellState.Bubble
                        ? m_texts.Text(TEXT_BUBBLE, m_session.Rules.Settings.BubblePopGold)
                        : m_texts.PieceDescription(piece);
                    break;
            }
        }

        private string StatusText() => m_session.Status switch
        {
            EMergeSessionStatus.UpdateRequired => SwitchText(PatchTexts.UPDATE_RELOGIN),
            EMergeSessionStatus.SwitchSettled => SwitchText(PatchTexts.SETTLED_AWAIT_BATCH),
            EMergeSessionStatus.HostUpgradeRequired => m_texts.Text(PatchTexts.UPGRADE_HOST),
            EMergeSessionStatus.VersionUnknown => m_texts.Text(PatchTexts.VERSION_UNKNOWN),
            EMergeSessionStatus.ReconnectRequired => m_texts.Text(PatchTexts.RECONNECT_KEPT, m_session.PendingCount),
            EMergeSessionStatus.OpenFailed => m_texts.Text(TEXT_OPEN_FAILED),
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

        private string SwitchText(int next) =>
            string.Join("\n", Array.ConvertAll(PatchTexts.SwitchLines(m_session, next), text => m_texts.Text(text)));
    }
}
