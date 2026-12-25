#nullable enable
using System.Text.Json;
using DGame.Patch;

namespace GameplayCandidate;

/// <summary>路由指向的一份玩法内容。<see cref="Candidate"/> 是候选目录名，为空表示随宿主程序的玩法。</summary>
public sealed record GameplayTarget(string Release, string? Candidate = null, string? ManifestSha256 = null);

/// <summary>激活指针：重启后按它装回同一版本。</summary>
public sealed record GameplayPointer(long Generation, string PlayVersion, GameplayTarget Current, GameplayTarget? Previous);

/// <summary>运维命令，字段含义见 <see cref="GameplayHome"/>。</summary>
public sealed record GameplayCommand(string Action, string Candidate = "", long Generation = 0,
    IReadOnlyList<string>? SettleReleases = null, IReadOnlyList<long>? Absent = null, string Client = "");

/// <summary>
/// 本机玩法目录（部署绑定 DGAME_GAMEPLAY_ROOT），热切换的唯一运维入口，靠目录权限保护，不监听端口：
/// <code>
/// signing.public.xml      候选验签公钥，运维放入
/// candidates/&lt;名&gt;/        准入目录，每个候选一个不可变目录，运维放入；切换后也保留
/// clients/&lt;名&gt;.json       客户端发布的签名清单（补丁的 release.json 原件），运维放入，放行时核对
/// commands/&lt;id&gt;.json     运维命令，先写成别的扩展名再改名；宿主只读
///   {"action":"activate","candidate":"&lt;名&gt;"}   激活同规则的候选，代次取它的签名清单
///   {"action":"withdraw","generation":n}       以新代次撤回到同规则的上一版本
///   {"action":"switch","candidate":"&lt;名&gt;","generation":n,"settleReleases":["&lt;发布号&gt;"],"absent":[角色]}
///                                              发起一批规则切换，先结清旧分支。当前执行的必须是候选，随程序的玩法要先补成候选并
///                                              激活；代次每批都要更高；省略 candidate 时目标是上一次
///                                              生效的切换之前的规则，即撤回；settleReleases 是有结清能力的客户端发布号，名单外按
///                                              没有能力处理、批次暂停；absent 是确认没有登录、不必等的角色，可省略
///   {"action":"release","generation":n,"client":"&lt;名&gt;"}
///                                              两端都就绪、全部结清后放行这一批：核对客户端清单，冻结、复检、切换。复检不过就取消整批
///   {"action":"cancel","generation":n}         取消这一批规则切换，放行之后不能取消
///   {"action":"status"}                        当前路由、没结束的批次及各角色进度、还停在旧规则的存档
/// state/active.json       激活指针，宿主写
/// state/results/&lt;id&gt;.json 命令结果，宿主写；已有结果的命令不再执行
/// </code>
/// </summary>
public sealed class GameplayHome
{
    // 字段缺失、多余、重复或为 null 都算损坏。
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerOptions.Strict)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    private readonly CandidateScope m_scope;
    private readonly string m_candidates;
    private readonly string m_clients;
    private readonly string m_commands;
    private readonly string m_results;
    private readonly string m_pointer;

    /// <summary>缺目录或公钥时抛 InvalidDataException。</summary>
    public GameplayHome(string root, string channel, string environment)
    {
        root = Path.GetFullPath(root);
        m_candidates = Path.Combine(root, "candidates");
        m_clients = Path.Combine(root, "clients");
        m_commands = Path.Combine(root, "commands");
        m_pointer = Path.Combine(root, "state", "active.json");
        m_results = Path.Combine(root, "state", "results");
        var key = Path.Combine(root, "signing.public.xml");
        foreach (var path in new[] { m_candidates, m_commands, Path.GetDirectoryName(m_pointer)!, key })
        {
            if (!Path.Exists(path))
                throw new InvalidDataException($"玩法目录缺 {path}");
        }
        Directory.CreateDirectory(m_results);
        m_scope = new CandidateScope(File.ReadAllText(key), channel, environment);
    }

    /// <summary>校验准入目录里的一个候选；名字不能带路径，目录不能是链接。</summary>
    public Candidate Verify(string name, long knownGeneration = 0)
    {
        if (!PatchProtocol.IsSafeName(name))
            throw new CandidateException(CandidateFailure.Content, $"候选名不合法：{name}");
        var directory = new DirectoryInfo(Path.Combine(m_candidates, name));
        if (!directory.Exists || directory.LinkTarget != null)
            throw new CandidateException(CandidateFailure.Content, $"准入目录里没有候选 {name}");
        return Candidate.Verify(directory.FullName, m_scope with { KnownGeneration = knownGeneration });
    }

    /// <summary>核对运维放入的客户端签名清单与服务端目标一致，返回客户端发布号；不一致时抛 CandidateException。</summary>
    public string MatchClient(string name, string playVersion, string outerProtocol, Version? minHost)
    {
        var path = Path.Combine(m_clients, name + ".json");
        if (!PatchProtocol.IsSafeName(name) || !File.Exists(path))
            throw new CandidateException(CandidateFailure.Content, $"没有客户端发布的签名清单 {name}");
        return Candidate.MatchClient(File.ReadAllBytes(path), m_scope.PublicKeyXml, m_scope.Channel, m_scope.Environment, playVersion, outerProtocol, minHost);
    }

    /// <summary>没有激活过时返回 null；指针损坏时抛 InvalidDataException。</summary>
    public GameplayPointer? ReadPointer()
    {
        if (!File.Exists(m_pointer))
            return null;
        var pointer = Read<GameplayPointer>(m_pointer);
        return pointer.Generation > 0 ? pointer : throw new InvalidDataException($"{m_pointer} 的代次不是正整数");
    }

    public void WritePointer(GameplayPointer pointer) => Write(m_pointer, pointer);

    /// <summary>还没有结果的命令 id，按名字排序。</summary>
    public IReadOnlyList<string> PendingCommands() => Directory.EnumerateFiles(m_commands, "*.json")
        .Select(path => Path.GetFileNameWithoutExtension(path)!)
        .Where(id => PatchProtocol.IsSafeName(id) && !File.Exists(ResultOf(id)))
        .Order(StringComparer.Ordinal).ToArray();

    /// <summary>格式不对时抛 InvalidDataException。</summary>
    public GameplayCommand ReadCommand(string id) => Read<GameplayCommand>(Path.Combine(m_commands, id + ".json"));

    public void WriteResult<T>(string id, T result) => Write(ResultOf(id), result);

    private string ResultOf(string id) => Path.Combine(m_results, id + ".json");

    private static T Read<T>(string path) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), s_json) ?? throw new JsonException("内容为 null");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"{path} 损坏：{error.Message}");
        }
    }

    // 先落盘再改名：任何时候读到的都是完整的旧文件或新文件。
    private static void Write<T>(string path, T value)
    {
        var staged = path + ".tmp";
        using (var stream = File.Create(staged))
        {
            JsonSerializer.Serialize(stream, value, s_json);
            stream.Flush(flushToDisk: true);
        }
        File.Move(staged, path, overwrite: true);
    }
}
