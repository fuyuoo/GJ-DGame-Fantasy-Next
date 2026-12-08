using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>棋盘页。布局与素材按来源工程 UI_ItemBoard、UI_TopBar 还原；顶栏、订单栏和临时奖励仓目前是静态界面。</summary>
    public class MergeBoardUI : UIWindow
    {
        private const string INFO = "Design/BottomPart/InfoPart/InfoBg/";
        private const int TEXT_CLEAR = 51000009;
        private const int TEXT_CONFIRM_CLEAR = 51000010;
        // 来源 CBoardSafeSize、CBoardReferenceSize 换算到 1220 宽设计稿的高度。
        private const float SAFE_HEIGHT = 2169f;
        private const float REFERENCE_HEIGHT = 2350f * 1220f / 1080f;

        private GridLayoutGroup m_gridBoard;
        private Transform m_tfChoose;
        private Text m_textFeedback;
        private Button m_btnClose;
        private Button m_btnBag;
        private Button m_btnRetry;
        private Button m_btnSave;
        private Button m_btnClear;
        private readonly List<MergeBoardCell> m_cells = new();
        private readonly Dictionary<string, Sprite> m_sprites = new();
        private MergeInitialCell[] m_initialCells;
        private int m_columns;
        private int m_dragSource = -1;
        private bool m_canDrag;
        private MergeBoardViewLogic m_viewLogic;
        private bool m_confirmClear;

        public override bool FullScreen => true;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void ScriptGenerator()
        {
            m_gridBoard = FindChildComponent<GridLayoutGroup>("Design/BoardPart/BoardGrid");
            m_tfChoose = FindChild("Design/BoardPart/TempEffect");
            m_textFeedback = FindChildComponent<Text>(INFO + "InfoParent/MergeFeedback");
            m_btnClose = FindChildComponent<Button>("Design/BottomPart/MatePart/CloseMergeBoard");
            m_btnBag = FindChildComponent<Button>("Design/BottomPart/BagPart/BtnBag");
            m_btnRetry = FindChildComponent<Button>(INFO + "GmButtons/RetryMergeSync");
            m_btnSave = FindChildComponent<Button>(INFO + "GmButtons/SaveGMBoard");
            m_btnClear = FindChildComponent<Button>(INFO + "GmButtons/ClearGMBoard");
            m_btnClose.onClick.AddListener(Close);
            m_btnBag.onClick.AddListener(() => GameModule.UIModule.ShowWindow<MergeBackpackUI>());
            m_btnRetry.onClick.AddListener(() => m_viewLogic.Retry());
        }

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform);
            FitBoard();
            var session = (IMergeBoardSession)UserData;
            if (session is OfflineMergeBoardSession offline)
            {
                m_btnSave.gameObject.SetActive(true);
                m_btnClear.gameObject.SetActive(true);
                m_btnSave.onClick.AddListener(offline.Save);
                m_btnClear.onClick.AddListener(() =>
                {
                    if (m_confirmClear)
                        offline.Clear();
                    m_confirmClear = !m_confirmClear;
                    m_btnClear.GetComponentInChildren<UITextIDBinder>().TextID =
                        m_confirmClear ? TEXT_CONFIRM_CLEAR : TEXT_CLEAR;
                });
            }
            m_viewLogic = new MergeBoardViewLogic(session, Render);
        }

        /// <summary>
        /// 来源 UI_ItemBoard.RefreshBoardScale 的简化移植：短屏时棋盘顶部贴近上标记，标准屏按来源版式，
        /// 放不下才等比缩小；订单栏跟随棋盘顶部。窗景背景不随屏幕重排。
        /// </summary>
        private void FitBoard()
        {
            var board = (RectTransform)FindChild("Design/BoardPart");
            var orders = (RectTransform)FindChild("Design/OrderPart");
            var topMark = (RectTransform)FindChild("Design/BoardMark/Top");
            var bottomMark = (RectTransform)FindChild("Design/BoardMark/Bottom");
            float height = ((RectTransform)board.parent).rect.height;
            float authoredTop = board.anchoredPosition.y + board.rect.yMax * board.localScale.y;
            float shortInset = Mathf.Min(height, SAFE_HEIGHT) * (1 - topMark.anchorMin.y) -
                               (topMark.anchoredPosition.y + topMark.rect.yMin);
            float referenceInset = REFERENCE_HEIGHT * 0.5f - authoredTop;
            float boardTop = height * 0.5f -
                             Mathf.Lerp(shortInset, referenceInset, Mathf.InverseLerp(SAFE_HEIGHT, REFERENCE_HEIGHT, height)) -
                             Mathf.Max(0, height - REFERENCE_HEIGHT) * 0.5f;
            float bottom = -height * 0.5f + bottomMark.anchoredPosition.y + bottomMark.rect.yMax;
            float scale = Mathf.Min(board.localScale.y, (boardTop - bottom) / board.rect.height);
            board.localScale = new Vector3(scale, scale, 1);
            board.anchoredPosition = new Vector2(board.anchoredPosition.x, boardTop - board.rect.yMax * scale);
            orders.anchoredPosition += Vector2.up * (boardTop - authoredTop + (REFERENCE_HEIGHT - height) * 0.5f);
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

        protected override void OnDestroy()
        {
            foreach (var sprite in m_sprites.Values)
                GameModule.ResourceModule.UnloadAsset(sprite);
        }

        private void Render(int width, int[] pieces, string feedback, bool canDrag, bool canRetry)
        {
            if (m_columns != width || m_cells.Count != pieces.Length)
                CreateCells(width, pieces.Length);

            for (int i = 0; i < pieces.Length; i++)
            {
                // 格子状态暂按初始棋盘表显示；随指令变化的状态由 #10 接入。
                var initial = m_initialCells[i];
                bool hasReward = initial is { State: CellState.RewardMask } && initial.Rewards.Count > 0;
                m_cells[i].Show(pieces[i] == 0 ? null : Icon(TbMergePieceConfig.DataMap[pieces[i]].Icon),
                    initial?.State ?? CellState.Normal, initial?.UnlockDay ?? 0,
                    hasReward ? Icon(RewardIcon(initial.Rewards[0])) : null, hasReward ? initial.Rewards[0].Count : 0);
            }

            m_textFeedback.text = feedback;
            m_btnRetry.gameObject.SetActive(canRetry);
            m_canDrag = canDrag;
        }

        private void CreateCells(int width, int count)
        {
            foreach (var cell in m_cells)
            {
                cell.gameObject.SetActive(false);
                cell.Destroy();
            }

            m_cells.Clear();
            m_columns = width;
            m_gridBoard.constraintCount = width;
            m_initialCells = new MergeInitialCell[count];
            foreach (var initial in MergeBoardTables.Rules.InitialBoard)
            {
                int index = initial.Y * width + initial.X;
                if (initial.X < width && index < count)
                    m_initialCells[index] = initial;
            }

            for (int i = 0; i < count; i++)
            {
                int index = i;
                var cell = CreateWidgetByPath<MergeBoardCell>(m_gridBoard.transform, nameof(MergeBoardCell));
                cell.gameObject.name = $"MergeCell{i}";
                m_cells.Add(cell);

                var listener = UIDragListener.Get(cell.gameObject);
                listener.AddOnBeginDragListener(pointer =>
                {
                    if (m_canDrag && pointer.button == PointerEventData.InputButton.Left)
                    {
                        m_dragSource = index;
                        m_tfChoose.position = cell.rectTransform.position;
                        m_tfChoose.gameObject.SetActive(true);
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
            m_tfChoose.gameObject.SetActive(false);
            var hit = pointer.pointerCurrentRaycast.gameObject;
            int target = hit == null ? -1 : m_cells.FindIndex(cell => hit.transform.IsChildOf(cell.rectTransform));
            m_viewLogic.Drag(source, target);
        }

        private static string RewardIcon(RewardEntry reward) => reward.Type switch
        {
            RewardType.Stamina => "ci_s_energy_big",
            RewardType.Gold => "ci_s_coin_big",
            RewardType.Diamond => "ci_s_diamond_big",
            _ => TbMergePieceConfig.DataMap[reward.PieceId].Icon
        };

        private Sprite Icon(string location)
        {
            if (!m_sprites.TryGetValue(location, out var sprite))
                m_sprites[location] = sprite = GameModule.ResourceModule.LoadAsset<Sprite>(location);
            return sprite;
        }
    }

    public sealed class GmMergeBoardUI : MergeBoardUI
    {
        public override string AssetLocation => nameof(MergeBoardUI);
    }

    internal static class MergeDesign
    {
        /// <summary>来源界面按 1220 宽设计，Design 节点整体缩放到本工程画布宽度，这里补齐高度。</summary>
        public static void Fit(RectTransform window)
        {
            var design = (RectTransform)window.Find("Design");
            design.sizeDelta = new Vector2(design.sizeDelta.x, window.rect.height / design.localScale.y);
        }
    }
}
