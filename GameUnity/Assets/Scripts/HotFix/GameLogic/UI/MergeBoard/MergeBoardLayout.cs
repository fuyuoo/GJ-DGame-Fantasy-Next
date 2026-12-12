using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的布局适配，只在窗口创建时运行一次。节点都由窗口的生成字段传入：调整 <c>m_rectBoard</c>、<c>m_rectOrders</c>、
    /// <c>m_rectScenery</c>、<c>m_rectFloor</c> 和顶栏；只读量取 <c>m_rectDesign</c>、<c>m_rectBoardTopMark</c>、
    /// <c>m_rectBoardBottomMark</c> 和订单视口高度。
    /// </summary>
    internal static class MergeBoardLayout
    {
        /// <summary>
        /// 按音乐主稿的 1080 设计宽排版。给底栏留出空间后先上移棋盘，遇到短屏标记才等比缩小。
        /// 订单卡底边与夜景、台面交接，滚动视口避开首行格子。
        /// </summary>
        /// <param name="frame">Design 节点，棋盘、订单栏、夜景和台面都在它的坐标系里量取。</param>
        /// <param name="board">棋盘。</param>
        /// <param name="topMark">短屏时棋盘顶部的标记。</param>
        /// <param name="bottomMark">棋盘底边不低于的标记。</param>
        /// <param name="bottomPart">背包、说明和操作栏，与棋盘一起避开底部安全区。</param>
        /// <param name="orders">订单栏。</param>
        /// <param name="scroll">订单栏的滚动视口。</param>
        /// <param name="scenery">夜景。</param>
        /// <param name="floor">台面。</param>
        /// <param name="topBar">顶栏。</param>
        /// <param name="avatar">经营日头像。</param>
        public static void Fit(RectTransform frame, RectTransform board, RectTransform topMark, RectTransform bottomMark,
            RectTransform bottomPart, RectTransform orders, RectTransform scroll, RectTransform scenery,
            RectTransform floor, RectTransform topBar, RectTransform avatar)
        {
            Rect rect = frame.rect;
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

            float inset = Screen.safeArea.yMin * rect.height / Screen.height;
            bottomPart.anchoredPosition += Vector2.up * inset;
            float bottom = bottomMark.anchoredPosition.y + inset;
            float available = rect.height - bottom;
            float preferredTop = -board.anchoredPosition.y - board.rect.yMax;
            float boardTop = Mathf.Clamp(available - board.rect.height, -topMark.anchoredPosition.y, preferredTop);
            float scale = Mathf.Min(1f, (available - boardTop) / board.rect.height);
            board.localScale = new Vector3(scale, scale, 1);
            board.anchoredPosition = Vector2.down * (boardTop + board.rect.yMax * scale);

            // 主稿台面从 y=687 开始，订单视口在台面下方留出 45 像素给卡片抖动。
            // 短屏时先抬高接缝，再等比缩小订单，视口仍铺满屏宽且避开顶栏。
            const float belowSeam = 45f;
            float seam = Mathf.Min(-floor.offsetMax.y, boardTop - belowSeam);
            float overlap = scenery.rect.height + floor.offsetMax.y;
            scenery.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, 0, seam + overlap);
            floor.offsetMax = Vector2.down * seam;
            float orderScale = Mathf.Clamp((seam - top - 200f) / (scroll.rect.height - belowSeam), 0.5f, 1f);
            orders.localScale = new Vector3(orderScale, orderScale, 1);
            orders.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, rect.width / orderScale);
            orders.anchoredPosition = Vector2.down * (seam + belowSeam * orderScale);
        }
    }
}
