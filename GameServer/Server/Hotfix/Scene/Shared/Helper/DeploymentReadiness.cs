using System.Security.Cryptography;
using Fantasy;

namespace Hotfix;

/// <summary>
/// 本进程的部署就绪检查，每个进程只做一次。各 Scene 的 SceneLifecycle.OnCreate 先调用 <see cref="Ensure"/>：
/// 检查不通过即抛出，整个服务器启动失败，不对外提供服务。
/// </summary>
public static class DeploymentReadiness
{
    private const string DevelopRuntimeMode = "Develop";

    private static readonly Lazy<byte[]> Checked = new(Check, LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Ensure() => _ = Checked.Value;

    /// <summary>账号令牌签发材料（PKCS#1 RSA 私钥），供 AccountJwtComponent 各自导入。</summary>
    public static byte[] SigningKey => Checked.Value;

    private static byte[] Check()
    {
        var binding = DeploymentBinding.FromProcess(Host.CommandLineOptions.RuntimeMode == DevelopRuntimeMode);
        var config = DeploymentCheck.CheckConfig(binding);
        var problems = config.Problems.ToList();
        var key = DeploymentCheck.SigningKey(binding, config.InviteOnly, problems);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"部署未就绪（配置目录 {config.ConfigRoot}）：{Environment.NewLine}" +
                                                string.Join(Environment.NewLine, problems));
        }

        Log.Info($"部署就绪：环境 {config.Tables!.TbFuncParamConfig.Data.EnvironmentId}，配置目录 {config.ConfigRoot}，" +
                 $"规则 {config.PlayVersion}，内测 {config.InviteOnly}");
        if (key != null)
        {
            return key;
        }

        // Develop 回环一个系统进程跑全部 Scene，进程内临时材料足以让 Authentication 签发、Gate 校验。
        Log.Warning($"未提供 {DeploymentBinding.SigningKeyVariable}：Develop 回环使用进程内临时签发材料，重启后旧令牌失效");
        using var rsa = RSA.Create(2048);
        return rsa.ExportRSAPrivateKey();
    }
}
