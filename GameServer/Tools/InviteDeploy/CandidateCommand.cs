using GameplayCandidate;
using Newtonsoft.Json.Linq;

/// <summary>
/// 服务端玩法候选打包（Tools/BuildTools/Build-GameplayCandidate.ps1 调用）：复制模块与配置，写出待签名的清单载荷 &lt;输出目录&gt;.payload.json。
/// 清单的规则版本取自实际模块产物；与本工具自己编译的规则（补丁清单、部署检查用的 play-version）不一致时拒绝。
/// </summary>
static class CandidateCommand
{
    public const string Usage = "用法：InviteDeploy candidate <输出目录> <玩法模块目录> <服务端 Binary 目录> <发布事实.json> [--allow-test-variant]";

    public static int Run(string[] args)
    {
        if (args is not [var target, var modules, var config, var facts, .. var rest] || rest is not ([] or ["--allow-test-variant"]))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        bool created = !Path.Exists(target);
        try
        {
            var payload = CandidatePackager.Stage(target, modules, config, JObject.Parse(File.ReadAllText(facts)));
            var actual = (string?)payload["rules"]!["playVersion"];
            var diagnostic = (string?)payload["rules"]!["diagnostic"];
            var expected = DeployConfig.PlayVersionOf(config);
            if (actual != expected)
                throw new CandidateException(CandidateFailure.Version, $"模块产物的 PlayVersion 为 {actual}，本提交的规则算出 {expected}：模块与工具不是同一份源码");
            if (diagnostic != "release" && rest.Length == 0)
                throw new CandidateException(CandidateFailure.Version, $"模块的执行诊断为 {diagnostic}，不是正式构建");
            File.WriteAllText(target + ".payload.json", payload.ToString());
            Console.WriteLine($"候选载荷：规则 {actual}（模块产物与工具一致），执行诊断 {diagnostic}，文件 {((JArray)payload["files"]!).Count} 个");
            return 0;
        }
        catch (CandidateException error)
        {
            if (created && Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            Console.WriteLine($"FAIL {error.Failure}（{(int)error.Failure}）{error.Message}");
            return (int)error.Failure;
        }
    }
}
