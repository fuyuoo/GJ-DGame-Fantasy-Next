#nullable enable
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DGame.Patch;
using GameplayContract;
using Newtonsoft.Json.Linq;

namespace GameplayCandidate;

/// <summary>
/// 一份通过准入的候选目录：candidate.json、gameplay/（玩法模块）、config/（服务端 Binary 配置），写好后不再改动。
/// <see cref="Verify"/> 只读文件和元数据，全部通过才交出实例；<see cref="Load"/> 才执行候选代码。
/// 不通过一律抛 <see cref="CandidateException"/>，不影响已装载的版本。
/// </summary>
public sealed class Candidate
{
    public string Root { get; }
    public CandidateManifest Manifest { get; }
    /// <summary>candidate.json 的摘要，也是这份候选的身份。</summary>
    public string ManifestSha256 { get; }

    public string ConfigRoot => Path.Combine(Root, CandidateManifest.ConfigFolder);
    private string ModuleRoot => Path.Combine(Root, CandidateManifest.ModuleFolder);

    private Candidate(string root, CandidateManifest manifest, string manifestSha256)
    {
        Root = root;
        Manifest = manifest;
        ManifestSha256 = manifestSha256;
    }

    /// <summary>依次核对签名与归属、代次、宿主与协议、逐文件摘要、程序集依赖。</summary>
    public static Candidate Verify(string root, CandidateScope scope)
    {
        root = Path.GetFullPath(root);
        var manifestPath = Path.Combine(root, CandidateManifest.FileName);
        if (!File.Exists(manifestPath))
            throw new CandidateException(CandidateFailure.Content, $"候选目录 {root} 缺 {CandidateManifest.FileName}");
        var envelope = File.ReadAllBytes(manifestPath);
        var manifest = CandidateManifest.Read(envelope, scope);
        if (manifest.Generation < scope.KnownGeneration)
            throw new CandidateException(CandidateFailure.Stale, $"过期投放：候选代次 {manifest.Generation}，已知最高代次 {scope.KnownGeneration}");
        if (!Accepts(manifest.MinContract))
            throw new CandidateException(CandidateFailure.Host, $"候选要求宿主契约 {manifest.MinContract}，本宿主为 {GameplayHost.Contract}");
        if (manifest.ProtocolVersion != GameplayHost.ProtocolVersion)
            throw new CandidateException(CandidateFailure.Host, $"候选的二合协议为 {manifest.ProtocolVersion}，本宿主为 {GameplayHost.ProtocolVersion}");

        CheckFiles(root, manifest);
        var candidate = new Candidate(root, manifest, PatchProtocol.Sha256Hex(envelope));
        var contract = RequiredContract(candidate.ModuleRoot);
        if (contract != manifest.MinContract)
            throw new CandidateException(CandidateFailure.Dependency, $"模块引用的宿主契约为 {contract}，清单写的是 {manifest.MinContract}");
        return candidate;
    }

    /// <summary>装载并核对实际执行的版本：装进来的程序集、配置、PlayVersion、协议和执行诊断都要与清单一致。</summary>
    public IMergePlay Load()
    {
        IMergePlay play;
        try
        {
            play = MergePlayLoader.Load(ModuleRoot, ConfigRoot);
        }
        catch (InvalidOperationException error)
        {
            throw new CandidateException(CandidateFailure.Load, error.Message);
        }

        try
        {
            // 校验到装载之间目录被改动时，这里会发现：程序集比对装载时读到的字节，配置重算一遍。
            foreach (var module in MergePlayLoader.Loaded(play))
            {
                var path = $"{CandidateManifest.ModuleFolder}/{module.File}";
                if (Manifest.Files.FirstOrDefault(file => file.Path == path)?.Sha256 != module.Sha256)
                    throw new CandidateException(CandidateFailure.Version, $"实际装载的 {path} 与清单不符");
            }
            CheckFiles(Root, Manifest);
            Same("PlayVersion", play.PlayVersion, Manifest.PlayVersion);
            Same("二合协议", play.ProtocolVersion.ToString(), Manifest.ProtocolVersion.ToString());
            Same("执行诊断", play.Diagnostic, Manifest.Diagnostic);
            return play;
        }
        catch
        {
            MergePlayLoader.Unload(play);
            throw;
        }

        static void Same(string name, string actual, string expected)
        {
            if (actual != expected)
                throw new CandidateException(CandidateFailure.Version, $"实际执行的{name}为 {actual}，清单写的是 {expected}");
        }
    }

    /// <summary>
    /// 与 B2 客户端补丁的签名清单 release.json 核对：同渠道环境、同 PlayVersion、同 Outer 协议，安装包不低于最低宿主。
    /// 发布号和提交可以不同：同 PlayVersion、同协议的不同发布互相兼容（MergeVersionPolicy）。返回客户端发布号。
    /// </summary>
    public string MatchClient(byte[] release, string publicKeyXml)
        => MatchClient(release, publicKeyXml, Manifest.Channel, Manifest.Environment, Manifest.PlayVersion, Manifest.OuterProtocol, Manifest.MinClientHost);

    /// <summary>同上，服务端一侧的事实由调用方给出：撤回到随程序的玩法时没有候选清单。<paramref name="minHost"/> 为空时不查安装包。</summary>
    public static string MatchClient(byte[] release, string publicKeyXml, string? channel, string? environment, string playVersion,
        string outerProtocol, Version? minHost)
    {
        JObject data;
        try
        {
            data = PatchProtocol.OpenEnvelope(release, publicKeyXml, PatchStage.Manifest);
        }
        catch (PatchException error)
        {
            throw new CandidateException(CandidateFailure.Source, $"客户端清单{error.Message}");
        }

        string? Field(string path) => data.SelectToken(path) is { Type: JTokenType.String } token ? (string?)token : null;
        if (Field("kind") != "release" || Field("channel") != channel || Field("environment") != environment)
        {
            throw new CandidateException(CandidateFailure.Source,
                $"客户端清单为 {Field("kind")} {Field("channel")}/{Field("environment")}，服务端为 {channel}/{environment}");
        }
        if (Field("rules.playVersion") != playVersion)
            throw new CandidateException(CandidateFailure.Version, $"客户端规则为 {Field("rules.playVersion")}，服务端为 {playVersion}");
        if (Field("protocol.outer") != outerProtocol)
            throw new CandidateException(CandidateFailure.Host, $"客户端 Outer 协议为 {Field("protocol.outer")}，服务端为 {outerProtocol}");
        if (minHost != null && (!Version.TryParse(Field("host.client.bundleVersion"), out var host) || host < minHost))
            throw new CandidateException(CandidateFailure.Host, $"客户端宿主为 {Field("host.client.bundleVersion")}，服务端要求至少 {minHost}");
        return Field("release") ?? string.Empty;
    }

    private static bool Accepts(Version contract) => contract.Major == GameplayHost.Contract.Major && contract <= GameplayHost.Contract;

    private static void CheckFiles(string root, CandidateManifest manifest)
    {
        CandidateException Bad(string message) => new(CandidateFailure.Content, message);
        var listed = manifest.Files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(root, entry.FullName).Replace('\\', '/');
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw Bad($"候选目录里不许有链接：{path}");
            if (entry is FileInfo && path != CandidateManifest.FileName && !listed.Contains(path))
                throw Bad($"清单外的文件：{path}");
        }
        foreach (var file in manifest.Files)
        {
            var info = new FileInfo(Path.Combine(root, file.Path));
            if (!info.Exists)
                throw Bad($"缺文件：{file.Path}");
            if (info.Length != file.Length || PatchProtocol.Sha256File(info.FullName) != file.Sha256)
                throw Bad($"长度或摘要与清单不符：{file.Path}");
        }
        if (CandidateManifest.DigestOf(manifest.Files, CandidateManifest.ModuleFolder) != manifest.RulesDigest ||
            CandidateManifest.DigestOf(manifest.Files, CandidateManifest.ConfigFolder) != manifest.ConfigDigest)
            throw Bad("规则或配置的合并摘要与文件表不符");
    }

    /// <summary>
    /// 只读元数据核对模块目录的依赖，不执行其中的代码，返回模块引用的宿主契约版本。
    /// 规则与 MergePlayLoader 相同：契约和运行库取宿主的，其余必须在目录里且版本一致。
    /// </summary>
    internal static Version RequiredContract(string moduleRoot)
    {
        CandidateException Bad(string message) => new(CandidateFailure.Dependency, message);
        var contractName = typeof(IMergePlay).Assembly.GetName().Name!;
        var versions = new Dictionary<string, Version>(StringComparer.Ordinal);
        var references = new List<(string Owner, string Name, Version Version)>();
        foreach (var path in Directory.EnumerateFiles(moduleRoot, "*.dll").Order(StringComparer.Ordinal))
        {
            var file = Path.GetFileName(path);
            try
            {
                using var image = new PEReader(new MemoryStream(File.ReadAllBytes(path)));
                var metadata = image.GetMetadataReader();
                var definition = metadata.GetAssemblyDefinition();
                var name = metadata.GetString(definition.Name);
                if (name + ".dll" != file)
                    throw Bad($"{file} 里的程序集是 {name}");
                versions.Add(name, definition.Version);
                foreach (var handle in metadata.AssemblyReferences)
                {
                    var reference = metadata.GetAssemblyReference(handle);
                    references.Add((file, metadata.GetString(reference.Name), reference.Version));
                }
            }
            catch (Exception error) when (error is BadImageFormatException or InvalidOperationException)
            {
                throw Bad($"{file} 不是可读的程序集：{error.Message}");
            }
        }

        if (versions.ContainsKey(contractName))
            throw Bad($"模块目录自带了宿主契约 {contractName}.dll");
        Version? contract = null;
        foreach (var (owner, name, version) in references)
        {
            if (name == contractName)
                contract = contract == null || version > contract ? version : contract;
            else if (MergePlayLoader.FromRuntime(name))
            {
                if (name == "System.Runtime" && version.Major > Environment.Version.Major)
                    throw Bad($"{owner} 需要 .NET {version.Major}，本宿主为 {Environment.Version.Major}");
            }
            else if (!versions.TryGetValue(name, out var present) || present != version)
                throw Bad($"{owner} 依赖 {name} {version}，模块目录里{(present == null ? "没有" : $"是 {present}")}");
        }
        return contract ?? throw Bad("模块没有引用宿主契约");
    }
}
