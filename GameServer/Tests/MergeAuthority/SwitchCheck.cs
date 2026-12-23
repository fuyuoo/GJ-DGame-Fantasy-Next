using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DGame.Patch;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameplayCandidate;
using GameProto;
using MongoDB.Bson;
using MongoDB.Driver;
using Newtonsoft.Json.Linq;
using static SaveCheck;

/// <summary>
/// 同进程切换验收（#305）：两个在线角色交错提交时，经本机玩法目录激活、撤回同规则的实现。
/// 每批由哪一版执行，看回包目标的发布号与代次（服务端取自执行这一批的版本），并与运维 status 里该版本的诊断和处理数对照。
/// 候选在这里打包签名，验签公钥由 Run-Isolated.ps1 放进玩法目录。
/// </summary>
sealed class SwitchCheck
{
    private const string Channel = "qa-switch";
    private const string CandidateHost = "1.3.0";
    /// <summary>另插入的存档份数，用来让切换前的核对有一定工作量。</summary>
    private const int ExtraSaves = 200;

    private readonly string m_home = Variable("DGAME_GAMEPLAY_ROOT");
    private readonly string m_config = Variable("DGAME_CONFIG_ROOT");
    private readonly string m_base = Variable("DGAME_TARGET_RELEASE");
    private readonly long m_deployed = long.Parse(Variable("DGAME_RELEASE_GENERATION"));
    private readonly int m_pid = int.Parse(Variable("DGAME_MERGE_TEST_AUTHORITY_PID"));
    private readonly string m_repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.."));
    private readonly string m_phase;
    private readonly string m_version;
    private readonly MergeRules m_rules;
    private int m_commands;

    private SwitchCheck(string phase, string version, MergeRules rules)
    {
        m_phase = phase;
        m_version = version;
        m_rules = rules;
    }

    private string Pointer => Path.Combine(m_home, "state/active.json");
    // 重启阶段核对的在线进度，写在玩法目录旁边。
    private string Progress => m_home + ".progress.json";

    public static async FTask Online(Session gateA, long roleA, Session gateB, long roleB, string version, MergeRules rules)
    {
        var check = new SwitchCheck("online", version, rules);
        var a = await check.Open(gateA, roleA);
        var b = await check.Open(gateB, roleB);
        await check.Compatible(a, b);
        await check.Refused(a);
        await check.Repeated(a, b);
        await check.Leave(a, b);
    }

    // 兼容切换：A 的一批（含交付）在写库时被拖住，此时激活修复；这一批由旧版做完，之后全部由新版接手。
    private async FTask Compatible(Play a, Play b)
    {
        var before = await Operate("status");
        var bundled = before["current"]!;
        var instance = (string)before["authorityInstance"]!;
        Require((int)before["pid"]! == m_pid && Identity(bundled) == (m_base, m_deployed, "release") && (string?)bundled["candidate"] == null &&
            (await Save(a.Saves, a.Role))["AuthorityInstance"].AsString == instance,
            $"切换前由随程序的玩法执行（{Describe(bundled)}），权威实例 {instance}，Game PID {m_pid}");
        for (int round = 0; round < 3; round++)
        {
            await Settle(a, a.Prediction.Take(4), m_base, m_deployed);
            await Settle(b, b.Prediction.Take(4), m_base, m_deployed);
        }

        // 走到第一次成功交付：前面的整批确认，交付那条和后面三条作为在途的一批。
        var lead = new List<Step>();
        Step delivery;
        while ((delivery = a.Prediction.Take(1)[0]).Operation.Kind != MergeCommandType.DeliverOrder || delivery.Rejection != 0)
            lead.Add(delivery);
        foreach (var batch in lead.Chunk(Batch))
            await Settle(a, batch, m_base, m_deployed);
        Step[] held = [delivery, .. a.Prediction.Take(3)];
        Step[] queued = a.Prediction.Take(4);

        var template = await Save(b.Saves, b.Role);
        var extras = Enumerable.Range(1, ExtraSaves).Select(index => new BsonDocument(template) { ["_id"] = -(long)index }).ToArray();
        await b.Saves.InsertManyAsync(extras);
        var quiet = new List<double>();
        for (int round = 0; round < 40; round++)
            quiet.Add(await Timed(b));

        Admit("fix-4", 4, "fix");
        await HoldNextWrite(a.Saves, 3000);
        var clock = Stopwatch.StartNew();
        var holding = a.Send(held);
        await Task.Delay(200);
        // 激活前就到了 Game，等在玩家锁外面。
        var waiting = a.Send(queued);
        await Task.Delay(100);

        // 切换期间 B 不停提交。
        bool switching = true;
        var during = new List<double>();
        async FTask Keep()
        {
            while (switching)
                during.Add(await Timed(b));
        }
        var keep = Keep();
        var activated = await Operate("activate", "fix-4");
        var activatedAt = clock.ElapsedMilliseconds;
        switching = false;
        await keep;
        var fix = activated["current"]!;
        var retired = activated["retired"]!.Single();
        Require(Outcome(activated) == "activated" && Identity(fix) == ("fix-4", 4, "test-variant") && (string?)fix["module"] != (string?)bundled["module"] &&
            Identity(retired) == Identity(bundled) && (int)retired["inUse"]! == 1 && !(bool)retired["unloaded"]!,
            $"激活兼容修复：当前版本换成 {Describe(fix)}，换下的版本还有 1 个在途请求、没有卸载；{activated["message"]}");
        await Settle(b, b.Prediction.Take(4), "fix-4", 4);
        using (var old = await holding)
        {
            var releasedAt = clock.ElapsedMilliseconds;
            Require(releasedAt > activatedAt && By(old, m_base, m_deployed) && Confirms(old, held),
                $"激活时在途的一批（序号 {Range(held)}，含交付）由旧版完整做完：{activatedAt} ms 时已激活，{releasedAt} ms 时才回包，回包仍是 {m_base} 代次 {m_deployed}");
        }
        using (var next = await waiting)
            Require(By(next, "fix-4", 4) && Confirms(next, queued) && queued[0].Operation.Sequence == held[^1].Operation.Sequence + 1,
                $"同一玩家激活前就在排队的一批（序号 {Range(queued)}）等旧版写完才执行，由新版接手，序号相接");

        // 当作没收到交付那一批的回包：重发取回原结算，不再写档。
        var saved = (await Save(a.Saves, a.Role)).ToBson();
        using (var resent = await a.Send(held))
            Require(By(resent, "fix-4", 4) && Confirms(resent, held) && held[0].Events.Any(item => item.Kind == MergeEventKind.OrderDelivered) &&
                (await Save(a.Saves, a.Role)).ToBson().AsSpan().SequenceEqual(saved),
                $"丢弃交付的回包后重发：新版返回旧版结算的原拒绝码、原事件和原摘要，存档逐字节不变");
        await b.Saves.DeleteManyAsync(new BsonDocument("_id", new BsonDocument("$lt", 0)));

        var status = await Reclaimed(1);
        var handled = status["current"]!;
        long expected = (long)handled["requests"]!;
        await Settle(a, a.Prediction.Take(2), "fix-4", 4);
        await Settle(b, b.Prediction.Take(2), "fix-4", 4);
        status = await Operate("status");
        Require(Identity(status["current"]!) == ("fix-4", 4, "test-variant") && (long)status["current"]!["requests"]! == expected + 2,
            $"再交错提交两批，诊断为 test-variant 的模块处理数从 {expected} 到 {expected + 2}");
        foreach (var play in new[] { a, b })
        {
            var save = await Save(play.Saves, play.Role);
            using var again = await MergeRpc.Open(play.Gate, m_version, host: CandidateHost);
            Require((int)status["pid"]! == m_pid && (string)status["authorityInstance"]! == instance && save["AuthorityInstance"].AsString == instance &&
                save["Branch"].AsString == play.Branch && again.Branch == play.Branch && play.Prediction.Matches(again.Snapshot) &&
                By(again.Target, "fix-4", 4) && again.Target.MinHostVersion == CandidateHost,
                $"连续性-角色 {(play == a ? "甲" : "乙")}：PID {m_pid}、权威实例、连接和分支都没变，确认到序号 {play.Prediction.Sequence}，完整状态与同版本地重放逐字节相同，目标带候选的最低宿主");
        }
        quiet.Sort();
        during.Sort();
        Console.WriteLine($"切换期间另一玩家的提交耗时：平时 {quiet.Count} 批中位数 {quiet[quiet.Count / 2]:F1} ms、最大 {quiet[^1]:F1} ms；" +
            $"激活期间 {during.Count} 批中位数 {during[during.Count / 2]:F1} ms、最大 {during[^1]:F1} ms；激活本身 {activated["elapsedMs"]} ms");
        // 正常一批约 30 毫秒；上限只用来发现装载或存档核对整段占住 Scene 线程。
        Require(during[^1] < 200, $"激活期间另一玩家没有一批超过 200 ms");
    }

    // 每种失败之后路由、指针都不变，当前版本接着提交。
    private async FTask Refused(Play a)
    {
        var pointer = File.ReadAllBytes(Pointer);
        Admit("same-generation", 4, "base");
        Admit("old-generation", 2, "base");
        Admit("tampered", 20, "base");
        File.AppendAllText(Path.Combine(m_home, "candidates/tampered/config/tbgameconfig.bytes"), "x");
        using var stranger = RSA.Create(2048);
        Admit("stranger", 20, "base", key: stranger);
        Admit("rules", 20, "base", row => row.EmitterStaminaCost++);
        Admit("unrestorable", 20, "unrestorable");
        foreach (var (command, outcome, code, check) in new (string, string, int, string)[]
        {
            (Command("activate", "fix-4"), "already-active", 0, "重复激活当前候选"),
            (Command("activate", "same-generation"), "rejected", (int)CandidateFailure.Stale, "代次已被使用"),
            (Command("activate", "old-generation"), "rejected", (int)CandidateFailure.Stale, "旧代次"),
            (Command("withdraw", generation: 4), "rejected", (int)CandidateFailure.Stale, "用旧代次撤回"),
            (Command("activate", "missing"), "rejected", (int)CandidateFailure.Content, "准入目录里没有"),
            (Command("activate", "../state"), "rejected", (int)CandidateFailure.Content, "指向准入目录以外"),
            (Command("activate", "tampered"), "rejected", (int)CandidateFailure.Content, "文件被改"),
            (Command("activate", "stranger"), "rejected", (int)CandidateFailure.Source, "别人的签名"),
            (Command("activate", "rules"), "rejected", (int)CandidateFailure.Version, "规则不同"),
            (Command("activate", "unrestorable"), "rejected", (int)CandidateFailure.Restore, "读不出现有存档"),
            (Command("restart"), "rejected", 2, "未知动作"),
            ("{\"action\":", "rejected", 2, "命令文件不完整")
        })
        {
            var result = await Execute(command);
            Require(Outcome(result) == outcome && (int)result["code"]! == code && Identity(result["current"]!) == ("fix-4", 4, "test-variant") &&
                File.ReadAllBytes(Pointer).AsSpan().SequenceEqual(pointer), $"{check}：{outcome}（{code}），路由与激活指针不变；{result["message"]}");
            await Settle(a, a.Prediction.Take(1), "fix-4", 4);
        }
        Require(true, "每次失败之后当前版本都接着确认了一条");
    }

    // 撤回到随程序的玩法，再反复激活和撤回；旧上下文全部回收，候选文件都还在。
    private async FTask Repeated(Play a, Play b)
    {
        var withdrawn = await Operate("withdraw", generation: 5);
        Require(Outcome(withdrawn) == "withdrawn" && Identity(withdrawn["current"]!) == (m_base, 5, "release"),
            $"撤回兼容修复：以代次 5 回到 {Describe(withdrawn["current"]!)}；{withdrawn["message"]}");
        await Settle(a, a.Prediction.Take(4), m_base, 5);
        await Settle(b, b.Prediction.Take(4), m_base, 5);
        var again = await Operate("withdraw", generation: 6);
        Require(Outcome(again) == "rejected" && (int)again["code"]! == 2 && Identity(again["current"]!) == (m_base, 5, "release"),
            $"撤回后没有再上一版：{again["message"]}");

        const int rounds = 4;
        long generation = 5;
        for (int round = 0; round < rounds; round++)
        {
            var name = $"fix-{++generation}";
            Admit(name, generation, "fix");
            Require(Outcome(await Operate("activate", name)) == "activated", $"第 {round + 2} 次激活（代次 {generation}）");
            await Settle(a, a.Prediction.Take(4), name, generation);
            await Settle(b, b.Prediction.Take(4), name, generation);
            Require(Outcome(await Operate("withdraw", generation: ++generation)) == "withdrawn", $"第 {round + 2} 次撤回（代次 {generation}）");
            await Settle(b, b.Prediction.Take(4), m_base, generation);
            await Settle(a, a.Prediction.Take(4), m_base, generation);
        }
        int switches = 2 + 2 * rounds;
        var status = await Reclaimed(switches);
        Require((int)status["pid"]! == m_pid && Directory.GetDirectories(Path.Combine(m_home, "candidates"), "fix-*").Length == rounds + 1,
            $"同一进程（PID {m_pid}）共换版 {switches} 次，换下的 {switches} 个上下文都经弱引用确认回收，候选目录都还在");
    }

    // 最后停在一个候选上，留给重启阶段核对。
    private async FTask Leave(Play a, Play b)
    {
        Admit("fix-20", 20, "fix");
        Require(Outcome(await Operate("activate", "fix-20")) == "activated", "重启前停在候选 fix-20（代次 20）");
        await Settle(a, a.Prediction.Take(4), "fix-20", 20);
        await Settle(b, b.Prediction.Take(4), "fix-20", 20);
        var progress = new JObject();
        foreach (var play in new[] { a, b })
        {
            using var opened = await MergeRpc.Open(play.Gate, m_version, host: CandidateHost);
            Require(opened.Status == MergePlayStatus.Success && play.Prediction.Matches(opened.Snapshot),
                $"全部切换之后角色 {(play == a ? "甲" : "乙")}确认到序号 {play.Prediction.Sequence}，完整状态与同版本地重放逐字节相同，每条只结算一次");
            progress[$"{play.Role}"] = $"{opened.Snapshot.ConfirmedSequence} {opened.Snapshot.Digest}";
        }
        File.WriteAllText(Progress, progress.ToString());
    }

    /// <summary>重启后装回激活指针记录的版本，进度不变，仍可撤回。</summary>
    public static async FTask Restarted(Session gateA, long roleA, Session gateB, long roleB, string version, MergeRules rules)
    {
        var check = new SwitchCheck("restarted", version, rules);
        var status = await check.Operate("status");
        Require((int)status["pid"]! == check.m_pid && Identity(status["current"]!) == ("fix-20", 20, "test-variant") && (string?)status["current"]!["candidate"] == "fix-20",
            $"重启后（PID {check.m_pid}）按激活指针装回 {Describe(status["current"]!)}，而不是随程序的玩法");
        var progress = JObject.Parse(File.ReadAllText(check.Progress));
        var plays = new List<Play>();
        foreach (var (gate, role) in new[] { (gateA, roleA), (gateB, roleB) })
        {
            var play = await check.Open(gate, role);
            using var opened = await MergeRpc.Open(gate, version, host: CandidateHost);
            Require(By(opened.Target, "fix-20", 20) && $"{opened.Snapshot.ConfirmedSequence} {opened.Snapshot.Digest}" == (string?)progress[$"{role}"],
                $"重启后确认序号与摘要不变（{opened.Snapshot.ConfirmedSequence}），目标发布号与代次同激活的候选");
            await check.Settle(play, play.Prediction.Take(4), "fix-20", 20);
            plays.Add(play);
        }
        var withdrawn = await check.Operate("withdraw", generation: 21);
        Require(Outcome(withdrawn) == "withdrawn" && Identity(withdrawn["current"]!) == (check.m_base, 21, "release"), "重启后仍可撤回到激活前的版本");
        // 换版后还没有新请求时就要能回收：请求结束后不许有谁还记着上一次用的版本。
        await check.Reclaimed(1);
        foreach (var play in plays)
            await check.Settle(play, play.Prediction.Take(4), check.m_base, 21);
        Require(true, "撤回后两个角色都由随程序的玩法接着确认");
    }

    private async FTask<Play> Open(Session gate, long role)
    {
        using var opened = await MergeRpc.Open(gate, m_version, host: CandidateHost);
        if (opened.Status != MergePlayStatus.Success)
            throw new InvalidOperationException($"切换-开局返回 {opened.Status}");
        return new Play(gate, role, m_version, opened.Branch, new Prediction(m_rules, opened), await Collection("MergeSaveData", role));
    }

    // 一批的确认与本地重放一致，并且由指定的版本执行。
    private async FTask Settle(Play play, Step[] steps, string release, long generation)
    {
        using var confirmed = await play.Send(steps);
        if (!By(confirmed, release, generation) || !Confirms(confirmed, steps))
        {
            throw new InvalidOperationException($"切换-序号 {Range(steps)} 应由 {release} 代次 {generation} 确认，实际 {confirmed.Status}，" +
                $"{confirmed.Target?.ReleaseId} 代次 {confirmed.Target?.Generation}，确认到 {confirmed.Sequence}");
        }
    }

    // 提交两条并计时，由哪一版执行都可以。
    private static async FTask<double> Timed(Play play)
    {
        var steps = play.Prediction.Take(2);
        var watch = Stopwatch.StartNew();
        using var confirmed = await play.Send(steps);
        var elapsed = watch.Elapsed.TotalMilliseconds;
        return Confirms(confirmed, steps) ? elapsed : throw new InvalidOperationException($"切换-序号 {Range(steps)} 没有按预期确认：{confirmed.Status}");
    }

    private static bool By(G2C_MergeCommandResponse response, string release, long generation) => By(response.Target, release, generation);

    private static bool By(CSMergeVersionTarget? target, string release, long generation)
        => target is { Action: MergeVersionAction.Continue } && target.ReleaseId == release && target.Generation == generation;

    // 等到累计回收 count 个版本，且没有剩下的。
    private async FTask<JObject> Reclaimed(int count)
    {
        for (int attempt = 0; attempt < 30; attempt++)
        {
            var status = await Operate("status");
            if ((int)status["reclaimed"]! == count && !status["retired"]!.Any())
            {
                Require(true, $"换下的 {count} 个版本已卸载，弱引用确认上下文已回收");
                return status;
            }
        }
        throw new InvalidOperationException($"切换-换下的版本没有全部回收：{await Operate("status")}");
    }

    private FTask<JObject> Operate(string action, string candidate = "", long generation = 0) => Execute(Command(action, candidate, generation));

    private static string Command(string action, string candidate = "", long generation = 0)
    {
        var command = new JObject { ["action"] = action };
        if (candidate.Length > 0)
            command["candidate"] = candidate;
        if (generation > 0)
            command["generation"] = generation;
        return command.ToString();
    }

    // 与运维脚本相同的做法：命令先写成别的扩展名再改名，等结果文件出现。
    private async FTask<JObject> Execute(string command)
    {
        var id = $"{m_phase}-{++m_commands:D3}";
        var path = Path.Combine(m_home, "commands", id);
        File.WriteAllText(path + ".tmp", command);
        File.Move(path + ".tmp", path + ".json");
        var result = Path.Combine(m_home, "state/results", id + ".json");
        for (int waited = 0; !File.Exists(result); waited += 20)
        {
            if (waited > 20000)
                throw new InvalidOperationException($"切换-20 秒内没有命令 {id} 的结果：{command}");
            await Task.Delay(20);
        }
        return JObject.Parse(File.ReadAllText(result));
    }

    // 打一个候选放进准入目录。module：base 为正式模块，fix 为同规则、诊断不同的实现，unrestorable 读不出存档。
    private void Admit(string name, long generation, string module, Action<GameConfig>? change = null, RSA? key = null)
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
            config = m_home + $".config-{name}";
            Directory.CreateDirectory(config);
            foreach (var file in Directory.EnumerateFiles(m_config, "*.bytes"))
                File.Copy(file, Path.Combine(config, Path.GetFileName(file)));
            var row = new TbGameConfig(ConfigSystem.CreateLoader(config)("tbgameconfig")).Data;
            change(row);
            File.WriteAllBytes(Path.Combine(config, "tbgameconfig.bytes"), LubanRowWriter.One(row, GameConfig.DeserializeGameConfig));
        }

        var staging = m_home + $".staging-{name}";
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
        Directory.Move(staging, Path.Combine(m_home, "candidates", name));
    }

    // 下一次写存档在 MongoDB 里停住 milliseconds 毫秒再执行，只生效一次。
    private static async FTask HoldNextWrite(IMongoCollection<BsonDocument> saves, int milliseconds)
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

    private static string Outcome(JObject result) => (string)result["outcome"]!;

    private static (string Release, long Generation, string Diagnostic) Identity(JToken version)
        => ((string)version["release"]!, (long)version["generation"]!, (string)version["diagnostic"]!);

    private static string Describe(JToken version) => $"{version["release"]} 代次 {version["generation"]}，诊断 {version["diagnostic"]}，模块 {version["module"]}";

    private static string Range(Step[] steps) => $"{steps[0].Operation.Sequence}–{steps[^1].Operation.Sequence}";

    private static string Variable(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"缺少环境变量 {name}");

    private static void Require(bool condition, string check)
    {
        if (!condition)
            throw new InvalidOperationException($"同进程切换-{check}");
        Console.WriteLine($"PASS 同进程切换-{check}");
    }
}
