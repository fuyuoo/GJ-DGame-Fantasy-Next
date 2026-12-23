using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

namespace GameplayContract;

/// <summary>模块上下文里实际装载的一个程序集，摘要取自装载时读到的字节。</summary>
public sealed record LoadedModule(string File, string Sha256, string ModuleVersionId);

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

    /// <summary>这一版实际装载的程序集，按文件名排序。</summary>
    public static IReadOnlyList<LoadedModule> Loaded(IMergePlay play) => ContextOf(play).Loaded;

    /// <summary>请求卸载这一版。还拿着的实例照常可用，全部放手后上下文才回收。</summary>
    public static void Unload(IMergePlay play) => ContextOf(play).Unload();

    /// <summary>这个依赖取运行库的，不必在模块目录里。</summary>
    public static bool FromRuntime(string assemblyName) =>
        assemblyName is "netstandard" or "mscorlib" || assemblyName.StartsWith("System.", StringComparison.Ordinal);

    private static ModuleContext ContextOf(IMergePlay play) => (ModuleContext)AssemblyLoadContext.GetLoadContext(play.GetType().Assembly)!;

    private sealed class ModuleContext(string root) : AssemblyLoadContext($"gameplay {root}", isCollectible: true)
    {
        private readonly SortedDictionary<string, LoadedModule> m_loaded = new(StringComparer.Ordinal);

        public IReadOnlyList<LoadedModule> Loaded
        {
            get
            {
                lock (m_loaded)
                    return [.. m_loaded.Values];
            }
        }

        /// <summary>从内存装载，不锁住文件。</summary>
        public Assembly LoadModule(string name)
        {
            var path = Path.Combine(root, name + ".dll");
            if (!File.Exists(path))
                throw new FileNotFoundException($"玩法模块目录缺少 {name}.dll", path);
            var symbols = Path.ChangeExtension(path, ".pdb");
            var bytes = File.ReadAllBytes(path);
            using var assembly = new MemoryStream(bytes);
            using var debug = File.Exists(symbols) ? new MemoryStream(File.ReadAllBytes(symbols)) : null;
            var module = LoadFromStream(assembly, debug);
            lock (m_loaded)
                m_loaded[name] = new LoadedModule(Path.GetFileName(path), Convert.ToHexStringLower(SHA256.HashData(bytes)),
                    module.ManifestModule.ModuleVersionId.ToString("N"));
            return module;
        }

        // 契约用宿主那一份，两边才是同一个类型；运行库交给默认上下文。其余依赖必须在模块目录里，不回落到宿主碰巧已有的同名程序集。
        protected override Assembly? Load(AssemblyName name)
        {
            var contract = typeof(IMergePlay).Assembly;
            if (name.Name == contract.GetName().Name)
                return contract;
            return FromRuntime(name.Name!) ? null : LoadModule(name.Name!);
        }
    }
}
