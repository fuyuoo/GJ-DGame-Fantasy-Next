using System;
using System.Collections.Generic;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Point = DGame.SharedGameplay.ScheduleInk.Point;
using Stroke = DGame.SharedGameplay.ScheduleInk.Stroke;

namespace GameLogic
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed partial class StarSigningPad : MaskableGraphic, IPointerDownHandler, IDragHandler, IPointerUpHandler,
        IInitializePotentialDragHandler
    {
        // 签名板的操作提示与日程无关，只有落在签名区外的那条由日程给。
        private const int TEXT_INK_FULL = 51000679;
        private const int TEXT_SIGN_FIRST = 51000681;
        internal const int TEXT_LIFT_PEN = 51000682;
        private const int TEXT_PEN_INTERRUPTED = 51000683;

        List<Stroke> m_strokes = new();
        Stroke m_pen;
        int m_pointer, m_points;
        bool m_preset;
        float m_progress;
        /// <summary>签名区（1080×2400 设计坐标），下标就是笔画的分区。</summary>
        internal Rect[] Areas;
        /// <summary>笔迹由外到内各层的颜色和粗细（设计像素）。</summary>
        internal Color32[] Tones;
        internal IReadOnlyList<float> Widths;
        internal Color32 Guide = Color.white;
        internal int OutsideText;
        /// <summary>写出签名区就断笔、要重新按下；关着时笔迹贴着边走。</summary>
        internal bool LiftsPen;
        internal Action<ScheduleInk> Changed;
        internal Action<int> Hint;
        internal Action PenSound;
        /// <summary>现在能不能落笔。</summary>
        internal Func<bool> CanWrite;
        internal bool Writing => m_pen != null;
        /// <summary>手写时笔尖的位置（设计坐标），没有落笔为空。</summary>
        internal Vector2? Nib => Writing && m_pen.Points.Count > 0 ? StarSigningPrint.Map(Areas[m_pen.Side], m_pen.Points[^1]) : null;

        protected override void Awake()
        {
            useLegacyMeshGeneration = false;
            base.Awake();
        }

        internal void Show(ScheduleInk ink, float progress = 1)
        {
            m_pen = null;
            m_preset = ink?.IsFlower == true;
            m_strokes = m_preset ? StarSigningPrint.Flower : ink?.Unpack() ?? new List<Stroke>();
            m_points = 0;
            foreach (var stroke in m_strokes) m_points += stroke.Points.Count;
            Reveal(progress);
        }

        internal void Reveal(float progress)
        {
            m_progress = progress;
            SetVerticesDirty();
        }

        Vector2 Position(PointerEventData data)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position, data.pressEventCamera, out var p);
            return new Vector2(540 + p.x, 1200 - p.y);
        }

        public void OnInitializePotentialDrag(PointerEventData data) => data.useDragThreshold = false;
        public void OnPointerDown(PointerEventData data)
        {
            if (!CanWrite()) return;
            if (m_pen != null || m_preset || data.button != PointerEventData.InputButton.Left) return;
            var p = Position(data);
            int side = Array.FindIndex(Areas, area => area.Contains(p));
            if (side < 0) { Hint(OutsideText); return; }
            if (m_strokes.Count >= ScheduleInk.MaxStrokes || m_points + 2 > ScheduleInk.MaxPoints)
            {
                Hint(TEXT_INK_FULL);
                return;
            }
            // 一键签名还没描完就落笔：先显示完整笔迹，再接着写。
            m_progress = 1;
            m_pointer = data.pointerId;
            m_pen = new Stroke(side);
            PenSound();
            Sample(p);
        }

        public void OnDrag(PointerEventData data)
        {
            if (m_pen != null && m_pointer == data.pointerId) Sample(Position(data));
        }

        void Sample(Vector2 p)
        {
            var area = Areas[m_pen.Side];
            if (LiftsPen && !area.Contains(p)) { FinishPen(); return; }
            int x = Mathf.Clamp(Mathf.RoundToInt((p.x-area.x) * ScheduleInk.Width / area.width), 9, 391);
            int y = Mathf.Clamp(Mathf.RoundToInt((p.y-area.y) * ScheduleInk.Height / area.height), 12, 248);
            var points = m_pen.Points;
            if (points.Count > 0)
            {
                var prev = points[points.Count-1];
                int dx = prev.X-x, dy = prev.Y-y;
                if (dx*dx + dy*dy <= 9) return;
            }
            if (m_points + points.Count >= ScheduleInk.MaxPoints)
            {
                // 写满上限时留下已写的部分。
                FinishPen();
                Hint(TEXT_INK_FULL);
                return;
            }
            points.Add(new Point(x,y));
            SetVerticesDirty();
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (m_pen == null || m_pointer != data.pointerId) return;
            Sample(Position(data));
            if (m_pen != null) FinishPen();
        }

        // 收成一笔；不足两个点的不算落笔。
        void FinishPen()
        {
            if (m_pen.Points.Count < 2) { CancelPen(); Hint(TEXT_SIGN_FIRST); return; }
            m_points += m_pen.Points.Count;
            m_strokes.Add(m_pen);
            CancelPen();
            Changed(ScheduleInk.Create(m_strokes));
        }

        void CancelPen()
        {
            m_pen = null;
            SetVerticesDirty();
        }

        protected override void OnDisable()
        {
            CancelPen();
            base.OnDisable();
        }

        void OnApplicationPause(bool pause)
        {
            if (pause && Writing) { CancelPen(); Hint(TEXT_PEN_INTERRUPTED); }
        }
        void OnApplicationFocus(bool focus) => OnApplicationPause(!focus);

        static Vector2 Local(Vector2 p) => new(p.x - 540, 1200 - p.y);
        static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, float radius, Color32 color)
        {
            var normal = Vector2.Perpendicular(b - a).normalized * radius;
            int i = mesh.currentVertCount;
            mesh.AddVert(Local(a-normal), color, Vector2.zero);
            mesh.AddVert(Local(b-normal), color, Vector2.zero);
            mesh.AddVert(Local(b+normal), color, Vector2.zero);
            mesh.AddVert(Local(a+normal), color, Vector2.zero);
            mesh.AddTriangle(i,i+1,i+2);
            mesh.AddTriangle(i,i+2,i+3);
        }

        static void Dot(VertexHelper mesh, Vector2 p, float radius, Color32 color)
        {
            int first = mesh.currentVertCount;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4;
                mesh.AddVert(Local(p + radius * new Vector2(Mathf.Cos(a), Mathf.Sin(a))), color, Vector2.zero);
                if (i >= 2) mesh.AddTriangle(first,first+i-1,first+i);
            }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (Areas == null) return;
            if (m_strokes.Count == 0 && !Writing)
            {
                foreach (var pocket in Areas)
                {
                    if (!OnPaper)
                    {
                        DrawStitches(mesh, pocket);
                        continue;
                    }
                    for (int i = 0; i < 2; i++)
                    {
                        float x = i == 0 ? pocket.xMin : pocket.xMax;
                        float y = i == 0 ? pocket.yMin : pocket.yMax;
                        for (float a = pocket.xMin; a + 18 < pocket.xMax; a += 34)
                            Quad(mesh, new Vector2(a,y), new Vector2(a+18,y), 2.5f, Guide);
                        for (float b = pocket.yMin; b + 18 < pocket.yMax; b += 34)
                            Quad(mesh, new Vector2(x,b), new Vector2(x,b+18), 2.5f, Guide);
                    }
                }
                DrawDemo(mesh);
                return;
            }

            Vector2 tip = default;
            void Layer(float width, Color32 color)
            {
                int budget = Mathf.FloorToInt(m_points * m_progress);
                for (int i = 0; i < m_strokes.Count + (Writing ? 1 : 0); i++)
                {
                    bool done = i < m_strokes.Count;
                    var stroke = done ? m_strokes[i] : m_pen;
                    int count = done ? Mathf.Min(stroke.Points.Count, budget) : stroke.Points.Count;
                    if (done) budget -= count;
                    if (Smooth)
                    {
                        if (count == 0) continue;
                        SmoothStroke(mesh, stroke, count, width, color, m_points + (Writing ? m_pen.Points.Count : 0));
                        tip = StarSigningPrint.Map(Areas[stroke.Side], stroke.Points[count - 1]);
                        continue;
                    }
                    var area = Areas[stroke.Side];
                    Vector2 last = default;
                    for (int j = 0; j < count; j++)
                    {
                        var p = StarSigningPrint.Map(area, stroke.Points[j]);
                        if (j > 0) Quad(mesh, last, p, width, color);
                        Dot(mesh, p, width, color);
                        tip = last = p;
                    }
                }
            }
            for (int i = 0; i < Tones.Length; i++) Layer(Widths[i] * .5f, Tones[i]);
            if (m_progress < 1 && tip != default) DrawPen(mesh, tip, m_progress, 1);
        }
    }
}
