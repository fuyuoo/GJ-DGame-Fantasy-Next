using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的布局适配，只在窗口创建时运行一次。节点都由窗口的生成字段传入：调整 <c>m_rectBoard</c>、<c>m_rectOrders</c>、
    /// <c>m_rectScenery</c>、<c>m_rectWindowFrame</c>；只读量取 <c>m_rectDesign</c>、<c>m_rectBoardTopMark</c>、
    /// <c>m_rectBoardBottomMark</c>、<c>m_rectOrderScroll</c> 与订单栏模板单元及其订单卡。
    /// </summary>
    internal static class MergeBoardLayout
    {
        // 来源 UI_ItemBoard 的 CBoardSafeSize、CBoardReferenceSize。
        private static readonly Vector2 s_safeSize = new(1220f, 2169f);
        private static readonly Vector2 s_referenceSize = new(1080f, 2350f);

        /// <summary>
        /// 来源 UI_ItemBoard.RefreshBoardScale 与 TryAlignBoardOrdersAndWindow 的移植：棋盘顶部在短屏标记和标准构图间过渡，
        /// 放不下才等比缩小；订单卡底边贴棋盘上方，窗框和窗景跟随。信息栏标题对齐没有移植。
        /// </summary>
        /// <param name="frame">Design 节点，棋盘、订单栏和窗景都在它的坐标系里量取。</param>
        /// <param name="board">棋盘。</param>
        /// <param name="topMark">短屏时棋盘顶部的标记。</param>
        /// <param name="bottomMark">棋盘底边不低于的标记。</param>
        /// <param name="orders">订单栏。</param>
        /// <param name="scroll">订单栏的滚动视口。</param>
        /// <param name="cell">订单栏模板单元。</param>
        /// <param name="card">模板单元里的订单卡。</param>
        /// <param name="scenery">窗景。</param>
        /// <param name="window">窗框。</param>
        public static void Fit(RectTransform frame, RectTransform board, RectTransform topMark, RectTransform bottomMark,
            RectTransform orders, RectTransform scroll, RectTransform cell, RectTransform card, RectTransform scenery,
            RectTransform window)
        {
            Rect rect = frame.rect;
            float widthScale = rect.width / s_safeSize.x;
            float safeHeight = s_safeSize.y * widthScale;
            float referenceHeight = s_referenceSize.y * rect.width / s_referenceSize.x;
            float shortInset = Mathf.Min(rect.height, safeHeight) * (1 - topMark.anchorMin.y) -
                               (topMark.anchoredPosition.y + topMark.rect.yMin) * widthScale;
            float referenceInset = referenceHeight * (1 - board.anchorMin.y) -
                                   (board.anchoredPosition.y + board.rect.yMax * board.localScale.y) * widthScale;
            float boardTop = rect.yMax -
                             Mathf.Lerp(shortInset, referenceInset, Mathf.InverseLerp(safeHeight, referenceHeight, rect.height)) -
                             Mathf.Max(0, rect.height - referenceHeight) * 0.5f;
            float bottom = Mathf.Lerp(rect.yMin, rect.yMax, bottomMark.anchorMin.y) +
                           (bottomMark.anchoredPosition.y + bottomMark.rect.yMax) * widthScale;
            float scale = Mathf.Min(board.localScale.y * widthScale, (boardTop - bottom) / board.rect.height);

            // 订单卡底边在订单栏内的位置：卡片单元贴滚动视口底边。
            float cardBottomInOrders = scroll.anchoredPosition.y + scroll.rect.yMin + cell.rect.height * 0.5f +
                                       card.anchoredPosition.y + card.rect.yMin;
            float targetCardBottom = boardTop + topMark.rect.height * widthScale * Mathf.Min(1, rect.height / referenceHeight);
            var windowY = VerticalRange(frame, window);
            var sceneryY = VerticalRange(frame, scenery);
            float windowTopBleed = windowY.y - rect.yMax;
            float windowHeight = rect.yMax - targetCardBottom + windowTopBleed +
                                 orders.localPosition.y + cardBottomInOrders - windowY.x;
            float sceneryStart = (windowY.y - sceneryY.y) / (windowY.y - windowY.x) * windowHeight;
            float sceneryHeight = (sceneryY.y - sceneryY.x) / (windowY.y - windowY.x) * windowHeight;

            orders.anchoredPosition += Vector2.up *
                                       (targetCardBottom - orders.localPosition.y - cardBottomInOrders * orders.localScale.y);
            scenery.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, sceneryStart - windowTopBleed, sceneryHeight);
            window.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, -sceneryStart, windowHeight);
            board.localScale = new Vector3(scale, scale, 1);
            board.anchoredPosition = new Vector2(board.anchoredPosition.x, boardTop - board.rect.yMax * scale);
        }

        /// <summary>节点上下边在 frame 本地坐标中的 y（x 为下边，y 为上边）。</summary>
        private static Vector2 VerticalRange(RectTransform frame, RectTransform target)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            return new Vector2(frame.InverseTransformPoint(corners[0]).y, frame.InverseTransformPoint(corners[1]).y);
        }
    }
}
