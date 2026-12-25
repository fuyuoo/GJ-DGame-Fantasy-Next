using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 棋盘引导的两种手指提示（spec #570「手指提示」）：该用的发射器、临时奖励仓，同时成立时取发射器。不引用 Unity。
    /// 等待、当天次数、让位和指哪一个都在这里；停手多久、玩家按着没有、现在说的是哪一句由 <see cref="MergeGuideWatch"/> 传入。
    /// </summary>
    internal sealed class MergeGuideHand
    {
        private readonly MergeGuideParameters m_parameters;
        private readonly MergeGuideRecords m_records;
        // 最近一次判断用的棋盘。
        private MergeGuideQuery m_query;
        // 发射器手指该指的格子，条件不成立时为 -1；临时奖励仓手指除停手和入口可见以外的条件是否成立。
        private int m_emitter = -1;
        private bool m_depot;
        // 发射器手指已等的秒数；等够了；这次出现已计过次。
        private float m_emitterWait;
        private bool m_emitterDue, m_emitterCounted;
        // 上一帧的输入：订单栏在滑动、临时奖励仓入口完整可见、合成吸引在播。
        private bool m_railSliding, m_depotVisible, m_attracting;

        public MergeGuideHand(MergeGuideParameters parameters, MergeGuideRecords records)
        {
            m_parameters = parameters;
            m_records = records;
        }

        /// <summary>现在给出的手指提示，没有时为空；由 <see cref="Point"/> 更新。</summary>
        public MergeGuideTarget? Target { get; private set; }

        /// <summary>棋盘状态或当前这句变了，重新找两种手指该指的东西；之后要调 <see cref="Point"/>。</summary>
        /// <param name="open">现在给手指提示：引导开着，还在开放日内。</param>
        /// <param name="said">不算手指提示时该说的一句，没有时为空。</param>
        public void Judge(MergeGuideQuery query, MergeBoardViewData data, bool open, MergeGuideLine said)
        {
            m_query = query;
            m_emitter = open ? FindEmitter(query, data, said) : -1;
            // 当天订单交完后只等拍照，不再指临时奖励仓（策划版 ceremony）。
            m_depot = open && query.HasSpace && data.DepotCount > 0 && data.Orders.Count > 0 &&
                LeavesTo(said, new MergeGuideTarget(MergeGuideTargetKind.Depot));
            if (m_emitter < 0)
                RestartEmitterWait();
        }

        /// <summary>没有棋盘状态：两种都不成立，发射器手指从头等；之后要调 <see cref="Point"/>。</summary>
        public void Clear()
        {
            m_emitter = -1;
            m_depot = false;
            RestartEmitterWait();
        }

        /// <summary>发射器手指从头等。</summary>
        public void RestartEmitterWait()
        {
            m_emitterWait = 0;
            m_emitterDue = m_emitterCounted = false;
        }

        /// <summary>发射器手指又等了一帧。</summary>
        public void Advance(float deltaSeconds)
        {
            if (m_emitter < 0 || m_emitterDue)
                return;
            var waits = m_parameters.EmitterHandWaitSeconds;
            m_emitterWait += deltaSeconds;
            m_emitterDue = m_emitterWait >= waits[m_records.HandCount(m_query.Now.Day) % waits.Count];
        }

        /// <summary>告知订单栏这一帧的现状。</summary>
        /// <param name="sliding">订单栏在滑动，两种手指都让开。</param>
        /// <param name="depotVisible">临时奖励仓入口完整可见。</param>
        public void SetOrderBar(bool sliding, bool depotVisible)
        {
            m_railSliding = sliding;
            m_depotVisible = depotVisible;
        }

        /// <summary>合成吸引是否在播；和临时奖励仓手指轮流。返回有没有变。</summary>
        public bool SetAttracting(bool playing)
        {
            bool changed = m_attracting != playing;
            m_attracting = playing;
            return changed;
        }

        /// <summary>临时奖励仓手指该出现了，只差合成吸引让开。</summary>
        public bool DepotDue(float rest, bool touching) =>
            IsFree(touching) && m_depot && m_depotVisible && rest >= m_parameters.DepotHandIdleSeconds;

        /// <summary>按现在的情形更新 <see cref="Target"/>，返回有没有变。</summary>
        /// <param name="rest">玩家停手的秒数。</param>
        /// <param name="touching">玩家按着或拖着。</param>
        public bool Point(float rest, bool touching)
        {
            MergeGuideTarget? target = null;
            if (IsFree(touching) && m_emitterDue)
                target = new MergeGuideTarget(MergeGuideTargetKind.Cell, m_emitter);
            else if (DepotDue(rest, touching) && !m_attracting)
                target = new MergeGuideTarget(MergeGuideTargetKind.Depot);
            if (Target?.Kind == target?.Kind && Target?.Id == target?.Id)
                return false;

            Target = target;
            return true;
        }

        /// <summary>画面上手指真的出现了。发射器手指这才算一次；同一次出现重复告知只算一次，别的手指不算。</summary>
        public void OnShown()
        {
            if (Target is not { Kind: MergeGuideTargetKind.Cell } || m_emitterCounted)
                return;
            m_emitterCounted = true;
            m_records.CountHand(m_query.Now.Day);
        }

        // 玩家没按着、订单栏没在滑动。
        private bool IsFree(bool touching) => !touching && !m_railSliding;

        /// <summary>
        /// 发射器手指指向的格子，没有为 -1：从左数第一张没备齐的订单，按需求顺序取第一项造得出来的，
        /// 指向能造它的手动发射器，等级高的优先，同级取下标靠前的；那张订单一项都造不出来时不看后面的订单。
        /// </summary>
        private static int FindEmitter(MergeGuideQuery query, MergeBoardViewData data, MergeGuideLine said)
        {
            if (!query.CanAffordProduce)
                return -1;

            var cells = query.Now.Cells;
            var pieces = query.Rules.Pieces;
            var order = data.Orders.Find(item => !item.Ready);
            for (int i = 0; order != null && i < order.Requirements.Count; i++)
            {
                if (order.Owned[i] >= order.Requirements[i].Count)
                    continue;

                int best = -1;
                for (int cell = 0; cell < cells.Count; cell++)
                {
                    if (query.IsCharged(cell) && pieces[cells[cell]] is { Emitter: { Mode: EmitMode.Manual } } piece &&
                        query.Makes(piece, order.Requirements[i].PieceId) &&
                        (best < 0 || piece.Level > pieces[cells[best]].Level))
                        best = cell;
                }
                if (best >= 0)
                    return LeavesTo(said, new MergeGuideTarget(MergeGuideTargetKind.Cell, best)) ? best : -1;
            }
            return -1;
        }

        /// <summary>这句让手指指向 <paramref name="target"/>：没有话说，或这句没有自己的手指、教的正是它（点衣箱的 G9、G10，取奖励的 G12）；道具教学一律不让。</summary>
        private static bool LeavesTo(MergeGuideLine said, MergeGuideTarget target) =>
            said == null || said.Hand == null && said.Tool == 0 && said.Focus.Count == 1 &&
            said.Focus[0].Kind == target.Kind && said.Focus[0].Id == target.Id;
    }
}
