using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的布局适配，只在窗口创建时运行一次。节点都由窗口的生成字段传入：调整 <c>m_rectBoard</c>、<c>m_rectOrders</c>、
    /// <c>m_rectScenery</c>、<c>m_rectFloor</c> 和顶栏；只读量取 <c>m_rectDesign</c>、<c>m_rectBoardTopMark</c>、
    /// <c>m_rectBoardBottomMark</c>、<c>m_rectOrderScroll</c> 与订单栏模板单元及其订单卡。
    /// </summary>
    internal static class MergeBoardLayout
    {
        // 来源 UI_ItemBoard 的 CBoardSafeSize、CBoardReferenceSize。
        private static readonly Vector2 s_safeSize = new(1220f, 2169f);
        private static readonly Vector2 s_referenceSize = new(1080f, 2350f);

        /// <summary>
        /// 来源 UI_ItemBoard.RefreshBoardScale 与 TryAlignBoardOrdersAndWindow 的移植：棋盘顶部在短屏标记和标准构图间过渡，
        /// 放不下才等比缩小；订单卡底边贴棋盘上方，夜景与台面在订单底边交接。
        /// </summary>
        /// <param name="frame">Design 节点，棋盘、订单栏和窗景都在它的坐标系里量取。</param>
        /// <param name="board">棋盘。</param>
        /// <param name="topMark">短屏时棋盘顶部的标记。</param>
        /// <param name="bottomMark">棋盘底边不低于的标记。</param>
        /// <param name="orders">订单栏。</param>
        /// <param name="scroll">订单栏的滚动视口。</param>
        /// <param name="cell">订单栏模板单元。</param>
        /// <param name="card">模板单元里的订单卡。</param>
        /// <param name="scenery">夜景。</param>
        /// <param name="floor">台面。</param>
        /// <param name="topBar">顶栏。</param>
        /// <param name="avatar">经营日头像。</param>
        public static void Fit(RectTransform frame, RectTransform board, RectTransform topMark, RectTransform bottomMark,
            RectTransform orders, RectTransform scroll, RectTransform cell, RectTransform card, RectTransform scenery,
            RectTransform floor, RectTransform topBar, RectTransform avatar)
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

            orders.anchoredPosition += Vector2.up *
                                       (targetCardBottom - orders.localPosition.y - cardBottomInOrders * orders.localScale.y);
            float seam = rect.yMax - targetCardBottom;
            float overlap = scenery.rect.height + floor.offsetMax.y;
            scenery.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, 0, seam + overlap);
            floor.offsetMax = Vector2.down * seam;
            // 左上角的 FPS 浮窗使用屏幕像素和 IMGUI 坐标，不参与 UGUI 的安全区适配。
            float top = (Screen.height - Screen.safeArea.yMax) * rect.height / Screen.height;
            var debugger = DGame.DebuggerDriver.Instance;
            if (debugger != null && debugger.ActiveWindow && debugger.IconRect.yMin < debugger.IconRect.height)
            {
                float fpsBottom = debugger.IconRect.yMax * debugger.WindowScale * rect.height / Screen.height;
                // 资源行在稿中自带 48 像素上边距，尽量利用它，给下方商城标题留出空间。
                top = Mathf.Max(top, fpsBottom - 48);
                avatar.anchoredPosition += Vector2.down * Mathf.Max(0, fpsBottom - top);
            }
            topBar.offsetMax = Vector2.down * top;
            board.localScale = new Vector3(scale, scale, 1);
            board.anchoredPosition = new Vector2(board.anchoredPosition.x, boardTop - board.rect.yMax * scale);
        }
    }
}
