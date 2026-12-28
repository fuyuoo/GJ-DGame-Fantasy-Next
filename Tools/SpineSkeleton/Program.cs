// 角色骨骼转换：把 Source 里的 Spine JSON 转成资源目录里的二进制，写之前读回来逐值比对，不一致就不写。
// 有问题时退出码为 1，用法错误为 2。
using System.Text;
using DGame.SpineSkeleton;

const string USAGE = """
    用法：dotnet run --project Tools/SpineSkeleton -- <命令>
      convert <名字>… [--source 源目录] [--out 输出目录]   转换指定骨骼，如 convert ani_role_1
      convert --all [--source 源目录] [--out 输出目录]     转换全部
      check                                                核对源 JSON 与资源目录，不写文件
    源目录默认 Tools/SpineSkeleton/Source，输出目录默认 GameUnity/Assets/BundleAssets/Actor/Spine。
    """;

Console.OutputEncoding = Encoding.UTF8;
string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
string source = Path.Combine(repo, "Tools", "SpineSkeleton", "Source");
string assets = Path.Combine(repo, "GameUnity", "Assets", "BundleAssets", "Actor", "Spine");

if (args is ["check"])
{
    var problems = new SkeletonFolder(source, assets).Check();
    problems.ForEach(Console.WriteLine);
    Console.WriteLine(problems.Count == 0 ? "核对通过" : $"{problems.Count} 个问题");
    return problems.Count == 0 ? 0 : 1;
}

string output = assets;
bool all = false;
var names = new List<string>();
for (int index = 1; index < args.Length; index++)
{
    if (args[index] == "--all")
        all = true;
    else if (args[index] == "--source" && index + 1 < args.Length)
        source = args[++index];
    else if (args[index] == "--out" && index + 1 < args.Length)
        output = args[++index];
    else if (args[index].StartsWith('-'))
        return Usage();
    else
        names.Add(args[index]);
}
if (args.Length == 0 || args[0] != "convert" || all == names.Count > 0)
    return Usage();

var results = new SkeletonFolder(source, assets).Convert(all ? null : names, output);
foreach (var result in results)
    Console.WriteLine(result.Problem == null ? $"{result.Name} -> {result.Output}" : $"{result.Name} 失败，没有写文件：{result.Problem}");
int failed = results.Count(result => result.Problem != null);
Console.WriteLine($"{results.Count - failed} 份已写出，{failed} 份失败");
return results.Count > 0 && failed == 0 ? 0 : 1;

static int Usage()
{
    Console.Error.WriteLine(USAGE);
    return 2;
}
