using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>道具生效的整段表现：锁住整盘、推迟订单反馈、暂停棋盘音乐，按效果种类分派。</summary>
    internal sealed class MergeToolStage : MergeAsyncStage
    {
        private const int TEXT_SWEPT = 51000812;
        // 占位表现每一步停留的时长，完整表现接上后去掉。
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
            await (m_effect switch
            {
                MergeToolEffect.Wind => PlayWind(run, false),
                MergeToolEffect.TwinWind => PlayWind(run, true),
                // 完整表现由 #586 换上。
                MergeToolEffect.Magnet or MergeToolEffect.TwinMagnet or MergeToolEffect.MagnetStorm => PlayBrief(run),
                // 完整表现由 #612、#613 换上。
                MergeToolEffect.Butterfly or MergeToolEffect.TwinButterfly or MergeToolEffect.ButterflyWind
                    or MergeToolEffect.ButterflyMagnet => PlayBrief(run),
                _ => throw new ArgumentOutOfRangeException(nameof(run), m_effect, "道具效果没有表现")
            });
        }

        // 单风、双风：棋子离格时清空，飞回落地时才显示；进临时奖励仓的产物没有飞行（策划版也没有），与第一件飞出同时入仓。
        private async UniTask PlayWind(IMergeStageRun run, bool dual)
        {
            var rules = m_board.Rules;
            var used = run.Events[0];
            var sweep = MergeToolSweep.Of(run.Events);
            var plan = MergeToolWindPlan.Create(rules.Width, rules.Height, used.Target, dual,
                dual ? rules.Tools.TwinWindColumns : rules.Tools.WindRadius, dual ? rules.Tools.TwinWindRows : rules.Tools.WindRadius,
                TbMergeToolConfig.ShowSpeed, sweep.Taken, sweep.Arrivals);
            for (int i = 0; i < (dual ? 2 : 1); i++)
                run.Land(i, MergeStageCell.Empty(run.Events[i].Source));
            try
            {
                m_board.ShowToolNote(G.R(TEXT_SWEPT, sweep.Taken.Count));
                await m_board.ToolShow.PlayWind(plan, used.Piece,
                    (cell, piece) => run.Show(piece == 0 ? MergeStageCell.Empty(cell) : new MergeStageCell(cell, piece)), run.Token,
                    () =>
                    {
                        foreach (int index in sweep.Stored)
                            run.Land(index);
                    },
                    () => m_board.ShowToolNote(null));
            }
            finally
            {
                m_board.ShowToolNote(null);
            }
        }

        // 占位：道具消失、每一轮吸合、卷走、产物落地、蝴蝶补件各为一步，直接换成那一步之后的棋盘。
        private static async UniTask PlayBrief(IMergeStageRun run)
        {
            var events = run.Events;
            for (int next = 0; next < events.Count;)
            {
                int step = Step(events[next]);
                for (; next < events.Count && Step(events[next]) == step; next++)
                    run.Land(next, After(events[next]));
                await UniTask.Delay(TimeSpan.FromSeconds(BRIEF_STEP_SECONDS), cancellationToken: run.Token);
            }
        }

        // 相邻事件的步号相同就同时落地：吸合按轮次为正数，其余按事件种类为负数，互不相同。
        private static int Step(MergeEvent item) => item.Kind switch
        {
            MergeEventKind.SecondToolUsed => -(int)MergeEventKind.ToolUsed,
            MergeEventKind.ToolMerged => item.MergeRound,
            _ => -(int)item.Kind
        };

        // 这条事件之后涉及的格子；后面的步骤还会改它们时按它显示。
        private static MergeStageCell[] After(MergeEvent item) => item.Kind switch
        {
            MergeEventKind.ToolMerged => new[] { MergeStageCell.Empty(item.Source), new MergeStageCell(item.Target, item.Piece) },
            MergeEventKind.PieceSwept when !item.SweptAway => Array.Empty<MergeStageCell>(),
            MergeEventKind.ToolProduced or MergeEventKind.ButterflyFilled => Array.Empty<MergeStageCell>(),
            _ => new[] { MergeStageCell.Empty(item.Source) }
        };
    }
}
