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
        /// <summary>登录页可用且本地规则能装配：试用版本转为当前可用，关掉启动画面。</summary>
        public static void Commit()
        {
            if (PatchRuntime.CommitBoot())
            {
                DLogger.Info($"======== 新版本 {PatchRuntime.Boot.Release} 已启动，记为当前可用 ========");
            }
            LauncherMgr.HideUnderLogin();
        }

        /// <summary>
        /// 资源没能载入。本次用的是本机补丁版本就按启动失败处理并返回 true：本进程已锁定它，重试也是同一套，隔离后下次启动退回；
        /// 用的是内置版本（或不走整版补丁）返回 false，由调用方按可重试的失败处理。
        /// </summary>
        internal static bool TryFailPatch(PatchStage stage, string detail) => TryFailPatch(PatchRuntime.Boot, stage, detail);

        /// <param name="boot">本次启动的版本，不走整版补丁时为空。</param>
        internal static bool TryFailPatch(PatchBoot boot, PatchStage stage, string detail)
        {
            if (boot is { IsBuiltin: false })
            {
                Fail(boot, stage, detail);
                return true;
            }
            return false;
        }

        /// <summary>启动失败：记下阶段，隔离本次版本，提示重新打开（下次新进程退回上个完整版本或内置基线）。</summary>
        public static void Fail(PatchStage stage, string detail) => Fail(PatchRuntime.Boot, stage, detail);

        /// <param name="boot">本次启动的版本，不走整版补丁时为空。内置版本没有别的版本可换，只提示重新打开再试。</param>
        internal static void Fail(PatchBoot boot, PatchStage stage, string detail)
        {
            DLogger.Error($"======== 启动失败 {ProcedureBase.FailureCode(stage, PatchReason.Load)} {stage}（版本 {boot?.Release}）：{detail} ========");
            PatchRuntime.FailBoot(stage, detail);
            var texts = UpdateUIDefine.Instance;
            var tips = boot is { IsBuiltin: false } ? texts.Patch_Boot_Failed_Tips : texts.Builtin_Boot_Failed_Tips;
            LauncherMgr.ShowMessageBox(ProcedureBase.FailureTips(tips.Text, stage, PatchReason.Load), texts.Dialog_Quit_Text.Text, Application.Quit);
        }
    }
}
