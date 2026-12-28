using System.Text.Json;
using Spine;

namespace DGame.SpineSkeleton;

/// <summary>骨骼不能转换：用到工具不支持的内容、缺字段，或转换后与源 JSON 不一致。消息写明位置。</summary>
public sealed class SkeletonException(string message) : Exception(message);

/// <summary>源 JSON 里的一个对象，带着它在文件里的位置；取值不合要求时按位置报错。</summary>
internal sealed class JsonMap
{
    private readonly Dictionary<string, object> _values;

    public string Path { get; }

    public JsonMap(object value, string path)
    {
        _values = value as Dictionary<string, object> ?? throw new SkeletonException($"应为对象：{path}");
        Path = path;
    }

    /// <summary>读整份 JSON，用 Spine 自己的读法。它遇到重复的键只留后一个，不报错，所以先单独查一遍。</summary>
    public static JsonMap Parse(string json)
    {
        const string ROOT = "root";
        using (var document = JsonDocument.Parse(json))
            RejectRepeatedKeys(document.RootElement, ROOT);
        return new JsonMap(Json.Deserialize(new StringReader(json)), ROOT);
    }

    // 位置的写法与 Map、Maps 相同。
    private static void RejectRepeatedKeys(JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>();
            foreach (JsonProperty property in value.EnumerateObject())
            {
                string where = $"{path}.{property.Name}";
                if (!keys.Add(property.Name))
                    throw new SkeletonException($"重复的键：{where}");
                RejectRepeatedKeys(property.Value, where);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                object name = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out JsonElement text) ? text : index;
                RejectRepeatedKeys(item, $"{path}[{name}]");
                index++;
            }
        }
    }

    public IEnumerable<string> Keys => _values.Keys;

    public int Count => _values.Count;

    public bool Has(string key) => _values.ContainsKey(key);

    /// <summary>只允许这些字段，其余的报出名字。</summary>
    public JsonMap Only(params string[] fields)
    {
        foreach (string key in _values.Keys)
        {
            if (!fields.Contains(key))
                throw new SkeletonException($"不支持的字段：{Path}.{key}");
        }
        return this;
    }

    public float Number(string key, float fallback) => Has(key) ? Number(key) : fallback;

    public float Number(string key) => Get<float>(key);

    public bool Flag(string key, bool fallback) => Has(key) ? Get<bool>(key) : fallback;

    /// <summary>没有写或写成 null 时为 null。</summary>
    public string OptionalText(string key) => _values.GetValueOrDefault(key) == null ? null : Text(key);

    public string Text(string key) => Get<string>(key);

    /// <summary>按名字取枚举，不分大小写（与 Spine 一致）；没有写时取第一个值。</summary>
    public int Choice<T>(string key) where T : struct, Enum
    {
        if (!Has(key))
            return 0;
        string text = Text(key);
        string name = Enum.GetNames<T>().FirstOrDefault(name => name.Equals(text, StringComparison.OrdinalIgnoreCase));
        return name != null ? Convert.ToInt32(Enum.Parse<T>(name)) : throw Unsupported(key, text);
    }

    /// <summary>rrggbbaa 颜色。</summary>
    public uint Color(string key)
    {
        string text = Text(key);
        return text.Length == 8 && text.All(char.IsAsciiHexDigit) ? Convert.ToUInt32(text, 16) : throw Unsupported(key, text);
    }

    public JsonMap Map(string key) => new(Get<object>(key), $"{Path}.{key}");

    /// <summary>没有写时为空对象。</summary>
    public JsonMap OptionalMap(string key) => Has(key) ? Map(key) : new JsonMap(new Dictionary<string, object>(), $"{Path}.{key}");

    public List<object> List(string key) => Get<List<object>>(key);

    /// <summary>没有写或不是数组时为 null。</summary>
    public List<object> OptionalList(string key) => _values.GetValueOrDefault(key) as List<object>;

    /// <summary>对象数组；有 name 的按名字标位置，否则按序号。</summary>
    public List<JsonMap> Maps(string key)
    {
        return List(key).Select((item, index) =>
        {
            object name = (item as Dictionary<string, object>)?.GetValueOrDefault("name");
            return new JsonMap(item, $"{Path}.{key}[{name ?? index}]");
        }).ToList();
    }

    public float[] Numbers(string key)
    {
        return List(key).Select(item => item is float number ? number : throw new SkeletonException($"应为数字数组：{Path}.{key}")).ToArray();
    }

    public SkeletonException Unsupported(string key, object value) => new($"不支持的取值：{Path}.{key} = {value}");

    private T Get<T>(string key)
    {
        if (!_values.TryGetValue(key, out object value))
            throw new SkeletonException($"缺少字段：{Path}.{key}");
        return value is T typed ? typed : throw Unsupported(key, value ?? "null");
    }
}
