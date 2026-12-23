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
/// 切换验收里的运维一侧：打包签名候选放进准入目录，经本机玩法目录交命令、取结果。SwitchCheck 与 SettleCheck 共用。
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
    public async FTask<JObject> Execute(string command)
    {
        var id = $"{phase}-{++m_commands:D3}";
        var path = Path.Combine(Home, "commands", id);
        File.WriteAllText(path + ".tmp", command);
        File.Move(path + ".tmp", path + ".json");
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
                throw new InvalidOperationException($"切换-20 秒内没有命令 {id} 的结果：{command}");
            await Task.Delay(20);
        }
    }

    /// <summary>打一个候选放进准入目录。module：base 为正式模块，fix 为同规则、诊断不同的实现，unrestorable 读不出存档。</summary>
    public void Admit(string name, long generation, string module, Action<GameConfig>? change = null, RSA? key = null)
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
            ["host"] = new JObject { ["client"] = new JObject { ["minVersion"] = CandidateHost } },
            ["protocol"] = new JObject { ["outer"] = "isolated" }
        });
        using var own = RSA.Create();
        own.ImportRSAPrivateKey(Convert.FromBase64String(Variable("DGAME_ACCOUNT_TOKEN_KEY")), out _);
        var signer = key ?? own;
        var bytes = Encoding.UTF8.GetBytes(payload.ToString());
        File.WriteAllText(Path.Combine(staging, CandidateManifest.FileName), new JObject
        {
            ["format"] = PatchProtocol.FORMAT, ["alg"] = PatchProtocol.ALGORITHM, ["key"] = PatchProtocol.KeyId(signer.ToXmlString(false)),
            ["payload"] = Convert.ToBase64String(bytes),
            ["signature"] = Convert.ToBase64String(signer.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        }.ToString());
        Directory.Move(staging, Path.Combine(Home, "candidates", name));
    }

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
