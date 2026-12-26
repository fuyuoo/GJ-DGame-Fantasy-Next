using System.Diagnostics;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;
using MongoDB.Bson;
using MongoDB.Driver;
using static SaveCheck;

/// <summary>
/// 玩家下线（#635）：断线满延迟下线时间（DelayOfflineTime）后，Gate 把玩家数据写库再移出内存。
/// 用库里的签名观察：玩家在内存里时把库里的签名改成 <see cref="Stale"/>，下线写库会把它盖掉；
/// 写完后再改，重登读到改过的值才是重新载入的。要停住写库或建角时用 MongoDB 故障点。
/// </summary>
/// <param name="config">功能参数配置，各处时长由它推导。</param>
/// <param name="authenticate">用账号后缀登录认证服，参数依次为后缀、是否先注册、区服在列表里的下标，返回进入 Gate 的请求。</param>
sealed class OfflineCheck(string gateAddress, string version, FuncParamConfig config, Func<string, bool, int, FTask<C2G_LoginRequest>> authenticate)
{
    // 发现断线、机器忙时的余量。
    private const int SlackMilliseconds = 25000;
    // 不在配置里的功能 ID，只用来认出是谁的已开放功能。
    private const int Marker = 987654;
    private const string Stale = "下线前的库";

    private readonly int m_delay = config.DelayOfflineTime;
    // 停住写库或建角的时长：要够期间完成重登，并短于延迟下线时间，让再次断线的计时在写完后才到。
    private readonly int m_hold = config.DelayOfflineTime * 3 / 5;
    // 写库结果可见到玩家移出内存之间外部看不到信号，留一小段；它加上停住时长仍短于延迟下线时间。
    private readonly int m_removal = config.DelayOfflineTime / 10;
    private IMongoCollection<BsonDocument> m_players = null!;

    public async FTask Run()
    {
        var (gate, player) = await Enter("_o", true);
        long role = (long)player.RoleID;
        m_players = await Collection("PlayerData", role);

        // 延迟内重登：沿用内存里的玩家。
        await Sign(role, Stale);
        gate.Dispose();
        await Task.Delay(m_delay / 2);
        Require(await SignInDatabase(role) == Stale, "断线后延迟内没有写库");
        (gate, player) = await Enter("_o");
        Require(player.Sign != Stale, "延迟内重登沿用内存里的玩家，不重新读库");

        // 满延迟：写库后移出内存，重登读库，角色不变。
        await Leave((gate, role));
        gate = await RequireReloaded("_o", role, "断线满延迟后写库并移出内存，重登从库里读回同一角色");
        await RequireOpens(gate, "完整下线后重登正常开局");

        // 写库期间重登：不移除。
        gate = await ReenterDuringSave(gate, "_o", role);
        await WaitOffline(role);
        await RequireOpens(gate, "写库期间重登的玩家没有被移除，写完后仍能开局");

        // 写库期间重登又断线：由重新开始的计时再下线一次。
        gate = await ReenterDuringSave(gate, "_o", role);
        gate.Dispose();
        await WaitOffline(role);
        await Sign(role, Stale);
        await WaitOffline(role);
        gate = await RequireReloaded("_o", role, "写库期间重登又断线的玩家由重新开始的计时再次下线，没有漏掉");
        await Leave((gate, role));

        await Pooled();

        // 顶号：旧会话稍后关闭，不能让在线的玩家下线。等的时间盖过旧会话关闭加延迟下线，期间核对登录没有绑定会话的几种情况。
        var (replaced, _) = await Enter("_o");
        (gate, _) = await Enter("_o");
        var (first, second) = await EnterTogether("_t");
        var watch = Stopwatch.StartNew();
        await ReenterAfterClosedCreation();
        await ClosedWhileCreating();
        await SecondLoginRefused();
        await Task.Delay(Math.Max(0, config.OldSessionLifeTime + m_delay + 2000 - (int)watch.ElapsedMilliseconds));
        Require(RepeatLoginHandler.Received.Contains(first) && first.IsDisposed, "两个会话同时首次登录，前一个收到重复登录通知并被关闭");
        await RequireOpens(second, "两个会话同时首次登录，后一个留在线上");
        await RequireOpens(gate, "顶号后旧会话关闭，新会话的玩家没有下线");
        replaced.Dispose();
        gate.Dispose();
        second.Dispose();
    }

    // 两个会话同时首次登录同一账号：前一个停在建角时后一个也来登录，两个都要等建角完成。
    private async FTask<(Session First, Session Second)> EnterTogether(string suffix)
    {
        var firstRequest = await authenticate(suffix, true, 0);
        var secondRequest = await authenticate(suffix, false, 0);
        long entered = await Hold("insert");
        var first = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        var firstLogin = first.Call(firstRequest);
        await WaitHeld(entered + 1);
        var second = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        var secondLogin = second.Call(secondRequest);
        using var firstResponse = await firstLogin;
        using var secondResponse = await secondLogin;
        Require(firstResponse is G2C_LoginResponse { ErrorCode: 0, PlayerData: not null } a &&
            secondResponse is G2C_LoginResponse { ErrorCode: 0, PlayerData: not null } b && a.PlayerData.RoleID == b.PlayerData.RoleID,
            "两个会话同时首次登录，进入的是同一个角色");
        return (first, second);
    }

    // 建角期间断线：建好的玩家没有会话，也要下线，不能一直留在内存里。
    private async FTask ClosedWhileCreating()
    {
        long role = await CloseWhileCreating("_c");
        await WaitOffline(role);
        (await RequireReloaded("_c", role, "建角期间断线的玩家也会下线，重登从库里读回")).Dispose();
    }

    // 建角期间断线的玩家还没刷新过已开放功能，重登会写一次库。让它撞上停住的下线写库：登录还在写库时，下线先写完，不能移除玩家。
    private async FTask ReenterAfterClosedCreation()
    {
        long role = await CloseWhileCreating("_w");
        long entered = await HoldNextSave();
        await WaitHeld(entered + 1);
        var (gate, player) = await Enter("_w");
        Require((long)player.RoleID == role && player.Sign != Stale, "下线写库期间重登且登录也要写库，沿用内存里的玩家");
        await RequireOpens(gate, "下线写库期间重登且登录也要写库，玩家没有被移除，仍能开局");
        await Leave((gate, role));
    }

    // 同一连接登录第二次：被拒，载入的另一个玩家照常下线，已绑定的玩家不受影响。
    private async FTask SecondLoginRefused()
    {
        var (gate, _) = await Enter("_z", true);
        var known = await Roles();
        using (var refused = await gate.Call(await authenticate("_z", false, 1)))
            Require(refused.ErrorCode == ErrorCode.LOGIN_ACCOUNT_ALREADY_ONLINE, "同一连接再登录另一区服被拒");
        long other = await NewRole(known);
        await Sign(other, Stale);
        await WaitOffline(other);
        (await RequireReloaded("_z", other, "同一连接被拒的登录没有把另一区服的玩家留在内存", 1)).Dispose();
        await RequireOpens(gate, "同一连接的第二次登录被拒后，原来的玩家仍能开局");
        gate.Dispose();
    }

    // 玩家移出内存后实体回到对象池：之后的玩家可能拿到同一批实例，不能带着别人的已开放功能。
    private async FTask Pooled()
    {
        var (gate, player) = await Enter("_l", true);
        long role = (long)player.RoleID;
        await Leave((gate, role));
        await m_players.UpdateOneAsync(new BsonDocument("_id", role), new BsonDocument("$push", new BsonDocument("OpenFuncList", Marker)));
        (gate, _) = await Enter("_l");
        Require((await Functions(gate)).Contains(Marker), "库里的已开放功能随重登载入");
        await Leave((gate, role));
        var others = new (Session Gate, long Role)[4];
        for (int index = 0; index < others.Length; index++)
        {
            var (other, created) = await Enter("_q" + (index + 1), true);
            others[index] = (other, (long)created.RoleID);
            var functions = await Functions(other);
            Require(functions.Count > 0 && !functions.Contains(Marker), $"之后的第 {index + 1} 个新玩家没有带着别人的已开放功能");
        }
        // 都下线完再往下走：故障点不分玩家，留在线上的会话中途掉线会占掉后面的故障点。
        await Leave(others);
    }

    /// <summary>断线并等到这些玩家都下线。</summary>
    private async FTask Leave(params (Session Gate, long Role)[] online)
    {
        foreach (var (gate, role) in online)
        {
            await Sign(role, Stale);
            gate.Dispose();
        }
        foreach (var (_, role) in online)
            await WaitOffline(role);
    }

    /// <summary>断线，下线写库停住时重登，返回新会话；此时写库还没完成。</summary>
    private async FTask<Session> ReenterDuringSave(Session gate, string suffix, long role)
    {
        await Sign(role, Stale);
        long entered = await HoldNextSave();
        gate.Dispose();
        await WaitHeld(entered + 1);
        return (await Enter(suffix)).Gate;
    }

    /// <summary>新账号首次进入 Gate，建角写库停住时断线；返回建好的角色，库里的签名已改成 <see cref="Stale"/>。</summary>
    private async FTask<long> CloseWhileCreating(string suffix)
    {
        var request = await authenticate(suffix, true, 0);
        var known = await Roles();
        long entered = await Hold("insert");
        var gate = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        gate.Send(request);
        await WaitHeld(entered + 1);
        gate.Dispose();
        long role = await NewRole(known);
        await Sign(role, Stale);
        return role;
    }

    /// <summary>改库里的签名再重登，读到改过的值说明玩家已移出内存；返回新会话。</summary>
    private async FTask<Session> RequireReloaded(string suffix, long role, string check, int zone = 0)
    {
        const string reloaded = "重新载入";
        await Sign(role, reloaded);
        var (gate, player) = await Enter(suffix, zone: zone);
        Require((long)player.RoleID == role && player.Sign == reloaded, check);
        return gate;
    }

    private async FTask<(Session Gate, CSPlayerData Player)> Enter(string suffix, bool register = false, int zone = 0)
    {
        var request = await authenticate(suffix, register, zone);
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

    private async FTask Sign(long role, string sign)
        => await m_players.UpdateOneAsync(new BsonDocument("_id", role), new BsonDocument("$set", new BsonDocument("Sign", sign)));

    private async FTask<string> SignInDatabase(long role) => (await Save(m_players, role))["Sign"].AsString;

    /// <summary>等下线写库盖掉 <see cref="Stale"/>，再留出移出内存的时间。</summary>
    private async FTask WaitOffline(long role)
    {
        await Until(async () => await SignInDatabase(role) != Stale, $"角色 {role} 没有下线写库");
        await Task.Delay(m_removal);
    }

    private async FTask<BsonArray> Roles()
        => new((await m_players.Find(new BsonDocument()).ToListAsync()).Select(player => player["_id"]));

    /// <summary>等库里出现已知角色之外的新角色。</summary>
    private async FTask<long> NewRole(BsonArray known)
    {
        var added = new BsonDocument("_id", new BsonDocument("$nin", known));
        await Until(async () => await m_players.Find(added).AnyAsync(), "没有建出新角色");
        return (await m_players.Find(added).SingleAsync())["_id"].ToInt64();
    }

    private async FTask Until(Func<Task<bool>> reached, string failure)
    {
        var watch = Stopwatch.StartNew();
        while (!await reached())
        {
            if (watch.ElapsedMilliseconds > m_delay + SlackMilliseconds)
                throw new InvalidOperationException($"下线-{failure}");
            await Task.Delay(100);
        }
    }

    private FTask<long> HoldNextSave() => Hold("update", "findAndModify");

    /// <summary>下一条这种命令停住一段时间再执行，只生效一次；返回故障点之前的命中次数。</summary>
    private async FTask<long> Hold(params string[] commands)
    {
        var hold = await Admin.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", new BsonDocument("times", 1) },
            {
                "data", new BsonDocument
                {
                    { "failCommands", new BsonArray(commands) },
                    { "namespace", m_players.CollectionNamespace.FullName },
                    { "blockConnection", true },
                    { "blockTimeMS", m_hold }
                }
            }
        });
        return hold["count"].ToInt64();
    }

    /// <summary>等命令停在故障点上；超时由 MongoDB 报错。</summary>
    private async FTask WaitHeld(long entered)
        => await Admin.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "waitForFailPoint", "failCommand" },
            { "timesEntered", entered },
            { "maxTimeMS", m_delay + SlackMilliseconds }
        });

    private IMongoDatabase Admin => m_players.Database.Client.GetDatabase("admin");

    private static void Require(bool condition, string check)
    {
        if (!condition)
            throw new InvalidOperationException($"下线-{check}");
        Console.WriteLine($"PASS 下线-{check}");
    }
}
