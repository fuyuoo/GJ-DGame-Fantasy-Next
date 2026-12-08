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
        // 来源 UI_ItemBoard 的 CBoardSafeSize、CBoardReferenceSize。
        private static readonly Vector2 s_safeSize = new(1220f, 2169f);
        private static readonly Vector2 s_referenceSize = new(1080f, 2350f);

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
        /// 来源 UI_ItemBoard.RefreshBoardScale 与 TryAlignBoardOrdersAndWindow 的移植：棋盘顶部在短屏标记和标准构图间过渡，
        /// 放不下才等比缩小；订单卡底边贴棋盘上方，窗框和窗景跟随。信息栏标题对齐没有移植。
        /// </summary>
        private void FitBoard()
        {
            var board = (RectTransform)FindChild("Design/BoardPart");
            var frame = (RectTransform)board.parent;
            var orders = (RectTransform)FindChild("Design/OrderPart");
            var scroll = (RectTransform)orders.Find("ScrollView");
            var cell = (RectTransform)orders.Find("TaskItem");
            var card = (RectTransform)cell.Find("OrdeItem");
            var scenery = (RectTransform)FindChild("Design/bg/Top");
            var window = (RectTransform)scenery.Find("GameImage");
            var topMark = (RectTransform)FindChild("Design/BoardMark/Top");
            var bottomMark = (RectTransform)FindChild("Design/BoardMark/Bottom");

            Rect rect = frame.rect;
            float widthScale = rect.width / s_safeSize.x;
            float safeHeight = s_safeSize.y * widthScale;
            float referenceHeight = s_referenceSize.y * rect.width / s_referenceSize.x;
            float shortInset = Mathf.Min(rect.height, safeHeight) * (1 - topMark.anchorMin.y) -
                               (topMark.anchoredPosition.y + topMark.rect.yMin) * widthScale;
            float referenceInset = referenceHeight * (1 - board.anchorMin.y) -
                                   (board.anchoredPosition.y + board.rect.yMax * board.localScale.y) * widthScale;
            float boardTop = rect.yMax -
                             Mathf.Lerp(shortInset, referenceInset, Mathf.InverseLerp(safeHeight, referenceHeight, rect.height)) -
                             Mathf.Max(0, rect.height - referenceHeight) * 0.5f;
            float bottom = Mathf.Lerp(rect.yMin, rect.yMax, bottomMark.anchorMin.y) +
                           (bottomMark.anchoredPosition.y + bottomMark.rect.yMax) * widthScale;
            float scale = Mathf.Min(board.localScale.y * widthScale, (boardTop - bottom) / board.rect.height);

            // 订单卡底边在订单栏内的位置：卡片单元贴滚动视口底边。
            float cardBottomInOrders = scroll.anchoredPosition.y + scroll.rect.yMin + cell.rect.height * 0.5f +
                                       card.anchoredPosition.y + card.rect.yMin;
            float targetCardBottom = boardTop + topMark.rect.height * widthScale * Mathf.Min(1, rect.height / referenceHeight);
            var windowY = VerticalRange(frame, window);
            var sceneryY = VerticalRange(frame, scenery);
            float windowTopBleed = windowY.y - rect.yMax;
            float windowHeight = rect.yMax - targetCardBottom + windowTopBleed +
                                 orders.localPosition.y + cardBottomInOrders - windowY.x;
            float sceneryStart = (windowY.y - sceneryY.y) / (windowY.y - windowY.x) * windowHeight;
            float sceneryHeight = (sceneryY.y - sceneryY.x) / (windowY.y - windowY.x) * windowHeight;

            orders.anchoredPosition += Vector2.up *
                                       (targetCardBottom - orders.localPosition.y - cardBottomInOrders * orders.localScale.y);
            scenery.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, sceneryStart - windowTopBleed, sceneryHeight);
            window.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, -sceneryStart, windowHeight);
            board.localScale = new Vector3(scale, scale, 1);
            board.anchoredPosition = new Vector2(board.anchoredPosition.x, boardTop - board.rect.yMax * scale);
        }

        /// <summary>节点上下边在 frame 本地坐标中的 y（x 为下边，y 为上边）。</summary>
        private static Vector2 VerticalRange(RectTransform frame, RectTransform target)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            return new Vector2(frame.InverseTransformPoint(corners[0]).y, frame.InverseTransformPoint(corners[1]).y);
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
        /// <summary>来源界面运行时根节点宽 1080，Design 节点按此宽度整体缩放到本工程画布，这里补齐高度。</summary>
        public static void Fit(RectTransform window)
        {
            var design = (RectTransform)window.Find("Design");
            design.sizeDelta = new Vector2(design.sizeDelta.x, window.rect.height / design.localScale.y);
        }
    }
}
