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
    private static readonly Lazy<(byte[] SigningKey, IMergePlay Play)> s_ready = new(Check, LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Ensure() => _ = s_ready.Value;

    /// <summary>账号令牌签发材料（PKCS#1 RSA 私钥），供 AccountJwtComponent 各自导入。</summary>
    public static byte[] SigningKey => s_ready.Value.SigningKey;

    /// <summary>就绪检查装载的二合玩法版本：随程序输出的模块加部署绑定的配置目录。一次请求只取一次、用到底。</summary>
    public static IMergePlay Play => s_ready.Value.Play;

    private static (byte[] SigningKey, IMergePlay Play) Check()
    {
        IMergePlay? play = null;
        var binding = DeploymentBinding.FromProcess(Host.CommandLineOptions.RuntimeMode == DeploymentBinding.DevelopRuntimeMode);
        var config = DeploymentCheck.CheckConfig(binding, root => (play = MergePlayLoader.Load(MergePlayLoader.BundledRoot, root)).PlayVersion);
        var problems = config.Problems.ToList();
        if (config.Tables != null)
        {
            // 区服与部署一致：本进程加载的 Fantasy 配置里，每个区服都要有对应的 Gate Scene。
            var gates = Config.Server.GetSceneBySceneType("Gate").Select(scene => (int)scene.Id).ToHashSet();
            DeploymentCheck.CheckZones(config.Tables, gates, "Fantasy 配置", problems);
        }

        problems.AddRange(MergeVersionPolicy.Deployed.Problems);
        var key = DeploymentCheck.SigningKey(binding, config.InviteOnly, problems);
        if (problems.Count > 0 || play == null)
        {
            throw new InvalidOperationException($"部署未就绪（配置目录 {config.ConfigRoot}）：{Environment.NewLine}" +
                                                string.Join(Environment.NewLine, problems));
        }

        Log.Info($"部署就绪：环境 {config.Tables!.TbFuncParamConfig.Data.EnvironmentId}，配置目录 {config.ConfigRoot}，" +
                 $"玩法模块 {MergePlayLoader.BundledRoot}（{play.GetType().Module.ModuleVersionId:N}），规则 {config.PlayVersion}，内测 {config.InviteOnly}");
        if (key != null)
        {
            return (key, play);
        }

        // Develop 回环一个系统进程跑全部 Scene，进程内临时材料足以让 Authentication 签发、Gate 校验。
        Log.Warning($"未提供 {DeploymentBinding.SigningKeyVariable}：Develop 回环使用进程内临时签发材料，重启后旧令牌失效");
        using var rsa = RSA.Create(2048);
        return (rsa.ExportRSAPrivateKey(), play);
    }
}
