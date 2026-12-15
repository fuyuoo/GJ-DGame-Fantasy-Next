using Fantasy;
using Fantasy.ConfigTable;

namespace Hotfix;

/// <summary>
/// 一个 World 的二合权威 Game：Gate 把该 World 的全部二合请求转给配置里的第一个 Game Scene，
/// 玩家串行锁（CoroutineLockType.MergeCommandLock）只在这里生效，撤销确认也在这里排锁。
/// </summary>
public static class MergeAuthorityScene
{
    public static SceneConfig? Of(uint worldConfigId)
        => Config.Server.GetSceneBySceneType(worldConfigId, "Game").FirstOrDefault();

    public static bool Is(Scene scene)
        => Of(scene.SceneConfig.WorldConfigId)?.Id == scene.SceneConfigId;
}
