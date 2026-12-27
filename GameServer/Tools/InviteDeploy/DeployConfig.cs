extern alias client;
using GameLogic;
using Gameplay;
using GameProto;
using Hotfix;
using ClientFuncParam = client::GameProto.FuncParamConfig;
using ClientByteBuf = client::Luban.ByteBuf;

/// <summary>
/// 内测部署配置：输入是 Luban 内测变体导出（<c>--variant default=invite</c>，业务开关与环境标识来自 GameConfig 源表），
/// 部署期只注入 <see cref="DeploymentCheck.InjectableFields"/> 里的入口地址与端口，端口与区服取自部署拓扑，
/// 写出后由 <see cref="DeploymentCheck"/> 按白名单与同批导出比对。输出不含入口地址。
/// </summary>
static class DeployConfig
{
    public const string ServerUsage = "用法：InviteDeploy server-config <输出目录> <服务端 Luban 内测导出目录> <环境标识> <入口地址> <Fantasy.jsonc>";
    public const string ClientUsage = "用法：InviteDeploy client-config <输出 tbfuncparamconfig.bytes> <客户端 Luban 内测导出目录> " +
                                      "<已提交的客户端 Binary 目录> <环境标识> <入口地址> <Fantasy.jsonc>";
    public const string CheckUsage = "用法：InviteDeploy check --root <Binary 目录> --environment <环境标识> --play-version <PlayVersion> " +
                                     "[--fantasy <Fantasy.jsonc>] [--exported <同批 Luban 导出目录>]";
    public const string PlayVersionUsage = "用法：InviteDeploy play-version <服务端 Binary 目录>（补丁清单记录规则版本，见 Publish-AndroidPatch.ps1）";

    private const string ParamFile = "tbfuncparamconfig";
    private const string ServerFile = "tbserverconfig";

    /// <summary>服务端部署配置目录：复制导出，注入认证入口与拓扑里各 Gate 的入口，只保留拓扑里的区服，再做部署检查。</summary>
    public static int Server(string[] args)
    {
        if (args is not [var target, var exported, var environment, var address, var fantasy])
        {
            Console.Error.WriteLine(ServerUsage);
            return 2;
        }

        var topology = Topology.Read(fantasy);
        var load = ConfigSystem.CreateLoader(exported);
        var param = new TbFuncParamConfig(load(ParamFile)).Data;
        if (!param.InviteOnly)
        {
            Console.WriteLine($"FAIL {exported} 不是内测变体导出（TbFuncParamConfig.InviteOnly=false），导表须带 --variant default=invite");
            return 1;
        }

        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(target, "*.bytes"))
            File.Delete(file);
        foreach (var file in Directory.EnumerateFiles(exported, "*.bytes"))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        param.AuthenticationAddress = address;
        param.AuthenticationPort = topology.AuthenticationPort;
        File.WriteAllBytes(Path.Combine(target, ParamFile + ".bytes"), LubanRowWriter.One(param, FuncParamConfig.DeserializeFuncParamConfig));
        var gates = topology.Gates;
        var servers = new TbServerConfig(load(ServerFile)).dataList.Where(server => gates.ContainsKey(server.ID)).ToList();
        foreach (var server in servers)
        {
            server.Address = address;
            server.Port = gates[server.ID];
        }

        File.WriteAllBytes(Path.Combine(target, ServerFile + ".bytes"), LubanRowWriter.Map(servers, ServerConfig.DeserializeServerConfig));
        var version = PlayVersionOf(target);
        return Check(["--root", target, "--environment", environment, "--play-version", version, "--fantasy", fantasy, "--exported", exported]);
    }

    /// <summary>
    /// 客户端内测包的功能参数表：内测导出与已提交的客户端 Binary 除功能参数表外逐字节相同（同一批源表），
    /// 环境与内测开关来自导出，只注入认证地址与拓扑里的认证端口。
    /// </summary>
    public static int Client(string[] args)
    {
        if (args is not [var output, var exported, var committed, var environment, var address, var fantasy])
        {
            Console.Error.WriteLine(ClientUsage);
            return 2;
        }

        var problems = new List<string>();
        var exportedFiles = Directory.EnumerateFiles(exported, "*.bytes").Select(Path.GetFileName).ToHashSet();
        var committedFiles = Directory.EnumerateFiles(committed, "*.bytes").Select(Path.GetFileName).ToHashSet();
        foreach (var file in exportedFiles.Union(committedFiles).Order())
        {
            if (!exportedFiles.Contains(file) || !committedFiles.Contains(file))
                problems.Add($"{file} 只在{(exportedFiles.Contains(file) ? "内测导出" : "已提交的客户端 Binary")}里");
            else if (file != ParamFile + ".bytes" && !File.ReadAllBytes(Path.Combine(exported, file!)).AsSpan()
                         .SequenceEqual(File.ReadAllBytes(Path.Combine(committed, file!))))
                problems.Add($"{file} 与已提交的客户端 Binary 不同：本提交的客户端产物与源表不是同一批导出");
        }

        var row = Read(File.ReadAllBytes(Path.Combine(exported, ParamFile + ".bytes")));
        if (!row.InviteOnly || row.EnvironmentId != environment)
            problems.Add($"内测导出的 TbFuncParamConfig 为环境 {row.EnvironmentId}、InviteOnly={row.InviteOnly}，应为 {environment}、True（导表须带 --variant default=invite）");
        if (problems.Count == 0)
        {
            var injected = row.DeepCopy();
            injected.AuthenticationAddress = address;
            injected.AuthenticationPort = Topology.Read(fantasy).AuthenticationPort;
            var bytes = LubanRowWriter.OneFromBytes(injected, Read);
            DeploymentCheck.CheckInjected(nameof(TbFuncParamConfig), "", row, Read(bytes), problems);
            if (!AuthEntry.TryResolve(injected.EnvironmentId, injected.AuthenticationAddress, injected.AuthenticationPort, out _, out var error))
                problems.Add(error);
            if (problems.Count == 0)
            {
                File.WriteAllBytes(output, bytes);
                Console.WriteLine($"客户端配置：功能参数表环境标识{injected.EnvironmentId}（与补丁环境标识是两个值，可以不同），内测 {injected.InviteOnly}，认证端口 {injected.AuthenticationPort}" +
                                  "（地址已按白名单注入，不打印）；其余客户端 Binary 与本提交一致");
                return 0;
            }
        }

        foreach (var problem in problems)
            Console.WriteLine($"FAIL {problem}");
        return 1;
    }

    private static ClientFuncParam Read(byte[] bytes)
    {
        var buffer = new ClientByteBuf(bytes);
        if (buffer.ReadSize() != 1)
            throw new InvalidOperationException("客户端 tbfuncparamconfig 不是一行");
        return ClientFuncParam.DeserializeFuncParamConfig(buffer);
    }

    /// <summary>只输出一行 PlayVersion：与服务端加载同一份规则表算出。</summary>
    public static int PlayVersion(string root)
    {
        Console.WriteLine(PlayVersionOf(root));
        return 0;
    }

    public static string PlayVersionOf(string root) => MergeRuleTables.Load(root).PlayVersion;

    /// <summary>部署检查：配置就绪、区服与拓扑一致；给出同批导出时再按白名单比对。</summary>
    public static int Check(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i + 1 < args.Length && args[i].StartsWith("--", StringComparison.Ordinal); i += 2)
            options[args[i]] = args[i + 1];
        if (options.Count * 2 != args.Length || !options.ContainsKey("--root") || !options.ContainsKey("--environment") ||
            !options.ContainsKey("--play-version") || options.Keys.Except(["--root", "--environment", "--play-version", "--fantasy", "--exported"]).Any())
        {
            Console.Error.WriteLine(CheckUsage);
            return 2;
        }

        var binding = new DeploymentBinding(options["--environment"], options["--root"], options["--play-version"], null, false);
        var config = DeploymentCheck.CheckConfig(binding, PlayVersionOf);
        var problems = config.Problems.ToList();
        if (config.Tables != null && options.TryGetValue("--fantasy", out var fantasy))
            DeploymentCheck.CheckZones(config.Tables, Topology.Read(fantasy).Gates.Keys.ToList(), fantasy, problems);
        if (options.TryGetValue("--exported", out var exported))
            DeploymentCheck.CheckInjection(exported, config.ConfigRoot, problems);
        if (config.Tables != null && problems.Count == 0)
        {
            var param = config.Tables.TbFuncParamConfig.Data;
            Console.WriteLine($"配置目录 {config.ConfigRoot}，功能参数表环境标识 {param.EnvironmentId}，内测 {config.InviteOnly}，规则 {config.PlayVersion}");
            Console.WriteLine($"认证端口 {param.AuthenticationPort}；区服 {string.Join("、", config.Tables.TbServerConfig.dataList.Select(server => $"{server.ID}→{server.Port}"))}" +
                              "（入口地址由部署注入，不打印）");
            if (exported != null)
                Console.WriteLine("与同批 Luban 导出相比只有白名单字段不同：" +
                                  string.Join("；", DeploymentCheck.InjectableFields.Select(table => $"{table.Key} {string.Join("、", table.Value)}")));
            Console.WriteLine($"签发材料 {DeploymentBinding.SigningKeyVariable} 由运行环境提供，服务启动时检查");
            return 0;
        }

        foreach (var problem in problems)
            Console.WriteLine($"FAIL {problem}");
        return 1;
    }
}
