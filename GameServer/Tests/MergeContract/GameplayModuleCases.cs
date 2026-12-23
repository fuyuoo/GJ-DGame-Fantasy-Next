using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DGame.SharedGameplay;
using Fantasy;
using GameplayContract;
using GameProto;
using Hotfix;
using MongoDB.Bson;
using static MergeContractFixture;
using static MergePlayCases;

/// <summary>
/// 玩法模块的装载边界（#303），不起 Fantasy 和数据库：宿主不引用模块、两份配置互不影响、坏模块坏表坏档明确失败、用完可回收。
/// 配置都是本批 Binary 在运行目录里的隔离副本。
/// </summary>
static class GameplayModuleCases
{
    private const string ModuleName = "Gameplay";
    private const string SharedName = "DGame.SharedGameplay";

    public static void Run(IMergePlay play, string workDir)
    {
        Directory.CreateDirectory(workDir);
        Boundary(play);
        TwoConfigurations(play, workDir);
        BrokenVersions(play, workDir);
        BrokenSaves(play);
        Collected();
    }

    private static void Boundary(IMergePlay play)
    {
        foreach (var host in new[] { typeof(G2Game_MergeRequestHandler).Assembly, typeof(MergeSaveData).Assembly, typeof(IMergePlay).Assembly })
        {
            var references = host.GetReferencedAssemblies().Select(item => item.Name).ToHashSet();
            Fields($"宿主程序集 {host.GetName().Name}",
                ("引用玩法模块", references.Contains(ModuleName), false), ("引用共享玩法", references.Contains(SharedName), false));
        }
        Fields("契约程序集", ("引用 Fantasy", typeof(IMergePlay).Assembly.GetReferencedAssemblies().Any(item => item.Name!.StartsWith("Fantasy")), false));
        Pass("Hotfix、Entity 和契约都不引用玩法模块与共享玩法，契约不引用 Fantasy");

        var context = ContextOf(play);
        var shared = context.Assemblies.Single(item => item.GetName().Name == SharedName);
        Fields("模块上下文", ("可回收", context.IsCollectible, true), ("是默认上下文", context == AssemblyLoadContext.Default, false),
            ("用宿主里的共享玩法", shared == typeof(MergeGame).Assembly, false),
            ("自带契约", context.Assemblies.Any(item => item.GetName().Name == typeof(IMergePlay).Assembly.GetName().Name), false));
        Pass("玩法模块在可回收上下文里，共享玩法取模块目录自己的一份，契约取宿主的一份");
    }

    // 两份配置只差时间容差和开局金币：同一条指令在各自版本里得到各自的结果，两种装载顺序结果相同。
    private static void TwoConfigurations(IMergePlay play, string workDir)
    {
        var a = Copy(workDir, "config-a");
        var b = Copy(workDir, "config-b");
        var row = Settings(b);
        int tolerance = row.CommandTimeToleranceSeconds;
        row.CommandTimeToleranceSeconds++;
        row.InitialGold++;
        File.WriteAllBytes(Path.Combine(b, "tbgameconfig.bytes"), LubanRowWriter.One(row, GameConfig.DeserializeGameConfig));

        var forward = new[] { a, b }.Select(Load).ToArray();
        var backward = new[] { b, a }.Select(Load).Reverse().ToArray();
        Fields("两份配置",
            ("A 与本批导出同版", forward[0].PlayVersion, play.PlayVersion), ("B 是另一版", forward[1].PlayVersion == forward[0].PlayVersion, false),
            ("反序装载的 A", backward[0].PlayVersion, forward[0].PlayVersion), ("反序装载的 B", backward[1].PlayVersion, forward[1].PlayVersion),
            ("各在自己的上下文", forward.Concat(backward).Select(ContextOf).Distinct().Count(), 4));

        int piece = ConfigSystem.Instance.Tables.TbMergePieceConfig.dataList[0].Id;
        var edge = Operation(1, OpeningTime + tolerance + 1, MergeCommandType.GmStoreReward, piece);
        var openings = new List<byte[]>();
        foreach (var plays in new[] { forward, backward })
        {
            // 两局交替执行，互不影响。
            var games = plays.Select(item => item.Create(OpeningTime)).ToArray();
            openings.AddRange(games.Select(item => item.SaveState()));
            var receipts = games.Select(item => item.Execute(edge, OpeningTime, allowGm: true)!).ToArray();
            Fields("两份配置：晚一秒的指令", ("A 按 A 的容差", receipts[0].Rejection, (int)MergeRejection.LogicalTimeAhead),
                ("B 按 B 的容差", receipts[1].Rejection, (int)MergeRejection.None));
        }
        Fields("两份配置：开局状态", ("A 与 B 不同", openings[0].SequenceEqual(openings[1]), false),
            ("A 两种顺序相同", openings[0].SequenceEqual(openings[2]), true), ("B 两种顺序相同", openings[1].SequenceEqual(openings[3]), true));
        Pass("两份隔离配置各装一版：玩法版本、开局状态和同一条指令的结果各随自己的表，与装载先后无关");
    }

    private static void BrokenVersions(IMergePlay play, string workDir)
    {
        var opening = play.Create(OpeningTime).SaveState();
        void StillServing(string check) => Fields($"{check}：已装载的版本", ("照常开局", play.Create(OpeningTime).SaveState().SequenceEqual(opening), true),
            ("照常恢复", play.Restore(opening).Digest(0), play.Create(OpeningTime).Digest(0)));

        const string orders = "tbmergeorderconfig.bytes";
        foreach (var (name, damage, reason, check) in new (string, Action<string>, string, string)[]
        {
            ("missing-table", root => File.Delete(Path.Combine(root, orders)), "TbMergeOrderConfig", "缺表"),
            ("wrong-table", root => File.Copy(Path.Combine(root, "tbtextconfig.bytes"), Path.Combine(root, orders), true), orders, "错表"),
            ("cut-table", root => Cut(Path.Combine(root, orders)), orders, "表被截断"),
            ("bad-value", root =>
            {
                var row = Settings(root);
                row.StaminaMax = -1;
                File.WriteAllBytes(Path.Combine(root, "tbgameconfig.bytes"), LubanRowWriter.One(row, GameConfig.DeserializeGameConfig));
            }, "TbGameConfig", "数值不合法")
        })
        {
            var root = Copy(workDir, name);
            damage(root);
            Fails(check, () => Load(root), root, reason);
            StillServing(check);
        }
        Pass("缺表、错表、表被截断和数值不合法都装载失败并写明配置目录，已装载的版本照常开局和恢复");

        foreach (var (name, damage, reason, check) in new (string, Action<string>, string, string)[]
        {
            ("no-module", root => File.Delete(Path.Combine(root, ModuleName + ".dll")), ModuleName + ".dll", "缺模块程序集"),
            // 用例自己引用了共享玩法，回落到默认上下文就会装载成功。
            ("no-shared", root => File.Delete(Path.Combine(root, SharedName + ".dll")), SharedName, "缺共享玩法"),
            ("cut-module", root => Cut(Path.Combine(root, ModuleName + ".dll")), "", "模块程序集被截断")
        })
        {
            var root = Path.Combine(workDir, name);
            CopyFiles(MergePlayLoader.BundledRoot, root);
            damage(root);
            Fails(check, () => MergePlayLoader.Load(root, ConfigSystem.DevelopmentConfigRoot), root, reason);
            StillServing(check);
        }
        Pass("缺模块程序集、缺共享玩法和程序集被截断都装载失败并写明模块目录，不回落到宿主进程里的同名程序集");
    }

    private static void BrokenSaves(IMergePlay play)
    {
        var good = play.Create(OpeningTime).SaveState();
        foreach (var (state, check) in new (byte[] State, string Check)[]
        {
            ([], "空"), (good[..(good.Length / 2)], "截断"), ([.. good, 0], "多一个字节"), ([.. good.Select(_ => (byte)0xFF)], "全部写坏")
        })
        {
            var before = state.ToArray();
            try
            {
                play.Restore(state);
            }
            catch (InvalidDataException)
            {
                Fields($"坏档：{check}", ("原字节不变", state.SequenceEqual(before), true));
                continue;
            }
            throw new InvalidOperationException($"坏档：{check}的状态没有恢复失败");
        }
        Fields("坏档之后", ("好档照常恢复", play.Restore(good).SaveState().SequenceEqual(good), true));
        Pass("空、截断、多字节和写坏的状态都报 InvalidDataException，传入的字节不变，好档照常恢复");
    }

    // 只查一次装载、使用、卸载；反复切换后的回收见 GameplayRouteCases。
    private static void Collected()
    {
        var (context, receipt) = PlayOnce();
        for (int i = 0; i < 20 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Fields("回收", ("上下文仍存活", context.IsAlive, false), ("留下的回执", receipt.Digest.Length > 0 && receipt.Events.Length > 0, true));
        Pass("经宿主的批次准入、结算和回执序列化用过一版，卸载后上下文被回收，留下的回执照常可读");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, MergeCommandReceipt Receipt) PlayOnce()
    {
        var play = Load(ConfigSystem.DevelopmentConfigRoot);
        var request = G2Game_MergeRequest.Create();
        request.Commands.Add(InnerMergeOperation.Create());
        Fields("回收：批次准入", ("Status", G2Game_MergeRequestHandler.Admit(play, request), MergePlayStatus.Success));
        int piece = ConfigSystem.Instance.Tables.TbMergePieceConfig.dataList[0].Id;
        var game = play.Restore(play.Create(OpeningTime).SaveState());
        var receipt = game.Execute(Operation(1, OpeningTime, MergeCommandType.GmStoreReward, piece), OpeningTime, allowGm: true)!;
        _ = receipt.ToBson();
        var context = ContextOf(play);
        context.Unload();
        return (new WeakReference(context), receipt);
    }

    private static AssemblyLoadContext ContextOf(IMergePlay play) => AssemblyLoadContext.GetLoadContext(play.GetType().Assembly)!;

    private static IMergePlay Load(string configRoot) => MergePlayLoader.Load(MergePlayLoader.BundledRoot, configRoot);

    private static GameConfig Settings(string root) => new TbGameConfig(ConfigSystem.CreateLoader(root)("tbgameconfig")).Data;

    private static string Copy(string workDir, string name)
    {
        var root = Path.Combine(workDir, name);
        CopyFiles(ConfigSystem.DevelopmentConfigRoot, root);
        return root;
    }

    private static void CopyFiles(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
    }

    private static void Cut(string path)
    {
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
    }

    private static void Fails(string check, Action load, string root, string reason)
    {
        try
        {
            load();
        }
        catch (InvalidOperationException error)
        {
            Fields($"{check}的原因（{error.Message}）", ("写明目录", error.Message.Contains(root), true), ("写明原因", error.Message.Contains(reason), true));
            Console.WriteLine($"  {check}：{error.Message.ReplaceLineEndings(" ")}");
            return;
        }
        throw new InvalidOperationException($"{check}时装载没有失败");
    }

    private static void Pass(string check) => Console.WriteLine($"PASS [玩法模块] {check}");
}
