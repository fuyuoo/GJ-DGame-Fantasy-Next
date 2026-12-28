using System.Runtime.Serialization;

namespace DGame.SpineSkeleton;

/// <summary>一份骨骼的转换结果；Problem 为 null 表示已写出 Output。</summary>
public sealed record SkeletonResult(string Name, string Output, string Problem);

/// <summary>源 JSON 目录与资源目录，两边子目录对应：Guide/x.json 对 Guide/x.skel.bytes。</summary>
public sealed class SkeletonFolder(string source, string assets)
{
    private const string JSON = ".json";
    private const string BINARY = ".skel.bytes";
    private const string COMMAND = "dotnet run --project Tools/SpineSkeleton -- convert ";

    // 资源目录里只核对引导和订单角色，别处的骨骼不归这个工具管。
    private static readonly string[] ASSET_FOLDERS = ["Guide", "OrderRole"];

    /// <summary>转换指定名字（null 为全部）写到 output，子目录与源目录对应；有问题的那份不写文件。</summary>
    public List<SkeletonResult> Convert(IReadOnlyCollection<string> names, string output)
    {
        string[] sources = Sources();
        var results = new List<SkeletonResult>();
        foreach (string missing in (names ?? []).Where(name => !sources.Any(path => NameOf(path) == name)))
            results.Add(new SkeletonResult(missing, null, $"{source} 里没有 {missing}{JSON}"));
        foreach (string path in sources.Where(path => names == null || names.Contains(NameOf(path))))
        {
            string target = Path.Combine(output, BinaryPath(path));
            string problem = Build(path, out byte[] binary);
            if (problem == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllBytes(target, binary);
            }
            results.Add(new SkeletonResult(NameOf(path), target, problem));
        }
        return results;
    }

    /// <summary>核对源 JSON 与资源目录，不写文件。返回每个问题，写明角色和该跑的命令；没有问题时为空。</summary>
    public List<string> Check()
    {
        string[] sources = Sources();
        var problems = new List<string>();
        if (sources.Length == 0)
            problems.Add($"{source} 里没有源 JSON");
        foreach (string path in sources)
        {
            string name = NameOf(path);
            string target = Path.Combine(assets, BinaryPath(path));
            string problem = Build(path, out byte[] binary);
            if (problem != null)
                problems.Add($"{name} 不能转换：{problem}。改好源 JSON 后运行 {COMMAND}{name}");
            else if (!File.Exists(target))
                problems.Add($"{name} 缺二进制 {target}，运行 {COMMAND}{name}");
            else if (!binary.AsSpan().SequenceEqual(File.ReadAllBytes(target)))
                problems.Add($"{name} 的二进制与源 JSON 对不上，运行 {COMMAND}{name}");
        }
        var expected = sources.Select(BinaryPath).ToHashSet();
        foreach (string path in Assets(BINARY).Where(path => !expected.Contains(path)))
            problems.Add($"{NameOf(path)} 多出二进制 {Path.Combine(assets, path)}，没有源 JSON。不用就删掉，要用就补上源 JSON 后运行 {COMMAND}{NameOf(path)}");
        foreach (string path in Assets(JSON))
            problems.Add($"{NameOf(path)} 的骨骼 JSON 在资源目录里：{Path.Combine(assets, path)}。移到 {Path.Combine(source, path)} 后运行 {COMMAND}{NameOf(path)}");
        return problems;
    }

    // 转换后读回来逐值比对，返回问题；没有问题时为 null。
    private string Build(string path, out byte[] binary)
    {
        binary = null;
        try
        {
            string json = File.ReadAllText(Path.Combine(source, path));
            binary = SkeletonConverter.Convert(json);
            var differences = SkeletonComparer.Compare(json, binary);
            return differences.Count == 0 ? null : $"转换后有 {differences.Count} 处与源 JSON 不同：{string.Join("；", differences.Take(5))}";
        }
        catch (SkeletonException error)
        {
            return error.Message;
        }
        catch (SerializationException error)
        {
            return $"Spine 读不出来：{error.InnerException?.Message ?? error.Message}";
        }
    }

    private string[] Sources() => Files(source, "", JSON);

    private IEnumerable<string> Assets(string extension) => ASSET_FOLDERS.SelectMany(folder => Files(assets, folder, extension));

    // 相对 root 的路径，按名字排序。
    private static string[] Files(string root, string folder, string extension)
    {
        string directory = Path.Combine(root, folder);
        return Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*" + extension, SearchOption.AllDirectories).Select(path => Path.GetRelativePath(root, path))
                .Order(StringComparer.Ordinal).ToArray()
            : [];
    }

    private static string BinaryPath(string path) => path[..^JSON.Length] + BINARY;

    private static string NameOf(string path)
    {
        string file = Path.GetFileName(path);
        return file[..file.IndexOf('.')];
    }
}
