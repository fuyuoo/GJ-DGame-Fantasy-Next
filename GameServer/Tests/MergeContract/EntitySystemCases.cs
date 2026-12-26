using Fantasy;
using Fantasy.Entitas;
using Hotfix;

/// <summary>
/// 实体生命周期系统漏标检查（#666）：没标 [Entity] 的系统框架不注册也不报错，这里列出类名并失败。
/// 按框架共同接口 IEntitySystem 查找，覆盖 Awake、Update、Destroy、Deserialize、TransferOut、TransferIn。
/// </summary>
static class EntitySystemCases
{
    public static void Run()
    {
        // 服务端业务程序集：Entity 与 Hotfix（Main 只有启动入口）。
        var systems = new[] { typeof(PlayerData).Assembly, typeof(PlayerDataSystem).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IEntitySystem).IsAssignableFrom(type))
            .ToArray();
        if (systems.Length == 0)
            throw new InvalidOperationException("没有找到任何实体生命周期系统，漏标检查没有生效");
        var unmarked = systems.Where(type => !type.IsDefined(typeof(EntityAttribute), false))
            .Select(type => type.FullName).Order().ToArray();
        if (unmarked.Length > 0)
            throw new InvalidOperationException($"实体生命周期系统漏标 [Entity]，框架不会执行：{string.Join("、", unmarked)}");
        Console.WriteLine($"PASS [生命周期系统] Entity 与 Hotfix 的 {systems.Length} 个实体生命周期系统都标了 [Entity]");
    }
}
