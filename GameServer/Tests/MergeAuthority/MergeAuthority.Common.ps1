# Run-Isolated.ps1 与 Run-UnityOnline.ps1 点源共用。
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

# `test status --detail failures --format json` 的输出 → 每条失败用例一行 `FAIL <全名>: <首行消息>`，
# 堆栈里有 `Assets/` 的行时取第一条缩进两格跟在后面；去掉 ANSI 转义。
function Format-TestFailures([string] $Json) {
    # 空串或非 JSON 时不输出，免得异常盖掉调用方的汇总句。
    $status = try { $Json | ConvertFrom-Json } catch { $null }
    if (-not $status -or -not $status.PSObject.Properties['results']) { return }
    foreach ($result in @($status.results)) {
        $message = "$($result.message)" -replace '\x1b\[[0-9;?]*[ -/]*[@-~]', ''
        $firstLine = @($message -split '\r?\n' | Where-Object { $_.Trim() }) | Select-Object -First 1
        "FAIL $($result.fullName): $("$firstLine".Trim())"
        $frame = @("$($result.stackTrace)" -split '\r?\n' | Where-Object { $_ -match 'Assets/' }) | Select-Object -First 1
        if ($frame) { "  $("$frame".Trim())" }
    }
}
