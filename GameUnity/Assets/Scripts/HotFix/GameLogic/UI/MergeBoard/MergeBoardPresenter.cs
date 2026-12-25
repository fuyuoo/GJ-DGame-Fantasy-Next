using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的表现播放：<see cref="IMergeBoardView.Play"/> 与 <see cref="IMergeBoardView.CompleteAnimations"/> 的实现。
    /// 奖励飞行、飞行、合成回弹（结果在目标格当帧落地）、产物飞入（发射弧线与合成额外掉落，见 <see cref="MergeBoardFlight"/>）、遮罩翻开帧动画、处置缩小、气泡破裂、订单卡完成、换天奖励弹窗、发射器产物落地光环与回弹；记住订单卡完成时各奖励图标的位置（订单奖励从那里飞出）；
    /// 奖励棋子快到临时奖励仓时让仓入口显示“将到”；等待补间；
    /// 飞行图标取自窗口给出的图标缓存（与格子棋子图标共用）。
    /// 飞行层 <c>m_tfFly</c>、奖励飞行层 <c>m_tfRewardFly</c> 与它下面的飞行模板、顶栏资源落点 <c>m_tfEnergyImg</c>、<c>m_tfCoinImg</c>、
    /// <c>m_tfDiamondImg</c> 和背包按钮 <c>m_btnBag</c> 由窗口从生成字段给出，格子取自棋盘格，订单卡与临时奖励仓入口取自订单栏。
    /// 领取日奖励时（spec #167 Q6、Q9）：奖励弹窗点下领取即放行，日奖励第 i 条收益从弹窗第 i 个奖励图标处起飞、多等 0.4i 秒，
    /// 奖励飞行层在弹窗关闭前画在弹窗与压暗之上。买体力的体力从体力不足弹窗或商城随提交给出的起飞点飞出（见 <see cref="BuyStamina"/>）；
    /// 买货架棋子从商城被点格子的图标克隆一份飞向来源的固定视口点（见 <see cref="BuyShelfPiece"/>），
    /// 详情页直购从链卡图标飞向临时奖励仓入口（见 <see cref="BuyDetailPiece"/>）。
    /// </summary>
    internal sealed class MergeBoardPresenter
    {
        private const float DEPOT_CLAIM_FLY_SECONDS = 0.5f;
        private const float FLY_SIZE = 110f;
        private const float BUBBLE_POP_SECONDS = 0.2f;
        private const float DISPOSE_SECONDS = 0.15f;
        private const float ORDER_FLY_SECONDS = 0.35f;
        private const string DIARY_HEART = "StarDiary_Heart";

        // 奖励飞行：来源 RewardAnimationRuntime / RewardAnimationConstants 的默认编排（spec #167 Q4），
        // 长度按来源 1 世界单位 = MergeDesign.SOURCE_WORLD_UNIT（106.87）设计像素预先换算（E6）。纯表现常量，不进配置。
        private const string REWARD_FLY_NAME = "MergeRewardFly";
        private const int REWARD_FLY_MAX_ICONS = 4;
        private const float REWARD_FLY_STAGGER = 0.08f;
        private const float REWARD_FLY_POP_SECONDS = 0.22f;
        private const float REWARD_FLY_HOLD_SECONDS = 0.1f;
        private const float REWARD_FLY_SECONDS = 0.5f;
        private const float REWARD_FLY_ARC_RISE = 85.5f;
        private const float REWARD_FLY_END_SCALE = 0.75f;
        private const float REWARD_FLY_PIECE_SCALE = 0.7f;
        private const float REWARD_FLY_FPS = 60f;
        private const float REWARD_FLY_TILT = 28f;
        private const float REWARD_FLY_TILT_JITTER = 8f;
        // 弧线中点：散开点到落点的 0.45 处再上拱 REWARD_FLY_ARC_RISE（来源 Lerp(popPos, targetPos, 0.45f) + up × 0.8）。
        private const float REWARD_FLY_ARC_AT = 0.45f;
        // 散开（来源 GetFlyIconSpreadOffset，括号里是来源世界单位）。单枚：x ±26.7（±0.25），y 21.4–58.8（0.2–0.55）。
        private const float REWARD_SPREAD_SINGLE_X = 26.7f;
        private const float REWARD_SPREAD_SINGLE_Y_MIN = 21.4f;
        private const float REWARD_SPREAD_SINGLE_Y_MAX = 58.8f;
        // 多枚：x 按序号居中排开，间距 48.1（0.45）、扰动 ±12.8（±0.12）；y 37.4（0.35）起每枚高 44.9（0.42）、扰动 −8.5–12.8（−0.08–0.12）。
        private const float REWARD_SPREAD_STEP_X = 48.1f;
        private const float REWARD_SPREAD_JITTER_X = 12.8f;
        private const float REWARD_SPREAD_BASE_Y = 37.4f;
        private const float REWARD_SPREAD_STEP_Y = 44.9f;
        private const float REWARD_SPREAD_JITTER_Y_MIN = -8.5f;
        private const float REWARD_SPREAD_JITTER_Y_MAX = 12.8f;
        // 日奖励第 i 条收益额外等 0.4i 秒起飞（来源 RewardAnimationRuntime 逐条奖励的间隔）。
        private const float CLAIM_REWARD_INTERVAL = 0.4f;
        // 奖励棋子第一枚到达临时奖励仓前 0.2 秒让仓入口显示“将到”（来源 RewardAnimationRuntime.cs:1092 的
        // InsertCallback(seq.Duration() - 0.2f, approachingDestination) → RewardDepot_Logic.ShowIncoming）。
        private const float DEPOT_INCOMING_LEAD = 0.2f;
        // 买体力的飞行音效（来源运行态日志）：每枚体力图标起飞、到达各一次。
        private const int SOUND_STAMINA_LAUNCH = 1100038;
        private const int SOUND_STAMINA_ARRIVE = 1100092;
        // 来源：奖励弹窗点「领取」放行日奖励时的音效（spec #216）。
        private const int SOUND_DAY_RELEASE = 1100061;
        // 买货架棋子的飞行（来源 ShopViewAdapter.cs:66-82、:163-250）：克隆图标放大到 1.2（0.12 秒，OutQuad）→ 停 0.2 秒 →
        // 0.45 秒内移到固定视口点 (0.04, 0.85) 并缩到 0.3（InOutQuad）；落地时播到账音效。
        private static readonly Vector2 SHELF_FLY_VIEWPORT_TARGET = new(0.04f, 0.85f);
        private const float SHELF_FLY_POP_SCALE = 1.2f;
        private const float SHELF_FLY_POP_SECONDS = 0.12f;
        private const float SHELF_FLY_HOLD_SECONDS = 0.2f;
        private const float SHELF_FLY_SECONDS = 0.45f;
        private const float SHELF_FLY_END_SCALE = 0.3f;
        private const int SOUND_SHELF_ARRIVE = 1100039;

        /// <summary>奖励图标起飞、到达时各播的音效；<c>default</c>（两者为 0）不播。</summary>
        private readonly struct FlySounds
        {
            public readonly int Launch;
            public readonly int Arrive;

            public FlySounds(int launch, int arrive)
            {
                Launch = launch;
                Arrive = arrive;
            }
        }

        /// <summary>没有来源格的一组收益（一张订单或一次领日奖励）的起飞点与已收到的条数。</summary>
        private sealed class RewardOrigins
        {
            public readonly IReadOnlyList<Vector3> Points;
            public int Next;

            public RewardOrigins(IReadOnlyList<Vector3> points) => Points = points;
        }

        private readonly GameObject m_host;
        private readonly Transform m_tfFly;
        private readonly Transform m_tfRewardFly;
        // 奖励飞行层自己的画布：平时随棋盘页排序，领取日奖励时临时排到奖励弹窗之上。
        private readonly Canvas m_rewardFlyCanvas;
        private readonly IReadOnlyDictionary<RewardType, GameObject> m_rewardFlyTemplates;
        private readonly GameObject m_goRewardFlyPiece;
        private readonly IReadOnlyDictionary<RewardType, Transform> m_flyTargets;
        private readonly MergeBoardGrid m_grid;
        private readonly MergeOrderBar m_orderBar;
        private readonly Transform m_tfBag;
        private readonly IMergeBoardSession m_session;
        private readonly List<Tween> m_playing = new();
        private readonly MergeIconCache m_icons;
        private readonly Action<Action> m_landDiaryOrder;
        // 订单完成时（卡片收起前）订单卡各奖励图标的位置，按订单 ID：卡片消失后，订单奖励还要从这里飞出。跳到终态时清空。
        private readonly Dictionary<int, RewardOrigins> m_orderOrigins = new();
        // 领取时冻结的奖励弹窗各奖励图标位置（按日奖励配置顺序）。
        private RewardOrigins m_claimOrigins = new(Array.Empty<Vector3>());
        public void SetScheduleOrigins(Vector3[] points) => m_claimOrigins = new RewardOrigins(points);
        /// <summary>交付得到的应援星（加星事件）从这张订单（ID）的卡上飞到礼盒，到达时结束；窗口创建后给出。</summary>
        public Func<int, MergeEvent, CancellationToken, UniTask> FlyStar { get; set; }
        /// <summary>从临时奖励仓取出的道具棋子飞到这一格；窗口创建后给出。</summary>
        public Action<int> ToolClaimed { get; set; }
        // 买体力的起飞点，按提交顺序排队：体力不足弹窗（收起前的前景闪电主图）或商城（被点商品格的图标）提交前排入，
        // 被拒或被挡下时撤回；被接受的每条买体力指令播体力收益时取走队头。
        private readonly List<Vector3> m_staminaOrigins = new();
        // 买货架棋子的起飞图标（奖励飞行层里的位置与大小），同样按提交顺序排队：商城点货架格或详情页点链卡购买提交前排入，
        // 被拒或被挡下时撤回。ToDepot：详情页直购，落点是临时奖励仓入口（商城购买落在固定视口点）。
        private readonly List<(Vector3 Position, Vector2 Size, bool ToDepot)> m_shelfOrigins = new();
        // 把奖励飞行层排到弹窗或商城之上、还没播完的表现条数（买体力、买货架棋子、领取日奖励）：最后一条播完才回到随棋盘页排序。
        private int m_flightsAbove;

        /// <param name="host">棋盘页窗口根节点；补间绑定在它上面，窗口销毁时一起回收。</param>
        /// <param name="flyLayer">飞行层：产物、交付棋子、临时奖励仓领取的飞行图标画在棋盘上面。</param>
        /// <param name="rewardFlyLayer">奖励飞行层：只放奖励飞行（资源正收益与奖励入仓），带一个不单独排序的画布。</param>
        /// <param name="rewardFlyTemplates">资源奖励的飞行模板（序列帧），按资源类型。</param>
        /// <param name="pieceRewardFlyTemplate">奖励棋子的飞行模板。</param>
        /// <param name="flyTargets">顶栏体力、金币、钻石图标：资源的飞行落点。</param>
        /// <param name="bag">背包按钮：从背包交付的棋子从这里飞出。</param>
        /// <param name="session">取刚完成的经营日的日奖励，奖励弹窗展示。</param>
        /// <param name="icons">棋盘页的图标缓存，飞行图标从这里取。</param>
        public MergeBoardPresenter(GameObject host, Transform flyLayer, Transform rewardFlyLayer,
            IReadOnlyDictionary<RewardType, GameObject> rewardFlyTemplates, GameObject pieceRewardFlyTemplate,
            IReadOnlyDictionary<RewardType, Transform> flyTargets, MergeBoardGrid grid, MergeOrderBar orderBar, Transform bag,
            IMergeBoardSession session, MergeIconCache icons, Action<Action> landDiaryOrder)
        {
            m_icons = icons;
            m_host = host;
            m_tfFly = flyLayer;
            m_tfRewardFly = rewardFlyLayer;
            m_rewardFlyCanvas = rewardFlyLayer.GetComponent<Canvas>();
            m_rewardFlyTemplates = rewardFlyTemplates;
            m_goRewardFlyPiece = pieceRewardFlyTemplate;
            m_flyTargets = flyTargets;
            m_grid = grid;
            m_orderBar = orderBar;
            m_tfBag = bag;
            m_session = session;
            m_landDiaryOrder = landDiaryOrder;
        }

        /// <summary>
        /// 提交一次买体力，起飞点（世界坐标）绑定到这次提交：提交前排入队尾，没被接受时撤回。
        /// 被接受的指令播体力收益时按提交顺序取走起飞点；没有起飞点的买体力（不经弹窗或商城提交）直接落地、不飞。
        /// </summary>
        /// <param name="submit">经界面逻辑提交，返回是否被接受。</param>
        public bool BuyStamina(Vector3 origin, Func<bool> submit) => SubmitWithOrigin(m_staminaOrigins, origin, submit);

        /// <summary>
        /// 提交一次买货架棋子，被点格子的图标（位置与大小）绑定到这次提交，规则同 <see cref="BuyStamina"/>：
        /// 被接受的指令播棋子入仓时按提交顺序取走，从这里克隆一份图标起飞。
        /// </summary>
        public bool BuyShelfPiece(RectTransform icon, Func<bool> submit) => SubmitShelfPiece(icon, false, submit);

        /// <summary>
        /// 详情页链卡直购（同样是买货架棋子指令）：链卡图标绑定到这次提交，规则同 <see cref="BuyShelfPiece"/>，
        /// 落点换成临时奖励仓入口（来源 UI_ItemDetail 飞向棋盘页临时奖励仓的领取锚点）。
        /// </summary>
        public bool BuyDetailPiece(RectTransform icon, Func<bool> submit) => SubmitShelfPiece(icon, true, submit);

        private bool SubmitShelfPiece(RectTransform icon, bool toDepot, Func<bool> submit)
        {
            float scale = icon.lossyScale.x / m_tfRewardFly.lossyScale.x;
            return SubmitWithOrigin(m_shelfOrigins, (icon.TransformPoint(icon.rect.center), icon.rect.size * scale, toDepot),
                submit);
        }

        // 起飞点在提交前排入队尾（提交内就可能开始播表现），没被接受时撤回。
        private static bool SubmitWithOrigin<T>(List<T> origins, T origin, Func<bool> submit)
        {
            origins.Add(origin);
            bool accepted = submit();
            if (!accepted)
                origins.RemoveAt(origins.Count - 1);
            return accepted;
        }

        /// <inheritdoc cref="IMergeBoardView.Play"/>
        public async UniTask Play(MergeEvent item, MergeCommand command, Action land, CancellationToken token)
        {
            if (command.Kind == MergeCommandType.BuyStamina)
            {
                await PlayBuyStamina(item, land, token);
                return;
            }
            if (command.Kind == MergeCommandType.BuyShelfPiece)
            {
                await PlayBuyShelfPiece(item, land, token);
                return;
            }

            // 没有来源格的收益（订单奖励、日奖励的资源收益与奖励入仓）按收到的顺序编号，与订单卡或弹窗上的奖励项一一对应：
            // 共享核心对每条奖励按配置顺序各发一个事件（MergeGame.Grant），数量为 0 的资源也占序号、不飞。
            var origins = item.Source < 0 && item.Kind is MergeEventKind.ResourceChanged or MergeEventKind.RewardStored
                ? OriginsOf(command)
                : null;
            int rewardIndex = origins != null ? origins.Next++ : -1;
            Vector3? rewardStart = rewardIndex >= 0 && rewardIndex < origins.Points.Count ? origins.Points[rewardIndex] : null;
            float delay = command.AdvancesDay ? Mathf.Max(rewardIndex, 0) * CLAIM_REWARD_INTERVAL : 0f;
            switch (item.Kind)
            {
                case MergeEventKind.PieceDelivered:
                {
                    // 棋子从格子里的可见位置（交换后可能仍在收拢）或背包按钮飞向订单卡；格子在起飞时就空出来，只剩飞行的这一枚。
                    var from = item.Source >= 0 ? m_grid.Cell(item.Source).Item.position : m_tfBag.position;
                    land();
                    var card = m_orderBar.CardOf(item.OrderId);
                    if (card != null)
                        await Fly(MergeIcons.Piece(item.Piece), from, card, ORDER_FLY_SECONDS, token);
                    break;
                }
                case MergeEventKind.OrderDelivered:
                {
                    // 订单卡弹一下再缩小消失，落地后从栏里移走，后面的卡片补位。收起前记下卡上各奖励图标的位置，奖励从那里飞出。
                    var card = m_orderBar.CardOf(item.OrderId);
                    // 卡片不在栏里时没有完成动画，奖励也不飞：不留着以前同 ID 订单的位置。
                    m_orderOrigins.Remove(item.OrderId);
                    if (card == null)
                        break;
                    m_orderOrigins[item.OrderId] = new RewardOrigins(m_orderBar.RewardIconsOf(item.OrderId));
                    var lens = m_orderBar.DiaryLens;
                    if (lens == null)
                    {
                        await Wait(MergeOrderBar.Complete(card));
                        break;
                    }

                    Vector3 from = card.TransformPoint(new Vector3(-66f, 18f));
                    await UniTask.WhenAll(Wait(MergeOrderBar.Complete(card)), FlyDiaryHeart(from, lens, token));
                    if (!token.IsCancellationRequested)
                    {
                        m_landDiaryOrder(land);
                        m_orderBar.PlayDiaryHit();
                    }
                    break;
                }
                case MergeEventKind.AssistStarAdded when command.Kind == MergeCommandType.DeliverOrder:
                    await FlyStar(command.A, item, token);
                    break;
                case MergeEventKind.DayAdvanced or MergeEventKind.AllDaysCompleted:
                {
                    // 日程日的日奖励在日程窗口的结算里领，不再弹奖励弹窗。
                    if (m_session.Rules.Schedules.ContainsKey(item.FinishedDay))
                    {
                        MergeSounds.PlayUI(SOUND_DAY_RELEASE);
                        land();
                        break;
                    }
                    // 奖励弹窗展示刚完成那一天的日奖励。点领取即放行（land）：记下各奖励图标的位置、奖励飞行层排到弹窗之上，
                    // 队列在同一次调用里起播日奖励收益与经营日遮罩，与弹窗收起同时进行。弹窗关闭即这条表现播完
                    // （没点领取就被关掉时队列视为放行加播完），换天在整条领取表现播完后才生效。取消时由 CompleteAnimations 关掉弹窗。
                    m_claimOrigins = new RewardOrigins(Array.Empty<Vector3>());
                    var closed = new UniTaskCompletionSource();
                    bool raised = false;
                    GameModule.UIModule.ShowWindow<MergeRewardPopupUI>(new MergeRewardPopupData
                    {
                        Day = item.FinishedDay, Rewards = m_session.Rules.Days[item.FinishedDay - 1].Rewards,
                        Claimed = origins =>
                        {
                            MergeSounds.PlayUI(SOUND_DAY_RELEASE);
                            m_claimOrigins = new RewardOrigins(origins);
                            // 弹窗没有子画布：排在它后面一位即画在弹窗与压暗之上。
                            raised = RaiseRewardFlyTo(GameModule.UIModule.GetWindow<MergeRewardPopupUI>().SortingOrder + 1);
                            land();
                        },
                        Closed = () => closed.TrySetResult()
                    });
                    using (token.Register(() => closed.TrySetResult()))
                        await closed.Task;
                    // 弹窗已关：奖励飞行层回到随棋盘页排序，没飞完的图标照常飞。
                    LowerRewardFly(raised);
                    break;
                }
                case MergeEventKind.ResourceChanged when item.Amount > 0 && item.Source < 0 && rewardStart is Vector3 start:
                    await FlyReward(m_rewardFlyTemplates[item.ResourceType], null, item.Amount, start,
                        m_flyTargets[item.ResourceType], delay, land, null, token);
                    break;
                case MergeEventKind.RewardStored when item.Source < 0 && rewardStart is Vector3 start:
                    await FlyReward(m_goRewardFlyPiece, MergeIcons.Piece(item.Piece), item.Amount, start, m_orderBar.Depot,
                        delay, land, m_orderBar.ShowDepotIncoming, token);
                    break;
                case MergeEventKind.PiecesMerged:
                    // 来源 BoardPresentation 合成完成：任务开始当帧落地（源格清空、目标格显示结果），目标格回弹，
                    // 回弹播完才继续这条指令的其余事件；光晕与爆发到时自己收起，不延长锁格。
                    land();
                    if (!token.IsCancellationRequested)
                        await WaitLinked(m_grid.Cell(item.Target).PlayMergeRebound());
                    break;
                case MergeEventKind.CellStateChanged when m_grid.Cell(item.Target).Mask.gameObject.activeSelf:
                    // 来源 PlayMaskUnlockAnimations：遮罩解开先落地（遮罩隐藏、下面的棋子露出），再在格子上播一次桌布翻开帧动画，
                    // 播完这条表现才结束。跳到终态时由 CompleteAnimations 停下。
                    land();
                    await m_grid.Cell(item.Target).PlayMaskUnlockAsync();
                    break;
                case MergeEventKind.ResourceChanged when item.Amount > 0 && item.Source >= 0:
                    await FlyReward(m_rewardFlyTemplates[item.ResourceType], null, item.Amount,
                        m_grid.Cell(item.Source).rectTransform.position, m_flyTargets[item.ResourceType], 0f, land, null, token);
                    break;
                case MergeEventKind.RewardStored when item.Source >= 0:
                    await FlyReward(m_goRewardFlyPiece, MergeIcons.Piece(item.Piece), item.Amount,
                        m_grid.Cell(item.Source).rectTransform.position, m_orderBar.Depot, 0f, land,
                        m_orderBar.ShowDepotIncoming, token);
                    break;
                case MergeEventKind.PieceSpawned when item.Source >= 0:
                {
                    // 发射器产出（点击发射器、自动补位）沿弧线飞到落点，合成后掉落直线飞入；回中即落地、这条表现播完，
                    // 发射器产物再在落点播光环和普通落地回弹，不锁格、不挡下一枚。GM 生成的没有来源格，直接出现。
                    if (token.IsCancellationRequested)
                        break;
                    bool emitter = command.Kind is MergeCommandType.TapEmitter or MergeCommandType.AutoEmit;
                    var cell = m_grid.Cell(item.Target);
                    await WaitLinked(cell.FlyIn(m_grid.Cell(item.Source).rectTransform.position, emitter,
                        m_icons.Get(MergeIcons.Piece(item.Piece)), item.IsBubble, (RectTransform)m_tfFly));
                    if (token.IsCancellationRequested)
                        break;
                    land();
                    if (emitter)
                        cell.PlayEmitterLanded();
                    break;
                }
                case MergeEventKind.RewardClaimed:
                    await Fly(MergeIcons.Piece(item.Piece), m_orderBar.Depot.position,
                        m_grid.Cell(item.Target).rectTransform, DEPOT_CLAIM_FLY_SECONDS, token);
                    if (!token.IsCancellationRequested && m_session.Rules.Pieces[item.Piece].Kind == PieceKind.Tool)
                        ToolClaimed(item.Target);
                    break;
                case MergeEventKind.PieceDisposed:
                {
                    // 出售、删除：棋子缩小消失；出售的金币随后从这一格飞到顶栏，落地入账。
                    var disposed = m_grid.Cell(item.Source).Item;
                    DOTween.Kill(disposed);
                    await Wait(disposed.DOScale(0f, DISPOSE_SECONDS).SetEase(Ease.InBack));
                    if (!token.IsCancellationRequested)
                        land();
                    disposed.localScale = Vector3.one;
                    break;
                }
                case MergeEventKind.BubbleReleased:
                case MergeEventKind.BubblePopped:
                {
                    // 气泡破掉后才露出里面的棋子（释放）或清空格子（戳破，金币随后从这一格飞到顶栏）。
                    var bubble = m_grid.Cell(item.Target).Bubble;
                    DOTween.Kill(bubble);
                    await Wait(bubble.DOScale(1.3f, BUBBLE_POP_SECONDS).SetEase(Ease.OutQuad));
                    if (!token.IsCancellationRequested)
                        land();
                    bubble.localScale = Vector3.one;
                    break;
                }
            }
        }

        /// <summary>
        /// 没有来源格的收益从哪组位置飞出：订单奖励从完成时订单卡上的各奖励图标，日奖励从领取时冻结的弹窗各奖励图标；
        /// 卡片不在栏里、没点领取（位置为空）时没有位置，直接落地。其他指令没有。
        /// </summary>
        private RewardOrigins OriginsOf(MergeCommand command) => command.Kind switch
        {
            MergeCommandType.DeliverOrder => m_orderOrigins.TryGetValue(command.A, out var order) ? order : null,
            MergeCommandType.ClaimDayReward => m_claimOrigins,
            _ => null
        };

        /// <summary>
        /// 买体力（来源 UI_Energy_Recharge_Logic 与 ShopViewAdapter）：扣钻不延迟；体力从这次提交带的起飞点按奖励飞行编排飞向顶栏体力图标，
        /// 每枚起飞播 1100038、到达播 1100092。体力不足弹窗（正在收起）或商城还开着时，奖励飞行层排到它和排在商城之上的顶栏之上；
        /// 商城里连买时几条同时在飞，最后一条飞完才回到随棋盘页排序。
        /// </summary>
        private async UniTask PlayBuyStamina(MergeEvent item, Action land, CancellationToken token)
        {
            if (item.Kind != MergeEventKind.ResourceChanged || item.Amount <= 0 || m_staminaOrigins.Count == 0)
                return;

            var start = m_staminaOrigins[0];
            m_staminaOrigins.RemoveAt(0);
            bool above = RaiseRewardFly();
            try
            {
                await FlyReward(m_rewardFlyTemplates[item.ResourceType], null, item.Amount, start,
                    m_flyTargets[item.ResourceType], 0f, land, null, token,
                    new FlySounds(SOUND_STAMINA_LAUNCH, SOUND_STAMINA_ARRIVE));
            }
            finally
            {
                LowerRewardFly(above);
            }
        }

        /// <summary>
        /// 买货架棋子（来源 ShopViewAdapter）：扣钻不延迟；棋子入仓时从这次提交带的格子图标克隆一份，照来源时序飞到固定视口点
        /// (0.04, 0.85)（临时奖励仓入口被商城底图盖住，来源同样不飞向入口），落地时仓角标加一并播到账音效。
        /// 详情页直购（来源 UI_ItemDetail，时序相同）从链卡图标起飞，落点是临时奖励仓入口。
        /// 商城或详情页开着时奖励飞行层排到最上面那个窗口（及排在商城之上的顶栏）之上。没有起飞图标（不经界面提交）时直接落地、不飞。
        /// </summary>
        private async UniTask PlayBuyShelfPiece(MergeEvent item, Action land, CancellationToken token)
        {
            if (item.Kind != MergeEventKind.RewardStored || m_shelfOrigins.Count == 0 || token.IsCancellationRequested)
                return;

            var (from, size, toDepot) = m_shelfOrigins[0];
            m_shelfOrigins.RemoveAt(0);
            var rect = CreateFlyingIcon(m_tfRewardFly, MergeIcons.Piece(item.Piece), size, from);
            bool above = RaiseRewardFly();
            try
            {
                Vector3 target;
                if (toDepot)
                {
                    // 仓空时入口以空仓外观先出现、就位，飞向它的栈顶图标。
                    m_orderBar.ShowDepotIncoming();
                    target = m_orderBar.Depot.position;
                }
                else
                {
                    var screen = Vector2.Scale(SHELF_FLY_VIEWPORT_TARGET, new Vector2(Screen.width, Screen.height));
                    RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)m_tfRewardFly, screen,
                        m_rewardFlyCanvas.rootCanvas.worldCamera, out target);
                }
                var sequence = DOTween.Sequence().SetTarget(rect)
                    .Append(rect.DOScale(SHELF_FLY_POP_SCALE, SHELF_FLY_POP_SECONDS).SetEase(Ease.OutQuad))
                    .AppendInterval(SHELF_FLY_HOLD_SECONDS)
                    .Append(rect.DOMove(target, SHELF_FLY_SECONDS).SetEase(Ease.InOutQuad))
                    .Join(rect.DOScale(SHELF_FLY_END_SCALE, SHELF_FLY_SECONDS).SetEase(Ease.InOutQuad));
                using (token.Register(() => sequence.Kill()))
                    await Wait(sequence);
                if (token.IsCancellationRequested)
                    return;
                land();
                PlaySound(SOUND_SHELF_ARRIVE);
            }
            finally
            {
                UnityEngine.Object.Destroy(rect.gameObject);
                LowerRewardFly(above);
            }
        }

        /// <summary>
        /// 体力不足弹窗（正在收起）、商城或详情页开着时，奖励飞行层排到其中最上面那个和排在商城之上的顶栏之上；返回是否排上去了。
        /// </summary>
        private bool RaiseRewardFly()
        {
            UIWindow cover = null;
            foreach (UIWindow window in new UIWindow[]
                     {
                         GameModule.UIModule.GetWindow<MergeStaminaPopupUI>(), GameModule.UIModule.GetWindow<MergeShopUI>(),
                         GameModule.UIModule.GetWindow<MergePieceDetailUI>()
                     })
            {
                if (window != null && (cover == null || window.SortingOrder > cover.SortingOrder))
                    cover = window;
            }
            // 排在它后面两位：越过排在商城之上一位的顶栏。
            return cover != null && RaiseRewardFlyTo(cover.SortingOrder + 2);
        }

        /// <summary>奖励飞行层排到 <paramref name="sortingOrder"/>，计入正在排上去的条数；总是返回 true。</summary>
        private bool RaiseRewardFlyTo(int sortingOrder)
        {
            m_flightsAbove++;
            m_rewardFlyCanvas.overrideSorting = true;
            m_rewardFlyCanvas.sortingOrder = sortingOrder;
            return true;
        }

        /// <summary>排上去的那条播完：最后一条播完才回到随棋盘页排序。</summary>
        private void LowerRewardFly(bool above)
        {
            if (above && --m_flightsAbove == 0)
                m_rewardFlyCanvas.overrideSorting = false;
        }

        /// <summary>
        /// 奖励飞行（来源 RewardAnimationRuntime）：这条收益等 <paramref name="delay"/> 秒后飞 clamp(数量, 1, 4) 枚图标，
        /// 第一枚到达时落地兑现，最后一枚到达时播完。第一枚到达前 0.2 秒调 <paramref name="approaching"/>（奖励棋子让临时奖励仓显示“将到”）。
        /// 资源图标是 <paramref name="template"/> 的序列帧；奖励棋子用棋子模板，图标取 <paramref name="pieceIcon"/>。
        /// 取消时全部图标立即销毁、不再落地；图标无论播完、取消还是出错都会销毁。
        /// <paramref name="sounds"/> 的起飞、到达音效不为 0 时每枚图标沿弧线起飞、到达时各播一次。
        /// </summary>
        private async UniTask FlyReward(GameObject template, string pieceIcon, int amount, Vector3 from, Transform target,
            float delay, Action land, Action approaching, CancellationToken token, FlySounds sounds = default)
        {
            if (token.IsCancellationRequested)
                return;

            // 在奖励飞行层的本地坐标（来源 1080 宽设计坐标）里算散开点与弧线。
            var start = m_tfRewardFly.InverseTransformPoint(from);
            var end = m_tfRewardFly.InverseTransformPoint(target.position);
            start.z = end.z = 0f;
            var sprite = pieceIcon == null ? null : m_icons.Get(pieceIcon);
            int count = Mathf.Clamp(amount, 1, REWARD_FLY_MAX_ICONS);
            bool landed = false;
            void Arrived()
            {
                if (landed)
                    return;
                landed = true;
                land();
            }

            var icons = new UniTask[count];
            for (int k = 0; k < count; k++)
                icons[k] = FlyRewardIcon(template, sprite, k, count, start, end, delay, k == 0 ? approaching : null, Arrived,
                    token, sounds);
            await UniTask.WhenAll(icons);
        }

        /// <summary>
        /// 一枚奖励图标：等 <paramref name="delay"/> 加错峰 0.08k 秒后 0.22 秒弹出到散开点（OutBack，棋子同时从起始倾斜回正，资源保持倾斜），
        /// 停 0.1 + 0.08k 秒，沿上拱的 CatmullRom 弧线 0.5 秒飞到落点（InCubic）并缩到 0.75 倍（InQuad）；到达前 0.2 秒调
        /// <paramref name="approaching"/>（可为空），到达时调 <paramref name="arrived"/>。
        /// </summary>
        private async UniTask FlyRewardIcon(GameObject template, Sprite pieceSprite, int index, int count, Vector3 start,
            Vector3 end, float delay, Action approaching, Action arrived, CancellationToken token, FlySounds sounds)
        {
            var flying = UnityEngine.Object.Instantiate(template, m_tfRewardFly, false);
            try
            {
                flying.name = REWARD_FLY_NAME;
                var rect = (RectTransform)flying.transform;
                rect.localPosition = start;
                rect.localScale = Vector3.zero;
                float tilt = (index % 2 == 0 ? -1f : 1f) *
                             (REWARD_FLY_TILT + UnityEngine.Random.Range(-REWARD_FLY_TILT_JITTER, REWARD_FLY_TILT_JITTER));
                rect.localRotation = Quaternion.Euler(0f, 0f, tilt);
                bool piece = pieceSprite != null;
                if (piece)
                    flying.GetComponent<Image>().sprite = pieceSprite;
                flying.SetActive(true);
                if (!piece)
                    flying.GetComponent<SpriteAnim>().Play(REWARD_FLY_FPS);

                float scale = piece ? REWARD_FLY_PIECE_SCALE : 1f;
                float stagger = index * REWARD_FLY_STAGGER;
                var pop = start + SpreadOffset(index, count);
                var arc = Vector3.Lerp(pop, end, REWARD_FLY_ARC_AT) + Vector3.up * REWARD_FLY_ARC_RISE;
                var sequence = DOTween.Sequence().SetTarget(rect)
                    .AppendInterval(delay + stagger)
                    .Append(rect.DOScale(scale, REWARD_FLY_POP_SECONDS).SetEase(Ease.OutBack))
                    .Join(rect.DOLocalMove(pop, REWARD_FLY_POP_SECONDS).SetEase(Ease.OutBack));
                if (piece)
                    sequence.Join(rect.DOLocalRotate(Vector3.zero, REWARD_FLY_POP_SECONDS).SetEase(Ease.OutBack));
                sequence.AppendInterval(REWARD_FLY_HOLD_SECONDS + stagger);
                sequence.AppendCallback(() => PlaySound(sounds.Launch));
                sequence.Append(rect.DOLocalPath(new[] { pop, arc, end }, REWARD_FLY_SECONDS, PathType.CatmullRom).SetEase(Ease.InCubic))
                    .Join(rect.DOScale(scale * REWARD_FLY_END_SCALE, REWARD_FLY_SECONDS).SetEase(Ease.InQuad));
                if (approaching != null)
                    sequence.InsertCallback(Mathf.Max(0f, sequence.Duration() - DEPOT_INCOMING_LEAD), () =>
                    {
                        if (!token.IsCancellationRequested)
                            approaching();
                    });
                using (token.Register(() => sequence.Kill()))
                    await Wait(sequence);
                if (token.IsCancellationRequested)
                    return;
                arrived();
                PlaySound(sounds.Arrive);
            }
            finally
            {
                UnityEngine.Object.Destroy(flying);
            }
        }

        private static void PlaySound(int soundId)
        {
            if (soundId != 0)
                MergeSounds.Play(soundId, DGame.AudioType.Sound);
        }

        /// <summary>来源 GetFlyIconSpreadOffset：单枚在起点上方随机散开，多枚按序号横向排开、越往后越高，叠加轻微随机扰动。</summary>
        private static Vector3 SpreadOffset(int index, int count)
        {
            if (count <= 1)
                return new Vector3(UnityEngine.Random.Range(-REWARD_SPREAD_SINGLE_X, REWARD_SPREAD_SINGLE_X),
                    UnityEngine.Random.Range(REWARD_SPREAD_SINGLE_Y_MIN, REWARD_SPREAD_SINGLE_Y_MAX), 0f);
            return new Vector3(
                (index - (count - 1) * 0.5f) * REWARD_SPREAD_STEP_X +
                UnityEngine.Random.Range(-REWARD_SPREAD_JITTER_X, REWARD_SPREAD_JITTER_X),
                REWARD_SPREAD_BASE_Y + index * REWARD_SPREAD_STEP_Y +
                UnityEngine.Random.Range(REWARD_SPREAD_JITTER_Y_MIN, REWARD_SPREAD_JITTER_Y_MAX), 0f);
        }

        /// <summary>
        /// 图标从一处飞到另一处：从临时奖励仓领取的棋子飞向落点格，交付的棋子飞向订单卡。
        /// 取消后停止飞行；飞行对象无论播完、取消还是出错都会销毁。
        /// </summary>
        private async UniTask Fly(string icon, Vector3 from, Transform target, float seconds, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return;

            var rect = CreateFlyingIcon(m_tfFly, icon, Vector2.one * FLY_SIZE, from);
            try
            {
                var tween = rect.DOMove(target.position, seconds).SetEase(Ease.InOutQuad);
                using (token.Register(() => tween.Kill()))
                    await Wait(tween);
            }
            finally
            {
                UnityEngine.Object.Destroy(rect.gameObject);
            }
        }

        private async UniTask FlyDiaryHeart(Vector3 from, RectTransform lens, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return;

            var start = m_tfFly.InverseTransformPoint(from);
            var heart = CreateFlyingIcon(m_tfFly, DIARY_HEART, new Vector2(104f, 91f), from);
            var trail = CreateFlyingIcon(m_tfFly, DIARY_HEART, new Vector2(42f, 37f), from);
            var trailImage = trail.GetComponent<Image>();
            heart.name = "StarDiaryHeartFlight";
            trail.name = "StarDiaryHeartTrail";
            var heartImage = heart.GetComponent<Image>();
            float progress = 0;

            Vector3 Arc(float t, Vector3 end) =>
                Vector3.LerpUnclamped(start, end, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 175f);

            var tween = DOTween.To(() => progress, t =>
                {
                    progress = t;
                    var end = m_tfFly.InverseTransformPoint(lens.position);
                    heart.localPosition = Arc(t, end);
                    heart.localScale = Vector3.one * (.68f + .42f * Mathf.Sin(t * Mathf.PI));
                    heartImage.color = new Color(1, 1, 1, Mathf.Clamp01((1 - t) * 12f));
                    float trailTime = Mathf.Max(0, t - .17f);
                    trail.localPosition = Arc(trailTime, end);
                    trailImage.color = new Color(1, .73f, .9f, Mathf.Sin(t * Mathf.PI) * .68f);
                }, 1, .47f)
                .SetEase(Ease.InOutSine).SetTarget(heart);
            try
            {
                using (token.Register(() => tween.Kill()))
                    await Wait(tween);
            }
            finally
            {
                UnityEngine.Object.Destroy(heart.gameObject);
                UnityEngine.Object.Destroy(trail.gameObject);
            }
        }

        /// <summary>
        /// 临时飞行图标（名字固定为 <see cref="REWARD_FLY_NAME"/>，测试按名字找它）：挂到 <paramref name="parent"/> 下，
        /// 世界坐标 <paramref name="position"/>、尺寸 <paramref name="size"/>，图标取自图标缓存，不挡点击。调用方负责销毁。
        /// </summary>
        private RectTransform CreateFlyingIcon(Transform parent, string icon, Vector2 size, Vector3 position)
        {
            var rect = (RectTransform)new GameObject(REWARD_FLY_NAME, typeof(RectTransform), typeof(Image)).transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = size;
            rect.position = position;
            var image = rect.GetComponent<Image>();
            image.sprite = m_icons.Get(icon);
            image.raycastTarget = false;
            return rect;
        }

        /// <summary>等本窗口起的补间：绑定到窗口，窗口销毁时一起回收；其余见 <see cref="WaitLinked"/>。</summary>
        private UniTask Wait(Tween tween) => WaitLinked(tween.SetLink(m_host));

        /// <summary>
        /// 等已绑定宿主的补间结束或被杀掉，不改它的宿主（格子的回弹、飞入随格子销毁而被杀）。跳到终态时由
        /// <see cref="CompleteAnimations"/> 直接完成。补间原有的被杀回调（如格子回弹复位缩放）照常执行。
        /// </summary>
        private UniTask WaitLinked(Tween tween)
        {
            var finished = new UniTaskCompletionSource();
            m_playing.Add(tween);
            var killed = tween.onKill;
            tween.OnKill(() =>
            {
                killed?.Invoke();
                m_playing.Remove(tween);
                finished.TrySetResult();
            });
            return finished.Task;
        }

        /// <inheritdoc cref="IMergeBoardView.CompleteAnimations"/>
        public void CompleteAnimations()
        {
            foreach (var tween in m_playing.ToArray())
                tween.Kill(complete: true);
            m_orderBar.CompleteAnimations();
            m_grid.StopCellEffects();
            m_orderOrigins.Clear();
            m_claimOrigins = new RewardOrigins(Array.Empty<Vector3>());
            m_staminaOrigins.Clear();
            m_shelfOrigins.Clear();
            // 没播完的换天表现被丢掉：奖励弹窗不再留着（关窗时换天表现结束，奖励飞行层回到随棋盘页排序）。
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
        }
    }
}
