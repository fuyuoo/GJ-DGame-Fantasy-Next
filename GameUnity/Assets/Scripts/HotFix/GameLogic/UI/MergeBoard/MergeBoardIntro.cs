using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的开局入场（spec #481）：管棋子、订单卡与顶栏，让它们能被藏起来、按 <see cref="MergeBoardIntroPlan"/> 播放、跳到终态、收尾。
    /// 状态：未启用（<see cref="Phase.Off"/>）、藏起来（<see cref="Phase.Hidden"/>）、播放中（<see cref="Phase.Playing"/>），终态等于没有入场时的显示。
    /// 缩放的节点：格子里棋子所在的外层节点与该格的订单底板（跟着棋子同延迟同缩放）、订单卡的根节点；顶栏改自身位移。
    /// 棋子外层节点的缩放另有三处会改，结束时都回到 1 倍：合成回弹（棋子留在格子里）、拿起、合成吸引；点按、落地、飞入、提示只缩放里面的图标。
    /// 挂在飞行层的棋子（<see cref="MergeBoardCell.Detached"/>：拖动、收拢、飞入、合成吸引在播或复位中）连同该格底板，入场都不动：
    /// 不藏、不弹出、终态也不写。入场期间界面逻辑每帧停掉合成吸引，棋子补间复位后挂回格子、回到 1 倍；这时还在藏起来阶段的，
    /// 由下一次 <see cref="Keep"/> 压回起点，已在播放的直接按原大小显示，不补弹出。
    /// 播放时棋盘窗口根节点还从略放大、压暗收到 1:1（“穿透”转场的棋盘一侧，参数见 <see cref="MergeBoardIntroPlan"/>），压暗用临时的黑色遮罩，结束时都复位。
    /// 补间只改显示，用自己的 target，不与飞入、收拢共用，窗口销毁时随 SetLink 回收。
    /// 藏起来阶段不响应切后台与快照恢复（<see cref="Skip"/> 只重新压住显示），只有 <see cref="Finish"/> 才把它收到终态。
    /// </summary>
    internal sealed class MergeBoardIntro : IDisposable
    {
        internal enum Phase
        {
            Off,
            Hidden,
            Playing
        }

        private readonly GameObject m_host;
        private readonly MergeBoardGrid m_grid;
        private readonly MergeOrderBar m_orders;
        private readonly RectTransform m_topBar;
        private readonly RectTransform m_design;
        private readonly RectTransform[] m_lowest;
        private readonly Func<MergeBoardViewData> m_data;
        // 棋盘页第一次显示前没有显示参数：按没有格子、没有订单处理。
        private static readonly MergeBoardViewData s_none = new();
        // 顶栏的静止位置，与藏起来时在屏外上方的位移量；藏起来时量取。
        private Vector2 m_topRest;
        private float m_topShift;
        private Sequence m_playing;
        private Image m_dim;
        private UniTaskCompletionSource m_done;

        /// <param name="host">棋盘页窗口对象：补间绑定它。</param>
        /// <param name="grid">棋盘格，取各格的棋子节点与订单底板。</param>
        /// <param name="orders">订单栏，取订单卡根节点。</param>
        /// <param name="topBar">顶栏。</param>
        /// <param name="design">窗口的 Design 节点：顶栏位移量取到它的顶边。</param>
        /// <param name="lowest">顶栏里靠下的触点（经营日头像、GM 按钮、应援礼盒）：位移后它们的底边都在设计区域之外。</param>
        /// <param name="data">最近一次的棋盘显示参数。</param>
        public MergeBoardIntro(GameObject host, MergeBoardGrid grid, MergeOrderBar orders, RectTransform topBar, RectTransform design,
            RectTransform[] lowest, Func<MergeBoardViewData> data)
        {
            m_host = host;
            m_grid = grid;
            m_orders = orders;
            m_topBar = topBar;
            m_design = design;
            m_lowest = lowest;
            m_data = data;
        }

        public Phase State { get; private set; }

        /// <summary>没有在藏起来或播放；棋盘页的 <c>Idle</c> 以它为条件。</summary>
        public bool Idle => State == Phase.Off;

        /// <summary>第 <paramref name="cell"/> 格的棋子节点（格子里棋子所在的外层节点）。</summary>
        public RectTransform PieceNode(int cell) => m_grid.Cell(cell).Item;

        /// <summary>第 <paramref name="cell"/> 格的订单底板节点。</summary>
        public RectTransform BadgeNode(int cell) => m_grid.Cell(cell).OrderBadge;

        /// <summary>当前订单卡的根节点，按订单顺序。</summary>
        public IReadOnlyList<RectTransform> OrderNodes => m_orders.CardBodies(Data);

        private MergeBoardViewData Data => m_data() ?? s_none;

        public override string ToString() => nameof(MergeBoardIntro);

        /// <summary>藏起来：棋子、订单卡缩放为 0，顶栏移到屏外上方；之后的刷新不会把它们放出来。已在藏起来或播放中时不动。</summary>
        public void Hide()
        {
            if (State != Phase.Off)
                return;

            m_topRest = m_topBar.anchoredPosition;
            m_topShift = 0f;
            foreach (var node in m_lowest)
                m_topShift = Mathf.Max(m_topShift,
                    m_design.rect.yMax - m_design.InverseTransformPoint(node.TransformPoint(node.rect.min)).y);
            State = Phase.Hidden;
            Keep();
        }

        /// <summary>藏起来阶段把新出现的棋子、订单卡也压回起点；其他阶段不动。每次刷新和每帧调用。</summary>
        public void Keep()
        {
            if (State != Phase.Hidden)
                return;

            var data = Data;
            if (data.Cells.Length == m_grid.CellCount)
            {
                for (int i = 0; i < data.Cells.Length; i++)
                    SetPiece(i, MergeBoardIntroPlan.Enters(data.Cells[i]) ? Vector3.zero : Vector3.one);
            }
            foreach (var card in m_orders.CardBodies(data))
            {
                // 订单变为可交付的抖动、换天的弹出也改它的缩放：藏起来期间一并停掉，由入场接手。
                DOTween.Kill(card);
                card.localScale = Vector3.zero;
            }
            m_topBar.anchoredPosition = m_topRest + Vector2.up * m_topShift;
        }

        /// <summary>
        /// 播放：按入场计划给棋子排期，订单卡依次弹出，顶栏滑入；返回“入场完成”信号，播完、被跳到终态、补间被杀、棋盘销毁任一发生时都完成。
        /// 没有藏起来时直接完成，已在播放时返回同一个信号。
        /// </summary>
        public UniTask Play()
        {
            if (State == Phase.Playing)
                return m_done.Task;
            if (State == Phase.Off)
                return UniTask.CompletedTask;

            Keep();
            var data = Data;
            var sequence = DOTween.Sequence().SetTarget(this).SetLink(m_host);
            sequence.Insert(0f, PlayEntry());
            if (data.Cells.Length == m_grid.CellCount)
            {
                foreach (var step in MergeBoardIntroPlan.Build(data.Cells))
                {
                    var cell = m_grid.Cell(step.Cell);
                    // 与 SetPiece 一致：挂在飞行层的棋子不动。
                    if (cell.Item == null || cell.Detached)
                        continue;

                    sequence.Insert(step.Delay, Pop(cell.Item, MergeBoardIntroPlan.PIECE_SECONDS));
                    sequence.Insert(step.Delay, Pop(cell.OrderBadge, MergeBoardIntroPlan.PIECE_SECONDS));
                }
            }
            int order = 0;
            foreach (var card in m_orders.CardBodies(data))
                sequence.Insert(MergeBoardIntroPlan.ORDER_DELAY + order++ * MergeBoardIntroPlan.ORDER_STAGGER,
                    Pop(card, MergeBoardIntroPlan.ORDER_SECONDS));
            sequence.Insert(MergeBoardIntroPlan.TOP_BAR_DELAY,
                m_topBar.DOAnchorPosY(m_topRest.y, MergeBoardIntroPlan.TOP_BAR_SECONDS).SetEase(Ease.OutQuad));

            var done = m_done = new UniTaskCompletionSource();
            sequence.OnKill(() =>
            {
                if (m_playing == sequence)
                    ToRest();
                done.TrySetResult();
            });
            m_playing = sequence;
            State = Phase.Playing;
            return done.Task;
        }

        /// <summary>棋盘页的“跳到终态”（切后台、快照恢复、关页）：播放中立即收到终态；藏起来阶段不响应，只把显示压回起点。</summary>
        public void Skip()
        {
            if (State == Phase.Playing)
                Finish();
            else
                Keep();
        }

        /// <summary>收尾：藏起来或播放中一律收到终态；未启用时无操作。</summary>
        public void Finish()
        {
            if (State == Phase.Playing)
                m_playing.Kill();
            else if (State == Phase.Hidden)
                ToRest();
        }

        /// <summary>棋盘页销毁：收到终态并完成信号，之后不再响应。</summary>
        public void Dispose() => Finish();

        // 穿透转场的棋盘一侧：窗口根节点从略放大收到 1:1，同时盖一层黑色遮罩淡去。窗口根节点的 CanvasGroup 归框架管显隐，不动它。
        private Tween PlayEntry()
        {
            var root = (RectTransform)m_host.transform;
            root.localScale = Vector3.one * MergeBoardIntroPlan.ENTRY_SCALE;
            var dim = new GameObject("IntroDim", typeof(RectTransform), typeof(Image)) { layer = m_host.layer };
            var rect = (RectTransform)dim.transform;
            rect.SetParent(root, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.SetAsLastSibling();
            m_dim = dim.GetComponent<Image>();
            m_dim.raycastTarget = false;
            m_dim.color = new Color(0f, 0f, 0f, MergeBoardIntroPlan.ENTRY_DIM);
            return DOTween.Sequence()
                .Insert(0f, root.DOScale(1f, MergeBoardIntroPlan.ENTRY_SECONDS).SetEase(Ease.OutCubic))
                .Insert(0f, m_dim.DOFade(0f, MergeBoardIntroPlan.ENTRY_SECONDS).SetEase(Ease.OutQuad));
        }

        private static Tween Pop(Transform node, float seconds) => node.DOScale(1f, seconds).SetEase(Ease.OutBack);

        private void SetPiece(int cell, Vector3 scale)
        {
            var piece = m_grid.Cell(cell);
            // 挂在飞行层的棋子（见类注释）缩放按显示大小换算过，不动它。
            if (piece.Item == null || piece.Detached)
                return;

            piece.Item.localScale = scale;
            piece.OrderBadge.localScale = scale;
        }

        // 终态：棋子、订单底板、订单卡缩放回 1，顶栏精确回到静止位置，窗口根节点缩放回 1、遮罩移除。补间被杀时棋盘页可能已在销毁，逐个核对节点还在。
        private void ToRest()
        {
            m_playing = null;
            State = Phase.Off;
            var data = Data;
            if (data.Cells.Length == m_grid.CellCount)
            {
                for (int i = 0; i < data.Cells.Length; i++)
                    SetPiece(i, Vector3.one);
            }
            foreach (var card in m_orders.CardBodies(data))
            {
                if (card != null)
                    card.localScale = Vector3.one;
            }
            if (m_topBar != null)
                m_topBar.anchoredPosition = m_topRest;
            if (m_dim != null)
                UnityEngine.Object.Destroy(m_dim.gameObject);
            m_dim = null;
            if (m_host != null)
                m_host.transform.localScale = Vector3.one;
        }
    }
}
