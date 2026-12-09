using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;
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
        private readonly Dictionary<string, Sprite> m_sprites = new();
        private MergeBoardViewLogic m_viewLogic;

        /// <summary>一个背包格里刷新时要改的节点。</summary>
        private sealed class Slot
        {
            public GameObject Unlocked;
            public GameObject Locked;
            public Image Item;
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
            MergeDesign.Fit(rectTransform);
            m_viewLogic = (MergeBoardViewLogic)UserData;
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

        protected override void OnDestroy()
        {
            foreach (var sprite in m_sprites.Values)
                GameModule.ResourceModule.UnloadAsset(sprite);
        }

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
                slot.Item.gameObject.SetActive(filled);
                if (filled)
                    slot.Item.sprite = Icon(TbMergePieceConfig.DataMap[state.Backpack[i]].Icon);
                slot.Expand.SetActive(i == state.BackpackCapacity && price >= 0);
                slot.ExpandPrice.text = price.ToString();
            }
        }

        private Sprite Icon(string location)
        {
            if (!m_sprites.TryGetValue(location, out var sprite))
                m_sprites[location] = sprite = GameModule.ResourceModule.LoadAsset<Sprite>(location);
            return sprite;
        }
    }
}
