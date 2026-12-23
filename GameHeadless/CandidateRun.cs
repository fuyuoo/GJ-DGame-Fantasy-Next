using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DGame.SharedGameplay;
using Gameplay;
using GameplayCandidate;
using GameplayContract;

/// <summary>
/// 服务端玩法候选的隔离快测：从通过准入的候选目录装载实际产物，经服务端同一个契约执行固定场景，写出或重放报告。
/// Headless 自己编译的规则只用来按候选（或基线）的表选出场景指令；拒绝码、事件、状态和摘要全部取自候选模块，不会回退到它。
/// </summary>
internal static class CandidateRun
{
    private const string Usage = "用法：dotnet run --project GameHeadless -- --candidate <候选目录> (--report <报告文件> | --replay <报告文件>) " +
        "[--baseline <当前版本的候选目录>] [--client-release <客户端 release.json>] [--public-key <验签公钥.xml>] " +
        "[--channel <渠道>] [--environment <环境>] [--known-generation <已知最高代次>]";
    private static readonly string[] s_options =
        ["--candidate", "--report", "--replay", "--baseline", "--client-release", "--public-key", "--channel", "--environment", "--known-generation"];

    /// <param name="sample">按规则和开局生成预设场景的指令。</param>
    /// <returns>0 通过；1 结果不一致或场景没有覆盖到；2 用法或文件读写错误；其余见 <see cref="CandidateFailure"/>。</returns>
    public static int Run(string[] args, long openingTime, JsonSerializerOptions json, Func<MergeRules, MergeGame, ReplayInput> sample)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i + 1 < args.Length; i += 2)
            options[args[i]] = args[i + 1];
        long known = 0;
        if (options.Count * 2 != args.Length || options.Keys.Except(s_options).Any() || !options.TryGetValue("--candidate", out var root) ||
            options.ContainsKey("--report") == options.ContainsKey("--replay") ||
            options.TryGetValue("--known-generation", out var generation) && !long.TryParse(generation, out known))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var key = File.ReadAllText(options.GetValueOrDefault("--public-key",
                Path.Combine(AppContext.BaseDirectory, "../../../../Tools/BuildTools/Patch/patch-signing.public.xml")));
            var scope = new CandidateScope(key, options.GetValueOrDefault("--channel"), options.GetValueOrDefault("--environment"), known);
            var recorded = options.TryGetValue("--replay", out var replay)
                ? JsonSerializer.Deserialize<CandidateReport>(File.ReadAllText(replay), json) ?? throw new JsonException("报告为空")
                : null;

            // 两份都校验完再装载。
            var candidate = Candidate.Verify(root, scope);
            var baseline = options.TryGetValue("--baseline", out var current)
                ? Candidate.Verify(current, scope with { KnownGeneration = 0 })
                : null;
            if (options.TryGetValue("--client-release", out var release))
                Console.Error.WriteLine($"与客户端补丁 {candidate.MatchClient(File.ReadAllBytes(release), key)} 的签名清单一致");
            if (recorded != null)
            {
                Belongs("候选", recorded.Candidate.ManifestSha256, candidate.ManifestSha256);
                Belongs("基线", recorded.Baseline?.ManifestSha256, baseline?.ManifestSha256);
                if (recorded.InputFingerprint != Fingerprint(recorded.Input))
                    throw new CandidateException(CandidateFailure.Report, "报告里的输入与它记录的指纹不符");
            }

            var actual = Execute(candidate, baseline, recorded?.Input, openingTime, sample);
            var problem = recorded == null ? Uncovered(actual) : Difference(recorded, actual, json);
            Print(actual);
            if (problem != null)
            {
                Console.Error.WriteLine($"失败 {problem}");
                return 1;
            }
            if (options.TryGetValue("--report", out var report))
                File.WriteAllText(report, JsonSerializer.Serialize(actual, json));
            Console.Error.WriteLine(recorded == null ? "通过，报告已写出" : "通过，与报告逐条一致");
            return 0;
        }
        catch (CandidateException error)
        {
            Console.Error.WriteLine($"拒绝 {error.Failure}（{(int)error.Failure}）{error.Message}");
            return (int)error.Failure;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"无法快测：{error.Message}");
            return 2;
        }
    }

    private static void Belongs(string role, string? recorded, string? given)
    {
        if (recorded != given)
        {
            throw new CandidateException(CandidateFailure.Report,
                $"报告不属于这份{role}：报告记录 {recorded ?? "没有" + role}，本次给出 {given ?? "没有" + role}");
        }
    }

    private static CandidateReport Execute(Candidate candidate, Candidate? baseline, ReplayInput? input, long openingTime,
        Func<MergeRules, MergeGame, ReplayInput> sample)
    {
        var play = candidate.Load();
        var current = baseline?.Load();
        try
        {
            if (input == null)
            {
                // 有基线时从当前版本的存档出发，这样两版执行的是同一组输入。
                var opening = (current ?? play).Create(openingTime).SaveState();
                var rules = MergeRuleTables.Load((baseline ?? candidate).ConfigRoot);
                input = sample(rules, MergeGame.Restore(rules, opening));
            }

            var state = Convert.FromBase64String(input.InitialState);
            CandidateTrace? currentTrace = null;
            CandidateHandover? handover = null;
            if (current != null)
            {
                currentTrace = Trace(current, state, input.Operations);
                handover = Handover(play, current, state, currentTrace, input.Operations);
            }
            return new CandidateReport(Identify(candidate, play), baseline == null ? null : Identify(baseline, current!), input, Fingerprint(input),
                Trace(play, state, input.Operations), currentTrace, handover);
        }
        finally
        {
            MergePlayLoader.Unload(play);
            if (current != null)
                MergePlayLoader.Unload(current);
        }
    }

    private static CandidateIdentity Identify(Candidate candidate, IMergePlay play) => new(candidate.Manifest.Release, candidate.Manifest.Generation,
        candidate.Manifest.Commit, candidate.ManifestSha256, play.PlayVersion, play.ProtocolVersion, play.Diagnostic,
        candidate.Manifest.RulesDigest, candidate.Manifest.ConfigDigest, [.. MergePlayLoader.Loaded(play)]);

    /// <summary>同一输入跑两次：一次连续执行，一次像服务端那样每条都存档再恢复，两次必须相同。</summary>
    private static CandidateTrace Trace(IMergePlay play, byte[] state, ReplayOperation[] operations)
    {
        var continuous = Steps(play, state, operations, resume: false);
        var resumed = Steps(play, state, operations, resume: true);
        for (int i = 0; i < operations.Length; i++)
        {
            if (!Same(continuous[i], resumed[i]))
                throw new CandidateException(CandidateFailure.Restore, $"{play.PlayVersion} 逐条存档恢复后，第 {i + 1} 条指令的结果与连续执行不同");
        }
        return new CandidateTrace(Restore(play, state, "开局").Digest(0), continuous);
    }

    private static CandidateStep[] Steps(IMergePlay play, byte[] state, ReplayOperation[] operations, bool resume)
    {
        var game = Restore(play, state, "开局");
        var steps = new CandidateStep[operations.Length];
        for (int i = 0; i < steps.Length; i++)
        {
            var operation = operations[i];
            var receipt = game.Execute(new MergeOperation(operation.Sequence, operation.LogicalTime, (int)operation.Kind,
                    operation.A, operation.B, operation.C, operation.Ink), operation.LogicalTime, allowGm: true) ??
                throw new CandidateException(CandidateFailure.Version, $"{play.PlayVersion} 不认识第 {i + 1} 条指令 {operation.Kind}");
            var saved = game.SaveState();
            steps[i] = new CandidateStep(receipt.Rejection, receipt.Events, Convert.ToBase64String(saved), receipt.Digest);
            if (resume)
                game = Restore(play, saved, $"第 {i + 1} 条指令后");
        }
        return steps;
    }

    /// <summary>
    /// 双向恢复：候选读回当前版本的每一步存档，从中途接手执行余下指令；当前版本再读回候选产生的每一步新进度，并继续执行一条。
    /// 摘要含 PlayVersion，跨版比较的是存档字节，也就是完整业务状态。
    /// </summary>
    private static CandidateHandover Handover(IMergePlay candidate, IMergePlay current, byte[] opening, CandidateTrace played, ReplayOperation[] operations)
    {
        var saves = played.Steps.Select(step => Convert.FromBase64String(step.Saved)).Prepend(opening).ToArray();
        for (int i = 0; i < saves.Length; i++)
            Restore(candidate, saves[i], $"当前版本第 {i} 条指令后");

        int taken = operations.Length / 2;
        var steps = Steps(candidate, saves[taken], operations[taken..], resume: true);
        for (int i = 0; i < steps.Length; i++)
            Restore(current, Convert.FromBase64String(steps[i].Saved), $"候选接手后第 {i + 1} 条指令后");

        var last = operations[^1];
        var after = Steps(current, Convert.FromBase64String(steps[^1].Saved), [last with { Sequence = last.Sequence + 1 }], resume: true);
        return new CandidateHandover(taken, steps, after[0]);
    }

    private static IMergeGame Restore(IMergePlay play, byte[] state, string moment)
    {
        try
        {
            var game = play.Restore(state);
            if (game.SaveState().AsSpan().SequenceEqual(state))
                return game;
        }
        catch (Exception error)
        {
            throw new CandidateException(CandidateFailure.Restore, $"{play.PlayVersion} 不能恢复{moment}的存档：{error.Message}");
        }
        throw new CandidateException(CandidateFailure.Restore, $"{play.PlayVersion} 恢复{moment}的存档后业务状态变了");
    }

    /// <summary>候选快测要求场景真的走到这些结果，否则说明表或规则改动让场景失去意义。</summary>
    private static string? Uncovered(CandidateReport report)
    {
        bool Any(MergeCommandType kind, bool accepted, MergeEventKind? with = null) => report.Input.Operations.Zip(report.Trace.Steps).Any(pair =>
            pair.First.Kind == kind && pair.Second.Rejection == (int)MergeRejection.None == accepted &&
            (with == null || pair.Second.Events.Any(item => item.Kind == (int)with)));
        foreach (var (covered, name) in new[]
        {
            (Any(MergeCommandType.Drag, true, MergeEventKind.PiecesMerged), "合成成功"),
            (Any(MergeCommandType.Drag, false), "合成拒绝"),
            (Any(MergeCommandType.TapEmitter, true, MergeEventKind.ResourceChanged), "手动发射耗体力"),
            (Any(MergeCommandType.DeliverOrder, true, MergeEventKind.OrderDelivered), "订单交付"),
            (Any(MergeCommandType.DeliverOrder, false), "重复交付"),
            (Any(MergeCommandType.ClaimDayReward, true, MergeEventKind.DayAdvanced), "领取日奖励"),
            (Any(MergeCommandType.ClaimDayReward, false), "重复领取")
        })
        {
            if (!covered)
                return $"固定场景没有覆盖到：{name}";
        }
        return null;
    }

    private static string? Difference(CandidateReport recorded, CandidateReport actual, JsonSerializerOptions json)
    {
        return Compare("候选", recorded.Trace.Steps, actual.Trace.Steps) ??
            (recorded.Baseline == null ? null : Compare("基线", recorded.BaselineTrace?.Steps, actual.BaselineTrace!.Steps) ??
                Compare("候选接手后", recorded.Handover?.Steps, actual.Handover!.Steps)) ??
            // 逐条比过之后，剩下的只有身份、开局摘要和回退后的一条。
            (JsonSerializer.Serialize(recorded, json) == JsonSerializer.Serialize(actual, json) ? null : "报告的版本信息、开局摘要或回退后的指令结果不一致");

        static string? Compare(string name, CandidateStep[]? expected, CandidateStep[] got)
        {
            if (expected?.Length != got.Length)
                return $"{name}的指令数不一致，报告 {expected?.Length ?? 0} 条，实际 {got.Length} 条";
            for (int i = 0; i < got.Length; i++)
            {
                if (!Same(expected[i], got[i]))
                    return $"{name}第 {i + 1} 条指令的结果不一致，报告 {Text(expected[i])}，实际 {Text(got[i])}";
            }
            return null;
        }
        static string Text(CandidateStep step) => $"拒绝码 {step.Rejection}、事件 {step.Events.Length} 个、摘要 {step.Digest[..12]}";
    }

    private static bool Same(CandidateStep a, CandidateStep b) => a.Rejection == b.Rejection && a.Saved == b.Saved && a.Digest == b.Digest &&
        a.Events.Select(Row).SequenceEqual(b.Events.Select(Row));

    private static (int, int, int, int, int) Row(MergeCommandEvent item) => (item.Kind, item.Source, item.Target, item.Piece, item.Value);

    /// <summary>输入指纹：开局存档一行，之后每条指令一行。Unity 同源用例按同一写法重算。</summary>
    private static string Fingerprint(ReplayInput input) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',
        input.Operations.Select(item => $"{item.Sequence}|{item.LogicalTime}|{(int)item.Kind}|{item.A}|{item.B}|{item.C}|" +
            Convert.ToBase64String(item.Ink ?? [])).Prepend(input.InitialState)))));

    private static void Print(CandidateReport report)
    {
        foreach (var (role, item) in new[] { ("候选", report.Candidate), ("基线", report.Baseline) })
        {
            if (item == null)
                continue;
            Console.Error.WriteLine($"{role} {item.Release} 代次 {item.Generation} 提交 {item.Commit} 清单 {item.ManifestSha256}");
            Console.Error.WriteLine($"  执行版本 {item.PlayVersion}，协议 {item.ProtocolVersion}，执行诊断 {item.Diagnostic}，规则摘要 {item.RulesDigest}，配置摘要 {item.ConfigDigest}");
            foreach (var module in item.Modules)
                Console.Error.WriteLine($"  实际装载 {module.File} sha256 {module.Sha256} mvid {module.ModuleVersionId}");
        }
        var steps = report.Trace.Steps;
        Console.Error.WriteLine($"输入 {report.Input.Scenario} 指纹 {report.InputFingerprint}：{steps.Length} 条指令，拒绝 {steps.Count(step => step.Rejection != 0)}，" +
            $"末尾摘要 {steps[^1].Digest}");
        if (report.Handover is { } handover)
            Console.Error.WriteLine($"双向恢复：候选读回当前版本 {steps.Length + 1} 份存档，从第 {handover.TakenAfter} 条后接手执行 {handover.Steps.Length} 条，当前版本全部读回并继续执行");
    }
}

/// <param name="Baseline">当前版本；没有给 --baseline 时为空，这时不做双向恢复。</param>
/// <param name="Input">有基线时开局取自当前版本，两版执行同一组指令。</param>
sealed record CandidateReport(CandidateIdentity Candidate, CandidateIdentity? Baseline, ReplayInput Input, string InputFingerprint,
    CandidateTrace Trace, CandidateTrace? BaselineTrace, CandidateHandover? Handover);

/// <summary>执行了哪份产物：清单身份加实际装载的结果，供服务端激活时核对。</summary>
sealed record CandidateIdentity(string Release, long Generation, string Commit, string ManifestSha256, string PlayVersion, int ProtocolVersion,
    string Diagnostic, string RulesDigest, string ConfigDigest, LoadedModule[] Modules);

sealed record CandidateTrace(string OpeningDigest, CandidateStep[] Steps);

/// <param name="Rejection">拒绝码，取值同 MergeRejection。</param>
/// <param name="Saved">该步之后的完整状态（Base64），不含 PlayVersion，可以跨版比较。</param>
/// <param name="Digest">该步序号上的摘要，含 PlayVersion，只在同版之间比较。</param>
sealed record CandidateStep(int Rejection, MergeCommandEvent[] Events, string Saved, string Digest);

/// <param name="TakenAfter">候选从当前版本的第几条指令之后接手。</param>
/// <param name="Steps">候选接手后产生的新进度。</param>
/// <param name="AfterRollback">当前版本从候选的最后进度继续执行的一条。</param>
sealed record CandidateHandover(int TakenAfter, CandidateStep[] Steps, CandidateStep AfterRollback);
