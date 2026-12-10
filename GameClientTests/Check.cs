/// <summary>一条断言不成立。消息直接作为失败原因输出，不带堆栈。</summary>
internal sealed class CheckFailed(string message) : Exception(message);

internal static class Check
{
    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckFailed($"{what}：期望 {expected}，实际 {actual}");
    }

    public static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what)
    {
        var want = expected.ToArray();
        var got = actual.ToArray();
        if (!want.SequenceEqual(got))
            throw new CheckFailed($"{what}：期望 [{string.Join(", ", want)}]，实际 [{string.Join(", ", got)}]");
    }

    public static void True(bool condition, string what)
    {
        if (!condition)
            throw new CheckFailed(what);
    }
}
