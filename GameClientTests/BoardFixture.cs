using DGame.SharedGameplay;
using GameLogic;
using Gameplay;
using GameProto;
using Luban;

/// <summary>用例共用的开局时间与正式规则。</summary>
internal static class Fixture
{
    /// <summary>开局逻辑时间（Unix 秒）。只是测试输入，不是玩法配置。</summary>
    public const long OpeningTime = 1_700_000_000;

    private static readonly Lazy<MergeRules> s_formalRules = new(() =>
    {
        // 与服务端、Headless 读取同一份 bin 产物。
        string directory = Path.Combine(AppContext.BaseDirectory, "../../../../GameServer/Configs/Binary");
        return MergeRuleTables.Load(new Tables(file => new ByteBuf(File.ReadAllBytes(Path.Combine(directory, file + ".bytes")))));
    });

    /// <summary>正式规则。用它的用例只断言规则契约，不写死可调数值。</summary>
    public static MergeRules FormalRules => s_formalRules.Value;
}

/// <summary>手势用例共用的按下点和拿起阈值（屏幕像素）。</summary>
internal static class PressPoint
{
    public const float X = 100, Y = 200;
    public const int Threshold = 10;
}

/// <summary>棋盘页的一套被测对象：假会话、假界面和接在它们上面的界面逻辑；构造后已整体显示一次。</summary>
internal sealed class Board
{
    public FakeSession Session { get; }
    public FakeView View { get; } = new();
    public MergeBoardViewLogic Logic { get; }

    /// <param name="details">详情页的生产来源链与说明；默认是 <see cref="ControlledRules.Details"/>。</param>
    /// <param name="saved">登录时核对上次没同步完的操作的结果。</param>
    /// <param name="guide">棋盘引导；默认不启用，只有引导自己的用例打开。</param>
    /// <param name="assistGuide">应援教学；默认不启用，只有它自己的用例打开。</param>
    public Board(MergeRules rules, long openingTime = Fixture.OpeningTime, FakePieceDetails? details = null,
        MergeSavedProgress? saved = null, MergeGuideWatch? guide = null, MergeAssistGuide? assistGuide = null)
    {
        Session = new FakeSession(rules, openingTime) { SavedProgress = saved };
        Logic = new MergeBoardViewLogic(Session, View, new FakeTexts(), details ?? ControlledRules.Details(), guide, assistGuide);
        Session.Logic = Logic;
        Logic.Refresh();
    }

    /// <summary>被接受的自动补位，按提交顺序。</summary>
    public IEnumerable<MergeCommitted> AutoEmits => Session.Committed.Where(commit => commit.Command.Kind == MergeCommandType.AutoEmit);

    /// <summary>
    /// 调用若干次每帧的 <see cref="MergeBoardViewLogic.Tick"/>，每次的帧间隔为 <paramref name="deltaSeconds"/>；
    /// 合成吸引的检查间隔取 <see cref="AttractInterval"/>，开局入场是否空闲取 <see cref="IntroIdle"/>，
    /// 上面有没有弹窗取 <see cref="OverlayOpen"/>。
    /// </summary>
    public void Tick(int times = 1, float deltaSeconds = 0)
    {
        for (int i = 0; i < times; i++)
            Logic.Tick(deltaSeconds, AttractInterval, IntroIdle, OverlayOpen);
    }

    /// <summary>宿主传给界面逻辑的“上面开着弹窗、全屏窗口或开场视频”；默认没有。</summary>
    public bool OverlayOpen { get; set; }

    /// <summary>合成吸引的检查间隔（秒）；默认永远不到点，吸引自己的用例改成受控值。</summary>
    public float AttractInterval { get; set; } = float.PositiveInfinity;

    /// <summary>宿主传给界面逻辑的开局入场是否空闲；默认空闲。</summary>
    public bool IntroIdle { get; set; } = true;

    /// <summary>选中手动发射器再点两次：产出两件（受控规则下用完一层的 2 次，进入充能）。</summary>
    public void ProduceTwice(int emitter)
    {
        Logic.Tap(emitter);
        Logic.Tap(emitter);
        Logic.Tap(emitter);
        Check.Sequence([MergeRejection.None, MergeRejection.None], Session.Submitted.Select(item => item.Rejection),
            "两次产出都被接受");
    }

    /// <summary>假界面显示的格子、顶栏资源、经营日和临时奖励仓与 <paramref name="state"/> 一致。</summary>
    public void AssertShows(IMergeQuery state, string what)
    {
        var data = View.Data;
        for (int cell = 0; cell < state.Cells.Count; cell++)
        {
            Check.Equal(state.Cells[cell], data.Cells[cell].Piece, $"{what}：格 {cell} 的棋子");
            Check.Equal(state.States[cell], data.Cells[cell].State, $"{what}：格 {cell} 的状态");
        }
        Check.Equal(state.Stamina, data.Stamina, $"{what}：体力");
        Check.Equal(state.Gold, data.Gold, $"{what}：金币");
        Check.Equal(state.Diamond, data.Diamond, $"{what}：钻石");
        Check.Equal(state.Day, data.Day, $"{what}：经营日");
        Check.Equal(state.RewardDepot.Count, data.DepotCount, $"{what}：临时奖励仓件数");
        Check.Equal(state.RewardDepot.Count == 0 ? 0 : state.RewardDepot[^1], data.DepotTopPiece, $"{what}：临时奖励仓入口的棋子");
    }

    /// <summary>进度卡的状态与“已完成 / 总数”。</summary>
    public void AssertProgress(MergeProgressCard card, int done, int total, string what)
    {
        var data = View.Data;
        Check.Equal(card, data.ProgressCard, $"{what}：进度卡状态");
        Check.Equal(done, data.ProgressDone, $"{what}：进度卡的已完成数");
        Check.Equal(total, data.ProgressTotal, $"{what}：进度卡的总数");
    }
}

/// <summary>
/// 纯内存会话：包一个 <see cref="MergeGame"/>，逻辑时间、同步状态、需要重放和会话提示都由测试直接设置。
/// 提交通过后直接调用界面逻辑的提交与变化回调（代替真实会话发出的事件）。
/// </summary>
internal sealed class FakeSession(MergeRules rules, long openingTime) : IMergeBoardSession
{
    private long _sequence;

    /// <summary>接收提交与恢复回调的界面逻辑。</summary>
    public MergeBoardViewLogic Logic { get; set; }
    public MergeGame Game { get; private set; } = MergeGame.Create(rules, openingTime);
    /// <summary>每次提交的指令和结果，按提交顺序。</summary>
    public List<(MergeCommand Command, MergeRejection Rejection)> Submitted { get; } = [];
    /// <summary>被接受的提交（指令、事件和生效后的状态），按提交顺序。</summary>
    public List<MergeCommitted> Committed { get; } = [];

    public MergeRules Rules => rules;
    public IMergeQuery State => Game.State;
    public long LogicalTime { get; set; } = openingTime;
    public IMergeQuery Project()
    {
        Projections++;
        return Game.Project(LogicalTime);
    }

    /// <summary>逻辑状态被投影的次数。</summary>
    public int Projections { get; private set; }
    public EMergeSessionStatus Status { get; set; } = EMergeSessionStatus.Ready;
    public ESessionFailure Failure { get; set; }
    public bool CanSubmit { get; set; } = true;
    public bool SkipBubbleConfirmation { get; set; }
    public bool CanRetry { get; set; }
    public int PendingCount { get; set; }
    public bool SyncDelayed { get; set; }
    public bool SwitchPaused { get; set; }
    public bool? NeedsReplay { get; set; }
    public bool DroppedPending { get; set; }
    public MergeSavedProgress? SavedProgress { get; set; }
    public string Notice { get; set; }

    public void Retry()
    {
    }

    public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
    {
        rejection = default;
        if (!CanSubmit)
            return false;

        // 同 GM 离线会话：每次提交清掉会话自己的提示。
        Notice = null;
        var outcome = Game.Submit(command, _sequence + 1, LogicalTime, allowGm: true);
        rejection = outcome.Rejection;
        Submitted.Add((command, rejection));
        if (outcome.Accepted)
        {
            _sequence++;
            var commit = new MergeCommitted(command, outcome.Events, Game.State);
            Committed.Add(commit);
            Logic.OnCommitted(this, commit);
        }
        return true;
    }

    /// <summary>提交一条必须被接受的指令但不通知界面逻辑：逻辑状态已变、界面显示的还是之前的值。返回它的事件。</summary>
    public MergeEvent[] SubmitUnseen(MergeCommand command)
    {
        var outcome = Game.Submit(command, _sequence + 1, LogicalTime, allowGm: true);
        Check.True(outcome.Accepted, $"不通知界面的 {command.Kind} 被接受（实际 {outcome.Rejection}）");
        _sequence++;
        return outcome.Events;
    }

    /// <summary>同 GM 会话读档或成功清档，复用会话和界面，开启新的试玩。</summary>
    public void StartGmRun(MergeGame game)
    {
        SkipBubbleConfirmation = false;
        Restore(game);
    }

    /// <summary>换成另一局（快照恢复、读档），通知界面逻辑。</summary>
    public void Restore(MergeGame game)
    {
        Game = game;
        Logic.OnStateRestored(this);
    }
}

/// <summary>
/// 记录显示参数与提示的假界面。<see cref="Play"/> 默认挂起，由测试决定何时落地、何时完成；
/// <see cref="CompletesAtOnce"/> 为 true 时同步落地并以“未出错”完成，新一天弹窗请求也同步回报完成。
/// </summary>
internal sealed class FakeView : IMergeBoardView
{
    /// <summary>最近一次 Render 或 ShowTimers 收到的显示参数（界面逻辑一直复用同一个实例）。</summary>
    public MergeBoardViewData Data { get; private set; }
    public int Renders { get; private set; }
    public int TimerUpdates { get; private set; }
    public int CompletedAnimations { get; private set; }
    public List<string> Tips { get; } = [];
    /// <summary>每次 Render 收到的“刚变为可交付”订单卡的订单 ID，按收到的顺序累积；用例可清空后再看某一步。</summary>
    public List<int> BecameDeliverable { get; } = [];
    /// <summary>每次 Render 收到的“排到前面”订单卡的订单 ID，按收到的顺序累积；订单栏据此滑回最前。</summary>
    public List<int> ComesForward { get; } = [];
    /// <summary>每次 Render 收到的“交付刚被接受”订单卡的订单 ID，按收到的顺序累积。</summary>
    public List<int> DeliveryAccepted { get; } = [];
    /// <summary>每次 Render 收到的“刚进入订单栏”订单卡的订单 ID，按收到的顺序累积。</summary>
    public List<int> OrdersEntered { get; } = [];
    /// <summary>全部开始过的表现，按开始顺序。</summary>
    public List<FakePlayback> Plays { get; } = [];
    public bool CompletesAtOnce { get; set; }
    /// <summary>同正式界面：合成、交付扣棋子在开始播放的那次调用里就落地（之后回弹、飞向订单卡），其余仍挂起。</summary>
    public bool LandsOnStart { get; set; }
    /// <summary>每次 Render 收到的背包提示棋子（没有提示的不记），按收到的顺序累积。</summary>
    public List<int> BagHints { get; } = [];

    public IEnumerable<FakePlayback> Pending => Plays.Where(play => !play.Completed);

    public void Render(MergeBoardViewData data)
    {
        Data = data;
        Renders++;
        OrdersEntered.AddRange(data.Orders.Where(order => order.Entering).Select(order => order.OrderId));
        if (data.BagHintPiece != 0)
            BagHints.Add(data.BagHintPiece);
        BecameDeliverable.AddRange(data.Orders.Where(order => order.BecameDeliverable).Select(order => order.OrderId));
        ComesForward.AddRange(data.Orders.Where(order => order.ComesForward).Select(order => order.OrderId));
        DeliveryAccepted.AddRange(data.Orders.Where(order => order.DeliveryAccepted).Select(order => order.OrderId));
    }

    public void ShowTimers(MergeBoardViewData data)
    {
        Data = data;
        TimerUpdates++;
    }

    public void Play(MergeEvent item, MergeCommand command, Action land, Action<bool> complete, CancellationToken token)
    {
        var play = new FakePlayback(item, command, land, complete);
        Plays.Add(play);
        if (CompletesAtOnce)
        {
            play.Land();
            play.Complete();
        }
        else if (LandsOnStart && item.Kind is MergeEventKind.PiecesMerged or MergeEventKind.PieceDelivered)
            play.Land();
    }

    /// <summary>给出的整段表现，由用例设置；默认没有。</summary>
    public IMergeStage? Stage { get; set; }

    public IMergeStage StageOf(MergeCommitted commit) => Stage;

    /// <summary>收到的起飞与合成反馈，按收到的顺序；每条带收到时已开始的表现条数（反馈先于它那条表现）。</summary>
    public List<(MergeFeedback Feedback, int PlaysBefore)> Feedbacks { get; } = [];

    /// <summary>收到的落地反馈（<see cref="MergeFeedbackKind.Land"/>），按收到的顺序；每条带收到时落点在显示里的棋子。</summary>
    public List<(MergeFeedback Feedback, int ShownPiece)> Landings { get; } = [];

    public void Feedback(MergeFeedback feedback)
    {
        if (feedback.Kind == MergeFeedbackKind.Land)
            Landings.Add((feedback, Data.Cells[feedback.Cell].Piece));
        else
            Feedbacks.Add((feedback, Plays.Count));
    }

    /// <summary>
    /// 收到的声音意图（拒绝、自然恢复、跳过充能），按收到的顺序；每条带收到时已收到的提示条数、体力弹窗次数与已开始的表现条数，
    /// 用来核对它与原提示、弹窗和同一次操作的起飞之间的先后。
    /// </summary>
    public List<FakeCue> Cues { get; } = [];

    public void Cue(MergeSoundCause cause, long operation) =>
        Cues.Add(new FakeCue(cause, operation, Tips.Count, StaminaPopups, Plays.Count, Feedbacks.Count));

    /// <summary>全部收到过的新一天弹窗请求，按请求顺序。</summary>
    public List<FakeNewDay> NewDays { get; } = [];

    /// <summary>还没回报完成的新一天弹窗请求。</summary>
    public IEnumerable<FakeNewDay> PendingNewDays => NewDays.Where(request => !request.Completed);

    public void PlayNewDay(int oldDay, int newDay, Action complete, CancellationToken token)
    {
        var request = new FakeNewDay(oldDay, newDay, complete);
        NewDays.Add(request);
        if (CompletesAtOnce)
            request.Complete();
    }

    /// <summary>收到的“全部完成”收尾：经营日，与收到时棋盘是否已经可以操作。</summary>
    public List<(int Day, bool Interactable)> Finales { get; } = [];

    public void ShowFinale(int finishedDay) => Finales.Add((finishedDay, Data.CanInteract));

    /// <summary>逐条完成挂起的表现与新一天弹窗请求（完成可能开始新的表现或请求），直到没有挂起的。</summary>
    public void CompleteAll()
    {
        while (true)
        {
            if (Pending.FirstOrDefault() is { } play)
                play.Complete();
            else if (PendingNewDays.FirstOrDefault() is { } request)
                request.Complete();
            else
                return;
        }
    }

    public void CompleteAnimations() => CompletedAnimations++;

    public void ShowTip(string text) => Tips.Add(text);

    /// <summary>阿律的对话正显示着，由用例设置。</summary>
    public bool DialogueShown { get; set; }

    /// <summary>收到“打开体力不足弹窗”的次数。</summary>
    public int StaminaPopups { get; private set; }

    public void OpenStaminaPopup() => StaminaPopups++;

    /// <summary>收到“打开商城”的次数。</summary>
    public int ShopOpens { get; private set; }

    public void OpenShop() => ShopOpens++;

    /// <summary>收到“打开进度弹窗”的次数。</summary>
    public int ProgressPopups { get; private set; }

    public void OpenProgressPopup() => ProgressPopups++;

    /// <summary>收到“打开应援弹窗”的次数。</summary>
    public int AssistPopups { get; private set; }

    public void OpenAssistPopup() => AssistPopups++;
    public int SchedulesOpened { get; private set; }
    public void OpenSchedule() => SchedulesOpened++;

    /// <summary>被要求播放合成吸引的一对（小格下标，大格下标），按收到的顺序。</summary>
    public List<(int First, int Second)> Attracts { get; } = [];

    /// <summary>收到“停止合成吸引”的次数。</summary>
    public int AttractStops { get; private set; }

    public void PlayAttract(int first, int second) => Attracts.Add((first, second));

    public void StopAttract(bool immediate) => AttractStops++;
}

/// <summary>交给假界面的一条表现：测试手动落地、完成。</summary>
internal sealed class FakePlayback(MergeEvent item, MergeCommand command, Action land, Action<bool> complete)
{
    public MergeEvent Event => item;
    /// <summary>产生这条事件的指令。</summary>
    public MergeCommand Command => command;
    public bool Completed { get; private set; }

    public void Land() => land();

    public void Complete(bool faulted = false)
    {
        Completed = true;
        complete(faulted);
    }
}

/// <summary>假界面收到的一条声音意图，带收到时已有的提示条数、体力弹窗次数、表现条数与起飞合成反馈条数。</summary>
internal readonly record struct FakeCue(MergeSoundCause Cause, long Operation, int TipsBefore, int PopupsBefore,
    int PlaysBefore, int FeedbacksBefore);

/// <summary>交给假界面的一次新一天弹窗请求：测试手动回报完成。</summary>
internal sealed class FakeNewDay(int oldDay, int newDay, Action complete)
{
    public int OldDay => oldDay;
    public int NewDay => newDay;
    public bool Completed { get; private set; }

    public void Complete()
    {
        Completed = true;
        complete();
    }
}

/// <summary>可断言的确定文本：文本 ID 与参数拼接，棋子名称与说明带棋子 ID。</summary>
internal sealed class FakeTexts : IMergeBoardTexts
{
    public string Text(int id, params object[] args) => args.Length == 0 ? $"#{id}" : $"#{id}({string.Join(",", args)})";

    public string PieceName(int pieceId) => $"name{pieceId}";

    public string PieceDescription(int pieceId) => $"desc{pieceId}";
}

/// <summary>详情页配置的假实现：生产来源链与详情说明按棋子 ID 查字典，没填的是 0 与空。</summary>
internal sealed class FakePieceDetails : IMergePieceDetailConfig
{
    public Dictionary<int, int> SourceChains { get; } = [];
    public Dictionary<int, string> Texts { get; } = [];

    public int SourceChainId(int pieceId) => SourceChains.GetValueOrDefault(pieceId);

    public string DetailText(int pieceId) => Texts.GetValueOrDefault(pieceId);
}
