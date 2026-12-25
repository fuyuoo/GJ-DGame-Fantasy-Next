#nullable enable
using System.Security.Cryptography;
using System.Text;
using DGame.Patch;
using Newtonsoft.Json.Linq;

namespace GameplayCandidate;

/// <summary>候选被拒绝的原因。取值就是命令行退出码（GameHeadless --candidate、InviteDeploy candidate），改动时同步 GameHeadless/README.md。</summary>
public enum CandidateFailure
{
    /// <summary>内容不完整或被改：缺清单、缺文件、多文件、长度或摘要不符、清单字段不合法。</summary>
    Content = 10,
    /// <summary>来源不可信：验签失败、不是服务端候选、错渠道或错环境。</summary>
    Source = 11,
    /// <summary>过期投放：代次低于已知的最高代次。</summary>
    Stale = 12,
    /// <summary>宿主或协议要求不符。</summary>
    Host = 13,
    /// <summary>程序集依赖不符：缺依赖、版本对不上或引用了模块外的程序集。</summary>
    Dependency = 14,
    /// <summary>装载或装配异常，含坏表。</summary>
    Load = 15,
    /// <summary>实际装载的 PlayVersion、执行诊断或文件与清单不符，或与客户端清单的规则不符。</summary>
    Version = 16,
    /// <summary>不能恢复当前存档，或当前版本不能恢复候选产生的存档。</summary>
    Restore = 17,
    /// <summary>回放报告不属于这份候选或基线。</summary>
    Report = 18
}

public sealed class CandidateException(CandidateFailure failure, string message) : Exception(message)
{
    public CandidateFailure Failure { get; } = failure;
}

/// <summary>接收方的准入范围。渠道和环境留空时不核对。</summary>
public sealed record CandidateScope(string PublicKeyXml, string? Channel = null, string? Environment = null, long KnownGeneration = 0);

public sealed record CandidateFile(string Path, long Length, string Sha256);

/// <summary>
/// 候选清单 candidate.json：补丁同款签名信封，载荷 kind 为 candidate。
/// channel、environment、release、commit、protocol、rules、config、files 与客户端补丁清单（AndroidPatch.Common.ps1）同名同义；
/// generation 同补丁入口的发布代次。
/// </summary>
public sealed record CandidateManifest
{
    public const string FileName = "candidate.json";
    public const string Kind = "candidate";
    /// <summary>玩法模块程序集所在的子目录。</summary>
    public const string ModuleFolder = "gameplay";
    /// <summary>服务端 Binary 配置所在的子目录。</summary>
    public const string ConfigFolder = "config";

    public required string Channel { get; init; }
    public required string Environment { get; init; }
    public required string Release { get; init; }
    public required long Generation { get; init; }
    /// <summary>来源提交。</summary>
    public required string Commit { get; init; }
    /// <summary>host.client.minVersion：最低客户端宿主（安装包）版本，切到本候选后作为目标的 MinHostVersion。</summary>
    public required Version MinClientHost { get; init; }
    /// <summary>host.server.contract：最低服务端宿主契约版本，见 GameplayHost.Contract。</summary>
    public required Version MinContract { get; init; }
    /// <summary>protocol.version：二合外网协议版本。</summary>
    public required int ProtocolVersion { get; init; }
    /// <summary>protocol.outer：Outer 协议目录的 git 树，与客户端清单同一算法。</summary>
    public required string OuterProtocol { get; init; }
    public required string PlayVersion { get; init; }
    /// <summary>rules.diagnostic：模块的执行诊断。</summary>
    public required string Diagnostic { get; init; }
    /// <summary>rules.digest：模块目录全部文件的合并摘要。</summary>
    public required string RulesDigest { get; init; }
    /// <summary>config.digest：配置目录全部文件的合并摘要。</summary>
    public required string ConfigDigest { get; init; }
    public required IReadOnlyList<CandidateFile> Files { get; init; }

    /// <summary>一个子目录的合并摘要：逐行“路径 摘要”按路径排序后取 SHA-256。</summary>
    public static string DigestOf(IEnumerable<CandidateFile> files, string folder) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files
            .Where(file => file.Path.StartsWith(folder + "/", StringComparison.Ordinal))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => $"{file.Path} {file.Sha256}")))));

    /// <summary>验签并读出字段；只看清单本身，不看目录里的文件。</summary>
    public static CandidateManifest Read(byte[] envelope, CandidateScope scope)
    {
        JObject data;
        try
        {
            data = PatchProtocol.OpenEnvelope(envelope, scope.PublicKeyXml, PatchStage.Manifest);
        }
        catch (PatchException error)
        {
            throw new CandidateException(CandidateFailure.Source, error.Message);
        }

        if (Text(data, "kind") is var kind && kind != Kind)
            throw new CandidateException(CandidateFailure.Source, $"不是服务端候选清单：{kind}");
        var manifest = new CandidateManifest
        {
            Channel = Text(data, "channel"),
            Environment = Text(data, "environment"),
            Release = Text(data, "release"),
            Generation = Number(data, "generation"),
            Commit = Text(data, "commit"),
            MinClientHost = HostVersion(data, "host.client.minVersion"),
            MinContract = HostVersion(data, "host.server.contract"),
            ProtocolVersion = (int)Math.Min(int.MaxValue, Number(data, "protocol.version")),
            OuterProtocol = Text(data, "protocol.outer"),
            PlayVersion = Text(data, "rules.playVersion"),
            Diagnostic = Text(data, "rules.diagnostic"),
            RulesDigest = Text(data, "rules.digest"),
            ConfigDigest = Text(data, "config.digest"),
            Files = ReadFiles(data)
        };
        if (scope.Channel != null && manifest.Channel != scope.Channel || scope.Environment != null && manifest.Environment != scope.Environment)
        {
            throw new CandidateException(CandidateFailure.Source,
                $"错渠道或环境：候选为 {manifest.Channel}/{manifest.Environment}，接收方为 {scope.Channel ?? "任意"}/{scope.Environment ?? "任意"}");
        }
        return manifest;
    }

    private static List<CandidateFile> ReadFiles(JObject data)
    {
        var files = new List<CandidateFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in data["files"] as JArray ?? [])
        {
            var path = token.Value<string>("path") ?? string.Empty;
            var sha256 = token.Value<string>("sha256") ?? string.Empty;
            var length = token.Value<long?>("length") ?? -1;
            if (path.Split('/') is not [ModuleFolder or ConfigFolder, var name] || !PatchProtocol.IsSafeName(name) ||
                length < 0 || sha256.Length != 64 || !seen.Add(path))
                throw new CandidateException(CandidateFailure.Content, $"清单文件项不合法：{path}");
            files.Add(new CandidateFile(path, length, sha256));
        }
        return files;
    }

    private static string Text(JObject data, string path) =>
        data.SelectToken(path) is { Type: JTokenType.String } token && (string?)token is { Length: > 0 } text ? text : throw Missing(path);

    private static long Number(JObject data, string path) =>
        data.SelectToken(path) is { Type: JTokenType.Integer } token && (long)token is > 0 and var value ? value : throw Missing(path);

    private static Version HostVersion(JObject data, string path) => Version.TryParse(Text(data, path), out var version) ? version : throw Missing(path);

    private static CandidateException Missing(string path) => new(CandidateFailure.Content, $"清单缺 {path} 或取值不合法");
}
