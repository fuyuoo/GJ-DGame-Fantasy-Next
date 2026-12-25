using UnityEngine;

namespace GameLogic
{
    /// <summary>道具瞄准时一格的高亮底（策划版 <c>drawBoard</c> 的 <c>preview.list</c>）。画一次后不再变，随节点显隐。</summary>
    [RequireComponent(typeof(MergeToolPaint))]
    public sealed class MergeToolTile : MonoBehaviour
    {
        private static readonly Color32 s_fill = new(114, 255, 222, 122);
        private static readonly Color32 s_line = new(12, 199, 171, 255);

        private void Awake()
        {
            const float size = 142f, inset = (MergeToolWindPlan.CELL - size) / 2;
            var paint = GetComponent<MergeToolPaint>();
            paint.Begin();
            paint.Panel(inset, inset, size, size, 15, s_fill, 1);
            paint.Frame(inset, inset, size, size, 15, 4, s_line, 1);
            paint.End();
        }
    }
}
