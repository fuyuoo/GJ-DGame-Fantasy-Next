namespace Procedure
{
    /// <summary>
    /// 11-开始游戏。启动画面留着，登录页可用后由 <see cref="BootGuard.Commit"/> 关掉，中间不露黑底。
    /// </summary>
    public sealed class StartGameProcedure : ProcedureBase
    {
        public override bool UseNativeDialog { get; }

        public override void OnEnter()
        {
            // DLogger.Info("======== 11-恭喜进入最后一步=>成功完成所有热更准备 进入游戏 ========");
        }
    }
}