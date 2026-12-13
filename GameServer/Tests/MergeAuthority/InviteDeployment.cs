using System.Security.Cryptography;
using System.Text.Json;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Generated;
using Fantasy.Network;
using Fantasy.Tasks;
using GameLogic;
using GameProto;
using Hotfix;

/// <summary>
/// 云端内测部署（#287，Tools/BuildTools/Deploy-Invite.ps1 调用）：
/// <list type="bullet">
/// <item><c>--deployment-config</c>：从本批导出生成部署配置目录（环境标识、InviteOnly、受保护隧道上的认证与 Gate 入口），再按部署预检核对。</item>
/// <item><c>--probe</c>：受控 KCP 探测，走客户端同一条路径（认证 → 认证下发的 Gate → 开局 → 合成），逐阶段打印，失败报出阶段。</item>
/// </list>
/// 账号与口令只从环境变量读，输出只有阶段、区服 ID、确认序号和状态摘要，不含地址与凭据。
/// </summary>
static class InviteDeployment
{
    public const string ConfigUsage = "用法：MergeAuthority --deployment-config <输出目录> <环境标识> <入口地址> <Fantasy.invite.jsonc>";
    public const string ProbeUsage = "用法：MergeAuthority --probe <认证地址:端口> <read|merge|relogin|revoked> <Headless 程序> <运行目录>" +
                                     "（账号、口令、PlayVersion 取自 DGAME_INVITE_PROBE_USER、DGAME_INVITE_PROBE_PASSWORD、DGAME_PLAY_VERSION；" +
                                     "relogin 合成后保持在线 DGAME_INVITE_PROBE_HOLD 秒再重登比对，revoked 开局后在线等同样秒数供撤销后核对拒绝）";

    /// <summary>入口端口与区服都取自部署拓扑：认证端口是 Authentication 的 outer，区服只保留拓扑里的 Gate。</summary>
    public static int WriteConfig(string[] args)
    {
        if (args is not [var target, var environment, var address, var fantasy])
        {
            Console.Error.WriteLine(ConfigUsage);
            return 2;
        }

        using var document = JsonDocument.Parse(File.ReadAllText(fantasy),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var outer = document.RootElement.GetProperty("machines").EnumerateArray()
            .SelectMany(machine => machine.GetProperty("processes").EnumerateArray())
            .SelectMany(process => process.GetProperty("scenes").EnumerateArray())
            .Where(scene => scene.TryGetProperty("outer", out _))
            .Select(scene => (Id: scene.GetProperty("id").GetInt32(), Type: scene.GetProperty("type").GetString(),
                Port: scene.GetProperty("outer").GetProperty("port").GetInt32()))
            .ToList();
        var auth = outer.Where(scene => scene.Type == "Authentication").ToList();
        var gates = outer.Where(scene => scene.Type == "Gate").ToDictionary(scene => scene.Id, scene => scene.Port);
        if (auth.Count != 1 || gates.Count == 0)
        {
            Console.Error.WriteLine($"部署拓扑应有 1 个对外 Authentication 和至少 1 个对外 Gate，实际 {auth.Count} 和 {gates.Count}");
            return 1;
        }

        var source = ConfigSystem.DevelopmentConfigRoot;
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*.bytes"))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        var load = ConfigSystem.CreateLoader(source);
        var param = new TbFuncParamConfig(load("tbfuncparamconfig")).Data;
        param.EnvironmentId = environment;
        param.InviteOnly = true;
        param.AuthenticationAddress = address;
        param.AuthenticationPort = auth[0].Port;
        File.WriteAllBytes(Path.Combine(target, "tbfuncparamconfig.bytes"),
            LubanRowWriter.One(param, FuncParamConfig.DeserializeFuncParamConfig));
        var servers = new TbServerConfig(load("tbserverconfig")).dataList.Where(server => gates.ContainsKey(server.ID)).ToList();
        foreach (var server in servers)
        {
            server.Address = address;
            server.Port = gates[server.ID];
        }

        File.WriteAllBytes(Path.Combine(target, "tbserverconfig.bytes"),
            LubanRowWriter.Map(servers, ServerConfig.DeserializeServerConfig));
        var version = MergeRuleTables.Load(new Tables(ConfigSystem.CreateLoader(target))).PlayVersion;
        return DeploymentConfigCheck.Run(["--root", target, "--environment", environment, "--play-version", version, "--fantasy", fantasy]);
    }

    private static string s_stage = "";
    private static Timer? s_watchdog;

    /// <summary>每个阶段限时；超时即以该阶段失败退出（KCP 握手在链路不通时不会自行报错）。</summary>
    private static void Stage(string name, int seconds = 15)
    {
        s_stage = name;
        Console.WriteLine($"阶段 {name}");
        s_watchdog?.Dispose();
        s_watchdog = new Timer(_ =>
        {
            Console.WriteLine($"FAIL 阶段「{name}」{seconds} 秒无响应");
            Environment.Exit(3);
        }, null, seconds * 1000, Timeout.Infinite);
    }

    public static async FTask Probe(string[] args)
    {
        if (args is not [var authAddress, var mode and ("read" or "merge" or "relogin" or "revoked"), var headless, var runDir])
        {
            Console.Error.WriteLine(ProbeUsage);
            Environment.Exit(2);
            return;
        }

        string Variable(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"缺少 {name}");
        var user = Variable("DGAME_INVITE_PROBE_USER");
        var password = Variable("DGAME_INVITE_PROBE_PASSWORD");
        var version = Variable("DGAME_PLAY_VERSION");
        int hold = int.TryParse(Environment.GetEnvironmentVariable("DGAME_INVITE_PROBE_HOLD"), out var seconds) ? seconds : 0;
        Directory.CreateDirectory(runDir);
        await new MergeAuthority_AssemblyInitializer().Initialize();

        // 最近一次认证签发的授权与 Gate，revoked 模式在撤销后拿它们核对旧授权被拒。
        string token = "", gateAddress = "";
        int zoneId = 0;

        async FTask<(Session Gate, G2C_OpenMergeResponse Opened)> Enter(string prefix)
        {
            Stage($"{prefix}认证");
            var authentication = await Session.Connect(authAddress, NetworkProtocolType.KCP);
            using var account = (A2C_LoginResponse)await authentication.Call(InviteCheck.Login(user, password));
            if (account.ErrorCode != 0 || account.ServerInfoList.Count == 0)
                throw new InvalidOperationException($"认证返回 {account.ErrorCode}，区服 {account.ServerInfoList.Count} 个");
            var zone = account.ServerInfoList[0];
            (token, gateAddress, zoneId) = (account.Token, $"{zone.Address}:{zone.Port}", zone.ServerID);
            Console.WriteLine($"PASS {prefix}认证：取得授权与区服列表（区服 {zone.ServerID}，共 {account.ServerInfoList.Count} 个）");

            Stage($"{prefix}Gate");
            var gate = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
            using (var entered = (G2C_LoginResponse)await gate.Call(InviteCheck.GateLogin(account.Token, zone.ServerID)))
            {
                if (entered.ErrorCode != 0 || entered.PlayerData == null)
                    throw new InvalidOperationException($"Gate 登录返回 {entered.ErrorCode}");
            }

            Console.WriteLine($"PASS {prefix}Gate：按认证下发的区服 {zone.ServerID} 进入");

            Stage($"{prefix}开局");
            var opened = await InviteCheck.Open(gate, version);
            if (opened.Status != MergePlayStatus.Success)
                throw new InvalidOperationException($"开局状态 {opened.Status}");
            Console.WriteLine($"PASS {prefix}开局：确认序号 {opened.Snapshot.ConfirmedSequence}，状态摘要 {Digest(opened.Snapshot.State)}");
            return (gate, opened);
        }

        try
        {
            var online = DateTimeOffset.UtcNow;
            var (gate, opened) = await Enter("");
            using var _ = opened;
            long confirmed = opened.Snapshot.ConfirmedSequence;
            if (mode == "read")
                return;
            if (mode == "revoked")
            {
                await Revoked(authAddress, user, password, version, gate, opened, token, gateAddress, zoneId, hold);
                return;
            }

            // 棋盘上还有可合成的一对时，由 Headless 从当前存档生成并预期一次合成；
            // 没有时改提交领取日奖励，用共享核心在同一存档上算出预期。两种都核对确认序号、结果、事件数和状态字节。
            Stage("合成", 60);
            string statePath = Path.Combine(runDir, $"probe-{confirmed}.txt");
            File.WriteAllText(statePath, Convert.ToBase64String(opened.Snapshot.State));
            Operation operation;
            (MergeRejection Rejection, int Events, string State) expected;
            try
            {
                var replay = InviteCheck.Headless(headless, statePath);
                operation = replay.Input.Operations[0] with { Sequence = confirmed + 1 };
                expected = (replay.Steps[0].Rejection, replay.Steps[0].Events.Length, replay.Steps[0].State.Saved);
            }
            catch (InvalidOperationException error)
            {
                Console.WriteLine($"Headless 无法从当前存档生成合成（{error.Message}），改提交领取日奖励");
                var rules = MergeRuleTables.Load(new Tables(ConfigSystem.CreateLoader(ConfigSystem.DevelopmentConfigRoot)));
                var game = MergeGame.Restore(rules, opened.Snapshot.State);
                operation = new Operation(confirmed + 1, game.State.LogicalTime, MergeCommandType.ClaimDayReward, 0, 0);
                var outcome = game.Submit(MergeCommand.Create(operation.Kind, 0, 0, 0), operation.Sequence, operation.LogicalTime);
                expected = (outcome.Rejection, outcome.Events.Length, Convert.ToBase64String(game.SaveState()));
            }

            using var merged = await InviteCheck.Submit(gate, version, opened.Branch, operation);
            if (merged.Status != MergePlayStatus.Success || merged.Sequence != confirmed + 1 ||
                !merged.Rejections.SequenceEqual([(int)expected.Rejection]) || merged.Events.Count != expected.Events ||
                Convert.ToBase64String(merged.Snapshot.State) != expected.State)
                throw new InvalidOperationException($"确认与预期不一致（状态 {merged.Status}，序号 {merged.Sequence}）");
            Console.WriteLine($"PASS 合成：{operation.Kind} 确认到序号 {merged.Sequence}，结果 {expected.Rejection}，" +
                              $"事件 {merged.Events.Count} 条，与预期一致，状态摘要 {Digest(merged.Snapshot.State)}");
            if (mode != "relogin")
                return;

            // 并发演练：保持 Gate 会话在线（框架心跳维持），断开后重登，云端确认点与状态必须等于刚才的确认结果。
            Stage("在线保持", hold + 15);
            await Task.Delay(TimeSpan.FromSeconds(hold));
            gate.Dispose();
            Console.WriteLine($"在线区间 {online.ToUnixTimeMilliseconds()} {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
            var (again, reopened) = await Enter("重登");
            using (reopened)
            {
                if (reopened.Snapshot.ConfirmedSequence != merged.Sequence || Digest(reopened.Snapshot.State) != Digest(merged.Snapshot.State))
                    throw new InvalidOperationException($"重登确认点 {reopened.Snapshot.ConfirmedSequence} 与合成后的 {merged.Sequence} 或状态摘要不一致");
            }

            again.Dispose();
            Console.WriteLine($"PASS 重登：确认点 {merged.Sequence} 与状态摘要和合成后一致");
        }
        catch (Exception error)
        {
            // 连接错误带着地址，输出前换成入口名。
            var host = authAddress.Split(':')[0];
            Console.WriteLine($"FAIL 阶段「{s_stage}」：{error.Message.Replace(host, "<入口地址>")}");
            Environment.Exit(1);
        }
        finally
        {
            s_watchdog?.Dispose();
        }
    }

    /// <summary>
    /// 撤销演练：开局后保持在线 <paramref name="hold"/> 秒，期间由邀请工具撤销本账号；之后既有会话提交、
    /// 撤销前的旧授权进 Gate、同一口令再认证都必须被明确拒绝，另核对未开通的账号与公开注册被拒。
    /// </summary>
    private static async FTask Revoked(string authAddress, string user, string password, string version,
        Session gate, G2C_OpenMergeResponse opened, string token, string gateAddress, int zone, int hold)
    {
        Stage("等待撤销", hold + 15);
        Console.WriteLine($"在线等待撤销 {hold} 秒");
        await Task.Delay(TimeSpan.FromSeconds(hold));

        Stage("既有会话");
        if (gate.IsDisposed)
            Console.WriteLine("PASS 既有会话：撤销后已被服务端断开");
        else
        {
            var operation = new Operation(opened.Snapshot.ConfirmedSequence + 1, 0, MergeCommandType.ClaimDayReward, 0, 0);
            try
            {
                using var submitted = await InviteCheck.Submit(gate, version, opened.Branch, operation);
                if (submitted.Status == MergePlayStatus.Success)
                    throw new InvalidOperationException($"撤销后既有会话的指令仍被受理（序号 {submitted.Sequence}）");
                Console.WriteLine($"PASS 既有会话：撤销后提交被拒（{submitted.Status}，不下发快照 {submitted.Snapshot == null}）");
            }
            catch (InvalidOperationException error) when (error.Message.StartsWith("指令 RPC 返回"))
            {
                Console.WriteLine($"PASS 既有会话：撤销后提交被拒（{error.Message}）");
            }
        }

        Stage("旧授权");
        var reconnect = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
        using (var stale = (G2C_LoginResponse)await reconnect.Call(InviteCheck.GateLogin(token, zone)))
        {
            if (stale.ErrorCode != ErrorCode.RLOGIN_TOKEN_ERROR || stale.PlayerData != null)
                throw new InvalidOperationException($"撤销前的授权进 Gate 返回 {stale.ErrorCode}");
            Console.WriteLine("PASS 旧授权：撤销前签发的授权进 Gate 被拒（RLOGIN_TOKEN_ERROR）");
        }

        foreach (var (name, secret, check) in new[]
                 {
                     (user, password, "撤销后同一口令再认证"),
                     ("uninvited_" + Guid.NewGuid().ToString("N")[..10], Guid.NewGuid().ToString("N"), "未开通的账号认证"),
                 })
        {
            Stage(check);
            var authentication = await Session.Connect(authAddress, NetworkProtocolType.KCP);
            using var refused = (A2C_LoginResponse)await authentication.Call(InviteCheck.Login(name, secret));
            if (refused.ErrorCode != ErrorCode.LOGIN_ACCOUNT_NOT_EXIST || !string.IsNullOrEmpty(refused.Token))
                throw new InvalidOperationException($"{check}返回 {refused.ErrorCode}");
            Console.WriteLine($"PASS {check}被拒（LOGIN_ACCOUNT_NOT_EXIST），不签发授权");
        }

        Stage("公开注册");
        var register = await Session.Connect(authAddress, NetworkProtocolType.KCP);
        using var registered = (A2C_RegisterResponse)await register.Call(
            InviteCheck.Register("uninvited_" + Guid.NewGuid().ToString("N")[..10], Guid.NewGuid().ToString("N")));
        if (registered.ErrorCode == 0)
            throw new InvalidOperationException("云端公开注册被受理");
        Console.WriteLine($"PASS 公开注册：云端注册被拒（错误码 {registered.ErrorCode}）");
    }

    private static string Digest(byte[] state) => Convert.ToHexString(SHA256.HashData(state))[..16];
}
