using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页。布局与素材按来源工程 UI_ItemBoard、UI_TopBar 还原；显示内容全部来自 <see cref="MergeBoardViewLogic"/> 给的参数，
    /// 表现动画用 DOTween。订单栏的单元排布和订单卡在 <see cref="MergeOrderBar"/>。
    /// </summary>
    public class MergeBoardUI : UIWindow, IMergeBoardView
    {
        private const string INFO = "Design/BottomPart/InfoPart/InfoBg/";
        private const string TOP = "Design/TopBar/";
        private const string DEPOT = "RewardDepot/Rewards/Kuang/";
        private const int TEXT_CLEAR = 51000009;
        private const int TEXT_CONFIRM_CLEAR = 51000010;
        private const int TEXT_SKIP = 51000006;
        private const int TEXT_FREE = 51000016;
        private const int TEXT_GET = 51000017;
        // 来源 UI_ItemBoard 的 CBoardSafeSize、CBoardReferenceSize。
        private static readonly Vector2 s_safeSize = new(1220f, 2169f);
        private static readonly Vector2 s_referenceSize = new(1080f, 2350f);
        private static readonly Rect s_depotEntry = new(33f, 0f, 187.6f, 650f);
        // 来源 ItemBoardChooseFrame：选中框基础缩放 1.5，在 1.0 到 1.15 倍之间呼吸。
        private const float CHOOSE_SCALE = 1.5f;
        private const float CHOOSE_BREATH = 1.15f;
        private const float CHOOSE_BREATH_SECONDS = 0.6f;
        private const float MERGE_FLY_SECONDS = 0.18f;
        private const float MERGE_POP_SECONDS = 0.2f;
        private const float UNMASK_SECONDS = 0.25f;
        private const float REWARD_FLY_SECONDS = 0.5f;
        private const float REWARD_FLY_SIZE = 110f;
        private const float SPAWN_FLY_SECONDS = 0.25f;
        private const float BUBBLE_POP_SECONDS = 0.2f;
        private const float COUNTDOWN_REFRESH_SECONDS = 0.25f;
        private const float DISPOSE_SECONDS = 0.15f;
        private const float ORDER_FLY_SECONDS = 0.35f;
        private const string ORDER_BADGE_NEEDED = "p_s_game_order_undone";
        private const string ORDER_BADGE_READY = "p_s_game_order_finish";

        private GridLayoutGroup m_gridBoard;
        private Transform m_tfChoose;
        private Transform m_tfChooseFrame;
        private Transform m_tfFly;
        private GameObject m_goTitle;
        private Text m_textTitle;
        private Text m_textFeedback;
        private Text m_textDay;
        private Text m_textStamina;
        private Text m_textGold;
        private Text m_textDiamond;
        private GameObject m_goDepot;
        private Image m_imgDepotTop;
        private Text m_textDepotCount;
        private Button m_btnClose;
        private Button m_btnBag;
        private Button m_btnRetry;
        private Button m_btnSave;
        private Button m_btnClear;
        private GameObject m_goStaminaCountdown;
        private Text m_textStaminaCountdown;
        private GameObject m_goActions;
        private Button m_btnPopBubble;
        private Button m_btnReleaseBubble;
        private Text m_textReleasePrice;
        private Button m_btnSkipCharge;
        private Text m_textSkipPrice;
        private Button m_btnSell;
        private Button m_btnDelete;
        private Button m_btnUndo;
        private float m_nextCountdownRefresh;
        private readonly List<MergeBoardCell> m_cells = new();
        private readonly Dictionary<string, Sprite> m_sprites = new();
        private readonly List<Tween> m_playing = new();
        private MergeInitialBoardConfig[] m_initialCells;
        private int m_columns;
        private int m_dragSource = -1;
        private int m_selected = -1;
        private bool m_canInteract;
        private MergeBoardViewLogic m_viewLogic;
        private MergeOrderBar m_orderBar;
        // 订单完成时订单卡的位置：卡片消失后，订单奖励还要从这里飞出。
        private readonly Dictionary<int, Vector3> m_orderOrigins = new();
        private bool m_confirmClear;

        public override bool FullScreen => true;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void ScriptGenerator()
        {
            m_gridBoard = FindChildComponent<GridLayoutGroup>("Design/BoardPart/BoardGrid");
            m_tfChoose = FindChild("Design/BoardPart/TempEffect");
            m_tfChooseFrame = FindChild("Design/BoardPart/TempEffect/ChooseKuang");
            m_tfFly = FindChild("Design/tempFly");
            m_goTitle = FindChild(INFO + "InfoTitle").gameObject;
            m_textTitle = FindChildComponent<Text>(INFO + "InfoTitle/TitleTxt");
            m_textFeedback = FindChildComponent<Text>(INFO + "InfoParent/MergeFeedback");
            m_textDay = FindChildComponent<Text>(TOP + "BigBg_level_1/TXT_1_8_150_6_1");
            m_textStamina = FindChildComponent<Text>(TOP + "EnergyPart/GameObject/EnergyValue");
            m_textGold = FindChildComponent<Text>(TOP + "CoinPart/GameImage/CoinValue");
            m_textDiamond = FindChildComponent<Text>(TOP + "DiamondPart/GameImage/DiamondValue");
            m_btnClose = FindChildComponent<Button>("Design/BottomPart/MatePart/CloseMergeBoard");
            m_btnBag = FindChildComponent<Button>("Design/BottomPart/BagPart/BtnBag");
            m_btnRetry = FindChildComponent<Button>(INFO + "GmButtons/RetryMergeSync");
            m_btnSave = FindChildComponent<Button>(INFO + "GmButtons/SaveGMBoard");
            m_btnClear = FindChildComponent<Button>(INFO + "GmButtons/ClearGMBoard");
            m_btnClose.onClick.AddListener(Close);
            m_btnBag.onClick.AddListener(() => GameModule.UIModule.ShowWindow<MergeBackpackUI>(m_viewLogic));
            m_btnRetry.onClick.AddListener(() => m_viewLogic.Retry());
            m_goStaminaCountdown = FindChild(TOP + "EnergyPart/GameObject/EnergyGrowthBG").gameObject;
            m_textStaminaCountdown = FindChildComponent<Text>(TOP + "EnergyPart/GameObject/EnergyGrowthBG/LeftTimeTxt");
            const string actions = INFO + "InfoParent/BtnParent/";
            m_goActions = FindChild(INFO + "InfoParent/BtnParent").gameObject;
            m_btnPopBubble = FindChildComponent<Button>(actions + "PopBubble");
            m_btnReleaseBubble = FindChildComponent<Button>(actions + "PopByDiamond");
            m_textReleasePrice = FindChildComponent<Text>(actions + "PopByDiamond/Txt");
            m_btnSkipCharge = FindChildComponent<Button>(actions + "CDSkip");
            m_textSkipPrice = FindChildComponent<Text>(actions + "CDSkip/Txt");
            m_btnPopBubble.onClick.AddListener(() => m_viewLogic.PopBubble());
            m_btnReleaseBubble.onClick.AddListener(() => m_viewLogic.ReleaseBubble());
            m_btnSkipCharge.onClick.AddListener(() => m_viewLogic.SkipCharge());
            m_btnSell = FindChildComponent<Button>(actions + "Sell");
            m_btnDelete = FindChildComponent<Button>(actions + "Delete");
            m_btnUndo = FindChildComponent<Button>(actions + "Revert");
            m_btnSell.onClick.AddListener(() => m_viewLogic.Sell());
            m_btnDelete.onClick.AddListener(() => m_viewLogic.Delete());
            m_btnUndo.onClick.AddListener(() => m_viewLogic.Undo());
        }

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform);
            FitBoard();
            CreateDepotEntry();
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
            m_viewLogic = new MergeBoardViewLogic(session, this);
            m_orderBar = new MergeOrderBar(FindChild("Design/OrderPart/TaskItem").gameObject,
                (RectTransform)FindChild("Design/OrderPart/ScrollView/Viewport/Content"), (RectTransform)m_goDepot.transform,
                Icon, m_viewLogic.DeliverOrder, m_viewLogic.ClaimDayReward);
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnApplicationPause);
        }

        /// <summary>来源的临时奖励仓入口是订单栏最左边的一个单元：这里用同一个单元模板放进订单栏列表。</summary>
        private void CreateDepotEntry()
        {
            var template = FindChild("Design/OrderPart/TaskItem");
            var content = (RectTransform)FindChild("Design/OrderPart/ScrollView/Viewport/Content");
            var entry = (RectTransform)UnityEngine.Object.Instantiate(template.gameObject, content).transform;
            entry.name = "MergeRewardDepot";
            // 来源运行态：列表内容贴视口左下角，入口单元宽 187.6、离左边 33。
            content.anchorMin = content.anchorMax = content.pivot = Vector2.zero;
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, s_depotEntry.height);
            entry.anchorMin = entry.anchorMax = entry.pivot = Vector2.zero;
            entry.anchoredPosition = s_depotEntry.position;
            entry.sizeDelta = s_depotEntry.size;
            entry.Find("RewardDepot").gameObject.SetActive(true);
            entry.Find(DEPOT + "CountdownTimeTxt").gameObject.SetActive(false);
            m_imgDepotTop = entry.Find(DEPOT + "Reward").GetComponent<Image>();
            // 临时奖励仓是栈：点一下领取显示的那一个。
            entry.Find("RewardDepot/Rewards").GetComponent<Button>().onClick.AddListener(() => m_viewLogic.ClaimReward());
            m_textDepotCount = entry.Find(DEPOT + "RedDot/GameText").GetComponent<Text>();
            m_goDepot = entry.gameObject;
            m_goDepot.SetActive(false);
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

        // 体力倒计时、充能遮罩和气泡到期随时间变化，定时按当前逻辑时间重新显示。
        protected override void OnUpdate()
        {
            if (Time.unscaledTime < m_nextCountdownRefresh)
                return;

            m_nextCountdownRefresh = Time.unscaledTime + COUNTDOWN_REFRESH_SECONDS;
            m_viewLogic.Refresh();
        }

        protected override void RegisterEvent()
        {
            AddUIEvent<IMergeBoardSession, MergeCommitted>(IMergeBoardEvent_Event.OnMergeBoardCommitted,
                (session, commit) => m_viewLogic.OnCommitted(session, commit));
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardChanged,
                session => m_viewLogic.OnBoardChanged(session));
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardRestored,
                session => m_viewLogic.OnStateRestored(session));
        }

        protected override void OnDestroy()
        {
            DGame.Utility.UnityUtil.RemoveOnApplicationPauseListener(OnApplicationPause);
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            m_viewLogic.Dispose();
            DOTween.Kill(m_tfChooseFrame);
            foreach (var sprite in m_sprites.Values)
                GameModule.ResourceModule.UnloadAsset(sprite);
        }

        // 切到后台时未播完的表现直接跳到终态。
        private void OnApplicationPause(bool paused)
        {
            if (!paused)
                return;

            m_viewLogic.SkipToLatest();
            m_viewLogic.Refresh();
        }

        void IMergeBoardView.Render(MergeBoardViewData data)
        {
            if (m_columns != data.Width || m_cells.Count != data.Pieces.Length)
                CreateCells(data.Width, data.Pieces.Length);

            // 发射器角标是它消耗的资源：体力。
            var emitterBadge = Icon(TbMergeResourceConfig.DataMap[MergeRewardType.Stamina].Icon);
            for (int i = 0; i < data.Pieces.Length; i++)
            {
                var initial = m_initialCells[i];
                var state = data.States[i];
                bool hasReward = state == CellState.RewardMask && !string.IsNullOrEmpty(initial?.RewardIcon);
                int unlockDay = state == CellState.DayMask && initial != null && initial.UnlockDay > data.Day
                    ? initial.UnlockDay
                    : 0;
                m_cells[i].Show(data.Pieces[i] == 0 ? null : Icon(TbMergePieceConfig.DataMap[data.Pieces[i]].Icon),
                    state, unlockDay, hasReward ? Icon(initial.RewardIcon) : null,
                    hasReward ? initial.Rewards[0].Count : 0, data.Emitters[i] ? emitterBadge : null,
                    data.Charges[i]);
                m_cells[i].ShowOrderBadge(data.OrderBadges[i] == 0 ? null
                    : Icon(data.OrderBadges[i] == 2 ? ORDER_BADGE_READY : ORDER_BADGE_NEEDED));
            }

            // 来源 UI_TopBar：体力低于上限时显示恢复倒计时 mm:ss。
            m_goStaminaCountdown.SetActive(data.StaminaCountdown >= 0);
            m_textStaminaCountdown.text = $"{data.StaminaCountdown / 60:00}:{data.StaminaCountdown % 60:00}";
            // 来源 InfoPart：气泡显示戳破和钻石释放，充能中的发射器显示跳过；价格写在按钮文字上面。
            // 普通棋子按处置方式显示出售或删除；刚处置完、没有选中时显示撤销。
            m_goActions.SetActive(data.CanPopBubble || data.ReleasePrice >= 0 || data.SkipPrice >= 0 || data.CanSell ||
                                  data.CanDelete || data.CanUndo);
            m_btnSell.gameObject.SetActive(data.CanSell);
            m_btnDelete.gameObject.SetActive(data.CanDelete);
            m_btnUndo.gameObject.SetActive(data.CanUndo);
            m_btnPopBubble.gameObject.SetActive(data.CanPopBubble);
            m_btnReleaseBubble.gameObject.SetActive(data.ReleasePrice >= 0);
            m_btnSkipCharge.gameObject.SetActive(data.SkipPrice >= 0);
            m_textReleasePrice.text = PriceLabel(data.ReleasePrice, TEXT_GET);
            m_textSkipPrice.text = PriceLabel(data.SkipPrice, TEXT_SKIP);

            m_textDay.text = data.Day.ToString();
            m_textStamina.text = data.Stamina.ToString();
            m_textGold.text = data.Gold.ToString();
            m_textDiamond.text = data.Diamond.ToString();
            m_goDepot.SetActive(data.DepotCount > 0);
            if (data.DepotCount > 0)
            {
                m_imgDepotTop.sprite = Icon(TbMergePieceConfig.DataMap[data.DepotTopPiece].Icon);
                m_textDepotCount.text = data.DepotCount.ToString();
            }
            if (data.Pieces.Length > 0)
                m_orderBar.Render(data, data.DepotCount > 0);

            // 来源信息栏在没有选中时是空的。
            m_goTitle.SetActive(!string.IsNullOrEmpty(data.Title));
            m_textTitle.text = data.Title;
            m_textFeedback.text = data.Description;
            m_btnRetry.gameObject.SetActive(data.CanRetry);
            m_canInteract = data.CanInteract;
            ShowSelection(data.Selected);
        }

        // 来源：价格为 0 时按钮只写“免费”。
        private static string PriceLabel(int price, int textId) => price > 0 ? $"{price}\n{G.R(textId)}" : G.R(TEXT_FREE);

        /// <summary>选中框移到选中的格子上并呼吸缩放；拖动中不显示。</summary>
        private void ShowSelection(int selected)
        {
            bool visible = selected >= 0 && selected < m_cells.Count && m_dragSource < 0;
            if (visible && (selected != m_selected || !m_tfChoose.gameObject.activeSelf))
            {
                // 格子由布局组件排位，先排好再取位置。
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)m_gridBoard.transform);
                m_tfChoose.position = m_cells[selected].rectTransform.position;
                DOTween.Kill(m_tfChooseFrame);
                m_tfChooseFrame.localScale = Vector3.one * CHOOSE_SCALE;
                m_tfChooseFrame.DOScale(CHOOSE_SCALE * CHOOSE_BREATH, CHOOSE_BREATH_SECONDS)
                    .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetLink(m_tfChooseFrame.gameObject);
            }
            else if (!visible)
            {
                DOTween.Kill(m_tfChooseFrame);
            }

            m_selected = selected;
            m_tfChoose.gameObject.SetActive(visible);
        }

        async UniTask IMergeBoardView.Play(MergeEvent item, MergeCommand command, Action land, CancellationToken token)
        {
            switch (item.Kind)
            {
                case MergeEventKind.PieceDelivered:
                {
                    // 棋子离开格子（或背包按钮）飞向订单卡；格子在起飞时就空出来。
                    var from = item.Source >= 0 ? m_cells[item.Source].rectTransform.position : m_btnBag.transform.position;
                    land();
                    var card = m_orderBar.CardOf(item.Target);
                    if (card != null)
                        await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, from, card, ORDER_FLY_SECONDS, token);
                    break;
                }
                case MergeEventKind.OrderDelivered:
                {
                    // 订单卡弹一下再缩小消失，落地后从栏里移走，后面的卡片补位。
                    var card = m_orderBar.CardOf(item.Target);
                    if (card == null)
                        break;
                    m_orderOrigins[item.Target] = card.position;
                    await Wait(m_orderBar.Complete(item.Target));
                    break;
                }
                case MergeEventKind.DayAdvanced:
                {
                    // 奖励弹窗展示刚完成那一天的日奖励；关闭后才落地换天。取消时由 CompleteAnimations 关掉弹窗。
                    var closed = new UniTaskCompletionSource();
                    var popup = new MergeRewardPopupData { Day = item.Source, Closed = () => closed.TrySetResult() };
                    foreach (var reward in m_viewLogic.Session.Rules.Days[item.Source - 1].Rewards)
                        popup.Rewards.Add((reward.Type == RewardType.Piece
                            ? TbMergePieceConfig.DataMap[reward.PieceId].Icon
                            : TbMergeResourceConfig.DataMap[(MergeRewardType)reward.Type].Icon, reward.Count));
                    GameModule.UIModule.ShowWindow<MergeRewardPopupUI>(popup);
                    using (token.Register(() => closed.TrySetResult()))
                        await closed.Task;
                    break;
                }
                case MergeEventKind.ResourceChanged when item.Value > 0 && item.Source < 0 &&
                                                         RewardOrigin(command) is Vector3 origin:
                {
                    var resource = TbMergeResourceConfig.DataMap[(MergeRewardType)item.Piece];
                    await Fly(resource.Icon, origin, FindChild(resource.FlyTarget), REWARD_FLY_SECONDS, token);
                    break;
                }
                case MergeEventKind.RewardStored when item.Source < 0 && RewardOrigin(command) is Vector3 origin:
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, origin, m_goDepot.transform,
                        REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.PiecesMerged:
                {
                    // 源格棋子飞到目标格，落地后目标格弹一下。
                    var moving = m_cells[item.Source].Item;
                    await Wait(moving.DOMove(m_cells[item.Target].rectTransform.position, MERGE_FLY_SECONDS)
                        .SetEase(Ease.InQuad));
                    moving.localPosition = Vector3.zero;
                    if (token.IsCancellationRequested)
                        return;
                    land();
                    var merged = m_cells[item.Target].Item;
                    await Wait(merged.DOPunchScale(Vector3.one * 0.25f, MERGE_POP_SECONDS, 1, 0f));
                    merged.localScale = Vector3.one;
                    break;
                }
                case MergeEventKind.CellStateChanged when m_cells[item.Target].Mask.gameObject.activeSelf:
                {
                    // 遮罩揭开：桌布收起后才露出半遮罩棋子。
                    var mask = m_cells[item.Target].Mask;
                    await Wait(mask.DOScale(0f, UNMASK_SECONDS).SetEase(Ease.InBack));
                    if (!token.IsCancellationRequested)
                        land();
                    mask.localScale = Vector3.one;
                    break;
                }
                case MergeEventKind.ResourceChanged when item.Value > 0 && item.Source >= 0:
                {
                    var resource = TbMergeResourceConfig.DataMap[(MergeRewardType)item.Piece];
                    await Fly(resource.Icon, m_cells[item.Source].rectTransform.position, FindChild(resource.FlyTarget),
                        REWARD_FLY_SECONDS, token);
                    break;
                }
                case MergeEventKind.RewardStored when item.Source >= 0:
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, m_cells[item.Source].rectTransform.position,
                        m_goDepot.transform, REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.PieceSpawned when item.Source >= 0:
                    // 发射器产出、合成后掉落：棋子从来源格飞到落点。GM 生成的没有来源格，直接出现。
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, m_cells[item.Source].rectTransform.position,
                        m_cells[item.Target].rectTransform, SPAWN_FLY_SECONDS, token);
                    break;
                case MergeEventKind.RewardClaimed:
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, m_goDepot.transform.position,
                        m_cells[item.Target].rectTransform, REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.PieceDisposed:
                {
                    // 出售、删除：棋子缩小消失；出售的金币随后从这一格飞到顶栏，落地入账。
                    var disposed = m_cells[item.Source].Item;
                    await Wait(disposed.DOScale(0f, DISPOSE_SECONDS).SetEase(Ease.InBack));
                    if (!token.IsCancellationRequested)
                        land();
                    disposed.localScale = Vector3.one;
                    break;
                }
                case MergeEventKind.BubbleReleased:
                case MergeEventKind.BubbleEnded:
                {
                    // 气泡破掉后才露出里面的棋子（释放）或替换棋子（戳破）。
                    var bubble = m_cells[item.Target].Bubble;
                    await Wait(bubble.DOScale(1.3f, BUBBLE_POP_SECONDS).SetEase(Ease.OutQuad));
                    if (!token.IsCancellationRequested)
                        land();
                    bubble.localScale = Vector3.one;
                    break;
                }
            }
        }

        /// <summary>没有来源格的奖励从哪里飞出：订单奖励从完成的订单卡，日奖励从奖励弹窗所在的屏幕中央；其他指令没有。</summary>
        private Vector3? RewardOrigin(MergeCommand command) => command.Kind switch
        {
            MergeCommandType.DeliverOrder when m_orderOrigins.TryGetValue(command.A, out var card) => card,
            MergeCommandType.ClaimDayReward => m_tfFly.position,
            _ => null
        };

        /// <summary>
        /// 图标从一处飞到另一处：奖励飞向顶栏或临时奖励仓入口，产出和领取的棋子飞向落点格，交付的棋子飞向订单卡。
        /// 取消后停止飞行；飞行对象无论播完、取消还是出错都会销毁。
        /// </summary>
        private async UniTask Fly(string icon, Vector3 from, Transform target, float seconds, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return;

            var flying = new GameObject("MergeRewardFly", typeof(RectTransform), typeof(Image));
            try
            {
                var rect = (RectTransform)flying.transform;
                rect.SetParent(m_tfFly, false);
                rect.sizeDelta = Vector2.one * REWARD_FLY_SIZE;
                rect.position = from;
                var image = flying.GetComponent<Image>();
                image.sprite = Icon(icon);
                image.raycastTarget = false;
                var tween = rect.DOMove(target.position, seconds).SetEase(Ease.InOutQuad);
                using (token.Register(() => tween.Kill()))
                    await Wait(tween);
            }
            finally
            {
                UnityEngine.Object.Destroy(flying);
            }
        }

        /// <summary>等补间结束或被杀掉。跳到终态时由 <see cref="IMergeBoardView.CompleteAnimations"/> 直接完成。</summary>
        private UniTask Wait(Tween tween)
        {
            var finished = new UniTaskCompletionSource();
            m_playing.Add(tween);
            tween.SetLink(gameObject).OnKill(() =>
            {
                m_playing.Remove(tween);
                finished.TrySetResult();
            });
            return finished.Task;
        }

        void IMergeBoardView.ShowTip(string text) => GameModule.UIModule.ShowTipsUI(text);

        void IMergeBoardView.CompleteAnimations()
        {
            foreach (var tween in m_playing.ToArray())
                tween.Kill(complete: true);
            // 没播完的换天表现被丢掉：奖励弹窗不再留着。
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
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
            // 奖励图标和解锁日是表现字段，按格子下标（Y × 宽 + X，第 0 行在上）取初始棋盘表。
            m_initialCells = new MergeInitialBoardConfig[count];
            foreach (var initial in TbMergeInitialBoardConfig.DataList)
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
                    if (m_canInteract && pointer.button == PointerEventData.InputButton.Left)
                    {
                        m_dragSource = index;
                        ShowSelection(m_selected);
                        // 来源：拖动中的棋子跟着手指走，画在其他格子上面。
                        if (m_viewLogic.CanDrag(index))
                        {
                            cell.SetDragging(true);
                            cell.Item.SetParent(m_tfFly, true);
                        }
                    }
                });
                listener.AddOnDragListener(pointer =>
                {
                    if (index == m_dragSource && cell.Item.parent == m_tfFly &&
                        RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)m_tfFly, pointer.position,
                            pointer.pressEventCamera, out var position))
                        cell.Item.position = position;
                });
                listener.AddOnEndDragListener(pointer => OnDrop(index, pointer));
                // 没有拖动的一次点按是点选。
                listener.AddOnPointerUpListener(pointer =>
                {
                    if (!pointer.dragging && pointer.button == PointerEventData.InputButton.Left)
                        m_viewLogic.Tap(index);
                });
            }
        }

        private void OnDrop(int source, PointerEventData pointer)
        {
            if (pointer.button != PointerEventData.InputButton.Left || source != m_dragSource)
                return;

            m_dragSource = -1;
            // 棋子回到自己的格子；移动、合成的结果由玩法结算后的刷新和表现显示。
            var item = m_cells[source].Item;
            if (item.parent == m_tfFly)
            {
                item.SetParent(m_cells[source].rectTransform.Find("ItemRoot"), false);
                item.SetSiblingIndex(0);
                item.localPosition = Vector3.zero;
                item.localScale = Vector3.one;
                m_cells[source].SetDragging(false);
            }
            var hit = pointer.pointerCurrentRaycast.gameObject;
            // 来源：棋子拖到背包按钮上是入包。
            if (hit != null && hit.transform.IsChildOf(m_btnBag.transform))
            {
                m_viewLogic.StoreToBag(source);
                ShowSelection(m_selected);
                return;
            }
            int target = hit == null ? -1 : m_cells.FindIndex(cell => hit.transform.IsChildOf(cell.rectTransform));
            m_viewLogic.Drag(source, target);
            ShowSelection(m_selected);
        }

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
