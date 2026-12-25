using System.Collections.Generic;
using UnityEngine;

namespace GameLogic
{
    // 订单聚焦：棋盘上方压暗，要补的订单卡保持原亮度，表现画在它们上面。
    public partial class MergeToolShow
    {
        // 聚焦时画面伸出棋盘的距离（画布像素）：向上盖住订单托盘，两侧到屏幕边。
        private const float REACH_UP = 456f;
        private const float REACH_DOWN = 40f;
        private const float REACH_SIDE = 40f;
        // 订单在屏幕外时，星光最多飞出屏幕边这么远（格）。
        private const float OFF_SCREEN = 85f / CELL;

        private MergeOrderBar m_orders;

        /// <summary>
        /// 从下到上叠三层：压暗层、目标订单卡、表现。它们都临时排到棋盘页其他内容之上，<see cref="EndFocus"/> 还原。
        /// 目标订单没有一张完整露出时，订单栏滑到最近的一张。
        /// </summary>
        private void BeginFocus(MergeOrderBar orders, IReadOnlyList<int> orderIds)
        {
            m_orders = orders;
            // 节点收起时设排序不生效。
            gameObject.SetActive(true);
            int order = transform.parent.GetComponentInParent<Canvas>().sortingOrder;
            m_imgToolVeil.gameObject.SetActive(true);
            // 第一帧由 DrawFocus 淡入，在那之前不能露出来。
            m_imgToolVeil.canvasRenderer.SetAlpha(0);
            Raise(m_veilCanvas, order + 1);
            float content = orders.Reveal(orderIds, m_butterflySettings.SlideSeconds, m_butterflySettings.SlideEase);
            Raise(m_canvas, orders.Raise(orderIds, order + 2, content));
            m_mask.padding = -new Vector4(REACH_SIDE, REACH_DOWN, REACH_SIDE, REACH_UP);

            static void Raise(Canvas canvas, int order)
            {
                canvas.overrideSorting = true;
                canvas.sortingOrder = order;
            }
        }

        // 没有聚焦时不变；预热不聚焦。
        private void DrawFocus(float focus)
        {
            if (m_orders == null)
                return;
            m_imgToolVeil.canvasRenderer.SetAlpha(m_butterflySettings.VeilAlpha * focus);
            // 屏幕两边相对棋盘的位置（格），短屏上棋盘缩小时更宽。
            var screen = (RectTransform)m_canvas.rootCanvas.transform;
            float half = screen.rect.width * screen.lossyScale.x / (2 * m_rectToolStage.lossyScale.x * CELL) + OFF_SCREEN, middle = m_columns / 2f;
            for (int i = 0; i < m_orderPoints.Count; i++)
            {
                var fill = m_butterfly.Fills[i];
                if (m_orders.RequirementOf(fill.OrderId, fill.Piece) is not { } point)
                    continue;
                Vector2 at = m_rectToolStage.InverseTransformPoint(point) / CELL;
                m_orderPoints[i] = new Vector2(Mathf.Clamp(at.x, middle - half, middle + half), -at.y);
            }
        }

        private void EndFocus()
        {
            if (m_orders == null)
                return;
            m_orders.Lower();
            m_orders = null;
            m_canvas.overrideSorting = false;
            m_veilCanvas.overrideSorting = false;
            m_imgToolVeil.gameObject.SetActive(false);
            m_mask.padding = m_maskHome;
        }
    }
}
