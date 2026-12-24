using System;
using Cysharp.Threading.Tasks;

namespace GameLogic
{
    /// <summary>
    /// 异步整段表现的基类，界面的整段表现都从它派生，只写 <see cref="PlayAsync"/>。
    /// 正常返回、途中抛异常都自动结束整段（剩余事件落地、解锁、取消 <see cref="IMergeStageRun.Token"/>），不必自己调用
    /// <see cref="IMergeStageRun.Complete"/>；异常照旧交给 UniTask 记录，因 Token 取消而退出不算出错。
    /// </summary>
    internal abstract class MergeAsyncStage : IMergeStage
    {
        public abstract bool LocksBoard { get; }
        public abstract bool DelaysDeliverable { get; }

        public void Play(IMergeStageRun run) => Run(run).Forget();

        /// <summary>播放整段。等待时传 <see cref="IMergeStageRun.Token"/>，自己的声音、补间和遮罩在 finally 里收尾。</summary>
        protected abstract UniTask PlayAsync(IMergeStageRun run);

        private async UniTaskVoid Run(IMergeStageRun run)
        {
            try
            {
                await PlayAsync(run);
            }
            catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                run.Complete();
                throw;
            }
            run.Complete();
        }
    }
}
