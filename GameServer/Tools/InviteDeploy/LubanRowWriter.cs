using System.Collections;
using System.Reflection;
using Luban;

/// <summary>
/// 把 Luban 生成的行对象按字段声明顺序写回 Binary：部署期只用它注入白名单里的入口地址与端口（见 DeploymentCheck.InjectableFields），
/// 测试夹具用它生成受控的隔离配置目录。支持标量、数组与列表、嵌套的 Bean，不支持可空和多态；写出后用生成的反序列化逐字段读回比对，字段顺序或类型对不上即失败。
/// MergeAuthority、MergeContract 与 GameClientTests 链接同一份文件。
/// </summary>
static class LubanRowWriter
{
    /// <summary>mode=one 的表：行数 1 加一行。<paramref name="read"/> 是生成的行反序列化（不读行数）。</summary>
    public static byte[] One<T>(T row, Func<ByteBuf, T> read) where T : class => Map([row], read);

    /// <summary>mode=map 的表：行数加逐行。</summary>
    public static byte[] Map<T>(IReadOnlyList<T> rows, Func<ByteBuf, T> read) where T : class
        => Write(rows, bytes =>
        {
            var buffer = new ByteBuf(bytes);
            return Enumerable.Range(0, buffer.ReadSize()).Select(_ => read(buffer)).ToList();
        });

    /// <summary>
    /// mode=one 的表，读回由调用方完成：客户端生成类型带着自己的 ByteBuf（另一个程序集），由 <paramref name="readBack"/> 从字节读出行。
    /// </summary>
    public static byte[] OneFromBytes<T>(T row, Func<byte[], T> readBack) where T : class
        => Write([row], bytes => [readBack(bytes)]);

    private static byte[] Write<T>(IReadOnlyList<T> rows, Func<byte[], IReadOnlyList<T>> readBack) where T : class
    {
        var buffer = new ByteBuf();
        buffer.WriteSize(rows.Count);
        foreach (var row in rows)
            WriteFields(buffer, row);

        var bytes = buffer.CopyData();
        var back = readBack(bytes);
        if (back.Count != rows.Count)
            throw new InvalidOperationException($"{typeof(T).Name} 写回后读出 {back.Count} 行，应为 {rows.Count} 行");
        for (int i = 0; i < rows.Count; i++)
        {
            foreach (var field in Fields(rows[i]))
            {
                if (!Same(field.GetValue(back[i]), field.GetValue(rows[i])))
                    throw new InvalidOperationException($"{typeof(T).Name}.{field.Name} 写回后读出不一致，字段顺序与生成代码不符");
            }
        }

        return bytes;
    }

    // 以 _Ref 结尾的是装表后才填的跨表引用，不在 Binary 里。
    private static IEnumerable<FieldInfo> Fields(object bean)
        => bean.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(field => !field.Name.EndsWith("_Ref", StringComparison.Ordinal));

    // 客户端与服务端的生成类型各有自己的 BeanBase，按名字认。
    private static bool IsBean(object? value) => value?.GetType().BaseType?.Name == nameof(BeanBase);

    private static void WriteFields(ByteBuf buffer, object bean)
    {
        foreach (var field in Fields(bean))
            WriteValue(buffer, field.GetValue(bean), $"{bean.GetType().Name}.{field.Name}");
    }

    private static void WriteValue(ByteBuf buffer, object? value, string name)
    {
        switch (value)
        {
            case string text: buffer.WriteString(text); break;
            case int number: buffer.WriteInt(number); break;
            case bool flag: buffer.WriteBool(flag); break;
            case byte small: buffer.WriteByte(small); break;
            case IList items:
                buffer.WriteSize(items.Count);
                foreach (var item in items)
                    WriteValue(buffer, item, name);
                break;
            case not null when IsBean(value): WriteFields(buffer, value); break;
            default: throw new NotSupportedException($"{name} 的类型 {value?.GetType().Name ?? "null"} 不在写回器支持范围");
        }
    }

    private static bool Same(object? left, object? right) => (left, right) switch
    {
        (IList a, IList b) => a.Count == b.Count && a.Cast<object>().Zip(b.Cast<object>()).All(pair => Same(pair.First, pair.Second)),
        ({ } a, { } b) when IsBean(a) && IsBean(b) => Fields(a).All(field => Same(field.GetValue(a), field.GetValue(b))),
        _ => Equals(left, right)
    };
}
