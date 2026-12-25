using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 风柱的前半或后半。网格是编辑器生成的资源（<c>MergeToolCycloneMesh</c>），形状在着色器 <c>DGame/UI/MergeToolCyclone</c> 里按时间算，
    /// 每帧只传几个参数：上万次三角函数不放在热更代码里算。节点位置是风眼。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergeToolCyclone : MaskableGraphic
    {
        private static readonly int s_time = Shader.PropertyToID("_ToolTime");
        private static readonly int s_spin = Shader.PropertyToID("_Spin");
        private static readonly int s_pink = Shader.PropertyToID("_Pink");
        private static readonly int s_size = Shader.PropertyToID("_Size");
        private static readonly int s_hole = Shader.PropertyToID("_HoleTurn");
        private static readonly int s_front = Shader.PropertyToID("_Front");

        [SerializeField] private Texture m_sheet;
        [SerializeField] private Mesh m_mesh;
        [SerializeField] private bool m_front;

        private Material m_instance;

        public override Texture mainTexture => m_sheet;

        internal int VertexCount => m_mesh.vertexCount;

        protected override void Awake()
        {
            base.Awake();
            if (!Application.isPlaying)
                return;
            m_instance = new Material(material);
            material = m_instance;
        }

        protected override void OnDestroy()
        {
            if (m_instance != null)
                Destroy(m_instance);
            base.OnDestroy();
        }

        protected override void UpdateGeometry() => canvasRenderer.SetMesh(m_mesh);

        /// <param name="time">风柱自己的时间，决定摆动。</param>
        /// <param name="spin">累计转数。</param>
        /// <param name="pink">粉色的一股，否则青色。</param>
        /// <param name="holeTurn">风眼里弧线每转一圈的弧度，双风反向。</param>
        internal void Show(MergeToolEye eye, float time, float spin, bool pink, float holeTurn)
        {
            rectTransform.anchoredPosition = new Vector2(eye.X, -eye.Y);
            // 画布批次里的顶点已换算到根画布坐标，着色器拿不到节点缩放，由这里传。
            float unit = rectTransform.lossyScale.x / canvas.rootCanvas.transform.lossyScale.x;
            // 带遮罩时用的是材质副本，两份都要写。
            Apply(m_instance);
            var drawn = materialForRendering;
            if (drawn != m_instance)
                Apply(drawn);

            void Apply(Material target)
            {
                target.SetFloat(s_time, time);
                target.SetFloat(s_spin, spin);
                target.SetFloat(s_pink, pink ? 1 : 0);
                target.SetVector(s_size, new Vector4(eye.Size * unit, eye.Height * unit, 0, 0));
                target.SetFloat(s_hole, holeTurn);
                target.SetFloat(s_front, m_front ? 1 : -1);
            }
        }
    }
}
