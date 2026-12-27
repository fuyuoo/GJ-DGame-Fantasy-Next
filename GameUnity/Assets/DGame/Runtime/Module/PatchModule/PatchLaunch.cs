using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace DGame.Patch
{
    /// <summary>
    /// 一个进程的启动版本（#298）。先隔离上次没走完的试用，再在线复核待试候选；不试用时按当前可用、上个可用、内置基线选择。
    /// 每个进程只选一次：装载开始后的失败只记录并隔离，本进程不换装另一套，下一次新进程按记录恢复。
    /// </summary>
    internal sealed class PatchLaunch
    {
        private readonly PatchStore m_store;
        private readonly PatchPreparer m_preparer;

        public PatchLaunch(PatchStore store, PatchPreparer preparer)
        {
            m_store = store;
            m_preparer = preparer;
        }

        /// <summary>本进程锁定的版本；选定前为空。</summary>
        public PatchBoot Boot { get; private set; }

        /// <summary>本进程启动已失败：不再提交，也不再换版本。</summary>
        public bool Failed { get; private set; }

        public bool Committed { get; private set; }

        public async UniTask<PatchBoot> SelectAsync(CancellationToken cancellationToken)
        {
            if (Boot != null)
            {
                return Boot;
            }
            var reasons = new List<string>();
            string recovered = m_store.RecoverInterruptedTrial();
            if (recovered != null)
            {
                reasons.Add($"{recovered} 上次试用未完成，已隔离");
            }

            PatchBoot boot = null;
            var pending = m_store.Load().Pending;
            if (pending != null)
            {
                string refused = await m_preparer.ConfirmTrialAsync(cancellationToken);
                if (refused == null)
                {
                    boot = new PatchBoot { Release = pending.Release, PackageRoot = m_store.Releases.Dir(pending.Release), IsTrial = true };
                }
                else
                {
                    reasons.Add(refused);
                }
            }
            boot ??= await m_store.SelectBootAsync();
            if (!string.IsNullOrEmpty(boot.Reason))
            {
                reasons.Add(boot.Reason);
            }
            boot.Reason = string.Join("；", reasons);
            boot.Recovered = recovered;
            m_preparer.Running = boot.Release;
            Boot = boot;
            return boot;
        }

        /// <summary>
        /// 实际运行的代码、配置、预载和登录页都可用后调用：本次是试用就原子提交为当前可用。返回是否提交了试用版本。
        /// </summary>
        public bool Commit()
        {
            if (Boot == null || Failed || Committed)
            {
                return false;
            }
            Committed = true;
            return Boot.IsTrial && m_store.CommitTrial(Boot.Release);
        }

        /// <summary>
        /// 清理用不到的旧版本目录和其他渠道、环境的补丁目录。本次版本进了登录页（<see cref="Commit"/> 之后）才动手：
        /// 进不去的话，这些旧目录可能还要用。
        /// </summary>
        public async UniTask CleanUpAsync()
        {
            if (!Committed)
            {
                return;
            }
            var removed = await m_store.CollectGarbageAsync(Boot.Release);
            DLogger.Info($"======== 清理旧补丁目录 {removed.Count} 个：{string.Join("、", removed)} ========");
        }

        /// <summary>装载或进入业务失败：记下阶段并隔离本次版本。只记第一次；提交之后的错误不算启动失败。</summary>
        public void Fail(PatchStage stage, string detail)
        {
            if (Boot == null || Failed || Committed)
            {
                return;
            }
            Failed = true;
            try
            {
                m_store.FailBoot(Boot.Release, stage, detail);
            }
            catch (Exception e)
            {
                // 写不进去时照常提示玩家重开：试用标记还在，下次启动按“试用未完成”隔离；当前可用版本下次启动仍会整版校验
                DLogger.Warning($"======== 启动失败没有写入记录（{stage}）：{e.GetType().Name} {e.Message} ========");
            }
        }
    }
}
