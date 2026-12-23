using Fantasy;
using Fantasy.ConfigTable;
using Fantasy.Database;
using Fantasy.Helper;
using Fantasy.Tasks;
using GameplayCandidate;
using GameplayContract;
using MongoDB.Driver;

namespace Hotfix;

/// <summary>
/// 一批规则切换的发起、推进、取消和中断恢复：暂停 ⇄ 逐角色结清 ⇄ 全部结清（等待整批放行），放行之前任何时候可取消。
/// 状态每次都从库里的批次和各角色存档重新算出，内存里只留批次的只读副本，所以进程中断后接着算就是同一个结论。
/// 放行之前路由不动，全部角色仍由原规则处理；放行和之后的补完见 <see cref="MergeSwitchReleaseSystem"/>。
/// 锁的顺序：先批次锁，再逐个取玩家锁；拿着玩家锁时只能 <see cref="RequestCheck"/>。
/// </summary>
public static class MergeSwitchBatchSystem
{
    /// <summary>读写库失败后隔多久再核对批次，毫秒。</summary>
    internal const int RetryMilliseconds = 1000;
    /// <summary>通知过、一直没有回应的角色隔多久再推一次，毫秒。通知可能没送到，而在线却不操作的玩家不会自己来问。</summary>
    private const int RenotifyMilliseconds = 15000;

    /// <summary>参加本批的一个角色，字段取自它的存档。</summary>
    /// <param name="CanSettle">最近一次开局的客户端有没有结清能力。</param>
    /// <param name="Absent">运维标记不必等，且批次期间没有来过。</param>
    /// <param name="Revoked">邀请已撤销，等撤销确认终止它并取消本批。</param>
    public sealed record Seat(long Role, string LoadedRelease, bool CanSettle, MergeSwitchStage Stage, bool Absent, bool Revoked)
    {
        public bool Closed => Stage >= MergeSwitchStage.Settled;
    }

    /// <summary>有角色的切换阶段或装载版本变了，下一轮轮询时重新核对。</summary>
    public static void RequestCheck(this GameplayRouteComponent self)
    {
        if (self.Batch != null)
            self.RecheckAt = TimeHelper.Now;
    }

    internal static FTask<WaitCoroutineLock> LockBatch(this GameplayRouteComponent self)
        => self.Scene.CoroutineLockScheduler.Wait(CoroutineLockType.MergeSwitchBatchLock, 0, "MergeSwitchBatch");

    internal static async FTask<MergeSwitchBatch?> Unfinished(IDatabase database)
        => (await database.QueryObjects<MergeSwitchBatch>(batch => batch.State != MergeBatchState.Cancelled && batch.State != MergeBatchState.Effective)).SingleOrDefault();

    /// <summary>
    /// 启动时接上还没放行的批次（已放行的在选定路由之前就补完了）。原规则必须还能执行，否则不就绪；
    /// 目标候选坏了不影响旧分支结清，只让批次暂停。
    /// </summary>
    public static async FTask ResumeBatch(this GameplayRouteComponent self)
    {
        if (await Unfinished(self.Scene.World.Database) is not { } batch)
            return;
        var executing = self.Route.Current;
        if (self.Home is not { } home)
            throw new InvalidOperationException($"部署未就绪（规则切换）：代次 {batch.Id} 的批次还没结束，须绑定 {GameplayRouteComponentSystem.RootVariable}");
        if (executing.PlayVersion != batch.PlayVersion)
        {
            throw new InvalidOperationException($"部署未就绪（规则切换）：代次 {batch.Id} 的批次还没结束，旧分支要由规则 {batch.PlayVersion} 结清，" +
                $"本次启动装载的是 {executing.PlayVersion}");
        }

        try
        {
            MergePlayLoader.Unload((await Task.Run(() => MergeSwitchReleaseSystem.BuildTarget(home, batch))).Play);
        }
        catch (Exception error) when (GameplayRouteComponentSystem.Unavailable(error))
        {
            self.TargetProblem = $"目标候选不可用：{error.Message}";
        }
        self.Batch = batch;
        self.RequestCheck();
        Log.Info($"规则切换：接上代次 {batch.Id} 的批次（{batch.State}），原规则 {batch.PlayVersion}，目标 {batch.TargetRelease}{self.TargetProblem}");
    }

    /// <summary>
    /// 发起一批：准入并核对存档，写下批次后立即推进一次。写批次之前失败什么都不改；从那次写入起失败都答 interrupted，之后自动按库里的接着做。
    /// 没给候选名时是撤回规则：目标取上一次生效的切换之前的规则，内容不变、代次更高。点名的候选若比当前代次旧，按过期投放拒绝。
    /// 当前执行的必须是候选，所以批次的原规则和目标都在准入目录里，重新部署也还在。
    /// </summary>
    public static async FTask<GameplayReply> BeginBatch(this GameplayRouteComponent self, GameplayCommand command)
    {
        using var batchLock = await self.LockBatch();
        var home = self.Home!;
        var database = self.Scene.World.Database;
        // 上一次发起可能已写入但报错：先以库里的为准。
        await self.Advance();
        self.RefuseDuringBatch();
        var executing = self.Route.Current;
        // 随程序的玩法换一次部署就没有了，切换期间没登录的角色之后要靠磁盘上的原规则才能切换。
        if (executing.Target.Candidate == null)
        {
            throw new InvalidDataException($"当前规则由随程序的玩法 {executing.Target.Release}（代次 {executing.Generation}）执行，重新部署后就装不回来，不能切换或撤回规则：" +
                $"先把当前规则打包成代次高于 {executing.Generation} 的候选，准入并激活，再发起");
        }
        if (command.SettleReleases is not { Count: > 0 } releases || releases.Any(string.IsNullOrEmpty))
            throw new InvalidDataException("要给出有结清能力的客户端发布号 settleReleases");

        GameplayTarget content;
        long manifestGeneration = 0;
        if (command.Candidate.Length > 0)
        {
            var candidate = await Task.Run(() => home.Verify(command.Candidate, executing.Generation));
            if (candidate.Manifest.PlayVersion == executing.PlayVersion)
                throw new InvalidDataException($"{command.Candidate} 与当前规则相同，用 activate");
            content = new GameplayTarget(candidate.Manifest.Release, command.Candidate, candidate.ManifestSha256);
            manifestGeneration = candidate.Manifest.Generation;
        }
        else
        {
            content = self.Effective is { } last ? MergeSwitchReleaseSystem.Source(last) : throw new InvalidDataException("没有可撤回的规则：规则还没有切换过");
        }
        if (command.Generation <= executing.Generation || command.Generation < manifestGeneration ||
            await database.ExistObject<MergeSwitchBatch>(item => item.Id >= command.Generation))
        {
            throw new CandidateException(CandidateFailure.Stale, $"切换代次 {command.Generation} 须高于当前代次 {executing.Generation} 和以往每一批，" +
                $"点名候选时还不能低于它清单里的代次 {manifestGeneration}");
        }

        var absent = command.Absent ?? [];
        // 原规则要一直留到最后一个角色结清，中途重启得靠磁盘上的这一份装回来。
        try
        {
            MergePlayLoader.Unload((await Task.Run(() => GameplayRouteComponentSystem.Build(home, executing.Target, executing.Generation))).Play);
        }
        catch (Exception error) when (GameplayRouteComponentSystem.Unavailable(error))
        {
            throw new InvalidDataException($"原规则 {executing.Target.Release} 不能从磁盘重新装回，结清中途重启会接不上，不能切换：{error.Message}");
        }

        var target = await Task.Run(() => GameplayRouteComponentSystem.Build(home, content, command.Generation));
        try
        {
            var play = target.Play;
            if (play.PlayVersion == executing.PlayVersion)
                throw new InvalidDataException($"{content.Release} 与当前规则相同");
            var revoked = await RevokedRoles(database);
            await GameplayRouteComponentSystem.EachSave(database, executing.PlayVersion, (role, state, _) =>
            {
                if (!revoked.Contains(role) && !SameState(executing.Play, play, role, state) && !absent.Contains(role))
                    throw new CandidateException(CandidateFailure.Restore, $"当前版读不出角色 {role} 的存档，它无法结清；确认不必等它时放进 absent");
            });
        }
        finally
        {
            MergePlayLoader.Unload(target.Play);
        }

        var batch = new MergeSwitchBatch
        {
            Id = command.Generation,
            State = MergeBatchState.Paused,
            Reason = "刚发起",
            PlayVersion = executing.PlayVersion,
            SourceRelease = executing.Target.Release,
            SourceCandidate = executing.Target.Candidate,
            SourceManifestSha256 = executing.Target.ManifestSha256!,
            TargetPlayVersion = target.PlayVersion,
            TargetRelease = content.Release,
            TargetCandidate = content.Candidate!,
            TargetManifestSha256 = content.ManifestSha256!,
            TargetMinHost = target.MinHost?.ToString() ?? string.Empty,
            SettleReleases = [.. releases],
            Absent = [.. absent],
            ChangedAt = TimeHelper.Now
        };
        self.TargetProblem = null;
        bool stored = false;
        try
        {
            await self.Store(batch);
            stored = true;
            await self.Advance();
        }
        catch (Exception error)
        {
            return GameplayReply.Interrupt($"代次 {batch.Id} {(stored ? "已写入，推进时中断" : "写库报错，有没有发起以数据库为准")}", error);
        }
        return new GameplayReply(self.Batch?.State.ToString() ?? nameof(MergeBatchState.Cancelled), self.Batch?.Reason ?? string.Empty);
    }

    /// <summary>批次没结束时不能换实现，也不能再发起一批：旧分支还要靠当前这一版结清。</summary>
    public static void RefuseDuringBatch(this GameplayRouteComponent self)
    {
        if (self.Batch != null)
            throw new InvalidDataException($"代次 {self.Batch.Id} 的规则切换还没结束（{self.Batch.State}），先取消或等它放行");
    }

    /// <summary>运维取消。</summary>
    public static async FTask<GameplayReply> CancelBatch(this GameplayRouteComponent self, long generation)
    {
        if (self.Batch?.Id != generation)
            throw new InvalidDataException($"没有代次 {generation} 的未结束批次");
        if (self.Frozen)
            throw new InvalidDataException($"代次 {generation} 正在放行或已经放行，不能取消；要退回原规则，用更高代次再发起一批切换（不给候选名）");
        try
        {
            return new GameplayReply("cancelled", await self.Cancel(generation, "运维取消"));
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            return GameplayReply.Interrupt($"代次 {generation} 取消时写库报错，有没有取消以数据库为准", error);
        }
    }

    /// <summary>到时间就重新核对批次；读写库失败时稍后再来，不改变已写下的状态。</summary>
    public static async FTask CheckBatch(this GameplayRouteComponent self)
    {
        if (self.RecheckAt is not { } due || due > TimeHelper.Now)
            return;
        try
        {
            using var batchLock = await self.LockBatch();
            await self.Advance();
        }
        catch (Exception error) when (error is MongoException or TimeoutException || GameplayRouteComponentSystem.Unavailable(error))
        {
            // 后一类只会出现在已放行的批次上：目标装不回来或激活指针写不进去，玩家一直冻结到补完。Advance 已约好下一次。
            Log.Warning($"规则切换批次核对失败，稍后重试：{error.GetType().Name}{(error is MongoException or TimeoutException ? "" : $"：{error.Message}")}");
        }
    }

    // 持批次锁调用，抛异常时已约好下一次核对：放行途中一直冻结着，不能没有人再来。
    // 先清掉核对标记再读，读的过程中又有变化会留下新的标记。
    internal static async FTask Advance(this GameplayRouteComponent self)
    {
        self.RecheckAt = null;
        try
        {
            await self.AdvanceOnce();
        }
        catch
        {
            self.RecheckAt = TimeHelper.Now + RetryMilliseconds;
            throw;
        }
    }

    private static async FTask AdvanceOnce(this GameplayRouteComponent self)
    {
        var database = self.Scene.World.Database;
        // 上一次写批次可能已写入但报错，以库里的为准。
        var unfinished = await Unfinished(database);
        if (unfinished == null && self.Frozen)
            self.Effective = await MergeSwitchReleaseSystem.LastEffective(database);
        self.Batch = unfinished;
        // 放行途中写库结果不明时留着冻结：库里是已放行就补完，否则没有提交过，原规则接着服务。
        self.Frozen = unfinished?.State == MergeBatchState.Committed;
        if (unfinished is not { } batch)
            return;
        if (self.Frozen)
        {
            await self.Complete(batch);
            return;
        }

        // 批次里有人被撤销时一直算没结清，直到撤销确认取消本批。
        var waiting = (await Seats(database, batch)).Where(seat => !seat.Absent && (!seat.Closed || seat.Revoked)).ToArray();
        var unable = waiting.Where(seat => !seat.CanSettle && !seat.Revoked).ToArray();
        var executing = self.Route.Current;
        // 放行后指针记的是批次代次：执行的版本代次不低于它时，下次启动会改用这次部署、认不出已生效的规则。放行也先走到这里。
        var problem = executing.Generation >= batch.Id
            ? $"当前执行的 {executing.Target.Release} 是代次 {executing.Generation}，不低于批次代次 {batch.Id}（批次途中重新部署过）：不能放行，取消后用更高代次重发"
            : self.TargetProblem;
        var (state, reason) = problem != null ? (MergeBatchState.Paused, problem)
            : unable.Length > 0 ? (MergeBatchState.Paused, $"没有结清能力的角色 {unable.Length} 个：" +
                string.Join("，", unable.Select(seat => $"{seat.Role}（{(seat.LoadedRelease.Length > 0 ? seat.LoadedRelease : "发布号未知")}）")))
            : waiting.Length > 0 ? (MergeBatchState.Settling, $"还有 {waiting.Length} 个角色没结清")
            : (MergeBatchState.AllSettled, "等待整批放行");
        if (batch.State != state || batch.Reason != reason)
        {
            batch = batch with { State = state, Reason = reason, ChangedAt = TimeHelper.Now };
            await self.Store(batch);
            Log.Info($"规则切换：代次 {batch.Id} {state}，{reason}");
        }
        if (state != MergeBatchState.Settling)
            return;
        bool again = TimeHelper.Now >= self.RenotifyAt;
        var unanswered = waiting.Where(seat => seat.Stage <= MergeSwitchStage.Notified && !seat.Revoked).ToArray();
        foreach (var seat in unanswered.Where(seat => again || seat.Stage < MergeSwitchStage.Notified))
            await self.Notify(batch, seat.Role);
        // 放在推完之后：中途失败时下一轮从头再推。
        if (again)
            self.RenotifyAt = TimeHelper.Now + RenotifyMilliseconds;
        if (unanswered.Length > 0)
            self.RecheckAt ??= self.RenotifyAt;
    }

    // 记下已通知并推送；已通知过、还没回应的只再推一次。不在线时由 Gate 丢弃。
    private static async FTask Notify(this GameplayRouteComponent self, MergeSwitchBatch batch, long role)
    {
        var database = self.Scene.World.Database;
        using var playerLock = await MergeSaveAccess.Lock(self.Scene, role, "MergeSwitchNotify");
        using var lease = self.Route.Take();
        if (!await AccountAccess.RoleAllowed(database, role))
            return;
        using var stored = await MergeSaveAccess.Read(database, role);
        if (!stored.RunnableBy(lease.Version.Play))
            return;
        var save = stored.Data;
        bool changed = MergeSettlement.Notify(batch, save, lease.Version);
        if (MergeSettlement.Of(batch, save)?.Stage != MergeSwitchStage.Notified)
            return;
        var digest = Digest(lease.Version, save);
        if (changed)
            await database.Save(save);
        self.Push(batch, save, lease.Version, digest);
    }

    /// <summary>
    /// 撤销确认时调用：在玩家锁内终止这个角色并保留最终确认点。它在本批里时返回批次代次，调用方在写撤销确认之前要取消这一批；
    /// 不在、或本批已经放行时返回 0：放行后的撤销只拒绝访问，不影响其他角色。中途中断后重来结果相同。
    /// </summary>
    public static async FTask<long> TerminateRevoked(this GameplayRouteComponent self, long role)
    {
        var database = self.Scene.World.Database;
        using var playerLock = await MergeSaveAccess.Lock(self.Scene, role, "AccountRevocation");
        if (self.Batch is not { State: not MergeBatchState.Committed } batch)
            return 0;
        self.RequestCheck();
        using var lease = self.Route.Take();
        using var stored = await MergeSaveAccess.Read(database, role);
        if (stored.Data is not { } save || MergeSettlement.Of(batch, save) is not { Stage: >= MergeSwitchStage.Notified } record)
            return 0;
        // 读不出的存档照样终止，只是没有摘要。
        var digest = string.Empty;
        try
        {
            if (stored.RunnableBy(lease.Version.Play))
                digest = Digest(lease.Version, save);
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException)
        {
            Log.Warning($"规则切换：被撤销的角色 {role} 存档读不出（{error.GetType().Name}）");
        }
        if (MergeSettlement.Revoke(record, save, digest, TimeHelper.Now))
        {
            await database.Save(save);
            Log.Info($"规则切换：角色 {role} 的邀请在代次 {batch.Id} 中撤销，终止于确认点 {save.ConfirmedSequence}");
        }
        self.Push(batch, save, lease.Version, digest);
        return batch.Id;
    }

    /// <summary>
    /// 取消一批并通知已接到结清通知的角色。已关闭的分支仍然关闭，仍受邀的角色下次开局换新分支；没结清的接着用原分支。
    /// 通知没送到时，客户端重发结清回执也会得到批次已取消。返回按有效名单重新预检的结果；重来由运维以更高代次再发起。
    /// </summary>
    public static async FTask<string> Cancel(this GameplayRouteComponent self, long generation, string reason)
    {
        using var batchLock = await self.LockBatch();
        if (self.Batch is not { } batch || batch.Id != generation)
            return "本批已经结束";
        return batch.State == MergeBatchState.Committed ? "本批已经放行，不能取消" : await self.CancelLocked(batch, reason);
    }

    // 持批次锁调用。只有写下取消那一次失败才抛出；写成之后通知失败只记日志，客户端重发回执时会得知。
    internal static async FTask<string> CancelLocked(this GameplayRouteComponent self, MergeSwitchBatch batch, string reason)
    {
        batch = batch with { State = MergeBatchState.Cancelled, Reason = reason, ChangedAt = TimeHelper.Now };
        await self.Store(batch);

        var message = $"代次 {batch.Id} 已取消（{reason}）；";
        try
        {
            message += await self.AnnounceCancelled(batch);
        }
        catch (Exception error)
        {
            Log.Warning($"规则切换：代次 {batch.Id} 已取消，通知中断（{error.GetType().Name}）：{error.Message}");
            message += $"通知和重新预检中断（{error.GetType().Name}），玩家重发回执或重连时会得知";
        }
        Log.Info($"规则切换：{message}");
        return message;
    }

    // 通知已接到结清通知的角色，返回按有效名单重新预检的结果。
    private static async FTask<string> AnnounceCancelled(this GameplayRouteComponent self, MergeSwitchBatch batch)
    {
        var database = self.Scene.World.Database;
        var seats = await Seats(database, batch);
        foreach (var seat in seats.Where(seat => seat is { CanSettle: true, Revoked: false, Stage: >= MergeSwitchStage.Notified and not MergeSwitchStage.Revoked }))
        {
            // 排在玩家锁后面：在途的一批先做完再通知。
            using var playerLock = await MergeSaveAccess.Lock(self.Scene, seat.Role, "MergeSwitchCancel");
            using var lease = self.Route.Take();
            using var stored = await MergeSaveAccess.Read(database, seat.Role);
            if (stored.RunnableBy(lease.Version.Play))
                self.Push(batch, stored.Data, lease.Version, Digest(lease.Version, stored.Data));
        }

        var valid = seats.Where(seat => !seat.Revoked && !batch.Absent.Contains(seat.Role)).ToArray();
        return $"重新预检：有效角色 {valid.Length} 个，其中没有结清能力 {valid.Count(seat => !seat.CanSettle)} 个";
    }

    /// <summary>批次和各角色的进度，附在运维命令的结果里；没有未结束的批次时为空。</summary>
    public static async FTask<BatchView?> ViewBatch(this GameplayRouteComponent self)
    {
        if (self.Batch is not { } batch)
            return null;
        try
        {
            return new BatchView(batch, [.. await Seats(self.Scene.World.Database, batch)]);
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            // 命令本身已经成功，读不到明细不能把它报成失败。
            Log.Warning($"规则切换：读角色进度失败（{error.GetType().Name}）");
            return new BatchView(batch, null);
        }
    }

    /// <param name="Roles">读库失败时为空。</param>
    public sealed record BatchView(MergeSwitchBatch Batch, Seat[]? Roles);

    // 写失败时不换内存里的副本、也不解除冻结，下一次核对以库里的为准。
    internal static async FTask Store(this GameplayRouteComponent self, MergeSwitchBatch batch)
    {
        try
        {
            await self.Scene.World.Database.SaveObject(batch);
        }
        catch
        {
            self.RecheckAt = TimeHelper.Now;
            throw;
        }
        bool ended = batch.State is MergeBatchState.Cancelled or MergeBatchState.Effective;
        self.Batch = ended ? null : batch;
        if (batch.State == MergeBatchState.Effective)
            self.Effective = batch;
        if (ended)
            self.Frozen = false;
    }

    // 只取判定要用的字段，不读玩法状态。撤销的角色还没进入本批的不再列入；已进入的留着，等撤销确认取消本批。
    internal static async FTask<List<Seat>> Seats(IDatabase database, MergeSwitchBatch batch)
    {
        var playVersion = batch.PlayVersion;
        var revoked = await RevokedRoles(database);
        var saves = await database.QueryFields<MergeSaveData>(save => save.PlayVersion == playVersion,
            [MongoFilter.Field<MergeSaveData>(save => save.LoadedRelease), MongoFilter.Field<MergeSaveData>(save => save.Switch)]);
        var seats = new List<Seat>();
        foreach (var save in saves.OrderBy(save => save.Id))
        {
            var record = MergeSettlement.Of(batch, save);
            var stage = record?.Stage ?? MergeSwitchStage.None;
            if (revoked.Contains(save.Id) && stage < MergeSwitchStage.Notified)
                continue;
            seats.Add(new Seat(save.Id, save.LoadedRelease, MergeSettlement.CanSettle(batch, save), stage,
                record == null && batch.Absent.Contains(save.Id), revoked.Contains(save.Id)));
        }
        return seats;
    }

    internal static async FTask<HashSet<long>> RevokedRoles(IDatabase database)
    {
        var accounts = (await database.QueryObjects<AccountRevocation>(revocation => revocation.RevokedAt > 0)).Select(revocation => revocation.Id).ToList();
        return accounts.Count == 0 ? [] : (await database.Query<PlayerData>(role => accounts.Contains(role.AccountID))).Select(role => role.Id).ToHashSet();
    }

    private static string Digest(GameplayVersion version, MergeSaveData save) => version.Play.Restore(save.State).Digest(save.ConfirmedSequence);

    /// <summary>
    /// 两套规则之间核对一份存档：目标恢复后写出的状态须逐字节相同，当前版也要能再读回它写的。状态字节含经营日、棋盘、资源、
    /// 奖励、随机种子和逻辑时间等全部业务状态；摘要带玩法版本，跨版不比。当前版自己读不出时返回 false。
    /// </summary>
    public static bool SameState(IMergePlay current, IMergePlay target, long role, byte[] state)
    {
        byte[] expected;
        try
        {
            expected = current.Restore(state).SaveState();
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException)
        {
            return false;
        }

        try
        {
            var moved = target.Restore(state).SaveState();
            if (moved.AsSpan().SequenceEqual(expected) && current.Restore(moved).SaveState().AsSpan().SequenceEqual(expected))
                return true;
        }
        catch (Exception error)
        {
            throw new CandidateException(CandidateFailure.Restore,
                $"目标规则不能恢复角色 {role} 的存档：{error.Message} 这份状态不能直接切换或撤回，要先做专门迁移；当前规则和存档都没有动");
        }
        throw new CandidateException(CandidateFailure.Restore,
            $"角色 {role} 的存档换到目标规则后业务状态变了：不能直接切换或撤回，要先做专门迁移；当前规则和存档都没有动");
    }

    /// <summary>把服务器记录的切换状态和裁决推给这个角色的在线会话；不在线时由 Gate 丢弃，开局时会再推。</summary>
    public static void Push(this GameplayRouteComponent self, MergeSwitchBatch batch, MergeSaveData save, GameplayVersion executing, string digest)
    {
        // 没有结清能力的客户端不发。
        if (!MergeSettlement.CanSettle(batch, save))
            return;
        var record = MergeSettlement.Of(batch, save);
        foreach (var gate in Config.Server.GetSceneBySceneType(self.Scene.SceneConfig.WorldConfigId, "Gate"))
        {
            var notify = Game2G_MergeSwitchNotify.Create();
            notify.RoleId = save.Id;
            notify.Disposition = (int)MergeSettlement.Disposition(batch, record);
            notify.State = MergeSettlement.State(batch, save, executing, digest);
            Send(self.Scene, gate.PeerId, notify).Coroutine();
        }
    }

    private static async FTask Send(Scene scene, UInt128 gatePeerId, Game2G_MergeSwitchNotify notify)
    {
        try
        {
            await scene.PeerMessenger.Send(gatePeerId, notify);
        }
        catch (Exception error) when (error is TimeoutException or InvalidOperationException or Fantasy.Exceptions.PeerDisconnectedException)
        {
            Log.Warning($"二合切换通知未送达 Gate（{error.GetType().Name}）");
        }
    }
}
