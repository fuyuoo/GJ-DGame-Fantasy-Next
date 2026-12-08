using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>背包面板，按来源工程 UI_Backpack 还原。目前只按配置摆出初始格、全部未解锁格和下一格扩容价，存取与扩容由 #12 接入。</summary>
    public sealed class MergeBackpackUI : UIWindow
    {
        private const string MAIN = "Design/Root/Main/";
        private Button m_btnClose;
        private GameObject m_goSlotTemplate;
        private Transform m_tfSlots;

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
            int slots = TbGameConfig.Instance.Data.BackpackInitialSlots;
            for (int i = 0; i < slots; i++)
                AddSlot(false, null);
            // 来源把未解锁格全部列出，只有下一格显示扩容价。
            for (int next = slots + 1; TbMergeBackpackExpandConfig.GetOrDefault(next) is { } expansion; next++)
                AddSlot(true, next == slots + 1 ? expansion.DiamondPrice : null);
        }

        private void AddSlot(bool locked, int? expandPrice)
        {
            var slot = Object.Instantiate(m_goSlotTemplate, m_tfSlots).transform;
            slot.Find("bgunLocked").gameObject.SetActive(!locked);
            slot.Find("bgLocked").gameObject.SetActive(locked);
            slot.Find("Item").gameObject.SetActive(false);
            slot.Find("LockText").gameObject.SetActive(false);
            slot.Find("CountText").gameObject.SetActive(false);
            slot.Find("Info").gameObject.SetActive(false);
            var expand = slot.Find("UnLockSlotButton");
            expand.gameObject.SetActive(expandPrice.HasValue);
            if (expandPrice.HasValue)
                expand.Find("GameText").GetComponent<Text>().text = expandPrice.Value.ToString();
            slot.gameObject.SetActive(true);
        }
    }
}
