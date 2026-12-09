using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的布局适配，只在窗口创建时运行一次。拥有的节点：<c>Design/BoardPart</c>、<c>Design/BoardMark/Top</c> 与 <c>Bottom</c>、
    /// <c>Design/OrderPart</c>（其中 <c>ScrollView</c>、<c>TaskItem/OrdeItem</c> 只读量取）、<c>Design/bg/Top</c> 与其 <c>GameImage</c>。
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
        /// <param name="root">棋盘页窗口根节点。</param>
        public static void Fit(Transform root)
        {
            var board = (RectTransform)root.Find("Design/BoardPart");
            var frame = (RectTransform)board.parent;
            var orders = (RectTransform)root.Find("Design/OrderPart");
            var scroll = (RectTransform)orders.Find("ScrollView");
            var cell = (RectTransform)orders.Find("TaskItem");
            var card = (RectTransform)cell.Find("OrdeItem");
            var scenery = (RectTransform)root.Find("Design/bg/Top");
            var window = (RectTransform)scenery.Find("GameImage");
            var topMark = (RectTransform)root.Find("Design/BoardMark/Top");
            var bottomMark = (RectTransform)root.Find("Design/BoardMark/Bottom");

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
