using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    public class MergeBoardUI : MergeScreen
    {
        private RectTransform m_grid;
        private Text m_feedback;
        private Button m_retry;
        private Image[] m_cells;
        private Text[] m_labels;
        private int m_columns;
        private int m_rows;
        private int m_dragSource = -1;
        private bool m_canDrag;
        private MergeBoardViewLogic m_viewLogic;
        private bool m_confirmClear;

        protected override void OnCreate()
        {
            base.OnCreate();
            AddText(CreateRect("Title", Content, 0.25f, 0.80f, 0.75f, 0.94f), "二合棋盘", 48);
            AddButton(CreateRect("CloseMergeBoard", Content, 0.05f, 0.81f, 0.22f, 0.92f),
                "返回", 30, PANEL, Close);

            var gridArea = CreateRect("GridArea", Content, 0.12f, 0.23f, 0.88f, 0.76f);
            m_grid = CreateRect("Board", gridArea, 0, 0, 1, 1);
            var fit = m_grid.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            m_feedback = AddText(CreateRect("MergeFeedback", Content, 0.08f, 0.07f, 0.92f, 0.20f), "", 34);
            m_retry = AddButton(CreateRect("RetryMergeSync", Content, 0.35f, 0.025f, 0.65f, 0.09f),
                "重试", 28, ACCENT, () => m_viewLogic.Retry());

            var session = (IMergeBoardSession)UserData;
            if (session is OfflineMergeBoardSession offline)
            {
                AddButton(CreateRect("SaveGMBoard", Content, 0.08f, 0.025f, 0.47f, 0.09f),
                    "保存", 28, PANEL, offline.Save);
                Button clear = null;
                clear = AddButton(CreateRect("ClearGMBoard", Content, 0.53f, 0.025f, 0.92f, 0.09f),
                    "清空", 28, PANEL, () =>
                {
                    if (m_confirmClear)
                        offline.Clear();
                    m_confirmClear = !m_confirmClear;
                    clear.GetComponentInChildren<Text>().text = m_confirmClear ? G.R("确认清空") : G.R("清空");
                });
            }
            m_viewLogic = new MergeBoardViewLogic(session, Render);
        }

        protected override void OnRefresh() => m_viewLogic.Refresh();

        protected override void RegisterEvent()
        {
            AddUIEvent<IMergeBoardSession, MergeCompleted>(IMergeBoardEvent_Event.OnMergeBoardItemMerged,
                (session, change) => m_viewLogic.OnItemMerged(session, change));
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardChanged,
                session => m_viewLogic.OnBoardChanged(session));
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardRestored,
                session => m_viewLogic.OnStateRestored(session));
        }

        private void Render(int width, int height, string[] labels, string feedback, bool canDrag, bool canRetry)
        {
            if (m_columns != width || m_rows != height)
                CreateCells(width, height, labels.Length);

            for (int i = 0; i < labels.Length; i++)
                m_labels[i].text = labels[i];

            m_feedback.text = feedback;
            m_retry.gameObject.SetActive(canRetry);
            m_canDrag = canDrag;
        }

        private void CreateCells(int width, int height, int count)
        {
            if (m_cells != null)
            {
                foreach (var cell in m_cells)
                {
                    cell.gameObject.SetActive(false);
                    Object.Destroy(cell.gameObject);
                }
            }

            m_columns = width;
            m_rows = height;
            m_grid.GetComponent<AspectRatioFitter>().aspectRatio = (float)width / height;
            m_cells = new Image[count];
            m_labels = new Text[count];
            const float GAP = 0.035f;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                int column = i % width;
                int row = height - 1 - i / width;
                var rect = CreateRect($"MergeCell{i}", m_grid, (column + GAP) / width, (row + GAP) / height,
                    (column + 1 - GAP) / width, (row + 1 - GAP) / height);
                var image = rect.gameObject.AddComponent<Image>();
                image.color = PANEL;
                m_cells[i] = image;
                m_labels[i] = AddText(CreateRect("Label", rect, 0, 0, 1, 1), "", 64);

                var listener = UIDragListener.Get(rect.gameObject);
                listener.AddOnBeginDragListener(pointer =>
                {
                    if (m_canDrag && pointer.button == PointerEventData.InputButton.Left)
                    {
                        m_dragSource = index;
                        image.color = ACCENT;
                    }
                });
                listener.AddOnEndDragListener(pointer => OnDrop(index, pointer));
            }
        }

        private void OnDrop(int source, PointerEventData pointer)
        {
            if (pointer.button != PointerEventData.InputButton.Left || source != m_dragSource)
                return;

            m_dragSource = -1;
            m_cells[source].color = PANEL;
            var hit = pointer.pointerCurrentRaycast.gameObject;
            int target = System.Array.FindIndex(m_cells, cell => cell.gameObject == hit);
            m_viewLogic.Drag(source, target);
        }
    }

    public sealed class GmMergeBoardUI : MergeBoardUI
    {
    }
}
