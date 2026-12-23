#nullable enable
using DGame.Patch;
using GameplayContract;
using Newtonsoft.Json.Linq;

namespace GameplayCandidate;

/// <summary>把构建好的模块目录和配置目录收成候选目录，算出待签名的清单载荷。</summary>
public static class CandidatePackager
{
    /// <summary>
    /// 复制模块与配置到 <paramref name="target"/>（必须还不存在），返回清单载荷；签名由调用方完成并写成 candidate.json。
    /// 规则版本、协议、执行诊断、最低契约和摘要都取自复制后的实际产物；<paramref name="facts"/> 只给发布事实：
    /// channel、environment、release、generation、commit、host.client.minVersion、protocol.outer 等。
    /// </summary>
    public static JObject Stage(string target, string moduleRoot, string configRoot, JObject facts)
    {
        if (Path.Exists(target))
            throw new CandidateException(CandidateFailure.Content, $"候选目录 {target} 已存在；候选不可变，换一个发布号重新打包");
        Copy(moduleRoot, Path.Combine(target, CandidateManifest.ModuleFolder), "*.dll", "*.pdb");
        Copy(configRoot, Path.Combine(target, CandidateManifest.ConfigFolder), "*.bytes");

        var modules = Path.Combine(target, CandidateManifest.ModuleFolder);
        var contract = Candidate.RequiredContract(modules);
        IMergePlay play;
        try
        {
            play = MergePlayLoader.Load(modules, Path.Combine(target, CandidateManifest.ConfigFolder));
        }
        catch (InvalidOperationException error)
        {
            throw new CandidateException(CandidateFailure.Load, error.Message);
        }

        var files = Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories)
            .Select(path => new CandidateFile(Path.GetRelativePath(target, path).Replace('\\', '/'), new FileInfo(path).Length, PatchProtocol.Sha256File(path)))
            .OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
        var payload = (JObject)facts.DeepClone();
        payload["kind"] = CandidateManifest.Kind;
        Section("host", "server")["contract"] = contract.ToString();
        Section("protocol")["version"] = play.ProtocolVersion;
        var rules = Section("rules");
        rules["playVersion"] = play.PlayVersion;
        rules["diagnostic"] = play.Diagnostic;
        rules["digest"] = CandidateManifest.DigestOf(files, CandidateManifest.ModuleFolder);
        Section("config")["digest"] = CandidateManifest.DigestOf(files, CandidateManifest.ConfigFolder);
        payload["files"] = new JArray(files.Select(file => new JObject { ["path"] = file.Path, ["length"] = file.Length, ["sha256"] = file.Sha256 }));
        MergePlayLoader.Unload(play);
        return payload;

        JObject Section(params string[] path)
        {
            var node = payload;
            foreach (var name in path)
                node = node[name] as JObject ?? (JObject)(node[name] = new JObject());
            return node;
        }
    }

    private static void Copy(string source, string target, params string[] patterns)
    {
        Directory.CreateDirectory(target);
        foreach (var path in patterns.SelectMany(pattern => Directory.EnumerateFiles(source, pattern)))
            File.Copy(path, Path.Combine(target, Path.GetFileName(path)));
    }
}
