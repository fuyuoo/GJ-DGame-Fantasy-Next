extern alias client;
using System.Text.RegularExpressions;
using ClientByteBuf = client::Luban.ByteBuf;

/// <summary>
/// 补丁的功能参数表与底包按字段名比较：底包已有的字段必须都在，读取类型和值都相同；只允许多出新字段。
/// 字段名、类型和顺序取自两边各自提交的 Luban 生成代码（底包结构与当前不同，不能用编进来的生成类型读）。只输出字段名，不输出任何值。
/// </summary>
static partial class ConfigCompare
{
    public const string Usage = "用法：InviteDeploy config-compare <底包 FuncParamConfig.cs> <底包 tbfuncparamconfig.bytes> " +
                                "<补丁 FuncParamConfig.cs> <补丁 tbfuncparamconfig.bytes>";

    private sealed record Field(string Name, string Type, byte[] Raw);

    /// <summary>通过时输出一行 SAME &lt;字段数&gt; 和逐个新增字段的 ADD &lt;字段名&gt;；不通过时逐项输出 FAIL。</summary>
    public static int Run(string[] args)
    {
        if (args is not [var baseCode, var baseBytes, var patchCode, var patchBytes])
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        List<Field> old, now;
        try
        {
            old = Read("底包", baseCode, baseBytes);
            now = Read("补丁", patchCode, patchBytes);
        }
        catch (InvalidDataException error)
        {
            Console.WriteLine($"FAIL {error.Message}");
            return 1;
        }

        var problems = new List<string>();
        foreach (var field in old)
        {
            var match = now.Find(other => other.Name == field.Name);
            if (match == null)
                problems.Add($"{field.Name} 被删除或改名");
            else if (match.Type != field.Type)
                problems.Add($"{field.Name} 的类型由 {field.Type} 变为 {match.Type}");
            else if (!match.Raw.AsSpan().SequenceEqual(field.Raw))
                problems.Add($"{field.Name} 的值与底包不同");
        }

        foreach (var problem in problems)
            Console.WriteLine($"FAIL {problem}");
        if (problems.Count > 0)
            return 1;
        Console.WriteLine($"SAME {old.Count}");
        foreach (var field in now.Where(field => old.TrueForAll(other => other.Name != field.Name)))
            Console.WriteLine($"ADD {field.Name}");
        return 0;
    }

    /// <summary>按生成代码的读取顺序切出每个字段的原始字节；认不出的读取语句、重复字段、行数不是 1、读不够或读完有剩余都拒绝。</summary>
    private static List<Field> Read(string side, string code, string bytes)
    {
        // 除构造函数、反序列化入口的签名和转调外，出现 _buf 的每一行都算字段读取：结构体字段写作 Xxx.DeserializeXxx(_buf)，不能漏掉。
        var reads = File.ReadAllLines(code)
            .Where(line => line.Contains("_buf") && !line.Contains("(ByteBuf _buf)") && line.Trim() != "return new FuncParamConfig(_buf);")
            .Select(line => ReadLine().Match(line)).ToList();
        if (reads.Count == 0 || reads.Exists(read => !read.Success))
            throw new InvalidDataException($"{side}的生成代码里有认不出的字段读取，无法按字段比较");
        if (reads.Select(read => read.Groups[1].Value).Distinct().Count() != reads.Count)
            throw new InvalidDataException($"{side}的生成代码里有重复字段");

        var data = File.ReadAllBytes(bytes);
        var buffer = new ClientByteBuf(data);
        var fields = new List<Field>();
        int rows;
        try
        {
            rows = buffer.ReadSize();
            foreach (var read in reads)
            {
                var start = buffer.ReaderIndex;
                var type = read.Groups[2].Value;
                switch (type)
                {
                    case "ReadInt": buffer.ReadInt(); break;
                    case "ReadBool": buffer.ReadBool(); break;
                    case "ReadString": buffer.ReadString(); break;
                }

                fields.Add(new Field(read.Groups[1].Value, type, data[start..buffer.ReaderIndex]));
            }
        }
        catch (Exception)
        {
            throw new InvalidDataException($"{side}的功能参数表与生成代码的字段对不上（读到第 {fields.Count + 1} 个字段）");
        }

        if (rows != 1 || !buffer.Empty)
            throw new InvalidDataException($"{side}的功能参数表与生成代码的字段对不上（行数 {rows}，剩余 {buffer.Size} 字节）");
        return fields;
    }

    // 只认这张表现有的三种标量；以后新增别的类型时在这里和上面的 switch 一起补，没补之前按认不出拒绝。
    [GeneratedRegex(@"^\s*(\w+) = _buf\.(ReadInt|ReadBool|ReadString)\(\);\s*$")]
    private static partial Regex ReadLine();
}
