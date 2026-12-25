using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    // 应援礼盒入口的接线：画面在 MergeAssistEntry，显示什么、点了做什么由界面逻辑决定。
    public partial class MergeBoardUI
    {
        // 日程入口展开后，礼盒相对主按钮中心的位置：策划版礼盒在 (962, 618)，主按钮在 (540, 655)。
        private static readonly Vector2 s_assistBesideEntry = new(422f, 37f);

        private MergeAssistEntry m_assist;
        private MergeAssistPopupData m_assistPopup;

        /// <summary>应援礼盒入口，测试读它的节点与计时。</summary>
        internal MergeAssistEntry Assist => m_assist;

        // 挂在顶栏下：跟着顶栏适配刘海、开局滑入，打开商城时与商店按钮一起收起。
        private void InitializeAssist()
        {
            m_assist = CreateWidgetByPath<MergeAssistEntry>(m_canvasTopBar.transform, nameof(MergeAssistEntry));
            m_assist.Initialize(m_viewLogic.TapAssist);
            m_presenter.FlyStar = FlyAssistStar;
            m_presenter.ToolClaimed = cell => FlashClaimedTool(cell).Forget();
            m_assistPopup = new MergeAssistPopupData { Claim = m_viewLogic.ClaimAssist, Look = m_viewLogic.StartAssistReveal };
            SetEscCloseLastOneWindowCallback(m_viewLogic.SkipAssistGuide);
        }

        // 弹窗接下来要显示的内容；弹窗打开时和开着期间才调用。
        private MergeAssistPopupView ShownAssistPopup()
        {
            m_viewLogic.AssistPopupShown();
            return m_viewLogic.AssistPopup(TbMergeAssistConfig.Instance.Data.PreviewPieceIds);
        }

        // 打开后待领提醒重新开始：关掉仍没领取时，气泡再露一次（策划版 openSupport）。
        void IMergeBoardView.OpenAssistPopup()
        {
            m_assist.RestartReminder();
            m_assistPopup.View = ShownAssistPopup();
            GameModule.UIModule.ShowWindow<MergeAssistPopupUI>(m_assistPopup);
        }

        private void ShowAssist(MergeBoardViewData data)
        {
            m_assist.Render(data.Assist, data.Day);
            // 仓顶是道具时也备好：取出落地要用同一套闪光。
            if (m_giftReady == null && (data.Assist.Ready || data.DepotTopPiece != 0 && Rules.Pieces[data.DepotTopPiece].Kind == PieceKind.Tool))
                PrepareGiftShow().Forget();
            if (data.Assist.Shown)
                m_assistPopup.Changed?.Invoke(ShownAssistPopup());
            float scale = m_rectDiaryEntry.localScale.x;
            Vector2? fold = null;
            if (data.ProgressCard == MergeProgressCard.Schedule)
            {
                var topBar = (RectTransform)m_canvasTopBar.transform;
                var button = topBar.InverseTransformPoint(m_btnStarEntry.transform.position);
                fold = new Vector2(button.x - topBar.rect.xMin, button.y - topBar.rect.yMax) + s_assistBesideEntry * scale;
            }
            m_assist.Fold(fold, scale, m_diaryEntryTween != null);
        }

        private UniTask FlyAssistStar(int orderId, MergeEvent star, CancellationToken token)
        {
            if (!m_orderBar.LaunchAssistStar(orderId, out var from, out float scale))
                return UniTask.CompletedTask;
            bool last = MergeAssistView.FillsBox(m_viewLogic.Session.Rules, m_viewLogic.Session.State, star);
            return m_assist.FlyStar(m_tfRewardFly, from, scale, last, token);
        }
    }
}
