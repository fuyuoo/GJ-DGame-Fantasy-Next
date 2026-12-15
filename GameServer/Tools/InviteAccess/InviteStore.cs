using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fantasy;
using Hotfix;
using MongoDB.Bson;
using MongoDB.Driver;

/// <summary>
/// 内测邀请的开通、撤销与核验，直接读写部署的账号库和玩家库（库名与连接取自部署的 Fantasy.jsonc）。
/// 只输出账号名、账号 Id 与状态，不输出口令、哈希或连接串。MergeAuthority 的邀请验收链接同一份源码。
/// </summary>
public sealed class InviteStore
{
    /// <summary>Fantasy 实体文档：集合名是类型短名，_t 是类型完整名（见 fantasy database.md 第 3 节）。</summary>
    private const string AccountCollection = "Account";
    private const string AccountType = "Fantasy.Account";
    private const string RevocationCollection = nameof(AccountRevocation);
    private const int MinPasswordLength = 8;

    private readonly IMongoCollection<BsonDocument> _accounts;
    private readonly IMongoCollection<AccountRevocation> _authRevocations;
    private readonly IMongoCollection<AccountRevocation> _gameRevocations;

    public InviteStore(IMongoDatabase auth, IMongoDatabase game)
    {
        _accounts = auth.GetCollection<BsonDocument>(AccountCollection);
        _authRevocations = auth.GetCollection<AccountRevocation>(RevocationCollection);
        _gameRevocations = game.GetCollection<AccountRevocation>(RevocationCollection);
    }

    /// <summary>按部署的 Fantasy.jsonc 连接：账号库取 Authentication 所在 World 的默认库，玩家库取 Game 所在 World 的默认库。</summary>
    public static InviteStore FromFantasyConfig(string path)
    {
        var (auth, game) = OpenDatabases(path);
        return new InviteStore(auth, game);
    }

    public static (IMongoDatabase Auth, IMongoDatabase Game) OpenDatabases(string path)
    {
        if (!File.Exists(path))
            throw new InviteException($"部署配置不存在：{path}");
        using var document = JsonDocument.Parse(File.ReadAllText(path),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = document.RootElement;
        return (Database(root, "Authentication"), Database(root, "Game"));
    }

    private static IMongoDatabase Database(JsonElement root, string sceneType)
    {
        var worldId = root.GetProperty("machines").EnumerateArray()
            .SelectMany(machine => machine.GetProperty("processes").EnumerateArray())
            .SelectMany(process => process.GetProperty("scenes").EnumerateArray())
            .Where(scene => scene.GetProperty("type").GetString() == sceneType)
            .Select(scene => scene.GetProperty("world").GetInt32())
            .Distinct().ToList();
        if (worldId.Count != 1)
            throw new InviteException($"部署配置应有且仅有一个 World 承载 {sceneType}，实际 {worldId.Count} 个");
        var world = root.GetProperty("worlds").EnumerateArray().First(item => item.GetProperty("id").GetInt32() == worldId[0]);
        var databases = world.GetProperty("databases").EnumerateArray().ToList();
        var database = databases.FirstOrDefault(item => item.TryGetProperty("default", out var flag) && flag.GetBoolean());
        if (database.ValueKind == JsonValueKind.Undefined)
            database = databases.FirstOrDefault();
        if (database.ValueKind == JsonValueKind.Undefined)
            throw new InviteException($"World {worldId[0]} 没有数据库");
        var name = database.GetProperty("name").GetString()!;
        // 连接串写成 ${环境变量名}，与服务端同样从运行环境取值；诊断只报变量名。
        var connection = Regex.Replace(database.GetProperty("connection").GetString() ?? "", @"\$\{([^}]+)\}", match =>
            Environment.GetEnvironmentVariable(match.Groups[1].Value) is { Length: > 0 } value
                ? value
                : throw new InviteException($"缺少环境变量 {match.Groups[1].Value}（World {worldId[0]} 的 {name} 连接串）"));
        if (connection.Length == 0)
            throw new InviteException($"World {worldId[0]} 的 {name} 没有连接串");
        return new MongoClient(connection).GetDatabase(name);
    }

    /// <summary>随机口令的字节数（Base64 后 24 位）。</summary>
    private const int GeneratedPasswordBytes = 18;
    public const int GeneratedPasswordLength = GeneratedPasswordBytes / 3 * 4;
    /// <summary>开通时把生成的口令单独输出一行，由调用方（Deploy-Invite）取走保存，不显示。</summary>
    public const string PasswordLinePrefix = "受邀口令 ";

    /// <summary>
    /// 开通受邀账号：口令只由本工具随机生成（测试账号不让测试者自设），按独立盐哈希保存。返回账号 Id 与生成的口令。
    /// </summary>
    public async Task<(long Id, string Password)> Add(string username)
    {
        // 只取字母数字：Base64 的 + / 换成固定字母，便于在终端与输入框里转录。
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(GeneratedPasswordBytes)).Replace('+', 'A').Replace('/', 'B');
        return (await Insert(username, password, invited: true), password);
    }

    /// <summary>写入账号文档。只给 <see cref="Add"/> 与验收（构造未受邀账号）使用，不对外接受自设口令。</summary>
    internal async Task<long> Insert(string username, string password, bool invited)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Trim() != username)
            throw new InviteException("账号名为空或首尾有空白");
        if (password.Length < MinPasswordLength)
            throw new InviteException($"口令至少 {MinPasswordLength} 位");
        if (await FindAccount(username) != null)
            throw new InviteException($"账号已存在：{username}");

        long id;
        do
        {
            id = RandomNumberGenerator.GetInt32(1, int.MaxValue) * (long)int.MaxValue + RandomNumberGenerator.GetInt32(int.MaxValue);
        } while (await _accounts.Find(IdFilter(id)).AnyAsync());

        await _accounts.InsertOneAsync(new BsonDocument
        {
            { "_id", id },
            { "_t", AccountType },
            { "Username", username },
            { "PasswordHash", PasswordHash.Create(password) },
            { "Invited", invited },
            { "CreateTime", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
            { "LastLoginTime", 0L },
            { "RecentServerList", new BsonArray() }
        });
        return id;
    }

    /// <summary>核验：账号 Id、是否受邀、撤销与确认时间（Unix 毫秒，0 为无）。不存在返回 null。</summary>
    public async Task<InviteState?> Find(string username)
    {
        var account = await FindAccount(username);
        if (account == null)
            return null;
        long id = account["_id"].AsInt64;
        var game = await _gameRevocations.Find(item => item.Id == id).FirstOrDefaultAsync();
        var auth = await _authRevocations.Find(item => item.Id == id).FirstOrDefaultAsync();
        return new InviteState(id, account.GetValue("Invited", false).AsBoolean,
            auth?.RevokedAt ?? 0, game?.RevokedAt ?? 0, game?.ConfirmedAt ?? 0);
    }

    /// <summary>
    /// 写入撤销：先写玩家库（Gate 与 Game 立即拒绝），再写账号库（认证拒绝再登录）。已有记录时保留原撤销时间。
    /// 返回账号 Id；确认由 Game 在玩家锁内完成，见 <see cref="WaitConfirmed"/>。
    /// </summary>
    public async Task<long> Revoke(string username)
    {
        var account = await FindAccount(username) ?? throw new InviteException($"账号不存在：{username}");
        long id = account["_id"].AsInt64;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var update = Builders<AccountRevocation>.Update
            .SetOnInsert(item => item.RevokedAt, now)
            .SetOnInsert(item => item.ConfirmedAt, 0L);
        await _gameRevocations.UpdateOneAsync(item => item.Id == id, update, new UpdateOptions { IsUpsert = true });
        await _authRevocations.UpdateOneAsync(item => item.Id == id, update, new UpdateOptions { IsUpsert = true });
        return id;
    }

    /// <summary>等待 Game 确认撤销，返回确认时间；超时返回 0。</summary>
    public async Task<long> WaitConfirmed(long accountId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        do
        {
            var revocation = await _gameRevocations.Find(item => item.Id == accountId).FirstOrDefaultAsync();
            if (revocation is { ConfirmedAt: > 0 })
                return revocation.ConfirmedAt;
            await Task.Delay(100);
        } while (DateTime.UtcNow < deadline);

        return 0;
    }

    private Task<BsonDocument?> FindAccount(string username)
        => _accounts.Find(new BsonDocument("Username", username)).FirstOrDefaultAsync()!;

    private static BsonDocument IdFilter(long id) => new("_id", id);
}

public sealed record InviteState(long AccountId, bool Invited, long AuthRevokedAt, long GameRevokedAt, long ConfirmedAt);

public sealed class InviteException(string message) : Exception(message);
