using DGame;
using DGame.Patch;
using Launcher;
using UnityEngine;

namespace Procedure
{
    /// <summary>
    /// 本次启动的提交与失败（#298）。AOT 流程与热更入口在同一处报告：登录页可用且本地规则能装配才提交版本；
    /// 装载或进入业务失败时隔离本次版本、提示重开，本进程不再换装另一套。
    /// </summary>
    public static class BootGuard
    {
        /// <summary>登录页可用且本地规则能装配：试用版本转为当前可用。</summary>
        public static void Commit()
        {
            if (PatchRuntime.CommitBoot())
            {
                DLogger.Info($"======== 新版本 {PatchRuntime.Boot.Release} 已启动，记为当前可用 ========");
            }
        }

        /// <summary>启动失败：记下阶段，隔离本次版本，提示重新打开（下次新进程退回上个完整版本或内置基线）。</summary>
        public static void Fail(PatchStage stage, string detail)
        {
            DLogger.Error($"======== 启动失败 {stage}（版本 {PatchRuntime.Boot?.Release}）：{detail} ========");
            PatchRuntime.FailBoot(stage, detail);
            // 启动失败（{0}）：{1}，下次启动将退回上一个可用版本，请重新打开游戏
            LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Patch_Boot_Failed_Tips, ProcedureBase.StageName(stage), detail),
                Application.Quit, Application.Quit);
        }
    }
}
