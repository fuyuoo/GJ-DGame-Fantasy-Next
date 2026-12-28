using System.Diagnostics;
using System.Text;

/// <summary>工程里用到的字，裁过的界面字体都有；字体就是裁字工具生成的那份。</summary>
internal static class FontCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(FontCoversEveryShownCharacter), FontCoversEveryShownCharacter)
    ];

    private static void FontCoversEveryShownCharacter()
    {
        var start = new ProcessStartInfo("python")
        {
            WorkingDirectory = Path.Combine(AppContext.BaseDirectory, "../../../../"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string argument in new[] { "-X", "utf8", "Tools/FontSubset/subset.py", "check" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Check.True(process.ExitCode == 0, output + error.Result);
    }
}
