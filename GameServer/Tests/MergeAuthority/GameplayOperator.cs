using System.Security.Cryptography;
using System.Text;
using DGame.Patch;
using Fantasy.Tasks;
using GameplayCandidate;
using GameProto;
using MongoDB.Bson;
using MongoDB.Driver;
using Newtonsoft.Json.Linq;

/// <summary>
/// 切换验收里的运维一侧：打包签名候选放进准入目录，经本机玩法目录交命令、取结果。SwitchCheck、SettleCheck、ReleaseCheck 共用。
/// 验签公钥由 Run-Isolated.ps1 放进玩法目录。
/// </summary>
/// <param name="phase">命令名前缀，同一玩法目录里各阶段不重名。</param>
sealed class GameplayOperator(string phase)
{
    public const string CandidateHost = "1.3.0";
    private const string Channel = "qa-switch";

    private readonly string m_config = Variable("DGAME_CONFIG_ROOT");
    private readonly string m_repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.."));
    private int m_commands;

    public string Home { get; } = Variable("DGAME_GAMEPLAY_ROOT");
    public string Pointer => Path.Combine(Home, "state/active.json");

    public FTask<JObject> Operate(string action, string candidate = "", long generation = 0) => Execute(Command(action, candidate, generation));

    public static string Command(string action, string candidate = "", long generation = 0)
    {
        var command = new JObject { ["action"] = action };
        if (candidate.Length > 0)
            command["candidate"] = candidate;
        if (generation > 0)
            command["generation"] = generation;
        return command.ToString();
    }

    /// <summary>与运维脚本相同的做法：命令先写成别的扩展名再改名，等结果文件出现。</summary>
    public FTask<JObject> Execute(string command) => Result(Issue(command));

    /// <summary>只交命令不等结果，返回命令 id。</summary>
    public string Issue(string command)
    {
        var id = $"{phase}-{++m_commands:D3}";
        var path = Path.Combine(Home, "commands", id);
        File.WriteAllText(path + ".tmp", command);
        File.Move(path + ".tmp", path + ".json");
        return id;
    }

    /// <summary>命令文件；结果写出之前删掉它，重启后就不会再执行。</summary>
    public string CommandFile(string id) => Path.Combine(Home, "commands", id + ".json");

    public bool HasResult(string id) => File.Exists(Path.Combine(Home, "state/results", id + ".json"));

    public async FTask<JObject> Result(string id)
    {
        var result = Path.Combine(Home, "state/results", id + ".json");
        for (int waited = 0; ; waited += 20)
        {
            try
            {
                if (File.Exists(result))
                    return JObject.Parse(File.ReadAllText(result));
            }
            catch (IOException) when (waited < 20000)
            {
                // Windows 上改名刚完成的瞬间，文件可能还被占着。
            }
            if (waited > 20000)
                throw new InvalidOperationException($"切换-20 秒内没有命令 {id} 的结果");
            await Task.Delay(20);
        }
    }

    /// <summary>丢掉已写出的结果，服务会把同一条命令再执行一次，和结果文件没写成时一样。</summary>
    public FTask<JObject> Redo(string id)
    {
        File.Delete(Path.Combine(Home, "state/results", id + ".json"));
        return Result(id);
    }

    /// <summary>打一个候选放进准入目录。module：base 为正式模块，fix 为同规则、诊断不同的实现，unrestorable 读不出存档。</summary>
    /// <returns>候选的玩法版本。</returns>
    public string Admit(string name, long generation, string module, Action<GameConfig>? change = null, RSA? key = null, string minHost = CandidateHost)
    {
        var modules = Path.Combine(m_repo, "GameServer", module switch
        {
            "base" => "Server/Gameplay/bin/Debug/net10.0",
            "fix" => "Server/Gameplay/bin/test-variant/net10.0",
            _ => "Tests/GameplayUnrestorable/bin/Debug/net10.0"
        });
        var config = m_config;
        if (change != null)
        {
            config = Home + $".config-{name}";
            Directory.CreateDirectory(config);
            foreach (var file in Directory.EnumerateFiles(m_config, "*.bytes"))
                File.Copy(file, Path.Combine(config, Path.GetFileName(file)));
            var row = new TbGameConfig(ConfigSystem.CreateLoader(config)("tbgameconfig")).Data;
            change(row);
            File.WriteAllBytes(Path.Combine(config, "tbgameconfig.bytes"), LubanRowWriter.One(row, GameConfig.DeserializeGameConfig));
        }

        var staging = Home + $".staging-{name}";
        var payload = CandidatePackager.Stage(staging, modules, config, new JObject
        {
            ["channel"] = Channel,
            ["environment"] = Variable("DGAME_ENVIRONMENT"),
            ["release"] = name,
            ["generation"] = generation,
            ["commit"] = "isolated",
            ["host"] = new JObject { ["client"] = new JObject { ["minVersion"] = minHost } },
            ["protocol"] = new JObject { ["outer"] = "isolated" }
        });
        File.WriteAllText(Path.Combine(staging, CandidateManifest.FileName), Envelope(payload, key));
        Directory.Move(staging, Path.Combine(Home, "candidates", name));
        return (string)payload["rules"]!["playVersion"]!;
    }

    /// <summary>
    /// 给 Unity 联机用例备好换规则的内容：候选 unity-1 到 unity-8 规则相同、代次为 1000 的倍数（切过去再撤回后，要用代次更高的下一个），
    /// 以及放行要核对的客户端清单：unity-next 是候选的规则，unity-base 是原规则。用例自己交命令，见 OnlineMergeBoardTests.Switch。
    /// 随程序的玩法不能发起切换：原规则也打成候选 unity-base，激活命令先放好，服务一启动就执行。
    /// </summary>
    public static void PrepareUnity()
    {
        // 这时服务按开发目录约定启动，没有绑定配置目录和环境：给本进程按同一约定补上。
        var root = ConfigSystem.ResolveConfigRoot();
        Environment.SetEnvironmentVariable("DGAME_CONFIG_ROOT", root);
        Environment.SetEnvironmentVariable("DGAME_ENVIRONMENT", new TbFuncParamConfig(ConfigSystem.CreateLoader(root)("tbfuncparamconfig")).Data.EnvironmentId);
        var gameplay = new GameplayOperator("unity");
        var target = "";
        for (int index = 1; index <= 8; index++)
            target = gameplay.Admit($"unity-{index}", index * 1000, "base", row => row.EmitterStaminaCost++, minHost: "0.0.1");
        gameplay.AdmitClient("unity-next", target);
        gameplay.AdmitClient("unity-base", gameplay.Admit("unity-base", 1, "base", minHost: "0.0.1"));
        gameplay.Issue(Command("activate", "unity-base"));
    }

    /// <summary>放入一份客户端发布的签名清单，只含服务端核对的字段；change 用来改坏某一项。</summary>
    public void AdmitClient(string name, string playVersion, Action<JObject>? change = null, RSA? key = null)
    {
        var release = new JObject
        {
            ["kind"] = "release", ["channel"] = Channel, ["environment"] = Variable("DGAME_ENVIRONMENT"), ["release"] = name,
            ["host"] = new JObject { ["client"] = new JObject { ["bundleVersion"] = CandidateHost } },
            ["protocol"] = new JObject { ["outer"] = "isolated" },
            ["rules"] = new JObject { ["playVersion"] = playVersion }
        };
        change?.Invoke(release);
        Directory.CreateDirectory(Path.Combine(Home, "clients"));
        File.WriteAllText(Path.Combine(Home, "clients", name + ".json"), Envelope(release, key));
    }

    // 补丁同款签名信封，默认用本次运行的临时密钥。
    private static string Envelope(JObject payload, RSA? key)
    {
        using var own = RSA.Create();
        own.ImportRSAPrivateKey(Convert.FromBase64String(Variable("DGAME_ACCOUNT_TOKEN_KEY")), out _);
        var signer = key ?? own;
        var bytes = Encoding.UTF8.GetBytes(payload.ToString());
        return new JObject
        {
            ["format"] = PatchProtocol.FORMAT, ["alg"] = PatchProtocol.ALGORITHM, ["key"] = PatchProtocol.KeyId(signer.ToXmlString(false)),
            ["payload"] = Convert.ToBase64String(bytes),
            ["signature"] = Convert.ToBase64String(signer.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        }.ToString();
    }

    /// <summary>
    /// 这个集合跳过前 <paramref name="skip"/> 次写入，之后每次都停住 <paramref name="milliseconds"/> 毫秒再报错、不执行，直到 <see cref="Clear"/>。
    /// 停住期间杀掉 Game，就是“正要写这一次时进程中断”。
    /// </summary>
    public static FTask RefuseWrites(IMongoCollection<BsonDocument> collection, int skip, int milliseconds = 0) => Refuse(collection, skip, milliseconds, "update");

    /// <summary>这个集合每次读取都报错，直到 <see cref="Clear"/>。</summary>
    public static FTask RefuseReads(IMongoCollection<BsonDocument> collection) => Refuse(collection, 0, 0, "find", "aggregate");

    /// <summary>这个集合跳过前 <paramref name="skip"/> 次读写，之后读写都报错，直到 <see cref="Clear"/>。</summary>
    public static FTask RefuseReadsAndWrites(IMongoCollection<BsonDocument> collection, int skip) => Refuse(collection, skip, 0, "update", "find", "aggregate");

    private static async FTask Refuse(IMongoCollection<BsonDocument> collection, int skip, int milliseconds, params string[] commands)
        => await collection.Database.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", skip > 0 ? new BsonDocument("skip", skip) : "alwaysOn" },
            {
                "data", new BsonDocument
                {
                    { "failCommands", new BsonArray(commands) },
                    { "namespace", collection.CollectionNamespace.FullName },
                    { "errorCode", 2 },
                    { "blockConnection", milliseconds > 0 },
                    { "blockTimeMS", milliseconds }
                }
            }
        });

    /// <summary>这个集合的每次读取都慢 milliseconds 毫秒，直到 <see cref="Clear"/>。</summary>
    public static async FTask SlowReads(IMongoCollection<BsonDocument> collection, int milliseconds)
        => await collection.Database.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", "alwaysOn" },
            {
                "data", new BsonDocument
                {
                    { "failCommands", new BsonArray { "find" } },
                    { "namespace", collection.CollectionNamespace.FullName },
                    { "blockConnection", true },
                    { "blockTimeMS", milliseconds }
                }
            }
        });

    public static async FTask Clear(IMongoCollection<BsonDocument> collection)
        => await collection.Database.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument { { "configureFailPoint", "failCommand" }, { "mode", "off" } });

    /// <summary>下一次写存档在 MongoDB 里停住 milliseconds 毫秒再执行，只生效一次。</summary>
    public static async FTask HoldNextWrite(IMongoCollection<BsonDocument> saves, int milliseconds)
        => await saves.Database.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", new BsonDocument("times", 1) },
            {
                "data", new BsonDocument
                {
                    { "failCommands", new BsonArray { "update" } },
                    { "namespace", saves.CollectionNamespace.FullName },
                    { "blockConnection", true },
                    { "blockTimeMS", milliseconds }
                }
            }
        });

    public static string Outcome(JObject result) => (string)result["outcome"]!;

    public static (string Release, long Generation, string Diagnostic) Identity(JToken version)
        => ((string)version["release"]!, (long)version["generation"]!, (string)version["diagnostic"]!);

    public static string Variable(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"缺少环境变量 {name}");
}
