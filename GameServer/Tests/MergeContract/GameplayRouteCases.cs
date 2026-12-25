using System.Runtime.CompilerServices;
using DGame.SharedGameplay;
using GameplayCandidate;
using GameplayContract;
using GameProto;
using Hotfix;
using static MergeContractFixture;
using static MergePlayCases;

/// <summary>玩法路由与激活指针（#305），不起 Fantasy 和数据库：换版、在途占用、回收、存档核对和指针读写。经 KCP 的切换见 MergeAuthority 的 SwitchCheck。</summary>
static class GameplayRouteCases
{
    public static void Run(IMergePlay play, string workDir)
    {
        InFlight();
        Reclaimed();
        SaveComparison(play);
        Pointer(workDir);
    }

    // 换版时有一批在途：这一批仍用旧版，用完才卸载；之后的请求取到新版。
    private static void InFlight()
    {
        var route = new GameplayRoute(Version("a", 1), null);
        var old = route.Current;
        var first = route.Take();
        var second = route.Take();
        route.Switch(Version("b", 2), old.Target);
        using (var next = route.Take())
        {
            Fields("在途换版", ("在途的一批", first.Version == old, true), ("后来的请求", next.Version.Target.Release, "b"),
                ("可撤回到", route.Previous, old.Target), ("旧版在用数", old.InUse, 2), ("旧版已卸载", old.Unloaded, false),
                ("旧版仍可执行", old.Play.Create(OpeningTime).SaveState().Length > 0, true));
        }
        first.Dispose();
        first.Dispose();
        Fields("还剩一批", ("旧版在用数", old.InUse, 1), ("旧版已卸载", old.Unloaded, false));
        second.Dispose();
        Fields("用完之后", ("旧版已卸载", old.Unloaded, true), ("当前版", route.Current.Unloaded, false), ("旧版处理的请求数", old.Requests, 2L));
        Pass("在途批次用旧版做完才卸载，换版后的请求取到新版");
    }

    // 连续激活和撤回：旧上下文全部回收。
    private static void Reclaimed()
    {
        const int rounds = 8;
        var route = new GameplayRoute(Version("base", 1), null);
        for (int i = 0; i < rounds; i++)
            PlayAndSwitch(route, i);
        Fields("回收前", ("换下的版本", route.Retired.Count, rounds), ("都已请求卸载", route.Retired.All(item => item.Unloaded), true));
        for (int i = 0; i < 20 && route.Retired.Count > 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            route.Reclaim();
        }
        Fields("回收后", ("还没回收", route.Retired.Count, 0), ("已回收", route.Reclaimed, rounds),
            ("当前版照常", route.Current.Play.Create(OpeningTime).SaveState().Length > 0, true));
        Pass($"连续换版 {rounds} 次，每版都执行过一批，弱引用证实旧上下文全部回收");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PlayAndSwitch(GameplayRoute route, int round)
    {
        int piece = ConfigSystem.Instance.Tables.TbMergePieceConfig.dataList[0].Id;
        using (var lease = route.Take())
        {
            var receipt = lease.Version.Play.Create(OpeningTime).Execute(Operation(1, OpeningTime, MergeCommandType.GmStoreReward, piece), OpeningTime, allowGm: true)!;
            Fields("换版前执行一批", ("Rejection", receipt.Rejection, 0));
        }
        route.Switch(Version($"v{round}", round + 2), route.Current.Target);
    }

    private static void SaveComparison(IMergePlay play)
    {
        var good = play.Create(OpeningTime).SaveState();
        var bad = good[..^1];
        Fields("存档核对", ("同一实现", GameplayRouteComponentSystem.SameRestore(play, play, 1, good, 0), true),
            ("当前版也读不出", GameplayRouteComponentSystem.SameRestore(play, play, 1, bad, 0), false));
        foreach (var (next, check) in new (IMergePlay, string)[]
        {
            (new Altered(play, _ => throw new InvalidDataException("读不出")), "换上的版本读不出"),
            (new Altered(play, _ => play.Create(OpeningTime + 1)), "换上的版本读出别的状态")
        })
        {
            // 换实现（同规则）和换规则用各自的核对。
            foreach (var (compare, kind) in new (Action, string)[]
            {
                (() => GameplayRouteComponentSystem.SameRestore(play, next, 1, good, 0), "同规则"), (() => MergeSwitchBatchSystem.SameState(play, next, 1, good), "换规则")
            })
            {
                try
                {
                    compare();
                }
                catch (CandidateException error)
                {
                    Fields($"存档核对：{check}（{kind}）", ("失败码", error.Failure, CandidateFailure.Restore), ("说明要专门迁移", error.Message.Contains("专门迁移"), kind == "换规则"));
                    continue;
                }
                throw new InvalidOperationException($"存档核对：{check}（{kind}）时没有拒绝");
            }
        }
        Pass("当前版能读的存档，换上的版本读不出或读出别的状态都拒绝；当前版自己也读不出的不挡住切换");
    }

    private static void Pointer(string workDir)
    {
        var root = Path.Combine(workDir, "home");
        try
        {
            _ = new GameplayHome(root, "qa", "loopback");
            throw new InvalidOperationException("缺目录时没有拒绝");
        }
        catch (InvalidDataException)
        {
        }
        foreach (var folder in new[] { "candidates", "commands", "state" })
            Directory.CreateDirectory(Path.Combine(root, folder));
        File.WriteAllText(Path.Combine(root, "signing.public.xml"), "<RSAKeyValue/>");
        var home = new GameplayHome(root, "qa", "loopback");
        var file = Path.Combine(root, "state", "active.json");
        var pointer = new GameplayPointer(4, "play", new GameplayTarget("fix", "fix-dir", "abc"), new GameplayTarget("base"));
        Fields("激活指针", ("没有激活过", home.ReadPointer(), null));
        home.WritePointer(pointer with { Generation = 3 });
        home.WritePointer(pointer);
        Fields("激活指针", ("覆盖后读回", home.ReadPointer(), pointer), ("没有留下暂存文件", Directory.GetFiles(Path.Combine(root, "state")).Length, 1));

        var good = File.ReadAllText(file);
        foreach (var (text, check) in new[]
        {
            ("", "空文件"), (good[..(good.Length / 2)], "截断"), ("null", "null"), (good.Replace("\"current\"", "\"other\""), "缺当前版本"),
            (good.Replace("\"fix\"", "null"), "发布号为 null"), (good.Replace("\"generation\": 4", "\"generation\": 0"), "代次为 0")
        })
        {
            File.WriteAllText(file, text);
            try
            {
                home.ReadPointer();
            }
            catch (InvalidDataException)
            {
                continue;
            }
            throw new InvalidOperationException($"激活指针{check}时没有拒绝");
        }

        foreach (var name in new[] { "../state", "../state/active", "..", "a/b", "", "missing" })
        {
            foreach (var read in new Action[] { () => home.Verify(name), () => home.MatchClient(name, "play", "outer", null) })
            {
                try
                {
                    read();
                }
                catch (CandidateException error) when (error.Failure == CandidateFailure.Content)
                {
                    continue;
                }
                throw new InvalidOperationException($"候选或客户端清单名“{name}”没有拒绝");
            }
        }

        File.WriteAllText(Path.Combine(root, "commands", "b.json"), "{\"action\":\"withdraw\",\"generation\":5}");
        File.WriteAllText(Path.Combine(root, "commands", "a.json"), "{\"action\":\"status\"}");
        File.WriteAllText(Path.Combine(root, "commands", "c.tmp"), "{");
        Fields("运维命令", ("待执行", string.Join(",", home.PendingCommands()), "a,b"), ("读出", home.ReadCommand("b"), new GameplayCommand("withdraw", "", 5)));
        home.WriteResult("a", new { ok = true });
        Fields("运维命令", ("有结果的不再执行", string.Join(",", home.PendingCommands()), "b"));
        Pass("激活指针覆盖写入、损坏即报；命令按 id 执行一次；候选名不能指到准入目录以外");
    }

    private static GameplayVersion Version(string release, long generation) =>
        new(new GameplayTarget(release), generation, MergePlayLoader.Load(MergePlayLoader.BundledRoot, ConfigSystem.DevelopmentConfigRoot), null);

    private static void Pass(string check) => Console.WriteLine($"PASS [玩法路由] {check}");

    /// <summary>只换恢复行为的替身。</summary>
    private sealed class Altered(IMergePlay play, Func<byte[], IMergeGame> restore) : IMergePlay
    {
        public string PlayVersion => play.PlayVersion;
        public int ProtocolVersion => play.ProtocolVersion;
        public string Diagnostic => "altered";
        public int MaxCommandsPerBatch => play.MaxCommandsPerBatch;
        public long MaxSequence => play.MaxSequence;
        public bool FitsBatch(IEnumerable<byte[]?> inks) => play.FitsBatch(inks);
        public IMergeGame Create(long openingTime) => play.Create(openingTime);
        public IMergeGame Restore(byte[] state) => restore(state);
    }
}
