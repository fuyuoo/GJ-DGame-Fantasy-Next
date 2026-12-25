using System;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>道具生效的整段表现：锁住整盘、推迟订单反馈、暂停棋盘音乐，按效果种类分派。</summary>
    internal sealed class MergeToolStage : MergeAsyncStage
    {
        private const int TEXT_SWEPT = 51000812;
        private const int TEXT_TWIN_MAGNET = 51000813;
        private const int TEXT_STORM = 51000814;
        private const int TEXT_HITS = 51000815;
        private const int TEXT_STORM_SWEPT = 51000816;
        private const int TEXT_STORM_GOODS = 51000817;
        // 蝴蝶的占位表现每一步停留的时长，完整表现接上后去掉。
        private const float BRIEF_STEP_SECONDS = 0.3f;

        private readonly MergeBoardUI m_board;
        private readonly MergeToolEffect m_effect;

        private MergeToolStage(MergeBoardUI board, MergeToolEffect effect)
        {
            m_board = board;
            m_effect = effect;
        }

        public override bool LocksBoard => true;
        public override bool DelaysDeliverable => true;

        /// <summary>道具指令给出整段表现，其他指令为 null。</summary>
        public static IMergeStage Of(MergeBoardUI board, MergeCommitted commit) =>
            commit.Command.Kind is MergeCommandType.UseStyler or MergeCommandType.UseMagnet or MergeCommandType.UseButterfly
                ? new MergeToolStage(board, commit.Events[0].ToolEffect)
                : null;

        protected override async UniTask PlayAsync(IMergeStageRun run)
        {
            using var music = m_board.PauseMusic();
            try
            {
                // 用掉的道具起手就不见了。
                for (int i = 0; i < run.Events.Count && run.Events[i].Kind is MergeEventKind.ToolUsed or MergeEventKind.SecondToolUsed; i++)
                    run.Land(i, MergeStageCell.Empty(run.Events[i].Source));
                await (m_effect switch
                {
                    MergeToolEffect.Wind => PlayWind(run, false),
                    MergeToolEffect.TwinWind => PlayWind(run, true),
                    MergeToolEffect.Magnet => PlayMagnet(run, G.R(TbMergePieceConfig.DataMap[m_board.Rules.Tools.MagnetPieceId].NameTextId)),
                    MergeToolEffect.TwinMagnet => PlayMagnet(run, G.R(TEXT_TWIN_MAGNET)),
                    MergeToolEffect.MagnetStorm => PlayMagnet(run, G.R(TEXT_STORM)),
                    // 完整表现由 #612、#613 换上。
                    MergeToolEffect.Butterfly or MergeToolEffect.TwinButterfly or MergeToolEffect.ButterflyMagnet => PlayBrief(run),
                    MergeToolEffect.ButterflyWind => PlayButterflyWind(run),
                    _ => throw new ArgumentOutOfRangeException(nameof(run), m_effect, "道具效果没有表现")
                });
            }
            finally
            {
                m_board.ShowToolNote(null);
            }
        }

        // 单风、双风：棋子离格时清空，飞回落地时才显示；进临时奖励仓的产物没有飞行（策划版也没有），与第一件飞出同时入仓。
        private UniTask PlayWind(IMergeStageRun run, bool dual)
        {
            var rules = m_board.Rules;
            var used = run.Events[0];
            var sweep = MergeToolSweep.Of(run.Events);
            var plan = MergeToolWindPlan.Create(rules.Width, MergeTools.WindArea(rules, used.Target, dual), used.Target, dual,
                TbMergeToolConfig.ShowSpeed, sweep.Taken, sweep.Arrivals);
            m_board.ShowToolNote(G.R(TEXT_SWEPT, sweep.Taken.Count));
            return m_board.ToolShow.PlayWind(plan, used.Piece, run.Show, run.Token,
                () => LandStored(run, sweep), () => m_board.ShowToolNote(null));
        }

        // 磁铁三种：逐轮吸合，每轮结束时换成合成结果；龙卷接着卷入、飞回，产物入仓与散开同时。信息栏跟着写连击、卷入和产物件数。
        private UniTask PlayMagnet(IMergeStageRun run, string title)
        {
            var rules = m_board.Rules;
            var used = run.Events[0];
            bool single = m_effect == MergeToolEffect.Magnet;
            var storm = m_effect == MergeToolEffect.MagnetStorm ? MergeToolSweep.Of(run.Events) : null;
            var plan = MergeToolMagnetPlan.Create(used.Target, !single, MergeToolMagnetPlan.RoundsOf(run.Events, rules.LowerLevelOf),
                storm, TbMergeToolConfig.ShowSpeed);
            // 单磁铁落点上的是第一对的合成目标，其他是第二件道具。
            int dropped = single ? plan.Moves[0].Pair.Piece : run.Events[1].Piece;
            m_board.ShowToolNote(title);
            return m_board.ToolShow.PlayMagnet(plan, rules.Tools.MagnetPieceId, used.Piece, dropped, run.Show, run.Token,
                hits => m_board.ShowToolNote(G.R(TEXT_HITS, title, hits)),
                () => m_board.ShowToolNote(G.R(TEXT_STORM_SWEPT, title, storm.Taken.Count)),
                () =>
                {
                    LandStored(run, storm);
                    m_board.ShowToolNote(G.R(TEXT_STORM_GOODS, title, storm.Goods));
                });
        }

        // 蝶加造型机：星光到达订单卡时放行那一件，进临时奖励仓的这时入仓。#612 合入时并进它的蝴蝶入口。
        private UniTask PlayButterflyWind(IMergeStageRun run)
        {
            var rules = m_board.Rules;
            var plan = MergeToolButterflyPlan.Of(rules.Width, run.Events, m_board.ShownPiece, rules.LowerLevelOf, TbMergeToolConfig.ShowSpeed);
            return m_board.ToolShow.PlayButterfly(plan, rules.Tools.Butterfly.PieceId, m_board.OrderBar, run.Show, run.Token, receipted: i =>
            {
                var fill = plan.Fills[i];
                // 补件排在事件的最后，一件一条。
                if (fill.Cell < 0)
                    run.Land(run.Events.Count - plan.Fills.Count + i);
                run.ReleaseOrder(fill.OrderId, fill.Piece);
            });
        }

        // 蝴蝶的占位：每一轮吸合、卷走、补件各为一步，直接换成那一步之后的棋盘。用掉的道具已在起手时落地。
        private static async UniTask PlayBrief(IMergeStageRun run)
        {
            var events = run.Events;
            int next = 0;
            while (next < events.Count && events[next].Kind is MergeEventKind.ToolUsed or MergeEventKind.SecondToolUsed)
                next++;
            while (next < events.Count)
            {
                await UniTask.Delay(TimeSpan.FromSeconds(BRIEF_STEP_SECONDS), cancellationToken: run.Token);
                var (kind, round) = Step(events[next]);
                for (; next < events.Count && Step(events[next]) == (kind, round); next++)
                    run.Land(next, After(events[next]));
            }
            await UniTask.Delay(TimeSpan.FromSeconds(BRIEF_STEP_SECONDS), cancellationToken: run.Token);
        }

        // 相邻事件的步相同就同时落地：吸合按轮次分，其余按种类。
        private static (MergeEventKind Kind, int Round) Step(MergeEvent item) =>
            (item.Kind, item.Kind == MergeEventKind.ToolMerged ? item.MergeRound : 0);

        // 这条事件之后涉及的格子；后面的步骤还会改它们时按它显示。
        private static MergeStageCell[] After(MergeEvent item) => item.Kind switch
        {
            MergeEventKind.ToolMerged => new[] { MergeStageCell.Empty(item.Source), new MergeStageCell(item.Target, item.Piece) },
            MergeEventKind.PieceSwept when item.SweptAway => new[] { MergeStageCell.Empty(item.Source) },
            _ => Array.Empty<MergeStageCell>()
        };

        private static void LandStored(IMergeStageRun run, MergeToolSweep sweep)
        {
            foreach (int index in sweep.Stored)
                run.Land(index);
        }
    }
}
