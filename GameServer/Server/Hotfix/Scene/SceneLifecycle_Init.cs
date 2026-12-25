using Fantasy;
using Fantasy.Assembly;
using Fantasy.Entitas;
using Fantasy.Tasks;

// ReSharper disable InconsistentNaming

namespace Hotfix;

// Scene 创建完成、开始对外服务之前执行。每种 Scene 一个生命周期类，用 [Collectible] 指定生效的 Scene 类型。
// 每个生命周期先做本进程的部署就绪检查（DeploymentReadiness），不通过即抛出，整个服务器启动失败。

/// <summary>
/// Operations 场景是 AuthWorld 的单例入口，用于驱动账号库迁移。
/// </summary>
[Collectible("Operations")]
public sealed class OperationsSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        DeploymentReadiness.Ensure();
        await scene.AddComponent<DatabaseComponent>().MigrateAsync();
    }
}

/// <summary>
/// Address 场景是 GameWorld 的单例入口，用于驱动玩家库迁移。
/// </summary>
[Collectible("Address")]
public sealed class AddressSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        DeploymentReadiness.Ensure();
        await scene.AddComponent<DatabaseComponent>().MigrateAsync();
    }
}

/// <summary>
/// Authentication 场景负责注册和登录。
/// </summary>
[Collectible("Authentication")]
public sealed class AuthenticationSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        DeploymentReadiness.Ensure();
        // 账号管理组件，用于注册和登录
        scene.AddComponent<AccountManagerComponent>();
        // 账号 Jwt Token 组件，用于生成和验证 Token
        scene.AddComponent<AccountJwtComponent>();
        await FTask.CompletedTask;
    }
}

/// <summary>
/// Gate 场景负责客户端接入和账号数据管理。
/// </summary>
[Collectible("Gate")]
public sealed class GateSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        DeploymentReadiness.Ensure();
        // 账号 Jwt Token 组件，用于生成和验证 Token
        scene.AddComponent<AccountJwtComponent>();
        // 账号数据管理组件
        scene.AddComponent<PlayerManagerComponent>();
        // 邀请撤销确认后关闭该账号的现有会话
        scene.AddComponent<AccountRevocationGateComponent>();
        await FTask.CompletedTask;
    }
}

/// <summary>
/// Game 场景按玩家结算二合指令，玩法版本取自玩法路由。
/// </summary>
[Collectible("Game")]
public sealed class GameSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        DeploymentReadiness.Ensure();
        // 玩法路由、运维命令和撤销确认（要排玩家锁）只在 Gate 实际转发的那个 Game 上运行。
        if (MergeAuthorityScene.Is(scene))
        {
            await scene.AddComponent<GameplayRouteComponent>().Start();
            scene.AddComponent<AccountRevocationComponent>();
        }

        await FTask.CompletedTask;
    }
}
