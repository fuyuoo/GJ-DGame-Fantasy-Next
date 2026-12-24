using UnityEngine;

namespace GameLogic
{
    /// <summary>引导对话框的触区：只有头像、名字条和气泡接点击，其余透明处交给下面的棋盘。</summary>
    public sealed class MergeBoardGuideHit : MonoBehaviour, ICanvasRaycastFilter
    {
        public bool IsRaycastLocationValid(Vector2 point, Camera eventCamera)
        {
            var rect = (RectTransform)transform;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, point, eventCamera, out var local) &&
                   MergeBoardGuideLayout.DialogueContains(local.x - rect.rect.xMin, rect.rect.yMax - local.y);
        }
    }
}
