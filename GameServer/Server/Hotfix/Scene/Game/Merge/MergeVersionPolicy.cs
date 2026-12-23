using Fantasy;
using GameplayCandidate;
using GameplayContract;

namespace Hotfix;

/// <summary>
/// 二合版本协商：按客户端报告的实际装载版本和服务端执行版本的发布目标给出处置（spec #291）。
/// 发布号、代次和最低宿主是部署事实，随补丁入口变化，所以不进 Luban（配置本身属于某个发布）：
/// 随程序的玩法取部署绑定，激活的候选取它的签名清单（GameplayRouteComponentSystem）。
/// 同 PlayVersion、同协议的不同发布号互相兼容，继续当前分支；规则或协议不同要更新重登，宿主过旧要换安装包。
/// </summary>
public static class MergeVersionPolicy
{
    /// <summary>二合外网协议版本，与玩法模块编译同一个常量。</summary>
    public const int ProtocolVersion = GameplayHost.ProtocolVersion;
    /// <summary>
    /// 目标发布号（补丁入口当前指向的发布）。未绑定时为空：整版补丁包按目标未知暂停新开局，编辑器开发客户端照常继续。
    /// 邀请部署由 Preview-Invite 强制绑定它和代次、最低宿主。
    /// </summary>
    public const string TargetReleaseVariable = "DGAME_TARGET_RELEASE";
    /// <summary>目标发布代次，正整数；未绑定为 0。</summary>
    public const string GenerationVariable = "DGAME_RELEASE_GENERATION";
    /// <summary>最低宿主（安装包）版本，形如 1.2.3；未绑定时不检查宿主。</summary>
    public const string MinHostVariable = "DGAME_MIN_HOST_VERSION";
    /// <summary>
    /// B2 隔离往返演练：绑定一个正整数代次后，每次开局成功都经 Gate 推送一条同版切换通知，结清回执只答 NotYet。
    /// 只在隔离夹具里绑定；实际切换通知归 B3（#301）。
    /// </summary>
    public const string SwitchDrillVariable = "DGAME_MERGE_SWITCH_DRILL";

    private static readonly Lazy<Binding> s_binding = new(() => Read(Environment.GetEnvironmentVariable));

    /// <summary>一份部署绑定。</summary>
    /// <param name="SwitchDrill">演练切换通知的代次；未绑定为 0，不发通知。</param>
    /// <param name="Problems">绑定的格式问题，供启动就绪检查报出；为空才可就绪。</param>
    public sealed record Binding(string TargetRelease, long Generation, Version? MinHost, long SwitchDrill, IReadOnlyList<string> Problems);

    /// <summary>本进程的部署绑定，取自环境变量，首次使用时读一次。</summary>
    public static Binding Deployed => s_binding.Value;

    /// <summary>本次请求的目标与处置，发布号、代次和最低宿主都取实际执行的这一版。</summary>
    public static InnerMergeVersionTarget Target(GameplayVersion executing, G2Game_MergeRequest request)
        => Target(Deployed with { TargetRelease = executing.Target.Release, Generation = executing.Generation, MinHost = executing.MinHost },
            executing.PlayVersion, request);

    /// <summary>
    /// 本次请求的目标与处置。开局另查宿主和协议；批次只比较玩法版本（开局时已协商过宿主与协议）。
    /// </summary>
    public static InnerMergeVersionTarget Target(Binding binding, string playVersion, G2Game_MergeRequest request)
    {
        var target = InnerMergeVersionTarget.Create();
        target.PlayVersion = playVersion;
        target.ReleaseId = binding.TargetRelease;
        target.MinHostVersion = binding.MinHost?.ToString() ?? string.Empty;
        target.Generation = binding.Generation;
        target.Action = (int)Decide(binding, playVersion, request);
        return target;
    }

    private static MergeVersionAction Decide(Binding binding, string playVersion, G2Game_MergeRequest request)
    {
        if (request.Open && binding.MinHost != null &&
            (!Version.TryParse(request.HostVersion, out var host) || host < binding.MinHost))
            return MergeVersionAction.UpgradeHost;
        if ((request.Open && request.ProtocolVersion != ProtocolVersion) || request.PlayVersion != playVersion)
            return MergeVersionAction.UpdateRelogin;
        return MergeVersionAction.Continue;
    }

    /// <summary>按变量名取值读出绑定；没有设置的变量由 <paramref name="read"/> 返回 null。</summary>
    public static Binding Read(Func<string, string?> read)
    {
        var problems = new List<string>();
        long Positive(string name)
        {
            var text = read(name);
            if (text == null)
                return 0;
            if (long.TryParse(text, out var value) && value > 0)
                return value;
            problems.Add($"{name} 不是正整数");
            return 0;
        }

        Version? minHost = null;
        if (read(MinHostVariable) is { } host && !Version.TryParse(host, out minHost))
            problems.Add($"{MinHostVariable} 不是版本号（形如 1.2.3）");
        return new Binding(read(TargetReleaseVariable) ?? string.Empty, Positive(GenerationVariable), minHost,
            Positive(SwitchDrillVariable), problems);
    }
}
