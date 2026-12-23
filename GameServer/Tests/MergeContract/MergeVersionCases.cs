using Fantasy;
using GameLogic;
using Hotfix;
using static MergeContractFixture;
using Verdict = GameLogic.EMergeVersionVerdict;

/// <summary>
/// 版本处置的双端配对（spec #291）：服务端 MergeVersionPolicy 按部署绑定和请求给出处置，经 Gate 的 MergeGate 转成 Outer，
/// 再由客户端同一份 MergeVersionCheck 读成裁决。新增处置或绑定时在这里补一行。
/// </summary>
static class MergeVersionCases
{
    private const string Play = "play-server";

    public static void Run()
    {
        Fields("双端协议版本", ("服务端", MergeVersionPolicy.ProtocolVersion, MergeVersionCheck.ProtocolVersion));
        Pass("服务端 MergeVersionPolicy 与客户端 MergeVersionCheck 的协议版本相等");
        BindingsToVerdicts();
        ActionsToVerdicts();
        BindingFormat();
    }

    // 绑定 × 请求 → 处置 → 客户端裁决。裁决分两列：编辑器资源模式，和须带目标发布号与代次的整版补丁包。
    private static void BindingsToVerdicts()
    {
        var unbound = Bind();
        var released = Bind((MergeVersionPolicy.TargetReleaseVariable, "release-b"), (MergeVersionPolicy.GenerationVariable, "3"));
        var hosted = Bind((MergeVersionPolicy.TargetReleaseVariable, "release-b"), (MergeVersionPolicy.GenerationVariable, "3"),
            (MergeVersionPolicy.MinHostVariable, "1.10.0"));
        const int protocol = MergeVersionPolicy.ProtocolVersion;
        var rows = new (string Check, MergeVersionPolicy.Binding Binding, G2Game_MergeRequest Request,
            MergeVersionAction Action, Verdict Editor, Verdict Patched)[]
        {
            ("未绑定，同版开局", unbound, Open(Play, "", protocol), MergeVersionAction.Continue, Verdict.Continue, Verdict.Unknown),
            ("未绑定，错版开局", unbound, Open("play-old", "", protocol), MergeVersionAction.UpdateRelogin, Verdict.UpdateRelogin, Verdict.Unknown),
            ("绑定发布，发布号不同的同版开局", released, Open(Play, "", protocol), MergeVersionAction.Continue, Verdict.Continue, Verdict.Continue),
            ("绑定发布，错版开局", released, Open("play-old", "", protocol), MergeVersionAction.UpdateRelogin, Verdict.UpdateRelogin, Verdict.UpdateRelogin),
            ("绑定发布，协议不合的开局", released, Open(Play, "", protocol + 1), MergeVersionAction.UpdateRelogin, Verdict.UpdateRelogin, Verdict.UpdateRelogin),
            ("绑定发布，错版批次", released, Batch("play-old"), MergeVersionAction.UpdateRelogin, Verdict.UpdateRelogin, Verdict.UpdateRelogin),
            ("绑定最低宿主，宿主正好满足", hosted, Open(Play, "1.10.0", protocol), MergeVersionAction.Continue, Verdict.Continue, Verdict.Continue),
            ("绑定最低宿主，宿主过旧（1.9 早于 1.10）", hosted, Open(Play, "1.9.0", protocol), MergeVersionAction.UpgradeHost, Verdict.UpgradeHost, Verdict.UpgradeHost),
            ("绑定最低宿主，未报宿主", hosted, Open(Play, "", protocol), MergeVersionAction.UpgradeHost, Verdict.UpgradeHost, Verdict.UpgradeHost),
            ("绑定最低宿主，宿主不是版本号", hosted, Open(Play, "dev", protocol), MergeVersionAction.UpgradeHost, Verdict.UpgradeHost, Verdict.UpgradeHost),
            ("绑定最低宿主，宿主过旧且错版：先换安装包", hosted, Open("play-old", "1.9.0", protocol + 1), MergeVersionAction.UpgradeHost, Verdict.UpgradeHost, Verdict.UpgradeHost),
            ("绑定最低宿主，同版批次不再查宿主与协议", hosted, Batch(Play), MergeVersionAction.Continue, Verdict.Continue, Verdict.Continue)
        };
        foreach (var row in rows)
        {
            var target = ToOuter(MergeVersionPolicy.Target(row.Binding, Play, row.Request));
            Fields($"版本配对：{row.Check}",
                ("处置", target.Action, row.Action), ("目标玩法版本", target.PlayVersion, Play),
                ("目标发布号", target.ReleaseId, row.Binding.TargetRelease), ("代次", target.Generation, row.Binding.Generation),
                ("最低宿主", target.MinHostVersion, row.Binding.MinHost?.ToString() ?? ""),
                ("编辑器裁决", MergeVersionCheck.Read(row.Request.PlayVersion, target, requireRelease: false), row.Editor),
                ("整版补丁包裁决", MergeVersionCheck.Read(row.Request.PlayVersion, target, requireRelease: true), row.Patched));
        }
        Pass($"绑定与请求 {rows.Length} 种组合：处置、目标字段和客户端裁决逐行一致");
    }

    // 协议里的每种处置客户端读成什么；SettleOldBranch 与 Reconnect 本版服务端还不发（B3）。
    private static void ActionsToVerdicts()
    {
        var verdicts = new Dictionary<MergeVersionAction, Verdict>
        {
            [MergeVersionAction.Unknown] = Verdict.Unknown,
            [MergeVersionAction.Continue] = Verdict.Continue,
            [MergeVersionAction.SettleOldBranch] = Verdict.Reconnect,
            [MergeVersionAction.UpdateRelogin] = Verdict.UpdateRelogin,
            [MergeVersionAction.UpgradeHost] = Verdict.UpgradeHost,
            [MergeVersionAction.Reconnect] = Verdict.Reconnect
        };
        foreach (var action in Enum.GetValues<MergeVersionAction>())
        {
            Fields($"处置 {action}", ("配对表里有这一行", verdicts.ContainsKey(action), true));
            var target = InnerMergeVersionTarget.Create();
            target.PlayVersion = Play;
            target.ReleaseId = "release-b";
            target.MinHostVersion = "1.2.0";
            target.Generation = 3;
            target.Action = (int)action;
            Fields($"处置 {action}", ("裁决", MergeVersionCheck.Read(Play, ToOuter(target), requireRelease: true), verdicts[action]));
        }
        Pass($"协议的 {verdicts.Count} 种处置都有对应的客户端裁决");
    }

    private static void BindingFormat()
    {
        Fields("绑定格式：全部合法", ("Problems", Bind((MergeVersionPolicy.GenerationVariable, "3"),
            (MergeVersionPolicy.MinHostVariable, "1.2.0"), (MergeVersionPolicy.SwitchDrillVariable, "5")).Problems.Count, 0));
        foreach (var (name, value) in new[]
        {
            (MergeVersionPolicy.GenerationVariable, "0"), (MergeVersionPolicy.GenerationVariable, ""),
            (MergeVersionPolicy.SwitchDrillVariable, "-1"), (MergeVersionPolicy.MinHostVariable, "latest")
        })
        {
            var problems = Bind((name, value)).Problems;
            Fields($"绑定格式：{name}={value}", ("Problems", problems.Count, 1), ("报出变量名", problems[0].Contains(name), true));
        }
        Pass("代次、演练代次和最低宿主格式不对时各报出变量名，全部合法时没有问题");
    }

    private static MergeVersionPolicy.Binding Bind(params (string Name, string Value)[] variables)
        => MergeVersionPolicy.Read(name => variables.Where(item => item.Name == name).Select(item => item.Value).FirstOrDefault());

    private static G2Game_MergeRequest Open(string play, string host, int protocol)
    {
        var request = G2Game_MergeRequest.Create();
        request.Open = true;
        request.PlayVersion = play;
        request.HostVersion = host;
        request.ProtocolVersion = protocol;
        return request;
    }

    // 批次请求不带宿主和协议。
    private static G2Game_MergeRequest Batch(string play)
    {
        var request = G2Game_MergeRequest.Create();
        request.PlayVersion = play;
        return request;
    }

    private static CSMergeVersionTarget ToOuter(InnerMergeVersionTarget target)
    {
        var result = G2Game_MergeResponse.Create();
        result.Target = target;
        var response = G2C_OpenMergeResponse.Create();
        MergeGate.Fill(response, result);
        return response.Target;
    }

    private static void Pass(string check) => Console.WriteLine($"PASS [版本配对] {check}");
}
