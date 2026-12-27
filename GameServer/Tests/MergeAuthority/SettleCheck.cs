using System.Diagnostics;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameplayCandidate;
using MongoDB.Bson;
using MongoDB.Driver;
using Newtonsoft.Json.Linq;
using static GameplayOperator;
using static SaveCheck;

/// <summary>
/// 规则切换的结清验收（#306）：经本机玩法目录发起一批规则切换，几个角色分别走续接、带本机积压的冷登录、无队列冷登录、换设备、
/// 摘要分歧、撤销邀请；中途重启 Game 后接着结清。预期由共享规则在本地重放得到，持久结果直接读隔离 MongoDB。
/// </summary>
/// <param name="login">用账号后缀登录 Gate，第二个参数为是否先注册；同一账号再登录会挤掉原会话。</param>
sealed class SettleCheck(string phase, string version, MergeRules rules, Func<string, bool, FTask<(Session Gate, long Role)>> login)
{
    /// <summary>有结清能力的客户端发布号，和安装包原版的发布号。</summary>
    private const string Capable = "settle-1";
    private const string Original = "apk-original";
    /// <summary>原规则停在这个候选上，目标是 rules-30。</summary>
    private const string Source = "fix-22";
    private const long SourceGeneration = 22;
    private const string Target = "rules-30";

    private const int Notified = 2, Frozen = 3, Settled = 4, Recovered = 5, Revoked = 6;
    private const int ColdLogin = 1, DigestMismatch = 3;

    private readonly GameplayOperator m_operator = new(phase);
    private readonly Dictionary<string, Player> m_players = [];
    private string m_targetPlay = "";
    private long m_generation;

    private string Progress => m_operator.Home + ".settle.json";

    /// <summary>一个测试客户端：手里的确认点、摘要和还没确认的队列，换会话时照客户端的做法保留或丢掉。</summary>
    private sealed class Player(string name, string suffix, IMongoCollection<BsonDocument> saves)
    {
        public string Name { get; } = name;
        public string Suffix { get; } = suffix;
        public IMongoCollection<BsonDocument> Saves { get; } = saves;
        public Session Gate = null!;
        public long Role;
        public string Release = Capable;
        public string Branch = "";
        public Prediction Prediction = null!;
        public long Confirmed;
        public string Digest = "";
        public List<Step> Queue = [];
        public long Upper => Confirmed + Queue.Count;
    }

    public async FTask Online()
    {
        await Prepare();
        await Refused();
        await Capability();
        await Declarations();
        await Unblocked();
        await OfflineBacklog();
        await ColdLogins();
        await Recoveries();
        await RevokedWhileSettling();
        await LeaveUnfinished();
    }

    // 停在一个候选上，七个角色各自开局并打出一点进度；丙用安装包原版的发布号，乙断线时手里有没发出的操作。
    private async FTask Prepare()
    {
        m_operator.Admit(Source, SourceGeneration, "fix");
        Require(Outcome(await m_operator.Operate("activate", Source)) == "activated", $"原规则停在候选 {Source}（代次 {SourceGeneration}）");
        m_operator.Admit(Target, 30, "base", row => row.EmitterStaminaCost++);
        foreach (var (name, suffix, release) in new[]
        {
            ("甲", "_1", Capable), ("乙", "_2", Capable), ("丙", "_3", Original), ("丁", "_4", Capable),
            ("戊", "_5", Capable), ("己", "_6", Capable), ("庚", "_7", Capable)
        })
        {
            var (gate, role) = await login(suffix, true);
            using var opened = await MergeRpc.Open(gate, version, release: release, host: CandidateHost);
            var player = new Player(name, suffix, await Collection("MergeSaveData", role)) { Gate = gate, Role = role, Release = release };
            Adopt(player, opened);
            m_players[name] = player;
            await Play(player, 4);
        }
        var offline = m_players["乙"];
        Predict(offline, 5);
        offline.Gate.Dispose();
    }

    // 发起前的核对不过：不写批次，原规则照常。
    private async FTask Refused()
    {
        m_operator.Admit("same-rules", 30, "base");
        m_operator.Admit("unreadable", 30, "unrestorable", row => row.EmitterStaminaCost++);
        var absent = await Others();
        var a = m_players["甲"];
        foreach (var (candidate, generation, releases, code, check) in new (string, long, string[], int, string)[]
        {
            (Target, 30, [], 2, "没给有结清能力的发布号"), ("same-rules", 30, [Capable], 2, "规则没有变化"),
            (Target, 29, [Capable], (int)CandidateFailure.Stale, "代次低于候选清单"), (Target, SourceGeneration, [Capable], (int)CandidateFailure.Stale, "代次已被使用"),
            ("missing", 30, [Capable], (int)CandidateFailure.Content, "准入目录里没有目标"),
            ("unreadable", 30, [Capable], (int)CandidateFailure.Restore, "目标规则读不出现有存档")
        })
        {
            var refused = await Switch(candidate, generation, releases, absent);
            Require(Outcome(refused) == "rejected" && (int)refused["code"]! == code && !refused["switch"]!.HasValues, $"不能发起-{check}：{refused["message"]}");
            await Play(a, 1);
        }

        // 原规则在磁盘上坏了：结清中途重启就装不回来，不发起。
        var file = Path.Combine(m_operator.Home, "candidates", Source, "gameplay/Gameplay.dll");
        var intact = File.ReadAllBytes(file);
        File.WriteAllBytes(file, intact[..^1]);
        var lost = await Switch(Target, 30, [Capable], absent);
        File.WriteAllBytes(file, intact);
        Require(Outcome(lost) == "rejected" && (int)lost["code"]! == 2 && ((string)lost["message"]!).Contains("不能从磁盘重新装回") && !lost["switch"]!.HasValues,
            $"不能发起-没有保留原规则的资源：{lost["message"]}");
        await Play(a, 1);
        Require(a.Saves.Database.GetCollection<BsonDocument>("MergeSwitchBatch").CountDocuments(new BsonDocument()) == 0, "不能发起时数据库里没有留下批次，当前玩家每次都接着确认了一条");
    }

    // 有角色的客户端没有结清能力或版本未知：整批暂停，谁都收不到结清请求；它升级后批次自己继续。
    private async FTask Capability()
    {
        var (a, c) = (m_players["甲"], m_players["丙"]);
        SwitchNotifyHandler.Received.Clear();
        // 本功能之前的存档没有这个字段。
        await a.Saves.UpdateOneAsync(new BsonDocument("_id", (await Others())[0]), new BsonDocument("$unset", new BsonDocument("LoadedRelease", "")));
        var unknown = await Switch(Target, 31, [Capable], []);
        Require(Outcome(unknown) == "Paused" && ((string)unknown["message"]!).Contains("发布号未知") && ((string)unknown["message"]!).Contains($"{c.Role}（{Original}）"),
            "没有结清能力-发布号不在名单和从没报过发布号的角色都挡住批次，批次暂停");
        var cancelled = await m_operator.Operate("cancel", generation: 31);
        Require(Outcome(cancelled) == "cancelled" && !cancelled["switch"]!.HasValues, $"暂停中的批次可以取消：{cancelled["message"]}");

        var paused = await Switch(Target, 32, [Capable], await Others());
        m_generation = 32;
        m_targetPlay = (string)paused["switch"]!["batch"]!["targetPlayVersion"]!;
        Require(Outcome(paused) == "Paused" && Seat(paused, c)["stage"]!.ToString() == "None" && m_targetPlay != version,
            $"没有结清能力-只剩丙挡住：{paused["message"]}");
        foreach (var player in new[] { a, c })
        {
            var steps = Predict(player, 3);
            using var confirmed = await Send(player, steps);
            Require(Confirms(confirmed, steps) && Continues(confirmed.Target) && confirmed.PlayVersion == version,
                $"批次暂停时{player.Name}（{player.Release}）接着玩，回包没有结清处置");
            Confirm(player, steps);
        }
        using (var early = await Claim(a, a.Upper))
            Require(early.Disposition == MergeSettleDisposition.NotYet && await StageOf(a) == 0, "批次暂停时提前声明不会冻结");
        foreach (var (command, check) in new[]
        {
            (Command("activate", "same-rules"), "激活"), (Command("withdraw", generation: 40), "撤回"), (SwitchCommand(Target, 40, [Capable], []), "再发起一批")
        })
        {
            var refused = await m_operator.Execute(command);
            Require(Outcome(refused) == "rejected" && (int)refused["code"]! == 2 && Identity(refused["current"]!).Release == Source, $"批次没结束时不能{check}：{refused["message"]}");
        }
        await Task.Delay(500);
        Require(SwitchNotifyHandler.Received.Count == 0, "没有结清能力-暂停期间没有任何角色收到结清通知");

        // 丙装上有结清能力的版本：带着本机积压冷登录。
        Predict(c, 3);
        c.Release = Capable;
        await Relogin(c);
        using (var opened = await Open(c, ""))
        {
            Require(opened.Status == MergePlayStatus.Success && opened.Snapshot.ConfirmedSequence == c.Confirmed && opened.Snapshot.Digest == c.Digest,
                "丙以新发布号冷登录，快照接得上它的本机积压");
            c.Branch = opened.Branch;
        }
        var settling = await Until(MergeBatch.Settling);
        Require(m_players.Values.All(player => Seat(settling, player)["stage"]!.ToString() == "Notified"), $"恢复条件满足后批次自己继续：{settling["switch"]!["batch"]!["reason"]}");
        foreach (var player in new[] { a, c })
        {
            var notice = await Notice(player, MergeSettleDisposition.NotYet);
            Require(notice.Generation == 32 && notice.TargetRelease == Target && notice.Action == MergeVersionAction.SettleOldBranch && notice.CanSettle &&
                notice.Branch == player.Branch && notice.Confirmed == player.Confirmed && notice.Digest == player.Digest && notice.PlayVersion == version,
                $"{player.Name}收到结清通知：代次 32、目标 {Target}，分支与确认点取服务器记录");
        }
    }

    // 甲在线：声明只冻结上界；对不上的声明和提交都不推进存档；丢回包、写档不确定时补到上界，只结算一次。
    private async FTask Declarations()
    {
        var (a, d) = (m_players["甲"], m_players["丁"]);
        while (a.Queue.Count == 0 || a.Queue[^1].Operation.Kind != MergeCommandType.DeliverOrder || a.Queue[^1].Rejection != 0)
            Predict(a, 1);
        Predict(a, 2);
        long upper = a.Upper;
        using (var frozen = await Claim(a, upper))
        {
            var record = await Record(a);
            Require(frozen.Disposition == MergeSettleDisposition.NotYet && frozen.State is { HasPendingQueue: true } state && state.PendingUpperSequence == upper &&
                state.ConfirmedSequence == a.Confirmed && state.ReleaseId == Source && record["Stage"] == Frozen && record["UpperSequence"].ToInt64() == upper &&
                record["Branch"].AsString == a.Branch && record["PlayVersion"].AsString == version && record["Release"].AsString == Source &&
                record["ReleaseGeneration"].ToInt64() == SourceGeneration && record["Generation"].ToInt64() == m_generation,
                $"甲首次声明冻结上界 {upper}（确认点 {a.Confirmed}），记下原分支、实际版本和代次；声明不算确认");
        }

        var before = (await Save(a.Saves, a.Role)).ToBson();
        var other = (await Save(d.Saves, d.Role)).ToBson();
        foreach (var (check, from, change) in new (string, Player, Action<CSMergeSwitchState>)[]
        {
            ("扩大上界", a, state => state.PendingUpperSequence++), ("确认点越过服务器", a, state => state.ConfirmedSequence = upper),
            ("别的分支", a, state => state.Branch = d.Branch), ("别人的会话声明甲的分支", d, _ => { }),
            ("别的目标发布号", a, state => state.Target.ReleaseId = Source), ("别的目标玩法版本", a, state => state.Target.PlayVersion = version),
            ("过期代次", a, state => state.Target.Generation = 30), ("未来代次", a, state => state.Target.Generation = 99),
            ("不是实际装载的发布号", a, state => state.LoadedReleaseId = Original), ("不是实际执行的玩法版本", a, state => state.PlayVersion = m_targetPlay),
            ("没有目标", a, state => state.Target = null), ("自称原分支是别人的", a, state => state.PreviousBranch = d.Branch)
        })
        {
            using var refused = await Claim(a, upper, change: change, gate: from.Gate);
            Require(refused.Disposition == MergeSettleDisposition.NotYet && Same(await Save(a.Saves, a.Role), before) && Same(await Save(d.Saves, d.Role), other),
                $"无效声明-{check}：仍未结清，两个角色的存档逐字节不变");
        }
        using (var stale = await Claim(a, upper, change: state => state.Target.Generation = 31))
            Require(stale.Disposition == MergeSettleDisposition.BatchCancelled && Same(await Save(a.Saves, a.Role), before), "无效声明-已取消的那一批：答批次已取消，不影响现在这一批");

        using (var gap = await Send(a, a.Queue.Skip(1).Take(2)))
            Require(gap.Status == MergePlayStatus.SequenceGap && gap.ExpectedSequence == a.Confirmed + 1 && Same(await Save(a.Saves, a.Role), before), "冻结后缺号仍不推进存档");

        // 除最后一批外逐批补交，每批都当作没收到回包再发一次。
        var batches = a.Queue.Chunk(Math.Min(Batch, (a.Queue.Count + 1) / 2)).ToArray();
        foreach (var batch in batches[..^1])
        {
            using (await Send(a, batch)) { }
            using var resent = await Send(a, batch);
            Require(Confirms(resent, batch) && Settling(resent.Target), $"补交序号 {Range(batch)} 后丢掉回包再发：取回原确认，回包目标是先结清旧分支");
            Confirm(a, batch);
        }
        // 最后一批后面夹带一条上界以外的操作，并且写入后数据库报错。
        var last = batches[^1];
        var over = a.Prediction.Take(1);
        await FailNextWriteAfterApply(a.Saves);
        using (var unsure = await Send(a, last.Concat(over)))
            Require(unsure.Status == MergePlayStatus.SaveUnavailable && unsure.Rejections.Count == 0 && await StageOf(a) == Settled, "最后一批已写入但报错：不确认，库里已经结清");
        var closed = (await Save(a.Saves, a.Role)).ToBson();
        using (var resent = await Send(a, last))
            Require(Confirms(resent, last), "分支关闭后重发最后一批：取回原确认");
        using (var late = await Send(a, last.Concat(over)))
            Require(late.Status == MergePlayStatus.BranchClosed && late.Sequence == upper, $"夹带的序号 {upper + 1} 超出上界，没有结算");
        Confirm(a, last);
        a.Queue.Clear();
        var final = await Record(a);
        Require(Same(await Save(a.Saves, a.Role), closed) && final["ConfirmedSequence"].ToInt64() == upper && final["ConfirmedDigest"].AsString == a.Digest &&
            final["Reason"] == 0, $"甲连续确认到冻结上界 {upper} 才正常结清，积压里的交付只结算一次");

        for (int round = 0; round < 2; round++)
        {
            using var receipt = await Claim(a, upper, branch: (string)final["ClosedBranch"]);
            Require(receipt.Disposition == MergeSettleDisposition.SettledAwaitBatch && receipt.State is { HasPendingQueue: false } state &&
                state.ConfirmedSequence == upper && state.PendingUpperSequence == upper && state.ConfirmedDigest == a.Digest, $"第 {round + 1} 次取结清结果：等待整批放行，确认点不变");
        }
        using (var reopened = await Open(a, a.Branch))
            Require(Waiting(reopened) && Same(await Save(a.Saves, a.Role), closed), "结清后再开局：没有分支和快照，等待整批放行");
        Require((await Notice(a, MergeSettleDisposition.SettledAwaitBatch)).Confirmed == upper, "结清后再开局时收到的通知带最终确认点");
    }

    // 甲结清、乙还断着线：丁在原规则下照常玩；新角色不开局；断线多久都不替乙签字。
    private async FTask Unblocked()
    {
        var d = m_players["丁"];
        var elapsed = new List<double>();
        for (int round = 0; round < 20; round++)
        {
            var steps = Predict(d, 2);
            var watch = Stopwatch.StartNew();
            using var confirmed = await Send(d, steps);
            elapsed.Add(watch.Elapsed.TotalMilliseconds);
            if (!Confirms(confirmed, steps) || confirmed.PlayVersion != version || !Settling(confirmed.Target))
                Require(false, $"丁第 {round + 1} 批没有按原规则确认：{confirmed.Status}");
            Confirm(d, steps);
        }
        elapsed.Sort();
        // 正常一批约 30 毫秒；上限只用来发现批次推进或等待结清时占住了 Scene 线程或玩家锁。
        Require(elapsed[^1] < 200, $"有角色没结清时丁不受阻：20 批都按原规则确认，中位数 {elapsed[10]:F1} ms，最大 {elapsed[^1]:F1} ms");

        var (fresh, role) = await login("_8", true);
        using (var refused = await MergeRpc.Open(fresh, version, release: Capable, host: CandidateHost))
            Require(refused.Status == MergePlayStatus.VersionMismatch && refused.Snapshot == null && string.IsNullOrEmpty(refused.Branch) &&
                refused.Target is { Action: MergeVersionAction.Reconnect, Generation: 32 } &&
                await d.Saves.CountDocumentsAsync(new BsonDocument("_id", role)) == 0, "结清期间新角色不开新局：没有存档，稍后再来");
        var status = await m_operator.Operate("status");
        Require(State(status) == MergeBatch.Settling && Seat(status, m_players["乙"])["stage"]!.ToString() == "Notified" && !Seat(status, m_players["乙"])["closed"]!.Value<bool>(),
            "乙一直断线：批次继续等，没有因超时替它结清");
    }

    // 乙断线积压：重连后才知道要结清，按首次声明冻结，断续重连后上界和原分支都不变。
    private async FTask OfflineBacklog()
    {
        var b = m_players["乙"];
        string origin = b.Branch;
        await Resume(b);
        Require((await Notice(b, MergeSettleDisposition.NotYet)).Upper == 0, "乙重连后得知要结清，之前没有上界");
        long upper = b.Upper;
        using (var frozen = await Claim(b, upper, change: state => state.PreviousBranch = origin))
            Require(frozen.State.PendingUpperSequence == upper && frozen.State.PreviousBranch == origin && frozen.State.Branch == b.Branch && b.Branch != origin,
                $"乙首次声明冻结上界 {upper}，记着原分支，由唯一的恢复分支补交");
        using (var late = await MergeRpc.SubmitBatch(b.Gate, version, origin, [b.Queue[0].Operation]))
            Require(late.Status == MergePlayStatus.BranchClosed, "乙的原分支不能再写");
        var part = b.Queue.Take(2).ToArray();
        using (await Send(b, part)) { }

        // 断线再连，刚才那一批的回包没收到：握手快照接得上，只补剩下的。
        b.Gate.Dispose();
        await Relogin(b);
        using (var opened = await Open(b, b.Branch))
        {
            Require(opened.Status == MergePlayStatus.Success && opened.Snapshot.ConfirmedSequence == part[^1].Operation.Sequence && opened.Snapshot.Digest == part[^1].Digest && Settling(opened.Target),
                "乙补交两条后断线再连：确认点在第二条，同版摘要一致");
            b.Branch = opened.Branch;
        }
        Confirm(b, part);
        foreach (var (extra, check) in new[] { (0, "重复声明"), (1, "重连后想扩大上界") })
        {
            using var again = await Claim(b, upper + extra);
            Require(again.Disposition == MergeSettleDisposition.NotYet && again.State.PendingUpperSequence == upper && again.State.PreviousBranch == origin, $"{check}：上界仍是 {upper}");
        }
        // 先停在这里，留着没结清的一半给后面的撤销和取消。
    }

    // 丙带着本机积压冷登录：不当作放弃，补到上界是正常结清。
    private async FTask ColdLogins()
    {
        var c = m_players["丙"];
        long upper = c.Upper;
        using (var frozen = await Claim(c, upper, MergeSwitchEntry.ColdLogin))
            Require(frozen.Disposition == MergeSettleDisposition.NotYet && await StageOf(c) == Frozen, "带本机积压的冷登录：冻结上界等补交，不当作放弃");
        var steps = c.Queue.ToArray();
        using (var confirmed = await Send(c, steps))
            Require(Confirms(confirmed, steps) && await StageOf(c) == Settled, "带本机积压的冷登录：补到上界，正常结清");
        Confirm(c, steps);
        c.Queue.Clear();
    }

    // 无队列冷登录、换设备、摘要分歧：按持久快照恢复，记下原因，不算正常结清，旧写权作废。
    private async FTask Recoveries()
    {
        var (e, f, g) = (m_players["戊"], m_players["己"], m_players["庚"]);
        // 开局后一直没动过，会话可能已因空闲关闭。
        foreach (var player in new[] { e, f, g })
            await Resume(player);
        foreach (var player in new[] { e, f })
        {
            Predict(player, 4);
            using (await Claim(player, player.Upper)) { }
            Require(await StageOf(player) == Frozen, $"{player.Name}先冻结了上界 {player.Upper}");
        }

        // 戊强退，本机什么都没留下。
        var (branch, queue, upper) = (e.Branch, e.Queue.ToArray(), e.Upper);
        e.Gate.Dispose();
        await Relogin(e);
        using (var opened = await Open(e, ""))
            Adopt(e, opened);
        using (var claimed = await Claim(e, e.Confirmed, MergeSwitchEntry.ColdLogin))
            await RequireRecovered(e, claimed, ColdLogin, upper, "强退后无队列冷登录");
        using (var late = await MergeRpc.SubmitBatch(e.Gate, version, branch, queue.Select(step => step.Operation).ToArray()))
            Require(late.Status == MergePlayStatus.BranchClosed, "戊迟到的旧操作不能写");
        using (var again = await Claim(e, e.Confirmed, MergeSwitchEntry.ColdLogin))
            await RequireRecovered(e, again, ColdLogin, upper, "重复取恢复结果");

        // 己换设备登录，挤掉原会话；原设备带着队列回来也写不进去。
        var (oldBranch, oldUpper) = (f.Branch, f.Upper);
        var device = new Player("己的新设备", f.Suffix, f.Saves) { Role = f.Role };
        await Relogin(device);
        using (var opened = await Open(device, ""))
            Adopt(device, opened);
        using (var stolen = await Send(f, f.Queue))
            Require(stolen.Status is MergePlayStatus.NotAuthenticated or MergePlayStatus.BranchClosed && (await Save(f.Saves, f.Role))["ConfirmedSequence"].ToInt64() == f.Confirmed,
                $"抢登后原会话不能写（{stolen.Status}）");
        using (var claimed = await Claim(device, device.Confirmed, MergeSwitchEntry.ColdLogin))
            await RequireRecovered(device, claimed, ColdLogin, oldUpper, "认证后换设备接管");
        await Relogin(f);
        using (var back = await Open(f, oldBranch))
            Require(Waiting(back), "己的原设备带着旧队列回来：旧写权已作废");

        // 庚的摘要和服务器不同。
        Predict(g, 3);
        using (var claimed = await Claim(g, g.Upper, change: state => state.ConfirmedDigest = new string('0', 64)))
            await RequireRecovered(g, claimed, DigestMismatch, g.Upper, "同一确认点摘要分歧");
        using (var late = await Send(g, g.Queue))
            Require(late.Status == MergePlayStatus.BranchClosed, "庚分歧后的操作不能写");
        g.Queue.Clear();
    }

    // 丁声明了上界、补了一半时被撤销：终止并保留确认点，整批取消；其他人按原规则继续，关了的分支仍关着。
    private async FTask RevokedWhileSettling()
    {
        var (a, b, d) = (m_players["甲"], m_players["乙"], m_players["丁"]);
        // 测试客户端不发心跳，Gate 空闲 8 秒就关会话：甲、乙歇了一阵，重新进来等通知。
        await Relogin(a);
        await Resume(b);
        Predict(d, 5);
        long upper = d.Upper;
        using (await Claim(d, upper)) { }
        var part = d.Queue.Take(2).ToArray();
        using (var confirmed = await Send(d, part))
            Require(Confirms(confirmed, part) && await StageOf(d) == Frozen, $"丁声明上界 {upper}，补了两条");
        Confirm(d, part);
        SwitchNotifyHandler.Received.Clear();

        var game = d.Saves.Database;
        var account = (await game.GetCollection<BsonDocument>("PlayerData").Find(new BsonDocument("_id", d.Role)).FirstAsync())["AccountID"].ToInt64();
        var revocations = game.GetCollection<BsonDocument>("AccountRevocation");
        // 角色终止已落盘、批次取消那次写入失败：和两次写入之间进程中断是同一种半途状态。
        await FailNextWrite(game.GetCollection<BsonDocument>("MergeSwitchBatch"));
        await revocations.InsertOneAsync(new BsonDocument { { "_id", account }, { "RevokedAt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, { "ConfirmedAt", 0L } });
        using (var late = await Send(d, d.Queue.Skip(2)))
            Require(late.Status == MergePlayStatus.NotAuthenticated, "撤销写入后丁的补交立即被拒");
        for (int waited = 0; await StageOf(d) != Revoked; waited += 20)
        {
            Require(waited < 10000, "撤销在 10 秒内终止丁", quiet: true);
            await Task.Delay(20);
        }
        await Task.Delay(300);
        Require((await BatchOf(32))["State"] == 1 && (await revocations.Find(new BsonDocument("_id", account)).FirstAsync())["ConfirmedAt"].ToInt64() == 0,
            "取消批次的写入失败时：丁已终止，撤销还不算确认，批次没有误走到全部结清，下一轮重来");
        for (int waited = 0; (await revocations.Find(new BsonDocument("_id", account)).FirstAsync())["ConfirmedAt"].ToInt64() == 0; waited += 50)
        {
            Require(waited < 10000, "撤销在 10 秒内确认", quiet: true);
            await Task.Delay(50);
        }

        var record = await Record(d);
        Require(record["Stage"] == Revoked && record["ConfirmedSequence"].ToInt64() == part[^1].Operation.Sequence && record["ConfirmedDigest"].AsString == part[^1].Digest &&
            record["UpperSequence"].ToInt64() == upper && (await Save(d.Saves, d.Role))["ConfirmedSequence"].ToInt64() == part[^1].Operation.Sequence &&
            (await Save(d.Saves, d.Role))["Branch"].AsString == "", $"丁记为撤销终止，最终确认点 {part[^1].Operation.Sequence}，没有补到上界 {upper}，不算正常结清");
        var batch = await BatchOf(32);
        Require(batch["State"] == 3 && (await m_operator.Operate("status"))["switch"]!.HasValues == false, $"撤销确认前本批已取消：{batch["Reason"].AsString}");
        Require((await Notice(d, MergeSettleDisposition.InviteRevoked)).Confirmed == part[^1].Operation.Sequence, "丁收到邀请已撤销的裁决");
        foreach (var player in new[] { a, b })
            Require((await Notice(player, MergeSettleDisposition.BatchCancelled)).Generation == 32, $"{player.Name}收到批次取消");
        using (var claimed = await Claim(b, b.Upper))
            Require(claimed.Disposition == MergeSettleDisposition.BatchCancelled, "取消后再声明：答批次已取消");

        // 甲：原分支关着，按原规则开新分支，进度就是结清时的确认点。
        using (var old = await Open(a, a.Branch))
            Require(old.Status == MergePlayStatus.BranchClosed, "取消后甲的已关分支仍不能续接");
        using (var late = await Send(a, a.Prediction.Take(1)))
            Require(late.Status == MergePlayStatus.BranchClosed, "取消后甲的已关分支仍不能写");
        await Reopen(a);
        await Play(a, 3);
        // 乙没结清：原来的恢复分支接着用，上界不再限制它。
        Predict(b, 2);
        var rest = b.Queue.ToArray();
        using (var confirmed = await Send(b, rest))
            Require(Confirms(confirmed, rest) && Continues(confirmed.Target), "乙没结清：取消后接着用当前分支，越过原上界也照常确认");
        Confirm(b, rest);
        b.Queue.Clear();
        foreach (var name in new[] { "丙", "戊", "己", "庚" })
            await Reopen(m_players[name]);
        m_players.Remove("丁");
    }

    // 按有效名单再发起一批，停在：甲已结清但没收到回包，乙冻结、补了一半，其余没声明。
    private async FTask LeaveUnfinished()
    {
        var (a, b) = (m_players["甲"], m_players["乙"]);
        var stale = await Switch(Target, 32, [Capable], await Others());
        Require(Outcome(stale) == "rejected" && (int)stale["code"]! == (int)CandidateFailure.Stale, "取消过的代次不能再用");
        var again = await Switch(Target, 33, [Capable], await Others());
        m_generation = 33;
        Require(Outcome(again) == "Settling" && again["switch"]!["roles"]!.Count(seat => !(bool)seat["absent"]!) == m_players.Count,
            $"以更高代次重新发起：只等 {m_players.Count} 个仍受邀的角色，不含丁");
        foreach (var player in new[] { a, b })
        {
            Predict(player, 4);
            using (await Claim(player, player.Upper)) { }
        }
        using (await Send(a, a.Queue)) { }
        using (await Send(b, b.Queue.Take(2))) { }
        Require(await StageOf(a) == Settled && await StageOf(b) == Frozen, "重启前：甲已落盘结清、当作没收到回包；乙冻结后只补了一半");
        var progress = new JObject { ["targetPlayVersion"] = m_targetPlay };
        foreach (var player in m_players.Values)
        {
            progress[player.Name] = new JObject
            {
                ["suffix"] = player.Suffix, ["branch"] = player.Branch, ["confirmed"] = player.Confirmed, ["digest"] = player.Digest,
                ["save"] = Convert.ToBase64String((await Save(player.Saves, player.Role)).ToBson())
            };
        }
        File.WriteAllText(Progress, progress.ToString());
    }

    /// <summary>同一数据库重启 Game：批次、原规则和每个角色的阶段都按持久记录接上，结清到全部完成，再取消。</summary>
    public async FTask Restarted()
    {
        var progress = JObject.Parse(File.ReadAllText(Progress));
        m_generation = 33;
        m_targetPlay = (string)progress["targetPlayVersion"]!;
        var status = await m_operator.Operate("status");
        Require(Identity(status["current"]!) == (Source, SourceGeneration, "test-variant") && State(status) == MergeBatch.Settling && (long)status["switch"]!["batch"]!["id"]! == 33,
            $"重启后按持久记录选回原规则 {Source}，接上代次 33 的批次：{status["switch"]!["batch"]!["reason"]}");
        foreach (var (name, saved) in progress.Properties().Where(item => item.Value is JObject).Select(item => (item.Name, (JObject)item.Value)))
        {
            var (gate, role) = await login((string)saved["suffix"]!, false);
            var player = new Player(name, (string)saved["suffix"]!, await Collection("MergeSaveData", role))
            {
                Gate = gate, Role = role, Branch = (string)saved["branch"]!, Confirmed = (long)saved["confirmed"]!, Digest = (string)saved["digest"]!
            };
            m_players[name] = player;
            Require(Same(await Save(player.Saves, role), Convert.FromBase64String((string)saved["save"]!)), $"重启后{name}的存档和切换记录逐字节不变");
        }

        // 甲：结清已落盘，丢掉的结果重新取回。
        var a = m_players["甲"];
        var closed = await Save(a.Saves, a.Role);
        using (var opened = await Open(a, a.Branch))
            Require(Waiting(opened), "重启后甲开局：已结清，等待整批放行");
        using (var receipt = await Claim(a, a.Confirmed + 4))
            Require(receipt.Disposition == MergeSettleDisposition.SettledAwaitBatch && !receipt.State.HasPendingQueue &&
                receipt.State.ConfirmedSequence == closed["ConfirmedSequence"].ToInt64() && receipt.State.ConfirmedSequence == a.Confirmed + 4 &&
                Same(await Save(a.Saves, a.Role), closed.ToBson()), "重启后甲取回落盘的结清结果，存档逐字节不变");

        // 乙：上界和原分支都在，由原规则补完后一半。
        var b = m_players["乙"];
        var record = await Record(b);
        long upper = record["UpperSequence"].ToInt64();
        using (var opened = await Open(b, b.Branch))
        {
            Require(opened.Status == MergePlayStatus.Success && opened.PlayVersion == version && Settling(opened.Target) && opened.Snapshot.ConfirmedSequence == upper - 2,
                $"重启后乙用原分支续接，确认点 {upper - 2}，上界 {upper}");
            Adopt(b, opened);
        }
        Predict(b, 3);
        using (var wider = await Claim(b, b.Upper))
            Require(wider.State.PendingUpperSequence == upper && wider.State.ReleaseId == Source && wider.State.PreviousBranch == record["Branch"].AsString,
                "重启后不能扩大冻结过的上界，执行版本仍是原规则");
        using (var rest = await Send(b, b.Queue))
            Require(Confirms(rest, b.Queue.Take(2).ToArray(), MergePlayStatus.InvalidSequence) && await StageOf(b) == Settled &&
                (await Record(b))["ConfirmedSequence"].ToInt64() == upper, $"重启后乙补到上界 {upper} 正常结清，越界的一条没有结算");

        // 其余角色：没有队列，续接的正常结清，冷登录的走权威恢复。
        foreach (var name in new[] { "丙", "戊", "己", "庚" })
        {
            var player = m_players[name];
            bool cold = name != "丙";
            await Relogin(player);
            using (var opened = await Open(player, cold ? "" : player.Branch))
                Adopt(player, opened);
            using var claimed = await Claim(player, player.Confirmed, cold ? MergeSwitchEntry.ColdLogin : MergeSwitchEntry.Resume);
            Require(claimed.Disposition == MergeSettleDisposition.SettledAwaitBatch && await StageOf(player) == (cold ? Recovered : Settled) &&
                claimed.State.HasPendingQueue == cold && claimed.State.PendingUpperSequence == (cold ? 0 : player.Confirmed),
                $"{name}{(cold ? "冷登录且没声明过：权威恢复，不知道有没有丢" : "续接且没有队列：正常结清")}");
        }
        var settled = await Until(MergeBatch.AllSettled);
        Require(settled["switch"]!["roles"]!.Where(seat => !(bool)seat["absent"]!).All(seat => (bool)seat["closed"]!) && Identity(settled["current"]!).Release == Source,
            $"最后一个角色结清后停在全部结清：{settled["switch"]!["batch"]!["reason"]}，路由没有变");

        // 原先标记不必等的角色这时上线：它也要先结清。用主流程的账号，-From settle 跳过切换阶段时也有。
        var (absentGate, absentRole) = await login("", false);
        var absent = new Player("主流程账号", "", await Collection("MergeSaveData", absentRole)) { Gate = absentGate, Role = absentRole };
        using (var opened = await Open(absent, ""))
        {
            Require(opened.Status == MergePlayStatus.Success && Settling(opened.Target), "标记不必等的角色上线后按原规则开局，并得知要结清");
            Adopt(absent, opened);
        }
        Require(State(await Until(MergeBatch.Settling)) == MergeBatch.Settling, "有新的旧分支要结清，批次回到逐角色结清");
        using (await Claim(absent, absent.Confirmed, MergeSwitchEntry.ColdLogin)) { }
        await Until(MergeBatch.AllSettled);

        var cancelled = await m_operator.Operate("cancel", generation: 33);
        Require(Outcome(cancelled) == "cancelled" && !cancelled["switch"]!.HasValues, $"全部结清后运维取消：{cancelled["message"]}");
        foreach (var player in m_players.Values)
        {
            var save = await Save(player.Saves, player.Role);
            await Reopen(player, save["ConfirmedSequence"].ToInt64(), save["Switch"]["ConfirmedDigest"].AsString);
            await Play(player, 2);
        }
        Require(true, $"取消后 {m_players.Count} 个角色都从最终确认点按原规则开新分支，接着确认");
    }

    // ── 客户端一侧 ──

    // 采用快照：丢掉本地队列，从服务器进度重新预测。
    private void Adopt(Player player, G2C_OpenMergeResponse opened)
    {
        if (opened.Status != MergePlayStatus.Success)
            throw new InvalidOperationException($"结清-{player.Name}开局返回 {opened.Status}");
        player.Branch = opened.Branch;
        player.Prediction = new Prediction(rules, opened);
        player.Confirmed = opened.Snapshot.ConfirmedSequence;
        player.Digest = opened.Snapshot.Digest;
        player.Queue.Clear();
    }

    private static Step[] Predict(Player player, int count)
    {
        var steps = player.Prediction.Take(count);
        player.Queue.AddRange(steps);
        return steps;
    }

    private static void Confirm(Player player, Step[] steps)
    {
        player.Confirmed = steps[^1].Operation.Sequence;
        player.Digest = steps[^1].Digest;
        player.Queue.RemoveAll(steps.Contains);
    }

    private async FTask Play(Player player, int count)
    {
        var steps = Predict(player, count);
        using var confirmed = await Send(player, steps);
        if (!Confirms(confirmed, steps))
            throw new InvalidOperationException($"结清-{player.Name}的序号 {Range(steps)} 没有按预期确认：{confirmed.Status}");
        Confirm(player, steps);
    }

    private FTask<G2C_MergeCommandResponse> Send(Player player, IEnumerable<Step> steps)
        => MergeRpc.SubmitBatch(player.Gate, version, player.Branch, steps.Select(step => step.Operation).ToArray());

    private FTask<G2C_OpenMergeResponse> Open(Player player, string previousBranch)
        => MergeRpc.Open(player.Gate, version, previousBranch, player.Release, CandidateHost);

    private async FTask Relogin(Player player)
    {
        (player.Gate, var role) = await login(player.Suffix, false);
        if (role != player.Role)
            throw new InvalidOperationException("结清-重新登录换了角色");
    }

    // 同一进程断线续接：保留队列，拿到恢复分支。
    private async FTask Resume(Player player)
    {
        await Relogin(player);
        using var opened = await Open(player, player.Branch);
        Require(opened.Status == MergePlayStatus.Success && opened.Snapshot.ConfirmedSequence == player.Confirmed && opened.Snapshot.Digest == player.Digest &&
            Settling(opened.Target) && opened.PlayVersion == version, $"{player.Name}用原分支续接：按原规则换到恢复分支，确认点和摘要接得上，处置为先结清旧分支");
        player.Branch = opened.Branch;
    }

    // 批次取消后按原规则开新分支。
    private async FTask Reopen(Player player, long? confirmed = null, string? digest = null)
    {
        await Relogin(player);
        var old = player.Branch;
        using var opened = await Open(player, "");
        Require(opened.Status == MergePlayStatus.Success && opened.Branch != old && Continues(opened.Target) && opened.PlayVersion == version &&
            opened.Snapshot.ConfirmedSequence == (confirmed ?? player.Confirmed) && opened.Snapshot.Digest == (digest ?? player.Digest) &&
            MergeGame.Restore(rules, opened.Snapshot.State).ComputeStateDigest(opened.Snapshot.ConfirmedSequence) == opened.Snapshot.Digest,
            $"取消后{player.Name}按原规则开新分支，进度停在确认点 {opened.Snapshot?.ConfirmedSequence}");
        Adopt(player, opened);
    }

    // 结清声明，默认照实填写；change 用来改坏某个字段，gate 用来换成别人的会话。
    private async FTask<G2C_MergeSettleResponse> Claim(Player player, long upper, MergeSwitchEntry entry = MergeSwitchEntry.Resume,
        Action<CSMergeSwitchState>? change = null, Session? gate = null, string? branch = null)
    {
        var request = C2G_MergeSettleRequest.Create();
        var state = CSMergeSwitchState.Create();
        state.Branch = branch ?? player.Branch;
        state.LoadedReleaseId = player.Release;
        state.ReleaseId = player.Release;
        state.PlayVersion = version;
        state.Target = CSMergeVersionTarget.Create();
        state.Target.PlayVersion = m_targetPlay;
        state.Target.ReleaseId = Target;
        state.Target.Generation = m_generation;
        state.CanSettle = true;
        state.Entry = entry;
        state.HasPendingQueue = upper > player.Confirmed;
        state.ConfirmedSequence = player.Confirmed;
        state.ConfirmedDigest = player.Digest;
        state.PendingUpperSequence = upper;
        change?.Invoke(state);
        request.State = state;
        var response = (G2C_MergeSettleResponse)await (gate ?? player.Gate).Call(request);
        return response.ErrorCode == 0 ? response : throw new InvalidOperationException($"结清-回执 RPC 返回 {response.ErrorCode}");
    }

    // ── 核对 ──

    private async FTask RequireRecovered(Player player, G2C_MergeSettleResponse claimed, int reason, long upper, string check)
    {
        var record = await Record(player);
        Require(claimed.Disposition == MergeSettleDisposition.SettledAwaitBatch && claimed.State is { HasPendingQueue: true } state && state.PendingUpperSequence == upper &&
            state.ConfirmedSequence == player.Confirmed && record["Stage"] == Recovered && record["Reason"] == reason && record["UpperSequence"].ToInt64() == upper &&
            record["ConfirmedSequence"].ToInt64() == player.Confirmed && (await Save(player.Saves, player.Role))["ConfirmedSequence"].ToInt64() == player.Confirmed,
            $"{check}：记为权威恢复（原因 {reason}），确认点停在 {player.Confirmed}，到 {upper} 为止的未确认部分作废，不算正常结清");
    }

    private static bool Continues(CSMergeVersionTarget? target) => target is { Action: MergeVersionAction.Continue, ReleaseId: Source };

    private bool Settling(CSMergeVersionTarget? target) => target is { Action: MergeVersionAction.SettleOldBranch, ReleaseId: Target } &&
        target.Generation == m_generation && target.PlayVersion == m_targetPlay && target.MinHostVersion == CandidateHost;

    private bool Waiting(G2C_OpenMergeResponse opened)
        => opened.Status == MergePlayStatus.VersionMismatch && opened.Snapshot == null && string.IsNullOrEmpty(opened.Branch) && Settling(opened.Target);

    private static async FTask<BsonDocument> Record(Player player) => (await Save(player.Saves, player.Role))["Switch"].AsBsonDocument;

    private async FTask<int> StageOf(Player player)
        => (await Save(player.Saves, player.Role)).GetValue("Switch", BsonNull.Value) is BsonDocument record && record["Generation"].ToInt64() == m_generation ? record["Stage"].ToInt32() : 0;

    private async FTask<BsonDocument> BatchOf(long generation)
        => await m_players["甲"].Saves.Database.GetCollection<BsonDocument>("MergeSwitchBatch").Find(new BsonDocument("_id", generation)).FirstAsync();

    // 这个集合的下一次写入直接报错、不执行，只生效一次。
    private static async FTask FailNextWrite(IMongoCollection<BsonDocument> collection)
        => await collection.Database.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", new BsonDocument("times", 1) },
            { "data", new BsonDocument { { "failCommands", new BsonArray { "update" } }, { "namespace", collection.CollectionNamespace.FullName }, { "errorCode", 2 } } }
        });

    private static bool Same(BsonDocument document, byte[] expected) => document.ToBson().AsSpan().SequenceEqual(expected);

    // 这个会话最近收到的、裁决为 disposition 的通知，最多等 10 秒。
    private static async FTask<SwitchNotice> Notice(Player player, MergeSettleDisposition disposition)
    {
        for (int waited = 0; waited < 10000; waited += 50)
        {
            if (SwitchNotifyHandler.Received.LastOrDefault(item => item.Session == player.Gate && item.Disposition == disposition) is { } notice)
                return notice;
            await Task.Delay(50);
        }
        throw new InvalidOperationException($"结清-{player.Name} 10 秒内没有收到裁决为 {disposition} 的通知");
    }

    // ── 运维一侧 ──

    private static class MergeBatch
    {
        public const string Settling = "Settling", AllSettled = "AllSettled";
    }

    private static string SwitchCommand(string candidate, long generation, string[] releases, long[] absent) => new JObject
    {
        ["action"] = "switch", ["candidate"] = candidate, ["generation"] = generation, ["settleReleases"] = new JArray(releases), ["absent"] = new JArray(absent)
    }.ToString();

    private FTask<JObject> Switch(string candidate, long generation, string[] releases, long[] absent)
        => m_operator.Execute(SwitchCommand(candidate, generation, releases, absent));

    // 前面各阶段留下的账号：没有登录，标记不必等。
    private async FTask<long[]> Others()
    {
        var saves = m_players["甲"].Saves;
        var mine = m_players.Values.Select(player => player.Role).ToHashSet();
        return (await saves.Find(new BsonDocument()).Project(new BsonDocument("_id", 1)).ToListAsync()).Select(item => item["_id"].ToInt64()).Where(role => !mine.Contains(role)).ToArray();
    }

    private static string State(JObject status) => (string?)status["switch"]?["batch"]?["state"] ?? "";

    private static JToken Seat(JObject status, Player player) => status["switch"]!["roles"]!.Single(seat => (long)seat["role"]! == player.Role);

    private async FTask<JObject> Until(string state)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            var status = await m_operator.Operate("status");
            if (State(status) == state && (state != MergeBatch.Settling || status["switch"]!["roles"]!.All(seat => (bool)seat["absent"]! || seat["stage"]!.ToString() != "None")))
                return status;
        }
        throw new InvalidOperationException($"结清-批次没有走到 {state}：{(await m_operator.Operate("status"))["switch"]}");
    }

    private static string Range(IReadOnlyList<Step> steps) => $"{steps[0].Operation.Sequence}–{steps[^1].Operation.Sequence}";

    private static void Require(bool condition, string check, bool quiet = false)
    {
        if (!condition)
            throw new InvalidOperationException($"规则切换结清-{check}");
        if (!quiet)
            Console.WriteLine($"PASS 规则切换结清-{check}");
    }
}
