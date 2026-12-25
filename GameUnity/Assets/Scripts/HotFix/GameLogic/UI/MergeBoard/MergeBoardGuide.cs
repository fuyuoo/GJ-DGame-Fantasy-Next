using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘引导的画面：压暗与高亮、两格箭头、阿律的对话框和手指。只照 <see cref="Show"/> 传入的“当前这句”画，不判断该说哪句。
    /// 平时排在设计区域最上层；拿起棋子时降到飞行层之下，手里的棋子不被压暗。摆放计算在 <see cref="MergeBoardGuideLayout"/>。
    /// </summary>
    public partial class MergeBoardGuide
    {
        private const int TEXT_NAME = 51000480;

        private readonly List<MergeGuideBox> m_boxes = new();
        private MergeBoardGuideSettings m_settings;
        private MergeBoardGuideFocus m_focus;
        private MergeBoardGuideActor m_actor;
        private RectTransform m_design;
        private Transform m_fly;
        private Func<MergeGuideTarget, RectTransform> m_nodeOf;
        private MergeGuideLine m_line;
        // 说话的那句的 Key；没有对话时为空，同一句再来按新的一句重新开始（策划版 drawFocus）。
        private string m_spokenKey;
        // 说话的那句在教的道具，没有为 0；接着教同一件时画面不重新渐显，说明与示范之间不闪回普通棋盘（策划版 drawFocus）。
        private int m_spokenTool;
        private bool m_steady;
        private float m_age;
        private float m_handAge;
        private bool m_folded;
        private bool m_lifted;
        // 对话下行在 Prefab 里的位置。
        private Vector2 m_textHome;

        /// <summary>正在照着画的这句，没有时为空；测试照它说的操作。</summary>
        internal MergeGuideLine Line => m_line;

        /// <summary>这一帧画出了手指。</summary>
        internal bool HandShown => m_imgGuideHand.gameObject.activeSelf;

        /// <summary>这一帧画出的高亮框，有箭头的相邻两格已合成一个；没有高亮时为空。</summary>
        internal IReadOnlyList<MergeGuideBox> Boxes => m_boxes;

        /// <summary>动效参数，棋盘页滑订单栏时现读。</summary>
        internal MergeBoardGuideSettings Settings => m_settings;

        /// <summary>阿律，测试读它的动作轨道。</summary>
        internal MergeBoardGuideActor Actor => m_actor;

        /// <summary>由棋盘页在创建后调用一次。</summary>
        /// <param name="design">棋盘页的设计区域，本部件铺满它。</param>
        /// <param name="fly">飞行层，拿起的棋子挂在它下面。</param>
        /// <param name="nodeOf">目标对应的界面节点；不在界面上时返回空。</param>
        internal void Initialize(RectTransform design, Transform fly, Func<MergeGuideTarget, RectTransform> nodeOf)
        {
            m_design = design;
            m_fly = fly;
            m_nodeOf = nodeOf;
        }

        protected override void OnCreate()
        {
            m_settings = GameModule.ResourceModule.LoadAsset<MergeBoardGuideSettings>(nameof(MergeBoardGuideSettings));
            m_focus = m_rectGuideFocus.GetComponent<MergeBoardGuideFocus>();
            m_actor = new MergeBoardGuideActor(m_imgGuideActor.rectTransform, m_imgGuideActor.material,
                gameObject.GetCancellationTokenOnDestroy());
            m_textHome = m_textGuideText.rectTransform.anchoredPosition;
            m_canvasGroupGuide.gameObject.SetActive(false);
            m_imgGuideHand.gameObject.SetActive(false);
        }

        protected override void OnDestroy()
        {
            m_actor?.Clear();
            if (m_settings != null)
                GameModule.ResourceModule.UnloadAsset(m_settings);
            m_settings = null;
        }

        /// <summary>换成 <paramref name="line"/>，为空时全部收起。可以每帧调用：同一个 Key 不重播动作、不解除收起，手指按最新的画。</summary>
        internal void Show(MergeGuideLine line)
        {
            if (line?.Hand == null || line.Key != m_line?.Key)
                m_handAge = 0f;
            m_line = line;
            if (string.IsNullOrEmpty(line?.Text))
            {
                m_spokenKey = null;
                m_spokenTool = 0;
                return;
            }

            m_textGuideName.text = G.R(TEXT_NAME);
            m_textGuideLead.text = line.Lead;
            m_textGuideText.text = line.Text;
            m_textGuideNext.gameObject.SetActive(line.NextMark);
            m_textGuideText.rectTransform.anchoredPosition = m_textHome +
                (string.IsNullOrEmpty(line.Lead) ? Vector2.up * MergeBoardGuideLayout.SINGLE_LINE_RAISE : Vector2.zero);
            if (line.Key == m_spokenKey)
                return;
            m_spokenKey = line.Key;
            m_steady = line.Aiming || line.Tool != 0 && line.Tool == m_spokenTool;
            m_spokenTool = line.Tool;
            m_age = 0f;
            m_folded = false;
            m_actor.Speak(line.Cheer);
        }

        /// <summary>对话正显示着，没有被收起。</summary>
        internal bool DialogueShown => m_btnGuideDialogue.gameObject.activeInHierarchy;

        /// <summary>对话显示着，屏幕上的这一点落在它的头像、名字条或气泡上。</summary>
        internal bool DialogueAt(Vector2 screenPoint, Camera camera) => DialogueShown &&
            m_btnGuideDialogue.GetComponent<MergeBoardGuideHit>().IsRaycastLocationValid(screenPoint, camera);

        /// <summary>每帧更新画面。</summary>
        /// <param name="lifted">拿起的棋子所在的格子，没有拿起为 -1。</param>
        internal void Tick(float deltaSeconds, int lifted)
        {
            Layer(lifted >= 0);
            // 阿律第一次说话时先等骨骼加载好，对话、高亮和手指再一起出现，头像框不会空着。
            if (m_spokenKey != null && !m_actor.Ready)
            {
                m_imgGuideHand.gameObject.SetActive(false);
                return;
            }
            ShowFocus(deltaSeconds, lifted);
            ShowHand(deltaSeconds, lifted);
        }

        private void ShowFocus(float deltaSeconds, int lifted)
        {
            bool shown = m_spokenKey != null && Collect(lifted);
            m_canvasGroupGuide.gameObject.SetActive(shown);
            if (!shown)
            {
                m_boxes.Clear();
                return;
            }

            m_age += deltaSeconds;
            m_canvasGroupGuide.alpha = m_steady ? 1f : Mathf.SmoothStep(0f, 1f, m_age / m_settings.FadeSeconds);
            MergeGuideBox from = m_boxes[0], to = m_boxes[^1];
            // 没有箭头的两个目标（发夹和它的材料）紧挨着也各画各的框。
            if (m_boxes.Count == 2 && m_line.Arrow && MergeBoardGuideLayout.Joined(from, to))
            {
                m_boxes.Clear();
                m_boxes.Add(MergeBoardGuideLayout.Union(from, to));
            }
            float pulse = m_settings.Pulse(m_age);
            // 拖着在教的道具时高亮就是落点，压暗和对话都照平时。
            bool dragging = lifted >= 0 && !m_line.Aiming;
            m_focus.Draw(m_boxes, dragging ? m_settings.VeilDragAlpha : m_settings.Veil(m_age), pulse * m_settings.PulseWidth);
            if (m_line.Arrow && !dragging)
                m_focus.Arrow(from, to, pulse * m_settings.ArrowSway, m_age * m_settings.DashSpeed);

            bool talking = !dragging && !m_folded;
            m_btnGuideDialogue.gameObject.SetActive(talking);
            if (!talking)
                return;
            float height = m_design.rect.height;
            float top = (Screen.height - Screen.safeArea.yMax) * height / Screen.height;
            float bottom = height - Screen.safeArea.yMin * height / Screen.height;
            float y = MergeBoardGuideLayout.DialogueTop(m_boxes, MergeBoardGuideLayout.PrefersBelow(m_line.Focus), top, bottom);
            if (m_line.KeepClearRows.Count > 0 && Measure(new MergeGuideTarget(MergeGuideTargetKind.Cell)) is { } corner)
                y = MergeBoardGuideLayout.KeepClear(y, m_boxes[0], corner, m_line.KeepClearRows);
            float scale = 1f;
            if (m_line.DialogueLeft)
                (y, scale) = MergeBoardGuideLayout.DialogueLeftOf(m_boxes[0], top);
            m_btnGuideDialogue.transform.localScale = new Vector3(scale, scale, 1f);
            // 跟着落点换句时不再上升，免得每移一格跳一下。
            float rise = m_line.Aiming ? 0f : m_settings.RiseLeft(m_age);
            ((RectTransform)m_btnGuideDialogue.transform).anchoredPosition = new Vector2(0f, -(y + rise));
        }

        // 收集高亮框。目标没有完整露出，或拿起的不是要合的两格时，整层不画。
        private bool Collect(int lifted)
        {
            m_boxes.Clear();
            // 只有两格教学才有要拖的东西；教道具时拿起在教的那件会换成跟着落点的一句，拿起别的都收起。
            if (lifted >= 0 && !m_line.Aiming && (!m_line.Arrow || m_line.Tool != 0))
                return false;
            bool holding = lifted < 0 || m_line.Aiming;
            // 每帧都来，按下标遍历：对接口 foreach 会分配枚举器。
            for (int i = 0; i < m_line.Focus.Count; i++)
            {
                var target = m_line.Focus[i];
                if (Measure(target) is not { } box)
                    return false;
                m_boxes.Add(box);
                holding |= target.Kind == MergeGuideTargetKind.Cell && target.Id == lifted;
            }
            return m_boxes.Count > 0 && holding;
        }

        private void ShowHand(float deltaSeconds, int lifted)
        {
            var box = lifted < 0 && m_line?.Hand is { } target ? Measure(target) : null;
            if (box is { } to && m_line.HandFrom is { } start)
                box = Measure(start) is { } from ? MergeBoardGuideLayout.Between(from, to, m_settings.Slide(m_handAge)) : null;
            m_imgGuideHand.gameObject.SetActive(box != null);
            if (box == null)
                return;

            var pose = MergeBoardGuideLayout.Hand(m_line.Hand.Value.Kind, box.Value, m_spokenKey == null, m_line.HandHints, m_design.rect.height);
            float up = 1f - m_settings.Tap(m_handAge);
            m_handAge += deltaSeconds;
            var hand = m_imgGuideHand.rectTransform;
            float shift = m_settings.TapDistance * box.Value.Scale * up;
            hand.anchoredPosition = new Vector2(pose.X + shift, -pose.Y - shift);
            hand.sizeDelta = new Vector2(pose.Width, pose.Width * MergeBoardGuideLayout.HAND_ASPECT);
            hand.localScale = Vector3.one * Mathf.Lerp(m_settings.TapScale, 1f, up);
        }

        private MergeGuideBox? Measure(MergeGuideTarget target)
        {
            if (target.Kind != MergeGuideTargetKind.Area)
                return Measure(m_design, m_nodeOf(target), target.Kind);
            return Measure(new MergeGuideTarget(MergeGuideTargetKind.Cell, target.Id)) is { } first &&
                   Measure(new MergeGuideTarget(MergeGuideTargetKind.Cell, target.Last)) is { } last
                ? MergeBoardGuideLayout.Union(first, last) : null;
        }

        /// <summary>
        /// 目标节点在设计区域里的高亮框；节点不在界面上或左右没有完整露出（订单栏里滑到一半、被屏幕边截掉）时为空。
        /// </summary>
        internal static MergeGuideBox? Measure(RectTransform design, RectTransform node, MergeGuideTargetKind kind)
        {
            if (node == null || !node.gameObject.activeInHierarchy)
                return null;

            // 节点自己可能在弹跳、呼吸：大小按父节点的缩放算，框不跟着抖。
            float scale = node.parent.lossyScale.x / design.lossyScale.x;
            Vector2 center = design.InverseTransformPoint(node.TransformPoint(node.rect.center));
            var area = design.rect;
            float x = center.x - area.xMin, y = area.yMax - center.y;
            Vector2 size = node.rect.size * scale;
            if (x - size.x / 2 < -1f || x + size.x / 2 > area.width + 1f)
                return null;
            var padding = MergeBoardGuideLayout.Padding(kind);
            return new MergeGuideBox(x, y, size.x + 2 * padding.X * scale, size.y + 2 * padding.Y * scale, scale);
        }

        private void Layer(bool lifted)
        {
            if (lifted == m_lifted)
                return;
            m_lifted = lifted;
            if (lifted)
                rectTransform.SetSiblingIndex(m_fly.GetSiblingIndex());
            else
                rectTransform.SetAsLastSibling();
        }

        // 点阿律或气泡只收起对话，高亮和箭头还在。
        private partial void OnClickGuideDialogueBtn() => m_folded = true;
    }
}
