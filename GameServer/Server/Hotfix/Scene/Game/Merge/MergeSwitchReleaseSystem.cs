using Fantasy;
using Fantasy.Database;
using Fantasy.Helper;
using Fantasy.Tasks;
using GameplayCandidate;
using GameplayContract;
using MongoDB.Driver;

namespace Hotfix;

/// <summary>
/// 规则切换的整批放行：冻结 → 等在途写入落盘 → 逐角色复检 → 提交 → 补完 → 生效，撤回规则走的是同一条路。
/// 唯一的提交点是把库里的批次写成 <see cref="MergeBatchState.Committed"/>。在它之前中断，什么都没变，原规则接着服务；
/// 在它之后中断，运行中定时重试，重启时先补完再开放：各角色存档 → 激活指针 → 路由 → <see cref="MergeBatchState.Effective"/>，每一步都可以重做。
/// 冻结只在内存里：提交之前没有需要恢复的东西，提交之后由批次状态推出来。
/// </summary>
public static class MergeSwitchReleaseSystem
{
    /// <summary>冻结后最多等在途请求多久，毫秒；到时还没写完就不放行。</summary>
    private const int QuiesceMilliseconds = 15000;

    /// <summary>批次的原规则和目标是哪一份内容；候选名为空表示随程序的玩法。</summary>
    public static GameplayTarget Source(MergeSwitchBatch batch) => Content(batch.SourceRelease, batch.SourceCandidate, batch.SourceManifestSha256);
    private static GameplayTarget Target(MergeSwitchBatch batch) => Content(batch.TargetRelease, batch.TargetCandidate, batch.TargetManifestSha256);
    private static GameplayTarget Content(string release, string candidate, string sha256)
        => candidate.Length > 0 ? new GameplayTarget(release, candidate, sha256) : new GameplayTarget(release);

    /// <summary>目标生效后的激活指针，全部取自批次。没有上一版本：同规则的撤回不能跨过规则切换。</summary>
    internal static GameplayPointer Pointer(MergeSwitchBatch batch) => new(batch.Id, batch.TargetPlayVersion, Target(batch), null);

    /// <summary>重新校验并装载批次的目标，不是发起时那一份就抛异常。</summary>
    internal static GameplayVersion BuildTarget(GameplayHome home, MergeSwitchBatch batch)
    {
        var version = GameplayRouteComponentSystem.Build(home, Target(batch), batch.Id);
        if (version.PlayVersion == batch.TargetPlayVersion)
            return version;
        MergePlayLoader.Unload(version.Play);
        throw new InvalidDataException($"{batch.TargetRelease} 装载出规则 {version.PlayVersion}，发起时是 {batch.TargetPlayVersion}");
    }

    /// <summary>最近一批已生效的切换；没有切换过规则为空。</summary>
    internal static async FTask<MergeSwitchBatch?> LastEffective(IDatabase database)
        => (await database.QueryObjects<MergeSwitchBatch>(batch => batch.State == MergeBatchState.Effective,
            orderBy: batch => batch.Id, isAscending: false, pageIndex: 1, pageSize: 1)).FirstOrDefault();

    /// <summary>
    /// 运维放行。两端都就绪后才发：服务端看不到补丁渠道，只核对客户端发布的签名清单与目标一致。
    /// 名单不齐、清单不符、目标装不回来时拒绝，批次不变；复检有一人不过就取消整批；提交之后只向前补完。
    /// </summary>
    public static async FTask<GameplayReply> Release(this GameplayRouteComponent self, GameplayCommand command)
    {
        using var batchLock = await self.LockBatch();
        var home = self.Home!;
        var database = self.Scene.World.Database;
        await self.Advance();
        if (self.Batch is not { } batch || batch.Id != command.Generation)
        {
            if (await database.QueryObject<MergeSwitchBatch>(command.Generation) is { State: MergeBatchState.Effective })
                return new GameplayReply("already-effective", $"代次 {command.Generation} 已经生效，没有改动");
            throw new InvalidDataException($"没有代次 {command.Generation} 的未结束批次");
        }
        if (batch.State != MergeBatchState.AllSettled)
            throw new InvalidDataException($"代次 {batch.Id} 还不能放行（{batch.State}）：{batch.Reason}");

        var next = await Task.Run(() => BuildTarget(home, batch));
        bool committing = false;
        try
        {
            var client = await Task.Run(() => home.MatchClient(command.Client, batch.TargetPlayVersion, OuterProtocol(home, batch), next.MinHost));
            self.Frozen = true;
            await self.Quiesce();
            var seats = await MergeSwitchBatchSystem.Seats(database, batch);
            if (seats.Any(seat => !seat.Absent && !seat.Closed))
                throw new InvalidDataException($"代次 {batch.Id} 放行前又有角色开局，先等它结清");
            await self.Recheck(batch, seats, next.Play);

            committing = true;
            batch = batch with { State = MergeBatchState.Committed, Reason = "已放行，正在补完", ClientRelease = client, ChangedAt = TimeHelper.Now };
            await self.Store(batch);
            Log.Info($"规则切换：代次 {batch.Id} 已放行，{batch.PlayVersion} → {batch.TargetPlayVersion}，客户端 {client}");
        }
        catch (RecheckFailedException failure)
        {
            MergePlayLoader.Unload(next.Play);
            // 写取消失败时照样抛出：仍冻结着，下一轮按库里的批次决定。
            return new GameplayReply("cancelled", await self.CancelLocked(batch, $"放行复检不过：{failure.Message}"), GameplayReply.Cancelled);
        }
        catch (Exception error)
        {
            MergePlayLoader.Unload(next.Play);
            if (committing && error is MongoException or TimeoutException)
                return Interrupted(batch, "提交那次写库报错，是否已放行以数据库为准", error);
            self.Frozen = false;
            self.RequestCheck();
            throw;
        }

        try
        {
            return new GameplayReply("effective", await self.Complete(batch, next));
        }
        catch (Exception error) when (error is MongoException or TimeoutException || GameplayRouteComponentSystem.Unavailable(error))
        {
            self.RecheckAt = TimeHelper.Now + MergeSwitchBatchSystem.RetryMilliseconds;
            return Interrupted(batch, "已放行，补完中断", error);
        }

        static GameplayReply Interrupted(MergeSwitchBatch batch, string what, Exception error)
        {
            Log.Warning($"规则切换：代次 {batch.Id} {what}（{error.GetType().Name}），服务自动重试");
            return new GameplayReply("interrupted", $"代次 {batch.Id} {what}（{error.GetType().Name}）；玩家暂时进不来，服务自动重试，用 status 看结论",
                GameplayReply.Interrupted);
        }
    }

    // 两边至少有一个是候选：随程序的玩法只有一份规则。它们跑在同一个宿主上，Outer 协议相同。
    private static string OuterProtocol(GameplayHome home, MergeSwitchBatch batch)
        => home.Verify(batch.TargetCandidate.Length > 0 ? batch.TargetCandidate : batch.SourceCandidate).Manifest.OuterProtocol;

    // 冻结之后处理器不再取版本，等之前取走的都还回来，它们的写入就都有了结果。
    private static async FTask Quiesce(this GameplayRouteComponent self)
    {
        long deadline = TimeHelper.Now + QuiesceMilliseconds;
        while (self.Route.Current.InUse > 0)
        {
            if (TimeHelper.Now > deadline)
                throw new InvalidDataException($"还有 {self.Route.Current.InUse} 个在途请求没有写完，这次没有放行");
            await self.Scene.TimerScheduler.WaitAsync(10);
        }
    }

    /// <summary>复检有一人不过：调用方取消整批。</summary>
    private sealed class RecheckFailedException(string message) : Exception(message);

    /// <summary>
    /// 在每个玩家锁内按最终确认点复检：先按原规则核对存档就是结清时的那一份，再核对两套规则读写相同。
    /// 没登录、不必等的角色也查，原规则自己读不出的除外：它本来就进不来，开局时另行报告。
    /// </summary>
    private static async FTask Recheck(this GameplayRouteComponent self, MergeSwitchBatch batch, List<MergeSwitchBatchSystem.Seat> seats, IMergePlay target)
    {
        var database = self.Scene.World.Database;
        var current = self.Route.Current.Play;
        foreach (var seat in seats)
        {
            using var playerLock = await MergeSaveAccess.Lock(self.Scene, seat.Role, "MergeSwitchRecheck");
            using var stored = await MergeSaveAccess.Read(database, seat.Role);
            if (!stored.RunnableBy(current))
                throw new RecheckFailedException($"角色 {seat.Role} 的存档不再是原规则的");
            var save = stored.Data;
            var record = MergeSettlement.Of(batch, save);
            var (state, sequence) = (save.State, save.ConfirmedSequence);
            try
            {
                await Task.Run(() =>
                {
                    if (record != null && (record.ConfirmedSequence != sequence || current.Restore(state).Digest(sequence) != record.ConfirmedDigest))
                        throw new RecheckFailedException($"角色 {seat.Role} 的存档和结清时的确认点 {record.ConfirmedSequence} 对不上");
                    if (!MergeSwitchBatchSystem.SameState(current, target, seat.Role, state) && record != null)
                        throw new RecheckFailedException($"原规则读不出角色 {seat.Role} 的存档");
                });
            }
            catch (Exception error) when (error is CandidateException or InvalidDataException or ArgumentException)
            {
                throw new RecheckFailedException(error.Message);
            }
        }

        // 放在最后：提交之前撤销的都要取消本批，之后撤销的只拒绝访问。
        var revoked = await MergeSwitchBatchSystem.RevokedRoles(database);
        if (seats.Where(seat => !seat.Absent && revoked.Contains(seat.Role)).Select(seat => seat.Role).ToArray() is { Length: > 0 } gone)
            throw new RecheckFailedException($"角色 {string.Join("，", gone)} 的邀请在放行途中被撤销");
    }

    /// <summary>
    /// 提交之后的补完，持批次锁调用，可以重复执行：已切换的存档跳过，指针和批次重写同样的内容。
    /// 已结清的角色在这里切换；没登录的留在旧规则，下次开局再切（<see cref="Adopt"/>）；被撤销的一直留着。
    /// </summary>
    /// <param name="loaded">已装载的目标，由这里接手；省略时重新装载。启动时还没有路由，补完后不留着它。</param>
    internal static async FTask<string> Complete(this GameplayRouteComponent self, MergeSwitchBatch batch, GameplayVersion? loaded = null)
    {
        var home = self.Home ?? throw new InvalidDataException($"代次 {batch.Id} 已放行还没补完，须绑定 {GameplayRouteComponentSystem.RootVariable}");
        var database = self.Scene.World.Database;
        var route = self.Route;
        bool routed = route != null && route.Current.Generation == batch.Id;
        var next = routed ? route!.Current : loaded ?? await Task.Run(() => BuildTarget(home, batch));
        int moved = 0;
        try
        {
            foreach (var seat in (await MergeSwitchBatchSystem.Seats(database, batch)).Where(seat => seat.Stage is MergeSwitchStage.Settled or MergeSwitchStage.Recovered))
            {
                using var playerLock = await MergeSaveAccess.Lock(self.Scene, seat.Role, "MergeSwitchComplete");
                using var stored = await MergeSaveAccess.Read(database, seat.Role);
                if (stored.Data is not { } save || save.PlayVersion != batch.PlayVersion || MergeSettlement.Of(batch, save) is not { } record)
                    continue;
                MergeSettlement.Enact(record, save, batch.TargetPlayVersion, next.Play.Restore(save.State).Digest(save.ConfirmedSequence), TimeHelper.Now);
                await database.Save(save);
                moved++;
            }
            await Task.Run(() => home.WritePointer(Pointer(batch)));
            if (route != null && !routed)
            {
                route.Switch(next, null);
                self.CollectionsLeft = GameplayRouteComponentSystem.MaxCollections;
                routed = true;
            }
        }
        finally
        {
            if (!routed)
                MergePlayLoader.Unload(next.Play);
        }

        batch = batch with { State = MergeBatchState.Effective, Reason = "目标规则已生效", ChangedAt = TimeHelper.Now };
        await self.Store(batch);
        var message = $"代次 {batch.Id} 已生效：规则 {batch.PlayVersion} → {batch.TargetPlayVersion}，这一次切换存档 {moved} 份";
        Log.Info($"规则切换：{message}");
        if (route != null)
            await self.Announce(batch);
        return message;
    }

    // 告诉已结清的在线玩家可以更新了。没送到也不要紧：重发结清回执或重新开局都会得到同样的结论。
    private static async FTask Announce(this GameplayRouteComponent self, MergeSwitchBatch batch)
    {
        long generation = batch.Id;
        try
        {
            var saves = await self.Scene.World.Database.QueryFields<MergeSaveData>(save => save.Switch!.Generation == generation,
                [MongoFilter.Field<MergeSaveData>(save => save.LoadedRelease), MongoFilter.Field<MergeSaveData>(save => save.Switch)]);
            Log.Info($"规则切换：通知代次 {generation} 的 {saves.Count} 个角色目标已生效");
            foreach (var save in saves)
            {
                if (save.Switch!.TargetPlayVersion.Length > 0)
                    self.Push(batch, save, self.Route.Current, string.Empty);
            }
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            Log.Warning($"规则切换：读通知名单失败（{error.GetType().Name}）");
        }
    }

    /// <summary>
    /// 开局时把别的规则写下的存档切到当前规则：装回写它的那一版，和放行时同样核对，只改内存，由这次开局写入。
    /// 找不到或装不回旧规则、读不出、业务状态会变时返回 false，存档不动。持玩家锁调用。
    /// </summary>
    public static async FTask<bool> Adopt(this GameplayRouteComponent self, IDatabase database, MergeSaveData save, GameplayVersion executing)
    {
        if (self.Home is not { } home || self.Effective is not { } rules || rules.TargetPlayVersion != executing.PlayVersion ||
            await Origin(database, save.PlayVersion) is not { } origin)
        {
            Log.Warning($"规则切换：角色 {save.Id} 的存档属于规则 {save.PlayVersion}，没有它的切换记录，不能换到 {executing.PlayVersion}，要先做专门迁移");
            return false;
        }

        GameplayVersion old;
        try
        {
            old = await Task.Run(() => GameplayRouteComponentSystem.Build(home, origin, executing.Generation));
        }
        catch (Exception error) when (GameplayRouteComponentSystem.Unavailable(error))
        {
            Log.Warning($"规则切换：角色 {save.Id} 还停在规则 {save.PlayVersion}，它的内容 {origin.Release} 装不回来：{error.Message}");
            return false;
        }

        try
        {
            if (old.PlayVersion != save.PlayVersion)
                throw new InvalidDataException($"{origin.Release} 装载出规则 {old.PlayVersion}，存档要的是 {save.PlayVersion}");
            if (!MergeSwitchBatchSystem.SameState(old.Play, executing.Play, save.Id, save.State))
                throw new InvalidDataException("原规则也读不出这份存档");
            MergeSettlement.Adopt(rules, save, origin.Release, old.Play.Restore(save.State).Digest(save.ConfirmedSequence),
                executing.Play.Restore(save.State).Digest(save.ConfirmedSequence), TimeHelper.Now);
            Log.Info($"规则切换：角色 {save.Id} 在开局时从规则 {old.PlayVersion} 切到 {executing.PlayVersion}，确认点 {save.ConfirmedSequence}");
            return true;
        }
        catch (Exception error) when (error is CandidateException or InvalidDataException or ArgumentException)
        {
            Log.Warning($"规则切换：角色 {save.Id} 的存档不能从规则 {save.PlayVersion} 切到 {executing.PlayVersion}：{error.Message}");
            return false;
        }
        finally
        {
            self.Route.Discard(old);
            self.CollectionsLeft = GameplayRouteComponentSystem.MaxCollections;
        }
    }

    // 某个玩法版本对应哪一份内容，取最近一批用到它的切换。
    private static async FTask<GameplayTarget?> Origin(IDatabase database, string playVersion)
        => (await database.QueryObjects<MergeSwitchBatch>(batch => batch.State == MergeBatchState.Effective &&
                (batch.PlayVersion == playVersion || batch.TargetPlayVersion == playVersion),
            orderBy: batch => batch.Id, isAscending: false, pageIndex: 1, pageSize: 1)).FirstOrDefault() is { } batch
            ? batch.TargetPlayVersion == playVersion ? Target(batch) : Source(batch)
            : null;

    /// <summary>还停在别的规则、要在下次开局切换的存档。对应的内容不能删；没有内容的开局时会明确失败。</summary>
    /// <param name="Content">写这些存档的规则内容；没有切换记录时为空。</param>
    public sealed record OldRules(string PlayVersion, int Roles, GameplayTarget? Content);

    /// <summary>附在 status 和放行结果里；读库失败时为空。不含已撤销的角色。</summary>
    public static async FTask<OldRules[]?> ViewOldRules(this GameplayRouteComponent self)
    {
        var database = self.Scene.World.Database;
        var current = self.Route.Current.PlayVersion;
        try
        {
            var revoked = await MergeSwitchBatchSystem.RevokedRoles(database);
            var saves = await database.QueryFields<MergeSaveData>(save => save.PlayVersion != current, [MongoFilter.Field<MergeSaveData>(save => save.PlayVersion)]);
            var views = new List<OldRules>();
            foreach (var group in saves.Where(save => !revoked.Contains(save.Id)).GroupBy(save => save.PlayVersion).OrderBy(group => group.Key, StringComparer.Ordinal))
                views.Add(new OldRules(group.Key, group.Count(), await Origin(database, group.Key)));
            return [.. views];
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            Log.Warning($"规则切换：统计旧规则存档失败（{error.GetType().Name}）");
            return null;
        }
    }
}
