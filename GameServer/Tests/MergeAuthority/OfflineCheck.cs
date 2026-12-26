using System.Diagnostics;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;
using static SaveCheck;

/// <summary>
/// 玩家下线（#635）：断线满延迟下线时间（DelayOfflineTime）后，Gate 把玩家数据写库再移出内存。
/// 是否已移出内存用库里的签名判断：断线后改库，重登读到改过的值才是重新载入的。写库用 MongoDB 故障点停住。
/// </summary>
/// <param name="authenticate">用账号后缀登录认证服，第二个参数为是否先注册，返回进入 Gate 的请求。</param>
sealed class OfflineCheck(string gateAddress, string version, Func<string, bool, FTask<C2G_LoginRequest>> authenticate)
{
    // 停住写库的时长：要够期间完成重登，并短于延迟下线时间，让再次断线的计时在写完后才到。
    private const int HoldMilliseconds = 3000;
    // 等下一次下线写库：延迟下线时间加发现断线的余量。
    private const int WaitMilliseconds = 30000;
    // 不在配置里的功能 ID，只用来认出是谁的已开放功能。
    private const int Marker = 987654;

    public async FTask Run()
    {
        var (gate, player) = await Enter("_o", true);
        long role = (long)player.RoleID;
        var players = await Collection("PlayerData", role);

        // 延迟内重登：沿用内存里的玩家。
        await Sign(players, role, "延迟内");
        gate.Dispose();
        (gate, player) = await Enter("_o");
        Require(player.Sign != "延迟内", "延迟内重登沿用内存里的玩家，不重新读库");

        // 满延迟：写库一次后移出内存，重登读库，角色不变。
        await Leave(players, gate);
        await Sign(players, role, "已下线");
        (gate, player) = await Enter("_o");
        Require(player.Sign == "已下线" && (long)player.RoleID == role, "断线满延迟后写库并移出内存，重登从库里读回同一角色");
        await RequireOpens(gate, "完整下线后重登正常开局");

        // 写库期间重登：不移除。
        long entered = await HoldNextSave(players, HoldMilliseconds);
        gate.Dispose();
        await WaitHeld(players, entered + 1);
        (gate, _) = await Enter("_o");
        await Task.Delay(HoldMilliseconds + 500);
        await RequireOpens(gate, "写库期间重登的玩家没有被移除，写完后仍能开局");

        // 写库期间重登又断线：由重新开始的计时再下线一次。
        entered = await HoldNextSave(players, HoldMilliseconds);
        gate.Dispose();
        await WaitHeld(players, entered + 1);
        (gate, _) = await Enter("_o");
        gate.Dispose();
        await Task.Delay(HoldMilliseconds + 500);
        entered = await HoldNextSave(players, 1);
        await WaitHeld(players, entered + 1);
        Require(true, "写库期间重登又断线的玩家由重新开始的计时再次下线写库，没有漏掉");

        await Pooled(players);

        // 顶号：旧会话稍后关闭，不能让在线的玩家下线。等的时间盖过旧会话关闭加延迟下线，期间核对建角断线。
        var (replaced, _) = await Enter("_o");
        (gate, _) = await Enter("_o");
        var watch = Stopwatch.StartNew();
        await ClosedWhileEntering(players);
        await Task.Delay(Math.Max(0, 10000 - (int)watch.ElapsedMilliseconds));
        await RequireOpens(gate, "顶号后旧会话关闭，新会话的玩家没有下线");
        replaced.Dispose();
        gate.Dispose();
    }

    // 首次进入 Gate 时连接在建角期间断开：建好的玩家没有会话，也要下线，不能一直留在内存里。
    private async FTask ClosedWhileEntering(IMongoCollection<BsonDocument> players)
    {
        var request = await authenticate("_c", true);
        long entered = await Hold(players, HoldMilliseconds, "insert");
        var gate = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        gate.Send(request);
        await WaitHeld(players, entered + 1);
        gate.Dispose();
        // 等建角写完，再等到下线写库。
        await Task.Delay(HoldMilliseconds + 500);
        entered = await HoldNextSave(players, 1);
        await WaitHeld(players, entered + 1);
        await Task.Delay(500);
        var created = await players.Find(new BsonDocument()).Sort(new BsonDocument("CreateTime", -1)).FirstAsync();
        await Sign(players, created["_id"].ToInt64(), "建角断线");
        var (again, player) = await Enter("_c");
        Require((long)player.RoleID == created["_id"].ToInt64() && player.Sign == "建角断线", "建角期间断线的玩家也会下线，重登从库里读回");
        again.Dispose();
    }

    // 玩家移出内存后实体回到对象池：之后的玩家可能拿到同一批实例，不能带着别人的已开放功能。
    private async FTask Pooled(IMongoCollection<BsonDocument> players)
    {
        var (gate, player) = await Enter("_l", true);
        await Leave(players, gate);
        await players.UpdateOneAsync(new BsonDocument("_id", (long)player.RoleID),
            new BsonDocument("$push", new BsonDocument("OpenFuncList", Marker)));
        (gate, _) = await Enter("_l");
        Require((await Functions(gate)).Contains(Marker), "库里的已开放功能随重登载入");
        await Leave(players, gate);
        for (int index = 1; index <= 4; index++)
        {
            var (other, _) = await Enter("_q" + index, true);
            var functions = await Functions(other);
            Require(functions.Count > 0 && !functions.Contains(Marker), $"之后的第 {index} 个新玩家没有带着别人的已开放功能");
        }
    }

    /// <summary>断线并等到下线写库完成、玩家移出内存。</summary>
    private static async FTask Leave(IMongoCollection<BsonDocument> players, Session gate)
    {
        long entered = await HoldNextSave(players, 1);
        gate.Dispose();
        await WaitHeld(players, entered + 1);
        await Task.Delay(500);
    }

    private async FTask<(Session Gate, CSPlayerData Player)> Enter(string suffix, bool register = false)
    {
        var request = await authenticate(suffix, register);
        var gate = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        var response = await gate.Call(request);
        return response is G2C_LoginResponse { ErrorCode: 0, PlayerData: not null } login
            ? (gate, login.PlayerData)
            : throw new InvalidOperationException($"下线-进入 Gate 失败 {response.ErrorCode}");
    }

    private async FTask RequireOpens(Session gate, string check)
    {
        using var opened = await MergeRpc.Open(gate, version);
        Require(opened.Status == MergePlayStatus.Success, check);
    }

    private static async FTask<List<int>> Functions(Session gate)
    {
        using var response = await gate.Call(C2G_QueryFuncOpenListRequest.Create());
        return response is G2C_QueryFuncOpenListResponse { ErrorCode: 0 } list
            ? [.. list.OpenFuncList]
            : throw new InvalidOperationException($"下线-查询已开放功能失败 {response.ErrorCode}");
    }

    private static async FTask Sign(IMongoCollection<BsonDocument> players, long role, string sign)
        => await players.UpdateOneAsync(new BsonDocument("_id", role), new BsonDocument("$set", new BsonDocument("Sign", sign)));

    private static FTask<long> HoldNextSave(IMongoCollection<BsonDocument> players, int milliseconds)
        => Hold(players, milliseconds, "update", "findAndModify");

    /// <summary>下一条这种命令停住这么久再执行，只生效一次；返回故障点之前的命中次数。</summary>
    private static async FTask<long> Hold(IMongoCollection<BsonDocument> players, int milliseconds, params string[] commands)
    {
        var hold = await Admin(players).RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", new BsonDocument("times", 1) },
            {
                "data", new BsonDocument
                {
                    { "failCommands", new BsonArray(commands) },
                    { "namespace", players.CollectionNamespace.FullName },
                    { "blockConnection", true },
                    { "blockTimeMS", milliseconds }
                }
            }
        });
        return hold["count"].ToInt64();
    }

    /// <summary>等命令停在故障点上；超时由 MongoDB 报错。</summary>
    private static async FTask WaitHeld(IMongoCollection<BsonDocument> players, long entered)
        => await Admin(players).RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "waitForFailPoint", "failCommand" },
            { "timesEntered", entered },
            { "maxTimeMS", WaitMilliseconds }
        });

    private static IMongoDatabase Admin(IMongoCollection<BsonDocument> players) => players.Database.Client.GetDatabase("admin");

    private static void Require(bool condition, string check)
    {
        if (!condition)
            throw new InvalidOperationException($"下线-{check}");
        Console.WriteLine($"PASS 下线-{check}");
    }
}
