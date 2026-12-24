using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>棋盘引导用到的配置，由宿主从棋盘引导配置表取出；字段含义同表。</summary>
    internal sealed class MergeGuideParameters
    {
        /// <summary>开局三步依次合成的棋子，固定三个。</summary>
        public IReadOnlyList<int> OpeningPieceIds;
        /// <summary>首单要合的帽子。</summary>
        public IReadOnlyList<int> HatPieceIds;
        /// <summary>手提衣箱。</summary>
        public int SuitcaseId;
        /// <summary>首单提示停留的秒数。</summary>
        public float FirstOrderTipSeconds;
    }

    /// <summary>
    /// 棋盘引导（spec #570「内容」）：按棋盘状态判断现在该说哪一句，不按固定步骤推进，玩家自己先做了某步就直接到下一句。
    /// 这里只判断“该说什么”和开局限制；现在能不能显示（表现、弹窗、入场）由界面逻辑判断，怎么摆、有没有被收起归画面部件。
    /// 新增一条内容：写一个返回 <see cref="MergeGuideLine"/> 或空的方法，按优先级接进 <see cref="Choose"/>。
    /// </summary>
    internal sealed class MergeGuideWatch
    {
        private const int TEXT_SCHEDULE_LEAD = 51000487;
        private const int TEXT_SCHEDULE_PHOTO = 51000488;
        private const int TEXT_SCHEDULE_CLAIM = 51000489;
        private const int TEXT_DELIVER_LEAD = 51000511;
        private const int TEXT_DELIVER = 51000512;
        private const int TEXT_FIRST_ORDER_LEAD = 51000515;
        private const int TEXT_FIRST_ORDER = 51000516;
        private const int TEXT_HAT_LEAD = 51000517;
        private const int TEXT_HAT = 51000518;
        private const int TEXT_HAT_MASKED = 51000519;
        private const int TEXT_SUITCASE_LEAD = 51000520;
        private const int TEXT_SUITCASE_SELECT = 51000521;
        private const int TEXT_SUITCASE_TAP = 51000522;
        // 开局三步的对白，顺序同 MergeGuideParameters.OpeningPieceIds。
        private static readonly (int Lead, int Text)[] s_openingTexts =
            { (51000481, 51000482), (51000483, 51000484), (51000485, 51000486) };

        private const int FIRST_DAY = 1;
        private const int SECOND_DAY = 2;

        private readonly MergeGuideParameters m_parameters;
        private readonly IMergeBoardTexts m_texts;
        // 上一次判断的输入，首单提示到时后按它重新判断；没有棋盘状态时为空。
        private IMergeQuery m_now;
        private MergeRules m_rules;
        private MergeBoardViewData m_data;
        // 首单提示还剩多少秒，0 为没有；交付的表现播完才开始走。
        private float m_firstOrderLeft;
        private bool m_firstOrderShown;

        public MergeGuideWatch(MergeGuideParameters parameters, MergeGuideRecords records, IMergeBoardTexts texts)
        {
            m_parameters = parameters;
            Records = records;
            m_texts = texts;
        }

        /// <summary>这个账号的本机记录。</summary>
        public MergeGuideRecords Records { get; }

        /// <summary>按最新状态该说的一句，没有时为空。不管现在能不能显示。</summary>
        public MergeGuideLine Line { get; private set; }

        /// <summary>
        /// 开局教学的一对（从 From 拖到 To），不为空时棋盘只接受这一对的合成。
        /// 只看棋盘状态，与对话是否显示、是否被收起、表现是否在播无关。
        /// </summary>
        public (int From, int To)? Opening { get; private set; }

        /// <summary>棋盘状态、订单栏或选中变了，重新判断。</summary>
        /// <param name="now">结算到当前逻辑时间的状态。</param>
        /// <param name="data">按这个状态填好的显示参数。</param>
        public void Judge(IMergeQuery now, MergeRules rules, MergeBoardViewData data)
        {
            m_now = now;
            m_rules = rules;
            m_data = data;
            Opening = null;
            Line = Choose();
        }

        /// <summary>没有棋盘状态：什么都不说，也不限制。</summary>
        public void Clear()
        {
            m_now = null;
            Opening = null;
            Line = null;
        }

        /// <summary>换成另一局（快照恢复、读档、清空）：之前那次操作引出的提示作废。</summary>
        public void OnRestored() => EndFirstOrder();

        /// <summary>一条提交生效了。</summary>
        public void OnCommitted(MergeCommitted commit)
        {
            if (commit.Command.Kind != MergeCommandType.DeliverOrder || commit.After.Day != FIRST_DAY ||
                commit.After.OrderDone.Count(done => done) != 1)
                return;

            m_firstOrderLeft = m_parameters.FirstOrderTipSeconds;
            m_firstOrderShown = false;
        }

        /// <summary>每帧推进有时限的提示。</summary>
        /// <param name="settled">表现已播完。</param>
        public void Tick(float deltaSeconds, bool settled)
        {
            if (m_firstOrderLeft <= 0 || m_now == null)
                return;
            // 从播完后的第一帧起算，之后不论显示与否都照常走。
            if (!m_firstOrderShown)
            {
                m_firstOrderShown = settled;
                return;
            }

            m_firstOrderLeft -= deltaSeconds;
            if (m_firstOrderLeft > 0)
                return;
            EndFirstOrder();
            Judge(m_now, m_rules, m_data);
        }

        private void EndFirstOrder() => m_firstOrderLeft = 0;

        /// <summary>开局教学期间，这条玩家指令要被挡下：改动棋盘格、背包和订单的都挡，教学的一对除外；商城、体力和日程不受限。</summary>
        public bool Blocks(MergeCommand command) => Opening is { } pair && command.Kind switch
        {
            MergeCommandType.Drag => command.A != pair.From || command.B != pair.To,
            MergeCommandType.TapEmitter or MergeCommandType.SkipCharge or MergeCommandType.CollectResource
                or MergeCommandType.ReleaseBubble or MergeCommandType.PopBubble or MergeCommandType.Sell
                or MergeCommandType.Delete or MergeCommandType.Undo or MergeCommandType.StoreToBag
                or MergeCommandType.TakeFromBag or MergeCommandType.ClaimReward or MergeCommandType.DeliverOrder => true,
            _ => false
        };

        /// <summary>自上而下取第一条成立的；有可交付订单时，首次交付以下的都让位。</summary>
        private MergeGuideLine Choose() => SayOpening() ?? SaySchedule() ?? SayDeliver() ??
            (m_data.Orders.Exists(order => order.Deliverable) ? null : SayFirstOrder() ?? SayHats() ?? SaySuitcase());

        // G1：第 1 天，还能合成开局三步的棋子。
        private MergeGuideLine SayOpening()
        {
            if (m_now.Day != FIRST_DAY)
                return null;

            var pieces = m_parameters.OpeningPieceIds;
            for (int step = 0; step < pieces.Count; step++)
            {
                Opening = FindPair(pieces[step]);
                if (Opening is { } pair)
                    return SayPair("G1", s_openingTexts[step].Lead, s_openingTexts[step].Text, pair);
            }
            return null;
        }

        // G2：第 1、2 天，日程可进入或照片待领奖。
        private MergeGuideLine SaySchedule() =>
            m_now.Day is FIRST_DAY or SECOND_DAY && m_data.ProgressCard == MergeProgressCard.Schedule
                ? Say("G2", TEXT_SCHEDULE_LEAD, MergeGame.HasPendingPhoto(m_now) ? TEXT_SCHEDULE_CLAIM : TEXT_SCHEDULE_PHOTO,
                    cheer: true, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Schedule))
                : null;

        // G5：第 1、2 天，当天还没交过单，有可交付订单。
        private MergeGuideLine SayDeliver()
        {
            if (m_now.Day is not (FIRST_DAY or SECOND_DAY) || DeliveredToday)
                return null;

            var order = m_data.Orders.Find(item => item.Deliverable);
            return order == null ? null : Say("G5", TEXT_DELIVER_LEAD, TEXT_DELIVER, cheer: true, arrow: false,
                new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, order.OrderId));
        }

        // G7：第 1 天刚交完第一单。
        private MergeGuideLine SayFirstOrder() =>
            m_firstOrderLeft > 0 && m_now.Day == FIRST_DAY && m_now.OrderDone.Count(done => done) == 1
                ? Say("G7", TEXT_FIRST_ORDER_LEAD, TEXT_FIRST_ORDER, cheer: true, arrow: false,
                    new MergeGuideTarget(MergeGuideTargetKind.ProgressCard))
                : null;

        // G8：第 1 天还没交单，能合帽子。
        private MergeGuideLine SayHats()
        {
            if (m_now.Day != FIRST_DAY || DeliveredToday)
                return null;

            return FindPair(m_parameters.HatPieceIds.ToArray()) is { } pair
                ? SayPair("G8", TEXT_HAT_LEAD, m_now.States[pair.To] == CellState.HalfMask ? TEXT_HAT_MASKED : TEXT_HAT, pair)
                : null;
        }

        // G9：第 1 天还没交单，手提衣箱可用。
        private MergeGuideLine SaySuitcase()
        {
            if (m_now.Day != FIRST_DAY || DeliveredToday || !CanProduce(m_parameters.SuitcaseId, out int cell))
                return null;

            return Say("G9", TEXT_SUITCASE_LEAD, m_data.Selected == cell ? TEXT_SUITCASE_TAP : TEXT_SUITCASE_SELECT,
                cheer: false, arrow: false, new MergeGuideTarget(MergeGuideTargetKind.Cell, cell));
        }

        private bool DeliveredToday => m_now.OrderDone.Any(done => done);

        /// <summary>棋盘上有这种手动发射器能产出一件：可激活、不在充能，有空格和体力。</summary>
        private bool CanProduce(int emitter, out int cell)
        {
            cell = -1;
            if (m_now.Stamina < m_rules.Settings.EmitterStaminaCost || !m_now.States.Contains(CellState.Empty))
                return false;

            for (int i = 0; i < m_now.Cells.Count && cell < 0; i++)
            {
                if (m_now.Cells[i] == emitter && MergeCellAccess.CanActivate(m_rules, m_now, i) && m_now.ChargeEndTime(i) == 0)
                    cell = i;
            }
            return cell >= 0;
        }

        /// <summary>
        /// 这些棋子里能合成的一对，没有为空。多对时依次比：含选中的格子、目标是半遮罩格、相距最近，再取下标靠前的。
        /// 目标是下标较大的一格；一格在半遮罩时只有它能作目标。
        /// </summary>
        private (int From, int To)? FindPair(params int[] pieces)
        {
            (int From, int To)? best = null;
            (int Priority, int Distance) bestRank = default;
            for (int first = 0; first < m_now.Cells.Count; first++)
            {
                if (Array.IndexOf(pieces, m_now.Cells[first]) < 0)
                    continue;
                for (int second = first + 1; second < m_now.Cells.Count; second++)
                {
                    if (m_now.Cells[second] != m_now.Cells[first])
                        continue;

                    (int From, int To) pair;
                    if (MergeCellAccess.CanMerge(m_rules, m_now, first, second))
                        pair = (first, second);
                    else if (MergeCellAccess.CanMerge(m_rules, m_now, second, first))
                        pair = (second, first);
                    else
                        continue;

                    int priority = (m_data.Selected == first || m_data.Selected == second ? 2 : 0) +
                                   (m_now.States[pair.To] == CellState.HalfMask ? 1 : 0);
                    int x = second % m_now.Width - first % m_now.Width, y = second / m_now.Width - first / m_now.Width;
                    var rank = (priority, -(x * x + y * y));
                    if (best != null && rank.CompareTo(bestRank) <= 0)
                        continue;
                    best = pair;
                    bestRank = rank;
                }
            }
            return best;
        }

        private MergeGuideLine SayPair(string number, int lead, int text, (int From, int To) pair) =>
            Say(number, lead, text, cheer: false, arrow: true, new MergeGuideTarget(MergeGuideTargetKind.Cell, pair.From),
                new MergeGuideTarget(MergeGuideTargetKind.Cell, pair.To));

        /// <summary>组一句：身份由编号、文本和目标决定，任何一样变了就是另一句。</summary>
        private MergeGuideLine Say(string number, int lead, int text, bool cheer, bool arrow, params MergeGuideTarget[] focus) =>
            new()
            {
                Key = $"{number}:{lead}:{text}:{string.Join(",", focus.Select(target => $"{target.Kind}{target.Id}"))}",
                Lead = m_texts.Text(lead),
                Text = m_texts.Text(text),
                Cheer = cheer,
                Focus = focus,
                Arrow = arrow
            };
    }
}
