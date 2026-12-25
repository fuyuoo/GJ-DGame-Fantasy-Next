using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DGame.Patch;
using DGame.SharedGameplay;
using Gameplay;
using GameplayCandidate;
using GameplayContract;
using GameProto;
using Newtonsoft.Json.Linq;

// 服务端玩法候选（#304）：打包入口、准入、实物回放、双向恢复和三类样本。从仓库根目录运行：
//   dotnet run --project GameServer/Tests/GameplayCandidateCheck
// 表样本是本提交 Binary 的隔离副本，签名用本次生成的一次性密钥；产物都在 .agents/runs/gameplay-candidate/，每次重建。
// 其中 unity/ 是给 Unity 同源回放用例（GameplayCandidateReplayTests）的同一批输入。
var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.."));
var work = Path.Combine(repo, ".agents/runs/gameplay-candidate");
var headless = Path.Combine(repo, "GameHeadless/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/GameHeadless.dll");
var clientBinary = Path.Combine(repo, "GameUnity/Assets/BundleAssets/Configs/Binary");
const string channel = "qa-candidate";
const string environment = "candidate-check";

if (Directory.Exists(work))
    Directory.Delete(work, recursive: true);
Directory.CreateDirectory(work);
using var signer = RSA.Create(2048);
using var stranger = RSA.Create(2048);
var privateKey = Path.Combine(work, "test-signing.pem");
var publicKey = Path.Combine(work, "test-signing.public.xml");
File.WriteAllText(privateKey, signer.ExportPkcs8PrivateKeyPem());
File.WriteAllText(publicKey, signer.ToXmlString(false));
var scope = new CandidateScope(signer.ToXmlString(false), channel, environment);
try
{
    var baseRoot = Path.Combine(work, "base");
    Package("base", 1, []);
    var baseline = Candidate.Verify(baseRoot, scope).Load();
    Admission(baseline, baseRoot);
    ClientRelease(baseRoot, baseline.PlayVersion);
    Replay(baseRoot);
    Samples(baseRoot, baseline);
}
finally
{
    File.Delete(privateKey);
}
Console.WriteLine("PASS 全部候选用例通过");
return;

// 准入：每种坏候选都被拒绝并给出对应失败码，已装载的版本照常开局、恢复和结算。
void Admission(IMergePlay serving, string root)
{
    var opening = serving.Create(1_700_000_000).SaveState();
    var piece = new TbMergePieceConfig(ConfigSystem.CreateLoader(ConfigSystem.DevelopmentConfigRoot)("tbmergepiececonfig")).dataList[0].Id;
    // 一局一直开着：每次候选失败后，当前玩家接着上一条确认再提交一条。
    var playing = serving.Create(1_700_000_000);
    long sequence = 0;
    var shared = "gameplay/DGame.SharedGameplay.dll";
    const string settings = "config/tbgameconfig.bytes";
    foreach (var (name, expected, damage) in new (string, CandidateFailure, Action<string>)[]
    {
        ("缺清单", CandidateFailure.Content, dir => File.Delete(Path.Combine(dir, CandidateManifest.FileName))),
        ("缺模块文件", CandidateFailure.Content, dir => File.Delete(Path.Combine(dir, shared))),
        ("缺配置文件", CandidateFailure.Content, dir => File.Delete(Path.Combine(dir, settings))),
        ("篡改模块", CandidateFailure.Content, dir => Flip(Path.Combine(dir, "gameplay/Gameplay.dll"))),
        ("篡改配置", CandidateFailure.Content, dir => Flip(Path.Combine(dir, settings))),
        ("夹带文件", CandidateFailure.Content, dir => File.WriteAllText(Path.Combine(dir, "gameplay/extra.dll"), "x")),
        ("清单字段缺失", CandidateFailure.Content, dir => Resign(dir, data => data.Remove("commit"))),
        ("清单文件项越界", CandidateFailure.Content, dir => Resign(dir, data => data["files"]![0]!["path"] = "../Main.dll")),
        ("清单没有签名", CandidateFailure.Source, dir => File.WriteAllText(Path.Combine(dir, CandidateManifest.FileName), "{}")),
        ("别人的签名", CandidateFailure.Source, dir => Resign(dir, _ => { }, stranger)),
        ("客户端清单冒充", CandidateFailure.Source, dir => Resign(dir, data => data["kind"] = "release")),
        ("错渠道", CandidateFailure.Source, dir => Resign(dir, data => data["channel"] = "other")),
        ("错环境", CandidateFailure.Source, dir => Resign(dir, data => data["environment"] = "other")),
        ("宿主契约过旧", CandidateFailure.Host, dir => Resign(dir, data => data["host"]!["server"]!["contract"] = "1.9.0.0")),
        ("宿主契约主版本不同", CandidateFailure.Host, dir => Resign(dir, data => data["host"]!["server"]!["contract"] = "0.9.0.0")),
        ("协议不符", CandidateFailure.Host, dir => Resign(dir, data => data["protocol"]!["version"] = GameplayHost.ProtocolVersion + 1)),
        ("缺依赖", CandidateFailure.Dependency, dir => { File.Delete(Path.Combine(dir, shared)); Resign(dir, data => Relist(dir, data)); }),
        ("依赖换成别的程序集", CandidateFailure.Dependency, dir =>
        {
            File.Copy(typeof(JObject).Assembly.Location, Path.Combine(dir, shared), true);
            Resign(dir, data => Relist(dir, data));
        }),
        ("自带宿主契约", CandidateFailure.Dependency, dir =>
        {
            File.Copy(typeof(IMergePlay).Assembly.Location, Path.Combine(dir, "gameplay/GameplayContract.dll"));
            Resign(dir, data => Relist(dir, data));
        }),
        ("坏表", CandidateFailure.Load, dir => { Settings(Path.Combine(dir, "config"), row => row.StaminaMax = -1); Resign(dir, data => Relist(dir, data)); }),
        ("缺表", CandidateFailure.Load, dir => { File.Delete(Path.Combine(dir, "config/tbmergeorderconfig.bytes")); Resign(dir, data => Relist(dir, data)); }),
        ("规则版本不符", CandidateFailure.Version, dir => Resign(dir, data => data["rules"]!["playVersion"] = "merge-other")),
        ("执行诊断不符", CandidateFailure.Version, dir => Resign(dir, data => data["rules"]!["diagnostic"] = "other"))
    })
    {
        var dir = CopyOf(root, "bad/" + name);
        damage(dir);
        Rejects(name, expected, () => Candidate.Verify(dir, scope).Load());
        var receipt = playing.Execute(new MergeOperation(++sequence, 1_700_000_000, (int)MergeCommandType.GmStoreReward, piece, 0, 0, null), 1_700_000_000, allowGm: true)!;
        Require(receipt.Rejection == 0 && serving.Restore(playing.SaveState()).Digest(sequence) == receipt.Digest &&
            serving.Create(1_700_000_000).SaveState().SequenceEqual(opening), $"{name}之后已装载的版本仍照常提交、恢复和开局");
    }
    Rejects("过期投放", CandidateFailure.Stale, () => Candidate.Verify(root, scope with { KnownGeneration = 2 }));

    // 校验通过之后、装载之前目录被换掉。
    var swapped = CopyOf(root, "bad/swapped");
    var verified = Candidate.Verify(swapped, scope);
    foreach (var file in Directory.GetFiles(BuildVariant()))
    {
        if (Path.GetFileName(file).StartsWith("Gameplay."))
            File.Copy(file, Path.Combine(swapped, "gameplay", Path.GetFileName(file)), true);
    }
    Rejects("校验后换掉模块", CandidateFailure.Version, () => verified.Load());
    Pass("准入：缺文件、篡改、夹带、来源、过期、宿主与协议、错依赖、装载异常、版本不符和校验后调包都拒绝，已装载的版本不受影响");

    // 命令行退出码等于失败码，不写报告。
    foreach (var (name, expected, extra) in new (string, int, string[])[]
    {
        ("缺模块文件", 10, []), ("别人的签名", 11, []), ("宿主契约过旧", 13, []), ("缺依赖", 14, []), ("坏表", 15, []), ("规则版本不符", 16, [])
    })
    {
        var report = Path.Combine(work, "bad.json");
        Exits($"命令行：{name}", expected, [.. Check(Path.Combine(work, "bad", name)), "--report", report, .. extra]);
        Require(!File.Exists(report), $"{name}不写报告");
    }
    Exits("命令行：过期投放", 12, [.. Check(root), "--report", Path.Combine(work, "bad.json"), "--known-generation", "2"]);
    Exits("命令行：默认公钥不认测试密钥", 11, ["--candidate", root, "--report", Path.Combine(work, "bad.json")]);
    Exits("命令行：缺参数", 2, ["--candidate", root]);
    Pass("命令行：每类拒绝的退出码与失败码一致，不写报告");
}

// 与 B2 客户端清单核对：同名字段逐项比较，签名用同一把公钥。
void ClientRelease(string root, string playVersion)
{
    var manifest = Candidate.Verify(root, scope).Manifest;
    JObject Release() => new()
    {
        ["kind"] = "release", ["channel"] = channel, ["environment"] = environment, ["release"] = "client-r1",
        ["host"] = new JObject { ["client"] = new JObject { ["bundleVersion"] = "1.0" } },
        ["protocol"] = new JObject { ["outer"] = manifest.OuterProtocol },
        ["rules"] = new JObject { ["playVersion"] = playVersion }
    };
    foreach (var (name, expected, change) in new (string, int, Action<JObject>)[]
    {
        ("一致", 0, _ => { }),
        ("规则不同", 16, data => data["rules"]!["playVersion"] = "merge-other"),
        ("协议不同", 13, data => data["protocol"]!["outer"] = "other"),
        ("安装包过旧", 13, data => data["host"]!["client"]!["bundleVersion"] = "0.9"),
        ("错渠道", 11, data => data["channel"] = "other")
    })
    {
        var data = Release();
        change(data);
        var file = Path.Combine(work, "client-release.json");
        File.WriteAllBytes(file, Envelope(data, signer));
        Exits($"客户端清单{name}", expected, [.. Check(root), "--report", Path.Combine(work, "client.json"), "--client-release", file]);
    }
    Pass("客户端签名清单：规则、Outer 协议、最低宿主与渠道一致才通过");
}

// 实物回放：打包入口写的报告可以重放，两次快测逐字节相同；报告、候选或基线对不上都拒绝。
void Replay(string root)
{
    var report = root + ".report.json";
    var again = Path.Combine(work, "again.json");
    Exits("第二次快测", 0, [.. Check(root), "--report", again]);
    Require(File.ReadAllBytes(report).AsSpan().SequenceEqual(File.ReadAllBytes(again)), "相同候选两次快测的报告逐字节相同");
    Exits("重放", 0, [.. Check(root), "--replay", report]);

    var other = CopyOf(root, "other");
    Resign(other, data => data["release"] = "other");
    Exits("报告属于另一份候选", 18, [.. Check(other), "--replay", report]);
    Exits("报告没有基线而重放时给了", 18, [.. Check(root), "--replay", report, "--baseline", other]);
    var data = JObject.Parse(File.ReadAllText(report));
    data["trace"]!["steps"]![2]!["rejection"] = 1;
    File.WriteAllText(again, data.ToString());
    Exits("报告的结果被改", 1, [.. Check(root), "--replay", again]);
    data = JObject.Parse(File.ReadAllText(report));
    data["input"]!["operations"]![0]!["logicalTime"] = 1_700_000_002;
    File.WriteAllText(again, data.ToString());
    Exits("报告的输入被改", 18, [.. Check(root), "--replay", again]);

    // 报告记录的就是目录里的那几个文件。
    var manifest = Candidate.Verify(root, scope).Manifest;
    var identity = JObject.Parse(File.ReadAllText(report))["candidate"]!;
    var modules = identity["modules"]!.Select(item => ("gameplay/" + (string?)item["file"], (string?)item["sha256"])).ToArray();
    Require(modules.Length == 2 && modules.All(item => manifest.Files.Any(file => file.Path == item.Item1 && file.Sha256 == item.Item2)) &&
        (string?)identity["playVersion"] == manifest.PlayVersion && (string?)identity["rulesDigest"] == manifest.RulesDigest &&
        (string?)identity["configDigest"] == manifest.ConfigDigest, "报告的实载 DLL、规则与配置摘要和清单一致");
    Pass("实物回放：两次报告逐字节相同，重放一致；错报告、错基线、改过的结果或输入都非零退出");
}

void Samples(string baseRoot, IMergePlay baseline)
{
    var client = Path.Combine(work, "client-base");
    CopyFiles(clientBinary, client, "*.bytes");
    var serverBinary = ConfigSystem.DevelopmentConfigRoot;
    // 客户端表末尾另有只给客户端的字段：换规则时换掉前面与服务端相同的部分，保留这段尾巴。
    var serverSettings = File.ReadAllBytes(Path.Combine(serverBinary, "tbgameconfig.bytes"));
    var clientSettings = File.ReadAllBytes(Path.Combine(client, "tbgameconfig.bytes"));
    Require(clientSettings.AsSpan().StartsWith(serverSettings), "TbGameConfig 的客户端 Binary 以服务端内容开头，只在末尾多出客户端字段");

    // 一、兼容修复：同 PlayVersion，实现可辨认。
    var variant = BuildVariant();
    Refuses("测试变体没有显式允许", 16, "fix", 2, ["-ModuleRoot", variant]);
    Package("fix", 2, ["-ModuleRoot", variant, "-AllowTestVariant", "-Baseline", baseRoot]);
    var fix = Candidate.Verify(Path.Combine(work, "fix"), scope).Load();
    Require(fix.PlayVersion == baseline.PlayVersion && fix.Diagnostic == "test-variant" && baseline.Diagnostic == "release" &&
        MergePlayLoader.Loaded(fix).Single(item => item.File == "Gameplay.dll") != MergePlayLoader.Loaded(baseline).Single(item => item.File == "Gameplay.dll"), "兼容修复：PlayVersion 相同，执行诊断和模块 MVID 不同");
    var fixReport = JObject.Parse(File.ReadAllText(Path.Combine(work, "fix.report.json")));
    Require(JToken.DeepEquals(fixReport["trace"], fixReport["baselineTrace"]), "兼容修复：同一输入的拒绝码、事件、状态和摘要全部相同");
    Pass("兼容修复样本：双向恢复通过，结果与当前版本逐条相同，执行的确实是换上的实现");

    // 二、改变规则但可读当前存档：EmitterStaminaCost 加一。
    int oldCost = 0, newCost = 0;
    var rulesConfig = Path.Combine(work, "config-rules");
    CopyFiles(serverBinary, rulesConfig, "*.bytes");
    Settings(rulesConfig, row => (oldCost, newCost) = (row.EmitterStaminaCost, ++row.EmitterStaminaCost));
    Package("rules", 2, ["-ConfigRoot", rulesConfig, "-Baseline", baseRoot]);
    var rulesRoot = Path.Combine(work, "rules");
    var rules = Candidate.Verify(rulesRoot, scope).Load();
    Require(rules.PlayVersion != baseline.PlayVersion && oldCost > 0, "规则变更：PlayVersion 不同，原体力价是正数");
    var report = JsonSerializer.Deserialize<Report>(File.ReadAllText(rulesRoot + ".report.json"), JsonSerializerOptions.Web)!;
    OnlyStaminaChanged(report, MergeRuleTables.Load(serverBinary), MergeRuleTables.Load(rulesConfig), oldCost, newCost);
    StaminaCost(report, baseline, rules, MergeRuleTables.Load(serverBinary), oldCost, newCost);
    Exits("带基线重放", 0, [.. Check(rulesRoot), "--replay", rulesRoot + ".report.json", "--baseline", baseRoot]);
    Exits("重放时误指基线", 18, [.. Check(rulesRoot), "--replay", rulesRoot + ".report.json", "--baseline", Path.Combine(work, "fix")]);
    Exits("重放时漏给基线", 18, [.. Check(rulesRoot), "--replay", rulesRoot + ".report.json"]);

    // 三、不能恢复当前存档：背包初始格数加一，当前存档的格数低于下限。
    var strictConfig = Path.Combine(work, "config-unreadable");
    CopyFiles(serverBinary, strictConfig, "*.bytes");
    Settings(strictConfig, row => row.BackpackInitialSlots++);
    Refuses("不能恢复当前存档", 17, "unreadable-with-baseline", 2, ["-ConfigRoot", strictConfig, "-Baseline", baseRoot]);
    Package("unreadable", 2, ["-ConfigRoot", strictConfig]);
    Exits("不能恢复当前存档", 17, [.. Check(Path.Combine(work, "unreadable")), "--report", Path.Combine(work, "bad.json"), "--baseline", baseRoot]);
    // 另一个方向：当前版本的背包不能扩容，候选接手后扩了一格，当前版本读不回这份新进度。
    var smallConfig = Path.Combine(work, "config-small");
    CopyFiles(serverBinary, smallConfig, "*.bytes");
    Settings(smallConfig, row => row.BackpackMaxSlots = row.BackpackInitialSlots);
    Package("small", 1, ["-ConfigRoot", smallConfig]);
    Exits("当前版本读不回候选的新进度", 17, [.. Check(baseRoot), "--report", Path.Combine(work, "bad.json"), "--baseline", Path.Combine(work, "small")], "候选接手后");
    Pass("不能恢复的样本：候选读不了当前存档，或当前版本读不回候选的新进度，都以 17 拒绝，不产出候选目录和报告");

    // 给 Unity 同源用例的同一批输入：报告加对应的客户端表。
    var clientRules = Path.Combine(work, "client-rules");
    CopyFiles(client, clientRules, "*.bytes");
    File.WriteAllBytes(Path.Combine(clientRules, "tbgameconfig.bytes"),
        [.. File.ReadAllBytes(Path.Combine(rulesConfig, "tbgameconfig.bytes")), .. clientSettings[serverSettings.Length..]]);
    foreach (var (name, tables) in new[] { ("base", client), ("fix", client), ("rules", clientRules) })
    {
        var target = Path.Combine(work, "unity", name);
        CopyFiles(tables, Path.Combine(target, "client"), "*.bytes");
        File.Copy(Path.Combine(work, name + ".report.json"), Path.Combine(target, "report.json"));
    }
    Pass("Unity 同源输入已写到 .agents/runs/gameplay-candidate/unity（base、fix、rules）");
}

// 同一组输入下，两版只有体力（及其恢复起点）不同；手动发射的体力事件各按自己的表值。
void OnlyStaminaChanged(Report report, MergeRules oldRules, MergeRules newRules, int oldCost, int newCost)
{
    int taps = 0;
    for (int i = 0; i < report.Trace.Steps.Length; i++)
    {
        var (before, after) = (report.BaselineTrace!.Steps[i], report.Trace.Steps[i]);
        bool tap = report.Input.Operations[i].Kind == nameof(MergeCommandType.TapEmitter);
        Require(before.Rejection == after.Rejection && Rows(before, tap).SequenceEqual(Rows(after, tap)), $"第 {i + 1} 条：两版的拒绝码与体力以外的事件相同");
        Require(Business(oldRules, before.Saved) == Business(newRules, after.Saved), $"第 {i + 1} 条：两版体力以外的完整状态相同");
        if (!tap || before.Rejection != 0)
            continue;
        taps++;
        Require(StaminaSpent(before) == oldCost && StaminaSpent(after) == newCost, $"第 {i + 1} 条手动发射：体力花费 {oldCost} 与 {newCost}");
    }
    Require(taps > 0, "场景里有成功的手动发射");
    Pass($"配置变化只影响规定的结果：{report.Trace.Steps.Length} 条指令里只有 {taps} 次手动发射的体力不同");
}

// 固定同秒、体力足够、有空格的普通手动发射：每版从同一份存档各点一次，切过去再切回来仍按各自的表值扣。
void StaminaCost(Report report, IMergePlay baseline, IMergePlay changed, MergeRules baseRules, int oldCost, int newCost)
{
    int index = Array.FindIndex(report.Input.Operations, item => item.Kind == nameof(MergeCommandType.TapEmitter));
    var tap = report.Input.Operations[index];
    var saved = Convert.FromBase64String(report.BaselineTrace!.Steps[index - 1].Saved);
    var state = MergeGame.Restore(baseRules, saved).State;
    Require(state.States.Contains(CellState.Empty) && state.Stamina >= oldCost + newCost + oldCost && state.LogicalTime == tap.LogicalTime &&
        baseRules.Pieces[state.Cells[tap.A]].Emitter?.Mode == EmitMode.Manual, "前置：同一秒、体力足够、有空格、点的是手动发射器");

    long sequence = tap.Sequence;
    int stamina = state.Stamina;
    foreach (var (play, cost, check) in new[] { (baseline, oldCost, "当前版本"), (changed, newCost, "候选版本"), (baseline, oldCost, "回退后的当前版本") })
    {
        var game = play.Restore(saved);
        var receipt = game.Execute(new MergeOperation(sequence++, tap.LogicalTime, (int)MergeCommandType.TapEmitter, tap.A, 0, 0, null), tap.LogicalTime, allowGm: false)!;
        saved = game.SaveState();
        var left = MergeGame.Restore(baseRules, saved).State.Stamina;
        Require(receipt.Rejection == 0 && stamina - left == cost, $"{check}：手动发射一次体力 {stamina} → {left}，应减少 {cost}（拒绝码 {receipt.Rejection}）");
        stamina = left;
    }
    Pass($"规则变更样本：手动发射依次减少 {oldCost}、{newCost}，回退后仍按 {oldCost}");
}

IEnumerable<(int, int, int, int, int)> Rows(Step step, bool tap) => step.Events
    .Where(item => !(tap && item.Kind == (int)MergeEventKind.ResourceChanged && item.Piece == (int)RewardType.Stamina))
    .Select(item => (item.Kind, item.Source, item.Target, item.Piece, item.Value));

int StaminaSpent(Step step) => -step.Events
    .Where(item => item.Kind == (int)MergeEventKind.ResourceChanged && item.Piece == (int)RewardType.Stamina).Sum(item => item.Value);

// 体力和体力恢复起点以外的全部业务状态。
string Business(MergeRules rules, string saved)
{
    var state = MergeGame.Restore(rules, Convert.FromBase64String(saved)).State;
    var fields = typeof(IMergeQuery).GetProperties().Where(field => field.Name is not (nameof(IMergeQuery.Stamina) or nameof(IMergeQuery.StaminaAnchor)))
        .ToDictionary(field => field.Name, field => field.GetValue(state));
    fields["Photos"] = state.Photos.Select(photo => (photo.Day, photo.Choice, Convert.ToBase64String(photo.Ink?.Copy() ?? [])).ToString()).ToArray();
    fields["Timers"] = Enumerable.Range(0, state.Cells.Count).Select(state.ChargeEndTime).ToArray();
    return JsonSerializer.Serialize(fields);
}

// 打包入口；日志只在失败时打印。
(int Code, string Output) Build(string name, long generation, string[] extra) => Start("pwsh",
[
    "-NoProfile", "-File", Path.Combine(repo, "Tools/BuildTools/Build-GameplayCandidate.ps1"), "-Release", name, "-Generation", $"{generation}",
    "-Channel", channel, "-Environment", environment, "-MinHostVersion", "1.0", "-Output", Path.Combine(work, name),
    "-KeyFile", privateKey, "-PublicKey", publicKey, "-AllowDirty", .. extra
]);

void Package(string name, long generation, string[] extra)
{
    var (code, output) = Build(name, generation, extra);
    Require(code == 0 && Directory.Exists(Path.Combine(work, name)) && File.Exists(Path.Combine(work, name + ".report.json")), $"打包 {name}（退出码 {code}）\n{output}");
    Console.WriteLine($"PASS 打包 {name}：\n{output.Trim()}");
}

void Refuses(string check, int expected, string name, long generation, string[] extra)
{
    var (code, output) = Build(name, generation, extra);
    Require(code == expected && !Directory.Exists(Path.Combine(work, name)) && !Directory.Exists(Path.Combine(work, name + ".staging")),
        $"打包入口：{check}应以 {expected} 退出且不留目录，实际 {code}\n{output}");
    Console.WriteLine($"  打包入口：{check} → 退出码 {code}");
}

string BuildVariant()
{
    var (code, output) = Start("dotnet", ["build", Path.Combine(repo, "GameServer/Server/Gameplay"), "-c", "Release", "-p:GameplayTestVariant=true", "--nologo", "-v", "quiet", "-clp:ErrorsOnly"]);
    var root = Path.Combine(repo, "GameServer/Server/Gameplay/bin/test-variant/net10.0");
    Require(code == 0 && File.Exists(Path.Combine(root, "Gameplay.dll")), $"构建测试变体\n{output}");
    return root;
}

string[] Check(string root) => ["--candidate", root, "--public-key", publicKey, "--channel", channel, "--environment", environment];

void Exits(string check, int expected, string[] arguments, string reason = "")
{
    var (code, output) = Start("dotnet", [headless, .. arguments]);
    Require(code == expected && output.Contains(reason), $"{check}应以 {expected} 退出并写明“{reason}”，实际 {code}\n{output}");
    Console.WriteLine($"  {check} → 退出码 {code}，{output.Trim().Split('\n')[^1].Trim()}");
}

(int, string) Start(string file, string[] arguments)
{
    var start = new ProcessStartInfo(file, arguments)
    {
        RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo,
        StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
    };
    using var process = Process.Start(start)!;
    var error = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return (process.ExitCode, output + error.Result);
}

string CopyOf(string source, string name)
{
    var target = Path.Combine(work, name);
    foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
    {
        var copy = Path.Combine(target, Path.GetRelativePath(source, file));
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(file, copy);
    }
    return target;
}

void CopyFiles(string source, string target, string pattern)
{
    Directory.CreateDirectory(target);
    foreach (var file in Directory.EnumerateFiles(source, pattern))
        File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
}

void Settings(string root, Action<GameConfig> change)
{
    var row = new TbGameConfig(ConfigSystem.CreateLoader(root)("tbgameconfig")).Data;
    change(row);
    File.WriteAllBytes(Path.Combine(root, "tbgameconfig.bytes"), LubanRowWriter.One(row, GameConfig.DeserializeGameConfig));
}

void Flip(string path)
{
    var bytes = File.ReadAllBytes(path);
    bytes[^1] ^= 1;
    File.WriteAllBytes(path, bytes);
}

// 改清单载荷后重新签名：签名有效、内容不对的候选。
void Resign(string root, Action<JObject> change, RSA? key = null)
{
    var path = Path.Combine(root, CandidateManifest.FileName);
    var data = PatchProtocol.OpenEnvelope(File.ReadAllBytes(path), signer.ToXmlString(false), PatchStage.Manifest);
    change(data);
    File.WriteAllBytes(path, Envelope(data, key ?? signer));
}

// 按目录里现有的文件重写文件表与合并摘要。
void Relist(string root, JObject data)
{
    var files = new[] { CandidateManifest.ModuleFolder, CandidateManifest.ConfigFolder }
        .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder)).Select(path => new CandidateFile(
            folder + "/" + Path.GetFileName(path), new FileInfo(path).Length, PatchProtocol.Sha256File(path)))).ToArray();
    data["files"] = new JArray(files.Select(file => new JObject { ["path"] = file.Path, ["length"] = file.Length, ["sha256"] = file.Sha256 }));
    data["rules"]!["digest"] = CandidateManifest.DigestOf(files, CandidateManifest.ModuleFolder);
    data["config"]!["digest"] = CandidateManifest.DigestOf(files, CandidateManifest.ConfigFolder);
}

byte[] Envelope(JObject data, RSA key)
{
    var payload = Encoding.UTF8.GetBytes(data.ToString());
    return Encoding.UTF8.GetBytes(new JObject
    {
        ["format"] = PatchProtocol.FORMAT, ["alg"] = PatchProtocol.ALGORITHM, ["key"] = PatchProtocol.KeyId(key.ToXmlString(false)),
        ["payload"] = Convert.ToBase64String(payload),
        ["signature"] = Convert.ToBase64String(key.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
    }.ToString());
}

void Rejects(string check, CandidateFailure expected, Action action)
{
    try
    {
        action();
    }
    catch (CandidateException error)
    {
        Require(error.Failure == expected, $"{check}应为 {expected}，实际 {error.Failure}：{error.Message}");
        Console.WriteLine($"  {check} → {error.Failure}（{(int)error.Failure}）{error.Message.ReplaceLineEndings(" ")}");
        return;
    }
    throw new InvalidOperationException($"{check}没有被拒绝");
}

static void Require(bool condition, string check)
{
    if (!condition)
        throw new InvalidOperationException($"FAIL {check}");
}

static void Pass(string check) => Console.WriteLine($"PASS {check}");

// 快测报告里本用例要读的部分。
sealed record Report(Input Input, Trace Trace, Trace? BaselineTrace);
sealed record Input(Operation[] Operations);
sealed record Operation(long Sequence, long LogicalTime, string Kind, int A);
sealed record Trace(Step[] Steps);
sealed record Step(int Rejection, MergeCommandEvent[] Events, string Saved);
