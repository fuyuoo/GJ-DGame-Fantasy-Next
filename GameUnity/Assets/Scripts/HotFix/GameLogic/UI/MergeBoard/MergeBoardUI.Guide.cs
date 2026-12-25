using DGame;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GameLogic
{
    // 棋盘引导的接线：配置与本机记录交给判断（MergeGuideWatch），棋盘上有没有盖着东西告诉界面逻辑，得到的“当前这句”交给画面部件。
    public partial class MergeBoardUI
    {
        // 引导的判断，不启用引导的棋盘为空。
        private MergeGuideWatch m_guideWatch;
        private BoardGuideSaveData m_guideSave;
        // 引导画面，第一次有引导时才创建。
        private MergeBoardGuide m_guide;
        // 交给画面的最近一句。
        private MergeGuideLine m_guideLine;
        private readonly MergeGuideRail m_guideRail = new();
        // 画面任意处按着；这次按在订单栏上。
        private bool m_pointerDown, m_railPressed;
        // 订单栏在不在滑动，和这个结果是哪一帧的；重排或引导滑动它之后作废，见 RailSliding。
        private bool m_railSliding;
        private int m_railFrame = -1;
        // 信息栏正在显示的短句，和选中棋子时换成的说明；没有时为空。
        private string m_shownNote, m_guideSelectedNote;

        /// <summary>启用棋盘引导并记下玩家做过的事；性能记录的临时棋盘不启用。</summary>
        protected virtual bool Guided => true;

        /// <summary>引导画面；还没有显示过引导时为空。</summary>
        internal MergeBoardGuide Guide => m_guide;

        /// <summary>GM 重看引导：清掉这个棋盘的引导记录，下一帧按没有记录显示。</summary>
        internal void ReplayGuide() => m_guideWatch?.Replay();

        private MergeGuideWatch CreateGuideWatch(IMergeBoardSession session)
        {
            if (!Guided)
                return null;

            m_guideSave = BoardGuideSaveData.Get;
            var records = session is OfflineMergeBoardSession
                ? MergeGuideRecords.Offline(m_guideSave)
                : MergeGuideRecords.Online(m_guideSave, LoginDataMgr.Instance.CurServerInfo.ServerID, DataCenterSys.Instance.CurRoleID);
            var config = BoardGuideConfigMgr.Instance.Config;
            return m_guideWatch = new MergeGuideWatch(new MergeGuideParameters
            {
                OpeningPieceIds = config.OpeningPieceIds, HatPieceIds = config.HatPieceIds, SuitcaseId = config.SuitcaseId,
                DoubleSuitcaseId = config.DoubleSuitcaseId, FirstBagId = config.FirstBagId, BrushPieceIds = config.BrushPieceIds,
                MakeupPouchId = config.MakeupPouchId, FirstOrderTipSeconds = config.FirstOrderTipSeconds,
                NewBagTipSeconds = config.NewBagTipSeconds, BoardFullIdleSeconds = config.BoardFullIdleSeconds,
                HandLastDay = config.HandLastDay, EmitterHandWaitSeconds = config.EmitterHandWaitSeconds,
                DepotHandIdleSeconds = config.DepotHandIdleSeconds, ToolNoticeSeconds = config.ToolNoticeSeconds,
                ToolDemoSeconds = config.ToolDemoSeconds, MagnetDemoDistance = config.MagnetDemoDistance,
                StylerDemoReadyWeight = config.StylerDemoReadyWeight, StylerDemoValueWeight = config.StylerDemoValueWeight,
                StylerDemoDistanceCap = config.StylerDemoDistanceCap
            }, records, new MergeBoardTexts()) { Enabled = m_guideSave.GuideOn };
        }

        /// <summary>
        /// 棋盘上面盖着挡住引导的东西：同层或上层开着别的窗口（弹窗、全屏窗口、GM 面板、开场视频、新一天弹窗），拍摄预告开着，
        /// 或日程入口还在入场。提示条和登录等待在提示层，不算。
        /// </summary>
        private bool GuideCovered => GameModule.UIModule.GetTopWindow(WindowLayer) != WindowFullName ||
                                     GameModule.UIModule.GetTopWindow((int)UILayer.Top).Length > 0 ||
                                     m_goDiaryPreview.activeSelf || m_diaryEntryTween != null;

        /// <summary>每帧在界面逻辑推进之后调用。</summary>
        private void UpdateGuide(float deltaSeconds)
        {
            // 没有新的一句时不碰画面部件：引导关着或没有启用时从不创建它。
            if (m_viewLogic.GuideLine != m_guideLine)
            {
                ShowGuide(m_guideLine = m_viewLogic.GuideLine);
                m_grid.ShowDemo(m_guideLine);
                m_orderBar.OpenWholeCard(m_guideLine?.OrderToOpen);
            }
            if (InfoNote != m_shownNote || m_viewLogic.GuideSelectedNote != m_guideSelectedNote ||
                m_viewLogic.CanSkipToolGuide != m_btnSkipTool.gameObject.activeSelf)
                ShowInfoBar(m_viewData);
            if (m_guide == null)
                return;

            var settings = m_guide.Settings;
            if (m_guideRail.Advance(m_guideLine, m_pointerDown, m_guideLine != null && RailSliding, deltaSeconds,
                    settings.RailReturnSeconds) is { } target)
            {
                m_orderBar.SlideTo(target, settings.RailSeconds, settings.RailEase);
                m_railFrame = -1;
            }
            m_guide.Tick(deltaSeconds, m_grid.LiftedCell);
            if (m_guide.HandShown)
                m_viewLogic.OnGuideHandShown();
        }

        /// <summary>订单栏这一刻在不在滑动。判断要遍历全部订单卡的补间，所以一帧里只在要用时算一次。</summary>
        private bool RailSliding
        {
            get
            {
                if (m_railFrame != Time.frameCount)
                {
                    m_railFrame = Time.frameCount;
                    m_railSliding = m_orderBar.Sliding;
                }
                return m_railSliding;
            }
        }

        /// <summary>每帧在界面逻辑推进之前告知订单栏的现状：手指提示要在订单栏停稳、临时奖励仓入口完整露出时才指。</summary>
        private void WatchOrderBar() => m_viewLogic.SetOrderBar(RailSliding, MergeBoardGuide.Measure(m_rectDesign,
            m_orderBar.GuideNode(new MergeGuideTarget(MergeGuideTargetKind.Depot)), MergeGuideTargetKind.Depot) != null);

        /// <summary>
        /// 每帧读一次画面任意处有没有按着（鼠标左键或触屏），在界面逻辑推进之前调用：停手要算上订单栏和按钮，
        /// 按住订单栏时自动滑动让给手指。按在对话上只是收起它，不算操作（策划版 canvas.onpointerdown）。
        /// </summary>
        private void WatchPointer()
        {
            var mouse = Mouse.current;
            var touch = Touchscreen.current;
            bool touching = touch != null && touch.press.isPressed;
            bool down = touching || mouse != null && mouse.leftButton.isPressed;
            if (down == m_pointerDown)
                return;

            m_pointerDown = down;
            var camera = GameModule.UIModule.UICamera;
            var point = down ? (touching ? touch.position : mouse.position).ReadValue() : default;
            m_viewLogic.SetPointerDown(down && m_guide?.DialogueAt(point, camera) != true);
            m_railPressed = down && m_orderBar.Contains(point, camera);
            if (m_railPressed)
                m_orderBar.StopSlide();
        }

        /// <summary>页面被盖住或切到后台后读不到抬起，先当作已抬起；回来时还按着再按新的一次按下算。</summary>
        private void ReleasePointer()
        {
            m_pointerDown = m_railPressed = false;
            m_viewLogic?.SetPointerDown(false);
        }

        /// <summary>显示引导的“当前这句”，为空时收起；可以每帧调用。</summary>
        internal void ShowGuide(MergeGuideLine line)
        {
            if (m_guide == null)
            {
                if (line == null)
                    return;
                m_guide = CreateWidgetByPath<MergeBoardGuide>(m_rectDesign, nameof(MergeBoardGuide));
                m_guide.Initialize(m_rectDesign, m_tfFly, GuideNode);
            }
            m_guide.Show(line);
        }

        private RectTransform GuideNode(MergeGuideTarget target) => target.Kind switch
        {
            MergeGuideTargetKind.Cell => target.Id < m_grid.CellCount ? m_grid.Cell(target.Id).rectTransform : null,
            MergeGuideTargetKind.Bag => (RectTransform)m_btnBag.transform,
            MergeGuideTargetKind.Schedule => (RectTransform)m_btnStarEntry.transform,
            MergeGuideTargetKind.AssistEntry => m_assist.GuideNode,
            // 订单栏滑到位、玩家没按着它时才高亮（策划版 focusBoxes）；应援教学时订单栏拖不动，按着照样高亮。
            _ => m_railPressed && !TeachesAssist || RailSliding ? null : m_orderBar.GuideNode(target)
        };
    }
}
