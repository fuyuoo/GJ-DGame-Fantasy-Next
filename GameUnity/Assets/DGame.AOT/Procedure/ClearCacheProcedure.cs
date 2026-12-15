using DGame;
using DGame.Patch;
using Launcher;

namespace Procedure
{
    /// <summary>
    /// 8 - 回收整版补丁目录（#297）：只删待试、当前可用、上个可用与本次运行版本之外的版本目录和残留临时文件。
    /// </summary>
    public sealed class ClearCacheProcedure : ProcedureBase
    {
        public override bool UseNativeDialog { get; }

        public override void OnEnter()
        {
            DLogger.Info("======== 8-清理未使用的版本目录 ========");
            // 清理未使用的缓存文件...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Clear_Cache_Begin_Tips);
            var removed = PatchRuntime.Store.CollectGarbage(PatchRuntime.Boot?.Release);
            DLogger.Info($"======== 回收版本目录 {removed.Count} 个：{string.Join("、", removed)} ========");
            // 清理完成 即将进入游戏...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Clear_Cache_Over_Tips);
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            SwitchState<PreloadProcedure>();
        }
    }
}
