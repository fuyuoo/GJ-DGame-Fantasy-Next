using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 道具教学（spec #615「道具教学」）：三种道具棋子各自先说明用途，再在有能用的目标时示范一次，之后不再教。
    /// 做到哪一步记在本机；先说明后示范，同一阶段按造型机、蝴蝶发夹、爱心磁铁。
    /// 这里只判断教哪一种、说什么和停留多久；排在别的引导的哪里、现在有没有真的显示由 <see cref="MergeGuideWatch"/> 判断。不引用 Unity。
    /// 新增一种道具的示范：在 <see cref="MergeToolTarget"/> 选目标，在 <see cref="SayDemo"/> 写它的一句，在 <see cref="SayAim"/> 写拖着它时的一句。
    /// </summary>
    internal sealed class MergeToolGuide
    {
        private const int TEXT_NOTICE_LEAD = 51000901;
        private const int TEXT_DEPOT = 51000908;
        private const int TEXT_BUTTERFLY_LEAD = 51000909;
        private const int TEXT_BUTTERFLY = 51000910;
        private const int TEXT_MAGNET_LEAD = 51000911;
        private const int TEXT_MAGNET = 51000912;
        private const int TEXT_MAGNET_TAP = 51000913;
        private const int TEXT_STYLER_LEAD = 51000914;
        private const int TEXT_STYLER = 51000915;
        // 拖着这件道具时的一句。
        private const int TEXT_AIM_BUTTERFLY = 51000916;
        private const int TEXT_AIM_MAGNET = 51000917;
        private const int TEXT_AIM_STYLER = 51000918;
        private const int TEXT_AIM_NO_SPARE = 51000919;
        private const int TEXT_AIM_NO_MISSING = 51000920;
        // 底部信息栏的说明。
        private const int NOTE_DEPOT = 51000921;
        private const int NOTE_STYLER = 51000925;
        private const int NOTE_BUTTERFLY = 51000926;
        private const int NOTE_MAGNET = 51000927;
        // 一帧最多算多少秒：切后台回来的长帧不能当成一直显示着（策划版 updateToolGuide）。
        private const float LONGEST_FRAME = 0.15f;

        /// <summary>一种道具的教学内容，不随棋盘变化。</summary>
        private sealed class Lesson
        {
            public Func<MergeToolSettings, int> PieceOf;
            public MergeGuideFact Introduced, Taught;
            /// <summary>说明用途的下行；只在临时奖励仓里时的上行；说明时信息栏的一句。</summary>
            public int Intro, InDepot, Note;
        }

        // 同一阶段里按这个次序。
        private static readonly Lesson[] s_lessons =
        {
            new() { PieceOf = tools => tools.StylerPieceId, Introduced = MergeGuideFact.IntroducedStyler,
                Taught = MergeGuideFact.TaughtStyler, Intro = 51000902, InDepot = 51000905, Note = 51000922 },
            new() { PieceOf = tools => tools.Butterfly.PieceId, Introduced = MergeGuideFact.IntroducedButterfly,
                Taught = MergeGuideFact.TaughtButterfly, Intro = 51000903, InDepot = 51000906, Note = 51000923 },
            new() { PieceOf = tools => tools.MagnetPieceId, Introduced = MergeGuideFact.IntroducedMagnet,
                Taught = MergeGuideFact.TaughtMagnet, Intro = 51000904, InDepot = 51000907, Note = 51000924 }
        };

        private readonly MergeGuideParameters m_parameters;
        private readonly MergeGuideRecords m_records;
        private readonly IMergeBoardTexts m_texts;
        // 找过的示范目标，只对这一个逻辑状态成立；找过但没有目标的也记着，不重复找。
        private readonly Dictionary<Lesson, MergeToolTarget> m_targets = new();
        private IMergeQuery m_state;
        // 拖着道具时按哪一次预览说的哪一句；落点和棋盘都没变时预览不变，这句也不换。
        private MergeToolPlan m_aimed;
        private MergeGuideLine m_aimLine;
        // 轮到哪一种、是不是在示范，和这一阶段已显示的秒数；换了阶段或换了一种就从头计。
        private Lesson m_lesson;
        private bool m_demo;
        private float m_age;

        public MergeToolGuide(MergeGuideParameters parameters, MergeGuideRecords records, IMergeBoardTexts texts)
        {
            m_parameters = parameters;
            m_records = records;
            m_texts = texts;
        }

        /// <summary>现在该教的一句，没有时为空；选中着另一件道具时先让开。</summary>
        /// <param name="state">会话当前的逻辑状态，没换就沿用找过的示范目标。</param>
        /// <param name="selected">选中的格子，没有为 -1。</param>
        public MergeGuideLine Say(MergeGuideQuery query, IMergeQuery state, int selected)
        {
            if (!ReferenceEquals(m_state, state))
            {
                m_state = state;
                m_targets.Clear();
            }
            var now = query.Now;
            foreach (bool demo in new[] { false, true })
            {
                foreach (var lesson in s_lessons)
                {
                    int piece = lesson.PieceOf(query.Rules.Tools);
                    if (piece == 0 || m_records.Has(lesson.Taught) || m_records.Has(lesson.Introduced) != demo)
                        continue;
                    int cell = Find(now, piece);
                    if (cell < 0 && (demo || !now.RewardDepot.Contains(piece)))
                        continue;
                    var target = cell < 0 ? null : TargetOf(lesson, piece, query, cell);
                    if (demo && target == null)
                        continue;

                    if (m_lesson != lesson || m_demo != demo)
                        m_age = 0;
                    m_lesson = lesson;
                    m_demo = demo;
                    if (selected >= 0 && selected != cell && now.States[selected] == CellState.Normal &&
                        query.Rules.Pieces[now.Cells[selected]].Kind == PieceKind.Tool)
                        return null;
                    return demo ? SayDemo(piece, query, cell, target, chosen: selected == cell)
                        : cell < 0 ? SayInDepot(lesson, piece, query)
                        : SayNotice(lesson, piece, query, cell, target);
                }
            }
            m_lesson = null;
            return null;
        }

        /// <summary>
        /// 教着 <paramref name="said"/> 时玩家拿着一件道具：换成跟着落点的一句。拿的不是正在教的这件，或在这里松手不是这件道具的单独用法
        /// （背包、别的道具、发夹指着订单卡），或发夹、磁铁在这里没有效果时为空，信息栏由预览自己说明。
        /// </summary>
        public MergeGuideLine Follow(MergeGuideQuery query, MergeGuideLine said, MergeToolAim aim)
        {
            if (said.Focus[0] is not { Kind: MergeGuideTargetKind.Cell } from || from.Id != aim.Source)
                return null;
            if (aim.Plan != m_aimed)
            {
                m_aimed = aim.Plan;
                m_aimLine = m_aimed == null ? null : SayAim(said.Tool, query, aim);
            }
            return m_aimLine;
        }

        /// <summary>教学真的显示着又过了一帧；这一阶段停留够了就记下并返回真，之后要重新判断。</summary>
        public bool Advance(float deltaSeconds)
        {
            m_age += Math.Min(deltaSeconds, LONGEST_FRAME);
            if (m_age < (m_demo ? m_parameters.ToolDemoSeconds : m_parameters.ToolNoticeSeconds))
                return false;
            m_records.Mark(m_demo ? m_lesson.Taught : m_lesson.Introduced);
            return true;
        }

        /// <summary>玩家点了“跳过”：正在教的这一种算教完，别的不受影响。</summary>
        public void Skip() => m_records.Mark(m_lesson.Taught);

        /// <summary>引导关着时手上有的道具都算教完，包括收进背包的。</summary>
        public void MarkHeld(MergeGuideQuery query)
        {
            var now = query.Now;
            foreach (var lesson in s_lessons)
            {
                int piece = lesson.PieceOf(query.Rules.Tools);
                if (piece != 0 && (Find(now, piece) >= 0 || now.RewardDepot.Contains(piece) || now.Backpack.Contains(piece)))
                    m_records.Mark(lesson.Taught);
            }
        }

        /// <summary>引导关掉了：说明过、等着示范的都算教完，不管现在手上还有没有。</summary>
        public void MarkStarted()
        {
            foreach (var lesson in s_lessons)
            {
                if (m_records.Has(lesson.Introduced))
                    m_records.Mark(lesson.Taught);
            }
        }

        /// <summary>用过这件道具对应的记录；不是道具时为空。</summary>
        public static MergeGuideFact? TaughtBy(MergeToolSettings tools, int piece) =>
            Array.Find(s_lessons, lesson => piece != 0 && lesson.PieceOf(tools) == piece)?.Taught;

        // 棋盘普通格里的第一件，没有为 -1。
        private static int Find(IMergeQuery now, int piece)
        {
            for (int cell = 0; cell < now.Cells.Count; cell++)
            {
                if (now.Cells[cell] == piece && now.States[cell] == CellState.Normal)
                    return cell;
            }
            return -1;
        }

        private MergeToolTarget TargetOf(Lesson lesson, int piece, MergeGuideQuery query, int cell)
        {
            if (!m_targets.TryGetValue(lesson, out var target))
                m_targets[lesson] = target = MergeToolTarget.Pick(m_parameters, query.Rules, query.Now, piece, cell);
            return target;
        }

        /// <summary>
        /// 示范的一句。发夹点自己就用，和材料之间没有箭头，紧挨着也各画各的框；另两种从道具拖到目标，手指跟着滑过去。
        /// <paramref name="chosen"/> 为真时磁铁已经选中，改说点一下目标。
        /// </summary>
        private MergeGuideLine SayDemo(int piece, MergeGuideQuery query, int cell, MergeToolTarget target, bool chosen)
        {
            var tools = query.Rules.Tools;
            string goal = m_texts.PieceName(query.Now.Cells[target.Cell]);
            if (piece == tools.Butterfly.PieceId)
            {
                var tap = Line(piece, TEXT_BUTTERFLY_LEAD, TEXT_BUTTERFLY, m_texts.Text(NOTE_BUTTERFLY, goal, m_texts.PieceName(target.Result)),
                    query, Cell(cell), Cell(target.Cell));
                tap.Hand = tap.Focus[0];
                return tap;
            }

            bool magnet = piece == tools.MagnetPieceId;
            var line = magnet
                ? Line(piece, TEXT_MAGNET_LEAD, chosen ? TEXT_MAGNET_TAP : TEXT_MAGNET, m_texts.Text(NOTE_MAGNET, goal, target.Cells.Count),
                    query, Cell(cell), Cell(target.Cell))
                : Line(piece, TEXT_STYLER_LEAD, TEXT_STYLER, m_texts.Text(NOTE_STYLER), query, Cell(cell), Cell(target.Cell));
            line.Arrow = true;
            line.Hand = line.Focus[1];
            line.HandFrom = magnet && chosen ? null : line.Focus[0];
            line.LitCells = target.Cells;
            line.Area = target.Area;
            return line;
        }

        /// <summary>拖着 <paramref name="piece"/>、按 <paramref name="aim"/> 的预览说的一句，不该说时为空。发夹和磁铁高亮落点那一格，造型机高亮整个范围。</summary>
        private MergeGuideLine SayAim(int piece, MergeGuideQuery query, MergeToolAim aim)
        {
            var (now, rules, plan) = (query.Now, query.Rules, aim.Plan);
            if (aim.Target < 0 || aim.Target != aim.Source && now.Cells[aim.Target] is not 0 and var under &&
                rules.Pieces[under].Kind == PieceKind.Tool)
                return null;

            int text;
            MergeGuideTarget focus;
            if (piece == rules.Tools.StylerPieceId)
            {
                // 两台已经合为一体，不再是这件道具的单独用法。
                if (plan.Effect != MergeToolEffect.Wind)
                    return null;
                text = plan.Effective ? TEXT_AIM_STYLER
                    : MergeOrders.Reserve(rules, now).Missing.Count == 0 ? TEXT_AIM_NO_MISSING : TEXT_AIM_NO_SPARE;
                var area = plan.Wind.Area;
                focus = new MergeGuideTarget(MergeGuideTargetKind.Area, area.Top * now.Width + area.Left, area.Bottom * now.Width + area.Right);
            }
            else
            {
                if (!plan.Effective)
                    return null;
                text = piece == rules.Tools.MagnetPieceId ? TEXT_AIM_MAGNET : TEXT_AIM_BUTTERFLY;
                focus = Cell(aim.Target);
            }
            var line = Line(piece, 0, text, null, query, focus);
            line.Aiming = true;
            return line;
        }

        private MergeGuideLine SayNotice(Lesson lesson, int piece, MergeGuideQuery query, int cell, MergeToolTarget target)
        {
            var line = Line(piece, TEXT_NOTICE_LEAD, lesson.Intro, m_texts.Text(lesson.Note), query, Cell(cell));
            line.Cheer = true;
            line.Hand = target == null ? null : line.Focus[0];
            return line;
        }

        // 订单栏被滑走时看不见、也不计时，所以要滑回来。
        private MergeGuideLine SayInDepot(Lesson lesson, int piece, MergeGuideQuery query)
        {
            var line = Line(piece, lesson.InDepot, TEXT_DEPOT, m_texts.Text(NOTE_DEPOT), query, new MergeGuideTarget(MergeGuideTargetKind.Depot));
            line.KeepsInView = true;
            return line;
        }

        /// <param name="lead">上行，没有为 0。</param>
        private MergeGuideLine Line(int piece, int lead, int text, string note, MergeGuideQuery query, params MergeGuideTarget[] focus) => new()
        {
            // 造型机的范围跟着手指走，移动时仍是同一句，不重播动作。
            Key = $"Tool{piece}:{lead}:{text}:" + string.Join(",", focus.Select(target =>
                target.Kind == MergeGuideTargetKind.Area ? "Area" : $"{target.Kind}{target.Id}")),
            Lead = lead == 0 ? null : m_texts.Text(lead),
            Text = m_texts.Text(text),
            Note = note,
            NoteFirst = true,
            Tool = piece,
            Focus = focus,
            KeepClearRows = query.UsableRows()
        };

        private static MergeGuideTarget Cell(int cell) => new(MergeGuideTargetKind.Cell, cell);
    }
}
