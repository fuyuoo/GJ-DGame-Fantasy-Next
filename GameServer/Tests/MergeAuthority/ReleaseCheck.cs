using System.Security.Cryptography;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameplayCandidate;
using Gameplay;
using MongoDB.Bson;
using MongoDB.Driver;
using Newtonsoft.Json.Linq;
using static GameplayOperator;
using static SaveCheck;

/// <summary>
/// 规则切换的放行验收（#308）：核对客户端清单、冻结与复检、整批生效、没登录的角色之后切换、撤回保留新进度、不可逆时拒绝，
/// 以及每个中断点的恢复。原规则和部署的相同，先打成候选激活；中断用数据库故障点停住某一次写入再杀掉权威 Game 造成；
/// 预期由共享规则在本地重放得到，持久结果直接读隔离 MongoDB。
/// </summary>
/// <param name="login">用账号后缀登录 Gate，第二个参数为是否先注册。</param>
sealed partial class ReleaseCheck(string version, MergeRules rules, Func<string, bool, FTask<(Session Gate, long Role)>> login)
{
    private const string Capable = "settle-1";
    private const int Failed = 1, Rejected = 2, Cancelled = 3, Interrupted = 4;
    private const int AllSettled = 2, Committed = 4, Effective = 5;

    /// <summary>一套规则和它在服务端的发布号。</summary>
    private sealed record Side(string Release, string Play, MergeRules Rules)
    {
        public string Digest(byte[] state, long sequence) => MergeGame.Restore(Rules, state).ComputeStateDigest(sequence);
    }

    private sealed class Player(string name, string suffix)
    {
        public string Name { get; } = name;
        public string Suffix { get; } = suffix;
        public Session Gate = null!;
        public long Role;
        public string Branch = "";
        public Prediction Prediction = null!;
        public long Confirmed;
        public string Digest = "";
        /// <summary>服务器已确认的完整状态。</summary>
        public byte[] State = [];
    }

    private readonly GameplayOperator m_operator = new("release");
    /// <summary>部署的发布号，执行随程序的玩法时报的就是它。</summary>
    private static readonly string Bundled = Variable("DGAME_TARGET_RELEASE");
    private readonly Side m_old = new("base-41", version, rules);
    private readonly Dictionary<string, Player> m_players = [];
    private AuthorityProcess m_authority = null!;
    private IMongoCollection<BsonDocument> m_saves = null!;
    private IMongoCollection<BsonDocument> m_batches = null!;
    // 正在执行的规则和代次，与这一批的目标。
    private Side m_now = null!;
    private long m_current;
    private Side m_target = null!;
    private long m_generation;
    // rules-50 相对原规则改了什么；甲结清时那台旧设备手里的确认点。
    private Action<GameProto.GameConfig> m_changeRules = null!;
    private Player m_oldDevice = null!;

    public async FTask Run()
    {
        m_authority = new AuthorityProcess(m_operator.Home);
        try
        {
            await Prepare();
            await Refused();
            await RevokedWhileReleasing();
            await Upgraded();
            await Replayed();
            await AskedWithALaterGeneration();
            await BegunThenReplaced();
            await WithdrawnTwice();
            await Withdrawn();
            await Irreversible();
            await WriteFailures();
            await Killed();
            await ReleasedAgainWhileFrozen();
            await BegunButNotAdvanced();
            await BegunTwice();
            await NoticeLost();
            await CancelledButNotAnnounced();
            await RedeployedWhileSettled();
            await RedeployedAfterCommit();
            await SupersededPointer();
            await Startups();
        }
        finally
        {
            // 失败时也要停：它拿着本进程的标准输出，不停的话 Run-Isolated.ps1 一直等不到结尾。
            m_authority.Kill();
        }
    }

    private Player this[string name] => m_players[name];
    private Player[] Active => [this["甲"], this["乙"], this["丙"]];

    private async FTask Prepare()
    {
        // 前面的阶段停在某个候选上；先撤回，从随程序的玩法开始。
        var status = await m_operator.Operate("status");
        if ((string?)status["current"]!["candidate"] != null)
            status = await m_operator.Operate("withdraw", generation: 40);
        Enter(m_old with { Release = Bundled }, Current(status).Generation);
        Require(Current(status).Release == Bundled && (string?)status["current"]!["candidate"] == null, $"开始时执行随程序的玩法 {Bundled}（代次 {m_current}）");
        foreach (var (name, suffix) in new[]
        {
            ("甲", "_ra"), ("乙", "_rb"), ("丙", "_rc"), ("丁", "_rd"), ("戊", "_re"), ("己", "_rf"), ("坏档", "_rg"), ("无来历", "_rh"), ("辛", "_rk")
        })
        {
            var player = new Player(name, suffix);
            m_players[name] = player;
            (player.Gate, player.Role) = await login(suffix, true);
            using var opened = await Open(player, "", m_now);
            Adopt(player, opened);
            await Play(player, 4);
        }
        m_saves = await Collection("MergeSaveData", this["甲"].Role);
        m_batches = m_saves.Database.GetCollection<BsonDocument>("MergeSwitchBatch");
        var broken = (await Save(m_saves, this["坏档"].Role))["State"].AsByteArray;
        await Set(this["坏档"], "State", broken[..(broken.Length / 2)]);
        await Set(this["无来历"], "PlayVersion", "merge-unknown");
        // 新规则多扣体力，背包上限降到现有存档刚好放得下：之后再扩一格，新规则就读不出。
        var slots = (await m_saves.Find(new BsonDocument("PlayVersion", version)).ToListAsync()).Where(save => save["_id"] != this["坏档"].Role)
            .Max(save => MergeGame.Restore(rules, save["State"].AsByteArray).State.BackpackCapacity);
        m_changeRules = row => (row.EmitterStaminaCost, row.BackpackMaxSlots) = (row.EmitterStaminaCost + 1, slots);
        m_target = AdmitRules("rules-50", 50, m_changeRules);

        await RefusedWhileBundled("rules-50", 50);
        m_operator.Admit(m_old.Release, 41, "base");
        Require(Outcome(await m_operator.Operate("activate", m_old.Release)) == "activated", $"把当前规则打包成候选 {m_old.Release} 并激活");
        Enter(m_old, 41);
    }

    // 还不能放行，或客户端清单和目标对不上：批次留在原处，原规则不变，补齐后仍可放行。
    private async FTask Refused()
    {
        var early = await m_operator.Execute(ReleaseCommand(50, "client-rules-50"));
        Require((int)early["code"]! == Rejected, $"不能放行-没有这一批：{early["message"]}");
        await Reopen(this["甲"]);
        using (var alone = await Claim(this["甲"], this["甲"].Confirmed, generation: 50))
            Require(alone.Disposition == MergeSettleDisposition.NotYet && alone.State == null, "没有批次时声明已结清：仍答还没结清");
        await Begin("rules-50", 50, [.. Active, this["己"]]);
        var unsettled = await m_operator.Execute(ReleaseCommand(50, "client-rules-50"));
        Require((int)unsettled["code"]! == Rejected && State(unsettled) == "Settling", $"不能放行-还有人没结清：{unsettled["message"]}");

        // 甲没有队列；乙还有三步，补完才结清；丙冷登录且没有队列，走权威恢复。
        await Settle(this["甲"]);
        var b = this["乙"];
        await Resume(b);
        var queue = b.Prediction.Take(3);
        using (await Claim(b, b.Confirmed + 3)) { }
        using (var confirmed = await Send(b, queue, m_now))
            Require(Confirms(confirmed, queue), "乙补完声明过的三步，正常结清");
        Confirm(b, queue);
        await Settle(this["丙"], MergeSwitchEntry.ColdLogin);
        await Settle(this["己"]);
        await UntilState("AllSettled");

        using var stranger = RSA.Create(2048);
        m_operator.AdmitClient("other-rules", version);
        m_operator.AdmitClient("other-protocol", m_target.Play, data => data["protocol"]!["outer"] = "other");
        m_operator.AdmitClient("old-host", m_target.Play, data => data["host"]!["client"]!["bundleVersion"] = "1.0");
        m_operator.AdmitClient("other-environment", m_target.Play, data => data["environment"] = "other");
        m_operator.AdmitClient("stranger", m_target.Play, key: stranger);
        var before = await AllSaves();
        foreach (var (client, code, check) in new[]
        {
            ("missing", CandidateFailure.Content, "客户端清单还没备好（一端发布失败）"), ("other-rules", CandidateFailure.Version, "客户端规则不是目标"),
            ("other-protocol", CandidateFailure.Host, "客户端协议不同"), ("old-host", CandidateFailure.Host, "客户端安装包过旧"),
            ("other-environment", CandidateFailure.Source, "别的环境的客户端"), ("stranger", CandidateFailure.Source, "别人签名的客户端清单")
        })
        {
            var refused = await m_operator.Execute(ReleaseCommand(50, client));
            Require((int)refused["code"]! == (int)code && State(refused) == "AllSettled" && Current(refused) == (m_old.Release, m_current),
                $"不能放行-{check}（{(int)code}）：{refused["message"]}");
        }
        Require(await BatchState(50) == AllSettled && Same(before, await AllSaves()),
            "每次被拒之后批次仍在等待放行，全部存档逐字节不变");
    }

    // 三人已结清，放行复检途中己的邀请被撤销：整批取消，谁都没有切换，已关的分支仍关着，仍受邀的按原规则开新分支。
    private async FTask RevokedWhileReleasing()
    {
        var (a, f) = (this["甲"], this["己"]);
        await Relogin(a);
        await Resettled(a);
        SwitchNotifyHandler.Received.Clear();
        var account = (await m_saves.Database.GetCollection<BsonDocument>("PlayerData").Find(new BsonDocument("_id", f.Role)).FirstAsync())["AccountID"].ToInt64();
        // 逐份复检合计拖到 3 秒左右；再长，Gate 会因空闲关掉测试会话。
        await SlowReads(m_saves, 3000 / (int)await m_saves.CountDocumentsAsync(new BsonDocument()));
        var id = m_operator.Issue(ReleaseCommand(50, "client-rules-50"));
        await UntilFrozen(a);
        var (fresh, _) = await login("_ri", true);
        using (var refused = await MergeRpc.Open(fresh, version, release: Capable, host: CandidateHost))
            Require(IsFrozen(refused), "冻结期间：已结清的角色和新角色都不能开局，处置为稍后重连");
        await m_saves.Database.GetCollection<BsonDocument>("AccountRevocation").InsertOneAsync(
            new BsonDocument { { "_id", account }, { "RevokedAt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, { "ConfirmedAt", 0L } });
        var result = await m_operator.Result(id);
        await Clear(m_saves);
        Require((int)result["code"]! == Cancelled && ((string)result["message"]!).Contains("撤销") && !result["switch"]!.HasValues && Current(result) == (m_old.Release, m_current) &&
            await BatchState(50) == 3 && await CountOn(m_target.Play) == 0, $"复检途中撤销己的邀请：{result["message"]}");
        Require((await Notice(a, MergeSettleDisposition.BatchCancelled)).Generation == 50, "甲收到本批取消");
        using (var late = await Send(a, a.Prediction.Take(1), m_now))
            Require(late.Status == MergePlayStatus.BranchClosed, "取消后甲的已关分支仍不能写");
        using (var stale = await Claim(a, a.Confirmed))
            Require(stale.Disposition == MergeSettleDisposition.BatchCancelled, "旧通知那一代再声明：答批次已取消");
        await Until("撤销确认", async () => (await m_saves.Database.GetCollection<BsonDocument>("AccountRevocation").Find(new BsonDocument("_id", account)).FirstAsync())["ConfirmedAt"].ToInt64() > 0);
        await CheckAll("批次取消后");
    }

    // 再来一批并生效：甲正常结清、乙补交、丙权威恢复；戊标记不必等却在放行前上线；丁一直没登录。
    private async FTask Upgraded()
    {
        var (a, c, d, e) = (this["甲"], this["丙"], this["丁"], this["戊"]);
        await Begin("rules-50", 51, Active);
        await Settle(a);
        await Settle(this["乙"]);
        await Settle(c, MergeSwitchEntry.ColdLogin);
        await UntilState("AllSettled");

        // 戊开局那次写档停在数据库里，此时放行：等它写完，发现又有人没结清，不放行也不取消。
        await Relogin(e);
        await HoldNextWrite(m_saves, 1500);
        var opening = Open(e, "", m_now);
        await Task.Delay(300);
        var waited = await m_operator.Execute(ReleaseCommand(51, "client-rules-50"));
        using (var opened = await opening)
        {
            Require((int)waited["code"]! == Rejected && (long)waited["elapsedMs"]! >= 800 && opened.Status == MergePlayStatus.Success && Settling(opened.Target),
                $"放行时有在途写入：等了 {waited["elapsedMs"]} ms 到它落盘再判断；{waited["message"]}");
            Adopt(e, opened);
        }
        using (await Claim(e, e.Confirmed)) { }
        await UntilState("AllSettled");

        Player[] settled = [.. Active, e];
        foreach (var player in settled)
            await Relogin(player);
        foreach (var player in settled)
            await Resettled(player);
        SwitchNotifyHandler.Received.Clear();
        var before = await AllSaves();
        var instance = (string)(await m_operator.Operate("status"))["authorityInstance"]!;
        var result = await m_operator.Execute(ReleaseCommand(51, "client-rules-50"));
        var pointer = JObject.Parse(File.ReadAllText(m_operator.Pointer));
        Require((int)result["code"]! == 0 && Outcome(result) == "effective" && Current(result) == ("rules-50", 51) && (string)result["current"]!["playVersion"]! == m_target.Play &&
            (int)result["pid"]! == m_authority.Pid && (string)result["authorityInstance"]! == instance && !result["switch"]!.HasValues &&
            (long)pointer["generation"]! == 51 && (string)pointer["playVersion"]! == m_target.Play, $"同一进程里整批生效：{result["message"]}");
        var batch = await m_batches.Find(new BsonDocument("_id", 51L)).FirstAsync();
        Require(batch["State"] == Effective && batch["ClientRelease"] == "client-rules-50" && batch["SourceRelease"] == m_old.Release, "批次记下核对过的客户端发布号和原规则的内容");

        var after = await AllSaves();
        foreach (var player in settled)
        {
            var save = await Save(m_saves, player.Role);
            var record = save["Switch"].AsBsonDocument;
            Require(save["PlayVersion"] == m_target.Play && save["State"].AsByteArray.AsSpan().SequenceEqual(player.State) && save["ConfirmedSequence"].ToInt64() == player.Confirmed &&
                save["Branch"] == "" && record["PlayVersion"] == version && record["ConfirmedDigest"] == m_old.Digest(player.State, player.Confirmed) &&
                record["TargetDigest"] == m_target.Digest(player.State, player.Confirmed) && record["TargetDigest"] != record["ConfirmedDigest"],
                $"{player.Name}的存档切到目标规则：状态逐字节不变、确认点 {player.Confirmed} 不变，摘要按目标规则重算，原规则的摘要还在记录里");
        }
        var moved = settled.Select(player => player.Role).ToHashSet();
        Require(before.Where(item => !moved.Contains(item.Key)).All(item => after[item.Key].AsSpan().SequenceEqual(item.Value)), "没登录、已撤销、读不出和没有来历的存档都没有动");
        var old = result["oldRules"]!.Single(item => (string)item["playVersion"]! == version);
        Require((int)old["roles"]! == before.Count - settled.Length - 1 - await RevokedCount() && (string)old["content"]!["release"]! == m_old.Release,
            $"还有 {old["roles"]} 份存档停在原规则，结果里写明要保留 {old["content"]!["release"]}");
        foreach (var player in settled)
        {
            var notice = await Notice(player, MergeSettleDisposition.TargetEffective);
            Require(notice.Generation == 51 && notice.Action == MergeVersionAction.UpdateRelogin && notice.TargetRelease == "rules-50" && notice.Confirmed == player.Confirmed &&
                notice.Pending == (player == c), $"{player.Name}收到目标已生效，{(player == c ? "并得知未确认部分作废" : "没有作废的操作")}");
        }

        // 还没更新的旧客户端：只能被拒，或重复得到结清结果。
        using (var late = await Send(a, a.Prediction.Take(1), m_old))
            Require(late.Status == MergePlayStatus.VersionMismatch && late.Target is { Action: MergeVersionAction.UpdateRelogin, Generation: 51, ReleaseId: "rules-50" } && late.Rejections.Count == 0,
                "旧规则的迟到操作：要求更新后重登，没有结算");
        using (var forged = await MergeRpc.SubmitBatch(a.Gate, m_target.Play, a.Branch, a.Prediction.Take(1)[0].Operation with { Sequence = a.Confirmed + 1 }))
            Require(forged.Status == MergePlayStatus.BranchClosed, "把版本改成目标规则、仍用旧分支提交：分支已关闭");
        using (var reopened = await Open(a, "", m_old))
            Require(reopened.Status == MergePlayStatus.VersionMismatch && reopened.Snapshot == null && reopened.Target.Action == MergeVersionAction.UpdateRelogin, "旧规则的客户端再开局：没有快照，要求更新后重登");
        Require((await Save(m_saves, a.Role)).ToBson().AsSpan().SequenceEqual(after[a.Role]), "这些旧请求之后甲的存档逐字节不变");
        var oldClient = new Player("甲的旧设备", a.Suffix) { Role = a.Role, Branch = a.Branch, Confirmed = a.Confirmed, Digest = a.Digest };

        var changed = m_target;
        Enter(m_target, 51);
        await CheckAll("生效后", tap: true);
        await Reopen(e);
        await Play(e, 2);
        m_oldDevice = oldClient;
        (oldClient.Gate, _) = await login(a.Suffix, false);
        using (var again = await Claim(oldClient, oldClient.Confirmed, target: changed, generation: 51, side: m_old))
            Require(again.Disposition == MergeSettleDisposition.TargetEffective && again.State.ConfirmedSequence == oldClient.Confirmed && again.State.ConfirmedDigest == oldClient.Digest &&
                again.State.PlayVersion == version && !again.State.HasPendingQueue && a.Confirmed > oldClient.Confirmed,
                $"甲在新规则下到了 {a.Confirmed}，旧设备再问那一代：目标已生效，仍是结清时的确认点 {oldClient.Confirmed}");

        // 没登录的丁：这时上线，按同样检查切换，和这次开局同一次写入。
        await Relogin(d);
        using (var waiting = await Claim(d, d.Confirmed + 2, target: changed, generation: 51, side: m_old))
            Require(waiting.Disposition == MergeSettleDisposition.TargetEffective && waiting.State.HasPendingQueue, "丁还停在原规则，带着旧队列问：目标已生效，未确认部分作废");
        await Reopen(d);
        var adopted = (await Save(m_saves, d.Role))["Switch"].AsBsonDocument;
        Require(adopted["Reason"] == 4 && adopted["Stage"] == 5 && adopted["PlayVersion"] == version && adopted["Generation"].ToInt64() == 51 &&
            adopted["TargetDigest"] == d.Digest, "丁下次开局时切换，记作没登录时生效的权威恢复，不算正常结清");
        await Play(d, 3);
        foreach (var name in new[] { "坏档", "无来历" })
        {
            var player = this[name];
            await Relogin(player);
            var saved = (await Save(m_saves, player.Role)).ToBson();
            using var opened = await Open(player, "", m_now);
            Require(opened.Status == MergePlayStatus.SaveUnavailable && opened.Snapshot == null && (await Save(m_saves, player.Role)).ToBson().AsSpan().SequenceEqual(saved),
                $"{name}：开局明确失败，没有用空档替换，原档逐字节不变");
        }
        Require((await Save(m_saves, this["己"].Role))["PlayVersion"] == version, "已撤销的己留在原规则，没有切换");
        var newcomer = new Player("新角色", "_rj");
        (newcomer.Gate, newcomer.Role) = await login(newcomer.Suffix, true);
        using (var opened = await Open(newcomer, "", m_now))
        {
            Require(opened.Status == MergePlayStatus.Success && opened.Snapshot.ConfirmedSequence == 0 && opened.PlayVersion == m_now.Play, "新角色直接按目标规则开局");
            Adopt(newcomer, opened);
        }
        await Play(newcomer, 3);
        m_players[newcomer.Name] = newcomer;
        // 换下的原规则、为丁临时装回的原规则都已回收：没有静态引用，需要时还能再装。
        await Reclaimed();
    }

    // 过期清单、旧代次、重复命令都不起作用。
    private async FTask Replayed()
    {
        var pointer = File.ReadAllBytes(m_operator.Pointer);
        m_operator.Admit("stale", 45, "base");
        foreach (var (command, code, check) in new[]
        {
            (ReleaseCommand(51, "client-rules-50"), 0, "重复放行已生效的一批"), (Command("cancel", generation: 51), Rejected, "取消已生效的一批"),
            (Command("activate", "stale"), (int)CandidateFailure.Stale, "激活过期清单"), (SwitchCommand("stale", 52, []), (int)CandidateFailure.Stale, "按名字切到过期清单"),
            (SwitchCommand("rules-50", 52, []), (int)CandidateFailure.Stale, "重放当前规则自己的清单"), (SwitchCommand("", 51, []), (int)CandidateFailure.Stale, "用旧代次撤回"),
            (Command("withdraw", generation: 52), Rejected, "同规则的撤回跨不过规则切换")
        })
        {
            var result = await m_operator.Execute(command);
            Require((int)result["code"]! == code && Current(result) == ("rules-50", 51) && File.ReadAllBytes(m_operator.Pointer).AsSpan().SequenceEqual(pointer) && !result["switch"]!.HasValues,
                $"重放-{check}（{code}）：{result["message"]}");
        }
        await Reopen(this["甲"]);
        await Play(this["甲"], 1);
    }

    // 撤回：更高代次的又一批切换，目标是原规则的候选，新规则下的进度留着。
    private async FTask Withdrawn()
    {
        m_target = m_old;
        m_operator.AdmitClient("client-old", version);
        Player[] all = [.. Active, this["丁"], this["戊"], this["新角色"]];
        var gained = all.ToDictionary(player => player.Name, player => player.Confirmed);
        await Begin("", 60, all);
        foreach (var player in all)
            await Settle(player);
        await Release("client-old");
        await CheckAll("撤回后", tap: true);
        foreach (var name in new[] { "丁", "戊", "新角色" })
        {
            await Reopen(this[name]);
            await Play(this[name], 2);
        }
        Require(all.All(player => player.Confirmed > gained[player.Name]) && gained["甲"] > 0, "撤回后每个角色都从新规则下的最后确认点接着玩，新得的进度一步不少");
        await Reclaimed();
    }

    // 预检之后又提交了一笔，目标规则读不出这个状态：放行复检不过，整批取消；再发起时预检直接拒绝。
    private async FTask Irreversible()
    {
        m_target = Rules("rules-50");
        var b = this["乙"];
        await Begin("", 61, Active);
        await Settle(this["甲"]);
        await Resume(b);
        var expands = new List<Step>();
        while (MergeGame.Restore(m_now.Rules, b.Prediction.State).State.BackpackCapacity <= m_target.Rules.Settings.BackpackMaxSlots)
            expands.Add(b.Prediction.Do(MergeCommand.ExpandBag()));
        using (var confirmed = await Send(b, expands, m_now))
            Require(expands.All(step => step.Rejection == 0) && Confirms(confirmed, expands), $"预检通过之后，乙在原规则下把背包扩到超出目标规则的上限（{m_target.Rules.Settings.BackpackMaxSlots}）");
        Confirm(b, [.. expands]);
        await Settle(b);
        await Settle(this["丙"]);
        await UntilState("AllSettled");
        var before = await AllSaves();
        var result = await m_operator.Execute(ReleaseCommand(61, "client-rules-50"));
        Require((int)result["code"]! == Cancelled && ((string)result["message"]!).Contains("专门迁移") && await BatchState(61) == 3 && Current(result) == (m_old.Release, m_current) &&
            Same(before, await AllSaves()), $"复检按最终确认点拒绝，整批取消，存档逐字节不变：{result["message"]}");
        await CheckAll("复检不过取消后");
        var refused = await m_operator.Execute(SwitchCommand("", 62, await Others(Active)));
        Require((int)refused["code"]! == (int)CandidateFailure.Restore && ((string)refused["message"]!).Contains("专门迁移") && !refused["switch"]!.HasValues && Current(refused) == (m_old.Release, m_current),
            $"再次发起：预检就拒绝，保留当前规则和存档：{refused["message"]}");
        foreach (var player in Active)
            await Play(player, 1);
    }

    // 放行途中写库、写指针失败，进程还在：提交之前失败就退回等待放行，提交之后自动补完，期间谁都进不来。
    private async FTask WriteFailures()
    {
        m_target = AdmitRules("rules-70", 70, row => row.EmitterStaminaCost += 2);
        var a = this["甲"];
        await BeginSettled("rules-70", 70);
        var before = await AllSaves();
        var pointer = File.ReadAllBytes(m_operator.Pointer);
        await RefuseWrites(m_batches, 0);
        var failed = await m_operator.Execute(ReleaseCommand(70, Client));
        await Clear(m_saves);
        Require((int)failed["code"]! == Interrupted, $"提交那次写库失败：{failed["message"]}");
        await Until("解除冻结", async () => { using var opened = await Open(a, "", m_now); return !IsFrozen(opened) && Settling(opened.Target); });
        Require(await BatchState(70) == AllSettled && Same(before, await AllSaves()) && File.ReadAllBytes(m_operator.Pointer).AsSpan().SequenceEqual(pointer),
            "没有提交成：批次回到等待放行，原规则接着服务，存档和指针不变");

        await FailNextWriteAfterApply(m_batches);
        // 紧跟着交一条撤回实现：它先把这一批补完，再按目标规则判断（切换得来的版本没有同规则的上一版）。
        string committing = m_operator.Issue(ReleaseCommand(70, Client)), next = m_operator.Issue(Command("withdraw", generation: 71));
        var (unsure, late) = (await m_operator.Result(committing), await m_operator.Result(next));
        Require((int)unsure["code"]! == Interrupted, $"提交已写入但报错：{unsure["message"]}");
        Require((int)late["code"]! == Rejected && ((string)late["message"]!).Contains("没有可撤回的上一版本") && Current(late) == (m_target.Release, 70) && await BatchState(70) == Effective,
            $"已放行没补完时紧接着撤回实现：先补完，再按补完后的版本拒绝，执行 {Current(late)}：{late["message"]}");
        await UntilEffective("提交已写入但报错");

        await BeginSettled("", 71);
        await RefuseWrites(m_saves, 1);
        var partial = await m_operator.Execute(ReleaseCommand(71, Client));
        Require((int)partial["code"]! == Interrupted && await BatchState(71) == Committed && await Moved() == 1, $"切了一个角色后写库失败：{partial["message"]}");
        foreach (var player in Active)
        {
            await Relogin(player);
            using var opened = await Open(player, "", m_now);
            using var ahead = await Open(player, "", m_target);
            Require(IsFrozen(opened) && IsFrozen(ahead), $"补完之前{player.Name}用哪套规则都不能开局，不返回半切换的快照", quiet: player != a);
        }
        var cancel = await m_operator.Operate("cancel", generation: 71);
        Require((int)cancel["code"]! == Rejected, $"已提交的不能取消：{cancel["message"]}");
        await Clear(m_saves);
        await UntilEffective("部分角色已切换时写库失败");

        // 指针写不进去：占住它落盘前的临时文件名。
        await BeginSettled("", 72);
        var blocked = m_operator.Pointer + ".tmp";
        Directory.CreateDirectory(blocked);
        var stuck = await m_operator.Execute(ReleaseCommand(72, Client));
        using (var opened = await Open(a, "", m_target))
            Require((int)stuck["code"]! == Interrupted && await BatchState(72) == Committed && await Moved() == Active.Length && Current(stuck) == (m_now.Release, m_current) && IsFrozen(opened),
                $"激活指针写不进去：存档已切换，路由还没换，不开放；{stuck["message"]}");
        Directory.Delete(blocked);
        await UntilEffective("激活指针写不进去");
    }

    // 在每个中断点杀掉权威 Game 再启动。
    private async FTask Killed()
    {
        // 复检完、提交之前：什么都没变，重启后仍等待放行。
        await BeginSettled("", 73);
        var before = await AllSaves();
        await RefuseWrites(m_batches, 0, 6000);
        var id = m_operator.Issue(ReleaseCommand(73, Client));
        await UntilFrozen(this["甲"]);
        await Task.Delay(1500);
        Require(!m_operator.HasResult(id), "正停在提交那次写库上", quiet: true);
        await Interrupt(id, keepCommand: false);
        Require(await BatchState(73) == AllSettled && Same(before, await AllSaves()), "中断-提交之前：库里还在等待放行，存档逐字节不变");
        await m_authority.Start("before-commit");
        var status = await m_operator.Operate("status");
        Require(State(status) == "AllSettled" && Current(status) == (m_now.Release, m_current), "中断-提交之前：重启后按原规则接上，仍等待放行");
        await Relogin(this["甲"]);
        await Resettled(this["甲"]);

        // 提交之后、一份都没切。
        await RefuseWrites(m_saves, 0, 6000);
        id = m_operator.Issue(ReleaseCommand(73, Client));
        await Until("提交", async () => await BatchState(73) == Committed);
        await Interrupt(id, keepCommand: true);
        Require(await Moved() == 0, "中断-刚提交：一份存档都没切");
        await Restart("committed", id, "刚提交");

        // 切了一部分角色。目标内容坏了或指针不对时都不就绪，还原后补完。
        await BeginSettled("", 74);
        await RefuseWrites(m_saves, 1, 6000);
        id = m_operator.Issue(ReleaseCommand(74, Client));
        await Until("切换第一个角色", async () => await Moved() == 1);
        await Task.Delay(300);
        await Interrupt(id, keepCommand: true);
        Require(await Moved() == 1, "中断-部分角色已切换：三个里切了一个");
        before = await AllSaves();
        await Damaged(Path.Combine(m_operator.Home, "candidates/rules-70/gameplay/Gameplay.dll"), bytes => bytes[..^1], "target-broken", "长度或摘要与清单不符", "目标内容坏了");
        await Damaged(m_operator.Pointer, bytes => bytes[..(bytes.Length / 2)], "pointer-broken", "损坏", "激活指针坏了");
        await Damaged(m_operator.Pointer, bytes => ReplacePlay(bytes, "merge-other"), "pointer-other", "激活指针却记着", "激活指针是别的规则");
        Require(Same(before, await AllSaves()) && await BatchState(74) == Committed, "这几次拒绝就绪都没有改动存档和批次");
        await Restart("partial", id, "部分角色已切换");

        // 存档都切了，指针没写。
        await BeginSettled("", 75);
        var blocked = m_operator.Pointer + ".tmp";
        Directory.CreateDirectory(blocked);
        id = m_operator.Issue(ReleaseCommand(75, Client));
        await Until("切换全部角色", async () => await Moved() == Active.Length);
        await Interrupt(id, keepCommand: true);
        Require(PointerGeneration() != 75, "中断-存档都切了，指针还是上一批的");
        Directory.Delete(blocked);
        await Restart("pointer", id, "指针没写");

        // 指针写了，批次还没记成已生效。
        await BeginSettled("", 76);
        await RefuseWrites(m_batches, 1, 6000);
        id = m_operator.Issue(ReleaseCommand(76, Client));
        await Until("写指针", async () => { await Task.CompletedTask; return PointerGeneration() == 76; });
        await Task.Delay(300);
        using (var opened = await Open(this["甲"], "", m_target))
            Require(IsFrozen(opened), "记成已生效之前仍不开放");
        await Interrupt(id, keepCommand: true);
        Require(await BatchState(76) == Committed, "中断-指针已写，批次还没记成已生效");
        await Restart("effective", id, "没记成已生效");
    }

    // 生效之后的启动：指针丢了从批次补回；部署的规则对不上时拒绝。
    private async FTask Startups()
    {
        if (m_now == m_old)
        {
            await BeginSettled("", 89);
            await Release(Client);
        }
        var pointer = File.ReadAllBytes(m_operator.Pointer);
        m_authority.Kill();
        File.Delete(m_operator.Pointer);
        var log = await m_authority.Start("pointer-lost");
        Require(log.Contains("已从数据库里的批次补回") && File.ReadAllBytes(m_operator.Pointer).AsSpan().SequenceEqual(pointer) &&
            Current(await m_operator.Operate("status")) == (m_now.Release, m_current), "激活指针丢失：从已生效的批次补回同一份，执行的规则与随程序的不同也能启动");
        m_authority.Kill();
        Require(await m_authority.Refuses("pointer-damaged-later", "换规则要在运行中发起切换", ("DGAME_RELEASE_GENERATION", "500")),
            "提高代次、重新部署原规则：存档已属于新规则，拒绝就绪");
        var unknown = AdmitRules("rules-unknown", 500, row => row.EmitterStaminaCost += 5);
        Require(await m_authority.Refuses("rules-unknown", "改用新部署须给出高于", ("DGAME_CONFIG_ROOT", ConfigOf("rules-unknown")), ("DGAME_PLAY_VERSION", unknown.Play)),
            "部署了没切换过的规则却没有提高代次：拒绝就绪");
        await Redeployed();
    }

    // 切换后把新规则做成正式部署：发布号和代次都换了，切换期间没登录的角色照样进得来；再补一份候选就能撤回。
    private async FTask Redeployed()
    {
        const string formal = "kcp-release-next";
        (string, string)[] bindings = [("DGAME_CONFIG_ROOT", ConfigOf(m_now.Release)), ("DGAME_PLAY_VERSION", m_now.Play), ("DGAME_RELEASE_GENERATION", "500"), ("DGAME_TARGET_RELEASE", formal)];
        m_authority.Kill();
        var log = await m_authority.Start("rules-bundled", bindings);
        Require(log.Contains($"{formal}（代次 500，随程序"), "切换之后把新规则做成正式部署、代次更高：用随程序的那一份启动");
        Enter(m_now with { Release = formal }, 500);
        await CheckAll("正式部署新规则之后");
        var d = this["丁"];
        Require((await Save(m_saves, d.Role))["PlayVersion"] == version, "丁在切换期间没登录，存档还停在原规则", quiet: true);
        await Reopen(d);
        await Play(d, 2);
        Require(true, $"重新部署之后丁才登录：切到当前规则，状态逐字节不变，从确认点接着玩到 {d.Confirmed}");

        await RefusedWhileBundled("", 510);
        m_operator.Admit("formal-510", 510, "base", row => row.EmitterStaminaCost += 2);
        Require(Outcome(await m_operator.Operate("activate", "formal-510")) == "activated", "把正式部署的规则补成候选并激活");
        Enter(m_now with { Release = "formal-510" }, 510);
        await BeginSettled("", 511);
        await Release(Client);
        await CheckAll("正式部署之后撤回规则");

        m_authority.Kill();
        await m_authority.Start("formal-withdrawn", bindings);
        await CheckAll("撤回后用同一份部署重启");
        foreach (var name in new[] { "丁", "戊", "新角色" })
        {
            await Reopen(this[name]);
            await Play(this[name], 2);
        }
        Require(true, "期间一直没登录的丁、戊和新角色，最后也都按当前规则接着玩");
        await Reclaimed();
    }

    // 随程序的玩法重新部署后就装不回来：执行它的时候不能发起切换，批次、存档和路由都不变。
    private async FTask RefusedWhileBundled(string candidate, long generation)
    {
        var before = await AllSaves();
        var refused = await m_operator.Execute(SwitchCommand(candidate, generation, [.. before.Keys]));
        Require((int)refused["code"]! == Rejected && ((string)refused["message"]!).Contains("候选") && !refused["switch"]!.HasValues && Current(refused) == (m_now.Release, m_current) &&
            await m_batches.CountDocumentsAsync(new BsonDocument("_id", generation)) == 0 && Same(before, await AllSaves()),
            $"执行的是随程序的玩法，不能{(candidate.Length > 0 ? "切换" : "撤回")}规则：没有写下批次，存档不变；{refused["message"]}");
    }

    // ── 一批切换 ──

    private string Client => m_target == m_old ? "client-old" : $"client-{m_target.Release}";

    private Side AdmitRules(string name, long generation, Action<GameProto.GameConfig> change)
    {
        m_operator.Admit(name, generation, "base", change);
        var side = Rules(name);
        m_operator.AdmitClient($"client-{name}", side.Play);
        return side;
    }

    private string ConfigOf(string name) => m_operator.Home + $".config-{name}";

    private Side Rules(string name)
    {
        var loaded = MergeRuleTables.Load(ConfigOf(name));
        return new Side(name, loaded.PlayVersion, loaded);
    }

    // 发起一批，只等 players；其余存档都标记不必等。
    private async FTask Begin(string candidate, long generation, Player[] players)
    {
        m_generation = generation;
        var begun = await m_operator.Execute(SwitchCommand(candidate, generation, await Others(players)));
        Require(Outcome(begun) == "Settling" && (string)begun["switch"]!["batch"]!["targetPlayVersion"]! == m_target.Play && (string)begun["switch"]!["batch"]!["targetRelease"]! == m_target.Release,
            $"发起代次 {generation}：{m_now.Release} → {m_target.Release}，{begun["message"]}");
    }

    // 故障用例的起点：甲乙丙都结清，等待放行。没给候选名时目标是上一套规则。
    private async FTask BeginSettled(string candidate, long generation)
    {
        if (candidate.Length == 0)
            m_target = m_now == m_old ? Rules("rules-70") : m_old;
        await Begin(candidate, generation, Active);
        foreach (var player in Active)
            await Settle(player);
        await UntilState("AllSettled");
        await Relogin(this["甲"]);
        await Resettled(this["甲"]);
    }

    private async FTask Settle(Player player, MergeSwitchEntry entry = MergeSwitchEntry.Resume)
    {
        if (entry == MergeSwitchEntry.ColdLogin)
        {
            await Relogin(player);
            using var opened = await Open(player, "", m_now);
            Adopt(player, opened);
        }
        else
        {
            await Resume(player);
        }
        using var claimed = await Claim(player, player.Confirmed, entry);
        Require(claimed.Disposition == MergeSettleDisposition.SettledAwaitBatch && claimed.State.HasPendingQueue == (entry == MergeSwitchEntry.ColdLogin), $"{player.Name}结清", quiet: true);
    }

    private async FTask Release(string client)
    {
        await UntilState("AllSettled");
        var result = await m_operator.Execute(ReleaseCommand(m_generation, client));
        Require((int)result["code"]! == 0 && Current(result) == (m_target.Release, m_generation), $"放行代次 {m_generation}：{result["message"]}");
        Enter(m_target, m_generation);
    }

    private void Enter(Side side, long generation) => (m_now, m_current) = (side, generation);

    // 等服务自己补完，再核对三个角色。
    private async FTask UntilEffective(string check)
    {
        await Until(check, async () => await BatchState(m_generation) == Effective);
        Enter(m_target, m_generation);
        var status = await m_operator.Operate("status");
        Require(Current(status) == (m_now.Release, m_current) && await Moved() == Active.Length && PointerGeneration() == m_generation, $"{check}：故障消失后自动补完，三个角色、指针和路由都在目标规则");
        await CheckAll(check);
    }

    private async FTask Interrupt(string id, bool keepCommand)
    {
        m_authority.Kill();
        await Clear(m_saves);
        if (!keepCommand)
            File.Delete(m_operator.CommandFile(id));
    }

    // 重启后在开放之前补完；没写出结果的放行命令会再执行一次，得到已生效（杀掉之前已报中断的不再执行）。
    private async FTask Restart(string name, string id, string check, params (string Name, string Value)[] bindings)
    {
        var log = await m_authority.Start(name, bindings);
        Require(log.IndexOf("接着补完", StringComparison.Ordinal) is >= 0 and var finishing && finishing < log.IndexOf("Startup Complete", StringComparison.Ordinal) &&
            await BatchState(m_generation) == Effective && await Moved() == Active.Length && PointerGeneration() == m_generation, $"中断-{check}：重启时先补完存档、指针和批次再开放");
        var repeated = await m_operator.Result(id);
        Require((Outcome(repeated), (int)repeated["code"]!) is ("already-effective", 0) or ("interrupted", Interrupted), $"放行命令的结果：{Outcome(repeated)}", quiet: true);
        Enter(m_target, m_generation);
        await CheckAll($"中断-{check}，重启后");
    }

    // 改坏一个文件后启动，应当拒绝就绪；之后还原。
    private async FTask Damaged(string file, Func<byte[], byte[]> damage, string name, string reason, string check)
    {
        var intact = File.ReadAllBytes(file);
        File.WriteAllBytes(file, damage(intact));
        try
        {
            Require(await m_authority.Refuses(name, reason), $"已提交还没补完时{check}：拒绝就绪");
        }
        finally
        {
            File.WriteAllBytes(file, intact);
        }
    }

    private static byte[] ReplacePlay(byte[] pointer, string play, long? generation = null)
    {
        var data = JObject.Parse(System.Text.Encoding.UTF8.GetString(pointer));
        data["playVersion"] = play;
        data["generation"] = generation ?? data["generation"];
        return System.Text.Encoding.UTF8.GetBytes(data.ToString());
    }

    // ── 客户端一侧 ──

    private void Adopt(Player player, G2C_OpenMergeResponse opened)
    {
        if (opened.Status != MergePlayStatus.Success)
            throw new InvalidOperationException($"放行-{player.Name}开局返回 {opened.Status}");
        player.Branch = opened.Branch;
        player.Prediction = new Prediction(m_now.Rules, opened);
        player.Confirmed = opened.Snapshot.ConfirmedSequence;
        player.Digest = opened.Snapshot.Digest;
        player.State = player.Prediction.State;
    }

    private static void Confirm(Player player, Step[] steps)
    {
        player.Confirmed = steps[^1].Operation.Sequence;
        player.Digest = steps[^1].Digest;
        player.State = player.Prediction.State;
    }

    private async FTask Play(Player player, int count)
    {
        var steps = player.Prediction.Take(count);
        using var confirmed = await Send(player, steps, m_now);
        if (!Confirms(confirmed, steps) || confirmed.PlayVersion != m_now.Play)
            throw new InvalidOperationException($"放行-{player.Name}的序号 {steps[0].Operation.Sequence}–{steps[^1].Operation.Sequence} 没有按 {m_now.Release} 确认：{confirmed.Status}");
        Confirm(player, steps);
    }

    private static FTask<G2C_MergeCommandResponse> Send(Player player, IEnumerable<Step> steps, Side side)
        => MergeRpc.SubmitBatch(player.Gate, side.Play, player.Branch, steps.Select(step => step.Operation).ToArray());

    private static FTask<G2C_OpenMergeResponse> Open(Player player, string previousBranch, Side side)
        => MergeRpc.Open(player.Gate, side.Play, previousBranch, Capable, CandidateHost);

    private async FTask Relogin(Player player) => (player.Gate, player.Role) = await login(player.Suffix, false);

    // 同一进程断线续接，处置应为先结清旧分支。
    private async FTask Resume(Player player)
    {
        await Relogin(player);
        using var opened = await Open(player, player.Branch, m_now);
        Require(opened.Status == MergePlayStatus.Success && opened.Snapshot.ConfirmedSequence == player.Confirmed && opened.Snapshot.Digest == player.Digest && Settling(opened.Target),
            $"{player.Name}续接后得知要结清（{opened.Status}，{opened.Target?.Action}）", quiet: true);
        player.Branch = opened.Branch;
    }

    // 已结清的角色再开局：等待整批放行。
    private async FTask Resettled(Player player)
    {
        using var opened = await Open(player, "", m_now);
        Require(opened.Status == MergePlayStatus.VersionMismatch && opened.Snapshot == null && Settling(opened.Target), $"{player.Name}已结清，等待整批放行", quiet: true);
    }

    // 按当前规则重新登录：分支是新的，状态逐字节是最后确认的那一份，摘要按当前规则算。
    private async FTask Reopen(Player player)
    {
        await Relogin(player);
        var old = player.Branch;
        var (state, confirmed) = (player.State, player.Confirmed);
        using var opened = await Open(player, "", m_now);
        Require(opened.Status == MergePlayStatus.Success && opened.PlayVersion == m_now.Play && opened.Branch.Length > 0 && opened.Branch != old &&
            opened.Target is { Action: MergeVersionAction.Continue } target && target.ReleaseId == m_now.Release && target.Generation == m_current && target.PlayVersion == m_now.Play &&
            opened.Snapshot.ConfirmedSequence == confirmed && opened.Snapshot.State.AsSpan().SequenceEqual(state) && opened.Snapshot.Digest == m_now.Digest(state, confirmed),
            $"{player.Name}重登：规则 {m_now.Release} 代次 {m_current}、新分支，确认点 {confirmed}，完整状态逐字节不变（{opened.Status}，{opened.Target?.ReleaseId} 代次 {opened.Target?.Generation}，{opened.Snapshot?.ConfirmedSequence}）", quiet: true);
        Adopt(player, opened);
    }

    // 三个角色重登后各提交两条，旧分支不能再写；tap 时每人点到一次发射器，体力按当前规则扣。
    private async FTask CheckAll(string check, bool tap = false)
    {
        foreach (var player in Active)
        {
            var branch = player.Branch;
            await Reopen(player);
            long next = player.Confirmed + 1;
            using (var late = await MergeRpc.SubmitBatch(player.Gate, m_now.Play, branch, new Operation(next, 0, MergeCommandType.ClaimDayReward, 0, 0)))
                Require(late.Status == MergePlayStatus.BranchClosed, $"{check}{player.Name}的旧分支不能写", quiet: true);
            var steps = player.Prediction.Take(2).ToList();
            while (tap && !steps.Any(step => step.Operation.Kind == MergeCommandType.TapEmitter && step.Rejection == 0))
                steps.AddRange(player.Prediction.Take(1));
            using var confirmed = await Send(player, steps, m_now);
            Require(Confirms(confirmed, steps) && steps[0].Operation.Sequence == next, $"{check}{player.Name}从 {next} 接着确认", quiet: true);
            Confirm(player, [.. steps]);
        }
        Require(true, $"{check}：甲乙丙按 {m_now.Release} 代次 {m_current} 重登，状态与确认点不变，从下一号接着确认{(tap ? "，点发射器按这套规则扣体力" : "")}，旧分支不能写");
    }

    private async FTask<G2C_MergeSettleResponse> Claim(Player player, long upper, MergeSwitchEntry entry = MergeSwitchEntry.Resume, Side? target = null, long? generation = null, Side? side = null)
    {
        target ??= m_target;
        var request = C2G_MergeSettleRequest.Create();
        var state = CSMergeSwitchState.Create();
        state.Branch = player.Branch;
        state.LoadedReleaseId = Capable;
        state.ReleaseId = Capable;
        state.PlayVersion = (side ?? m_now).Play;
        state.Target = CSMergeVersionTarget.Create();
        state.Target.PlayVersion = target.Play;
        state.Target.ReleaseId = target.Release;
        state.Target.Generation = generation ?? m_generation;
        state.CanSettle = true;
        state.Entry = entry;
        state.HasPendingQueue = upper > player.Confirmed;
        state.ConfirmedSequence = player.Confirmed;
        state.ConfirmedDigest = player.Digest;
        state.PendingUpperSequence = upper;
        request.State = state;
        var response = (G2C_MergeSettleResponse)await player.Gate.Call(request);
        return response.ErrorCode == 0 ? response : throw new InvalidOperationException($"放行-回执 RPC 返回 {response.ErrorCode}");
    }

    private bool Settling(CSMergeVersionTarget? target) => target is { Action: MergeVersionAction.SettleOldBranch } && target.Generation == m_generation &&
        target.PlayVersion == m_target.Play && target.ReleaseId == m_target.Release;

    private bool IsFrozen(G2C_OpenMergeResponse opened) => opened.Status == MergePlayStatus.VersionMismatch && opened.Snapshot == null && string.IsNullOrEmpty(opened.Branch) &&
        opened.Target is { Action: MergeVersionAction.Reconnect } target && target.Generation == m_generation;

    private static async FTask<SwitchNotice> Notice(Player player, MergeSettleDisposition disposition)
    {
        for (int waited = 0; waited < 10000; waited += 50)
        {
            if (SwitchNotifyHandler.Received.LastOrDefault(item => item.Session == player.Gate && item.Disposition == disposition) is { } notice)
                return notice;
            await Task.Delay(50);
        }
        throw new InvalidOperationException($"放行-{player.Name} 10 秒内没有收到裁决为 {disposition} 的通知，会话{(player.Gate.IsDisposed ? "已断开" : "还在")}，" +
            $"收到的有：{string.Join("，", SwitchNotifyHandler.Received.Select(item => $"{item.Disposition} 代次 {item.Generation}"))}");
    }

    // ── 运维与数据库一侧 ──

    private static string ReleaseCommand(long generation, string client)
        => new JObject { ["action"] = "release", ["generation"] = generation, ["client"] = client }.ToString();

    private static string SwitchCommand(string candidate, long generation, long[] absent)
    {
        var command = new JObject { ["action"] = "switch", ["generation"] = generation, ["settleReleases"] = new JArray(Capable), ["absent"] = new JArray(absent) };
        if (candidate.Length > 0)
            command["candidate"] = candidate;
        return command.ToString();
    }

    private static string State(JObject result) => (string?)result.SelectToken("switch.batch.state") ?? "";

    private static (string Release, long Generation) Current(JObject result) => ((string)result["current"]!["release"]!, (long)result["current"]!["generation"]!);

    private async FTask UntilState(string state) => await Until(state, async () => State(await m_operator.Operate("status")) == state);

    private async FTask UntilFrozen(Player player)
        => await Until("冻结", async () => { using var opened = await Open(player, "", m_now); return IsFrozen(opened); });

    private static async FTask Until(string what, Func<FTask<bool>> reached)
    {
        for (var deadline = DateTime.UtcNow.AddSeconds(15); !await reached(); await Task.Delay(50))
        {
            if (DateTime.UtcNow > deadline)
                throw new InvalidOperationException($"放行-15 秒内没有等到：{what}");
        }
    }

    private async FTask Reclaimed()
    {
        JObject status = null!;
        await Until("换下的版本回收", async () => !(status = await m_operator.Operate("status"))["retired"]!.Any());
        Require((int)status["reclaimed"]! > 0, $"换下的和临时装回的旧规则都已回收（本进程累计 {status["reclaimed"]} 个），当前只装着 {status["current"]!["release"]}");
    }

    private async FTask<int> BatchState(long generation) => (await m_batches.Find(new BsonDocument("_id", generation)).FirstAsync())["State"].ToInt32();

    // 甲乙丙里存档已切到目标规则的有几个。
    private async FTask<long> Moved() => await m_saves.CountDocumentsAsync(new BsonDocument
    {
        { "_id", new BsonDocument("$in", new BsonArray(Active.Select(player => player.Role))) }, { "PlayVersion", m_target.Play }
    });

    private async FTask<long> CountOn(string play) => await m_saves.CountDocumentsAsync(new BsonDocument("PlayVersion", play));

    private long PointerGeneration() => (long)JObject.Parse(File.ReadAllText(m_operator.Pointer))["generation"]!;

    private async FTask<Dictionary<long, byte[]>> AllSaves()
        => (await m_saves.Find(new BsonDocument()).ToListAsync()).ToDictionary(save => save["_id"].ToInt64(), save => save.ToBson());

    private static bool Same(Dictionary<long, byte[]> expected, Dictionary<long, byte[]> actual)
        => expected.Count == actual.Count && expected.All(item => actual[item.Key].AsSpan().SequenceEqual(item.Value));

    private async FTask<long[]> Others(IEnumerable<Player> players)
    {
        var mine = players.Select(player => player.Role).ToHashSet();
        return (await AllSaves()).Keys.Where(role => !mine.Contains(role)).ToArray();
    }

    // 已撤销账号的角色里有存档的有几个。
    private async FTask<int> RevokedCount()
    {
        var accounts = (await m_saves.Database.GetCollection<BsonDocument>("AccountRevocation").Find(new BsonDocument()).ToListAsync()).Select(item => item["_id"]).ToHashSet();
        var roles = (await m_saves.Database.GetCollection<BsonDocument>("PlayerData").Find(new BsonDocument()).ToListAsync()).Where(item => accounts.Contains(item["AccountID"]));
        var saves = (await AllSaves()).Keys.ToHashSet();
        return roles.Count(role => saves.Contains(role["_id"].ToInt64()));
    }

    private async FTask Set(Player player, string field, BsonValue value)
        => await m_saves.UpdateOneAsync(new BsonDocument("_id", player.Role), new BsonDocument("$set", new BsonDocument(field, value)));

    private static void Require(bool condition, string check, bool quiet = false)
    {
        if (!condition)
            throw new InvalidOperationException($"规则切换放行-{check}");
        if (!quiet)
            Console.WriteLine($"PASS 规则切换放行-{check}");
    }
}
