using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页。布局与素材按来源工程 UI_ItemBoard、UI_TopBar 还原；显示内容全部来自 <see cref="MergeBoardViewLogic"/> 给的参数。
    /// 窗口只做节点绑定、顶栏与信息栏的显示和点击转发、把刷新分给棋盘格和订单栏，以及生命周期。
    /// 布局适配在 <see cref="MergeBoardLayout"/>，表现播放在 <see cref="MergeBoardPresenter"/>，棋盘格在 <see cref="MergeBoardGrid"/>，
    /// 订单栏在 <see cref="MergeOrderBar"/>。
    /// </summary>
    public class MergeBoardUI : UIWindow, IMergeBoardView
    {
        private const string INFO = "Design/BottomPart/InfoPart/InfoBg/";
        private const string TOP = "Design/TopBar/";
        private const int TEXT_CLEAR = 51000009;
        private const int TEXT_CONFIRM_CLEAR = 51000010;
        private const int TEXT_SKIP = 51000006;
        private const int TEXT_FREE = 51000016;
        private const int TEXT_GET = 51000017;
        private const float COUNTDOWN_REFRESH_SECONDS = 0.25f;

        private GameObject m_goTitle;
        private Text m_textTitle;
        private Text m_textFeedback;
        private Text m_textDay;
        private Text m_textStamina;
        private Text m_textGold;
        private Text m_textDiamond;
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
        private readonly Dictionary<string, Sprite> m_sprites = new();
        private MergeBoardViewLogic m_viewLogic;
        private MergeOrderBar m_orderBar;
        private MergeBoardGrid m_grid;
        private MergeBoardPresenter m_presenter;
        private bool m_confirmClear;

        public override bool FullScreen => true;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void ScriptGenerator()
        {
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
            MergeBoardLayout.Fit(rectTransform);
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
                (RectTransform)FindChild("Design/OrderPart/ScrollView/Viewport/Content"), Icon,
                m_viewLogic.ClaimReward, m_viewLogic.DeliverOrder, m_viewLogic.ClaimDayReward);
            m_presenter = new MergeBoardPresenter(rectTransform, cell => m_grid.Cell(cell), m_orderBar, m_btnBag.transform,
                m_viewLogic.DayRewards);
            m_grid = new MergeBoardGrid(this, m_presenter.FlyLayer, m_btnBag.transform, m_viewLogic, Icon);
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnApplicationPause);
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
            m_grid.Dispose();
            m_presenter.Dispose();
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
            m_grid.Render(data);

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
            m_orderBar.Render(data);

            // 来源信息栏在没有选中时是空的。
            m_goTitle.SetActive(!string.IsNullOrEmpty(data.Title));
            m_textTitle.text = data.Title;
            m_textFeedback.text = data.Description;
            m_btnRetry.gameObject.SetActive(data.CanRetry);
        }

        // 来源：价格为 0 时按钮只写“免费”。
        private static string PriceLabel(int price, int textId) => price > 0 ? $"{price}\n{G.R(textId)}" : G.R(TEXT_FREE);

        UniTask IMergeBoardView.Play(MergeEvent item, MergeCommand command, Action land, CancellationToken token) =>
            m_presenter.Play(item, command, land, token);

        void IMergeBoardView.CompleteAnimations() => m_presenter.CompleteAnimations();

        void IMergeBoardView.ShowTip(string text) => GameModule.UIModule.ShowTipsUI(text);

        /// <summary>棋盘格和订单栏的静态图标：同步加载并缓存，窗口销毁时卸载。</summary>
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
