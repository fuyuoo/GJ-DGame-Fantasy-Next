using System.Diagnostics;
using Fantasy;
using Fantasy.Database;
using Fantasy.Entitas;
using Fantasy.Tasks;
using GameplayCandidate;
using GameplayContract;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Hotfix;

[Entity("Game")]
public sealed class GameplayRouteComponentDestroySystem : DestroySystem<GameplayRouteComponent>
{
    protected override void Destroy(GameplayRouteComponent self)
    {
        self.Scene.TimerScheduler.Remove(ref self.TimerId);
        // 对象池会把这个实例原样给下一个 Scene。
        self.Route = null!;
        self.Home = null;
        self.Busy = false;
        self.CollectionsLeft = 0;
        self.Batch = null;
        self.Effective = null;
        self.Frozen = false;
        self.RecheckAt = null;
        self.RenotifyAt = 0;
        self.TargetProblem = null;
    }
}

/// <summary>运维命令的结果码，写进结果文件；10–18 见 <see cref="CandidateFailure"/>。</summary>
/// <param name="Outcome">做成了什么，给人看。</param>
public sealed record GameplayReply(string Outcome, string Message, int Code = GameplayReply.Done)
{
    public const int Done = 0;
    /// <summary>没有预料到的失败。</summary>
    public const int Failed = 1;
    /// <summary>命令不合法或当前状态不允许，什么都没改。</summary>
    public const int Invalid = 2;
    /// <summary>放行复检不过，这一批规则切换已取消，原规则接着服务。</summary>
    public const int Cancelled = 3;
    /// <summary>发起、放行或取消写到一半，服务自动按数据库接着做，要用 status 看结论再决定下一步。</summary>
    public const int Interrupted = 4;

    /// <summary>写到一半的结果，附上怎么接着做；异常另记日志。</summary>
    public static GameplayReply Interrupt(string what, Exception error)
    {
        Log.Warning($"规则切换：{what}（{error.GetType().Name}），服务自动重试");
        return new GameplayReply("interrupted", $"{what}（{error.GetType().Name}）。服务自动按数据库接着做，先看 status：没有这一批就是没写成或已经结束；" +
            "Committed 等它补完，玩家这时进不来；AllSettled 是没有放行，要放行须重新 release", Interrupted);
    }
}

/// <summary>
/// 二合玩法的同进程切换：启动时按激活指针装回版本，运行中定时读本机运维命令（<see cref="GameplayHome"/>）。
/// 换规则的批次见 <see cref="MergeSwitchBatchSystem"/>。激活和撤回只换同 PlayVersion 的实现：准入 → 逐个恢复现有存档 → 写指针 → 换路由，任一步失败路由不变。
/// 只有校验和装载玩法内容放到线程池，传进去的代码只读程序集、清单和配置文件，不碰 Scene、实体和存档；其余都在 Scene 线程上，
/// 包括存档的恢复与比对、写指针和命令结果。启动时的装载也在 Scene 线程上。
/// </summary>
public static class GameplayRouteComponentSystem
{
    /// <summary>本机玩法目录；未绑定时不接受切换。</summary>
    public const string RootVariable = "DGAME_GAMEPLAY_ROOT";
    /// <summary>候选和客户端清单须属于的渠道，绑定目录时必填。</summary>
    public const string ChannelVariable = "DGAME_GAMEPLAY_CHANNEL";
    /// <summary>候选和客户端清单须属于的环境，绑定目录时必填。取客户端补丁的环境标识，可以和部署的 DGAME_ENVIRONMENT 不同。</summary>
    public const string EnvironmentVariable = "DGAME_GAMEPLAY_ENVIRONMENT";

    private const int PollMilliseconds = 200;
    private const int SavesPerPage = 20;
    /// <summary>每次换版后最多请求几次 GC。</summary>
    internal const int MaxCollections = 20;

    /// <summary>一份玩法内容校验、装载不了，或本机目录读写失败。</summary>
    internal static bool Unavailable(Exception error)
        => error is CandidateException or InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException;

    public static async FTask Start(this GameplayRouteComponent self)
    {
        try
        {
            if (Environment.GetEnvironmentVariable(RootVariable) is { } root)
            {
                string Required(string name) => Environment.GetEnvironmentVariable(name)
                    ?? throw new InvalidDataException($"绑定 {RootVariable} 时须同时绑定 {name}");
                self.Home = new GameplayHome(root, Required(ChannelVariable), Required(EnvironmentVariable));
            }
            await self.FinishCommitted();
            await self.Restore();
        }
        catch (Exception error) when (Unavailable(error))
        {
            throw new InvalidOperationException($"部署未就绪（玩法路由）：{error.Message}", error);
        }

        Log.Info($"玩法路由：{Describe(self.Route.Current)}");
        await self.ResumeBatch();
        if (self.Home != null)
            self.TimerId = self.Scene.TimerScheduler.RepeatedTimer(PollMilliseconds, () => self.Poll().Coroutine());
    }

    // 上次已放行、没补完就中断的规则切换：先补完存档和指针，再选路由，期间不对外服务。
    private static async FTask FinishCommitted(this GameplayRouteComponent self)
    {
        if (await MergeSwitchBatchSystem.Unfinished(self.Scene.World.Database) is not { State: MergeBatchState.Committed } batch)
            return;
        // 部署代次更高时，补完之后会改用随程序的玩法；它不是目标规则就起不来，所以先拒绝，不动存档。
        long deployed = MergeVersionPolicy.Deployed.Generation;
        if (deployed > batch.Id && DeploymentReadiness.PlayVersion != batch.TargetPlayVersion)
        {
            throw new InvalidDataException($"代次 {batch.Id} 已放行还没补完，目标规则是 {batch.TargetPlayVersion}，不能换成部署代次 {deployed} 的规则 {DeploymentReadiness.PlayVersion}：" +
                $"先用代次低于 {batch.Id} 的原部署启动补完，或部署目标规则");
        }
        // 指针只可能还是原规则，或已经是这一批写下的；坏了、是别的规则都不接手。代次低于部署的早已被部署取代，不看它。
        if (self.Home?.ReadPointer() is { } pointer && pointer.Generation >= deployed && pointer.PlayVersion != batch.PlayVersion && (pointer.Generation, pointer.PlayVersion) != (batch.Id, batch.TargetPlayVersion))
            throw new InvalidDataException($"代次 {batch.Id} 已放行还没补完，激活指针却记着代次 {pointer.Generation} 的规则 {pointer.PlayVersion}");
        Log.Info($"规则切换：代次 {batch.Id} 已放行，接着补完");
        await self.Complete(batch);
    }

    /// <summary>
    /// 选定启动时的路由。部署代次高于指针时，这次部署取代之前的激活；否则必须装回指针记录的版本，装不回就不启动。
    /// 切换过规则之后，执行的规则必须是最近生效的那一套，和随程序的不同也行；指针缺失或落后于那一批时从批次补回。
    /// </summary>
    private static async FTask Restore(this GameplayRouteComponent self)
    {
        var home = self.Home;
        var database = self.Scene.World.Database;
        var deployed = MergeVersionPolicy.Deployed;
        var rules = self.Effective = await MergeSwitchReleaseSystem.LastEffective(database);
        var pointer = home?.ReadPointer();
        bool rebuilt = rules != null && (pointer?.Generation ?? 0) < rules.Id;
        if (rebuilt)
            pointer = MergeSwitchReleaseSystem.Pointer(rules!);
        if (pointer != null && deployed.Generation > pointer.Generation)
        {
            Log.Warning($"部署代次 {deployed.Generation} 高于激活代次 {pointer.Generation}：使用随程序的玩法，不再使用激活过的 {pointer.Current.Release}");
            pointer = null;
        }
        if (pointer != null && home == null)
            throw new InvalidDataException($"代次 {pointer.Generation} 的规则切换已生效，须绑定 {RootVariable}");

        var target = pointer?.Current ?? new GameplayTarget(deployed.TargetRelease);
        var version = Build(home, target, pointer?.Generation ?? deployed.Generation);
        if (pointer != null && version.PlayVersion != pointer.PlayVersion)
            throw new InvalidDataException($"激活指针记录的玩法版本为 {pointer.PlayVersion}，{target.Release} 装载出 {version.PlayVersion}");
        if (rules != null && version.PlayVersion != rules.TargetPlayVersion)
        {
            throw new InvalidDataException($"代次 {rules.Id} 的规则切换已生效，存档属于规则 {rules.TargetPlayVersion}，这次启动的 {target.Release}（代次 {version.Generation}）" +
                $"是 {version.PlayVersion}：换规则要在运行中发起切换，不能靠重新部署");
        }
        // 随程序的规则和执行的不同，只有它是以前切换过的规则时才说得通；从没见过说明部署了新规则却没有提高代次。
        if (version.PlayVersion != DeploymentReadiness.PlayVersion && !await Known(database, DeploymentReadiness.PlayVersion))
        {
            throw new InvalidDataException($"激活指针记录的玩法版本为 {version.PlayVersion}，本次部署为 {DeploymentReadiness.PlayVersion}；" +
                $"改用新部署须给出高于 {version.Generation} 的代次");
        }
        if (rebuilt && pointer != null)
        {
            Log.Warning($"激活指针缺失或早于代次 {pointer.Generation} 的规则切换，已从数据库里的批次补回");
            home!.WritePointer(pointer);
        }
        self.Route = new GameplayRoute(version, pointer?.Previous);
    }

    private static FTask<bool> Known(IDatabase database, string playVersion) => database.ExistObject<MergeSwitchBatch>(
        batch => batch.State == MergeBatchState.Effective && (batch.PlayVersion == playVersion || batch.TargetPlayVersion == playVersion));

    /// <summary>重新校验并装载一份已激活过的内容。</summary>
    internal static GameplayVersion Build(GameplayHome? home, GameplayTarget target, long generation)
    {
        var deployed = MergeVersionPolicy.Deployed;
        if (target.Candidate == null)
        {
            if (target.Release != deployed.TargetRelease)
                throw new InvalidDataException($"要装载随程序的玩法 {target.Release}，但程序已换成 {deployed.TargetRelease}");
            return new GameplayVersion(target, generation, DeploymentReadiness.LoadBundledPlay(), deployed.MinHost);
        }

        var candidate = home!.Verify(target.Candidate);
        if (candidate.ManifestSha256 != target.ManifestSha256)
            throw new CandidateException(CandidateFailure.Content, $"候选 {target.Candidate} 不是激活时的那一份");
        return new GameplayVersion(target, generation, candidate.Load(), candidate.Manifest.MinClientHost);
    }

    private static async FTask Poll(this GameplayRouteComponent self)
    {
        if (self.Busy)
            return;
        self.Busy = true;
        try
        {
            self.Reclaim();
            await self.CheckBatch();
            if (self.IsDisposed)
                return;
            // 执行途中组件可能已销毁，剩下的命令留给重启之后。
            var home = self.Home!;
            foreach (var id in home.PendingCommands())
            {
                home.WriteResult(id, await self.Run(id));
                if (self.IsDisposed)
                    return;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"玩法运维目录读写失败，下一轮重试：{error.Message}");
        }
        finally
        {
            // 已销毁的实例可能归了别的 Scene。
            if (!self.IsDisposed)
                self.Busy = false;
        }
    }

    // 卸载要靠 GC 完成。换版很少发生，这里只在有版本等待回收时请求后台 GC，不停顿 Scene 线程。
    private static void Reclaim(this GameplayRouteComponent self)
    {
        foreach (var version in self.Route.Reclaim())
            Log.Info($"玩法版本已回收：{Describe(version)}，共处理 {version.Requests} 个请求");
        if (self.CollectionsLeft == 0 || !self.Route.Retired.Any(version => version.Unloaded))
            return;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false);
        if (--self.CollectionsLeft == 0)
            Log.Warning($"玩法版本请求 {MaxCollections} 次 GC 后仍未回收：{string.Join("，", self.Route.Retired.Where(version => version.Unloaded).Select(Describe))}");
    }

    private static async FTask<Result> Run(this GameplayRouteComponent self, string id)
    {
        var watch = Stopwatch.StartNew();
        var action = string.Empty;
        try
        {
            var command = self.Home!.ReadCommand(id);
            action = command.Action;
            if (action != "status")
                Log.Info($"玩法运维命令 {id}：{action} {command.Candidate}{(command.Generation > 0 ? $"代次 {command.Generation}" : "")}");
            var reply = action switch
            {
                "activate" => await self.Activate(command.Candidate),
                "withdraw" => await self.Withdraw(command.Generation),
                "switch" => await self.BeginBatch(command),
                "cancel" => await self.CancelBatch(command.Generation),
                "release" => await self.Release(command),
                "status" => new GameplayReply("status", string.Empty),
                _ => throw new InvalidDataException($"未知动作 {action}")
            };
            return await Report(reply);
        }
        catch (CandidateException error)
        {
            return await Report(new GameplayReply("rejected", $"{error.Failure}：{error.Message}", (int)error.Failure));
        }
        catch (InvalidDataException error)
        {
            return await Report(new GameplayReply("rejected", error.Message, GameplayReply.Invalid));
        }
        catch (Exception error)
        {
            // 候选代码可能抛任何异常：都要写出结果，否则同一条命令每轮重来。
            return await Report(new GameplayReply("rejected", $"{error.GetType().Name}：{error.Message}", GameplayReply.Failed));
        }

        async FTask<Result> Report(GameplayReply reply)
        {
            if (reply.Outcome != "status")
                Log.Info($"玩法运维命令 {id} 结果 {reply.Outcome}（{reply.Code}）：{reply.Message}；当前 {Describe(self.Route.Current)}");
            var batch = await self.ViewBatch();
            var oldRules = action is "status" or "release" ? await self.ViewOldRules() : null;
            var route = self.Route;
            return new Result(id, action, reply.Outcome, reply.Code, reply.Message, watch.ElapsedMilliseconds, Environment.ProcessId, G2Game_MergeRequestHandler.AuthorityInstance,
                View.Of(route.Current), route.Previous, route.Retired.Select(View.Of).ToArray(), route.Reclaimed, batch, oldRules);
        }
    }

    private static async FTask<GameplayReply> Activate(this GameplayRouteComponent self, string name)
    {
        using var batchLock = await self.LockBatch();
        // 上一次发起可能已写入但报错：先以库里的为准。
        await self.Advance();
        self.RefuseDuringBatch();
        var home = self.Home!;
        var current = self.Route.Current;
        var candidate = await Task.Run(() => home.Verify(name, current.Generation));
        var manifest = candidate.Manifest;
        if (candidate.ManifestSha256 == current.Target.ManifestSha256)
            return new GameplayReply("already-active", $"{name} 已是当前版本，没有改动");
        if (manifest.Generation == current.Generation)
            throw new CandidateException(CandidateFailure.Stale, $"代次 {manifest.Generation} 已被 {current.Target.Release} 使用");
        if (manifest.PlayVersion != current.PlayVersion)
            throw new CandidateException(CandidateFailure.Version, $"候选的规则为 {manifest.PlayVersion}，当前为 {current.PlayVersion}：只能激活同规则的实现");

        var target = new GameplayTarget(manifest.Release, name, candidate.ManifestSha256);
        var next = await Task.Run(() => new GameplayVersion(target, manifest.Generation, candidate.Load(), manifest.MinClientHost));
        return new GameplayReply("activated", await self.Replace(next, current.Target));
    }

    // 撤回到同规则的上一版本：内容不变、代次更高。撤回后没有再上一版，不能连着撤回。
    private static async FTask<GameplayReply> Withdraw(this GameplayRouteComponent self, long generation)
    {
        using var batchLock = await self.LockBatch();
        // 同 Activate：先以库里的批次为准。
        await self.Advance();
        self.RefuseDuringBatch();
        var home = self.Home!;
        var current = self.Route.Current;
        // 指针已写下、路由已换，结果却没写成时，同一条命令会再来一次。没有上一版本、又不是规则切换得来的，就是撤回得来的。
        if (generation == current.Generation && self.Route.Previous == null && self.Effective?.Id != generation && home.ReadPointer()?.Generation == generation)
            return new GameplayReply("already-withdrawn", $"代次 {generation} 已经撤回到 {current.Target.Release}，没有改动");
        if (generation <= current.Generation)
            throw new CandidateException(CandidateFailure.Stale, $"撤回代次 {generation} 不高于当前代次 {current.Generation}");
        if (self.Route.Previous is not { } target)
            throw new InvalidDataException("没有可撤回的上一版本；撤回规则切换用不给候选名的 switch");

        var next = await Task.Run(() => Build(home, target, generation));
        return new GameplayReply("withdrawn", await self.Replace(next, null));
    }

    /// <summary>核对存档、写指针、换路由；失败时卸载 <paramref name="next"/>，路由和指针都不变。</summary>
    private static async FTask<string> Replace(this GameplayRouteComponent self, GameplayVersion next, GameplayTarget? previous)
    {
        var home = self.Home!;
        var current = self.Route.Current;
        try
        {
            if (next.PlayVersion != current.PlayVersion)
                throw new CandidateException(CandidateFailure.Version, $"{next.Target.Release} 的规则为 {next.PlayVersion}，当前为 {current.PlayVersion}");
            var saves = await CheckSaves(self.Scene.World.Database, current.Play, next.Play);
            var pointer = new GameplayPointer(next.Generation, next.PlayVersion, next.Target, previous);
            home.WritePointer(pointer);
            self.Route.Switch(next, previous);
            self.CollectionsLeft = MaxCollections;
            return $"{saves}；{current.Target.Release}（代次 {current.Generation}）→ {next.Target.Release}（代次 {next.Generation}），换下的版本还有 {current.InUse} 个在途请求";
        }
        catch
        {
            MergePlayLoader.Unload(next.Play);
            throw;
        }
    }

    // 只读：当前版能恢复的每份存档，换上的版本也要能恢复，且状态字节和摘要相同。
    // 别的玩法版本写下的、当前版自己也读不出的存档本来就不可用，不挡住切换，只报数量。
    private static async FTask<string> CheckSaves(IDatabase database, IMergePlay current, IMergePlay next)
    {
        var playVersion = current.PlayVersion;
        int total = 0, unreadable = 0;
        await EachSave(database, playVersion, (role, state, sequence) =>
        {
            total++;
            if (!SameRestore(current, next, role, state, sequence))
                unreadable++;
        });
        var others = await database.Count<MergeSaveData>(d => d.PlayVersion != playVersion);
        return $"核对存档 {total} 份，其中当前版也读不出 {unreadable} 份；别的玩法版本 {others} 份未核对";
    }

    /// <summary>逐份核对一个玩法版本的存档（角色、状态、确认序号）。分页读，每读一页让出一次；一份约 0.2 毫秒，一页占 Scene 线程几毫秒。</summary>
    internal static async FTask EachSave(IDatabase database, string playVersion, Action<long, byte[], long> check)
    {
        var order = MongoFilter.Field<MergeSaveData>(d => d.Id);
        for (int page = 1; ; page++)
        {
            var saves = await database.QueryByPageOrderBy<MergeSaveData>(d => d.PlayVersion == playVersion, page, SavesPerPage, order);
            foreach (var save in saves)
                check(save.Id, save.State, save.ConfirmedSequence);
            if (saves.Count < SavesPerPage)
                break;
        }
    }

    /// <summary>当前版读不出时返回 false；当前版读得出而换上的版本读不出或读出的不一样，抛 Restore。</summary>
    public static bool SameRestore(IMergePlay current, IMergePlay next, long role, byte[] state, long sequence)
    {
        IMergeGame expected;
        try
        {
            expected = current.Restore(state);
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException)
        {
            return false;
        }

        IMergeGame actual;
        try
        {
            actual = next.Restore(state);
        }
        catch (Exception error)
        {
            throw new CandidateException(CandidateFailure.Restore, $"不能恢复角色 {role} 的存档（确认序号 {sequence}）：{error.Message}");
        }
        if (!actual.SaveState().AsSpan().SequenceEqual(expected.SaveState()) || actual.Digest(sequence) != expected.Digest(sequence))
            throw new CandidateException(CandidateFailure.Restore, $"角色 {role} 的存档（确认序号 {sequence}）恢复后的状态或摘要与当前版不同");
        return true;
    }

    private static string Describe(GameplayVersion version) =>
        $"{(version.Target.Release.Length > 0 ? version.Target.Release : "未绑定发布号")}（代次 {version.Generation}，{version.Target.Candidate ?? "随程序"}，" +
        $"规则 {version.PlayVersion}，诊断 {version.Diagnostic}，模块 {version.ModuleVersionId}）";

    /// <summary>写进命令结果的一条记录；Code 见 <see cref="GameplayReply"/>。</summary>
    private sealed record Result(string Id, string Action, string Outcome, int Code, string Message, long ElapsedMs, int Pid, string AuthorityInstance,
        View Current, GameplayTarget? Previous, View[] Retired, int Reclaimed, MergeSwitchBatchSystem.BatchView? Switch, MergeSwitchReleaseSystem.OldRules[]? OldRules);

    private sealed record View(string Release, long Generation, string? Candidate, string PlayVersion, string Diagnostic, string Module,
        long Requests, int InUse, bool Unloaded)
    {
        public static View Of(GameplayVersion version) => new(version.Target.Release, version.Generation, version.Target.Candidate, version.PlayVersion,
            version.Diagnostic, version.ModuleVersionId, version.Requests, version.InUse, version.Unloaded);
    }
}
