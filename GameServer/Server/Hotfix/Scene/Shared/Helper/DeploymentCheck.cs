using System.Reflection;
using System.Security.Cryptography;
using GameProto;
using Luban;

namespace Hotfix;

/// <summary>
/// 部署绑定：由运行环境（systemd 单元、隔离夹具）提供的服务端值，未设置为 null。
/// 签发材料只在 <see cref="DeploymentCheck.SigningKey"/> 里解析，诊断信息不含原值。
/// </summary>
public sealed record DeploymentBinding(string? EnvironmentId, string? ConfigRoot, string? PlayVersion, string? SigningKey, bool Develop)
{
    /// <summary>环境标识，须与 TbFuncParamConfig.EnvironmentId 相同。</summary>
    public const string EnvironmentVariable = "DGAME_ENVIRONMENT";
    /// <summary>本版规则的 PlayVersion，须与配置目录装配出的规则相同。</summary>
    public const string PlayVersionVariable = "DGAME_PLAY_VERSION";
    /// <summary>账号令牌签发材料：Base64 编码的 PKCS#1 RSA 私钥。</summary>
    public const string SigningKeyVariable = "DGAME_ACCOUNT_TOKEN_KEY";

    public static DeploymentBinding FromProcess(bool develop) => new(
        Environment.GetEnvironmentVariable(EnvironmentVariable),
        Environment.GetEnvironmentVariable(ConfigSystem.ConfigRootVariable),
        Environment.GetEnvironmentVariable(PlayVersionVariable),
        Environment.GetEnvironmentVariable(SigningKeyVariable),
        develop);
}

/// <summary>
/// 配置检查结果。<see cref="Problems"/> 为空才可就绪；每条写明表、行、字段或缺失文件。
/// </summary>
public sealed record DeploymentConfig(string ConfigRoot, Tables? Tables, string? PlayVersion, bool InviteOnly, IReadOnlyList<string> Problems);

/// <summary>
/// 部署就绪检查：服务端启动（<see cref="DeploymentReadiness"/>）与独立配置预检（MergeAuthority --check-deployment-config）共用。
/// 只读部署绑定指定的配置目录，出错即报，不回落到其他环境或开发目录。
/// </summary>
public static class DeploymentCheck
{
    private const int MinPort = 1;
    private const int MaxPort = 65535;
    private const int MinSigningKeyBits = 2048;

    public static DeploymentConfig CheckConfig(DeploymentBinding binding)
    {
        var problems = new List<string>();
        string root;
        if (binding.ConfigRoot == null)
        {
            root = ConfigSystem.DevelopmentConfigRoot;
        }
        else if (binding.ConfigRoot.Trim().Length == 0)
        {
            problems.Add($"{ConfigSystem.ConfigRootVariable} 为空");
            return new DeploymentConfig(binding.ConfigRoot, null, null, false, problems);
        }
        else
        {
            root = Path.GetFullPath(binding.ConfigRoot);
        }

        DeploymentConfig Fail() => new(root, null, null, false, problems);
        if (!Directory.Exists(root))
        {
            problems.Add($"配置目录不存在：{root}");
            return Fail();
        }

        foreach (var file in Tables.DataFiles)
        {
            var path = Path.Combine(root, file + ".bytes");
            if (!File.Exists(path))
            {
                problems.Add($"缺少配置文件：{path}");
            }
        }

        if (problems.Count > 0)
        {
            return Fail();
        }

        var load = ConfigSystem.CreateLoader(root);
        var reading = string.Empty;
        ByteBuf Load(string file)
        {
            reading = file;
            return load(file);
        }

        Tables tables;
        try
        {
            // 区服表先逐行读出：生成的表在重复 ID 时只抛字典异常，这里报出行号，重复时不再装配。
            if (!CheckServers(Load, problems))
            {
                return Fail();
            }

            tables = new Tables(Load);
            foreach (var table in typeof(Tables).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                table.GetValue(tables);
            }
        }
        catch (Exception error)
        {
            var cause = error is TargetInvocationException { InnerException: { } inner } ? inner : error;
            problems.Add($"读取 {reading}.bytes 失败（{cause.GetType().Name}：{cause.Message}），配置与本版代码不是同一批导出");
            return Fail();
        }

        var param = tables.TbFuncParamConfig.Data;
        if (string.IsNullOrWhiteSpace(param.EnvironmentId))
        {
            problems.Add("TbFuncParamConfig.EnvironmentId 为空");
        }

        if (string.IsNullOrWhiteSpace(param.AuthenticationAddress))
        {
            problems.Add("TbFuncParamConfig.AuthenticationAddress 为空");
        }

        if (param.AuthenticationPort is < MinPort or > MaxPort)
        {
            problems.Add($"TbFuncParamConfig.AuthenticationPort {param.AuthenticationPort} 不在 {MinPort}–{MaxPort}");
        }

        string? playVersion = null;
        try
        {
            playVersion = MergeRuleTables.Load(tables).PlayVersion;
        }
        catch (Exception error)
        {
            problems.Add($"二合规则装配失败：{error.Message}");
        }

        CheckBinding(binding.EnvironmentId, DeploymentBinding.EnvironmentVariable, param.EnvironmentId,
            "环境不符", "TbFuncParamConfig.EnvironmentId", problems);
        if (playVersion != null)
        {
            CheckBinding(binding.PlayVersion, DeploymentBinding.PlayVersionVariable, playVersion,
                "版本不符", $"{root} 装配出的 PlayVersion", problems);
        }

        if (param.InviteOnly)
        {
            foreach (var (value, name) in new[]
                     {
                         (binding.EnvironmentId, DeploymentBinding.EnvironmentVariable),
                         (binding.ConfigRoot, ConfigSystem.ConfigRootVariable),
                         (binding.PlayVersion, DeploymentBinding.PlayVersionVariable)
                     })
            {
                if (value == null)
                {
                    problems.Add($"内测配置（TbFuncParamConfig.InviteOnly）须由部署绑定 {name}");
                }
            }

            if (binding.Develop)
            {
                problems.Add("内测配置（TbFuncParamConfig.InviteOnly）不能以 -m Develop 启动");
            }
        }

        return new DeploymentConfig(root, tables, playVersion, param.InviteOnly, problems);
    }

    /// <summary>
    /// 解析签发材料，返回 PKCS#1 私钥字节。返回 null 且未加问题时表示 Develop 回环可用进程内临时材料。
    /// </summary>
    public static byte[]? SigningKey(DeploymentBinding binding, bool inviteOnly, List<string> problems)
    {
        if (binding.SigningKey == null)
        {
            if (inviteOnly || !binding.Develop)
            {
                problems.Add($"缺少签发材料：部署未提供 {DeploymentBinding.SigningKeyVariable}");
            }

            return null;
        }

        try
        {
            var key = Convert.FromBase64String(binding.SigningKey.Trim());
            using var rsa = RSA.Create();
            rsa.ImportRSAPrivateKey(key, out _);
            if (rsa.KeySize >= MinSigningKeyBits)
            {
                return key;
            }

            problems.Add($"{DeploymentBinding.SigningKeyVariable} 的 RSA 私钥短于 {MinSigningKeyBits} 位");
        }
        catch (Exception error) when (error is FormatException or CryptographicException)
        {
            problems.Add($"{DeploymentBinding.SigningKeyVariable} 不是 Base64 编码的 PKCS#1 RSA 私钥");
        }

        return null;
    }

    /// <summary>逐行检查区服；返回区服 ID 是否唯一。</summary>
    private static bool CheckServers(Func<string, ByteBuf> load, List<string> problems)
    {
        var buffer = load("tbserverconfig");
        var ids = new HashSet<int>();
        var unique = true;
        int count = buffer.ReadSize();
        if (count == 0)
        {
            problems.Add("TbServerConfig 没有区服");
        }

        for (int row = 1; row <= count; row++)
        {
            var server = ServerConfig.DeserializeServerConfig(buffer);
            var at = $"TbServerConfig 第 {row} 行（ID {server.ID}）";
            if (!ids.Add(server.ID))
            {
                unique = false;
                problems.Add($"{at}：区服 ID 重复");
            }

            if (string.IsNullOrWhiteSpace(server.Address))
            {
                problems.Add($"{at}：Address 为空");
            }

            if (server.Port is < MinPort or > MaxPort)
            {
                problems.Add($"{at}：Port {server.Port} 不在 {MinPort}–{MaxPort}");
            }
        }

        return unique;
    }

    private static void CheckBinding(string? bound, string variable, string configured, string mismatch, string source,
        List<string> problems)
    {
        if (bound == null)
        {
            return;
        }

        if (bound.Trim().Length == 0)
        {
            problems.Add($"{variable} 为空");
        }
        else if (bound != configured)
        {
            problems.Add($"{mismatch}：部署 {variable}={bound}，{source}={configured}");
        }
    }
}
