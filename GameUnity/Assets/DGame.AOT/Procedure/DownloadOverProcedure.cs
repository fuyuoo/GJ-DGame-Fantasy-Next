using DGame;
using Launcher;

namespace Procedure
{
    /// <summary>
    /// 7 - 候选已完整校验并登记为待试（#297）。本次运行仍用已加载的版本，下次冷启动才试用。
    /// </summary>
    public sealed class DownloadOverProcedure : ProcedureBase
    {
        public override bool UseNativeDialog { get; }

        public override void OnEnter()
        {
            DLogger.Info("======== 7-整版候选已就绪 ========");
            // 新版本已就绪，下次启动生效
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Download_Over_Tips);
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            SwitchState<ClearCacheProcedure>();
        }
    }
}
