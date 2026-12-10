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
    /// 背包面板，按来源工程 UI_Backpack 还原：列出到上限为止的全部格子，已解锁的是实底，
    /// 只有下一格显示扩容价。点棋子取回棋盘的第一个空格，点扩容价花钻石加一格。由棋盘页打开，指令经它的
    /// <see cref="MergeBoardViewLogic"/> 提交；存取和扩容不延迟，直接显示最新逻辑状态。
    /// </summary>
    public sealed class MergeBackpackUI : UIWindow
    {
        private const string MAIN = "Design/Root/Main/";
        private Button m_btnClose;
        private GameObject m_goSlotTemplate;
        private Transform m_tfSlots;
        private readonly List<Slot> m_slots = new();
        private MergeBoardViewLogic m_viewLogic;
        private CancellationToken m_destroyToken;

        /// <summary>一个背包格里刷新时要改的节点。</summary>
        private sealed class Slot
        {
            public GameObject Unlocked;
            public GameObject Locked;
            public Image Item;
            /// <summary>上次显示的棋子，变了才换图。</summary>
            public int Piece;
            public GameObject Expand;
            public Text ExpandPrice;
        }

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void ScriptGenerator()
        {
            m_btnClose = FindChildComponent<Button>(MAIN + "Exitbutton");
            m_goSlotTemplate = FindChild(MAIN + "BackpackItem").gameObject;
            m_tfSlots = FindChild(MAIN + "ItemLayoutGird/Viewport/Content");
            m_btnClose.onClick.AddListener(Close);
        }

        protected override void OnCreate()
        {
            MergeDesign.Fit(rectTransform, (RectTransform)rectTransform.Find("Design")); // #130 改为生成字段
            m_viewLogic = (MergeBoardViewLogic)UserData;
            m_destroyToken = gameObject.GetCancellationTokenOnDestroy();
            // 来源把未解锁格全部列出。
            int slots = m_viewLogic.Session.Rules.Settings.BackpackMaxSlots;
            for (int i = 0; i < slots; i++)
            {
                int index = i;
                var slot = Object.Instantiate(m_goSlotTemplate, m_tfSlots).transform;
                slot.name = $"MergeBagSlot{i}";
                slot.Find("LockText").gameObject.SetActive(false);
                slot.Find("CountText").gameObject.SetActive(false);
                slot.Find("Info").gameObject.SetActive(false);
                var item = slot.Find("Item");
                var expand = slot.Find("UnLockSlotButton");
                item.GetComponent<Button>().onClick.AddListener(() => m_viewLogic.TakeFromBag(index));
                expand.GetComponent<Button>().onClick.AddListener(() => m_viewLogic.ExpandBag());
                slot.gameObject.SetActive(true);
                m_slots.Add(new Slot
                {
                    Unlocked = slot.Find("bgunLocked").gameObject,
                    Locked = slot.Find("bgLocked").gameObject,
                    Item = item.GetComponent<Image>(),
                    Expand = expand.gameObject,
                    ExpandPrice = expand.Find("GameText").GetComponent<Text>()
                });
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

        private void Show(IMergeBoardSession session)
        {
            var state = session.State;
            if (session != m_viewLogic.Session || state == null)
                return;

            int price = MergeGame.BackpackExpandPrice(session.Rules, state);
            for (int i = 0; i < m_slots.Count; i++)
            {
                var slot = m_slots[i];
                bool unlocked = i < state.BackpackCapacity;
                bool filled = i < state.Backpack.Count;
                slot.Unlocked.SetActive(unlocked);
                slot.Locked.SetActive(!unlocked);
                // 有没有棋子按状态判断；空格只隐藏，不清图片。
                slot.Item.gameObject.SetActive(filled);
                if (filled && slot.Piece != state.Backpack[i])
                {
                    slot.Piece = state.Backpack[i];
                    slot.Item.SetSprite(MergeIcons.Piece(slot.Piece), cancellationToken: m_destroyToken);
                }
                slot.Expand.SetActive(i == state.BackpackCapacity && price >= 0);
                slot.ExpandPrice.text = price.ToString();
            }
        }
    }
}
