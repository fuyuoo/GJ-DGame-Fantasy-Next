using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 阿律立绘的裁剪形状，配合 <see cref="Mask"/>：下半是圆框内侧的半圆，立绘不溢出圆框；上半是矩形，头顶可以伸出去。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergeBoardGuidePortrait : MaskableGraphic
    {
        // 圆框内侧的半径，照策划版 drawGuideDialogue。
        private const float RADIUS = 131f;
        private const int STEPS = 32;

        protected override void Awake()
        {
            useLegacyMeshGeneration = false;
            base.Awake();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var area = rectTransform.rect;
            var center = new Vector2(area.center.x, area.yMin + RADIUS);
            vh.AddVert(center, color, Vector2.zero);
            vh.AddVert(new Vector2(area.xMin, area.yMax), color, Vector2.zero);
            vh.AddVert(new Vector2(area.xMax, area.yMax), color, Vector2.zero);
            vh.AddVert(new Vector2(area.xMax, center.y), color, Vector2.zero);
            vh.AddVert(new Vector2(area.xMin, center.y), color, Vector2.zero);
            vh.AddTriangle(1, 2, 3);
            vh.AddTriangle(1, 3, 4);
            for (int i = 0; i <= STEPS; i++)
            {
                float angle = -Mathf.PI * i / STEPS;
                vh.AddVert(center + RADIUS * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), color, Vector2.zero);
                if (i > 0)
                    vh.AddTriangle(0, 4 + i, 5 + i);
            }
        }
    }
}
