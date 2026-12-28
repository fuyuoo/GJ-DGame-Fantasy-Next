using Fantasy;
using Fantasy.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;
using static GameplayOperator;
using static SaveCheck;

// 数据库读写都不可用、命令重做、生效后再激活修复、批次途中重新部署。每一步开始和结束时甲乙丙都按当前规则在玩。
sealed partial class ReleaseCheck
{
    // 生效后又激活同规则修复：带着旧队列的旧客户端按开局回包里的新代次来问，仍要得到它那一批的结论。
    private async FTask AskedWithALaterGeneration()
    {
        m_operator.Admit("fix-55", 55, "fix", m_changeRules);
        var repaired = new Side("fix-55", m_now.Play, m_now.Rules);
        Require(Outcome(await m_operator.Operate("activate", "fix-55")) == "activated", "生效后激活同规则的修复，代次 55");
        Enter(repaired, 55);

        // 甲的旧设备：最后两步在服务器已结清，确认没收到。
        var old = m_oldDevice;
        long settled = old.Confirmed;
        old.Confirmed -= 2;
        await Relogin(old);
        using (var opened = await Open(old, old.Branch, m_old))
            Require(opened.Target is { Action: MergeVersionAction.UpdateRelogin, Generation: 55 }, "旧客户端开局：要求更新，目标是修复的代次", quiet: true);
        using (var answer = await Claim(old, settled, target: repaired, generation: 55, side: m_old))
            Require(answer.Disposition == MergeSettleDisposition.TargetEffective && answer.State is { HasPendingQueue: false } state && state.ConfirmedSequence == settled &&
                state.ConfirmedDigest == old.Digest && state.Target is { Generation: 51, Action: MergeVersionAction.UpdateRelogin },
                $"已结清的旧客户端用代次 55 来问：答它参加的代次 51 已生效，确认点 {settled}，没有作废的操作（{answer.Disposition}，代次 {answer.State?.Target?.Generation}）");
        var late = this["辛"];
        await Relogin(late);
        using (var answer = await Claim(late, late.Confirmed + 2, target: repaired, generation: 55, side: m_old))
            Require(answer.Disposition == MergeSettleDisposition.TargetEffective && answer.State is { HasPendingQueue: true, Target.Generation: 51 },
                $"没登录过的旧客户端用代次 55 来问：答最近生效的代次 51，手里的操作作废（{answer.Disposition}，代次 {answer.State?.Target?.Generation}）");
        await Reopen(this["甲"]);
        using (var answer = await Claim(this["甲"], this["甲"].Confirmed, target: repaired, generation: 55))
            Require(answer.Disposition == MergeSettleDisposition.NotYet && answer.State == null, "已经在执行当前规则的客户端来问：没有要结清的批次");
    }

    // 发起已写入但报错，紧接着激活或撤回实现。这时执行的是修复版、上一版本还在，两条命令都有东西可换。
    private async FTask BegunThenReplaced()
    {
        m_operator.Admit("fix-59", 59, "fix", m_changeRules);
        // 批次读不到，就不知道有没有没结束的：两条命令都不能动。
        var unread = File.ReadAllBytes(m_operator.Pointer);
        await RefuseReadsAndWrites(m_batches, 0);
        var activated = await m_operator.Execute(Command("activate", "fix-59"));
        var withdrawn = await m_operator.Execute(Command("withdraw", generation: 59));
        await Clear(m_saves);
        foreach (var (failed, check) in new[] { (activated, "激活"), (withdrawn, "撤回实现") })
            Require((int)failed["code"]! == Failed && Current(failed) == (m_now.Release, m_current) && File.ReadAllBytes(m_operator.Pointer).AsSpan().SequenceEqual(unread),
                $"读不到批次时{check}：执行失败，路由和指针不变；{Outcome(failed)}（{failed["code"]}），执行 {Current(failed)}：{failed["message"]}");
        foreach (var (generation, command, check) in new[]
        {
            (57L, Command("activate", "fix-59"), "激活"), (58L, Command("withdraw", generation: 59), "撤回实现")
        })
        {
            (m_target, m_generation) = (Other, generation);
            var others = await Others(Active);
            var pointer = File.ReadAllBytes(m_operator.Pointer);
            await FailNextWriteAfterApply(m_batches);
            string first = m_operator.Issue(SwitchCommand("", generation, others)), second = m_operator.Issue(command);
            var (written, refused) = (await m_operator.Result(first), await m_operator.Result(second));
            Require((int)written["code"]! == Interrupted, $"发起代次 {generation} 已写入但报错：{written["message"]}", quiet: true);
            Require((int)refused["code"]! == Rejected && ((string)refused["message"]!).Contains($"代次 {generation} ") && Current(refused) == (m_now.Release, m_current) &&
                File.ReadAllBytes(m_operator.Pointer).AsSpan().SequenceEqual(pointer),
                $"发起已写入但报错，紧接着{check}：接上库里那一批并拒绝，路由和指针不变；{Outcome(refused)}（{refused["code"]}），执行 {Current(refused)}，指针代次 {PointerGeneration()}：{refused["message"]}");
            await Cancel(generation);
        }
    }

    // 撤回已写指针、换了路由，结果文件却没写成：同一条命令再执行一次。
    private async FTask WithdrawnTwice()
    {
        var id = m_operator.Issue(Command("withdraw", generation: 56));
        Require(Outcome(await m_operator.Result(id)) == "withdrawn", "撤回修复", quiet: true);
        Enter(Rules("rules-50"), 56);
        var again = await m_operator.Redo(id);
        Require((Outcome(again), (int)again["code"]!) == ("already-withdrawn", 0) && Current(again) == ("rules-50", 56) && PointerGeneration() == 56,
            $"撤回后结果丢失、命令重做：答已经撤回（{again["code"]}）：{again["message"]}");
        await CheckAll("撤回修复后");
    }

    // 提交那次写库失败，之后连读也失败，冻结中再交一次放行。
    private async FTask ReleasedAgainWhileFrozen()
    {
        await BeginSettled("", 80);
        await Task.Delay(500);
        // 第一次放行先读一次批次，再写提交。
        await RefuseReadsAndWrites(m_batches, 1);
        var failed = await m_operator.Execute(ReleaseCommand(80, Client));
        Require((int)failed["code"]! == Interrupted, $"提交写库失败：{failed["message"]}");
        var again = await m_operator.Execute(ReleaseCommand(80, Client));
        Require((int)again["code"]! != 0, $"冻结中库也读不出，再交一次放行：{again["message"]}");
        await Clear(m_saves);
        await Until("解除冻结", async () => { using var opened = await Open(this["甲"], "", m_now); return !IsFrozen(opened) && Settling(opened.Target); });
        Require(await BatchState(80) == AllSettled, "数据库恢复后自动解除冻结，仍等待放行");
        await Release(Client);
        await CheckAll("冻结中重发放行，恢复后重新放行");
    }

    // 批次已写入，推进时读库失败：照实说明，之后自己继续。
    private async FTask BegunButNotAdvanced()
    {
        (m_target, m_generation) = (Other, 81);
        var others = await Others(Active);
        // 上一批放行后约一秒还会再核对一次，等它过去，免得多占一次读。
        await Task.Delay(1500);
        // 批次集合上依次是：查没结束的批次、查代次、写入、推进时再查。
        await RefuseReadsAndWrites(m_batches, 3);
        var begun = await m_operator.Execute(SwitchCommand("", 81, others));
        await Clear(m_saves);
        await UntilState("Settling");
        Require((int)begun["code"]! == Interrupted && State(begun) == "Paused" && ((string)begun["message"]!).Contains("已写入"),
            $"发起时批次已写入、推进失败：说明已写入，数据库恢复后自己继续；{begun["message"]}");
        await Cancel(81);
    }

    // 发起已写入但报错，紧接着又来一条更高代次的发起。
    private async FTask BegunTwice()
    {
        (m_target, m_generation) = (Other, 82);
        var others = await Others(Active);
        await FailNextWriteAfterApply(m_batches);
        string first = m_operator.Issue(SwitchCommand("", 82, others)), second = m_operator.Issue(SwitchCommand("", 83, others));
        var (written, refused) = (await m_operator.Result(first), await m_operator.Result(second));
        Require((int)written["code"]! == Interrupted && (int)refused["code"]! == Rejected && ((string)refused["message"]!).Contains("代次 82") &&
            await m_batches.CountDocumentsAsync(new BsonDocument("_id", 83L)) == 0, $"发起已写入但报错，紧接着再发起：接上库里那一批并拒绝；{refused["message"]}");
        await Cancel(82);
    }

    // 通知记进存档了却没推出去：之后要补推；一直没有回应的在线玩家隔一段时间再推，不密集。
    private async FTask NoticeLost()
    {
        foreach (var player in Active)
            await Reopen(player);
        (m_target, m_generation) = (Other, 84);
        var others = await Others(Active);
        SwitchNotifyHandler.Received.Clear();
        await FailNextWriteAfterApply(m_saves);
        await m_operator.Execute(SwitchCommand("", 84, others));
        foreach (var player in Active)
            Require((await Notice(player, MergeSettleDisposition.NotYet)).Generation == 84, $"通知写库已写入但报错：{player.Name}仍收到结清通知");

        // 用对不上的声明保持连接：不改存档，也不算回应。
        var a = this["甲"];
        int Notices() => SwitchNotifyHandler.Received.Count(item => item.Session == a.Gate && item.Disposition == MergeSettleDisposition.NotYet);
        int before = Notices();
        for (int second = 0; second < 18; second += 3)
        {
            using (await Claim(a, a.Confirmed, generation: 999)) { }
            await Task.Delay(3000);
        }
        int more = Notices() - before;
        Require(more is 1 or 2, $"甲一直没有回应：18 秒里又推了 {more} 次");
        await Cancel(84);
    }

    // 取消已写库，之后通知途中读存档失败：结果仍是已取消。
    private async FTask CancelledButNotAnnounced()
    {
        m_target = Other;
        await Begin("", 85, Active);
        await RefuseReads(m_saves);
        var cancelled = await m_operator.Operate("cancel", generation: 85);
        await Clear(m_saves);
        Require((Outcome(cancelled), (int)cancelled["code"]!) == ("cancelled", 0) && await BatchState(85) == 3 && !cancelled["switch"]!.HasValues,
            $"取消已写库、通知途中读库失败：照实答已取消；{cancelled["message"]}");
        await CheckAll("取消后");
    }

    // 批次途中重新部署同一套规则，代次比批次高：放行后下次启动会认不出规则，所以不能放行，只能取消。
    private async FTask RedeployedWhileSettled()
    {
        Require(m_now == m_old, "部署的就是当前规则", quiet: true);
        await BeginSettled("", 86);
        m_authority.Kill();
        await m_authority.Start("redeployed", ("DGAME_RELEASE_GENERATION", "90"));
        var refused = await m_operator.Execute(ReleaseCommand(86, Client));
        Require((int)refused["code"]! == Rejected && State(refused) == "Paused" && ((string)refused["message"]!).Contains("代次 90") && Current(refused) == (Bundled, 90),
            $"批次途中用更高代次重新部署原规则：暂停、不能放行；{refused["message"]}");
        await Cancel(86, check: false);
        m_authority.Kill();
        await m_authority.Start("redeployed-back");
        await CheckAll("重新部署、取消之后");
    }

    // 已经提交、还没补完时换成更高代次的原规则：补完之前就拒绝。
    private async FTask RedeployedAfterCommit()
    {
        await BeginSettled("", 87);
        var id = await CommitOnly();
        var before = await AllSaves();
        Require(await m_authority.Refuses("redeployed-committed", "部署代次 90", ("DGAME_RELEASE_GENERATION", "90")) && Same(before, await AllSaves()) && await BatchState(87) == Committed,
            "已提交还没补完时用更高代次重新部署原规则：补完之前就拒绝就绪，存档和批次不变");
        await Restart("redeployed-committed-back", id, "换回原部署");
    }

    // 激活指针早已被代次更高的部署取代：不拿它判断，照常补完。
    private async FTask SupersededPointer()
    {
        await BeginSettled("", 88);
        var id = await CommitOnly();
        File.WriteAllBytes(m_operator.Pointer, ReplacePlay(File.ReadAllBytes(m_operator.Pointer), "merge-other", 30));
        await Restart("superseded-pointer", id, "指针早已被代次 40 的部署取代", ("DGAME_RELEASE_GENERATION", "40"));
    }

    // 停在“刚提交、一份存档都没切”，权威 Game 已杀掉。
    private async FTask<string> CommitOnly()
    {
        await RefuseWrites(m_saves, 0, 6000);
        var id = m_operator.Issue(ReleaseCommand(m_generation, Client));
        await Until("提交", async () => await BatchState(m_generation) == Committed);
        await Interrupt(id, keepCommand: true);
        return id;
    }

    /// <summary>当前规则之外的那一套，不给候选名发起时的目标。</summary>
    private Side Other => m_now == m_old ? Rules("rules-70") : m_old;

    private async FTask Cancel(long generation, bool check = true)
    {
        var cancelled = await m_operator.Operate("cancel", generation: generation);
        Require((int)cancelled["code"]! == 0 && await BatchState(generation) == 3, $"代次 {generation} 可以取消", quiet: true);
        if (check)
            await CheckAll($"代次 {generation} 取消后");
    }
}
