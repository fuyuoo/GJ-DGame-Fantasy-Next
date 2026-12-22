using DG.Tweening;
using DGame;
using UnityEngine;

namespace GameLogic
{
    public partial class WaitingUI
    {
        #region Override

        public override bool CanEscClose => !IsLogin;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.TransparentType;

        protected override UILayer windowLayer => UILayer.Tips;

        protected override void OnCreate()
        {
            m_lastShowTime = GameTime.UnscaledTime;
            StartRotateAnimation();
        }

        protected override void OnVisible()
        {
            m_lastShowTime = GameTime.UnscaledTime;
        }

        protected override void OnUpdate()
        {
            float timer = GameTime.UnscaledTime - m_lastShowTime;

            if (timer > MAX_WAITING_UI_SHOW_TIME && m_waitFuncID != WaitingUISeq.RELAY_BATTLE && !IsLogin)
            {
                Close();
            }
        }

        protected override void OnDestroy()
        {
            m_tfImage.DOKill();
        }

        #endregion

        #region 字段

        // 等待界面最大显示时间，超过这个时间，没有收到回报就关闭界面
        private const float MAX_WAITING_UI_SHOW_TIME = 10;

        private float m_lastShowTime;
        private uint m_waitFuncID;

        // 登录每一步都有期限，结束时必定关闭，中途不自动关，也不让返回键关掉。
        private bool IsLogin => m_waitFuncID == WaitingUISeq.LOGINWORLD_SEQID;

        #endregion

        #region 函数

        public void Init(uint waitFuncID, string tips, System.Action callback)
        {
            if (!string.IsNullOrEmpty(tips))
            {
                m_textWaitingTips.text = tips;
            }
            m_waitFuncID = waitFuncID;
            callback?.Invoke();
        }

        private void StartRotateAnimation()
        {
            m_tfImage.DOLocalRotate(new Vector3(0, 0, -360), 3f, RotateMode.LocalAxisAdd)
                .SetEase(Ease.Linear)
                .SetLoops(-1, LoopType.Incremental)
                .SetUpdate(true);
        }

        #endregion
    }
}