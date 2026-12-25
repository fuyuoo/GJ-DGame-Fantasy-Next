using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 道具棋子的整段表现，盖在棋盘格上面：风（<c>MergeToolShow.Wind.cs</c>）、磁铁（<c>MergeToolShow.Magnet.cs</c>）、
    /// 磁力龙卷（<c>MergeToolShow.Storm.cs</c>）和蝴蝶（<c>MergeToolShow.Butterfly.cs</c>）共用各层。
    /// 一条线性补间推进时间，每帧按时间算出全部画面，排期在 <see cref="MergeToolWindPlan"/>、<see cref="MergeToolMagnetPlan"/>
    /// 与 <see cref="MergeToolButterflyPlan"/>。
    /// 只画表现：格子内容到时经 <c>show</c> 回调交给调用方改中间棋盘。节点引用来自 <c>MergeToolShow_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeToolShow
    {
        private const float CELL = MergeToolWindPlan.CELL;
        private const float TAU = Mathf.PI * 2;

        // 白、金两色粒子（MergeToolSparks）也用。
        internal static readonly Color32 s_white = new(255, 255, 255, 255);
        private static readonly Color32 s_pink = new(255, 57, 147, 255);
        internal static readonly Color32 s_gold = new(255, 208, 40, 255);
        private static readonly Color32 s_blue = new(82, 222, 255, 255);
        private static readonly Color32 s_purple = new(173, 102, 255, 255);

        /// <summary>到 <see cref="Time"/> 时把一格换成 <see cref="Piece"/>，0 为清空。</summary>
        private readonly struct Step
        {
            public readonly float Time;
            public readonly int Cell;
            public readonly int Piece;

            public Step(float time, int cell, int piece)
            {
                Time = time;
                Cell = cell;
                Piece = piece;
            }
        }

        private readonly List<Step> m_steps = new();
        // 三股风：双风的粉、青两股和主风眼；另一份按上下叠放的次序排。
        private readonly List<MergeToolEyeView> m_eyes = new();
        private readonly List<MergeToolEyeView> m_eyeOrder = new();
        private int m_columns;
        private int m_rows;
        // 各层从下到上：底光、起风的道具、（三股风）、柔光与电弧、静止的棋子、飞行的棋子、蝴蝶、亮点、（粒子）、
        // 补上的棋子的光环、收尾的棋子、飞向订单的星光。
        private MergeToolPaint m_under;
        private MergeToolPieceLayer m_arrival;
        private MergeToolPaint m_glow;
        private MergeToolPieceLayer m_pieces;
        private MergeToolPieceLayer m_movers;
        private MergeToolWings m_wings;
        private MergeToolPaint m_top;
        private MergeToolPaint m_halo;
        private MergeToolPieceLayer m_finish;
        private MergeToolPaint m_stars;
        private MergeToolSparks m_sparks;
        private MergeIconCache m_icons;
        // 聚焦订单时临时排到最上面的两层：表现自己和压暗层；表现平时裁在棋盘内。
        private Canvas m_canvas;
        private Canvas m_veilCanvas;
        private RectMask2D m_mask;
        private Vector4 m_maskHome;
        private Outline m_labelLine;
        private readonly List<MergeStageCell> m_due = new();
        private Action<MergeStageCell[]> m_show;
        private int m_nextStep;
        private Vector2 m_stageHome;
        private bool m_closing;

        /// <summary>在播。</summary>
        internal bool Playing => gameObject.activeSelf && !m_warming;

        /// <summary>这一帧的取证数据：矢量层与风柱的顶点数、活着的粒子数。</summary>
        internal (int Vertices, int Particles) Load
        {
            get
            {
                int vertices = m_under.VertexCount + m_glow.VertexCount + m_top.VertexCount + m_halo.VertexCount + m_stars.VertexCount;
                foreach (var eye in m_eyes)
                    vertices += eye.VertexCount;
                return (vertices, m_sparks.Count);
            }
        }

        protected override void OnCreate()
        {
            m_under = m_rectToolUnder.GetComponent<MergeToolPaint>();
            m_glow = m_rectToolGlow.GetComponent<MergeToolPaint>();
            m_top = m_rectToolTop.GetComponent<MergeToolPaint>();
            m_halo = m_rectToolHalo.GetComponent<MergeToolPaint>();
            m_stars = m_rectToolStars.GetComponent<MergeToolPaint>();
            m_wings = m_rectToolWings.GetComponent<MergeToolWings>();
            m_canvas = gameObject.GetComponent<Canvas>();
            m_veilCanvas = m_imgToolVeil.GetComponent<Canvas>();
            m_mask = m_rectToolStage.GetComponent<RectMask2D>();
            m_maskHome = m_mask.padding;
            m_butterflySettings = GameModule.ResourceModule.LoadAsset<MergeButterflyShowSettings>(nameof(MergeButterflyShowSettings));
            m_sparks = m_rectToolSparks.GetComponent<MergeToolSparks>();
            // 三层描边里的第一层是紧贴字的亮边，外面两层是深色。
            m_labelLine = m_textToolCombo.GetComponent<Outline>();
            m_stageHome = m_rectToolStage.anchoredPosition;
            m_stageScale = m_rectToolStage.localScale;
            m_imgToolPiece.gameObject.SetActive(false);
            gameObject.SetActive(false);
        }

        /// <summary>由棋盘页在创建后调用一次。</summary>
        /// <param name="icons">棋盘页的图标缓存。</param>
        /// <param name="columns">棋盘列数。</param>
        /// <param name="rows">棋盘行数。</param>
        internal void Initialize(MergeIconCache icons, int columns, int rows)
        {
            m_icons = icons;
            m_columns = columns;
            m_rows = rows;
            m_arrival = new MergeToolPieceLayer(m_rectToolArrival, m_imgToolPiece, icons);
            m_pieces = new MergeToolPieceLayer(m_rectToolPieces, m_imgToolPiece, icons);
            m_movers = new MergeToolPieceLayer(m_rectToolMovers, m_imgToolPiece, icons);
            m_finish = new MergeToolPieceLayer(m_rectToolFinish, m_imgToolPiece, icons);
            foreach (var root in new[] { m_itemToolEye0, m_itemToolEye1, m_itemToolEye2 })
            {
                var eye = CreateWidget<MergeToolEyeView>(root);
                eye.Initialize(m_imgToolPiece, icons);
                m_eyes.Add(eye);
                m_eyeOrder.Add(eye);
            }
        }

        // 推进到终点或取消都会收起；取消时抛出，由调用方按最终状态重画棋盘。
        private async UniTask Run(float seconds, Action<float> evaluate, Action<MergeStageCell[]> show, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            m_show = show;
            m_nextStep = 0;
            // 节点在开棋盘时就建好，播放时盖过之后加进来的节点。
            transform.SetAsLastSibling();
            gameObject.SetActive(true);
            var done = new UniTaskCompletionSource();
            DOVirtual.Float(0, seconds, seconds, time => evaluate(time)).SetEase(Ease.Linear)
                .SetTarget(this).SetLink(gameObject).OnKill(() =>
                {
                    // 关页不算播完：等棋盘页随后取消，否则会去刷新正在销毁的棋盘。
                    if (!m_closing)
                        done.TrySetResult();
                });
            try
            {
                evaluate(0);
                // 取消时先结束等待，由 Stop 杀补间：在补间自己的 OnKill 里再杀一次，DOTween 会报越界。
                using (token.Register(() => done.TrySetResult()))
                    await done.Task;
                token.ThrowIfCancellationRequested();
            }
            finally
            {
                if (!IsDestroyed)
                    Stop();
            }
        }

        /// <summary>停下并收起全部画面与声音；没在播时不变。</summary>
        internal void Stop()
        {
            DOTween.Kill(this);
            m_sound?.Stop();
            m_sound = null;
            m_sparks.Clear();
            m_steps.Clear();
            m_warming = false;
            m_rectToolStage.anchoredPosition = m_stageHome;
            m_rectToolStage.localScale = m_stageScale;
            CarryInFront(false);
            foreach (var eye in m_eyes)
                eye.Hide();
            m_textToolCombo.gameObject.SetActive(false);
            foreach (var label in m_fillLabels)
                label.gameObject.SetActive(false);
            EndFocus();
            gameObject.SetActive(false);
        }

        // 关页：声音不随节点销毁。
        protected override void OnDestroy()
        {
            m_closing = true;
            DOTween.Kill(this);
            m_sound?.Stop();
            ReleaseClips();
            if (m_butterflySettings != null)
                GameModule.ResourceModule.UnloadAsset(m_butterflySettings);
            m_butterflySettings = null;
        }

        private void BeginFrame()
        {
            m_under.Begin();
            m_arrival.Begin();
            m_glow.Begin();
            m_pieces.Begin();
            m_movers.Begin();
            m_wings.Begin();
            m_top.Begin();
            m_halo.Begin();
            m_finish.Begin();
            m_stars.Begin();
        }

        private void EndFrame()
        {
            m_under.End();
            m_arrival.End();
            m_glow.End();
            m_pieces.End();
            m_movers.End();
            m_wings.End();
            m_top.End();
            m_halo.End();
            m_finish.End();
            m_stars.End();
        }

        // 把到时的格子变化按先后交给调用方。
        private void AdvanceSteps(float time)
        {
            // 同一帧的一起交出去：每交一次整盘重画一遍，换轮时有几十格。
            while (m_nextStep < m_steps.Count && m_steps[m_nextStep].Time <= time)
            {
                var step = m_steps[m_nextStep++];
                m_due.Add(step.Piece == 0 ? MergeStageCell.Empty(step.Cell) : new MergeStageCell(step.Cell, step.Piece));
            }
            if (m_due.Count == 0)
                return;
            var cells = m_due.ToArray();
            m_due.Clear();
            m_show(cells);
        }

        private Vector2 Center(int cell) => new((cell % m_columns + 0.5f) * CELL, (cell / m_columns + 0.5f) * CELL);
    }
}
