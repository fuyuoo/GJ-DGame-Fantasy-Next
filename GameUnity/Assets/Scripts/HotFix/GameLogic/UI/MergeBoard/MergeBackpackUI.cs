using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 背包面板，按来源工程 UI_Backpack 还原：列出到上限为止的全部格子，已解锁的是实底，
    /// 只有下一格显示扩容价。点棋子取回棋盘的第一个空格，点扩容价花钻石加一格。由棋盘页打开，指令经它的
    /// <see cref="MergeBoardViewLogic"/> 提交；存取和扩容不延迟，直接显示最新逻辑状态。
    /// 节点引用来自生成的 <c>MergeBackpackUI_Gen.g.cs</c>，背包格见 <see cref="MergeBagSlot"/>。
    /// </summary>
    public sealed partial class MergeBackpackUI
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
            // 来源把未解锁格全部列出。
            int slots = m_viewLogic.Session.Rules.Settings.BackpackMaxSlots;
            for (int i = 0; i < slots; i++)
            {
                int index = i;
                var slot = CreateWidgetByPrefab<MergeBagSlot>(m_itemBagSlot, m_tfSlots);
                slot.gameObject.name = $"MergeBagSlot{i}";
                slot.Init(() => m_viewLogic.TakeFromBag(index), m_viewLogic.ExpandBag);
                m_slots.Add(slot);
            }
        }

        protected override void RegisterEvent()
        {
            AddUIEvent<IMergeBoardSession, MergeCommitted>(IMergeBoardEvent_Event.OnMergeBoardCommitted,
                (session, _) => Show(session));
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardChanged, Show);
            AddUIEvent<IMergeBoardSession>(IMergeBoardEvent_Event.OnMergeBoardRestored, Show);
        }

        protected override void OnRefresh() => Show(m_viewLogic.Session);

        private partial void OnClickCloseBagBtn() => Close();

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
