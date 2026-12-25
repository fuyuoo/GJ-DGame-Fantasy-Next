# Run-Isolated.ps1、Run-Invite.ps1 与 Run-UnityOnline.ps1 点源共用。
# 约定：环境类问题抛出以 "blocked: " 开头的异常，入口脚本的 trap 打印该消息后以退出码 2 结束；其余异常退出码 1。

# 统一为 UTF-8：脚本输出按它编码，dotnet 子进程继承控制台代码页也输出 UTF-8，重定向到文件时不再混入 GBK；
# Unity CLI 输出 UTF-8，GBK 控制台下中文用例名会让 ConvertFrom-Json 解析失败。
[Console]::OutputEncoding = [Text.Encoding]::UTF8
# 输出常被重定向进报告，错误信息不带 ANSI 颜色。
$PSStyle.OutputRendering = 'PlainText'

# 查找 mongod.exe：参数 → 环境变量 DGAME_MONGOD → PATH 里的 mongod → C:\Program Files\MongoDB\Server\<最高版本>\bin\mongod.exe。
# 参数或环境变量指向不存在的文件时直接 blocked，不往下找。
function Resolve-MongoExe([string] $MongoExe) {
    $hint = '查找顺序：-MongoExe 参数 → 环境变量 DGAME_MONGOD → PATH 里的 mongod → ' +
        'C:\Program Files\MongoDB\Server\<最高版本>\bin\mongod.exe；可传 -MongoExe <mongod.exe 路径> 或设置 DGAME_MONGOD 指定'
    foreach ($source in @(@('-MongoExe 参数', $MongoExe), @('环境变量 DGAME_MONGOD', $env:DGAME_MONGOD))) {
        if (-not $source[1]) { continue }
        if (Test-Path -LiteralPath $source[1] -PathType Leaf) { return (Resolve-Path -LiteralPath $source[1]).ProviderPath }
        throw "blocked: $($source[0]) 指向的文件不存在：$($source[1])。$hint"
    }
    $command = Get-Command mongod -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    $serverRoot = Join-Path $env:ProgramFiles 'MongoDB\Server'
    if (Test-Path -LiteralPath $serverRoot) {
        $installed = Get-ChildItem -LiteralPath $serverRoot -Directory |
            Where-Object { $_.Name -as [version] -and (Test-Path -LiteralPath (Join-Path $_.FullName 'bin\mongod.exe')) } |
            Sort-Object { [version] $_.Name } -Descending | Select-Object -First 1
        if ($installed) { return (Join-Path $installed.FullName 'bin\mongod.exe') }
    }
    throw "blocked: 找不到 mongod.exe。$hint"
}

# Start-Process 另开的隐藏控制台按系统 OEM 代码页（中文系统为 GBK）写日志，按 UTF-8 和 OEM 各解码一份再匹配。
$oemEncoding = [Text.Encoding]::GetEncoding([Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage)
function Get-LogText([string] $Log) {
    (@("$Log.out.log", "$Log.err.log") | Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object {
        # 进程仍在写日志，按共享读打开。
        $stream = [IO.File]::Open($_, 'Open', 'Read', 'ReadWrite')
        try { $buffer = [IO.MemoryStream]::new(); $stream.CopyTo($buffer); $bytes = $buffer.ToArray() } finally { $stream.Dispose() }
        [Text.Encoding]::UTF8.GetString($bytes) + "`n" + $oemEncoding.GetString($bytes)
    }) -join "`n"
}

# 不该就绪的启动：等到日志出现「部署未就绪」及期望的原因，且没有 Startup Complete；结束时停掉该进程。
function Assert-NotReady([string] $Name, [Diagnostics.Process] $Process, [string] $Log, [string] $Reason) {
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(40)
        do {
            Start-Sleep -Milliseconds 200
            $text = Get-LogText $Log
        } until ($text -match '部署未就绪' -or $Process.HasExited -or [DateTime]::UtcNow -ge $deadline)
        Start-Sleep -Milliseconds 500
        $text = Get-LogText $Log
        if ($text -notmatch '部署未就绪' -or -not $text.Contains($Reason) -or $text -match 'Startup Complete') {
            throw "$Name 应拒绝就绪并报出「$Reason」，日志 $Log.out.log / .err.log"
        }
        "PASS [就绪拒绝] $Name：部署未就绪（$Reason），0 条 Startup Complete"
    } finally {
        if (!$Process.HasExited) { Stop-Process -InputObject $Process -ErrorAction SilentlyContinue }
        $Process.WaitForExit()
    }
}

# `test status --detail failures --format json` 解析后的状态 → 每条失败用例一行 `FAIL <全名>: <首行消息>`，
# 后跟最多 6 行消息续行（含 Expected / But was，超出时加一行“（另 N 行）<完整结果文件 $ResultsPath>”），再跟前两条 `Assets/` 或 `Assets\` 栈帧
# （第一条常是共用等待方法本身）；续行与栈帧缩进两格，去掉 ANSI 转义。
function Format-TestFailures($Status, [string] $ResultsPath) {
    # 查询失败（$null）或没有 results 时不输出，免得异常盖掉调用方的汇总句。
    if (-not $Status -or -not $Status.PSObject.Properties['results']) { return }
    $maxMessageLines = 6
    foreach ($result in @($Status.results)) {
        $message = "$($result.message)" -replace '\x1b\[[0-9;?]*[ -/]*[@-~]', ''
        $lines = @($message -split '\r?\n' | ForEach-Object Trim | Where-Object { $_ })
        "FAIL $($result.fullName): $($lines | Select-Object -First 1)"
        $rest = @($lines | Select-Object -Skip 1)
        $rest | Select-Object -First $maxMessageLines | ForEach-Object { "  $_" }
        if ($rest.Count -gt $maxMessageLines) { "  （另 $($rest.Count - $maxMessageLines) 行）$ResultsPath" }
        @("$($result.stackTrace)" -split '\r?\n' | Where-Object { $_ -match 'Assets[\\/]' }) | Select-Object -First 2 |
            ForEach-Object { "  $($_.Trim())" }
    }
}
