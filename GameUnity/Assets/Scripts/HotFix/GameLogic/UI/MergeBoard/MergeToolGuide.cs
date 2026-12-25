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
    /// 新增一种道具的示范：在 <see cref="FindTarget"/> 选目标，在 <see cref="SayDemo"/> 写它的一句。
    /// </summary>
    internal sealed class MergeToolGuide
    {
        private const int TEXT_NOTICE_LEAD = 51000901;
        private const int TEXT_DEPOT = 51000908;
        private const int TEXT_BUTTERFLY_LEAD = 51000909;
        private const int TEXT_BUTTERFLY = 51000910;
        // 底部信息栏的说明。
        private const int NOTE_DEPOT = 51000921;
        private const int NOTE_BUTTERFLY = 51000926;

        /// <summary>一种道具的教学内容，不随棋盘变化。</summary>
        private sealed class Lesson
        {
            public Func<MergeToolSettings, int> PieceOf;
            public MergeGuideFact Introduced, Taught;
            /// <summary>说明用途的下行；只在临时奖励仓里时的上行；说明时信息栏的一句。</summary>
            public int Intro, InDepot, Note;
        }

        /// <summary>示范要用的目标。</summary>
        private sealed class Target
        {
            public int Cell;
            /// <summary>用下去得到的棋子。</summary>
            public int Result;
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
        private readonly Dictionary<Lesson, Target> m_targets = new();
        private IMergeQuery m_state;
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
                    return demo ? SayDemo(piece, now, cell, target)
                        : cell < 0 ? SayInDepot(lesson, piece)
                        : SayNotice(lesson, piece, cell, target);
                }
            }
            m_lesson = null;
            return null;
        }

        /// <summary>教学真的显示着又过了一帧；这一阶段停留够了就记下并返回真，之后要重新判断。</summary>
        public bool Advance(float deltaSeconds)
        {
            m_age += deltaSeconds;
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

        private Target TargetOf(Lesson lesson, int piece, MergeGuideQuery query, int cell)
        {
            if (!m_targets.TryGetValue(lesson, out var target))
                m_targets[lesson] = target = FindTarget(piece, query, cell);
            return target;
        }

        /// <summary>
        /// 选 <paramref name="cell"/> 上这件道具最值得示范的目标，与真正使用的结果一致；没有能用的目标时为空，不示范、一直等着。
        /// 蝴蝶发夹取点它时自动补的第一件。造型机和磁铁还没有选目标（#622），先一直等着。
        /// </summary>
        private static Target FindTarget(int piece, MergeGuideQuery query, int cell)
        {
            if (piece != query.Rules.Tools.Butterfly.PieceId)
                return null;
            var plan = MergeTools.PlanButterfly(query.Rules, query.Now, cell, cell);
            return plan.Effective ? new Target { Cell = plan.Fills[0].Source, Result = plan.Fills[0].PieceId } : null;
        }

        /// <summary>示范的一句。目前只有蝴蝶发夹走到这里：发夹和材料没有箭头，紧挨着也各画各的框。</summary>
        private MergeGuideLine SayDemo(int piece, IMergeQuery now, int cell, Target target)
        {
            var line = Line(piece, TEXT_BUTTERFLY_LEAD, TEXT_BUTTERFLY,
                m_texts.Text(NOTE_BUTTERFLY, m_texts.PieceName(now.Cells[target.Cell]), m_texts.PieceName(target.Result)),
                Cell(cell), Cell(target.Cell));
            line.Hand = line.Focus[0];
            return line;
        }

        private MergeGuideLine SayNotice(Lesson lesson, int piece, int cell, Target target)
        {
            var line = Line(piece, TEXT_NOTICE_LEAD, lesson.Intro, m_texts.Text(lesson.Note), Cell(cell));
            line.Cheer = true;
            line.Hand = target == null ? null : line.Focus[0];
            return line;
        }

        // 订单栏被滑走时看不见、也不计时，所以要滑回来。
        private MergeGuideLine SayInDepot(Lesson lesson, int piece)
        {
            var line = Line(piece, lesson.InDepot, TEXT_DEPOT, m_texts.Text(NOTE_DEPOT), new MergeGuideTarget(MergeGuideTargetKind.Depot));
            line.KeepsInView = true;
            return line;
        }

        private MergeGuideLine Line(int piece, int lead, int text, string note, params MergeGuideTarget[] focus) => new()
        {
            Key = $"Tool{piece}:{lead}:{text}:" + string.Join(",", focus.Select(target => $"{target.Kind}{target.Id}")),
            Lead = m_texts.Text(lead),
            Text = m_texts.Text(text),
            Note = note,
            NoteFirst = true,
            Tool = piece,
            Focus = focus
        };

        private static MergeGuideTarget Cell(int cell) => new(MergeGuideTargetKind.Cell, cell);
    }
}
