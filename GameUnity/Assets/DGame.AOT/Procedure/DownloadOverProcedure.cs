using DGame;
using Launcher;
using UnityEngine;

namespace Procedure
{
    /// <summary>
    /// 7 - 候选已完整校验并登记为待试（#297）。本次运行仍用已加载的版本，下次冷启动才试用。
    /// </summary>
    public sealed class DownloadOverProcedure : ProcedureBase
    {
        public override bool UseNativeDialog { get; }

        // 不累加帧间隔：进入前那一帧刚做完整版校验，间隔可能有一两秒，会把提示时长吃掉
        private float m_shownAt;

        public override void OnEnter()
        {
            DLogger.Info("======== 7-整版候选已就绪 ========");
            // 新版本已就绪，下次启动生效
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Download_Over_Tips);
            m_shownAt = Time.realtimeSinceStartup;
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            if (Time.realtimeSinceStartup - m_shownAt < NOTICE_SECONDS)
            {
                return;
            }
            SwitchState<ClearCacheProcedure>();
        }
    }
}
