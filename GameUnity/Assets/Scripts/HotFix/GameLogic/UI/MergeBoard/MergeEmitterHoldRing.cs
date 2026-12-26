using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 长按发射器的进度圈（策划版 <c>#holdRing</c>）：画在飞行层，位于棋子右上方，最右一列在左上方。
    /// 只按给它的进度画，不计时。节点引用来自 <c>MergeEmitterHoldRing_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeEmitterHoldRing
    {
        /// <summary>显示在 <paramref name="cell"/> 旁边；长按期间每帧调一次。</summary>
        /// <param name="progress">进度，0 到 1（按时间，未套用快慢曲线）。</param>
        /// <param name="mirrored">放在左上方。</param>
        internal void Show(RectTransform cell, double progress, bool mirrored, MergeEmitterHoldSettings settings)
        {
            if (!gameObject.activeSelf)
            {
                var layer = (RectTransform)rectTransform.parent;
                Vector2 size = layer.InverseTransformVector(cell.TransformVector(cell.rect.size));
                var offset = settings.RingOffset;
                if (mirrored)
                    offset.x = -offset.x;
                rectTransform.localPosition = (Vector2)layer.InverseTransformPoint(cell.TransformPoint(cell.rect.center)) +
                    Vector2.Scale(size, offset);
                rectTransform.localScale = Vector3.one * (size.x * settings.RingSize / rectTransform.rect.width);
                gameObject.SetActive(true);
            }
            // 盖住后来起飞的产物。
            rectTransform.SetAsLastSibling();

            float passed = (float)progress;
            float shown = settings.FillCurve.Evaluate(passed);
            m_canvasGroupHold.alpha = settings.FadeSeconds > 0 ? passed * settings.FillSeconds / settings.FadeSeconds : 1;
            m_imgHoldFill.fillAmount = shown;
            m_rectHoldTip.localEulerAngles = new Vector3(0, 0, -360 * shown);
        }

        /// <summary>收起。关闭棋盘页时它先于棋盘格销毁，之后再调没有作用。</summary>
        internal void Hide()
        {
            if (gameObject != null)
                gameObject.SetActive(false);
        }
    }
}
