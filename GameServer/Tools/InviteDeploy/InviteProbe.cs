using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Generated;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;
using Hotfix;

/// <summary>
/// 受控 KCP 探测（Tools/BuildTools/Deploy-Invite.ps1 -Action Probe 调用）：走客户端同一条路径（认证 → 认证下发的 Gate → 开局 → 合成），
/// 逐阶段打印，失败报出阶段。账号与口令只从环境变量读，输出只有阶段、区服 ID、确认序号和状态摘要，不含地址与凭据。
/// </summary>
static class InviteProbe
{
    public const string Usage = "用法：InviteDeploy probe <认证地址:端口> <read|merge|relogin|revoked|stale-host> <Headless 程序> <运行目录>" +
                                "（账号、口令、PlayVersion 取自 DGAME_INVITE_PROBE_USER、DGAME_INVITE_PROBE_PASSWORD、DGAME_PLAY_VERSION；" +
                                "开局报告的宿主版本取自 DGAME_INVITE_PROBE_HOST_VERSION（未设为空，对应 Application.version）；" +
                                "relogin 合成后保持在线 DGAME_INVITE_PROBE_HOLD 秒再重登比对，revoked 开局后在线等同样秒数供撤销后核对拒绝；" +
                                "stale-host 开局后在同一会话以空宿主再开局，须得到 UpgradeHost、不建分支、不下发快照，再开局确认点与分支不变；" +
                                "入口是主机名时设 DGAME_INVITE_PROBE_HOST：核对认证下发的 Gate 地址就是它，连接仍用命令行给的地址，不依赖本机 DNS）";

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

    public static async FTask Run(string[] args)
    {
        if (args is not [var authAddress, var mode and ("read" or "merge" or "relogin" or "revoked" or "stale-host"), var headless, var runDir])
        {
            Console.Error.WriteLine(Usage);
            Environment.Exit(2);
            return;
        }

        string Variable(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"缺少 {name}");
        var user = Variable("DGAME_INVITE_PROBE_USER");
        var password = Variable("DGAME_INVITE_PROBE_PASSWORD");
        var version = Variable("DGAME_PLAY_VERSION");
        var entryHost = Environment.GetEnvironmentVariable("DGAME_INVITE_PROBE_HOST") is { Length: > 0 } named ? named : null;
        var hostVersion = Environment.GetEnvironmentVariable("DGAME_INVITE_PROBE_HOST_VERSION") ?? "";
        int hold = int.TryParse(Environment.GetEnvironmentVariable("DGAME_INVITE_PROBE_HOLD"), out var seconds) ? seconds : 0;
        Directory.CreateDirectory(runDir);
        await new InviteDeploy_AssemblyInitializer().Initialize();

        // 最近一次认证签发的授权与 Gate，revoked 模式在撤销后拿它们核对旧授权被拒。
        string token = "", gateAddress = "";
        int zoneId = 0;

        async FTask<(Session Gate, G2C_OpenMergeResponse Opened)> Enter(string prefix)
        {
            Stage($"{prefix}认证");
            var authentication = await Session.Connect(authAddress, NetworkProtocolType.KCP);
            using var account = (A2C_LoginResponse)await authentication.Call(MergeRpc.Login(user, password));
            if (account.ErrorCode != 0 || account.ServerInfoList.Count == 0)
                throw new InvalidOperationException($"认证返回 {account.ErrorCode}，区服 {account.ServerInfoList.Count} 个");
            var zone = account.ServerInfoList[0];
            (token, gateAddress, zoneId) = (account.Token, $"{zone.Address}:{zone.Port}", zone.ServerID);
            Console.WriteLine($"PASS {prefix}认证：取得授权与区服列表（区服 {zone.ServerID}，共 {account.ServerInfoList.Count} 个）");
            if (entryHost != null)
            {
                // 客户端按主机名解析；本机 DNS 不可信（代理改写），这里核对下发的就是入口主机名，再按命令行给的地址连接。
                if (zone.Address != entryHost)
                    throw new InvalidOperationException("认证下发的 Gate 地址不是入口主机名");
                gateAddress = $"{authAddress[..authAddress.LastIndexOf(':')]}:{zone.Port}";
                Console.WriteLine($"PASS {prefix}认证下发的 Gate 地址是入口主机名（端口 {zone.Port}）");
            }

            Stage($"{prefix}Gate");
            var gate = await Session.Connect(gateAddress, NetworkProtocolType.KCP);
            using (var entered = (G2C_LoginResponse)await gate.Call(MergeRpc.GateLogin(account.Token, zone.ServerID)))
            {
                if (entered.ErrorCode != 0 || entered.PlayerData == null)
                    throw new InvalidOperationException($"Gate 登录返回 {entered.ErrorCode}");
            }

            Console.WriteLine($"PASS {prefix}Gate：按认证下发的区服 {zone.ServerID} 进入");

            Stage($"{prefix}开局");
            var opened = await MergeRpc.Open(gate, version, host: hostVersion);
            Console.WriteLine($"{prefix}开局目标：宿主 {Shown(hostVersion)}，{Target(opened.Target)}");
            if (opened.Status != MergePlayStatus.Success)
                throw new InvalidOperationException($"开局状态 {opened.Status}（处置 {opened.Target?.Action}）");
            Console.WriteLine($"PASS {prefix}开局：确认序号 {opened.Snapshot.ConfirmedSequence}，状态摘要 {Digest(opened.Snapshot)}");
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
            if (mode == "stale-host")
            {
                await StaleHost(gate, version, hostVersion, opened);
                return;
            }
            if (mode == "revoked")
            {
                await Revoked(authAddress, user, password, version, gate, opened, token, gateAddress, zoneId, hold);
                return;
            }

            // 棋盘上还有可合成的一对时，由 Headless 从当前存档生成并预期一次合成；
            // 没有时改提交领取日奖励，用共享核心在同一存档上算出预期。两种都核对确认序号、结果、事件数和状态摘要：
            // 批次确认不带状态字节，摘要覆盖全部状态字节，由预期状态在同一确认序号上算出。
            Stage("合成", 60);
            var rules = MergeRuleTables.Load(new Tables(ConfigSystem.CreateLoader(ConfigSystem.DevelopmentConfigRoot)));
            string statePath = Path.Combine(runDir, $"probe-{confirmed}.txt");
            File.WriteAllText(statePath, Convert.ToBase64String(opened.Snapshot.State));
            Operation operation;
            (MergeRejection Rejection, int Events, byte[] State) expected;
            try
            {
                var replay = MergeRpc.Headless(headless, statePath);
                operation = replay.Input.Operations[0] with { Sequence = confirmed + 1 };
                expected = (replay.Steps[0].Rejection, replay.Steps[0].Events.Length, Convert.FromBase64String(replay.Steps[0].State.Saved));
            }
            catch (InvalidOperationException error)
            {
                Console.WriteLine($"Headless 无法从当前存档生成合成（{error.Message}），改提交领取日奖励");
                var game = MergeGame.Restore(rules, opened.Snapshot.State);
                operation = new Operation(confirmed + 1, game.State.LogicalTime, MergeCommandType.ClaimDayReward, 0, 0);
                var outcome = game.Submit(MergeCommand.Create(operation.Kind, 0, 0, 0), operation.Sequence, operation.LogicalTime);
                expected = (outcome.Rejection, outcome.Events.Length, game.SaveState());
            }

            using var merged = await MergeRpc.Submit(gate, version, opened.Branch, operation);
            if (merged.Status != MergePlayStatus.Success || merged.Sequence != confirmed + 1 ||
                !merged.Rejections.SequenceEqual([(int)expected.Rejection]) || merged.Events.Count != expected.Events ||
                merged.Snapshot?.ConfirmedSequence != merged.Sequence ||
                merged.Snapshot.Digest != MergeGame.Restore(rules, expected.State).ComputeStateDigest(merged.Sequence))
                throw new InvalidOperationException($"确认与预期不一致（状态 {merged.Status}，序号 {merged.Sequence}）");
            Console.WriteLine($"PASS 合成：{operation.Kind} 确认到序号 {merged.Sequence}，结果 {expected.Rejection}，" +
                              $"事件 {merged.Events.Count} 条，与预期一致，状态摘要 {Digest(merged.Snapshot)}");
            if (mode != "relogin")
                return;

            // 并发演练：保持 Gate 会话在线（框架心跳维持），断开后重登，云端确认点与状态必须等于刚才的确认结果。
            // 探测是独立的 .NET 客户端，没有 Scene 计时器，按墙钟等待。
            Stage("在线保持", hold + 15);
            await Task.Delay(TimeSpan.FromSeconds(hold));
            gate.Dispose();
            Console.WriteLine($"在线区间 {online.ToUnixTimeMilliseconds()} {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
            var (again, reopened) = await Enter("重登");
            using (reopened)
            {
                // 续接快照带完整状态：摘要等于合成确认的摘要，状态字节等于合成时的预期。
                if (reopened.Snapshot.ConfirmedSequence != merged.Sequence || reopened.Snapshot.Digest != merged.Snapshot.Digest ||
                    !reopened.Snapshot.State.AsSpan().SequenceEqual(expected.State))
                    throw new InvalidOperationException($"重登确认点 {reopened.Snapshot.ConfirmedSequence} 与合成后的 {merged.Sequence} 或状态不一致");
            }

            again.Dispose();
            Console.WriteLine($"PASS 重登：确认点 {merged.Sequence} 与状态摘要和合成后一致");
        }
        catch (Exception error)
        {
            // 连接错误带着地址，输出前换成入口名。
            var host = authAddress[..authAddress.LastIndexOf(':')];
            var message = error.Message.Replace(host, "<入口地址>");
            if (entryHost != null)
                message = message.Replace(entryHost, "<入口主机名>");
            Console.WriteLine($"FAIL 阶段「{s_stage}」：{message}");
            Environment.Exit(1);
        }
        finally
        {
            s_watchdog?.Dispose();
        }
    }

    /// <summary>
    /// 撤销演练：开局后保持在线 <paramref name="hold"/> 秒，期间由邀请工具撤销本账号；之后既有会话应已被 Gate 关闭（或提交被拒）、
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
            Console.WriteLine("PASS 既有会话：撤销确认后已被 Gate 关闭");
        else
        {
            var operation = new Operation(opened.Snapshot.ConfirmedSequence + 1, 0, MergeCommandType.ClaimDayReward, 0, 0);
            try
            {
                using var submitted = await MergeRpc.Submit(gate, version, opened.Branch, operation);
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
        using (var stale = (G2C_LoginResponse)await reconnect.Call(MergeRpc.GateLogin(token, zone)))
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
            using var refused = (A2C_LoginResponse)await authentication.Call(MergeRpc.Login(name, secret));
            if (refused.ErrorCode != ErrorCode.LOGIN_ACCOUNT_NOT_EXIST || !string.IsNullOrEmpty(refused.Token))
                throw new InvalidOperationException($"{check}返回 {refused.ErrorCode}");
            Console.WriteLine($"PASS {check}被拒（LOGIN_ACCOUNT_NOT_EXIST），不签发授权");
        }

        Stage("公开注册");
        var register = await Session.Connect(authAddress, NetworkProtocolType.KCP);
        using var registered = (A2C_RegisterResponse)await register.Call(
            MergeRpc.Register("uninvited_" + Guid.NewGuid().ToString("N")[..10], Guid.NewGuid().ToString("N")));
        if (registered.ErrorCode == 0)
            throw new InvalidOperationException("云端公开注册被受理");
        Console.WriteLine($"PASS 公开注册：云端注册被拒（错误码 {registered.ErrorCode}）");
    }

    /// <summary>
    /// 宿主过旧反例：同一 Gate 会话以空宿主（Application.version 取不到）再开局，部署绑定了最低宿主时须得到 UpgradeHost，
    /// 不建分支、不下发快照；随后用原宿主再开局，分支、确认点与状态摘要都不变（反例没有写档）。
    /// </summary>
    private static async FTask StaleHost(Session gate, string version, string hostVersion, G2C_OpenMergeResponse opened)
    {
        Stage("空宿主开局");
        using (var stale = await MergeRpc.Open(gate, version, host: ""))
        {
            Console.WriteLine($"空宿主开局目标：{Target(stale.Target)}");
            if (stale.Status != MergePlayStatus.VersionMismatch || stale.Target?.Action != MergeVersionAction.UpgradeHost ||
                !string.IsNullOrEmpty(stale.Branch) || stale.Snapshot != null)
                throw new InvalidOperationException($"空宿主开局为状态 {stale.Status}、处置 {stale.Target?.Action}，应为 VersionMismatch、UpgradeHost 且无分支与快照");
            Console.WriteLine("PASS 空宿主开局：处置 UpgradeHost（宿主过旧），状态 VersionMismatch，不建分支、不下发快照");
        }

        Stage("原宿主再开局");
        using var again = await MergeRpc.Open(gate, version, host: hostVersion);
        if (again.Status != MergePlayStatus.Success || again.Branch != opened.Branch ||
            again.Snapshot.ConfirmedSequence != opened.Snapshot.ConfirmedSequence || !again.Snapshot.State.AsSpan().SequenceEqual(opened.Snapshot.State))
            throw new InvalidOperationException($"原宿主再开局为状态 {again.Status}、确认序号 {again.Snapshot?.ConfirmedSequence}，与反例前不一致");
        Console.WriteLine($"PASS 原宿主再开局：分支、确认序号 {again.Snapshot.ConfirmedSequence} 与完整状态字节和反例前一致（反例没有写档）");
    }

    private static string Shown(string? value) => string.IsNullOrEmpty(value) ? "（空）" : value;

    private static string Target(CSMergeVersionTarget? target) => target == null
        ? "服务端目标为空"
        : $"服务端目标 发布号 {Shown(target.ReleaseId)}，代次 {target.Generation}，最低宿主 {Shown(target.MinHostVersion)}，" +
          $"规则 {target.PlayVersion}，处置 {target.Action}";

    /// <summary>显示用：服务器下发的状态摘要前 16 位。</summary>
    private static string Digest(CSMergeSnapshot snapshot) => snapshot.Digest[..16];
}
