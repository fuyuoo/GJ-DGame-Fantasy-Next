using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 日程窗口文字的上下位置，由 <see cref="StarFont"/> 挂上。同样把中心放在一点，策划版画布上的字偏高、工程字体的字偏低，
    /// 把画出来的字整体上移，节点位置仍照抄策划版的坐标。
    /// </summary>
    [RequireComponent(typeof(Text))]
    public sealed class StarBaseline : BaseMeshEffect
    {
        // 上移的距离与策划版字号的比。
        const float RISE = .09f;

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            float rise = RISE * StarFont.Planned((Text)graphic);
            UIVertex vertex = default;
            for (int i = 0; i < mesh.currentVertCount; i++)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                vertex.position.y += rise;
                mesh.SetUIVertex(vertex, i);
            }
        }
    }
}
