using DGame.Tests;

/// <summary>GameLogic 源码里没有新增写给玩家的中文常量。扫描规则自己的用例在 Editor 测试 PlayerTextTests。</summary>
internal static class PlayerTextCases
{
    private const string SOURCE_ROOT = "GameUnity/Assets/Scripts/HotFix/GameLogic/";
    private const string BASELINE_PATH = "GameUnity/Assets/Editor/Tests/PlayerTextBaseline.txt";

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(PlayerTextIsNotHardCodedInGameLogic), PlayerTextIsNotHardCodedInGameLogic)
    ];

    // 基线每行“相对路径:文案”，同一文案出现几次就写几行；只许减少，不许新增。
    private static void PlayerTextIsNotHardCodedInGameLogic()
    {
        string repo = Path.Combine(AppContext.BaseDirectory, "../../../../");
        string root = Path.Combine(repo, SOURCE_ROOT);
        var baseline = File.ReadAllLines(Path.Combine(repo, BASELINE_PATH)).Where(line => line.Length > 0 && line[0] != '#').ToList();
        var added = new List<string>();
        int scanned = 0;
        foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "Editor" or "Gen"))
                continue;
            scanned++;
            foreach (var (line, text) in PlayerTextScanner.Find(File.ReadAllText(path)))
            {
                if (!baseline.Remove(relative + ":" + text.Replace("\r", "").Replace("\n", "\\n")))
                    added.Add($"{SOURCE_ROOT}{relative}:{line}: {text}");
            }
        }
        Check.True(scanned > 0, "没有扫描到 GameLogic 源码");
        Check.True(added.Count == 0, "新增玩家文案请走多语言表（TextDefine / 文本配置 ID），不要写中文常量：\n" + string.Join("\n", added));
        Check.True(baseline.Count == 0, $"这些文案已不在源码中，请从 {BASELINE_PATH} 删除对应行：\n" + string.Join("\n", baseline));
    }
}
