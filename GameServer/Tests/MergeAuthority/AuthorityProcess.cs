using System.Diagnostics;
using System.Text;
using Fantasy.Tasks;
using static GameplayOperator;

/// <summary>
/// 放行验收里的权威 Game 进程：直接杀掉（不走关闭流程）再用同一套绑定启动，或验证它拒绝就绪。
/// 第一个进程由 Run-Isolated.ps1 启动，之后的由这里启动，标准输出写到玩法目录旁的 .authority-*.log。
/// </summary>
sealed class AuthorityProcess(string home)
{
    private int m_starts;

    // 一直拿着进程对象，不会按 PID 误停后来的别的进程。
    private Process m_process = Process.GetProcessById(int.Parse(Variable("DGAME_MERGE_TEST_AUTHORITY_PID")));

    public int Pid => m_process.Id;

    /// <summary>直接杀掉；已经退出时什么都不做。</summary>
    public void Kill()
    {
        if (!m_process.HasExited)
            m_process.Kill();
        m_process.WaitForExit();
    }

    /// <summary>启动并等到就绪，返回启动日志；bindings 覆盖部署绑定。</summary>
    public async FTask<string> Start(string name, params (string Name, string Value)[] bindings)
    {
        var (process, log) = Launch(name, bindings);
        for (int waited = 0; !Text(log).Contains("Startup Complete"); waited += 100)
        {
            if (process.HasExited || waited > 40000)
                throw new InvalidOperationException($"放行-权威 Game 没有就绪（{name}）：{Text(log)}");
            await Task.Delay(100);
        }
        return Text(log);
    }

    /// <summary>启动后应当报“部署未就绪”和这段原因，没有 Startup Complete；随后停掉。</summary>
    public async FTask<bool> Refuses(string name, string reason, params (string Name, string Value)[] bindings)
    {
        var (process, log) = Launch(name, bindings);
        try
        {
            for (int waited = 0; waited < 40000 && !Text(log).Contains("部署未就绪") && !Text(log).Contains("Startup Complete") && !process.HasExited; waited += 100)
                await Task.Delay(100);
            await Task.Delay(300);
            var text = Text(log);
            if (text.Contains("部署未就绪") && text.Contains(reason) && !text.Contains("Startup Complete"))
                return true;
            Console.WriteLine($"{name} 的启动日志：{text}");
            return false;
        }
        finally
        {
            Kill();
        }
    }

    private (Process Process, StringBuilder Log) Launch(string name, (string Name, string Value)[] bindings)
    {
        var main = Variable("DGAME_MERGE_TEST_MAIN");
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(main)!, "../../..")),
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { main, "-m", "Release", "-c", Variable("DGAME_MERGE_TEST_FANTASY"), "-p", Variable("DGAME_MERGE_TEST_AUTHORITY_ID") })
            start.ArgumentList.Add(argument);
        foreach (var (key, value) in bindings)
            start.Environment[key] = value;

        var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动权威 Game");
        m_process = process;
        var log = new StringBuilder();
        var file = $"{home}.authority-{++m_starts:D2}-{name}.log";
        void Write(object sender, DataReceivedEventArgs line)
        {
            if (line.Data == null)
                return;
            lock (log)
            {
                log.AppendLine(line.Data);
                File.AppendAllText(file, line.Data + "\n");
            }
        }
        process.OutputDataReceived += Write;
        process.ErrorDataReceived += Write;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return (process, log);
    }

    private static string Text(StringBuilder log)
    {
        lock (log)
            return log.ToString();
    }
}
