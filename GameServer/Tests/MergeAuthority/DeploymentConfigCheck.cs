using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameLogic;
using GameProto;
using Hotfix;
using Luban;

/// <summary>
/// 独立配置预检，不启动 Fantasy，也不经 PlayMode 夹具的地址覆盖。
/// <list type="bullet">
/// <item>不带参数：在隔离目录里生成两组受控入口和各类错误配置，逐个场景核对服务端就绪检查、客户端认证入口解析和认证响应的区服列表。</item>
/// <item>带 --root：检查一个实际发布目录（供部署票使用），签发材料由运行环境在启动时检查。</item>
/// </list>
/// 服务端检查、客户端解析和区服列表都编译服务端与客户端的同一份源码（见 MergeAuthority.csproj）。
/// </summary>
static class DeploymentConfigCheck
{
    public const string Usage = "用法：MergeAuthority --check-deployment-config [--root <Binary 目录> --environment <环境标识> " +
                                "--play-version <PlayVersion> [--fantasy <Fantasy.jsonc>]]";

    public static int Run(string[] args) => args.Length == 0 ? SelfTest() : CheckDeployment(args);

    private static int CheckDeployment(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i + 1 < args.Length && args[i].StartsWith("--", StringComparison.Ordinal); i += 2)
            options[args[i]] = args[i + 1];
        if (options.Count * 2 != args.Length || !options.ContainsKey("--root") || !options.ContainsKey("--environment") ||
            !options.ContainsKey("--play-version") || options.Keys.Except(["--root", "--environment", "--play-version", "--fantasy"]).Any())
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var binding = new DeploymentBinding(options["--environment"], options["--root"], options["--play-version"], null, false);
        var config = DeploymentCheck.CheckConfig(binding);
        var problems = config.Problems.ToList();
        if (config.Tables != null && options.TryGetValue("--fantasy", out var fantasy))
            problems.AddRange(ZonesOutsideDeployment(config.Tables, fantasy));
        if (config.Tables != null && problems.Count == 0)
        {
            var param = config.Tables.TbFuncParamConfig.Data;
            AuthEntry.TryResolve(param.EnvironmentId, param.AuthenticationAddress, param.AuthenticationPort, out var entry, out _);
            Console.WriteLine($"配置目录 {config.ConfigRoot}，环境 {entry.EnvironmentId}，内测 {config.InviteOnly}，规则 {config.PlayVersion}");
            Console.WriteLine($"认证入口 {entry.Address}:{entry.Port}");
            foreach (var server in config.Tables.TbServerConfig.GetServerInfoList())
                Console.WriteLine($"区服 {server.ServerID} {server.Name} → Gate {server.Address}:{server.Port}");
            Console.WriteLine($"签发材料 {DeploymentBinding.SigningKeyVariable} 由运行环境提供，服务启动时检查");
            return 0;
        }

        foreach (var problem in problems)
            Console.WriteLine($"FAIL {problem}");
        return 1;
    }

    /// <summary>区服 ID 须是部署 Fantasy 配置里的 Gate Scene。</summary>
    private static IEnumerable<string> ZonesOutsideDeployment(Tables tables, string fantasyPath)
    {
        if (!File.Exists(fantasyPath))
            return [$"部署配置不存在：{fantasyPath}"];
        using var document = JsonDocument.Parse(File.ReadAllText(fantasyPath),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var gates = document.RootElement.GetProperty("machines").EnumerateArray()
            .SelectMany(machine => machine.GetProperty("processes").EnumerateArray())
            .SelectMany(process => process.GetProperty("scenes").EnumerateArray())
            .Where(scene => scene.GetProperty("type").GetString() == "Gate")
            .Select(scene => scene.GetProperty("id").GetInt32())
            .ToHashSet();
        return tables.TbServerConfig.dataList
            .Select((server, index) => (server, row: index + 1))
            .Where(item => !gates.Contains(item.server.ID))
            .Select(item => $"TbServerConfig 第 {item.row} 行（ID {item.server.ID}）：部署 {fantasyPath} 没有这个 Gate Scene");
    }

    #region 隔离场景

    private const string InviteEnvironment = "invite-check";
    private const string InviteAuthAddress = "auth.invite-check.invalid";
    private const int InviteAuthPort = 21001;
    private const string InviteGateAddress = "gate.invite-check.invalid";

    private static string s_source = "";
    private static string s_work = "";
    private static string s_signingKey = "";
    private static string s_loopbackVersion = "";

    private static int SelfTest()
    {
        s_source = ConfigSystem.DevelopmentConfigRoot;
        var repository = Path.GetFullPath(Path.Combine(s_source, "../../.."));
        s_work = Path.Combine(repository, ".agents", "runs", "deployment-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(s_work);
        // 隔离用的临时签发材料，不是任何环境的真实值，也不打印。
        using (var rsa = RSA.Create(2048))
            s_signingKey = Convert.ToBase64String(rsa.ExportRSAPrivateKey());
        Console.WriteLine($"隔离目录 {s_work}");

        var cases = new (string Name, Action Run)[]
        {
            ("TwoEntrySets", TwoEntrySets),
            ("DevelopmentConventionStillLoads", DevelopmentConventionStillLoads),
            ("IllegalPort", IllegalPort),
            ("DuplicateZone", DuplicateZone),
            ("EmptyEntry", EmptyEntry),
            ("MissingRoot", MissingRoot),
            ("MissingTable", MissingTable),
            ("WrongVersion", WrongVersion),
            ("WrongEnvironment", WrongEnvironment),
            ("EmptyEnvironment", EmptyEnvironment),
            ("InviteNeedsDeploymentBinding", InviteNeedsDeploymentBinding),
            ("MissingSigningMaterial", MissingSigningMaterial),
            ("ZonesMatchDeployment", ZonesMatchDeployment),
            ("ClientArtifactsCarryNoServerMaterial", ClientArtifactsCarryNoServerMaterial),
        };
        int failed = 0;
        foreach (var (name, run) in cases)
        {
            try
            {
                run();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception error)
            {
                failed++;
                Console.WriteLine($"FAIL {name}: {error.Message}");
            }
        }

        Console.WriteLine($"{cases.Length - failed} passed, {failed} failed");
        if (failed == 0)
            Directory.Delete(s_work, true);
        return failed == 0 ? 0 : 1;
    }

    /// <summary>两组受控入口各在自己的版本目录：服务端就绪、客户端解析出各自的认证入口、认证响应下发各自的区服与 Gate，PlayVersion 不变。</summary>
    private static void TwoEntrySets()
    {
        var loopback = Root("loopback");
        var invite = InviteRoot("invite");
        var a = Ready(new DeploymentBinding("loopback", loopback, LoopbackVersion(), s_signingKey, false));
        var b = Ready(new DeploymentBinding(InviteEnvironment, invite, LoopbackVersion(), s_signingKey, false));

        var source = Rows(s_source);
        ExpectEntry(a, "loopback", source.Param.AuthenticationAddress, source.Param.AuthenticationPort, inviteOnly: false);
        ExpectEntry(b, InviteEnvironment, InviteAuthAddress, InviteAuthPort, inviteOnly: true);
        ExpectServers(a, source.Servers.Select(server => (server.ID, server.Address, server.Port)));
        ExpectServers(b, source.Servers.Select(server => (server.ID, InviteGateAddress, server.Port + 1000)));
        Require(a.PlayVersion == b.PlayVersion && a.PlayVersion == LoopbackVersion(),
            $"只改入口不改 PlayVersion：{a.PlayVersion} / {b.PlayVersion}");
    }

    /// <summary>未绑定配置目录时仍按开发约定读 GameServer/Configs/Binary；Develop 回环缺签发材料可用临时材料，Release 不行。</summary>
    private static void DevelopmentConventionStillLoads()
    {
        var develop = new DeploymentBinding(null, null, null, null, true);
        var config = Ready(develop);
        Require(config.ConfigRoot == s_source, $"开发约定目录 {config.ConfigRoot}");
        var problems = new List<string>();
        Require(DeploymentCheck.SigningKey(develop, config.InviteOnly, problems) == null && problems.Count == 0,
            "Develop 回环缺签发材料时可用进程内临时材料");
        DeploymentCheck.SigningKey(develop with { Develop = false }, config.InviteOnly, problems);
        Expect(problems, $"缺少签发材料：部署未提供 {DeploymentBinding.SigningKeyVariable}");
    }

    private static void IllegalPort()
    {
        var root = Root("illegal-port", param => param.AuthenticationPort = 0, servers =>
        {
            servers[0].Port = 65536;
            return servers;
        });
        var problems = Problems(new DeploymentBinding("loopback", root, null, null, false));
        Expect(problems, "TbFuncParamConfig.AuthenticationPort 0 不在 1–65535");
        Expect(problems, $"TbServerConfig 第 1 行（ID {Rows(s_source).Servers[0].ID}）：Port 65536 不在 1–65535");
        RequireClientRejects(0, "127.0.0.1", "TbFuncParamConfig.AuthenticationPort 0 不在 1–65535");
        RequireClientRejects(65536, "127.0.0.1", "TbFuncParamConfig.AuthenticationPort 65536 不在 1–65535");
    }

    private static void DuplicateZone()
    {
        var first = Rows(s_source).Servers[0];
        var root = Root("duplicate-zone", null, servers =>
        {
            servers[1].ID = first.ID;
            return servers;
        });
        var config = DeploymentCheck.CheckConfig(new DeploymentBinding("loopback", root, null, null, false));
        Expect(config.Problems, $"TbServerConfig 第 2 行（ID {first.ID}）：区服 ID 重复");
        Require(config.Tables == null, "区服重复时不装配配置");
    }

    private static void EmptyEntry()
    {
        var root = Root("empty-entry", param => param.AuthenticationAddress = "", servers =>
        {
            servers[0].Address = " ";
            return servers;
        });
        var problems = Problems(new DeploymentBinding("loopback", root, null, null, false));
        Expect(problems, "TbFuncParamConfig.AuthenticationAddress 为空");
        Expect(problems, $"TbServerConfig 第 1 行（ID {Rows(s_source).Servers[0].ID}）：Address 为空");
        RequireClientRejects(20001, "", "TbFuncParamConfig.AuthenticationAddress 为空");
    }

    /// <summary>配置目录缺失时报出目录；进程加载同样直接失败，不回落到开发目录。</summary>
    private static void MissingRoot()
    {
        var missing = Path.Combine(s_work, "no-such-version");
        var config = DeploymentCheck.CheckConfig(new DeploymentBinding("loopback", missing, null, null, false));
        Expect(config.Problems, $"配置目录不存在：{missing}");
        Expect(DeploymentCheck.CheckConfig(new DeploymentBinding("loopback", "", null, null, false)).Problems,
            $"{ConfigSystem.ConfigRootVariable} 为空");

        var previous = Environment.GetEnvironmentVariable(ConfigSystem.ConfigRootVariable);
        try
        {
            Environment.SetEnvironmentVariable(ConfigSystem.ConfigRootVariable, missing);
            try
            {
                ConfigSystem.ResolveConfigRoot();
                throw new InvalidOperationException("绑定的配置目录不存在时进程加载回落到了其他目录");
            }
            catch (DirectoryNotFoundException error)
            {
                Require(error.Message.Contains(missing), $"进程加载报出缺失目录：{error.Message}");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConfigSystem.ConfigRootVariable, previous);
        }
    }

    private static void MissingTable()
    {
        var root = Root("missing-table");
        File.Delete(Path.Combine(root, "tbmergeorderconfig.bytes"));
        var config = DeploymentCheck.CheckConfig(new DeploymentBinding("loopback", root, null, null, false));
        Expect(config.Problems, $"缺少配置文件：{Path.Combine(root, "tbmergeorderconfig.bytes")}");
        Require(config.Tables == null, "缺表时不装配配置");
        try
        {
            ConfigSystem.CreateLoader(root)("tbmergeorderconfig");
            throw new InvalidOperationException("缺表时加载器没有报错");
        }
        catch (FileNotFoundException error)
        {
            Require(error.Message.Contains("tbmergeorderconfig.bytes"), $"加载器报出缺失文件：{error.Message}");
        }
    }

    /// <summary>部署声明的版本与目录里的规则不符，或 Binary 不是本版代码的同批导出。</summary>
    private static void WrongVersion()
    {
        var problems = Problems(new DeploymentBinding("loopback", Root("wrong-version"), "merge-old", null, false));
        Expect(problems, $"版本不符：部署 {DeploymentBinding.PlayVersionVariable}=merge-old");

        var root = Root("wrong-batch");
        var path = Path.Combine(root, "tbfuncparamconfig.bytes");
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
        Expect(Problems(new DeploymentBinding("loopback", root, null, null, false)), "读取 tbfuncparamconfig.bytes 失败");
    }

    private static void WrongEnvironment()
    {
        var problems = Problems(new DeploymentBinding("loopback", InviteRoot("wrong-environment"), LoopbackVersion(), s_signingKey, false));
        Expect(problems, $"环境不符：部署 {DeploymentBinding.EnvironmentVariable}=loopback，TbFuncParamConfig.EnvironmentId={InviteEnvironment}");
    }

    private static void EmptyEnvironment()
    {
        var root = Root("empty-environment", param => param.EnvironmentId = "");
        Expect(Problems(new DeploymentBinding(null, root, null, null, true)), "TbFuncParamConfig.EnvironmentId 为空");
        Expect(Problems(new DeploymentBinding(" ", Root("empty-binding"), null, null, true)), $"{DeploymentBinding.EnvironmentVariable} 为空");
        RequireClientRejects(20001, "127.0.0.1", "TbFuncParamConfig.EnvironmentId 为空", environment: "");
    }

    /// <summary>内测配置必须由部署显式绑定环境、目录和版本，不能以 Develop 启动。</summary>
    private static void InviteNeedsDeploymentBinding()
    {
        var root = InviteRoot("invite-unbound");
        var problems = Problems(new DeploymentBinding(null, root, null, s_signingKey, true));
        Expect(problems, $"须由部署绑定 {DeploymentBinding.EnvironmentVariable}");
        Expect(problems, $"须由部署绑定 {DeploymentBinding.PlayVersionVariable}");
        Expect(problems, "不能以 -m Develop 启动");
        var develop = Problems(new DeploymentBinding(null, null, null, null, true));
        Require(develop.Count == 0, "回环配置不受内测绑定约束");
    }

    /// <summary>内测缺签发材料不得就绪；材料无法解析时诊断只写变量名，不含原值（用非秘密的合成标记核对）。</summary>
    private static void MissingSigningMaterial()
    {
        var binding = new DeploymentBinding(InviteEnvironment, InviteRoot("invite-no-key"), LoopbackVersion(), null, false);
        var config = DeploymentCheck.CheckConfig(binding);
        Require(config.Problems.Count == 0 && config.InviteOnly, string.Join("；", config.Problems));
        var problems = new List<string>();
        Require(DeploymentCheck.SigningKey(binding, true, problems) == null, "缺材料时没有签发材料");
        Expect(problems, $"缺少签发材料：部署未提供 {DeploymentBinding.SigningKeyVariable}");

        const string marker = "dgame-synthetic-marker-284";
        problems.Clear();
        DeploymentCheck.SigningKey(binding with { SigningKey = marker }, true, problems);
        Expect(problems, $"{DeploymentBinding.SigningKeyVariable} 不是 Base64 编码的 PKCS#1 RSA 私钥");
        Require(problems.All(problem => !problem.Contains(marker)), "诊断信息不含签发材料原值");
    }

    private static void ZonesMatchDeployment()
    {
        var fantasy = Path.GetFullPath(Path.Combine(s_source, "../../Server/Main/Fantasy.jsonc"));
        var config = Ready(new DeploymentBinding("loopback", Root("zones"), null, s_signingKey, false));
        Require(!ZonesOutsideDeployment(config.Tables!, fantasy).Any(), "区服 ID 都是部署里的 Gate Scene");

        var root = Root("zones-outside", null, servers =>
        {
            servers[0].ID = 1999;
            return servers;
        });
        config = Ready(new DeploymentBinding("loopback", root, null, s_signingKey, false));
        Expect(ZonesOutsideDeployment(config.Tables!, fantasy).ToList(), "TbServerConfig 第 1 行（ID 1999）：部署");
    }

    /// <summary>客户端生成代码、Binary 和 JSON 不含签发材料字段或 RSA 密钥；服务端产物也不再携带密钥。</summary>
    private static void ClientArtifactsCarryNoServerMaterial()
    {
        var repository = Path.GetFullPath(Path.Combine(s_source, "../../.."));
        string[] clientOutputs =
        [
            "GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig",
            "GameUnity/Assets/BundleAssets/Configs/Binary",
            "GameUnity/Configs/Json"
        ];
        string[] serverOutputs = ["GameServer/Configs/Binary", "GameServer/Configs/Json"];
        // 签发相关字段名，以及 PKCS#1 / SPKI RSA 密钥 DER 的 Base64 开头。
        var clientForbidden = new Regex("AccountToken|AccountValid|PrivateKey|PublicKey|MII[A-Za-z0-9+/]{40,}");
        var keyPattern = new Regex("MII[A-Za-z0-9+/]{40,}");
        var found = new List<string>();
        void Scan(IEnumerable<string> outputs, Regex pattern)
        {
            foreach (var output in outputs)
            {
                var directory = Path.Combine(repository, output);
                Require(Directory.Exists(directory), $"产物目录不存在：{output}");
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                             .Where(file => !file.EndsWith(".meta", StringComparison.Ordinal)))
                {
                    // Binary 里的字符串是 UTF-8 原文，按 Latin1 读出逐字节匹配。
                    var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file));
                    if (pattern.IsMatch(text))
                        found.Add(Path.GetRelativePath(repository, file));
                }
            }
        }

        Scan(clientOutputs, clientForbidden);
        Scan(serverOutputs, keyPattern);
        Require(found.Count == 0, "产物含服务端私有材料：" + string.Join("、", found));
    }

    #endregion

    #region 夹具

    private sealed record SourceRows(FuncParamConfig Param, List<ServerConfig> Servers);

    private static SourceRows Rows(string root)
    {
        var load = ConfigSystem.CreateLoader(root);
        return new SourceRows(new TbFuncParamConfig(load("tbfuncparamconfig")).Data,
            new TbServerConfig(load("tbserverconfig")).dataList);
    }

    /// <summary>复制本批导出到隔离版本目录，按需改功能参数表和区服表。</summary>
    private static string Root(string name, Action<FuncParamConfig>? param = null,
        Func<List<ServerConfig>, List<ServerConfig>>? servers = null)
    {
        var root = Path.Combine(s_work, name);
        Directory.CreateDirectory(root);
        foreach (var file in Directory.EnumerateFiles(s_source, "*.bytes"))
            File.Copy(file, Path.Combine(root, Path.GetFileName(file)));
        var rows = Rows(s_source);
        if (param != null)
        {
            param(rows.Param);
            File.WriteAllBytes(Path.Combine(root, "tbfuncparamconfig.bytes"),
                LubanRowWriter.One(rows.Param, FuncParamConfig.DeserializeFuncParamConfig));
        }

        if (servers != null)
        {
            File.WriteAllBytes(Path.Combine(root, "tbserverconfig.bytes"),
                LubanRowWriter.Map(servers(rows.Servers), ServerConfig.DeserializeServerConfig));
        }

        return root;
    }

    /// <summary>受控的内测入口组：独立环境标识、合成的认证与 Gate 地址，端口与回环错开。</summary>
    private static string InviteRoot(string name) => Root(name, param =>
    {
        param.EnvironmentId = InviteEnvironment;
        param.InviteOnly = true;
        param.AuthenticationAddress = InviteAuthAddress;
        param.AuthenticationPort = InviteAuthPort;
    }, servers =>
    {
        foreach (var server in servers)
        {
            server.Address = InviteGateAddress;
            server.Port += 1000;
        }

        return servers;
    });

    private static string LoopbackVersion()
    {
        if (s_loopbackVersion.Length == 0)
            s_loopbackVersion = Ready(new DeploymentBinding(null, null, null, null, true)).PlayVersion!;
        return s_loopbackVersion;
    }

    private static DeploymentConfig Ready(DeploymentBinding binding)
    {
        var config = DeploymentCheck.CheckConfig(binding);
        var problems = config.Problems.ToList();
        DeploymentCheck.SigningKey(binding, config.InviteOnly, problems);
        Require(problems.Count == 0 && config.Tables != null, "应就绪：" + string.Join("；", problems));
        return config;
    }

    private static List<string> Problems(DeploymentBinding binding)
    {
        var config = DeploymentCheck.CheckConfig(binding);
        var problems = config.Problems.ToList();
        DeploymentCheck.SigningKey(binding, config.InviteOnly, problems);
        return problems;
    }

    /// <summary>客户端用本批导出的功能参数表解析认证入口。</summary>
    private static void ExpectEntry(DeploymentConfig config, string environment, string address, int port, bool inviteOnly)
    {
        var param = config.Tables!.TbFuncParamConfig.Data;
        Require(AuthEntry.TryResolve(param.EnvironmentId, param.AuthenticationAddress, param.AuthenticationPort, out var entry, out var error),
            $"客户端解析认证入口：{error}");
        Require(entry.EnvironmentId == environment && entry.Address == address && entry.Port == port && param.InviteOnly == inviteOnly,
            $"{config.ConfigRoot} 的认证入口 {entry.EnvironmentId} {entry.Address}:{entry.Port} 内测 {param.InviteOnly}，" +
            $"应为 {environment} {address}:{port} 内测 {inviteOnly}");
    }

    /// <summary>认证响应下发的区服列表（与 C2A_LoginRequestHandler 同一段转换）。</summary>
    private static void ExpectServers(DeploymentConfig config, IEnumerable<(int Id, string Address, int Port)> expected)
    {
        var actual = config.Tables!.TbServerConfig.GetServerInfoList().Select(server => (server.ServerID, server.Address, server.Port)).ToList();
        var wanted = expected.ToList();
        Require(actual.SequenceEqual(wanted),
            $"{config.ConfigRoot} 的区服与 Gate {string.Join(",", actual)}，应为 {string.Join(",", wanted)}");
    }

    private static void RequireClientRejects(int port, string address, string expected, string environment = "loopback")
    {
        Require(!AuthEntry.TryResolve(environment, address, port, out var entry, out var error) && error == expected && entry.Address == null,
            $"客户端应拒绝并报出 {expected}，实际 {error}");
    }

    private static void Expect(IReadOnlyCollection<string> problems, string fragment)
        => Require(problems.Any(problem => problem.Contains(fragment, StringComparison.Ordinal)),
            $"缺少诊断「{fragment}」，实际：{string.Join("；", problems)}");

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    #endregion
}
