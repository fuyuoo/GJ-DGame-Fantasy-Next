using System;
using System.Collections.Generic;
using DG.Tweening;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的棋盘格：按棋盘宽高创建格子 Widget、按格显示、选中框移动与呼吸、点按与拿起跟手（手势见 <see cref="MergeBoardPointer"/>，
    /// 结果转给界面逻辑）。拥有的节点由窗口的生成字段传入：<c>m_gridBoard</c> 及其格子、选中框 <c>m_tfChoose</c> 与 <c>m_tfChooseFrame</c>；
    /// 拖动中的棋子临时挂到窗口给出的飞行层。
    /// </summary>
    internal sealed class MergeBoardGrid : IDisposable
    {
        // 来源 ItemBoardChooseFrame：选中框基础缩放 1.5，每段 15/30 秒，依次线性放到 1.15 倍、停、收回、停，循环。
        private const float CHOOSE_SCALE = 1.5f;
        private const float CHOOSE_BREATH = 1.15f;
        private const float CHOOSE_PHASE_SECONDS = 15f / 30f;

        private readonly UIBase m_owner;
        private readonly GridLayoutGroup m_gridBoard;
        private readonly Transform m_tfChoose;
        private readonly Transform m_tfChooseFrame;
        private readonly RectTransform m_tfFly;
        private readonly Transform m_tfBag;
        private readonly MergeBoardViewLogic m_viewLogic;
        private readonly MergeBoardPointer m_pointer;
        private readonly MergeIconCache m_icons;
        private readonly Sprite[] m_maskPatterns;
        private readonly Sprite m_maskCorner;
        private readonly List<MergeBoardCell> m_cells = new();
        // 每格上次显示的内容、充能比例和订单底板；格子新建后为空，第一次必定显示。
        private MergeCellView?[] m_shownCells;
        private float[] m_shownCharges;
        private MergeOrderBadge?[] m_shownBadges;
        private int m_columns;
        private int m_selected = -1;

        /// <param name="owner">棋盘页窗口：格子 Widget 挂在它下面。</param>
        /// <param name="board">棋盘格的布局节点，格子按列数排在它下面。</param>
        /// <param name="choose">选中框，移到选中的格子上。</param>
        /// <param name="chooseFrame">选中框里呼吸缩放的框图。</param>
        /// <param name="flyLayer">飞行层，拖动中的棋子画在其他格子上面。</param>
        /// <param name="bag">背包按钮：棋子拖到它上面是入包。</param>
        /// <param name="icons">棋盘页的图标缓存：棋子图标同步取图，落地当帧就有图。</param>
        /// <param name="maskPatterns">普通遮罩沿棋盘对角线交替显示的音乐图案。</param>
        /// <param name="maskCorner">左上角的圆角遮罩底板，其他角通过镜像复用。</param>
        public MergeBoardGrid(UIBase owner, GridLayoutGroup board, Transform choose, Transform chooseFrame,
            Transform flyLayer, Transform bag, MergeBoardViewLogic viewLogic, MergeIconCache icons, Sprite[] maskPatterns,
            Sprite maskCorner)
        {
            m_icons = icons;
            m_maskPatterns = maskPatterns;
            m_maskCorner = maskCorner;
            m_owner = owner;
            m_gridBoard = board;
            m_tfChoose = choose;
            m_tfChooseFrame = chooseFrame;
            m_tfFly = (RectTransform)flyLayer;
            m_tfBag = bag;
            m_viewLogic = viewLogic;
            m_pointer = new MergeBoardPointer(viewLogic);
        }

        /// <summary>第 <paramref name="index"/> 格。</summary>
        public MergeBoardCell Cell(int index) => m_cells[index];

        /// <summary>每帧推进拿起棋子的跟手平滑（不受时间缩放影响）。</summary>
        public void Tick(float unscaledDeltaTime)
        {
            if (m_pointer.Lifted)
                m_cells[m_pointer.Cell].FollowDrag(unscaledDeltaTime);
        }

        /// <summary>切后台或恢复快照时，中断未松手的手势并收起格子的一次性特效。</summary>
        public void StopCellEffects()
        {
            EndDrag();
            foreach (var cell in m_cells)
                cell.StopEffects();
        }

        /// <summary>按格比较上次显示的内容，只重新显示变化的格子；只有充能比例变了的格子只更新充能遮罩。</summary>
        public void Render(MergeBoardViewData data)
        {
            var cells = data.Cells;
            if (m_columns != data.Width || m_cells.Count != cells.Length)
                CreateCells(data.Width, cells.Length);

            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] != m_shownCells[i])
                {
                    m_shownCells[i] = cells[i];
                    m_shownCharges[i] = data.Charges[i];
                    var icon = cells[i].Piece == 0 ? null : m_icons.Get(MergeIcons.Piece(cells[i].Piece));
                    m_cells[i].Show(cells[i], icon, RewardIcon(i, cells[i].State), data.Charges[i]);
                }
                else
                    ShowCharge(i, data.Charges[i]);

                if (data.OrderBadges[i] != m_shownBadges[i])
                {
                    m_shownBadges[i] = data.OrderBadges[i];
                    m_cells[i].ShowOrderBadge(data.OrderBadges[i] switch
                    {
                        MergeOrderBadge.Ready => MergeOrderBar.ORDER_READY,
                        MergeOrderBadge.Needed => MergeOrderBar.ORDER_PARTIAL,
                        _ => null
                    });
                }
            }

            ShowSelection(data.Selected);
        }

        /// <summary>
        /// 奖励遮罩的奖励图标是表现字段，不在共享规则里：按会话规则初始棋盘这一格的配置行 ID 取初始棋盘表。
        /// 不是奖励遮罩或没有配图时为空。
        /// </summary>
        private string RewardIcon(int cell, CellState state)
        {
            if (state != CellState.RewardMask)
                return null;

            string icon = TbMergeInitialBoardConfig.DataMap[m_viewLogic.Session.Rules.InitialBoard[cell].Id].RewardIcon;
            return string.IsNullOrEmpty(icon) ? null : icon;
        }

        /// <summary>只更新充能比例变了的格子的充能遮罩，其余内容不动。</summary>
        public void ShowCharges(MergeBoardViewData data)
        {
            for (int i = 0; i < data.Charges.Length; i++)
                ShowCharge(i, data.Charges[i]);
        }

        private void ShowCharge(int cell, float charge)
        {
            if (charge == m_shownCharges[cell])
                return;

            m_shownCharges[cell] = charge;
            m_cells[cell].ShowCharge(charge);
        }

        /// <summary>选中框移到选中的格子上并呼吸缩放；拿起棋子后不显示。</summary>
        private void ShowSelection(int selected)
        {
            bool visible = selected >= 0 && selected < m_cells.Count && !m_pointer.Lifted;
            if (visible && (selected != m_selected || !m_tfChoose.gameObject.activeSelf))
            {
                // 格子由布局组件排位，先排好再取位置。
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)m_gridBoard.transform);
                m_tfChoose.position = m_cells[selected].rectTransform.position;
                DOTween.Kill(m_tfChooseFrame);
                var scale = Vector3.one * CHOOSE_SCALE;
                m_tfChooseFrame.localScale = scale;
                DOTween.Sequence()
                    .Append(m_tfChooseFrame.DOScale(scale * CHOOSE_BREATH, CHOOSE_PHASE_SECONDS).SetEase(Ease.Linear))
                    .AppendInterval(CHOOSE_PHASE_SECONDS)
                    .Append(m_tfChooseFrame.DOScale(scale, CHOOSE_PHASE_SECONDS).SetEase(Ease.Linear))
                    .AppendInterval(CHOOSE_PHASE_SECONDS)
                    .SetLoops(-1).SetTarget(m_tfChooseFrame).SetLink(m_tfChooseFrame.gameObject);
            }
            else if (!visible)
            {
                DOTween.Kill(m_tfChooseFrame);
            }

            m_selected = selected;
            m_tfChoose.gameObject.SetActive(visible);
        }

        private void CreateCells(int width, int count)
        {
            EndDrag();
            foreach (var cell in m_cells)
            {
                cell.gameObject.SetActive(false);
                cell.Destroy();
            }

            m_cells.Clear();
            m_shownCells = new MergeCellView?[count];
            m_shownCharges = new float[count];
            m_shownBadges = new MergeOrderBadge?[count];
            m_columns = width;
            m_gridBoard.constraintCount = width;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                var cell = m_owner.CreateWidgetByPath<MergeBoardCell>(m_gridBoard.transform, nameof(MergeBoardCell));
                cell.gameObject.name = $"MergeCell{i}";
                cell.SetMaskArtwork(i, width, count, m_maskPatterns, m_maskCorner);
                m_cells.Add(cell);

                var listener = UIDragListener.Get(cell.gameObject);
                // 首个按下的左键或触点独占这次手势，起拖阈值取按下时的配置。
                listener.AddOnPointerDownListener(pointer =>
                {
                    if (pointer.button == PointerEventData.InputButton.Left)
                        m_pointer.Down(pointer.pointerId, index, pointer.position.x, pointer.position.y,
                            BoardGestureConfigMgr.Instance.Config.DragThresholdPixels);
                });
                // 来源 ItemViewMono.OnInitializePotentialDrag：本次手势不用输入模块的全局阈值，移动一开始就送来，由手势判断起拖距离。
                // 订单栏和其他按钮仍按全局阈值。
                listener.AddOnInitializePotentialDragListener(pointer =>
                {
                    if (m_pointer.Owns(pointer.pointerId))
                        pointer.useDragThreshold = false;
                });
                // 鼠标的左右键共用一个指针编号，只认左键。
                listener.AddOnDragListener(pointer =>
                {
                    if (pointer.button == PointerEventData.InputButton.Left)
                        OnPointerMove(cell, pointer);
                });
                listener.AddOnPointerUpListener(pointer =>
                {
                    if (pointer.button == PointerEventData.InputButton.Left)
                        OnPointerUp(cell, pointer);
                });
            }
        }

        private void OnPointerMove(MergeBoardCell cell, PointerEventData pointer)
        {
            var step = m_pointer.Move(pointer.pointerId, pointer.position.x, pointer.position.y);
            if (step == MergePointerStep.Lifted)
            {
                ShowSelection(m_selected);
                cell.BeginDrag(m_tfFly, BoardGestureConfigMgr.Instance.Config);
            }
            if (step is MergePointerStep.Lifted or MergePointerStep.Dragged &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(m_tfFly, pointer.position, pointer.pressEventCamera,
                    out var position))
                cell.DragTo(position);
        }

        private void OnPointerUp(MergeBoardCell cell, PointerEventData pointer)
        {
            int source = m_pointer.Cell;
            bool lifted = m_pointer.Owns(pointer.pointerId) && m_pointer.Lifted;
            switch (m_pointer.Up(pointer.pointerId))
            {
                // 点按有棋子、没被遮罩盖住的格子时棋子弹一下（复点激活也弹）。
                case MergePointerStep.Tapped:
                    if (m_shownCells[source] is { Piece: not 0 } shown &&
                        shown.State is not (CellState.DayMask or CellState.NormalMask or CellState.RewardMask))
                        cell.PlayTap();
                    break;
                case MergePointerStep.Dropped:
                    OnDrop(source, pointer);
                    break;
            }
            // 来源 ItemViewMono.OnPointerUp：没拿起时撤掉输入模块的拖拽状态，抬手不送落点和结束拖拽。
            if (!lifted && pointer.pointerDrag == cell.gameObject)
                pointer.dragging = false;
        }

        /// <summary>中断当前手势（切后台、恢复快照、打开戳破确认、重建格子）：拿起的棋子回到原格，旧指针之后的移动和抬手都无效。</summary>
        public void EndDrag()
        {
            if (m_pointer.Lifted)
                m_cells[m_pointer.Cell].EndDrag();
            m_pointer.Cancel();
        }

        private void OnDrop(int source, PointerEventData pointer)
        {
            // 棋子回到自己的格子；移动、合成的结果由玩法结算后的刷新和表现显示。
            m_cells[source].EndDrag();
            var hit = pointer.pointerCurrentRaycast.gameObject;
            // 来源：棋子拖到背包按钮上是入包。
            if (hit != null && hit.transform.IsChildOf(m_tfBag))
            {
                m_viewLogic.StoreToBag(source);
                ShowSelection(m_selected);
                return;
            }
            int target = hit == null ? -1 : m_cells.FindIndex(cell => hit.transform.IsChildOf(cell.rectTransform));
            m_viewLogic.Drag(source, target);
            ShowSelection(m_selected);
        }

        /// <summary>停掉选中框的呼吸。</summary>
        public void Dispose() => DOTween.Kill(m_tfChooseFrame);
    }
}
