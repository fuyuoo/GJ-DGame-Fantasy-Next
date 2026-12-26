using Fantasy;
using Fantasy.Tasks;
using Fantasy.Entitas;
using GameProto;

// ReSharper disable ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
#pragma warning disable CS8625 // 无法将 null 字面量转换为非 null 的引用类型。

namespace Hotfix;

/// <summary>
/// 会话标记组件销毁时的玩家下线逻辑。
/// </summary>
[Entity("Gate")]
public sealed class PlayerDataFlagComponentDestroySystem : DestroySystem<PlayerDataFlagComponent>
{
    protected override void Destroy(PlayerDataFlagComponent self)
    {
        PlayerData playerData = self.playerData;
        // 组件会回到对象池，不留着玩家的引用。
        self.playerData = default;
        if (playerData == null)
        {
            return;
        }

        // 满延迟下线时间后下线
        playerData.Offline(TbFuncParamConfig.DelayOfflineTime).Coroutine();
    }
}

/// <summary>
/// PlayerDataFlagComponent 的扩展方法。
/// </summary>
public static class PlayerDataFlagComponentSystem
{
    /// <summary>
    /// 设置标记组件的账号数据实体。
    /// </summary>
    /// <param name="self">会话标记组件。</param>
    /// <param name="playerData">账号数据实体。</param>
    public static void SetPlayerData(this PlayerDataFlagComponent self, PlayerData playerData)
    {
        self.playerData = playerData;
    }
}
