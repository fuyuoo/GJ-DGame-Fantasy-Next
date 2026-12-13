using System.Reflection;
using Luban;

/// <summary>
/// 测试夹具：把 Luban 生成的行对象按字段声明顺序写回 Binary，生成受控的隔离配置目录。
/// 只支持本预检用到的标量字段；写出后用生成的反序列化逐字段读回比对，字段顺序或类型对不上即失败。
/// GameClientTests 链接同一份文件。
/// </summary>
static class LubanRowWriter
{
    /// <summary>mode=one 的表：行数 1 加一行。<paramref name="read"/> 是生成的行反序列化（不读行数）。</summary>
    public static byte[] One<T>(T row, Func<ByteBuf, T> read) where T : class => Write([row], read);

    /// <summary>mode=map 的表：行数加逐行。</summary>
    public static byte[] Map<T>(IReadOnlyList<T> rows, Func<ByteBuf, T> read) where T : class => Write(rows, read);

    private static byte[] Write<T>(IReadOnlyList<T> rows, Func<ByteBuf, T> read) where T : class
    {
        var fields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        var buffer = new ByteBuf();
        buffer.WriteSize(rows.Count);
        foreach (var row in rows)
        {
            foreach (var field in fields)
            {
                switch (field.GetValue(row))
                {
                    case string value: buffer.WriteString(value); break;
                    case int value: buffer.WriteInt(value); break;
                    case bool value: buffer.WriteBool(value); break;
                    case byte value: buffer.WriteByte(value); break;
                    default: throw new NotSupportedException($"{typeof(T).Name}.{field.Name} 的类型 {field.FieldType.Name} 不在夹具支持范围");
                }
            }
        }

        var bytes = buffer.CopyData();
        var check = new ByteBuf(bytes);
        int count = check.ReadSize();
        for (int i = 0; i < count; i++)
        {
            var back = read(check);
            foreach (var field in fields)
            {
                if (!Equals(field.GetValue(back), field.GetValue(rows[i])))
                    throw new InvalidOperationException($"{typeof(T).Name}.{field.Name} 写回后读出不一致，字段顺序与生成代码不符");
            }
        }

        return bytes;
    }
}
