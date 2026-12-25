using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    /// <summary>棋盘页打开背包时给的东西，只在 UI 层使用。</summary>
    internal sealed class MergeBackpackData
    {
        /// <summary>棋盘页的界面逻辑：背包的存取与扩容指令经它提交。</summary>
        public MergeBoardViewLogic ViewLogic;
        /// <summary>棋盘页的真实背包按钮：入口替身对齐到它的屏幕矩形。</summary>
        public RectTransform BagButton;
        /// <summary>背包创建时以 true、销毁时以 false 调用；棋盘页销毁前清空。</summary>
        public Action<bool> Opened;
    }

    /// <summary>
    /// 背包面板按存档顺序列出到上限为止的全部格子，每行首格携带一整块层板。
    /// 只有下一格显示扩容价。点棋子取回棋盘的第一个空格，点扩容价花钻石加一格。由棋盘页打开，指令经它的
    /// <see cref="MergeBoardViewLogic"/> 提交；存取和扩容不延迟，直接显示最新逻辑状态。
    /// 全屏压暗层上方是入口替身：开门图、与棋盘页按钮同源的计数，重合在真实按钮上，点它与关闭键一样关闭背包；短屏上柜子会挡住替身时缩小让开；
    /// 合成链详情在更高层，照常盖住它。关闭键、Esc、点替身、前往商城和关闭棋盘都销毁窗口，开关经 <see cref="MergeBackpackData.Opened"/> 告诉棋盘页。
    /// 节点引用来自生成的 <c>MergeBackpackUI_Gen.g.cs</c>，背包格见 <see cref="MergeBagSlot"/>。
    /// </summary>
    public partial class MergeBackpackUI
    {
        // 短屏布局（设计像素）：柜体底边与入口替身的最小间距、柜体顶边与安全区上沿的最小留白。
        private const float CABINET_ENTRY_GAP = 16f;
        private const float CABINET_TOP_MARGIN = 40f;

        private readonly List<MergeBagSlot> m_slots = new();
        private MergeBackpackData m_data;
        private MergeBoardViewLogic m_viewLogic;
        private CancellationToken m_destroyToken;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_data = (MergeBackpackData)UserData;
            m_viewLogic = m_data.ViewLogic;
            AlignEntry((RectTransform)m_btnBagEntry.transform, m_data.BagButton);
            FitCabinet();
            m_destroyToken = gameObject.GetCancellationTokenOnDestroy();
            m_scrollBagSlots.onValueChanged.AddListener(_ => StopHints());
            int slots = m_viewLogic.Session.Rules.Settings.BackpackMaxSlots;
            for (int i = 0; i < slots; i++)
            {
                int index = i;
                var slot = CreateWidgetByPrefab<MergeBagSlot>(m_itemBagSlot, m_gridBagSlots.transform);
                slot.gameObject.name = $"MergeBagSlot{i}";
                slot.Init(i % m_gridBagSlots.constraintCount == 0,
                    () => m_viewLogic.TakeFromBag(index), m_viewLogic.ExpandBag, OpenDetail);
                m_slots.Add(slot);
            }
            m_data.Opened?.Invoke(true);
        }

        // 窗口可能在 OnCreate 之前就被关闭，此时 m_data 还没赋值。
        protected override void OnDestroy() => m_data?.Opened?.Invoke(false);

        // 替身与真实按钮同一本地布局，按按钮的轴心、世界位置和缩放放置，屏幕矩形即重合。
        private static void AlignEntry(RectTransform entry, RectTransform button)
        {
            var parent = entry.parent.lossyScale;
            var scale = button.lossyScale;
            entry.pivot = button.pivot;
            entry.sizeDelta = button.rect.size;
            entry.localScale = new Vector3(scale.x / parent.x, scale.y / parent.y, 1);
            entry.position = button.position;
        }

        // 柜体底边离替身上沿不足 CABINET_ENTRY_GAP 时等比缩小到刚好让开；顶边不动，不多挡顶部的体力、金币和钻石，
        // 原位置离安全区上沿太近（更矮的屏幕）才下移到留白处。间隙够时位置和大小不变。
        private void FitCabinet()
        {
            var entry = (RectTransform)m_btnBagEntry.transform;
            float bottom = m_rectDesign.InverseTransformPoint(entry.TransformPoint(entry.rect.max)).y + CABINET_ENTRY_GAP;
            Bounds cabinet = CabinetBounds();
            if (cabinet.min.y >= bottom)
                return;

            Rect screen = m_rectDesign.rect;
            float safeTop = screen.yMax - (Screen.height - Screen.safeArea.yMax) * screen.height / Screen.height;
            float top = Mathf.Min(cabinet.max.y, safeTop - CABINET_TOP_MARGIN);
            float scale = (top - bottom) / cabinet.size.y;
            m_rectBagMain.localScale = new Vector3(scale, scale, 1);
            m_rectBagMain.anchoredPosition += Vector2.up * (top - CabinetBounds().max.y);
        }

        private Bounds CabinetBounds() =>
            RectTransformUtility.CalculateRelativeRectTransformBounds(m_rectDesign, m_rectBagCabinet);

        protected override void RegisterEvent()
        {
            AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ => OnRefresh());
            AddUIEvent<IMergeBoardSession, MergeCommitted>(IMergeBoardEvent_Event.OnMergeBoardCommitted,
                (session, _) => Show(session));
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardChanged, Show);
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardRestored, session =>
            {
                if (session == m_viewLogic.Session)
                    StopHints();
                Show(session);
            });
        }

        protected override void OnRefresh()
        {
            m_textBagName.text = G.R(51000001);
            Show(m_viewLogic.Session);
        }

        private partial void OnClickCloseBagBtn() => Close();

        private partial void OnClickBagEntryBtn() => Close();

        private void OpenDetail(int piece)
        {
            StopHints();
            m_scrollBagSlots.StopMovement();
            m_viewLogic.OpenDetail(piece, MergeDetailContext.Backpack);
        }

        internal void HintPiece(int pieceId)
        {
            foreach (var slot in m_slots)
                slot.HintIfVisible(pieceId, m_scrollBagSlots.viewport);
        }

        private void StopHints()
        {
            foreach (var slot in m_slots)
                slot.StopHint();
        }

        // 详情遮罩拦截新射线，禁用滚动和按钮还要挡住先前按下的拖动、键盘提交。
        internal void SetDetailOpen(bool open)
        {
            m_scrollBagSlots.enabled = !open;
            CanvasGroup.interactable = !open;
        }

        private void Show(IMergeBoardSession session)
        {
            var state = session.State;
            if (session != m_viewLogic.Session || state == null)
                return;

            m_textBagEntryCount.text = MergeBagButton.CountText(state.Backpack.Count, state.BackpackCapacity);
            int price = MergeGame.BackpackExpandPrice(session.Rules, state);
            for (int i = 0; i < m_slots.Count; i++)
            {
                bool filled = i < state.Backpack.Count;
                int piece = filled ? state.Backpack[i] : 0;
                m_slots[i].Show(i < state.BackpackCapacity, filled, piece, m_viewLogic.HasDetail(piece),
                    i == state.BackpackCapacity && price >= 0, price, m_destroyToken);
            }
        }
    }
}
