using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using TMPro;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页。布局与素材按来源工程 UI_ItemBoard、UI_TopBar 还原；显示内容全部来自 <see cref="MergeBoardViewLogic"/> 给的参数。
    /// 窗口只做顶栏与信息栏的显示和点击转发、把刷新分给棋盘格和订单栏，以及生命周期；节点引用来自生成的 <c>MergeBoardUI_Gen.g.cs</c>，
    /// 部件要用的节点由窗口传入。
    /// 布局适配在 <see cref="MergeBoardLayout"/>，表现播放在 <see cref="MergeBoardPresenter"/>，棋盘格在 <see cref="MergeBoardGrid"/>，
    /// 订单栏在 <see cref="MergeOrderBar"/>。
    /// </summary>
    public partial class MergeBoardUI : IMergeBoardView
    {
        private const int TEXT_CLEAR = 51000009;
        private const int TEXT_CONFIRM_CLEAR = 51000010;
        private const int TEXT_SKIP = 51000006;
        private const int TEXT_FREE = 51000016;
        private const int TEXT_GET = 51000017;

        // 价格按钮的文字是 TMP，前缀规则表里的 TMP 类型当前取不到，按类型从按钮下取。
        private TextMeshProUGUI m_tmpReleasePrice;
        private TextMeshProUGUI m_tmpSkipPrice;
        private MergeBoardViewLogic m_viewLogic;
        private MergeOrderBar m_orderBar;
        private MergeBoardGrid m_grid;
        private MergeBoardPresenter m_presenter;
        // 格子棋子图标与飞行图标共用，关闭时卸载。
        private readonly MergeIconCache m_icons = new();
        private bool m_confirmClear;

        public override bool FullScreen => true;

        /// <summary>棋盘页空闲：表现播完、格子和订单卡都可操作（见 <see cref="MergeBoardViewLogic.Idle"/>）。供测试等待后再输入。</summary>
        public bool Idle => m_viewLogic != null && m_viewLogic.Idle;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            m_tmpReleasePrice = m_btnReleaseBubble.GetComponentInChildren<TextMeshProUGUI>(true);
            m_tmpSkipPrice = m_btnSkipCharge.GetComponentInChildren<TextMeshProUGUI>(true);
            MergeDesign.Fit(rectTransform, m_rectDesign);
            var session = (IMergeBoardSession)UserData;
            bool offline = session is OfflineMergeBoardSession;
            m_btnSave.gameObject.SetActive(offline);
            m_btnClear.gameObject.SetActive(offline);
            m_viewLogic = new MergeBoardViewLogic(session, this, new MergeBoardTexts());
            m_orderBar = new MergeOrderBar(this, m_itemOrderBarCell, m_rectOrderContent,
                gameObject.GetCancellationTokenOnDestroy(), m_viewLogic.ClaimReward, m_viewLogic.DeliverOrder,
                m_viewLogic.ClaimDayReward);
            MergeBoardLayout.Fit(m_rectDesign, m_rectBoard, m_rectBoardTopMark, m_rectBoardBottomMark, m_rectOrders,
                m_rectOrderScroll, m_orderBar.Template.rectTransform, m_orderBar.Template.Card, m_rectScenery,
                m_rectWindowFrame);
            m_grid = new MergeBoardGrid(this, m_gridBoard, m_tfChoose, m_tfChooseFrame, m_tfFly, m_btnBag.transform,
                m_viewLogic, m_icons);
            m_presenter = new MergeBoardPresenter(gameObject, m_tfFly, new Dictionary<RewardType, Transform>
            {
                [RewardType.Stamina] = m_tfEnergyImg,
                [RewardType.Gold] = m_tfCoinImg,
                [RewardType.Diamond] = m_tfDiamondImg
            }, m_grid, m_orderBar, m_btnBag.transform, session, m_icons);
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnApplicationPause);
        }

        private partial void OnClickCloseBoardBtn() => Close();

        private partial void OnClickBagBtn() => GameModule.UIModule.ShowWindow<MergeBackpackUI>(m_viewLogic);

        private partial void OnClickRetryBtn() => m_viewLogic.Retry();

        private partial void OnClickPopBubbleBtn() => m_viewLogic.PopBubble();

        private partial void OnClickReleaseBubbleBtn() => m_viewLogic.ReleaseBubble();

        private partial void OnClickSkipChargeBtn() => m_viewLogic.SkipCharge();

        private partial void OnClickSellBtn() => m_viewLogic.Sell();

        private partial void OnClickDeleteBtn() => m_viewLogic.Delete();

        private partial void OnClickUndoBtn() => m_viewLogic.Undo();

        // 保存、清空只在离线棋盘显示。
        private partial void OnClickSaveBtn()
        {
            if (m_viewLogic.Session is OfflineMergeBoardSession offline)
                offline.Save();
        }

        // 清空要连点两次：第一次把按钮文字换成确认。
        private partial void OnClickClearBtn()
        {
            if (m_viewLogic.Session is not OfflineMergeBoardSession offline)
                return;

            if (m_confirmClear)
                offline.Clear();
            m_confirmClear = !m_confirmClear;
            m_btnClear.GetComponentInChildren<UITextIDBinder>().TextID = m_confirmClear ? TEXT_CONFIRM_CLEAR : TEXT_CLEAR;
        }

        protected override void OnRefresh() => m_viewLogic.Refresh();

        // 体力倒计时、充能遮罩和气泡到期随逻辑时间变化。
        protected override void OnUpdate() => m_viewLogic.Tick();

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
            m_icons.Dispose();
        }

        // 切到后台时未播完的表现直接跳到终态。
        private void OnApplicationPause(bool paused)
        {
            if (!paused)
                return;

            m_viewLogic.SkipToLatest();
            m_viewLogic.Refresh();
        }

        // 棋盘格和订单栏自己按差异更新；顶栏和信息栏直接设值，UGUI 的 Text.text 与 SetActive 在值不变时不改节点。
        void IMergeBoardView.Render(MergeBoardViewData data)
        {
            m_grid.Render(data);

            // 来源 UI_TopBar：体力低于上限时显示恢复倒计时 mm:ss。
            m_goStaminaCountdown.SetActive(data.StaminaCountdown >= 0);
            ShowStaminaCountdown(data.StaminaCountdown);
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
            m_tmpReleasePrice.text = PriceLabel(data.ReleasePrice, TEXT_GET);
            m_tmpSkipPrice.text = PriceLabel(data.SkipPrice, TEXT_SKIP);

            m_textDay.text = data.Day.ToString();
            m_textStamina.text = data.Stamina.ToString();
            m_textGold.text = data.Gold.ToString();
            m_textDiamond.text = data.Diamond.ToString();
            m_orderBar.Render(data);

            // 来源信息栏在没有选中时是空的。
            m_goInfoTitle.SetActive(!string.IsNullOrEmpty(data.Title));
            m_textInfoTitle.text = data.Title;
            m_textFeedback.text = data.Description;
            m_btnRetry.gameObject.SetActive(data.CanRetry);
        }

        // 倒计时和跳过价格的显隐不随逻辑秒变化，到变化点由 Render 整体重算。
        void IMergeBoardView.ShowTimers(MergeBoardViewData data)
        {
            ShowStaminaCountdown(data.StaminaCountdown);
            m_grid.ShowCharges(data);
            m_tmpSkipPrice.text = PriceLabel(data.SkipPrice, TEXT_SKIP);
        }

        private void ShowStaminaCountdown(long seconds) =>
            m_textStaminaCountdown.text = $"{seconds / 60:00}:{seconds % 60:00}";

        // 来源：价格放大一档，后面内嵌钻石精灵（TMP 精灵资产里与资源配置表钻石图标同名），下一行是按钮文字；价格为 0 时只写“免费”。
        private static string PriceLabel(int price, int textId) => price > 0
            ? $"<size=130%>{price}<sprite name=\"{MergeIcons.Resource(RewardType.Diamond).Icon}\"></size>\n{G.R(textId)}"
            : G.R(TEXT_FREE);

        void IMergeBoardView.Play(MergeEvent item, MergeCommand command, Action land, Action<bool> complete,
            CancellationToken token) => PlayEvent(item, command, land, complete, token).Forget();

        // 表现抛出的异常照旧交给 UniTask 记录，先报“出错”让队列落地剩余事件、解锁格子。
        // 兜底落地本身再出错时只记录后一个异常，原始表现异常不再出现在日志里。
        private async UniTaskVoid PlayEvent(MergeEvent item, MergeCommand command, Action land, Action<bool> complete,
            CancellationToken token)
        {
            try
            {
                await m_presenter.Play(item, command, land, token);
            }
            catch
            {
                complete(true);
                throw;
            }
            complete(false);
        }

        void IMergeBoardView.CompleteAnimations() => m_presenter.CompleteAnimations();

        void IMergeBoardView.ShowTip(string text) => GameModule.UIModule.ShowTipsUI(text);
    }

    public sealed class GmMergeBoardUI : MergeBoardUI
    {
        public override string AssetLocation => nameof(MergeBoardUI);
    }

    /// <summary>棋盘页文本来源的正式实现：文本模块与棋子表。</summary>
    internal sealed class MergeBoardTexts : IMergeBoardTexts
    {
        public string Text(int id, params object[] args) => G.R(id, args);

        public string PieceName(int pieceId) => G.R(TbMergePieceConfig.DataMap[pieceId].NameTextId);

        public string PieceDescription(int pieceId) => G.R(TbMergePieceConfig.DataMap[pieceId].DescTextId);
    }

    internal static class MergeDesign
    {
        /// <summary>来源界面运行时根节点宽 1080，Design 节点按此宽度整体缩放到本工程画布，这里补齐高度。</summary>
        /// <param name="window">窗口根节点。</param>
        /// <param name="design">窗口的 Design 节点（各窗口的生成字段 <c>m_rectDesign</c>）。</param>
        public static void Fit(RectTransform window, RectTransform design) =>
            design.sizeDelta = new Vector2(design.sizeDelta.x, window.rect.height / design.localScale.y);
    }
}
