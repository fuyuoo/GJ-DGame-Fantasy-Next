using System;
using Cysharp.Threading.Tasks;
using UnityEngine.UI;

namespace GameLogic
{
    public sealed class PlayModeUI : MergeScreen
    {
        private Button m_offline;
        private Button m_online;

        public override bool CanEscClose => false;

        protected override void OnCreate()
        {
            base.OnCreate();
            AddText(CreateRect("Title", Content, 0.16f, 0.62f, 0.84f, 0.84f), "选择游戏模式", 56);
            m_offline = AddButton(CreateRect("OfflineMergeEntry", Content, 0.28f, 0.44f, 0.72f, 0.57f),
                "离线棋盘", 38, ACCENT, () => GameModule.UIModule.ShowWindow<MergeBoardUI>(GameModule.OfflineMergeBoard));
            m_online = AddButton(CreateRect("OnlineLoginEntry", Content, 0.28f, 0.27f, 0.72f, 0.40f),
                "在线登录", 38, PANEL, () => OpenOnline().Forget());
        }

        private async UniTaskVoid OpenOnline()
        {
            m_offline.interactable = m_online.interactable = false;
            try
            {
                await ((Func<UniTask>)UserData)();
            }
            finally
            {
                if (m_online != null)
                    m_offline.interactable = m_online.interactable = true;
            }
        }
    }
}
