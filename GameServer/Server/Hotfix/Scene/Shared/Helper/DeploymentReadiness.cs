using System.Security.Cryptography;
using Fantasy;
using GameplayContract;

namespace Hotfix;

/// <summary>
/// 本进程的部署就绪检查，每个进程只做一次。各 Scene 的 SceneLifecycle.OnCreate 先调用 <see cref="Ensure"/>：
/// 检查不通过即抛出，整个服务器启动失败，不对外提供服务。
/// </summary>
public static class DeploymentReadiness
{
    private static readonly Lazy<Ready> s_ready = new(Check, LazyThreadSafetyMode.ExecutionAndPublication);

    private sealed record Ready(byte[] SigningKey, string ConfigRoot, string EnvironmentId, string PlayVersion);

    public static void Ensure() => _ = s_ready.Value;

    /// <summary>账号令牌签发材料（PKCS#1 RSA 私钥），供 AccountJwtComponent 各自导入。</summary>
    public static byte[] SigningKey => s_ready.Value.SigningKey;

    /// <summary>部署绑定的配置目录。</summary>
    public static string ConfigRoot => s_ready.Value.ConfigRoot;

    /// <summary>环境标识（TbFuncParamConfig.EnvironmentId）。</summary>
    public static string EnvironmentId => s_ready.Value.EnvironmentId;

    /// <summary>随程序的玩法模块用部署配置装配出的玩法版本。请求用的版本不从这里取，见 GameplayRouteComponent。</summary>
    public static string PlayVersion => s_ready.Value.PlayVersion;

    /// <summary>装载随程序输出的玩法模块，用部署绑定的配置目录装配。</summary>
    public static IMergePlay LoadBundledPlay() => MergePlayLoader.Load(MergePlayLoader.BundledRoot, ConfigRoot);

    private static Ready Check()
    {
        var module = string.Empty;
        var binding = DeploymentBinding.FromProcess(Host.CommandLineOptions.RuntimeMode == DeploymentBinding.DevelopRuntimeMode);
        var config = DeploymentCheck.CheckConfig(binding, root =>
        {
            // 每个进程只验一遍就卸载；只有权威 Game 才装载来用。
            var play = MergePlayLoader.Load(MergePlayLoader.BundledRoot, root);
            var version = play.PlayVersion;
            module = play.GetType().Module.ModuleVersionId.ToString("N");
            MergePlayLoader.Unload(play);
            return version;
        });
        var problems = config.Problems.ToList();
        if (config.Tables != null)
        {
            // 区服与部署一致：本进程加载的 Fantasy 配置里，每个区服都要有对应的 Gate Scene。
            var gates = Config.Server.GetSceneBySceneType("Gate").Select(scene => (int)scene.Id).ToHashSet();
            DeploymentCheck.CheckZones(config.Tables, gates, "Fantasy 配置", problems);
        }

        problems.AddRange(MergeVersionPolicy.Deployed.Problems);
        var key = DeploymentCheck.SigningKey(binding, config.InviteOnly, problems);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"部署未就绪（配置目录 {config.ConfigRoot}）：{Environment.NewLine}" +
                                                string.Join(Environment.NewLine, problems));
        }

        var environmentId = config.Tables!.TbFuncParamConfig.Data.EnvironmentId;
        Log.Info($"部署就绪：环境 {environmentId}，配置目录 {config.ConfigRoot}，" +
                 $"玩法模块 {MergePlayLoader.BundledRoot}（{module}），规则 {config.PlayVersion}，内测 {config.InviteOnly}");
        if (key == null)
        {
            // Develop 回环一个系统进程跑全部 Scene，进程内临时材料足以让 Authentication 签发、Gate 校验。
            Log.Warning($"未提供 {DeploymentBinding.SigningKeyVariable}：Develop 回环使用进程内临时签发材料，重启后旧令牌失效");
            using var rsa = RSA.Create(2048);
            key = rsa.ExportRSAPrivateKey();
        }

        return new Ready(key, config.ConfigRoot, environmentId, config.PlayVersion!);
    }
}
