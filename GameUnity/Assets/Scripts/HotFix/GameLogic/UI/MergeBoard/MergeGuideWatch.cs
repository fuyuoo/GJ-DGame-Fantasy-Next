using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>棋盘引导用到的配置，由宿主从棋盘引导配置表取出；字段含义同表。</summary>
    internal sealed class MergeGuideParameters
    {
        /// <summary>开局三步依次合成的棋子，固定三个；最后一个是衣物收纳盒，第 2 天还用到。</summary>
        public IReadOnlyList<int> OpeningPieceIds;
        /// <summary>首单要合的帽子。</summary>
        public IReadOnlyList<int> HatPieceIds;
        /// <summary>手提衣箱。</summary>
        public int SuitcaseId;
        /// <summary>双层衣箱。</summary>
        public int DoubleSuitcaseId;
        /// <summary>双层衣箱产出的第一个包袋，同链的订单算包袋订单。</summary>
        public int FirstBagId;
        /// <summary>依次合成化妆包的刷子，固定三个。</summary>
        public IReadOnlyList<int> BrushPieceIds;
        /// <summary>化妆包，它能产出的链的订单算化妆品订单。</summary>
        public int MakeupPouchId;
        /// <summary>首单提示停留的秒数。</summary>
        public float FirstOrderTipSeconds;
        /// <summary>新包袋提示停留的秒数。</summary>
        public float NewBagTipSeconds;
        /// <summary>棋盘满后停手多少秒教用背包。</summary>
        public float BoardFullIdleSeconds;
        /// <summary>两种手指提示的最后开放日（经营日）。</summary>
        public int HandLastDay;
        /// <summary>发射器手指当天第 N 次出现前等多少秒，按顺序循环。</summary>
        public IReadOnlyList<float> EmitterHandWaitSeconds;
        /// <summary>停手多少秒后手指指向临时奖励仓。</summary>
        public float DepotHandIdleSeconds;
        /// <summary>道具说明累计显示多少秒后进入示范。</summary>
        public float ToolNoticeSeconds;
        /// <summary>道具示范累计显示多少秒后算教完。</summary>
        public float ToolDemoSeconds;
        /// <summary>磁铁示范的理想直线格距。</summary>
        public float MagnetDemoDistance;
        /// <summary>造型机示范选落点：能补上缺的整件时加的分、产出总价值每 1 点加的分、直线格距加分的上限。</summary>
        public int StylerDemoReadyWeight, StylerDemoValueWeight;
        public float StylerDemoDistanceCap;
    }

    /// <summary>
    /// 棋盘引导（spec #570「内容」）：按棋盘状态判断现在该说哪一句，不按固定步骤推进，玩家自己先做了某步就直接到下一句。
    /// 两种手指提示由 <see cref="MergeGuideHand"/> 判断，加在当前这句上，没有话说时单独成一句；问棋盘的事在 <see cref="MergeGuideQuery"/>，
    /// 做过的事的记录与撤回在 <see cref="MergeGuideHistory"/>，三种道具棋子的教学在 <see cref="MergeToolGuide"/>。
    /// 这里只判断“该说什么”和开局限制；现在能不能显示（表现、弹窗、入场）由界面逻辑判断，怎么摆、有没有被收起归画面部件。
    /// 目标在订单栏里时只输出目标，什么时候把它滑进视野见 <see cref="MergeGuideRail"/>。
    /// 新增一条内容：写一个返回 <see cref="MergeGuideLine"/> 或空的方法，按优先级接进 <see cref="Choose"/>。
    /// </summary>
    internal sealed class MergeGuideWatch
    {
        private const int TEXT_SCHEDULE_LEAD = 51000487;
        private const int TEXT_SCHEDULE_PHOTO = 51000488;
        private const int TEXT_SCHEDULE_CLAIM = 51000489;
        private const int TEXT_NEW_BAG_LEAD = 51000490;
        private const int TEXT_NEW_BAG = 51000491;
        private const int TEXT_MAKEUP_ORDER_LEAD = 51000492;
        private const int TEXT_MAKEUP_ORDER = 51000493;
        private const int TEXT_BRUSH_MASKED = 51000499;
        private const int TEXT_BRUSH_BAG_LEAD = 51000500;
        private const int TEXT_BRUSH_BAG = 51000501;
        private const int TEXT_BRUSH_BURIED_LEAD = 51000502;
        private const int TEXT_BRUSH_BURIED = 51000503;
        private const int TEXT_BRUSH_MORE_LEAD = 51000504;
        private const int TEXT_BRUSH_MORE = 51000505;
        private const int TEXT_BRUSH_DEPOT_LEAD = 51000506;
        private const int TEXT_BRUSH_DEPOT = 51000507;
        private const int TEXT_POUCH_LEAD = 51000508;
        private const int TEXT_POUCH_SELECT = 51000509;
        private const int TEXT_POUCH_TAP = 51000510;
        private const int TEXT_DELIVER_LEAD = 51000511;
        private const int TEXT_DELIVER = 51000512;
        private const int TEXT_FULL_LEAD = 51000513;
        private const int TEXT_FULL = 51000514;
        private const int TEXT_FIRST_ORDER_LEAD = 51000515;
        private const int TEXT_FIRST_ORDER = 51000516;
        private const int TEXT_HAT_LEAD = 51000517;
        private const int TEXT_HAT = 51000518;
        private const int TEXT_HAT_MASKED = 51000519;
        private const int TEXT_SUITCASE_LEAD = 51000520;
        private const int TEXT_SUITCASE_SELECT = 51000521;
        private const int TEXT_SUITCASE_TAP = 51000522;
        private const int TEXT_DOUBLE_LEAD = 51000523;
        private const int TEXT_DOUBLE = 51000524;
        private const int TEXT_UPGRADE_LEAD = 51000525;
        private const int TEXT_UPGRADE = 51000526;
        private const int TEXT_BOX_LEAD = 51000527;
        private const int TEXT_BOX = 51000528;
        private const int TEXT_DEPOT_LEAD = 51000529;
        private const int TEXT_DEPOT_TOP = 51000530;
        private const int TEXT_DEPOT_BURIED = 51000531;
        // 底部信息栏的短句（策划版 board.js bottom）。
        private const int NOTE_DEFAULT = 51000534;
        private const int NOTE_SCHEDULE = 51000535;
        private const int NOTE_DEPOT = 51000536;
        private const int NOTE_FULL = 51000537;
        private const int NOTE_NEW_BAG = 51000538;
        private const int NOTE_BRUSH_PAIR = 51000539;
        private const int NOTE_POUCH = 51000540;
        // 选中着棋子时换成的说明。
        private const int NOTE_READY = 51000541;
        private const int NOTE_UPGRADE = 51000542;
        // 开局三步的对白，顺序同 MergeGuideParameters.OpeningPieceIds。
        private static readonly (int Lead, int Text)[] s_openingTexts =
            { (51000481, 51000482), (51000483, 51000484), (51000485, 51000486) };
        // 合刷子的对白，顺序同 MergeGuideParameters.BrushPieceIds。
        private static readonly (int Lead, int Text)[] s_brushTexts =
            { (51000494, 51000495), (51000496, 51000497), (51000498, 51000497) };

        private const int FIRST_DAY = 1;
        private const int SECOND_DAY = 2;
        private const int MAKEUP_DAY = 4;

        private readonly MergeGuideParameters m_parameters;
        private readonly IMergeBoardTexts m_texts;
        private readonly MergeGuideHistory m_history;
        private readonly MergeGuideHand m_hand;
        private readonly MergeToolGuide m_tools;
        // 上一次判断的输入，时限到了按它重新判断；没有棋盘状态时为空。
        private IMergeQuery m_now, m_state;
        private MergeRules m_rules;
        private MergeBoardViewData m_data;
        // 按上面的输入问棋盘。
        private MergeGuideQuery m_query;
        private readonly TimedTip m_firstOrder = new();
        // 交第一单时选中的格子，没有为 -1；策划版交付时取消选中，这里保留，所以不算玩家又去选了别的。
        private int m_firstOrderSelected;
        private readonly TimedTip m_newBag = new();
        // 新包袋的落点，提示在时才有意义。
        private int m_newBagCell;
        // 现在这句教的是合两台手提衣箱时，那一对。
        private (int From, int To)? m_upgrade;
        // 玩家停手多久了（秒）：按下、操作生效都从头计，表现播放时照常走（策划版 hintTime）。
        private float m_rest;
        // 交付的表现还在播，这期间不计停手，发射器手指从头等（策划版 locked）。
        private bool m_delivering;
        // 最近一次因棋盘满被拒绝的经营日，没有为 0：当天之后每次满盘都不用再等停手（策划版 stat().full）。
        private int m_fullRejectedDay;
        // 现在这句是教用背包；它一直显示着，按下、再点别处都不收回，被弹窗等挡住后重新等停手（策划版 focusPlan.bag）。
        private bool m_fullSaid, m_fullHeld;
        // 不算手指提示时该说的一句；以及最近一次给出 Line 时的那一句。
        private MergeGuideLine m_said, m_handOn;
        // 玩家按着或拖着。
        private bool m_touching;
        private bool m_enabled = true;

        public MergeGuideWatch(MergeGuideParameters parameters, MergeGuideRecords records, IMergeBoardTexts texts)
        {
            m_parameters = parameters;
            Records = records;
            m_texts = texts;
            m_history = new MergeGuideHistory(records);
            m_hand = new MergeGuideHand(parameters, records);
            m_tools = new MergeToolGuide(parameters, records, texts);
        }

        /// <summary>这个账号的本机记录。</summary>
        public MergeGuideRecords Records { get; }

        /// <summary>GM 开关：关着时什么都不说、也不限制，做过的事照样记下，手上有的和已经开始教的道具算教完。切换立即生效。</summary>
        public bool Enabled
        {
            get => m_enabled;
            set
            {
                if (m_enabled == value)
                    return;
                m_enabled = value;
                if (!value)
                    m_tools.MarkStarted();
                Rejudge();
            }
        }

        /// <summary>按最新状态该说的一句，含手指提示；没有时为空。不管现在能不能显示。</summary>
        public MergeGuideLine Line { get; private set; }

        /// <summary>
        /// 开局教学的一对（从 From 拖到 To），不为空时棋盘只接受这一对的合成。
        /// 只看棋盘状态，与对话是否显示、是否被收起、表现是否在播无关。
        /// </summary>
        public (int From, int To)? Opening { get; private set; }

        /// <summary>合成吸引播的话只播这一对：开局教学的，或第 2 天要合的两台手提衣箱；为空时引导不指定。</summary>
        public (int From, int To)? AttractPair => Opening ?? m_upgrade;

        /// <summary>对白显示时合成吸引照样播：只有教合两台手提衣箱这一句（策划版 emitterPair）。</summary>
        public bool AttractsWhileTalking => m_upgrade != null;

        /// <summary>临时奖励仓手指该出现了，只差合成吸引让开：两者轮流，不同时动（策划版 depotHintHand 的 pull）。</summary>
        public bool DepotHandDue => m_hand.DepotDue(m_rest, m_touching);

        /// <summary>今天还给手指提示；关掉引导、过了最后开放日或没有棋盘状态时都没有。</summary>
        private bool HandsOpen => m_enabled && m_now != null && m_now.Day <= m_parameters.HandLastDay;

        /// <summary>要每帧告知订单栏的现状：还给手指提示，或正说着去临时奖励仓取道具（不限经营日，入口露出才计时）。</summary>
        public bool NeedsOrderBar => HandsOpen ||
            m_said is { Tool: not 0 } line && line.Focus[0].Kind == MergeGuideTargetKind.Depot;

        /// <summary>棋盘状态、订单栏或选中变了，重新判断。</summary>
        /// <param name="now">结算到当前逻辑时间的状态。</param>
        /// <param name="state">会话当前的逻辑状态，随指令整个换掉；没换就是棋盘没变，不重新找道具示范的目标。</param>
        /// <param name="data">按这个状态填好的显示参数。</param>
        public void Judge(IMergeQuery now, IMergeQuery state, MergeRules rules, MergeBoardViewData data)
        {
            m_now = now;
            m_state = state;
            m_rules = rules;
            m_data = data;
            m_query = new MergeGuideQuery(now, rules, data.Selected);
            Opening = m_upgrade = null;
            m_fullSaid = false;
            if (!m_enabled)
                m_tools.MarkHeld(m_query);
            m_said = m_enabled ? Choose() : null;
            m_hand.Judge(m_query, data, HandsOpen, m_said);
            Point();
        }

        /// <summary>没有棋盘状态：什么都不说，也不限制。</summary>
        public void Clear()
        {
            m_now = null;
            Opening = m_upgrade = null;
            m_said = null;
            m_hand.Clear();
            OnHidden();
        }

        /// <summary>棋盘页被盖住或切到后台，之后不再有每帧调用：停手和手指的等待都从头计。</summary>
        public void OnHidden()
        {
            m_rest = 0;
            m_hand.RestartEmitterWait();
            if (m_fullHeld)
            {
                m_fullHeld = false;
                Rejudge();
            }
            Point();
        }

        /// <summary>换成另一局（快照恢复、读档、清空）：之前的操作引出的提示作废，换上的状态不记任何事。</summary>
        /// <param name="discarded">没同步完的操作被丢弃了，它们记下的事一并撤回。</param>
        public void OnRestored(bool discarded)
        {
            m_firstOrder.End();
            m_newBag.End();
            m_rest = 0;
            m_hand.RestartEmitterWait();
            m_fullRejectedDay = 0;
            m_fullHeld = false;
            m_history.OnRestored(discarded);
        }

        /// <summary>GM 重看：忘掉这个账号的引导记录并重新判断，不改棋盘。引导关着时手上的道具仍算教完，打开后不补教。</summary>
        public void Replay()
        {
            m_history.Clear();
            m_hand.RestartEmitterWait();
            Rejudge();
        }

        /// <summary>正在教道具（<see cref="Line"/>）时玩家拿着一件道具，换成的一句；不该说时为空。</summary>
        public MergeGuideLine Follow(MergeToolAim aim) => m_tools.Follow(m_query, Line, aim);

        /// <summary>玩家点了信息栏的“跳过”：正在教的这种道具算教完，别的照旧。现在没在教道具时无效。</summary>
        public void SkipTool()
        {
            if (m_said is not { Tool: not 0 })
                return;
            m_tools.Skip();
            Rejudge();
        }

        /// <summary>
        /// 会话里还有 <paramref name="pending"/> 条提交没确认。确认按提交的先后来，更早的都已确认，它们记下的事之后不再撤回。
        /// </summary>
        public void OnPendingChanged(int pending) => m_history.OnPendingChanged(pending);

        /// <summary>一条提交生效了：记下玩家做过的事，引出有时限的提示。</summary>
        public void OnCommitted(MergeCommitted commit)
        {
            m_history.OnCommitted();
            m_rest = 0;
            m_delivering |= commit.Command.Kind == MergeCommandType.DeliverOrder;
            var after = commit.After;
            // 组合里的每一件都算用过。
            foreach (var item in commit.Events)
            {
                if (item.Kind is MergeEventKind.ToolUsed or MergeEventKind.SecondToolUsed &&
                    MergeToolGuide.TaughtBy(m_rules.Tools, item.Piece) is { } taught)
                    m_history.Mark(taught);
            }
            switch (commit.Command.Kind)
            {
                case MergeCommandType.DeliverOrder:
                    if (after.Day == FIRST_DAY && after.OrderDone.Count(done => done) == 1)
                    {
                        m_firstOrder.Start(m_parameters.FirstOrderTipSeconds);
                        m_firstOrderSelected = m_data.Selected;
                    }
                    break;
                case MergeCommandType.StoreToBag:
                    m_history.Mark(MergeGuideFact.UsedBag);
                    break;
                case MergeCommandType.TapEmitter:
                    int emitter = after.Cells[commit.Command.A];
                    if (emitter == m_parameters.DoubleSuitcaseId)
                        m_history.Mark(MergeGuideFact.UsedDoubleSuitcase);
                    else if (emitter == m_parameters.MakeupPouchId)
                        m_history.Mark(MergeGuideFact.UsedMakeupPouch);
                    foreach (var item in commit.Events)
                    {
                        if (item.Kind != MergeEventKind.PieceSpawned || item.Piece != m_parameters.FirstBagId ||
                            Records.Has(MergeGuideFact.MadeFirstBag))
                            continue;
                        m_history.Mark(MergeGuideFact.MadeFirstBag);
                        m_newBagCell = item.Target;
                        m_newBag.Start(m_parameters.NewBagTipSeconds);
                    }
                    break;
            }
        }

        /// <summary>
        /// 玩家从订单栏点开了这张订单的详情；正教着看化妆品订单、点的又是那张订单时算看过（策划版 panels.js submitOrder）。
        /// </summary>
        public void OnOrderOpened(int orderId)
        {
            if (m_said?.OrderToOpen == orderId)
                Records.Mark(MergeGuideFact.SawMakeupOrder);
        }

        /// <summary>一次操作因棋盘满被拒绝。</summary>
        public void OnBoardFull()
        {
            m_fullRejectedDay = m_now.Day;
            Rejudge();
        }

        /// <summary>玩家按下：立刻藏起手指，重新计停手；新包袋落地后按下，它的提示就结束。</summary>
        public void OnPressed()
        {
            m_rest = 0;
            m_touching = true;
            Point();
            if (m_newBag.Landed)
                m_newBag.End();
            else if (!m_firstOrder.Active)
                return;
            Rejudge();
        }

        /// <summary>玩家点了任意一台发射器（选中或生产）：发射器手指重新计时。</summary>
        public void OnEmitterTapped()
        {
            m_hand.RestartEmitterWait();
            Point();
        }

        /// <summary>画面上手指真的出现了。发射器手指这才算一次；同一次出现重复告知只算一次，别的手指不算。</summary>
        public void OnHandShown() => m_hand.OnShown();

        /// <summary>每帧推进有时限的提示、停手计时和手指的等待。</summary>
        /// <param name="settled">表现已播完。</param>
        /// <param name="clear">棋盘可操作，没有弹窗、详情页等挡住引导的东西；不管表现有没有播完。</param>
        /// <param name="touching">玩家按着或拖着。</param>
        /// <param name="railSliding">订单栏在滑动，两种手指都让开。</param>
        /// <param name="depotVisible">临时奖励仓入口完整可见。</param>
        public void Tick(float deltaSeconds, bool settled, bool clear, bool touching, bool railSliding, bool depotVisible)
        {
            bool released = m_touching && !touching;
            m_touching = touching;
            m_hand.SetOrderBar(railSliding, depotVisible);
            m_delivering &= !settled;
            if (m_now == null)
                return;

            float before = m_rest;
            m_rest = clear && !touching && !m_delivering ? m_rest + deltaSeconds : 0;
            bool due = before < m_parameters.BoardFullIdleSeconds && m_rest >= m_parameters.BoardFullIdleSeconds;
            due |= released && m_firstOrder.Active;
            due |= m_firstOrder.Advance(deltaSeconds, settled);
            due |= m_newBag.Advance(deltaSeconds, settled);
            due |= m_fullHeld && !clear;
            m_fullHeld &= clear;
            // 道具教学只算真的显示着的时间；目标在订单栏里时，栏停稳、入口完整露出才有高亮。
            if (settled && clear && !touching && m_said is { Tool: not 0 } &&
                (m_said.Focus[0].Kind != MergeGuideTargetKind.Depot || !railSliding && depotVisible))
                due |= m_tools.Advance(deltaSeconds);
            if (due)
                Rejudge();
            m_fullHeld = clear && m_fullSaid;

            // 操作普通棋子（按下、表现播放）只是暂时看不见，等待照常走；被弹窗等挡住、交付时才从头等。
            if (!clear || m_delivering)
                m_hand.RestartEmitterWait();
            else
                m_hand.Advance(deltaSeconds);
            Point();
        }

        /// <summary>合成吸引是否在播；和临时奖励仓手指轮流。</summary>
        public void OnAttract(bool playing)
        {
            if (m_hand.SetAttracting(playing))
                Point();
        }

        /// <summary>按现在的手指提示给出 <see cref="Line"/>；这句和手指都没变时不换对象。</summary>
        private void Point()
        {
            if (!m_hand.Point(m_rest, m_touching) && m_handOn == m_said)
                return;

            m_handOn = m_said;
            Line = m_hand.Target is { } target
                ? (m_said ?? new MergeGuideLine { Key = $"Hand:{target.Kind}{target.Id}" }).WithHand(target)
                : m_said;
        }

        private void Rejudge()
        {
            if (m_now != null)
                Judge(m_now, m_state, m_rules, m_data);
        }

        /// <summary>开局教学期间，这条玩家指令要被挡下：改动棋盘格、背包和订单的都挡，教学的一对除外；商城、体力和日程不受限。</summary>
        public bool Blocks(MergeCommand command) => Opening is { } pair && command.Kind switch
        {
            MergeCommandType.Drag => command.A != pair.From || command.B != pair.To,
            MergeCommandType.TapEmitter or MergeCommandType.SkipCharge or MergeCommandType.CollectResource
                or MergeCommandType.ReleaseBubble or MergeCommandType.PopBubble or MergeCommandType.Sell
                or MergeCommandType.Delete or MergeCommandType.Undo or MergeCommandType.StoreToBag
                or MergeCommandType.TakeFromBag or MergeCommandType.ClaimReward or MergeCommandType.DeliverOrder
                or MergeCommandType.UseStyler or MergeCommandType.UseMagnet or MergeCommandType.UseButterfly => true,
            _ => false
        };

        /// <summary>
        /// 自上而下取第一条成立的；当天订单都交完后只说去拍照（策划版 basicLesson 的 ceremony），有可交付订单时首次交付以下的都让位。
        /// </summary>
        private MergeGuideLine Choose()
        {
            if ((SayOpening() ?? SaySchedule()) is { } first)
                return first;
            if (m_data.Orders.Count == 0)
                return null;
            return SayNewBag() ?? m_tools.Say(m_query, m_state, m_data.Selected) ?? SayMakeup() ?? SayDeliver() ??
                (m_data.Orders.Exists(order => order.Deliverable)
                    ? null
                    : SayBoardFull() ?? SayFirstOrder() ?? SayHats() ?? SaySuitcase() ??
                      SayDoubleSuitcase() ?? SayUpgrade() ?? SayDepot());
        }

        // G1：第 1 天，还能合成开局三步的棋子。合出手提衣箱就算做完，之后再凑出这些棋子也不重来（策划版 openingPair）。
        private MergeGuideLine SayOpening()
        {
            if (m_now.Day != FIRST_DAY || m_query.Owns(m_parameters.SuitcaseId))
                return null;

            var pieces = m_parameters.OpeningPieceIds;
            for (int step = 0; step < pieces.Count; step++)
            {
                Opening = m_query.FindPair(new[] { pieces[step] });
                if (Opening is { } pair)
                    return SayPair("G1", s_openingTexts[step].Lead, s_openingTexts[step].Text, pair);
            }
            return null;
        }

        // G2：第 1、2 天，日程可进入或照片待领奖。
        private MergeGuideLine SaySchedule() =>
            m_now.Day is FIRST_DAY or SECOND_DAY && m_data.ProgressCard == MergeProgressCard.Schedule
                ? WithNote(Say("G2", TEXT_SCHEDULE_LEAD, MergeGame.HasPendingPhoto(m_now) ? TEXT_SCHEDULE_CLAIM : TEXT_SCHEDULE_PHOTO,
                    cheer: true, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Schedule)), NOTE_SCHEDULE)
                : null;

        // G3：第 2 天，刚首次产出的包袋落了地，还有订单缺包袋。
        private MergeGuideLine SayNewBag()
        {
            int bag = m_parameters.FirstBagId;
            if (!m_newBag.Active || m_now.Day != SECOND_DAY || m_now.Cells[m_newBagCell] != bag)
                return null;
            var order = m_data.Orders.Find(item => !item.Ready &&
                item.Requirements.Any(need => m_rules.Pieces[need.PieceId].ChainId == m_rules.Pieces[bag].ChainId));
            if (order == null)
                return null;

            var line = WithNote(Say("G3", new Phrase(TEXT_NEW_BAG_LEAD, bag), TEXT_NEW_BAG, cheer: true, arrow: false,
                new MergeGuideTarget(MergeGuideTargetKind.Cell, m_newBagCell),
                new MergeGuideTarget(MergeGuideTargetKind.OrderNeed, order.OrderId)), NOTE_NEW_BAG, bag, order.Requirements[0].PieceId);
            // 刚点出它的衣箱还选中着，短句先于衣箱的说明（策划版 bottom）。
            line.NoteFirst = line.KeepsInView = true;
            return line;
        }

        // G4 的每一句：订单栏滑走后滑回来。
        private MergeGuideLine SayMakeup()
        {
            var line = FindMakeup();
            if (line != null)
                line.KeepsInView = true;
            return line;
        }

        // G4：第 4 天，从看化妆品订单到第一次用化妆包。没看过订单就有了化妆包时，两样都不再教（策划版 makeupLesson）。
        private MergeGuideLine FindMakeup()
        {
            int pouch = m_parameters.MakeupPouchId;
            if (m_now.Day != MAKEUP_DAY || Records.Has(MergeGuideFact.UsedMakeupPouch))
                return null;
            if (m_query.Owns(pouch))
            {
                return Records.Has(MergeGuideFact.SawMakeupOrder) && m_query.CanProduce(pouch, out int cell)
                    ? PointForPouch(Say("G4", TEXT_POUCH_LEAD, m_data.Selected == cell ? TEXT_POUCH_TAP : TEXT_POUCH_SELECT,
                        cheer: true, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Cell, cell)))
                    : null;
            }

            // 化妆品订单只看第一项需求。
            var order = m_data.Orders.Find(item => !item.Ready && m_query.Makes(m_rules.Pieces[pouch], item.Requirements[0].PieceId));
            if (order == null)
                return null;
            if (!Records.Has(MergeGuideFact.SawMakeupOrder))
            {
                var line = MarkReserved(PointForPouch(Say("G4", new Phrase(TEXT_MAKEUP_ORDER_LEAD, order.Requirements[0].PieceId),
                    TEXT_MAKEUP_ORDER, cheer: false, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Order, order.OrderId))));
                line.OrderToOpen = order.OrderId;
                return line;
            }

            var brushes = m_parameters.BrushPieceIds;
            if (m_query.FindPair(brushes) is { } pair)
            {
                int brush = m_now.Cells[pair.From];
                var (lead, text) = s_brushTexts[MergeGuideQuery.IndexOf(brushes, brush)];
                return WithNote(SayPair("G4", lead, m_query.IsMasked(pair.To) ? TEXT_BRUSH_MASKED : text, pair),
                    NOTE_BRUSH_PAIR, m_rules.Pieces[brush].MergeResultId);
            }
            // 取不出来时先由满盘那一句引导腾位。
            return m_query.HasSpace ? SayTakeBrush(brushes) : null;
        }

        // G4 里从背包或临时奖励仓取刷子。
        private MergeGuideLine SayTakeBrush(IReadOnlyList<int> brushes)
        {
            int stored = m_now.Backpack.FirstOrDefault(piece => MergeGuideQuery.IndexOf(brushes, piece) >= 0);
            if (stored != 0)
            {
                return PointForPouch(Say("G4", TEXT_BRUSH_BAG_LEAD, new Phrase(TEXT_BRUSH_BAG, stored), cheer: false, arrow: false,
                    new MergeGuideTarget(MergeGuideTargetKind.Bag)));
            }
            if (!m_now.RewardDepot.Any(piece => MergeGuideQuery.IndexOf(brushes, piece) >= 0))
                return null;

            int top = m_data.DepotTopPiece;
            var (lead, text) = MergeGuideQuery.IndexOf(brushes, top) < 0 ? (TEXT_BRUSH_BURIED_LEAD, TEXT_BRUSH_BURIED)
                : top == brushes[0] && m_query.HasUsable(top) ? (TEXT_BRUSH_MORE_LEAD, TEXT_BRUSH_MORE)
                : (TEXT_BRUSH_DEPOT_LEAD, new Phrase(TEXT_BRUSH_DEPOT, top));
            return PointForPouch(Say("G4", lead, text, cheer: false, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Depot)));
        }

        // G5：第 1、2 天，当天还没交过单，有可交付订单。
        private MergeGuideLine SayDeliver()
        {
            if (m_now.Day is not (FIRST_DAY or SECOND_DAY) || m_query.DeliveredToday)
                return null;

            var order = m_data.Orders.Find(item => item.Deliverable);
            return order == null ? null : MarkReserved(Say("G5", TEXT_DELIVER_LEAD, TEXT_DELIVER, cheer: true, arrow: false,
                new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, order.OrderId)));
        }

        // 指着订单时，选中的棋子有订单标记（底板或绿勾）就说明它已备齐（策划版 bottom）。
        private MergeGuideLine MarkReserved(MergeGuideLine line)
        {
            if (m_data.Selected >= 0 && m_data.OrderBadges[m_data.Selected] != MergeOrderBadge.None)
                line.SelectedNote = m_texts.Text(NOTE_READY);
            return line;
        }

        // G6：棋盘满、背包有空位，还没用过背包；当天被满盘拒绝过、停手够久或没有可合成的一对（订单标出的格子不算）。
        private MergeGuideLine SayBoardFull()
        {
            if (m_query.HasSpace || m_now.Backpack.Count >= m_now.BackpackCapacity || Records.Has(MergeGuideFact.UsedBag))
                return null;

            // 要收起来的一件：有订单标记的不选，优先没有同款可合的。
            int spare = -1;
            bool spareMerges = false, anyMerges = false;
            for (int cell = 0; cell < m_now.Cells.Count; cell++)
            {
                if (m_data.OrderBadges[cell] != MergeOrderBadge.None)
                    continue;
                bool merges = m_query.CanMergeFrom(cell);
                anyMerges |= merges && m_query.CanMergeFrom(cell, m_data.OrderBadges);
                if (m_rules.Pieces[m_now.Cells[cell]].Kind != PieceKind.Product ||
                    !MergeCellAccess.Allows(m_rules, m_now.States[cell], CellAction.Store) ||
                    !(spare < 0 || spareMerges && !merges))
                    continue;
                spare = cell;
                spareMerges = merges;
            }

            m_fullSaid = spare >= 0 && (m_fullHeld || m_fullRejectedDay == m_now.Day || !anyMerges ||
                                        m_rest >= m_parameters.BoardFullIdleSeconds);
            return m_fullSaid
                ? WithNote(Say("G6", TEXT_FULL_LEAD, TEXT_FULL, cheer: false, arrow: true,
                    new MergeGuideTarget(MergeGuideTargetKind.Cell, spare), new MergeGuideTarget(MergeGuideTargetKind.Bag)), NOTE_FULL)
                : null;
        }

        // G7：第 1 天刚交完第一单。玩家按着，或交付后又选中了别的棋子时让开（策划版 basicLesson）。
        private MergeGuideLine SayFirstOrder() =>
            m_firstOrder.Active && m_now.Day == FIRST_DAY && m_now.OrderDone.Count(done => done) == 1 &&
            !m_touching && (m_data.Selected < 0 || m_data.Selected == m_firstOrderSelected)
                ? Say("G7", TEXT_FIRST_ORDER_LEAD, TEXT_FIRST_ORDER, cheer: true, arrow: false,
                    new MergeGuideTarget(MergeGuideTargetKind.ProgressCard))
                : null;

        // G8：第 1 天还没交单，能合帽子。
        private MergeGuideLine SayHats()
        {
            if (m_now.Day != FIRST_DAY || m_query.DeliveredToday)
                return null;

            return m_query.FindPair(m_parameters.HatPieceIds) is { } pair
                ? SayPair("G8", TEXT_HAT_LEAD, m_query.IsMasked(pair.To) ? TEXT_HAT_MASKED : TEXT_HAT, pair)
                : null;
        }

        // G9：第 1 天还没交单，手提衣箱可用。
        private MergeGuideLine SaySuitcase()
        {
            if (m_now.Day != FIRST_DAY || m_query.DeliveredToday || !m_query.CanProduce(m_parameters.SuitcaseId, out int cell))
                return null;

            return Say("G9", TEXT_SUITCASE_LEAD, m_data.Selected == cell ? TEXT_SUITCASE_TAP : TEXT_SUITCASE_SELECT,
                cheer: false, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Cell, cell));
        }

        // G10：第 2 天，有没用过的双层衣箱可用。
        private MergeGuideLine SayDoubleSuitcase() =>
            m_now.Day == SECOND_DAY && !Records.Has(MergeGuideFact.UsedDoubleSuitcase) &&
            m_query.CanProduce(m_parameters.DoubleSuitcaseId, out int cell)
                ? Say("G10", TEXT_DOUBLE_LEAD, TEXT_DOUBLE, cheer: false, arrow: false,
                    new MergeGuideTarget(MergeGuideTargetKind.Cell, cell))
                : null;

        // G11：第 2 天还没有双层衣箱，能合收纳盒或手提衣箱。
        private MergeGuideLine SayUpgrade()
        {
            if (m_now.Day != SECOND_DAY || m_query.HasUsable(m_parameters.DoubleSuitcaseId) ||
                m_query.FindPair(new[] { ClothingBox, m_parameters.SuitcaseId }) is not { } pair)
                return null;

            bool boxes = m_now.Cells[pair.From] == ClothingBox;
            var line = boxes ? SayPair("G11", TEXT_BOX_LEAD, TEXT_BOX, pair) : SayPair("G11", TEXT_UPGRADE_LEAD, TEXT_UPGRADE, pair);
            if (!boxes)
                m_upgrade = pair;
            // 选中着任意一台手提衣箱，气泡里的除外。
            if (m_data.Selected >= 0 && !m_data.CanPopBubble && m_data.DetailPiece == m_parameters.SuitcaseId)
                line.SelectedNote = m_texts.Text(NOTE_UPGRADE, m_texts.PieceName(m_parameters.DoubleSuitcaseId));
            return line;
        }

        // G12：第 2 天还没有双层衣箱，临时奖励仓里有收纳盒，棋盘放得下。
        private MergeGuideLine SayDepot() =>
            m_now.Day == SECOND_DAY && m_query.HasSpace && !m_query.HasUsable(m_parameters.DoubleSuitcaseId) && m_now.RewardDepot.Contains(ClothingBox)
                ? WithNote(Say("G12", TEXT_DEPOT_LEAD, m_data.DepotTopPiece == ClothingBox ? TEXT_DEPOT_TOP : TEXT_DEPOT_BURIED,
                    cheer: false, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Depot)), NOTE_DEPOT)
                : null;

        private int ClothingBox => m_parameters.OpeningPieceIds[^1];

        private MergeGuideLine SayPair(string number, int lead, int text, (int From, int To) pair) =>
            Say(number, lead, text, cheer: false, arrow: true, new MergeGuideTarget(MergeGuideTargetKind.Cell, pair.From),
                new MergeGuideTarget(MergeGuideTargetKind.Cell, pair.To));

        /// <summary>组一句：身份由编号、文本和目标决定，任何一样变了就是另一句。</summary>
        private MergeGuideLine Say(string number, Phrase lead, Phrase text, bool cheer, bool arrow, params MergeGuideTarget[] focus) =>
            new()
            {
                Key = $"{number}:{lead.Id}/{lead.Piece}:{text.Id}/{text.Piece}:" +
                      string.Join(",", focus.Select(target => $"{target.Kind}{target.Id}")),
                Lead = Read(lead),
                Text = Read(text),
                Note = m_texts.Text(NOTE_DEFAULT),
                Cheer = cheer,
                Focus = focus,
                Arrow = arrow
            };

        /// <summary>G4 里除合刷子外的句子：手指指向唯一的高亮目标，信息栏写化妆包做什么。</summary>
        private MergeGuideLine PointForPouch(MergeGuideLine line)
        {
            line.Hand = line.Focus[0];
            return WithNote(line, NOTE_POUCH, m_parameters.MakeupPouchId);
        }

        /// <summary>换掉信息栏的短句；<paramref name="pieces"/> 的名称依次填进占位。</summary>
        private MergeGuideLine WithNote(MergeGuideLine line, int text, params int[] pieces)
        {
            line.Note = m_texts.Text(text, Array.ConvertAll(pieces, piece => (object)m_texts.PieceName(piece)));
            return line;
        }

        private string Read(Phrase phrase) =>
            phrase.Piece == 0 ? m_texts.Text(phrase.Id) : m_texts.Text(phrase.Id, m_texts.PieceName(phrase.Piece));

        /// <summary>一行对白：文本 ID，和填进占位的棋子名称（没有占位为 0）。</summary>
        private readonly struct Phrase
        {
            public readonly int Id;
            public readonly int Piece;

            public Phrase(int id, int piece)
            {
                Id = id;
                Piece = piece;
            }

            public static implicit operator Phrase(int id) => new(id, 0);
        }

        /// <summary>由一次操作引出、只停留一段时间的提示：表现播完后的第一帧起算，之后不论显示与否都照常走。</summary>
        private sealed class TimedTip
        {
            private float m_left;
            private bool m_landed;

            public bool Active => m_left > 0;

            /// <summary>还在，并且引出它的表现已播完。</summary>
            public bool Landed => Active && m_landed;

            public void Start(float seconds)
            {
                m_left = seconds;
                m_landed = false;
            }

            public void End() => m_left = 0;

            /// <summary>推进一帧，返回是否刚好到时间。</summary>
            public bool Advance(float deltaSeconds, bool settled)
            {
                if (!Active)
                    return false;
                if (!m_landed)
                {
                    m_landed = settled;
                    return false;
                }

                m_left -= deltaSeconds;
                return !Active;
            }
        }
    }
}
