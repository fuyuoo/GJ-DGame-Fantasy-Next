using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Generated;
using Fantasy.Network;
using Fantasy.Tasks;
using GameLogic;
using GameProto;
using Hotfix;
using MongoDB.Bson;
using MongoDB.Driver;

/// <summary>
/// 内测准入验收（Run-Invite.ps1 调用）：真实 Fantasy 以内测配置（InviteOnly、Release、部署绑定）启动，
/// 账号由邀请工具开通与撤销，客户端走 KCP 认证、Gate 与二合 RPC，库里的状态直接读 MongoDB 核对。
/// 每条检查打印 <c>PASS [场景] 说明</c>，失败抛出并以非零退出。
/// </summary>
static class InviteCheck
{
    public const string Environment = "invite-check";
    private const string InviteScene = "邀请开通和撤销";
    private const string GmScene = "内测禁用在线 GM";
    private const int Batch = MergeGame.MaxCommandsPerBatch;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>复制本批导出为内测配置目录（独立环境标识、InviteOnly），打印目录装配出的 PlayVersion。</summary>
    public static int WriteConfig(string target)
    {
        var source = ConfigSystem.DevelopmentConfigRoot;
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*.bytes"))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        var param = new TbFuncParamConfig(ConfigSystem.CreateLoader(source)("tbfuncparamconfig")).Data;
        param.EnvironmentId = Environment;
        param.InviteOnly = true;
        File.WriteAllBytes(Path.Combine(target, "tbfuncparamconfig.bytes"),
            LubanRowWriter.One(param, FuncParamConfig.DeserializeFuncParamConfig));
        var version = MergeRuleTables.Load(new Tables(ConfigSystem.CreateLoader(target))).PlayVersion;
        var config = DeploymentCheck.CheckConfig(new DeploymentBinding(Environment, target, version, null, false));
        if (config.Problems.Count > 0 || !config.InviteOnly)
        {
            Console.Error.WriteLine("内测配置目录未就绪：" + string.Join("；", config.Problems));
            return 1;
        }

        Console.WriteLine(config.PlayVersion);
        return 0;
    }

    /// <summary>参数：认证地址、Gate 地址、Headless 程序、运行目录、部署 Fantasy 配置、邀请工具程序。</summary>
    public static async FTask Run(string[] args)
    {
        await new MergeAuthority_AssemblyInitializer().Initialize();
        var (authAddress, gateAddress, headless, runDir, fantasy, tool) = (args[0], args[1], args[2], args[3], args[4], args[5]);
        string Variable(string name) => System.Environment.GetEnvironmentVariable(name)
                                        ?? throw new InvalidOperationException($"缺少 {name}");
        var version = Variable("DGAME_PLAY_VERSION");
        var invited = Variable("DGAME_INVITE_TEST_USER");
        var password = Variable("DGAME_INVITE_TEST_PASSWORD");
        var store = InviteStore.FromFantasyConfig(fantasy);
        var (authDb, gameDb) = InviteStore.OpenDatabases(fantasy);
        var accounts = authDb.GetCollection<BsonDocument>("Account");
        var players = gameDb.GetCollection<BsonDocument>("PlayerData");
        var saves = gameDb.GetCollection<BsonDocument>("MergeSaveData");

        // ── 邀请开通：注册与未受邀登录都被拒，不新建账号，进不了 Gate ──
        var stranger = invited + "_r";
        using (var registered = await Call(authAddress, Register(stranger, password)))
            Require(registered is A2C_RegisterResponse { ErrorCode: ErrorCode.REGISTER_UNKNOW_EORROR } &&
                    await store.Find(stranger) == null, InviteScene, "直接发 KCP 注册请求被拒，账号库没有新账号");
        using (var unknown = await Call(authAddress, Login(stranger, password)))
            Require(unknown is A2C_LoginResponse { ErrorCode: ErrorCode.LOGIN_ACCOUNT_NOT_EXIST, Token: null or "" },
                InviteScene, "没有开通的账号登录被拒（LOGIN_ACCOUNT_NOT_EXIST），不签发授权");
        var uninvited = invited + "_u";
        long uninvitedId = await store.Insert(uninvited, password, invited: false);
        using (var refused = await Call(authAddress, Login(uninvited, password)))
            Require(refused is A2C_LoginResponse { ErrorCode: ErrorCode.LOGIN_ACCOUNT_NOT_EXIST, Token: null or "" } &&
                    await players.CountDocumentsAsync(new BsonDocument("AccountID", uninvitedId)) == 0,
                InviteScene, "未受邀账号（Invited=false）登录被拒，没有授权也就没有进入 Gate 建角色");

        // 邀请工具开通：口令从标准输入读入，输出不含口令。
        var (addCode, addOutput) = Tool(tool, fantasy, password, "add", invited);
        Require(addCode == 0 && addOutput.Contains("已开通受邀账号") && !addOutput.Contains(password),
            InviteScene, $"邀请工具开通受邀账号：{addOutput.Trim()}");
        var stored = await accounts.Find(new BsonDocument("Username", invited)).FirstAsync();
        var hash = stored["PasswordHash"].AsString;
        Require(hash.StartsWith("pbkdf2-sha512$", StringComparison.Ordinal) && !hash.Contains(password) &&
                PasswordHash.Verify(password, hash) && !PasswordHash.Verify(password + "x", hash) &&
                hash != PasswordHash.Create(password) && !stored.Contains("Password"),
            InviteScene, "口令按独立盐的 PBKDF2-SHA512 保存，同一口令两次哈希不同，库里没有明文或旧 MD5 字段");
        using (var wrong = await Call(authAddress, Login(invited, password + "x")))
            Require(wrong is A2C_LoginResponse { ErrorCode: ErrorCode.LOGIN_ACCOUNT_NOT_EXIST, Token: null or "" },
                InviteScene, "受邀账号口令错误与账号不存在回同一错误码，不能借此枚举账号");

        // ── 受邀账号：认证、选服、开局、合成与重登 ──
        var authentication = await Session.Connect(authAddress, NetworkProtocolType.KCP);
        using var account = (A2C_LoginResponse)await authentication.Call(Login(invited, password));
        Require(account is { ErrorCode: 0, ServerInfoList.Count: > 0 } && !string.IsNullOrEmpty(account.Token),
            InviteScene, "受邀账号 KCP 认证取得授权与区服列表");
        long accountId = account.RoleID;
        int zone = account.ServerInfoList[0].ServerID;
        // 最近区服只接受本会话认证过的账号和配置里的区服。
        foreach (var (roleId, serverId) in new[] { (uninvitedId, zone), (accountId, 999999), (accountId, zone) })
        {
            var record = C2A_RecordRecentServer.Create();
            record.RoleID = roleId;
            record.ServerID = serverId;
            authentication.Send(record);
        }

        var gate = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        await EnterGate(gate, account.Token, zone);

        using var opened = await Open(gate, version);
        Require(opened is { Status: MergePlayStatus.Success, Snapshot: { ConfirmedSequence: 0, State.Length: > 0 } },
            InviteScene, "受邀账号选服进入 Gate 并开局");
        string openingPath = Path.Combine(runDir, "invite-opening.txt");
        File.WriteAllText(openingPath, Convert.ToBase64String(opened.Snapshot.State));
        var replay = Headless(headless, openingPath);
        var first = replay.Input.Operations[0];
        using (var merged = await Submit(gate, version, opened.Branch, first with { Sequence = 1 }))
            Require(merged is { Status: MergePlayStatus.Success, Sequence: 1 } &&
                    merged.Rejections.SequenceEqual([(int)replay.Steps[0].Rejection]) && replay.Steps[0].Rejection == MergeRejection.None &&
                    merged.Events.Count == replay.Steps[0].Events.Length &&
                    Convert.ToBase64String(merged.Snapshot.State) == replay.Steps[0].State.Saved,
                InviteScene, "受邀账号合成一次，确认与 Headless 一致");

        // ── 内测禁用在线 GM：两条 GM 指令照常确认序号，均 GmNotAllowed、零事件、状态字节不变 ──
        int piece = new TbMergePieceConfig(ConfigSystem.CreateLoader(Variable("DGAME_CONFIG_ROOT"))("tbmergepiececonfig")).dataList[0].Id;
        var before = replay.Steps[0].State.Saved;
        using (var gm = await SubmitBatch(gate, version, opened.Branch,
                   new Operation(2, first.LogicalTime, MergeCommandType.GmPutPiece, MergeCommand.FirstEmptyCell, piece),
                   new Operation(3, first.LogicalTime, MergeCommandType.GmStoreReward, piece, 0)))
            Require(gm is { Status: MergePlayStatus.Success, Sequence: 3, ExpectedSequence: 4, Events.Count: 0 } &&
                    gm.Rejections.SequenceEqual([(int)MergeRejection.GmNotAllowed, (int)MergeRejection.GmNotAllowed]) &&
                    gm.Snapshot is { ConfirmedSequence: 3 } && Convert.ToBase64String(gm.Snapshot.State) == before,
                GmScene, "服务端直接收到 GmPutPiece 与 GmStoreReward：按序确认到 3，两条均 GmNotAllowed，零事件，快照状态字节不变");

        // 重登：重新认证后最近区服只有本账号的有效区服，旧分支恢复取得已确认进度。
        using (var again = await Call(authAddress, Login(invited, password)))
            Require(again is A2C_LoginResponse { ErrorCode: 0 } relogin && relogin.RecentServerList.SequenceEqual([zone]) &&
                    (await accounts.Find(new BsonDocument("_id", uninvitedId)).FirstAsync())["RecentServerList"].AsBsonArray.Count == 0,
                InviteScene, $"最近区服只记下本会话账号的有效区服 {zone}：他人账号与未配置区服 999999 的写入无效");
        var relogged = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        await EnterGate(relogged, account.Token, zone);
        using var resumed = await Open(relogged, version, opened.Branch);
        Require(resumed is { Status: MergePlayStatus.Success, Snapshot.ConfirmedSequence: 3 } &&
                Convert.ToBase64String(resumed.Snapshot.State) == before,
            InviteScene, "受邀账号重登后恢复到已确认序号 3 的进度");
        // 未配置的区服：Gate 直接断开，不建角色。
        IResponse? foreignZone = null;
        try
        {
            var foreign = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
            foreignZone = await foreign.Call(GateLogin(account.Token, 999999));
        }
        catch (Exception error)
        {
            Console.WriteLine($"未配置区服的 Gate 登录以 {error.GetType().Name} 结束");
        }

        Require(foreignZone is not G2C_LoginResponse { ErrorCode: 0 } &&
                await players.CountDocumentsAsync(new BsonDocument("AccountID", accountId)) == 1,
            InviteScene, "未配置区服 999999 的 Gate 登录不成功，受邀账号仍只有选服的一个角色");
        var role = (await players.Find(new BsonDocument("AccountID", accountId)).FirstAsync())["_id"].AsInt64;

        // ── 撤销：在途批次结清一次，已转发未受理的批次在玩家锁内被拒，撤销确认后不再写档 ──
        // 连发几批（每批 MaxCommandsPerBatch 条、逐条落库）：一批持有玩家锁，其余已经 Gate 转发、在 Game 排锁。
        // 撤销写在第一批开始落库之后：当时持锁的批次应完整结清，之后的批次在锁内被拒。
        string branch = resumed.Branch;
        Operation Filler(long sequence) => new(sequence, first.LogicalTime, MergeCommandType.ClaimDayReward, 0, 0);
        await store.Find(invited); // 预热两个库的连接，撤销写入不受建连拖延
        await Confirmed(saves, role);
        const int batches = 4;
        var sent = new List<(Operation[] Operations, FTask<G2C_MergeCommandResponse> Call)>();
        for (int index = 0; index < batches; index++)
        {
            var operations = Enumerable.Range(4 + index * Batch, Batch).Select(sequence => Filler(sequence)).ToArray();
            sent.Add((operations, SubmitBatch(relogged, version, branch, operations)));
        }

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await Confirmed(saves, role) <= 3 && DateTime.UtcNow < deadline)
        {
        }

        long revokedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Require(await store.Revoke(invited) == accountId, InviteScene, "邀请工具写入撤销（账号库与玩家库各一份）");
        long atRevoke = await Confirmed(saves, role);
        var results = new List<G2C_MergeCommandResponse>();
        foreach (var (_, call) in sent)
            results.Add(await call);
        int settledBatches = results.TakeWhile(item => item.Status == MergePlayStatus.Success).Count();
        long settledTo = 3 + settledBatches * Batch;
        Require(settledBatches is > 0 and < batches && settledTo > atRevoke &&
                results.Take(settledBatches).All(item => item.Sequence == item.ExpectedSequence - 1 && item.Rejections.Count == Batch),
            InviteScene, $"已受理的批次：撤销写入时（已确认到 {atRevoke}）持锁的批次按原规则完整结清一次，确认到 {settledTo}");
        Require(results.Skip(settledBatches).All(item =>
                item is { Status: MergePlayStatus.NotAuthenticated, Snapshot: null, Events.Count: 0, Rejections.Count: 0 }),
            InviteScene, $"刚经 Gate 转发但尚未受理的 {batches - settledBatches} 批：在玩家锁内被拒（NotAuthenticated），不推进序号");
        foreach (var result in results)
            result.Dispose();
        long confirmedAt = await store.WaitConfirmed(accountId, TimeSpan.FromSeconds(30));
        var final = await saves.Find(new BsonDocument("_id", role)).FirstAsync();
        Require(confirmedAt >= revokedAt && final["ConfirmedSequence"].ToInt64() == settledTo,
            InviteScene, $"Game 在玩家锁内排过在途批次后确认撤销，确认时存档停在序号 {settledTo}");
        var finalState = final["State"].AsBsonBinaryData.Bytes;
        var inFlight = sent[settledBatches - 1].Operations;
        var queued = sent[settledBatches].Operations;

        using (var resent = await SubmitBatch(relogged, version, branch, inFlight))
            Require(resent is { Status: MergePlayStatus.NotAuthenticated, Snapshot: null }, InviteScene,
                "撤销确认后，既有会话重发已受理的批次被拒");
        using (var backlog = await SubmitBatch(relogged, version, branch, queued))
            Require(backlog is { Status: MergePlayStatus.NotAuthenticated, Snapshot: null }, InviteScene,
                "断网补发：既有会话补发积压批次被拒");
        using (var recover = await Open(relogged, version, branch))
            Require(recover is { Status: MergePlayStatus.NotAuthenticated, Snapshot: null }, InviteScene,
                "旧分支恢复被拒，不下发快照");
        var reconnect = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        using (var stale = (G2C_LoginResponse)await reconnect.Call(GateLogin(account.Token, zone)))
            Require(stale is { ErrorCode: ErrorCode.RLOGIN_TOKEN_ERROR, PlayerData: null }, InviteScene,
                "撤销前签发的旧授权再进 Gate 被拒（RLOGIN_TOKEN_ERROR）");
        using (var reauth = await Call(authAddress, Login(invited, password)))
            Require(reauth is A2C_LoginResponse { ErrorCode: ErrorCode.LOGIN_ACCOUNT_NOT_EXIST, Token: null or "" },
                InviteScene, "撤销后同一口令再认证被拒，不签发新授权");
        var unchanged = await saves.Find(new BsonDocument("_id", role)).FirstAsync();
        Require(unchanged["ConfirmedSequence"].ToInt64() == settledTo &&
                unchanged["State"].AsBsonBinaryData.Bytes.AsSpan().SequenceEqual(finalState),
            InviteScene, "撤销确认后存档序号与状态字节都不变");

        var (revokeCode, revokeOutput) = Tool(tool, fantasy, null, "revoke", invited);
        var (showCode, showOutput) = Tool(tool, fantasy, null, "show", invited);
        Require(revokeCode == 0 && revokeOutput.Contains("撤销已确认") && showCode == 0 &&
                showOutput.Contains("受邀 True") && !showOutput.Contains("Game 确认 无") && !showOutput.Contains("账号库撤销 无"),
            InviteScene, $"邀请工具核验：{showOutput.Trim()}");

        // 诊断脱敏：连接串里的合成标记不进错误输出，只报变量名。
        const string marker = "dgame-synthetic-marker-285";
        var probeConfig = Path.Combine(runDir, "Fantasy.redaction-probe.json");
        File.WriteAllText(probeConfig, File.ReadAllText(fantasy).Replace("${DGAME_MERGE_TEST_MONGO}",
            $"mongodb://{marker}:{marker}@${{DGAME_INVITE_REDACTION_PROBE}}"));
        var (probeCode, probeOutput) = Tool(tool, probeConfig, null, "show", invited);
        Require(probeCode == 1 && probeOutput.Contains("缺少环境变量 DGAME_INVITE_REDACTION_PROBE") && !probeOutput.Contains(marker),
            InviteScene, "邀请工具诊断只报缺失的变量名，不含连接串里的合成标记");
    }

    private static async FTask<long> Confirmed(IMongoCollection<BsonDocument> saves, long role)
    {
        var save = await saves.Find(new BsonDocument("_id", role)).FirstOrDefaultAsync();
        return save?["ConfirmedSequence"].ToInt64() ?? 0;
    }

    private static (int Code, string Output) Tool(string tool, string fantasy, string? input, params string[] command)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var argument in new[] { tool, "--fantasy", fantasy }.Concat(command))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动邀请工具");
        if (input != null)
            process.StandardInput.WriteLine(input);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Console.WriteLine($"邀请工具 {command[0]}：退出码 {process.ExitCode}");
        return (process.ExitCode, output);
    }

    internal static Replay Headless(string headless, string openingPath)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { headless, "--from-state", openingPath })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 Headless");
        // Headless 摘要写在标准错误流，存到运行目录，不混进验收输出。
        var summary = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        File.WriteAllText(Path.ChangeExtension(openingPath, ".headless.log"), summary.Result);
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Headless 退出码 {process.ExitCode}");
        return JsonSerializer.Deserialize<Replay>(output, Json) ?? throw new InvalidOperationException("Headless 报告为空");
    }

    internal static C2A_RegisterRequest Register(string user, string password)
    {
        var request = C2A_RegisterRequest.Create();
        request.UserName = user;
        request.Password = password;
        return request;
    }

    internal static C2A_LoginRequest Login(string user, string password)
    {
        var request = C2A_LoginRequest.Create();
        request.UserName = user;
        request.Password = password;
        return request;
    }

    internal static C2G_LoginRequest GateLogin(string token, int zone)
    {
        var request = C2G_LoginRequest.Create();
        request.Token = token;
        request.ServerID = zone;
        return request;
    }

    /// <summary>认证服务回复后会关闭会话，每次请求另连一次。</summary>
    private static async FTask<IResponse> Call<T>(string address, T request) where T : IRequest
    {
        var session = await Session.Connect(address, NetworkProtocolType.KCP);
        return await session.Call(request);
    }

    private static async FTask EnterGate(Session gate, string token, int zone)
    {
        using var response = await gate.Call(GateLogin(token, zone));
        Require(response is G2C_LoginResponse { ErrorCode: 0, PlayerData: not null }, InviteScene, "KCP 进入 Gate");
    }

    internal static async FTask<G2C_OpenMergeResponse> Open(Session gate, string version, string previousBranch = "")
    {
        var request = C2G_OpenMergeRequest.Create();
        request.PlayVersion = version;
        request.PreviousBranch = previousBranch;
        var response = (G2C_OpenMergeResponse)await gate.Call(request);
        if (response.ErrorCode == 0)
            return response;
        var code = response.ErrorCode;
        response.Dispose();
        throw new InvalidOperationException($"开局 RPC 返回 {code}");
    }

    internal static FTask<G2C_MergeCommandResponse> Submit(Session gate, string version, string branch, Operation operation)
        => SubmitBatch(gate, version, branch, operation);

    private static async FTask<G2C_MergeCommandResponse> SubmitBatch(Session gate, string version, string branch,
        params Operation[] operations)
    {
        var request = C2G_MergeCommandRequest.Create();
        request.PlayVersion = version;
        request.Branch = branch;
        foreach (var operation in operations)
            request.Commands.Add(MergeCommandEncoder.Encode(operation.Sequence, operation.LogicalTime,
                MergeCommand.Create(operation.Kind, operation.A, operation.B, operation.C)));
        var response = (G2C_MergeCommandResponse)await gate.Call(request);
        if (response.ErrorCode == 0)
            return response;
        var code = response.ErrorCode;
        response.Dispose();
        throw new InvalidOperationException($"指令 RPC 返回 {code}");
    }

    private static void Require(bool condition, string scene, string check)
    {
        if (!condition)
            throw new InvalidOperationException($"[{scene}] {check}");
        Console.WriteLine($"PASS [{scene}] {check}");
    }
}
