using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页。显示内容来自 <see cref="MergeBoardViewLogic"/> 给的参数。
    /// 窗口只做顶栏与信息栏的显示和点击转发、把刷新分给棋盘格和订单栏，以及生命周期；节点引用来自生成的 <c>MergeBoardUI_Gen.g.cs</c>，
    /// 部件要用的节点由窗口传入。
    /// 布局适配在 <see cref="MergeBoardLayout"/>，表现播放在 <see cref="MergeBoardPresenter"/>，棋盘格在 <see cref="MergeBoardGrid"/>，
    /// 背包按钮的柜门与光效在 <see cref="MergeBagButton"/>，引导画面在 <see cref="MergeBoardGuide"/>（接线在 <c>MergeBoardUI.Guide.cs</c>），
    /// 订单栏在 <see cref="MergeOrderBar"/>，体力不足弹窗在 <see cref="MergeStaminaPopupUI"/>，商城在 <see cref="MergeShopUI"/>，
    /// 合成链详情页在 <see cref="MergePieceDetailUI"/>，进度弹窗在 <see cref="MergeProgressPopupUI"/>，
    /// 应援礼盒的入口和弹窗在 <see cref="MergeAssistEntry"/>、<see cref="MergeAssistPopupUI"/>（接线在 <c>MergeBoardUI.Assist.cs</c>），
    /// 发奖画面在 <see cref="MergeAssistGiftShow"/>（接线在 <c>MergeBoardUI.AssistGift.cs</c>），新一天弹窗在 <see cref="MergeNewDayPopupUI"/>。
    /// </summary>
    public partial class MergeBoardUI : IMergeBoardView
    {
        private const int TEXT_SKIP = 51000006;
        private const int TEXT_POP = 51000007;
        private const int TEXT_SAVE = 51000008;
        private const int TEXT_CLEAR = 51000009;
        private const int TEXT_CONFIRM_CLEAR = 51000010;
        private const int TEXT_RETRY = 51000011;
        private const int TEXT_CANCEL = 51000244;
        private const int TEXT_FREE = 51000016;
        private const int TEXT_GET = 51000017;
        // 来源 TopBarViewAdapter：顶栏打开商城时播。
        private const int SOUND_SHOP_OPEN = 1100042;

        private MergeBoardViewLogic m_viewLogic;
        private MergeOrderBar m_orderBar;
        private MergeBoardGrid m_grid;
        private MergeBoardPresenter m_presenter;
        private MergeBoardIntro m_intro;
        // 顶栏、棋子与飞行图标共用，关闭时卸载。
        private readonly MergeIconCache m_icons = new();
        // 成功发射与合成的音效与触感；加载过的音频关页时卸载。
        private readonly MergeFeedbackOutput m_feedback = new();
        // 特殊落地飘字，按需从模板克隆、播完复用。来源上飘 1 世界单位。
        private const float LANDING_TIP_RISE = MergeDesign.SOURCE_WORLD_UNIT;
        private readonly List<MergeLandingTip> m_landingTips = new();
        // 离线棋盘才有，保存、清空按钮只在离线时显示。
        private OfflineMergeBoardSession m_offline;
        private bool m_confirmClear;
        // 最近一次显示参数；体力不足弹窗、商城和进度弹窗打开时取它。
        private MergeBoardViewData m_viewData;
        private MergeStaminaPopupData m_staminaPopup;
        private MergeShopData m_shopData;
        // 打开背包时给的参数；背包开着时背包按钮开门。
        private MergeBackpackData m_backpackData;
        // 打开着的商城；顶栏每帧排到它之上一层（商城的排序在创建之后才定，之后也可能随窗口栈重排）。
        private MergeShopUI m_shop;
        private MergePieceDetailPage m_detailPage;
        private MergeProgressPopupData m_progressPopup;
        private MergeBoardViewLogic.BubbleConfirmation m_bubble;
        private bool m_paused;

        public override bool FullScreen => true;
        public override bool CanEscClose => false;
        /// <summary>离线棋盘显示保存、清空和 GM 入口；性能记录的临时棋盘不要。</summary>
        protected virtual bool OfflineTools => true;

        /// <summary>棋盘页空闲：表现播完、格子和订单卡都可操作（见 <see cref="MergeBoardViewLogic.Idle"/>），开局入场没有在藏起来或播放。供测试等待后再输入。</summary>
        public bool Idle => m_viewLogic != null && m_viewLogic.Idle && m_diaryEntryTween == null && m_intro.Idle;

        /// <summary>开局入场部件，测试读它的节点与状态。</summary>
        internal MergeBoardIntro Intro => m_intro;

        /// <summary>开局入场：把棋子、订单卡、顶栏藏起来，直到 <see cref="PlayIntro"/> 或 <see cref="FinishIntro"/>。</summary>
        public void HideForIntro() => m_intro.Hide();

        /// <summary>开局入场开始播放；返回的信号在播完、被跳到终态、补间被杀、棋盘销毁任一发生时完成。没有藏起来时直接完成。</summary>
        public UniTask PlayIntro() => m_intro.Play();

        /// <summary>开局入场收尾：藏起来或播放中一律收到终态；未启用或棋盘已销毁时无操作。</summary>
        public void FinishIntro() => m_intro?.Finish();

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            var session = (IMergeBoardSession)UserData;
            m_offline = OfflineTools ? session as OfflineMergeBoardSession : null;
            m_btnSave.gameObject.SetActive(m_offline != null);
            m_btnClear.gameObject.SetActive(m_offline != null);
            // 离线棋盘的触屏 GM 入口：打开本地快捷项；在线棋盘没有。
            m_btnBoardGm.gameObject.SetActive(m_offline != null);
            m_btnCloseBoard.gameObject.SetActive(CanEscClose);
            m_staminaPopup = new MergeStaminaPopupData { Buy = BuyStaminaFrom };
            m_shopData = new MergeShopData
            {
                Buy = BuyStaminaFrom, BuyShelf = BuyShelfPieceFrom,
                RefreshShelf = (out MergeRejection rejection) => m_viewLogic.RefreshShelf(out rejection), Shown = OnShopShown,
                OpenDetail = piece => m_viewLogic.OpenDetail(piece, MergeDetailContext.Shop)
            };
            m_viewLogic = new MergeBoardViewLogic(session, this, new MergeBoardTexts(), new MergePieceDetailConfig(),
                CreateGuideWatch(session), CreateAssistGuide());
            // 链卡同步取订单底图，先缓存两种。
            m_icons.Get(MergeOrderBar.ORDER_PARTIAL);
            m_icons.Get(MergeOrderBar.ORDER_READY);
            m_detailPage = new MergePieceDetailPage
            {
                Icons = m_icons, ShowPiece = m_viewLogic.ShowDetailPiece, OpenSource = m_viewLogic.OpenDetailSource,
                Close = m_viewLogic.CloseDetail, Hint = m_viewLogic.HintDetailPiece, Buy = BuyDetailPieceFrom,
                GoShop = m_viewLogic.GoShop
            };
            m_progressPopup = new MergeProgressPopupData
            {
                OpenDetail = piece => m_viewLogic.OpenDetail(piece, MergeDetailContext.DayReward)
            };
            m_orderBar = new MergeOrderBar(this, m_itemOrderBarCell, m_rectOrderScroll.GetComponent<ScrollRect>(), m_rectOrderContent,
                gameObject.GetCancellationTokenOnDestroy(), m_viewLogic.ClaimReward, m_viewLogic.DeliverOrder,
                TapOrderProgress, m_viewLogic.OpenOrderDetail);
            MergeBoardLayout.Fit(m_rectDesign, m_rectBoard, m_rectBoardTopMark, m_rectBoardBottomMark, m_rectBottomPart, m_rectOrders,
                m_rectOrderScroll, m_rectScenery,
                m_rectFloor, (RectTransform)m_canvasTopBar.transform, (RectTransform)m_btnDay.transform);
            var bag = new MergeBagButton((RectTransform)m_btnBag.transform, m_imgBagDoor, m_icons.Get(MergeBagButton.DOOR_OPEN),
                m_goBagDropReady, m_goBagStore);
            m_backpackData = new MergeBackpackData { ViewLogic = m_viewLogic, BagButton = bag.Rect, Opened = bag.SetBackpackOpen };
            m_grid = new MergeBoardGrid(this, m_rectBoard, m_gridBoard, m_tfChoose, m_tfChooseFrame, m_tfFly, bag, m_orderBar.OrderAt,
                m_viewLogic, m_icons, new[] { m_imgMaskMic.sprite, m_imgMaskNote.sprite, m_imgMaskVinyl.sprite }, m_imgMaskCorner.sprite);
            var resourceTargets = new Dictionary<RewardType, Transform>
            {
                [RewardType.Stamina] = m_tfEnergyImg,
                [RewardType.Gold] = m_tfCoinImg,
                [RewardType.Diamond] = m_tfDiamondImg
            };
            foreach (var target in resourceTargets)
                target.Value.GetComponent<Image>().sprite = m_icons.Get(MergeIcons.Resource(target.Key).Icon);
            m_presenter = new MergeBoardPresenter(gameObject, m_tfFly, m_tfRewardFly, new Dictionary<RewardType, GameObject>
            {
                [RewardType.Stamina] = m_goRewardFlyStamina,
                [RewardType.Gold] = m_goRewardFlyGold,
                [RewardType.Diamond] = m_goRewardFlyDiamond
            }, m_goRewardFlyPiece, resourceTargets, m_grid, m_orderBar, m_btnBag.transform, session, m_icons, LandDiaryOrder);
            InitializeAssist();
            m_intro = new MergeBoardIntro(gameObject, m_grid, m_orderBar, (RectTransform)m_canvasTopBar.transform, m_rectDesign,
                new[] { (RectTransform)m_btnDay.transform, (RectTransform)m_btnBoardGm.transform, m_assist.rectTransform }, () => m_viewData);
            InitializeDiary();
            if (Rules.Tools.StylerPieceId != 0)
            {
                ToolShow.Warm(Rules.Tools.StylerPieceId, Rules.Tools.MagnetPieceId, Rules.Tools.Butterfly.PieceId,
                    gameObject.GetCancellationTokenOnDestroy()).Forget();
            }
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnApplicationPause);
            Application.focusChanged += OnFocusChanged;
        }

        // 失去焦点（下拉通知栏、系统弹窗）收不到松手，不能接着连发。
        private void OnFocusChanged(bool focused)
        {
            if (!focused)
                m_grid.CancelHold();
        }

        private partial void OnClickCloseBoardBtn() => Close();

        // 两个入口共用商城。在店内点体力“+”只回到舞台，不再触发开店结算。
        private partial void OnClickShopBtn() => OpenShop();

        private partial void OnClickStaminaAddBtn()
        {
            if (m_shop != null)
                m_shop.ReturnToStage();
            else
                OpenShop();
        }

        // 详情页“前往商城”：一并关闭来源窗口，关店后直接回到棋盘。
        void IMergeBoardView.OpenShop()
        {
            GameModule.UIModule.CloseWindow<MergeProgressPopupUI>();
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            OpenShop();
        }

        private void OpenShop()
        {
            if (m_shop != null || !m_viewLogic.CanOpenPanels)
                return;

            MergeSounds.PlayUI(SOUND_SHOP_OPEN);
            m_shopData.View = m_viewData;
            // 顶栏和商城同以 1080 为设计宽。商城打开时 GM 按钮和应援礼盒隐藏，头像是顶栏最低的触点，位置已经过安全区和调试浮窗适配。
            var topBar = (RectTransform)m_canvasTopBar.transform;
            m_shopData.TopBarHeight = -topBar.offsetMax.y - ((RectTransform)m_btnDay.transform).offsetMin.y;
            GameModule.UIModule.ShowWindow<MergeShopUI>(m_shopData);
        }

        // 来源 TopBarViewAdapter：商城打开期间隐藏商店按钮。来源顶栏在更高的画布上一直露在商城之上，这里让顶栏的子 Canvas 排到商城之上。
        // 打开商城是商城结算的判定时机之一。
        private void OnShopShown(MergeShopUI shop)
        {
            m_shop = shop;
            if (shop != null)
                m_viewLogic.OnShopOpened();
            m_btnShop.gameObject.SetActive(shop == null);
            m_btnBoardGm.gameObject.SetActive(m_offline != null && shop == null);
            m_assist.gameObject.SetActive(shop == null);
            m_canvasTopBar.overrideSorting = shop != null;
            SortTopBar();
        }

        private void SortTopBar()
        {
            if (m_shop != null)
                m_canvasTopBar.sortingOrder = m_shop.SortingOrder + 1;
        }

        private partial void OnClickDayBtn() =>
            m_viewLogic.TapDay(ShowsDiaryPreview(m_viewData) ? OpenDiaryPreview : null);
        private partial void OnClickStarEntryBtn()
        {
            if (m_btnStarEntry.interactable)
                m_viewLogic.TapProgressCard();
        }

        void IMergeBoardView.OpenSchedule() => ShowSchedule(false);

        // 领取可能还没被服务器确认，照样打开：被改判时快照恢复会关掉它。
        void IMergeBoardView.ShowFinale(int finishedDay)
        {
            if (m_viewLogic.Session.Rules.Schedules.ContainsKey(finishedDay))
                ShowSchedule(true);
        }

        // 合成吸引的表现在棋盘格里。
        void IMergeBoardView.PlayAttract(int first, int second) => m_grid.PlayAttract(first, second);

        void IMergeBoardView.StopAttract(bool immediate) => m_grid.StopAttract(immediate);

        private readonly StarScheduleDraft m_starDraft = new();
        private AudioSourceAgent m_lobby;
        private int m_lobbyDay;

        private void RefreshStarMusic(int day)
        {
            if (day == m_lobbyDay) return;
            m_lobbyDay = day;
            m_lobby?.Stop();
            m_lobby = null;
            if (!m_viewLogic.Session.Rules.Schedules.TryGetValue(day, out var schedule)) return;
            foreach (var shot in TbMergeShotConfig.DataList)
                if (shot.ScheduleId == schedule.Id && shot.Stage == MergeShotStage.Result)
                {
                    m_lobby = SoundConfigMgr.Instance.Play(shot.Music, DGame.AudioType.Music, false, false);
                    if (m_lobby == null) return;
                    m_lobby.IsLoop = true;
                    if (m_musicHolds > 0) m_lobby.Pause();
                    return;
                }
        }

        private int m_musicHolds;

        /// <summary>
        /// 暂停棋盘音乐，直到返回值被 Dispose；可以重叠持有，全部放开才从停下的地方接着播，重复 Dispose 无效。
        /// 整段表现在 <see cref="MergeAsyncStage.PlayAsync"/> 里 <c>using var music = board.PauseMusic();</c>，
        /// 播完、抛异常、Token 取消都会放开。期间换天换上的音乐同样停着；关页后再放开无作用。
        /// </summary>
        internal IDisposable PauseMusic()
        {
            m_musicHolds++;
            m_lobby?.Pause();
            return new MusicHold(this);
        }

        // 队列在前一段放开之后、同一次调用里才开始下一段：晚一帧恢复，接连播放时中间不会响一下。
        private async UniTaskVoid ReleaseMusic()
        {
            m_musicHolds--;
            await UniTask.Yield();
            if (m_musicHolds == 0) m_lobby?.UnPause();
        }

        private sealed class MusicHold : IDisposable
        {
            private MergeBoardUI m_board;

            public MusicHold(MergeBoardUI board) => m_board = board;

            public void Dispose()
            {
                m_board?.ReleaseMusic().Forget();
                m_board = null;
            }
        }

        private void ShowSchedule(bool album)
        {
            if (StarScheduleUI.Showing) return;
            RefreshStarMusic(0);
            // 还在加载、排队的棋盘音效不留到演出里才响。
            m_feedback.Cancel();
            GameModule.UIModule.ShowWindow<StarScheduleUI>(new StarScheduleData
            {
                Board = m_viewLogic, Album = album, Origins = m_presenter.SetScheduleOrigins, Draft = m_starDraft,
                BoardParts = new StarBoardParts { Backdrop = m_rimgOrderBackdrop, Floor = m_rectFloor, Avatar = (RectTransform)m_btnDay.transform },
                Life = gameObject.GetCancellationTokenOnDestroy()
            });
        }

        private bool m_resumePhoto = true;
        private int m_sceneryDay;
        private Sprite m_sceneryArt;

        private MergeScheduleConfig ScheduleForDay(int day) =>
            m_viewLogic.Session.Rules.Schedules.TryGetValue(day, out var rule)
                ? TbMergeScheduleConfig.DataMap[rule.Id] : null;

        // 放行后进度卡已经显示下一天的 0/N，此时一起换景。跳过、重登及快照纠正也经过 Render。
        private void RenderOrderBackdrop(MergeBoardViewData data)
        {
            int day = data.ProgressCard == MergeProgressCard.Released ? m_viewLogic.Session.State.Day : data.Day;
            if (day != m_sceneryDay)
            {
                m_sceneryDay = day;
                ReleaseOrderBackdrop();
                var schedule = ScheduleForDay(day);
                if (schedule != null)
                    m_sceneryArt = GameModule.ResourceModule.LoadAsset<Sprite>(schedule.OrderBackdrop);
                if (m_sceneryArt != null)
                {
                    // 与演示相同，横幅顶边对齐、水平居中裁切。底图使用独立 Raw 资源，保留原比例。
                    var texture = m_sceneryArt.texture;
                    var area = m_rectScenery.rect;
                    float scale = Mathf.Max(area.width * 1.44f / texture.width, area.height / texture.height);
                    float w = area.width / (texture.width * scale);
                    float h = area.height / (texture.height * scale);
                    m_rimgOrderBackdrop.uvRect = new Rect((1f - w) * .5f, 1f - h, w, h);
                    m_rimgOrderBackdrop.texture = texture;
                }
                // 原夜景仍在下层，无活动或资源缺失时自然露出。
                m_rimgOrderBackdrop.gameObject.SetActive(m_sceneryArt != null);
            }
        }

        private void ReleaseOrderBackdrop()
        {
            if (m_sceneryArt == null) return;
            m_rimgOrderBackdrop.texture = null;
            GameModule.ResourceModule.UnloadAsset(m_sceneryArt);
            m_sceneryArt = null;
        }

        private partial void OnClickBagBtn()
        {
            if (m_viewLogic.CanOpenPanels)
                GameModule.UIModule.ShowWindow<MergeBackpackUI>(m_backpackData);
        }

        private partial void OnClickRetryBtn() => m_viewLogic.Retry();

        private partial void OnClickPopBubbleBtn()
        {
            // 另一指可能还拿着棋子。先归位并解除指针绑定，免提醒直接提交时也不接收旧拖动。
            m_grid.CancelGesture();
            m_viewLogic.RequestPopBubble();
        }

        private partial void OnClickReleaseBubbleBtn() => m_viewLogic.ReleaseBubble();

        private partial void OnClickSkipChargeBtn() => m_viewLogic.SkipCharge();

        private partial void OnClickSkipToolBtn() => m_viewLogic.SkipToolGuide();

        private partial void OnClickSellBtn() => m_viewLogic.Sell();

        private partial void OnClickDeleteBtn() => m_viewLogic.Delete();

        private partial void OnClickUndoBtn() => m_viewLogic.Undo();

        // 等待确认清空时，保存按钮是“取消”：保存和清空不穿插。
        // 等待确认另开进度时也是“取消”：关闭棋盘，其他版本的存档和本版本的槽位都不动。
        private partial void OnClickSaveBtn()
        {
            if (m_offline.AwaitingSeparateSlot)
                Close();
            else if (m_confirmClear)
                SetConfirmClear(false);
            else
                m_offline.Save();
        }

        private partial void OnClickBoardGmBtn()
        {
            SetConfirmClear(false);
            GameModule.UIModule.ShowWindowAsync<GMPanel>();
        }

        private partial void OnClickPieceDetailBtn() => m_viewLogic.OpenSelectedDetail();

        // 清空要确认：第一次点把清空换成“确认清空”、保存换成“取消”，再点清空才删本版本的存档。
        // 有其他版本的存档、本版本还没有时，清空按钮是“另开进度”：点了才为本版本写槽位。
        private partial void OnClickClearBtn()
        {
            if (m_offline.AwaitingSeparateSlot)
            {
                m_offline.OpenSeparateSlot();
                SetConfirmClear(false);
                return;
            }
            // 引导记录跟着这份进度一起清，再按没有记录重新判断。
            if (m_confirmClear && m_offline.Clear())
            {
                m_guideWatch.Records.Clear();
                m_viewLogic.Refresh();
            }
            SetConfirmClear(!m_confirmClear);
        }

        private void SetConfirmClear(bool confirm)
        {
            m_confirmClear = confirm;
            bool separate = m_offline.AwaitingSeparateSlot;
            m_textBoardSave.text = G.R(confirm || separate ? TEXT_CANCEL : TEXT_SAVE);
            m_textBoardClear.text = G.R(separate ? PatchTexts.GM_SAVE_SEPARATE : confirm ? TEXT_CONFIRM_CLEAR : TEXT_CLEAR);
        }

        protected override void OnRefresh() => m_viewLogic.Refresh();

        // 体力倒计时和充能遮罩随逻辑时间变化。
        protected override void OnUpdate()
        {
            SortTopBar();
            m_intro.Keep();
            if (m_guideWatch != null)
            {
                m_guideWatch.Enabled = m_guideSave.GuideOn;
                WatchPointer();
                if (m_guideWatch.NeedsOrderBar)
                    WatchOrderBar();
            }
            m_viewLogic.DepotTakes.Advance(Time.deltaTime);
            m_viewLogic.Tick(Time.unscaledDeltaTime, BoardAttractConfigMgr.Instance.Config.CheckIntervalSeconds, m_intro.Idle, GuideCovered);
            m_grid.Tick(Time.unscaledDeltaTime);
            UpdateGuide(Time.unscaledDeltaTime);
            ShowAssistGuide();
            m_assist.Tick(Time.unscaledDeltaTime, m_viewLogic.AssistAwake, m_viewLogic.AssistNoticeClear);
            ShowTakes();
            m_feedback.Tick();
            if (m_viewLogic.Session.State != null && !StarScheduleUI.Showing)
                RefreshStarMusic(m_viewLogic.Session.State.Day);
            if (m_resumePhoto && m_viewLogic.Session.State != null)
            {
                m_resumePhoto = false;
                if (MergeGame.HasPendingPhoto(m_viewLogic.Session.State))
                    ShowSchedule(false);
            }
        }

        protected override void RegisterEvent()
        {
            AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ => m_viewLogic.Refresh());
            AddUIEvent<IMergeBoardSession, MergeCommitted>(IMergeBoardEvent_Event.OnMergeBoardCommitted,
                (session, commit) =>
                {
                    if (session == m_viewLogic.Session)
                        MarkTakeOrigin(commit);
                    m_viewLogic.OnCommitted(session, commit);
                });
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardChanged,
                session => m_viewLogic.OnBoardChanged(session));
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardRestored, OnStateRestored);
        }

        // 快照恢复（有分歧）、服务器纠正：棋盘页弹窗直接关掉（详情页不播关闭动画），棋盘按完整状态重建。
        private void OnStateRestored(IMergeBoardSession session)
        {
            if (session == m_viewLogic.Session)
            {
                CloseBoardPopups();
                m_resumePhoto = true;
            }
            if (session == m_viewLogic.Session && session.State != null &&
                !MergeGame.SchedulePrepared(session.Rules, session.State))
                m_starDraft.Clear();
            m_viewLogic.OnStateRestored(session);
        }

        protected override void OnDestroy()
        {
            // 登录后异步加载棋盘期间，顶号可能先关闭还没执行 OnCreate 的窗口。
            if (m_shopData == null)
                return;
            m_intro?.Dispose();
            Application.focusChanged -= OnFocusChanged;
            DGame.Utility.UnityUtil.RemoveOnApplicationPauseListener(OnApplicationPause);
            // 关商城前清掉回调：棋盘页正在销毁，不再响应商城关闭。
            m_shopData.Shown = null;
            m_backpackData.Opened = null;
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            CloseBoardPopups();
            m_lobby?.Stop();
            // 声道停下后会给别处用，关页后才放开的持有不能再碰它。
            m_lobby = null;
            ReleaseOrderBackdrop();
            m_viewLogic?.Dispose();
            ReleaseDiaryPortrait();
            m_grid?.Dispose();
            m_feedback.Dispose();
            m_icons.Dispose();
        }

        // 切到后台时未播完的表现直接跳到终态。
        private void OnApplicationPause(bool paused)
        {
            m_paused = paused;
            ShowForeground();
            if (!paused)
                return;

            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            m_resumePhoto = true;
            m_viewLogic.SkipToLatest();
            m_viewLogic.Refresh();
        }

        /// <summary>
        /// 被上层全屏窗口盖住时框架把本页设为不可见（之后不再调 OnUpdate），重新露出时设回可见。
        /// 框架在窗口创建后不再回调 OnVisible / OnHidden，这里跟着设置本身转给界面逻辑。
        /// </summary>
        protected override bool Visible
        {
            get => base.Visible;
            set
            {
                base.Visible = value;
                ShowForeground();
            }
        }

        // 前台可见：没被全屏窗口盖住、应用没切到后台；自然恢复只在这期间判断。
        private void ShowForeground()
        {
            bool foreground = base.Visible && !m_paused;
            if (!foreground)
            {
                ReleasePointer();
                m_grid?.CancelHold();
            }
            m_viewLogic?.SetForeground(foreground);
        }

        // 棋盘格和订单栏自己按差异更新；顶栏和信息栏直接设值，UGUI 的 Text.text 与 SetActive 在值不变时不改节点。
        void IMergeBoardView.Render(MergeBoardViewData data)
        {
            m_viewData = data;
            m_railFrame = -1;
            m_staminaPopup.Changed?.Invoke(data);
            m_shopData.Changed?.Invoke(data);
            m_progressPopup.Changed?.Invoke(data.ProgressPopup);
            m_grid.Render(data);
            ShowBubbleConfirmation(m_viewLogic.PendingBubble);
            ShowDetail(data.Detail, data.BagHintPiece);
            // 点数量角标或关回棋盘时要提示的格子：棋子抖动并播粒子。
            foreach (int cell in data.Hints)
                m_grid.Cell(cell).PlayHint();

            // 来源 UI_TopBar：体力低于上限时显示恢复倒计时 mm:ss。
            m_goStaminaCountdown.SetActive(data.StaminaCountdown >= 0);
            ShowStaminaCountdown(data.StaminaCountdown);
            m_btnSell.gameObject.SetActive(data.CanSell);
            m_btnDelete.gameObject.SetActive(data.CanDelete);
            m_btnUndo.gameObject.SetActive(data.CanUndo);
            m_btnPopBubble.gameObject.SetActive(data.CanPopBubble);
            m_btnReleaseBubble.gameObject.SetActive(data.ReleasePrice >= 0);
            m_btnSkipCharge.gameObject.SetActive(data.SkipPrice >= 0);
            if (data.CanPopBubble)
                m_textPopBubble.text = G.R(TEXT_POP);
            m_tmpReleasePrice.text = PriceLabel(data.ReleasePrice, TEXT_GET);
            m_tmpSkipPrice.text = PriceLabel(data.SkipPrice, TEXT_SKIP);

            m_textDay.text = data.Day.ToString();
            m_textStamina.text = data.Stamina.ToString();
            m_textGold.text = data.Gold.ToString();
            m_textDiamond.text = data.Diamond.ToString();
            RenderOrderBackdrop(data);
            m_orderBar.Lock(!m_viewLogic.CanOpenPanels);
            m_orderBar.Render(data);
            ShowScheduleEntry(data);
            ShowAssist(data);
            ShowAssistGuide();
            RefreshDiaryPreview(data);
            m_intro.Keep();

            ShowInfoBar(data);
            m_textBagCount.text = MergeBagButton.CountText(data.BagCount, data.BagCapacity);
            if (m_offline != null)
                SetConfirmClear(m_confirmClear);
            m_btnRetry.gameObject.SetActive(data.CanRetry);
            if (data.CanRetry)
                m_textBoardRetry.text = G.R(TEXT_RETRY);
        }

        /// <summary>
        /// 信息栏的标题、说明和按钮组显隐；道具、升级派对或引导有短句时只显示短句，引导还可能只换掉选中棋子的说明。随短句出现和收起，不必等整体重算。
        /// </summary>
        private void ShowInfoBar(MergeBoardViewData data)
        {
            m_shownNote = InfoNote;
            m_guideSelectedNote = m_viewLogic.GuideSelectedNote;
            bool noted = m_shownNote != null;
            // 来源 InfoPart：气泡显示戳破和钻石释放，充能中的发射器显示跳过；价格写在按钮文字上面。
            // 普通棋子按处置方式显示出售或删除；刚处置完、没有选中时显示撤销。
            m_goActions.SetActive(!noted && (data.CanPopBubble || data.ReleasePrice >= 0 || data.SkipPrice >= 0 || data.CanSell ||
                                             data.CanDelete || data.CanUndo));
            // 来源信息栏在没有选中时是空的。
            m_goInfoTitle.SetActive(!noted && !string.IsNullOrEmpty(data.Title));
            m_btnPieceDetail.gameObject.SetActive(!noted && data.DetailPiece != 0);
            m_textInfoTitle.text = data.Title;
            m_textFeedback.gameObject.SetActive(!noted);
            m_textFeedback.text = m_guideSelectedNote ?? data.Description;
            m_textGuideNote.gameObject.SetActive(noted);
            m_textGuideNote.text = m_shownNote;
            // 教道具时短句给“跳过”让位，整条信息栏排到引导的压暗之上（策划版 toolStrip）。
            bool skips = m_viewLogic.CanSkipToolGuide;
            m_btnSkipTool.gameObject.SetActive(skips);
            m_canvasInfoBar.overrideSorting = skips;
            if (!skips)
                return;
            m_canvasInfoBar.sortingOrder = SortingOrder + 1;
            m_textSkipTool.text = G.R(TEXT_SKIP);
        }

        // 倒计时和跳过价格的显隐不随逻辑秒变化，到变化点由 Render 整体重算。
        void IMergeBoardView.ShowTimers(MergeBoardViewData data)
        {
            ShowStaminaCountdown(data.StaminaCountdown);
            m_shopData.Ticked?.Invoke(data);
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

        /// <summary>
        /// 测试换上的受控整段表现（<see cref="MergeAsyncStage"/>），优先于正式的；给空时按正式的来。
        /// </summary>
        internal Func<MergeCommitted, IMergeStage> StageSource { get; set; } = _ => null;

        // 道具整段表现期间信息栏的一句，没有时为空。
        private string m_toolNote;

        /// <summary>信息栏整条换成的一句：道具生效的说明和发奖时的礼盒名称最优先，其余先后见 <see cref="MergeBoardViewLogic.InfoNote"/>。</summary>
        private string InfoNote => m_toolNote ?? m_giftNote ?? m_viewLogic.InfoNote(m_partyNote);

        /// <summary>道具整段表现期间换掉信息栏，给空时恢复。</summary>
        internal void ShowToolNote(string note)
        {
            m_toolNote = note;
            if (!IsDestroyed && m_viewData != null)
                ShowInfoBar(m_viewData);
        }

        internal MergeRules Rules => m_viewLogic.Session.Rules;

        /// <summary>订单栏，整段表现聚焦目标订单时用。</summary>
        internal MergeOrderBar OrderBar => m_orderBar;

        /// <summary>这一格现在显示的棋子，没有为 0。</summary>
        internal int ShownPiece(int cell) => m_viewData.Cells[cell].Piece;

        // 正式的整段表现接在这里：道具（#579）、领取应援礼盒（#588）、升级派对（#595）；一条指令至多命中一种。
        IMergeStage IMergeBoardView.StageOf(MergeCommitted commit) =>
            StageSource(commit) ?? MergeToolStage.Of(this, commit) ?? AssistStageOf(commit) ?? PartyStageOf(commit);

        private MergeToolShow m_toolShow;

        /// <summary>道具棋子的整段表现，盖在棋盘格上、飞行层下。</summary>
        internal MergeToolShow ToolShow
        {
            get
            {
                if (m_toolShow == null)
                {
                    m_toolShow = CreateWidgetByPath<MergeToolShow>(m_rectBoard, nameof(MergeToolShow));
                    m_toolShow.Initialize(m_icons, Rules.Width, Rules.Height);
                }
                return m_toolShow;
            }
        }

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

        // 声音、设备或特效出错只记日志，落地与解锁照常（见 MergeFeedbackOutput.Guard）。
        void IMergeBoardView.Feedback(MergeFeedback feedback) => MergeFeedbackOutput.Guard(feedback, () => ShowFeedback(feedback));

        // 拒绝、自然恢复、跳过充能：只播配置的音效，不震。
        void IMergeBoardView.Cue(MergeSoundCause cause, long operation) =>
            MergeFeedbackOutput.Guard(cause, () => m_feedback.Cue(cause, operation));

        private void ShowFeedback(MergeFeedback feedback)
        {
            if (feedback.Kind != MergeFeedbackKind.Land)
            {
                m_feedback.Play(feedback);
                return;
            }
            if (m_feedback.Land(feedback) is not { } tier)
                return;
            // 来源 TransmitterEffectHandle：命中时在普通落地之外追加高档粒子与分档飘字。
            var cell = m_grid.Cell(feedback.Cell);
            cell.PlayHighTierLanding();
            ShowLandingTip(cell.rectTransform, tier);
        }

        /// <summary>
        /// 落点上方起播一条分档飘字（来源 UI_FlyTips，挂在棋盘飞行层）：文字、颜色、底影与皇冠取档位配置，随棋盘缩放，
        /// 上飘来源 1 世界单位，横向不超出页面。用空闲的飘字，没有就从模板克隆一份。
        /// </summary>
        private void ShowLandingTip(RectTransform cell, BoardLandingTierConfig tier)
        {
            var tip = m_landingTips.Find(item => !item.Playing);
            if (tip == null)
            {
                tip = CreateWidgetByPrefab<MergeLandingTip>(m_itemLandingTip, m_tfFly, false);
                m_landingTips.Add(tip);
            }
            var fly = (RectTransform)m_tfFly;
            float scale = m_rectBoard.lossyScale.x / fly.lossyScale.x;
            var design = m_rectDesign.rect;
            float minX = fly.InverseTransformPoint(m_rectDesign.TransformPoint(design.xMin, 0f, 0f)).x;
            float maxX = fly.InverseTransformPoint(m_rectDesign.TransformPoint(design.xMax, 0f, 0f)).x;
            tip.Play(fly.InverseTransformPoint(cell.position), scale, minX, maxX, LANDING_TIP_RISE * scale, G.R(tier.TextId),
                ToColor(tier.TextColor), ToColor(tier.UnderlayColor), tier.ShowCrown);
        }

        private static Color ToColor(BoardTextColor color) => new Color32((byte)color.R, (byte)color.G, (byte)color.B, 255);

        /// <summary>正在播的特殊落地飘字。</summary>
        internal IEnumerable<MergeLandingTip> PlayingLandingTips => m_landingTips.FindAll(tip => tip.Playing);

        // 跳到终态（切后台、恢复、关页）：逻辑已撤销待确认请求，关窗时的取消回调不会再刷新棋盘；还在加载的反馈音效不再播。
        void IMergeBoardView.CompleteAnimations()
        {
            CompleteDiaryAnimations();
            m_assist.CompleteAnimations();
            m_giftShow?.CutTakes();
            ShowBubbleConfirmation(null);
            m_feedback.Cancel();
            foreach (var tip in m_landingTips)
                tip.Stop();
            m_presenter.CompleteAnimations();
            m_intro.Skip();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
        }

        private void ShowBubbleConfirmation(MergeBoardViewLogic.BubbleConfirmation request)
        {
            if (m_bubble == request)
                return;

            m_bubble = request;
            if (request != null)
            {
                MergeBubblePopupUI.Open(m_icons.Get(MergeIcons.Piece(request.Piece)), m_icons.Get(MergeIcons.Resource(RewardType.Gold).Icon),
                    m_viewLogic.Session.Rules.Settings.BubblePopGold, request.Confirm, request.Cancel);
                // 同步加载失败时框架直接移除窗口，OnCreate 还没接到取消回调。
                if (GameModule.UIModule.GetWindow<MergeBubblePopupUI>() == null)
                    request.Cancel();
            }
            // 取消回调在弹窗销毁过程中触发，此时窗口还没出栈。
            else if (GameModule.UIModule.GetWindow<MergeBubblePopupUI>() is { IsDestroyed: false } popup)
                popup.Close();
        }

        void IMergeBoardView.ShowTip(string text) => GameModule.UIModule.ShowTipsUI(text);

        bool IMergeBoardView.DialogueShown => m_guide is { DialogueShown: true };

        // 体力不足弹窗用棋盘页最近一次的显示参数，之后每次整体重算都转给它（价格随业务日刷新）。
        void IMergeBoardView.OpenStaminaPopup()
        {
            m_staminaPopup.View = m_viewData;
            GameModule.UIModule.ShowWindow<MergeStaminaPopupUI>(m_staminaPopup);
        }

        // 详情页跟着界面逻辑的返回栈：有栈顶就打开或刷新，栈清空就播关闭动画后关窗；关闭动画中又打开时先直接关掉旧窗口。
        private void ShowDetail(MergePieceDetailData detail, int bagHintPiece)
        {
            var window = m_detailPage.Window;
            if (detail == null)
            {
                window?.PlayClose(bagHintPiece);
                return;
            }

            m_detailPage.Detail = detail;
            if (window is { Closing: false })
            {
                window.Show(detail);
                return;
            }
            if (window != null)
                GameModule.UIModule.CloseWindow<MergePieceDetailUI>();
            GameModule.UIModule.ShowWindow<MergePieceDetailUI>(m_detailPage);
        }

        // 进度弹窗用最近一次显示参数，之后每次整体重算都转给它（今日进度变化时跟着刷新）。
        void IMergeBoardView.OpenProgressPopup()
        {
            m_progressPopup.View = m_viewData.ProgressPopup;
            m_progressPopup.OpenAlbum = m_viewLogic.CanOpenAlbum ? () => ShowSchedule(true) : null;
            GameModule.UIModule.ShowWindow<MergeProgressPopupUI>(m_progressPopup);
        }

        void IMergeBoardView.PlayNewDay(int oldDay, int newDay, Action complete, CancellationToken token)
        {
            var next = ScheduleForDay(newDay);
            var rules = m_viewLogic.Session.Rules;
            OpenNewDay(new MergeNewDayPopupData
            {
                OldDay = oldDay, NewDay = newDay, Finished = complete, Token = token,
                Schedule = next,
                PreviewOrders = next != null || rules.Schedules.ContainsKey(oldDay),
                OrderCount = rules.Days[newDay - 1].OrderIds.Count
            }).Forget();
        }

        // 弹窗关掉即回报完成（含 OnCreate 出错被框架关窗）；打开失败直接回报，两条路径经 Report 只回报一次。
        // 取消（跳到终态）后不回报；取消时窗口还在加载的，加载完就关掉。
        private static async UniTaskVoid OpenNewDay(MergeNewDayPopupData data)
        {
            var window = await GameModule.UIModule.ShowWindowAsyncAwait<MergeNewDayPopupUI>(data);
            if (window == null)
                data.Report();
            else if (data.Token.IsCancellationRequested)
                GameModule.UIModule.CloseWindow(window);
        }

        /// <summary>
        /// 棋盘页的弹窗：体力不足弹窗、商城、进度弹窗、详情页、应援弹窗。恢复、纠正和关页时一起关掉；新增的棋盘页弹窗加在这里。
        /// 新一天弹窗和气泡确认由跳到终态（<see cref="IMergeBoardView.CompleteAnimations"/>）关，不在这里。
        /// </summary>
        private static void CloseBoardPopups()
        {
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeStaminaPopupUI>();
            GameModule.UIModule.CloseWindow<MergeShopUI>();
            GameModule.UIModule.CloseWindow<MergeProgressPopupUI>();
            GameModule.UIModule.CloseWindow<MergePieceDetailUI>();
            GameModule.UIModule.CloseWindow<MergeAssistPopupUI>();
        }

        // 弹窗或商城点购买：经界面逻辑提交，起飞点随这次提交交给表现层（被拒或被挡下时不留下）。
        private bool BuyStaminaFrom(Vector3 origin, out MergeRejection rejection) => SubmitVia(
            submit => m_presenter.BuyStamina(origin, submit),
            (out MergeRejection result) => m_viewLogic.BuyStamina(out result), out rejection);

        // 商城点货架格：经界面逻辑提交，被点格的图标随这次提交交给表现层，入仓时从它克隆起飞（被拒或被挡下时不留下）。
        private bool BuyShelfPieceFrom(int slot, RectTransform icon, out MergeRejection rejection) => SubmitVia(
            submit => m_presenter.BuyShelfPiece(icon, submit),
            (out MergeRejection result) => m_viewLogic.BuyShelfPiece(slot, out result), out rejection);

        // 详情页链卡直购：同货架格购买，链卡图标随这次提交交给表现层，入仓时从它克隆起飞、飞向临时奖励仓入口。
        private bool BuyDetailPieceFrom(int pieceId, RectTransform icon, out MergeRejection rejection) => SubmitVia(
            submit => m_presenter.BuyDetailPiece(icon, submit),
            (out MergeRejection result) => m_viewLogic.BuyDetailPiece(pieceId, out result), out rejection);

        /// <summary>经表现层包一层提交（<paramref name="present"/> 把起飞点绑定到这次提交），把界面逻辑给出的拒绝原因带出来。</summary>
        private static bool SubmitVia(Func<Func<bool>, bool> present, MergeSubmit submit, out MergeRejection rejection)
        {
            var result = MergeRejection.None;
            bool accepted = present(() => submit(out result));
            rejection = result;
            return accepted;
        }
    }

    public sealed class GmMergeBoardUI : MergeBoardUI
    {
        public override string AssetLocation => nameof(MergeBoardUI);
        // 应援教学期间返回键是跳过教学。
        public override bool CanEscClose => !TeachesAssist;
    }

    /// <summary>棋盘页文本来源的正式实现：文本模块与棋子表。</summary>
    internal sealed class MergeBoardTexts : IMergeBoardTexts
    {
        public string Text(int id, params object[] args) => G.R(id, args);

        public string PieceName(int pieceId) => G.R(TbMergePieceConfig.DataMap[pieceId].NameTextId);

        public string PieceDescription(int pieceId) => G.R(TbMergePieceConfig.DataMap[pieceId].DescTextId);
    }

    /// <summary>详情页配置来源的正式实现：棋子表只导客户端的生产来源链与详情说明两列。</summary>
    internal sealed class MergePieceDetailConfig : IMergePieceDetailConfig
    {
        public int SourceChainId(int pieceId) => TbMergePieceConfig.DataMap[pieceId].SourceChainId;

        public string DetailText(int pieceId)
        {
            int textId = TbMergePieceConfig.DataMap[pieceId].DetailTextId;
            return textId == 0 ? null : G.R(textId);
        }
    }

    internal static class MergeDesign
    {
        /// <summary>来源 1 世界单位折合的设计像素（E6）：来源按世界单位写的位移、弧高按它换算。</summary>
        public const float SOURCE_WORLD_UNIT = 106.87f;

        /// <summary>来源界面运行时根节点宽 1080，Design 节点按此宽度整体缩放到本工程画布，这里补齐高度。</summary>
        /// <param name="window">窗口根节点。</param>
        /// <param name="design">窗口的 Design 节点（各窗口的生成字段 <c>m_rectDesign</c>）。</param>
        public static void Fit(RectTransform window, RectTransform design) =>
            design.sizeDelta = new Vector2(design.sizeDelta.x, window.rect.height / design.localScale.y);
    }

    /// <summary>棋盘页各窗口共用的界面音效（至少两处用到的 ID 和日程窗口不随镜头变的两条；各窗口独有的留在窗口里，日程随镜头变的在日程镜头表）与播放入口。</summary>
    internal static class MergeSounds
    {
        /// <summary>购买点击：商城、体力不足弹窗、详情页链卡。应援弹窗的按钮也用它，与策划版的点击音是同一段。</summary>
        public const int BuyClick = 1100037;
        /// <summary>
        /// 不可购买。三处的播放条件照各自来源，有意不同：商城（来源 ShopInteractionAdapter）是钻石不足或点了售罄格，
        /// 体力不足弹窗只有钻石不足，详情页链卡（来源 UI_ItemDetail）是任何拒绝。
        /// </summary>
        public const int CannotBuy = 1100040;
        /// <summary>弹窗打开：详情页、进度弹窗。</summary>
        public const int PopupOpen = 1100046;
        /// <summary>弹窗关闭：详情页（含链卡数量角标）、进度弹窗。</summary>
        public const int PopupClose = 1100044;
        /// <summary>日程相册点开照片。</summary>
        public const int PageFlip = 1100399;
        /// <summary>日程窗口回头重来：重新试色、换色重演、重签和重写。</summary>
        public const int Retry = 1100285;

        /// <summary>按界面音效播放。</summary>
        public static void PlayUI(int soundId) => Play(soundId, DGame.AudioType.UISound);

        /// <summary>按给定类型播放，发起时在 <see cref="MergeFeedbackOutput.SoundRecorded"/> 记一条 <see cref="MergeSoundCause.Window"/>。</summary>
        public static AudioSourceAgent Play(int soundId, DGame.AudioType type, bool isAsync = true, bool isInPool = true)
        {
            MergeFeedbackOutput.RecordWindow(soundId);
            return SoundConfigMgr.Instance.Play(soundId, type, isAsync, isInPool);
        }
    }
}
