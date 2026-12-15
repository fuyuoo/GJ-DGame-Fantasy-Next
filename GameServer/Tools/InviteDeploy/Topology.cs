using System.Text.Json;

/// <summary>部署 Fantasy.jsonc 里的 Scene：入口端口取 Authentication 的 outer，区服取 Gate。</summary>
sealed record Topology(IReadOnlyList<(int Id, string Type, int OuterPort)> Scenes)
{
    public static Topology Read(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"部署配置不存在：{path}", path);
        using var document = JsonDocument.Parse(File.ReadAllText(path),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var scenes = document.RootElement.GetProperty("machines").EnumerateArray()
            .SelectMany(machine => machine.GetProperty("processes").EnumerateArray())
            .SelectMany(process => process.GetProperty("scenes").EnumerateArray())
            .Select(scene => (scene.GetProperty("id").GetInt32(), scene.GetProperty("type").GetString()!,
                scene.TryGetProperty("outer", out var outer) ? outer.GetProperty("port").GetInt32() : 0))
            .ToList();
        return new Topology(scenes);
    }

    /// <summary>对外的 Authentication 端口；拓扑须恰好有一个。</summary>
    public int AuthenticationPort
    {
        get
        {
            var auth = Scenes.Where(scene => scene is { Type: "Authentication", OuterPort: > 0 }).ToList();
            return auth.Count == 1
                ? auth[0].OuterPort
                : throw new InvalidOperationException($"部署拓扑应有 1 个对外 Authentication，实际 {auth.Count} 个");
        }
    }

    /// <summary>Gate Scene 的 id 与对外端口。</summary>
    public IReadOnlyDictionary<int, int> Gates => Scenes.Where(scene => scene.Type == "Gate").ToDictionary(scene => scene.Id, scene => scene.OuterPort);
}
