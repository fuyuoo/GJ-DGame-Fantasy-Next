using System.Text.Json;
using System.Text.RegularExpressions;
using GameLogic;
using GameProto;
using Luban;

/// <summary>
/// 整版热更的提示与内测演练文本（spec #291「兼容内容成套」）：状态文本和甲、乙两组演练内容都在本批两端导出里，
/// 两组分别读出、互不串用；缺键、参数数与代码期望不符、缺语言都报出源表、行 ID 和字段。只核对结构，不锁定措辞。
/// </summary>
internal static class PatchTextCases
{
    private const string SOURCE = "GameConfig/Datas/二合/界面文本表.xlsx";
    private const int FIRST_ID = 51000430;
    private const int LAST_ID = 51000459;
    private static readonly string[] Languages = ["中国", "欧美"];

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(PatchTextsAreExportedOnBothSides), PatchTextsAreExportedOnBothSides),
        (nameof(PatchTextDrillBuildsReadSeparately), PatchTextDrillBuildsReadSeparately),
        (nameof(PatchTextCheckLocatesMissingKeysAndMismatches), PatchTextCheckLocatesMissingKeysAndMismatches)
    ];

    private sealed record Row(int ArgNum, string[] Content);

    private static string Repo(string path) => Path.Combine(AppContext.BaseDirectory, "../../../..", path);

    private static Dictionary<int, Row> FromBinary(string path) =>
        new TbTextConfig(new ByteBuf(File.ReadAllBytes(Repo(path)))).dataList.ToDictionary(row => row.ID, row => new Row(row.ArgNum, row.Content));

    private static Dictionary<int, Row> FromJson(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Repo(path)));
        return document.RootElement.EnumerateArray().ToDictionary(item => item.GetProperty("ID").GetInt32(), item =>
            new Row(item.GetProperty("ArgNum").GetInt32(), item.GetProperty("Content").EnumerateArray().Select(text => text.GetString() ?? "").ToArray()));
    }

    /// <summary>代码期望的全部文本行和各自的参数数。</summary>
    private static Dictionary<int, int> Expected()
    {
        var expected = PatchTexts.Status.ToDictionary(id => id, _ => 0);
        expected[PatchTexts.RECONNECT_KEPT] = 1;
        foreach (var drill in new[] { PatchTexts.BuildA, PatchTexts.BuildB })
        {
            expected.Add(drill.Title, 0);
            foreach (int page in drill.Pages)
                expected.Add(page, 0);
            if (drill.StepCounter != 0)
                expected.Add(drill.StepCounter, 2);
            if (drill.Next != 0)
                expected.Add(drill.Next, 0);
        }
        return expected;
    }

    /// <summary>逐行核对，返回定位到源表、行 ID 和字段的错误；全对时为空。</summary>
    private static List<string> Problems(IReadOnlyDictionary<int, Row> rows, IReadOnlyDictionary<int, int> expected, string export)
    {
        var problems = new List<string>();
        foreach (var (id, argNum) in expected.OrderBy(pair => pair.Key))
        {
            string where = $"{SOURCE} ID {id}（{export}）";
            if (id < FIRST_ID || id > LAST_ID)
                problems.Add($"{where} 字段 ID：超出本线区段 {FIRST_ID}–{LAST_ID}");
            if (!rows.TryGetValue(id, out var row))
            {
                problems.Add($"{where}：缺行");
                continue;
            }
            if (row.ArgNum != argNum)
                problems.Add($"{where} 字段 ArgNum：代码期望 {argNum}，表里 {row.ArgNum}");
            for (int i = 0; i < Languages.Length; i++)
            {
                string text = i < row.Content.Length ? row.Content[i] : "";
                if (string.IsNullOrWhiteSpace(text))
                {
                    problems.Add($"{where} 字段 Content[{i}]（{Languages[i]}）：为空");
                    continue;
                }
                int placeholders = Regex.Matches(text, @"\{(\d+)").Select(match => int.Parse(match.Groups[1].Value) + 1).DefaultIfEmpty(0).Max();
                if (placeholders != row.ArgNum)
                    problems.Add($"{where} 字段 Content[{i}]（{Languages[i]}）：占位 {placeholders} 个，ArgNum {row.ArgNum}");
            }
        }
        return problems;
    }

    /// <summary>客户端 Binary、服务端 Binary 与客户端 JSON 同批导出，全部文本行齐全；两端 Binary 逐字节相同。</summary>
    private static void PatchTextsAreExportedOnBothSides()
    {
        const string client = "GameUnity/Assets/BundleAssets/Configs/Binary/tbtextconfig.bytes";
        const string server = "GameServer/Configs/Binary/tbtextconfig.bytes";
        var expected = Expected();
        var problems = Problems(FromBinary(client), expected, "客户端 Binary")
            .Concat(Problems(FromBinary(server), expected, "服务端 Binary"))
            .Concat(Problems(FromJson("GameUnity/Configs/Json/tbtextconfig.json"), expected, "客户端 JSON"))
            .Concat(Problems(FromJson("GameServer/Configs/Json/tbtextconfig.json"), expected, "服务端 JSON"))
            .ToList();
        Check.True(problems.Count == 0, string.Join("\n", problems));
        Check.True(File.ReadAllBytes(Repo(client)).SequenceEqual(File.ReadAllBytes(Repo(server))), "两端 Binary 同批导出");
    }

    /// <summary>甲版一次展开、乙版分步：两组不共用行，读出的标题和正文互不相同。</summary>
    private static void PatchTextDrillBuildsReadSeparately()
    {
        var rows = FromBinary("GameUnity/Assets/BundleAssets/Configs/Binary/tbtextconfig.bytes");
        var a = PatchTexts.BuildA;
        var b = PatchTexts.BuildB;
        Check.Equal(1, a.Pages.Length, "甲版一次展开");
        Check.Equal(0, a.StepCounter + a.Next, "甲版没有步骤计数和下一步");
        Check.True(b.Pages.Length > 1 && b.StepCounter != 0 && b.Next != 0, "乙版分步显示");

        int[] Ids(NoticeDrill drill) => drill.Pages.Append(drill.Title).Append(drill.StepCounter).Append(drill.Next).Where(id => id != 0).ToArray();
        Check.True(!Ids(a).Intersect(Ids(b)).Any(), "两组不共用文本行");
        foreach (int language in new[] { 0, 1 })
        {
            string Read(NoticeDrill drill) => string.Join("\n", drill.Pages.Prepend(drill.Title).Select(id => rows[id].Content[language]));
            Check.True(Read(a) != Read(b), $"{Languages[language]}：甲乙两版内容可辨认");
        }
    }

    /// <summary>受控坏行：缺行、参数数不符、缺语言、占位与 ArgNum 不符、超出区段都报出行 ID 和字段。</summary>
    private static void PatchTextCheckLocatesMissingKeysAndMismatches()
    {
        var expected = new Dictionary<int, int> { [51000430] = 0, [51000431] = 1, [51000432] = 0, [51000433] = 0, [51000460] = 0 };
        var rows = new Dictionary<int, Row>
        {
            [51000431] = new(0, ["{0} 项", "{0} items"]),
            [51000432] = new(0, ["只有中文"]),
            [51000433] = new(0, ["第 {0} 步", "Step"]),
            [51000460] = new(0, ["越界", "Out of range"])
        };
        var problems = Problems(rows, expected, "受控");
        Check.Sequence(
        [
            $"{SOURCE} ID 51000430（受控）：缺行",
            $"{SOURCE} ID 51000431（受控） 字段 ArgNum：代码期望 1，表里 0",
            $"{SOURCE} ID 51000431（受控） 字段 Content[0]（中国）：占位 1 个，ArgNum 0",
            $"{SOURCE} ID 51000431（受控） 字段 Content[1]（欧美）：占位 1 个，ArgNum 0",
            $"{SOURCE} ID 51000432（受控） 字段 Content[1]（欧美）：为空",
            $"{SOURCE} ID 51000433（受控） 字段 Content[0]（中国）：占位 1 个，ArgNum 0",
            $"{SOURCE} ID 51000460（受控） 字段 ID：超出本线区段 51000430–51000459"
        ], problems, "坏行逐条定位");
    }
}
