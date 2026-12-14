using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 背包面板按存档顺序列出到上限为止的全部格子，每行首格携带一整块层板。
    /// 只有下一格显示扩容价。点棋子取回棋盘的第一个空格，点扩容价花钻石加一格。由棋盘页打开，指令经它的
    /// <see cref="MergeBoardViewLogic"/> 提交；存取和扩容不延迟，直接显示最新逻辑状态。
    /// 节点引用来自生成的 <c>MergeBackpackUI_Gen.g.cs</c>，背包格见 <see cref="MergeBagSlot"/>。
    /// </summary>
    public partial class MergeBackpackUI
    {
        private readonly List<MergeBagSlot> m_slots = new();
        private MergeBoardViewLogic m_viewLogic;
        private CancellationToken m_destroyToken;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_viewLogic = (MergeBoardViewLogic)UserData;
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
        }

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

            int price = MergeGame.BackpackExpandPrice(session.Rules, state);
            for (int i = 0; i < m_slots.Count; i++)
            {
                bool filled = i < state.Backpack.Count;
                m_slots[i].Show(i < state.BackpackCapacity, filled, filled ? state.Backpack[i] : 0,
                    i == state.BackpackCapacity && price >= 0, price, m_destroyToken);
            }
        }
    }
}
