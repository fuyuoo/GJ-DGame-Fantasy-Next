using System;
using Cysharp.Threading.Tasks;
using DGame;

namespace GameLogic
{
    public class CommonUIController : IUIController
    {
        public void RegUIMessage()
        {
            GameEvent.AddEventListener<uint, string, System.Action>(ICommonUI_Event.ShowWaitingUI, OnShowWaitingUI);
            GameEvent.AddEventListener<uint>(ICommonUI_Event.FinishWaiting, OnFinishWaiting);
            GameEvent.AddEventListener<string, string, bool>(ICommonUI_Event.ShowComTipsUI, OnShowComTipsUI);
            GameEvent.AddEventListener(ILoginUI_Event.OnLoginGateSuccess, OnLoginGateSuccess);
        }

        #region OnLoginGateSuccess

        private void OnLoginGateSuccess() => OpenOnlineBoardAsync().Forget();

        /// <summary>联机棋盘异步打开，打开后结束登录的等待，再统一入口盖开场视频；打开失败或棋盘已被顶号关掉时不播。</summary>
        private async UniTaskVoid OpenOnlineBoardAsync()
        {
            var board = await GameModule.UIModule.ShowWindowAsyncAwait<MergeBoardUI>(GameModule.OnlineMergeBoard);
            OnFinishWaiting(WaitingUISeq.LOGINWORLD_SEQID);
            if (board != null)
                OpeningVideo.PlayIfNeeded(board);
        }

        #endregion

        #region FinishWaitingUI

        // 正在等的事，0 为没有。窗口异步打开，打开前可能已经换成等下一件事。
        private uint m_waitFuncID;

        private void OnFinishWaiting(uint waitFuncID)
        {
            if (waitFuncID != 0 && waitFuncID != m_waitFuncID)
                return;

            m_waitFuncID = 0;
            GameModule.UIModule.GetWindowAsync<WaitingUI>(ui =>
            {
                if (m_waitFuncID == 0)
                    ui?.Close();
            });
        }

        #endregion

        #region ShowWaitingUI

        private void OnShowWaitingUI(uint waitFuncID, string tips, System.Action callback)
        {
            m_waitFuncID = waitFuncID;
            OnShowWaitingUIAsync(waitFuncID, tips, callback).Forget();
        }

        private async UniTaskVoid OnShowWaitingUIAsync(uint waitFuncID, string tips, System.Action callback)
        {
            var ui = await GameModule.UIModule.ShowWindowAsyncAwait<WaitingUI>();
            ui?.Init(waitFuncID, tips, callback);
        }

        #endregion

        #region OnShowComTipsUI

        private void OnShowComTipsUI(string title, string content, bool isUserPrivacy)
        {
            OnOnShowComTipsUIAsync(title, content, isUserPrivacy).Forget();
        }

        private async UniTaskVoid OnOnShowComTipsUIAsync(string title, string content, bool isUserPrivacy)
        {
            var ui = await GameModule.UIModule.ShowWindowAsyncAwait<ComTipsUI>();
            ui?.Init(title, content, isUserPrivacy);
        }

        #endregion
    }
}
