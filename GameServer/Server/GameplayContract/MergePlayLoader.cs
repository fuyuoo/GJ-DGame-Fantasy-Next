using System.Reflection;
using System.Runtime.Loader;

namespace GameplayContract;

/// <summary>
/// 把一个目录里的玩法模块装进自己的可回收上下文，并用指定配置目录装配出一个版本。
/// 上下文不在这里留引用：实例不再使用后可以卸载并回收。
/// </summary>
public static class MergePlayLoader
{
    private const string ModuleAssembly = "Gameplay";
    private const string EntryType = "Gameplay.MergePlay";

    /// <summary>随宿主程序一起输出的模块目录（GameplayModule.targets）。</summary>
    public static string BundledRoot => Path.Combine(AppContext.BaseDirectory, "gameplay");

    /// <summary>装载并装配。缺文件、错依赖、缺表和坏表都抛 InvalidOperationException，写明目录和原因，不影响已装载的版本。</summary>
    public static IMergePlay Load(string moduleRoot, string configRoot)
    {
        var context = new ModuleContext(Path.GetFullPath(moduleRoot));
        try
        {
            var entry = context.LoadModule(ModuleAssembly).GetType(EntryType, throwOnError: true)!;
            return (IMergePlay)Activator.CreateInstance(entry, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DoNotWrapExceptions,
                null, [configRoot], null)!;
        }
        catch (Exception error)
        {
            context.Unload();
            // 只留文字：原异常可能是模块里的类型，带出去会拖住上下文。
            throw new InvalidOperationException($"玩法模块 {moduleRoot} 用配置 {configRoot} 装配失败（{error.GetType().Name}）：{error.Message}");
        }
    }

    private sealed class ModuleContext(string root) : AssemblyLoadContext($"gameplay {root}", isCollectible: true)
    {
        /// <summary>从内存装载，不锁住文件。</summary>
        public Assembly LoadModule(string name)
        {
            var path = Path.Combine(root, name + ".dll");
            if (!File.Exists(path))
                throw new FileNotFoundException($"玩法模块目录缺少 {name}.dll", path);
            var symbols = Path.ChangeExtension(path, ".pdb");
            using var assembly = new MemoryStream(File.ReadAllBytes(path));
            using var debug = File.Exists(symbols) ? new MemoryStream(File.ReadAllBytes(symbols)) : null;
            return LoadFromStream(assembly, debug);
        }

        // 契约用宿主那一份，两边才是同一个类型；运行库交给默认上下文。其余依赖必须在模块目录里，不回落到宿主碰巧已有的同名程序集。
        protected override Assembly? Load(AssemblyName name)
        {
            var contract = typeof(IMergePlay).Assembly;
            if (name.Name == contract.GetName().Name)
                return contract;
            return name.Name is "netstandard" or "mscorlib" || name.Name!.StartsWith("System.", StringComparison.Ordinal)
                ? null
                : LoadModule(name.Name);
        }
    }
}
