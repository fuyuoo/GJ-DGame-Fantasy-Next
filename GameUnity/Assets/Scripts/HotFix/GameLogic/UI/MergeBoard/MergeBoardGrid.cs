using System;
using System.Collections.Generic;
using DG.Tweening;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的棋盘格：按棋盘宽高创建格子 Widget、按格显示、选中框移动与呼吸、点按与拿起跟手（手势见 <see cref="MergeBoardPointer"/>，
    /// 结果转给界面逻辑），拖动中的合成提示、松手落点（<see cref="MergeBoardSnap"/>）与收拢。
    /// 拥有的节点由窗口的生成字段传入：<c>m_gridBoard</c> 及其格子、选中框 <c>m_tfChoose</c> 与 <c>m_tfChooseFrame</c>；
    /// 拖动中和收拢中的棋子临时挂到窗口给出的飞行层。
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
        private readonly MergeBagButton m_bag;
        private readonly Func<Vector2, Camera, int> m_orderAt;
        private readonly MergeBoardViewLogic m_viewLogic;
        private readonly MergeBoardPointer m_pointer;
        private readonly MergeIconCache m_icons;
        private readonly Sprite[] m_maskPatterns;
        private readonly Sprite m_maskCorner;
        // 格子特效的模板，各格用到时从它克隆；随窗口销毁。
        private readonly MergeCellEffects m_effects;
        private readonly MergeToolIdleMotion m_idle;
        private readonly List<MergeBoardCell> m_cells = new();
        // 每格上次显示的内容、充能比例和订单底板；格子新建后为空，第一次必定显示。
        private MergeCellView?[] m_shownCells;
        private float[] m_shownCharges;
        private MergeOrderBadge?[] m_shownBadges;
        // 最新显示数据里每格的订单底板；拿起中的原格不显示，与 m_shownBadges 不同。
        private MergeOrderBadge[] m_orderBadges = Array.Empty<MergeOrderBadge>();
        private int m_columns;
        private int m_selected = -1;
        // 这次拿起的棋子跟着手指走。
        private bool m_floating;
        // 拖动中最后的原始指针（屏幕坐标）、相机和最上层射线命中：状态变化时按它重新求合成提示。
        private Vector2 m_pointerPosition;
        private Camera m_pointerCamera;
        private GameObject m_pointerTop;
        // 正在显示合成提示的格子，没有为 -1。
        private int m_hinted = -1;
        // 合成吸引正在播的一对（格子下标），没有为 -1。
        private int m_attractFirst = -1;
        private int m_attractSecond = -1;
        // 道具瞄准的画面，第一次拿起道具时创建；正在高亮的格子、合为一体的两台造型机所在格（没有为 -1）。
        private readonly Transform m_previewRoot;
        private MergeToolPreview m_preview;
        // 正在示范磁铁或造型机的一句，没有为空；拿起棋子时先让开。
        private MergeGuideLine m_demo;
        private IReadOnlyList<int> m_aimedCells = Array.Empty<int>();
        private int m_twinSource = -1;
        private int m_twinOther = -1;
        // 长按发射器：参数、第一次用到时创建的进度圈、棋子正缩着的格子（没有为 -1）。
        private readonly MergeEmitterHoldSettings m_holdSettings;
        private MergeEmitterHoldRing m_holdRing;
        private int m_squeezed = -1;

        /// <param name="owner">棋盘页窗口：格子 Widget 挂在它下面。</param>
        /// <param name="previewRoot">道具瞄准的画面挂在它下面，盖住棋盘格、低于飞行层。</param>
        /// <param name="board">棋盘格的布局节点，格子按列数排在它下面。</param>
        /// <param name="choose">选中框，移到选中的格子上。</param>
        /// <param name="chooseFrame">选中框里呼吸缩放的框图。</param>
        /// <param name="flyLayer">飞行层，拖动中的棋子画在其他格子上面。</param>
        /// <param name="bag">背包按钮：棋子拖到它上面是入包，悬停时开门亮起，存入成功时播存入光效。</param>
        /// <param name="orderAt">屏幕上这一点的订单卡，没有为 0：蝴蝶发夹可以拖到卡上。</param>
        /// <param name="icons">棋盘页的图标缓存：棋子图标同步取图，落地当帧就有图。</param>
        /// <param name="maskPatterns">普通遮罩沿棋盘对角线交替显示的音乐图案。</param>
        /// <param name="maskCorner">左上角的圆角遮罩底板，其他角通过镜像复用。</param>
        public MergeBoardGrid(UIBase owner, Transform previewRoot, GridLayoutGroup board, Transform choose, Transform chooseFrame,
            Transform flyLayer, MergeBagButton bag, Func<Vector2, Camera, int> orderAt, MergeBoardViewLogic viewLogic,
            MergeIconCache icons, Sprite[] maskPatterns, Sprite maskCorner)
        {
            m_orderAt = orderAt;
            m_previewRoot = previewRoot;
            m_icons = icons;
            m_maskPatterns = maskPatterns;
            m_maskCorner = maskCorner;
            m_owner = owner;
            m_gridBoard = board;
            m_tfChoose = choose;
            m_tfChooseFrame = chooseFrame;
            m_tfFly = (RectTransform)flyLayer;
            m_bag = bag;
            m_viewLogic = viewLogic;
            m_pointer = new MergeBoardPointer(viewLogic);
            m_effects = owner.CreateWidgetByPath<MergeCellEffects>(owner.transform, nameof(MergeCellEffects), false);
            m_idle = new MergeToolIdleMotion(viewLogic.Session.Rules.Tools, m_effects, icons);
            m_holdSettings = GameModule.ResourceModule.LoadAsset<MergeEmitterHoldSettings>(nameof(MergeEmitterHoldSettings));
        }

        /// <summary>第 <paramref name="index"/> 格。</summary>
        public MergeBoardCell Cell(int index) => m_cells[index];

        /// <summary>已创建的格子数；第一次显示前为 0。</summary>
        public int CellCount => m_cells.Count;

        /// <summary>拿起后跟手的棋子所在的格子，没有为 -1；不跟手的手势（<see cref="MergeBoardViewLogic.Floats"/>）也是 -1。</summary>
        public int LiftedCell => m_pointer.Lifted && m_floating ? m_pointer.Cell : -1;

        /// <summary>
        /// 每帧推进道具棋子的待机动效，以及长按发射器、拿起棋子的跟手平滑、造型机的叠放计时、瞄准或道具示范的画面（待机动效以外不受时间缩放影响）。
        /// </summary>
        public void Tick(float unscaledDeltaTime)
        {
            m_idle.Tick(Time.time);
            HoldEmitter();
            if (LiftedCell >= 0)
            {
                m_cells[LiftedCell].FollowDrag(unscaledDeltaTime);
                m_viewLogic.HoldTool(Time.unscaledTimeAsDouble, TbMergeToolConfig.StackHoldSeconds);
            }
            ShowAim();
        }

        /// <summary>推进长按：发出一件时发射器回弹，进度圈跟着进度走，停下就收起。</summary>
        private void HoldEmitter()
        {
            int cell = m_pointer.Cell;
            if (m_pointer.Hold(Time.unscaledTimeAsDouble, m_holdSettings.Times) == MergeHoldStep.Emitted)
            {
                m_squeezed = -1;
                m_cells[cell].PlayEmitterBounce(m_holdSettings.Rebound);
            }
            if (m_pointer.HoldProgress > 0)
            {
                m_holdRing ??= m_owner.CreateWidgetByPath<MergeEmitterHoldRing>(m_tfFly, nameof(MergeEmitterHoldRing), false);
                m_holdRing.Show(m_cells[cell].rectTransform, m_pointer.HoldProgress, cell % m_columns == m_columns - 1, m_holdSettings);
            }
            else if (!m_pointer.Holding)
                EndHold();
        }

        /// <summary>长按结束（松手、拖动、作废）：收起进度圈，还缩着的棋子回到原大小。</summary>
        private void EndHold()
        {
            m_holdRing?.Hide();
            if (m_squeezed >= 0)
                m_cells[m_squeezed].ReleaseEmitter();
            m_squeezed = -1;
        }

        /// <summary>应用失去焦点：取消长按，点按和拖动不受影响。</summary>
        public void CancelHold()
        {
            m_pointer.CancelHold();
            if (!m_pointer.Holding)
                EndHold();
        }

        /// <summary>引导换了一句：示范道具时把会合的同款、卷入的棋子和作用范围照瞄准的样子画出来，为空或不是示范时收起。</summary>
        internal void ShowDemo(MergeGuideLine line)
        {
            m_demo = line is { LitCells: { Count: > 0 } } ? line : null;
            ShowAim();
        }

        /// <summary>切后台或恢复快照时，中断未松手的手势并收起格子和背包按钮的一次性特效。</summary>
        public void StopCellEffects()
        {
            CancelGesture();
            foreach (var cell in m_cells)
                cell.StopEffects();
            m_bag.StopStore();
        }

        /// <summary>
        /// 合成吸引：<paramref name="first"/> 与 <paramref name="second"/> 两格的棋子互相靠拢（动画见 <see cref="MergeBoardCell.PlayAttract"/>）。
        /// 上一对里不在这一对里的格子先补间复位；同一格继续从当前姿态起播。
        /// </summary>
        public void PlayAttract(int first, int second)
        {
            var config = BoardAttractConfigMgr.Instance.Config;
            if (m_attractFirst != first && m_attractFirst != second)
                StopAttractCell(m_attractFirst, false);
            if (m_attractSecond != first && m_attractSecond != second)
                StopAttractCell(m_attractSecond, false);
            m_attractFirst = first;
            m_attractSecond = second;
            m_cells[first].PlayAttract(m_cells[second], config, m_tfFly);
            m_cells[second].PlayAttract(m_cells[first], config, m_tfFly);
        }

        /// <summary>停止合成吸引：这一对按“停止复位时长”补间回原位原大小，<paramref name="immediate"/> 为真时直接回到格子。</summary>
        public void StopAttract(bool immediate)
        {
            StopAttractCell(m_attractFirst, immediate);
            StopAttractCell(m_attractSecond, immediate);
            m_attractFirst = m_attractSecond = -1;
        }

        private void StopAttractCell(int cell, bool immediate)
        {
            if ((uint)cell < (uint)m_cells.Count)
                m_cells[cell].StopAttract(immediate, BoardAttractConfigMgr.Instance.Config.StopSeconds);
        }

        /// <summary>按格比较上次显示的内容，只重新显示变化的格子；只有充能比例变了的格子只更新充能遮罩。</summary>
        public void Render(MergeBoardViewData data)
        {
            var cells = data.Cells;
            if (m_columns != data.Width || m_cells.Count != cells.Length)
                CreateCells(data.Width, cells.Length);

            int lifted = LiftedCell;
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] != m_shownCells[i])
                {
                    // 收拢中的格子换了内容（交付、合成落地、被交换）：旧棋子的收拢作废，先回到格子再显示新内容。
                    // 合成吸引中的格子棋子没换（只是状态或角标变了）时不打断，这一对还合不合法由界面逻辑判断并通知停止。
                    bool samePiece = m_cells[i].Attracting && m_shownCells[i] is { } shown && shown.Piece == cells[i].Piece;
                    if (i != lifted && !samePiece)
                        m_cells[i].ReturnHome();
                    m_shownCells[i] = cells[i];
                    m_shownCharges[i] = data.Charges[i];
                    var icon = cells[i].Piece == 0 ? null : m_icons.Get(MergeIcons.Piece(cells[i].Piece));
                    m_cells[i].Show(cells[i], icon, RewardIcon(i, cells[i].State), data.Charges[i]);
                }
                else
                    ShowCharge(i, data.Charges[i]);
            }

            m_orderBadges = data.OrderBadges;
            ShowOrderBadges();
            ShowSelection(data.Selected);
            // 拖动中棋盘状态变了（锁格、落地、恢复）：按同一指针重判合成提示。
            RefreshMergeHint();
        }

        /// <summary>
        /// 每格按最新显示数据显示订单标记，拿起中的原格底和勾都不显示（来源 SlotViewMono.HideOrderStatus）；只更新变化的格子。
        /// 拿起、刷新和手势结束时各调用一次。
        /// </summary>
        private void ShowOrderBadges()
        {
            int lifted = LiftedCell;
            for (int i = 0; i < m_orderBadges.Length; i++)
            {
                var badge = MergeBoardViewData.BadgeWhileLifting(m_orderBadges, i, lifted);
                if (badge == m_shownBadges[i])
                    continue;

                m_shownBadges[i] = badge;
                m_cells[i].ShowOrderBadge(badge);
            }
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
            bool visible = selected >= 0 && selected < m_cells.Count && LiftedCell < 0;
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
            CancelGesture();
            ShowDemo(null);
            foreach (var cell in m_cells)
            {
                // 收拢中、飞入中的棋子挂在飞行层：先挂回格子，随格子一起销毁。
                cell.StopEffects();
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
                cell.UseEffects(m_effects);
                cell.UseIdle(m_idle);
                cell.SetMaskArtwork(i, width, count, m_maskPatterns, m_maskCorner);
                m_cells.Add(cell);

                // 格子和棋子各挂一份：收拢中的棋子挂在飞行层，按住它就是按住它现在所属的格子（来源 ItemViewMono 收拢中可触摸）；
                // 没按到棋子时按格子本身。
                Listen(cell, index, cell.gameObject);
                Listen(cell, index, cell.Item.gameObject);
            }
        }

        private void Listen(MergeBoardCell cell, int index, GameObject host)
        {
            var listener = UIDragListener.Get(host);
            // 首个按下的左键或触点独占这次手势，起拖阈值取按下时的配置。
            listener.AddOnPointerDownListener(pointer =>
            {
                if (pointer.button != PointerEventData.InputButton.Left)
                    return;
                // 同一指针没抬手又按下（上次抬手没有送到）：先中断上次手势，拿起的棋子回到原格。
                if (m_pointer.Owns(pointer.pointerId))
                    CancelGesture();
                int threshold = BoardGestureConfigMgr.Instance.Config.DragThresholdPixels;
                if (!m_pointer.Down(pointer.pointerId, index, pointer.position.x, pointer.position.y, threshold))
                    return;
                m_pointer.StartHold(Time.unscaledTimeAsDouble, HoldThreshold(pointer, threshold));
                if (!m_pointer.Holding)
                    return;
                cell.PressEmitter(m_holdSettings.Press);
                m_squeezed = index;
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
                    OnPointerUp(cell, host, pointer);
            });
        }

        /// <summary>
        /// 长按时的起拖阈值（屏幕像素）：触屏放宽到 <see cref="MergeEmitterHoldSettings.TouchDragDistance"/>，手指按住时难免滑动
        /// （策划版 input.js 的 aim）；鼠标仍是 <paramref name="threshold"/>。
        /// </summary>
        private int HoldThreshold(PointerEventData pointer, int threshold)
        {
            if (pointer is not ExtendedPointerEventData { pointerType: UIPointerType.Touch })
                return threshold;
            var camera = pointer.pressEventCamera;
            var from = RectTransformUtility.WorldToScreenPoint(camera, m_tfFly.TransformPoint(Vector3.zero));
            var to = RectTransformUtility.WorldToScreenPoint(camera, m_tfFly.TransformPoint(Vector3.right * m_holdSettings.TouchDragDistance));
            return Mathf.Max(threshold, Mathf.RoundToInt(to.x - from.x));
        }

        private void OnPointerMove(MergeBoardCell cell, PointerEventData pointer)
        {
            var step = m_pointer.Move(pointer.pointerId, pointer.position.x, pointer.position.y);
            if (!m_pointer.Holding)
                EndHold();
            if (step == MergePointerStep.Lifted)
            {
                m_floating = m_viewLogic.Floats(m_pointer.Cell);
                if (m_floating)
                {
                    ShowSelection(m_selected);
                    ShowOrderBadges();
                    cell.BeginDrag(m_tfFly, BoardGestureConfigMgr.Instance.Config);
                    m_viewLogic.LiftTool(m_pointer.Cell);
                }
            }
            if (step is not (MergePointerStep.Lifted or MergePointerStep.Dragged) || !m_floating)
                return;

            m_pointerPosition = pointer.position;
            m_pointerCamera = pointer.pressEventCamera;
            m_pointerTop = pointer.pointerCurrentRaycast.gameObject;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(m_tfFly, pointer.position, pointer.pressEventCamera,
                    out var position))
                cell.DragTo(position);
            RefreshMergeHint();
        }

        private void OnPointerUp(MergeBoardCell cell, GameObject host, PointerEventData pointer)
        {
            int source = m_pointer.Cell;
            bool lifted = m_pointer.Owns(pointer.pointerId) && m_pointer.Lifted;
            switch (m_pointer.Up(pointer.pointerId))
            {
                // 点按时棋子弹一下（复点激活也弹；没有棋子或被遮罩盖住时格子自己不弹）；按下时缩着的发射器从缩小处回弹。
                case MergePointerStep.Tapped when m_squeezed >= 0:
                    m_squeezed = -1;
                    cell.PlayEmitterBounce(m_holdSettings.Rebound);
                    break;
                case MergePointerStep.Tapped:
                    cell.PlayTap();
                    break;
                case MergePointerStep.Dropped:
                    OnDrop(source, pointer);
                    break;
            }
            if (!m_pointer.Holding)
                EndHold();
            // 来源 ItemViewMono.OnPointerUp：没拿起时撤掉输入模块的拖拽状态，抬手不送落点和结束拖拽。
            if (!lifted && pointer.pointerDrag == host)
                pointer.dragging = false;
        }

        /// <summary>
        /// 中断当前手势（切后台、恢复快照、打开戳破确认、重建格子、同一指针重新按下）：拿起的棋子和订单底板回到原格、撤销合成提示与背包悬停，
        /// 旧指针之后的移动和抬手都无效。已松手、正在收拢的棋子不受影响。
        /// </summary>
        public void CancelGesture()
        {
            if (LiftedCell >= 0)
                m_cells[LiftedCell].ReturnHome();
            m_pointer.Cancel();
            EndHold();
            ShowOrderBadges();
            HideDragHint();
            EndAim();
        }

        /// <summary>
        /// 拖动中的合成提示与背包悬停：按最后的原始指针与松手相同的判定（<see cref="Zone"/> 再 <see cref="Snap"/>）重新求落点。
        /// 落在背包上时背包悬停（不判断能否入包）；落在棋盘上时只有合法合成目标提示。被窗口拦住、换目标、移出、状态变化或中断时撤销。
        /// 拿着道具时改为重新瞄准。不提交任何指令。
        /// </summary>
        private void RefreshMergeHint()
        {
            int target = -1;
            var zone = LiftedCell >= 0 ? Zone(m_pointerTop, m_pointerPosition, m_pointerCamera) : DropZone.Blocked;
            if (LiftedCell >= 0 && m_viewLogic.ToolAim != null)
            {
                var (cell, order) = zone == DropZone.Board ? ToolTarget(m_pointerPosition, m_pointerCamera) : (-1, 0);
                m_viewLogic.AimTool(cell, Time.unscaledTimeAsDouble, order);
                ShowAim();
            }
            else if (zone == DropZone.Board)
            {
                target = Snap(m_pointer.Cell, m_pointerPosition, m_pointerCamera, out bool merge);
                if (!merge)
                    target = -1;
            }
            ShowDragHint(target, zone == DropZone.Bag);
        }

        /// <summary>撤销全部拖动提示（中断、松手）。</summary>
        private void HideDragHint() => ShowDragHint(-1, false);

        /// <summary>
        /// 拖动提示的唯一入口：合成目标格（-1 为无）的合成提示与背包悬停。同一时刻最多一种；两者各自去重，结果不变时不重播。
        /// </summary>
        private void ShowDragHint(int mergeTarget, bool bagHover)
        {
            if (mergeTarget != m_hinted)
            {
                if (m_hinted >= 0 && m_hinted < m_cells.Count)
                    m_cells[m_hinted].HideMergeHint();
                m_hinted = mergeTarget;
                if (mergeTarget >= 0)
                    m_cells[mergeTarget].ShowMergeHint();
            }
            m_bag.Hover(bagHover);
        }

        /// <summary>
        /// 把道具瞄准的结果画出来：涉及的格子垫高亮底，造型机的范围画框，合为一体的两台一起跟手。
        /// 没有拿着棋子时画正在示范的目标，都没有时全部收起。只更新变化的部分，范围框的虚线在滚动，每次都重画。
        /// </summary>
        private void ShowAim()
        {
            var aim = m_viewLogic.ToolAim;
            var demo = aim == null && LiftedCell < 0 ? m_demo : null;
            if (aim == null && demo == null && m_preview == null)
                return;

            m_preview ??= m_owner.CreateWidgetByPath<MergeToolPreview>(m_previewRoot, nameof(MergeToolPreview));
            var cells = aim?.Cells ?? demo?.LitCells ?? Array.Empty<int>();
            if (cells != m_aimedCells)
            {
                foreach (int cell in m_aimedCells)
                    m_cells[cell].ShowToolTile(false, m_preview.Tile);
                foreach (int cell in cells)
                    m_cells[cell].ShowToolTile(true, m_preview.Tile);
                m_aimedCells = cells;
            }
            m_preview.Show(aim?.Plan is { Wind: { } wind } plan && !MergeToolAim.Magnetic(plan.Effect) ? wind.Area : demo?.Area);

            int source = aim is { Joined: true } ? aim.Source : -1, other = source < 0 ? -1 : aim.Other;
            if (source == m_twinSource && other == m_twinOther)
                return;
            ShowTwin(false);
            (m_twinSource, m_twinOther) = (source, other);
            ShowTwin(true);

            void ShowTwin(bool twin)
            {
                if (m_twinSource < 0)
                    return;
                m_cells[m_twinSource].ShowTwin(twin, m_preview.TwinPiece);
                m_cells[m_twinOther].HidePiece(twin);
            }
        }

        /// <summary>手势结束或中断：停止瞄准，收起画面。</summary>
        private void EndAim()
        {
            m_viewLogic.ReleaseTool();
            ShowAim();
        }

        /// <summary>指针正下方的格子，在棋盘外为 -1（见 <see cref="MergeBoardSnap.CellAt"/>）。</summary>
        private int CellAt(Vector2 screen, Camera camera) => RectTransformUtility.ScreenPointToLocalPointInRectangle(
            (RectTransform)m_gridBoard.transform, screen, camera, out var position)
            ? MergeBoardSnap.CellAt(SnapGrid(), position.x, position.y) : -1;

        /// <summary>道具的落点：指针正下方的格子；在棋盘外时看是不是订单卡，两者都不是为 (-1, 0)。</summary>
        private (int Cell, int Order) ToolTarget(Vector2 screen, Camera camera)
        {
            int cell = CellAt(screen, camera);
            return (cell, cell < 0 ? m_orderAt(screen, camera) : 0);
        }

        private MergeSnapGrid SnapGrid()
        {
            var first = m_cells[0].rectTransform;
            Vector2 center = (Vector2)first.localPosition + first.rect.center, size = m_gridBoard.cellSize;
            var step = size + m_gridBoard.spacing;
            return new MergeSnapGrid(m_columns, m_cells.Count, center.x, center.y, step.x, -step.y, size.x, size.y);
        }

        /// <summary>按原始指针、当前相机和各格局部矩形求落点（见 <see cref="MergeBoardSnap"/>），合成判定与提交相同。</summary>
        private int Snap(int source, Vector2 screen, Camera camera, out bool merge)
        {
            merge = false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)m_gridBoard.transform, screen, camera,
                    out var position))
                return -1;

            var config = BoardGestureConfigMgr.Instance.Config;
            return MergeBoardSnap.Resolve(SnapGrid(), position.x, position.y, config.TargetEdgePadding, config.TargetResponseRatio,
                config.MergeExtraDistance, Measure, target => m_viewLogic.CanMerge(source, target), out merge);

            MergeSnapCell? Measure(int index)
            {
                var rect = m_cells[index].rectTransform;
                return rect.gameObject.activeInHierarchy &&
                       RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, camera, out var point)
                    ? new MergeSnapCell(point.x - rect.rect.center.x, point.y - rect.rect.center.y, rect.rect.width,
                        rect.rect.height)
                    : null;
            }
        }

        /// <summary>
        /// 松手（来源 ItemViewMono.OnEndDrag）：先记下棋子最后的可见位置。拦截输入的窗口盖住落点时不穿透，回源；
        /// 原始指针在背包按钮上只尝试入包；否则按 <see cref="Snap"/> 重新求落点并提交（身份与锁格由提交复核）。
        /// 移动、交换立即兑现，棋子从松手前的可见位置收拢到新格（交换时另一枚从它原来的可见位置收拢）；
        /// 没有落点、被拒或入包失败时只有源棋子收拢回原格；合成和入包成功时源棋子直接回到原格，结果由表现播放。
        /// 入包成功时背包按钮播一次存入光效（不进表现队列），被拒时只有原提示。
        /// 不跟手的手势（开局教学的半遮罩格）没有棋子要收拢，只在能合成时提交。
        /// </summary>
        private void OnDrop(int source, PointerEventData pointer)
        {
            // 撤销拖动提示须在求落点（Zone）之前。
            HideDragHint();
            var dragged = m_cells[source];
            var config = BoardGestureConfigMgr.Instance.Config;
            Vector3 visible = dragged.Item.position;
            var camera = pointer.pressEventCamera;
            void Back() => dragged.SettleFrom(visible, m_tfFly, config);

            var zone = Zone(pointer.pointerCurrentRaycast.gameObject, pointer.position, camera);
            if (!m_floating)
            {
                // 棋子没有离开原位：落在能合成的格子上就提交，其余什么也不发生。
                if (zone == DropZone.Board && Snap(source, pointer.position, camera, out bool merges) is var other && merges)
                    m_viewLogic.Drag(source, other);
                return;
            }

            switch (zone)
            {
                case DropZone.Blocked:
                    Back();
                    break;
                case DropZone.Bag:
                    if (m_viewLogic.StoreToBag(source))
                    {
                        dragged.ReturnHome();
                        m_bag.PlayStore();
                    }
                    else
                        Back();
                    break;
                // 道具：松手就是使用，用掉时由整段表现接手，没用成留在原格。
                case DropZone.Board when m_viewLogic.ToolAim != null:
                {
                    var (cell, order) = ToolTarget(pointer.position, camera);
                    if (m_viewLogic.DropTool(cell, Time.unscaledTimeAsDouble, order))
                        dragged.ReturnHome();
                    else
                        Back();
                    break;
                }
                default:
                {
                    int target = Snap(source, pointer.position, camera, out bool merge);
                    // 交换时目标格的棋子从它现在的可见位置（可能仍在收拢）出发；提交后的刷新会先把它放回格子。
                    bool swap = target >= 0 && !merge && m_shownCells[target] is { Piece: not 0 };
                    Vector3 resting = target >= 0 ? m_cells[target].Item.position : default;
                    if (!m_viewLogic.Drag(source, target))
                        Back();
                    else if (merge)
                        dragged.ReturnHome();
                    else
                    {
                        m_cells[target].SettleFrom(visible, m_tfFly, config);
                        if (swap)
                            dragged.SettleFrom(resting, m_tfFly, config);
                        else
                            dragged.ReturnHome();
                    }
                    break;
                }
            }
            EndAim();
            ShowSelection(m_selected);
            ShowOrderBadges();
        }

        private enum DropZone
        {
            Blocked,
            Bag,
            Board
        }

        /// <summary>
        /// 松手与悬停共用的落点区域：最上层射线命中 <paramref name="top"/> 不在棋盘页里（拦截输入的窗口盖住）时不穿透；
        /// 原始指针在背包按钮上只入包；否则落在棋盘上，由 <see cref="Snap"/> 求格子。
        /// </summary>
        private DropZone Zone(GameObject top, Vector2 screen, Camera camera)
        {
            if (top != null && !top.transform.IsChildOf(m_owner.transform))
                return DropZone.Blocked;
            var bag = m_bag.Rect;
            return bag.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(bag, screen, camera)
                ? DropZone.Bag
                : DropZone.Board;
        }

        /// <summary>停掉选中框的呼吸和道具棋子的待机动效，放开长按的参数。</summary>
        public void Dispose()
        {
            DOTween.Kill(m_tfChooseFrame);
            m_idle.Dispose();
            GameModule.ResourceModule.UnloadAsset(m_holdSettings);
        }
    }
}
