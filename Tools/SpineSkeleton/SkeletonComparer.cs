using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Spine;

namespace DGame.SpineSkeleton;

/// <summary>把源 JSON 和二进制都读成 Spine 的骨骼数据，逐值比对。</summary>
public static class SkeletonComparer
{
    /// <summary>浮点差上限：透明度在二进制里只有 8 位，其余浮点数原样写入。</summary>
    private const float TOLERANCE = 0.003f;

    // 不影响画面的项。时间轴编号里含附件的自动编号，见 Skipped。
    private static readonly HashSet<(Type Owner, string Field)> IGNORED =
    [
        (typeof(SkeletonData), "hash"),
        (typeof(SkeletonData), "fps"),
        (typeof(SkeletonData), "imagesPath"),
        (typeof(MeshAttachment), "hullLength"),
        (typeof(MeshAttachment), "<Width>k__BackingField"),
        (typeof(MeshAttachment), "<Height>k__BackingField"),
        (typeof(VertexAttachment), "id"),
        (typeof(Sequence), "id"),
        (typeof(Animation), "timelineIds"), // 各时间轴 propertyIds 的汇总
    ];

    /// <summary>返回每处不同，写明位置和两边的值；一致时为空。</summary>
    public static List<string> Compare(string json, byte[] binary)
    {
        var comparison = new Comparison();
        comparison.Visit(SkeletonReader.ReadJson(json), SkeletonReader.ReadBinary(binary));
        return comparison.Differences;
    }

    private sealed class Comparison
    {
        public readonly List<string> Differences = [];

        private readonly Dictionary<Type, FieldInfo[]> _fields = [];
        private readonly HashSet<(object, object)> _visited = new(new ReferencePairs());
        private readonly List<object> _path = [];

        public void Visit(object source, object binary)
        {
            if (source == null || binary == null || source.GetType() != binary.GetType())
            {
                if (source != null || binary != null)
                    Report(source, binary);
                return;
            }
            Type type = source.GetType();
            if (source is float number)
                VisitFloat(number, (float)binary);
            else if (type.IsPrimitive || type.IsEnum || source is string)
            {
                if (!source.Equals(binary))
                    Report(source, binary);
            }
            else if (type.IsValueType || _visited.Add((source, binary)))
            {
                if (source is IEnumerable items)
                    VisitItems(items, (IEnumerable)binary);
                else
                    VisitFields(type, source, binary);
            }
        }

        private void VisitFloat(float source, float binary)
        {
            if (!source.Equals(binary) && !(Math.Abs(source - binary) <= TOLERANCE))
                Report(source, binary);
        }

        private void VisitItems(IEnumerable source, IEnumerable binary)
        {
            object[] sources = source.Cast<object>().ToArray();
            object[] binaries = binary.Cast<object>().ToArray();
            if (sources.Length != binaries.Length)
            {
                Report($"{sources.Length} 项", $"{binaries.Length} 项");
                return;
            }
            for (int index = 0; index < sources.Length; index++)
                VisitAt(index, sources[index], binaries[index]);
        }

        private void VisitFields(Type type, object source, object binary)
        {
            if (!_fields.TryGetValue(type, out FieldInfo[] fields))
                _fields[type] = fields = Fields(type).ToArray();
            foreach (FieldInfo field in fields)
                VisitAt(field.Name, field.GetValue(source), field.GetValue(binary));
        }

        private void VisitAt(object step, object source, object binary)
        {
            _path.Add(step);
            Visit(source, binary);
            _path.RemoveAt(_path.Count - 1);
        }

        private void Report(object source, object binary)
        {
            string where = string.Concat(_path.Select(step => step is int ? $"[{step}]" : $".{step}")).TrimStart('.');
            Differences.Add($"{where}：JSON {source ?? "null"}，二进制 {binary ?? "null"}");
        }

        private static IEnumerable<FieldInfo> Fields(Type type)
        {
            const BindingFlags OWN = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (Type owner = type; owner != null && owner != typeof(object); owner = owner.BaseType)
            {
                foreach (FieldInfo field in owner.GetFields(OWN))
                {
                    // 变形时间轴的编号由附件的自动编号拼成；插槽和附件另有字段，照常比对。
                    bool automatic = type == typeof(DeformTimeline) && field.Name == "propertyIds";
                    if (!automatic && !IGNORED.Contains((owner, field.Name)))
                        yield return field;
                }
            }
        }
    }

    // 数据互相引用（骨骼的父级、时间轴的附件），同一对对象只比一次。
    private sealed class ReferencePairs : IEqualityComparer<(object, object)>
    {
        public bool Equals((object, object) left, (object, object) right) => left.Item1 == right.Item1 && left.Item2 == right.Item2;

        public int GetHashCode((object, object) pair) => HashCode.Combine(RuntimeHelpers.GetHashCode(pair.Item1), RuntimeHelpers.GetHashCode(pair.Item2));
    }
}
