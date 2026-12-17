using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>开局入场里一颗棋子的排期：格子序号与起始延迟（秒）。</summary>
    internal readonly struct MergeBoardIntroStep
    {
        public readonly int Cell;
        public readonly float Delay;

        public MergeBoardIntroStep(int cell, float delay)
        {
            Cell = cell;
            Delay = delay;
        }
    }

    /// <summary>
    /// 开局入场的排期与表现参数（spec #481 入场计划）。不依赖 Unity，缓动曲线由入场部件决定（棋子、订单卡 OutBack，顶栏 OutQuad）。
    /// 参与入场的格子：有棋子且没被遮罩盖住，即 Normal、Bubble、HalfMask；Empty 与三种遮罩格不入场。
    /// 顺序按格子序号从小到大（上到下、同行左到右）。第一颗延迟 <see cref="FIRST_DELAY"/>，之后每颗错峰 <see cref="STAGGER"/>，
    /// 棋子多时错峰自动缩小，保证最后一颗弹出结束不晚于 <see cref="TOTAL_LIMIT"/>。
    /// </summary>
    internal static class MergeBoardIntroPlan
    {
        /// <summary>第一颗棋子的起始延迟。</summary>
        internal const float FIRST_DELAY = 0.15f;
        /// <summary>相邻两颗棋子的起始间隔上限。</summary>
        internal const float STAGGER = 0.03f;
        /// <summary>单颗棋子缩放 0 到 1 的时长。</summary>
        internal const float PIECE_SECONDS = 0.25f;
        /// <summary>整段棋子入场（含最后一颗弹出结束）的时长上限。</summary>
        internal const float TOTAL_LIMIT = 0.8f;
        /// <summary>订单卡的起始延迟、单张弹出时长与错峰（弹出时长与错峰同换天入场）。</summary>
        internal const float ORDER_DELAY = 0.1f;
        internal const float ORDER_SECONDS = 0.3f;
        internal const float ORDER_STAGGER = 0.08f;
        /// <summary>顶栏从屏外滑到原位的起始延迟与时长。</summary>
        internal const float TOP_BAR_DELAY = 0f;
        internal const float TOP_BAR_SECONDS = 0.3f;

        /// <summary>
        /// “穿透”转场的棋盘一侧（spec #481 转场调整）：窗口根节点从 <see cref="ENTRY_SCALE"/> 倍收到 1:1，黑色遮罩从 <see cref="ENTRY_DIM"/> 的不透明度淡到 0，
        /// 与入场同帧起、<see cref="ENTRY_SECONDS"/> 内完成。表现参数。
        /// </summary>
        internal const float ENTRY_SCALE = 1.12f;
        internal const float ENTRY_DIM = 0.5f;
        internal const float ENTRY_SECONDS = 0.55f;

        // 最后一颗允许的最大起始延迟；直接取差值会带浮点误差，用显式常量保证“延迟 + 弹出时长”不超上限。
        private const float LAST_START_LIMIT = TOTAL_LIMIT - PIECE_SECONDS;

        /// <summary>入场的格子是否参与：有棋子，且格子状态不是 Empty 或遮罩。</summary>
        internal static bool Enters(in MergeCellView cell) =>
            cell.Piece != 0 && cell.State is CellState.Normal or CellState.Bubble or CellState.HalfMask;

        /// <summary>按棋盘格显示参数排出入场的棋子；没有棋子时为空。</summary>
        internal static List<MergeBoardIntroStep> Build(IReadOnlyList<MergeCellView> cells)
        {
            var steps = new List<MergeBoardIntroStep>();
            int count = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                if (Enters(cells[i]))
                    count++;
            }

            float stagger = count > 1 ? Math.Min(STAGGER, (LAST_START_LIMIT - FIRST_DELAY) / (count - 1)) : 0f;
            int order = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                if (!Enters(cells[i]))
                    continue;

                steps.Add(new MergeBoardIntroStep(i, Math.Min(FIRST_DELAY + order++ * stagger, LAST_START_LIMIT)));
            }
            return steps;
        }
    }
}
