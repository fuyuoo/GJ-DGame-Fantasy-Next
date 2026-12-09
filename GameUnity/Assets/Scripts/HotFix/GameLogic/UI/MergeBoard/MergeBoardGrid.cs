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
    /// 棋盘页的棋盘格：按棋盘宽高创建格子 Widget、按格显示、选中框移动与呼吸、拖拽与点按（结果转给界面逻辑）。
    /// 拥有的节点：<c>Design/BoardPart/BoardGrid</c> 及其格子、<c>Design/BoardPart/TempEffect</c> 与 <c>ChooseKuang</c>；
    /// 拖动中的棋子临时挂到表现播放模块的飞行层。
    /// </summary>
    internal sealed class MergeBoardGrid : IDisposable
    {
        // 来源 ItemBoardChooseFrame：选中框基础缩放 1.5，在 1.0 到 1.15 倍之间呼吸。
        private const float CHOOSE_SCALE = 1.5f;
        private const float CHOOSE_BREATH = 1.15f;
        private const float CHOOSE_BREATH_SECONDS = 0.6f;

        private readonly UIBase m_owner;
        private readonly GridLayoutGroup m_gridBoard;
        private readonly Transform m_tfChoose;
        private readonly Transform m_tfChooseFrame;
        private readonly Transform m_tfFly;
        private readonly Transform m_tfBag;
        private readonly MergeBoardViewLogic m_viewLogic;
        private readonly List<MergeBoardCell> m_cells = new();
        private string[] m_rewardIcons;
        // 每格上次显示的内容（棋子、格子状态、解锁日、奖励数量、发射器角标）、充能比例和订单底板；格子新建后为空，第一次必定显示。
        private (int Piece, CellState State, int UnlockDay, int RewardCount, bool Emitter)?[] m_shownContents;
        private float[] m_shownCharges;
        private MergeOrderBadge?[] m_shownBadges;
        private int m_columns;
        private int m_dragSource = -1;
        private int m_selected = -1;
        private bool m_canInteract;

        /// <param name="owner">棋盘页窗口：格子 Widget 挂在它下面。</param>
        /// <param name="flyLayer">飞行层，拖动中的棋子画在其他格子上面。</param>
        /// <param name="bag">背包按钮：棋子拖到它上面是入包。</param>
        public MergeBoardGrid(UIBase owner, Transform flyLayer, Transform bag, MergeBoardViewLogic viewLogic)
        {
            m_owner = owner;
            m_gridBoard = owner.transform.Find("Design/BoardPart/BoardGrid").GetComponent<GridLayoutGroup>();
            m_tfChoose = owner.transform.Find("Design/BoardPart/TempEffect");
            m_tfChooseFrame = m_tfChoose.Find("ChooseKuang");
            m_tfFly = flyLayer;
            m_tfBag = bag;
            m_viewLogic = viewLogic;
        }

        /// <summary>第 <paramref name="index"/> 格。</summary>
        public MergeBoardCell Cell(int index) => m_cells[index];

        /// <summary>按格比较上次显示的内容，只重新显示变化的格子；只有充能比例变了的格子只更新充能遮罩。</summary>
        public void Render(MergeBoardViewData data)
        {
            if (m_columns != data.Width || m_cells.Count != data.Pieces.Length)
                CreateCells(data.Width, data.Pieces.Length);

            for (int i = 0; i < data.Pieces.Length; i++)
            {
                var content = (data.Pieces[i], data.States[i], data.UnlockDays[i], data.RewardCounts[i], data.Emitters[i]);
                if (content != m_shownContents[i])
                {
                    m_shownContents[i] = content;
                    m_shownCharges[i] = data.Charges[i];
                    string rewardIcon = m_rewardIcons[i];
                    var state = data.States[i];
                    bool hasReward = state == CellState.RewardMask && !string.IsNullOrEmpty(rewardIcon);
                    // 发射器角标是它消耗的资源：体力。
                    m_cells[i].Show(data.Pieces[i] == 0 ? null : TbMergePieceConfig.DataMap[data.Pieces[i]].Icon,
                        state, data.UnlockDays[i], hasReward ? rewardIcon : null,
                        hasReward ? data.RewardCounts[i] : 0,
                        data.Emitters[i] ? MergeIcons.Resource(RewardType.Stamina).Icon : null, data.Charges[i]);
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

            m_canInteract = data.CanInteract;
            ShowSelection(data.Selected);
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

        /// <summary>选中框移到选中的格子上并呼吸缩放；拖动中不显示。</summary>
        private void ShowSelection(int selected)
        {
            bool visible = selected >= 0 && selected < m_cells.Count && m_dragSource < 0;
            if (visible && (selected != m_selected || !m_tfChoose.gameObject.activeSelf))
            {
                // 格子由布局组件排位，先排好再取位置。
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)m_gridBoard.transform);
                m_tfChoose.position = m_cells[selected].rectTransform.position;
                DOTween.Kill(m_tfChooseFrame);
                m_tfChooseFrame.localScale = Vector3.one * CHOOSE_SCALE;
                m_tfChooseFrame.DOScale(CHOOSE_SCALE * CHOOSE_BREATH, CHOOSE_BREATH_SECONDS)
                    .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetLink(m_tfChooseFrame.gameObject);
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
            foreach (var cell in m_cells)
            {
                cell.gameObject.SetActive(false);
                cell.Destroy();
            }

            m_cells.Clear();
            m_shownContents = new (int, CellState, int, int, bool)?[count];
            m_shownCharges = new float[count];
            m_shownBadges = new MergeOrderBadge?[count];
            m_columns = width;
            m_gridBoard.constraintCount = width;
            // 奖励图标是表现字段，按格子下标（Y × 宽 + X，第 0 行在上）取初始棋盘表；解锁日和奖励数量在显示参数里。
            m_rewardIcons = new string[count];
            foreach (var initial in TbMergeInitialBoardConfig.DataList)
            {
                int index = initial.Y * width + initial.X;
                if (initial.X < width && index < count)
                    m_rewardIcons[index] = initial.RewardIcon;
            }

            for (int i = 0; i < count; i++)
            {
                int index = i;
                var cell = m_owner.CreateWidgetByPath<MergeBoardCell>(m_gridBoard.transform, nameof(MergeBoardCell));
                cell.gameObject.name = $"MergeCell{i}";
                m_cells.Add(cell);

                var listener = UIDragListener.Get(cell.gameObject);
                listener.AddOnBeginDragListener(pointer =>
                {
                    if (m_canInteract && pointer.button == PointerEventData.InputButton.Left)
                    {
                        m_dragSource = index;
                        ShowSelection(m_selected);
                        // 来源：拖动中的棋子跟着手指走，画在其他格子上面。
                        if (m_viewLogic.CanDrag(index))
                        {
                            cell.SetDragging(true);
                            cell.Item.SetParent(m_tfFly, true);
                        }
                    }
                });
                listener.AddOnDragListener(pointer =>
                {
                    if (index == m_dragSource && cell.Item.parent == m_tfFly &&
                        RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)m_tfFly, pointer.position,
                            pointer.pressEventCamera, out var position))
                        cell.Item.position = position;
                });
                listener.AddOnEndDragListener(pointer => OnDrop(index, pointer));
                // 没有拖动的一次点按是点选。
                listener.AddOnPointerUpListener(pointer =>
                {
                    if (!pointer.dragging && pointer.button == PointerEventData.InputButton.Left)
                        m_viewLogic.Tap(index);
                });
            }
        }

        private void OnDrop(int source, PointerEventData pointer)
        {
            if (pointer.button != PointerEventData.InputButton.Left || source != m_dragSource)
                return;

            m_dragSource = -1;
            // 棋子回到自己的格子；移动、合成的结果由玩法结算后的刷新和表现显示。
            var item = m_cells[source].Item;
            if (item.parent == m_tfFly)
            {
                item.SetParent(m_cells[source].rectTransform.Find("ItemRoot"), false);
                item.SetSiblingIndex(0);
                item.localPosition = Vector3.zero;
                item.localScale = Vector3.one;
                m_cells[source].SetDragging(false);
            }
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
