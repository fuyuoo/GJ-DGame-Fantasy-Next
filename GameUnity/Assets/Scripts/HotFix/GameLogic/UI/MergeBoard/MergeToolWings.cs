using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 道具表现里画蝴蝶的一层：同一张蝴蝶发夹图拆成左翅、身体、右翅，两只翅膀各绕自己的铰链扇动（策划版 <c>butterfly-motion.js</c> 的 <c>wings</c>）。
    /// 几只蝴蝶画在同一张网格里，后画的盖在上面。坐标是棋盘像素，向下为正，节点的 pivot 在左上角。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergeToolWings : MaskableGraphic
    {
        // 图标四周有留白，策划版的原图没有，按图案大小对齐。
        private const float ART = 1.13f;
        // 翅膀与身体的分界，离中线的格数。
        private const float HINGE = 0.074f;
        // 翅膀合起时外缘抬高的比例。
        private const float LIFT = 0.34f;

        private readonly List<UIVertex> m_vertices = new();
        // 只有写共用网格时才用。
        private VertexHelper m_helper;
        private Sprite m_sprite;

        public override Texture mainTexture => m_sprite != null ? m_sprite.texture : s_WhiteTexture;

        /// <summary>蝴蝶发夹的棋子图标，左右对称、身体居中。</summary>
        internal void Show(Sprite sprite)
        {
            m_sprite = sprite;
            SetMaterialDirty();
        }

        internal void Begin() => m_vertices.Clear();

        internal void End() => SetVerticesDirty();

        /// <summary>把画好的图形写进 <paramref name="mesh"/>：几个节点共用一张网格时，本节点只负责画、自己不显示，不调 <see cref="End"/>。</summary>
        internal void Write(Mesh mesh)
        {
            m_helper ??= new VertexHelper();
            OnPopulateMesh(m_helper);
            m_helper.FillMesh(mesh);
        }

        /// <summary>整张图标，不拆翅膀；<paramref name="size"/> 是图案的宽，1 是一格。</summary>
        internal void Plain(float x, float y, float size, float angle)
        {
            if (m_sprite == null)
                return;
            var pose = new Pose(new Vector2(x, y), size * MergeToolWindPlan.CELL, angle, Color.white, DataUtility.GetOuterUV(m_sprite));
            Quad(pose, -ART / 2, ART / 2, 0, 1, 0);
        }

        /// <param name="size">翼展，1 是一格宽。</param>
        /// <param name="angle">顺时针弧度。</param>
        /// <param name="time">扇动的时刻。</param>
        /// <param name="flap">扇动幅度，1 是全幅。</param>
        /// <param name="bank">转弯的倾斜，-1 到 1：外侧的翅膀扇得更开。</param>
        internal void Draw(float x, float y, float size, float angle, float time, float alpha = 1, float flap = 1, float bank = 0)
        {
            if (size <= 0 || alpha <= 0 || m_sprite == null)
                return;
            float turn = (0.5f - 0.5f * Mathf.Cos(time * 27)) * 1.18f * flap;
            const float edge = ART / 2;
            var pose = new Pose(new Vector2(x, y), size * MergeToolWindPlan.CELL, angle, new Color(1, 1, 1, Mathf.Clamp01(alpha)), DataUtility.GetOuterUV(m_sprite));
            for (int side = -1; side <= 1; side += 2)
            {
                float fold = turn * (1 + side * bank * 0.16f);
                Quad(pose, side < 0 ? -edge : HINGE, side < 0 ? -HINGE : edge, side * HINGE, Mathf.Cos(fold), -side * Mathf.Sin(fold) * LIFT);
            }
            // 身体盖住两边的接缝。
            Quad(pose, -HINGE - 0.003f, HINGE + 0.003f, 0, 1, 0);
        }

        protected override void OnPopulateMesh(VertexHelper helper)
        {
            helper.Clear();
            for (int i = 0; i < m_vertices.Count; i++)
                helper.AddVert(m_vertices[i]);
            for (int i = 0; i < m_vertices.Count; i += 4)
            {
                helper.AddTriangle(i, i + 1, i + 2);
                helper.AddTriangle(i, i + 2, i + 3);
            }
        }

        private readonly struct Pose
        {
            private readonly Vector2 m_center;
            private readonly Vector2 m_axis;
            private readonly Color m_color;
            private readonly Vector4 m_uv;

            public Pose(Vector2 center, float unit, float angle, Color color, Vector4 uv)
            {
                m_center = center;
                m_axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * unit;
                m_color = color;
                m_uv = uv;
            }

            // from 是原图上的横向位置，x、y 是折叠后的位置；两者都以图案中心为原点、向下为正，单位是翼展。
            public UIVertex Vertex(float from, float top, float x, float y)
            {
                var vertex = UIVertex.simpleVert;
                vertex.position = new Vector3(m_center.x + x * m_axis.x - y * m_axis.y, -(m_center.y + x * m_axis.y + y * m_axis.x));
                vertex.uv0 = new Vector2(Mathf.LerpUnclamped(m_uv.x, m_uv.z, from / ART + 0.5f), top < 0 ? m_uv.w : m_uv.y);
                vertex.color = m_color;
                return vertex;
            }
        }

        // 绕 pivot 横向压窄 squash 倍，同时按离铰链的距离上下错开。
        private void Quad(in Pose pose, float left, float right, float pivot, float squash, float shear)
        {
            const float half = ART / 2;
            m_vertices.Add(Fold(pose, left, -half));
            m_vertices.Add(Fold(pose, right, -half));
            m_vertices.Add(Fold(pose, right, half));
            m_vertices.Add(Fold(pose, left, half));

            UIVertex Fold(in Pose pose, float x, float y) => pose.Vertex(x, y, pivot + (x - pivot) * squash, y + (x - pivot) * shear);
        }
    }
}
