param(
    [Parameter(Mandatory)][string] $ProjectPath,
    [Parameter(Mandatory)][string] $MongoExe,
    [int] $TimeoutSeconds = 600,
    # 用例名片段（不区分大小写的部分匹配），只跑匹配的用例；留空跑整个 PlayMode 程序集。
    [string] $TestFilter = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# Unity CLI 输出 UTF-8；GBK 控制台下中文用例名会让 ConvertFrom-Json 解析失败。
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).ProviderPath
$project = (Resolve-Path -LiteralPath $ProjectPath).ProviderPath
$expectedProject = Join-Path $root 'GameUnity'
if ($project -ne $expectedProject) {
    throw "Unity 工程必须属于本次服务端检出：$expectedProject"
}
$cli = Join-Path $project 'Tools/unity.exe'
if (-not (Test-Path -LiteralPath $cli)) { throw "缺少项目 Unity CLI：$cli，按 unity-cli 技能的安装与验收准备" }
$fixture = Join-Path $project 'Library/DGame.MergeBoard.OnlineFixture'
$statusFile = Join-Path $project 'Temp/pipeline_test_status.json'
if (Test-Path -LiteralPath $fixture) { throw "已存在联机夹具：$fixture" }

# 用闭包而非函数：Run-Isolated.ps1 会遮蔽 $project 等同名变量，函数体按调用方作用域取值。
$invokeEditor = {
    param([string[]] $Arguments)
    $output = & $cli command --project-path $project @Arguments --format json --no-log-proxy
    if ($LASTEXITCODE -ne 0) {
        # test status 在结果含失败用例时以非零退出，但 stdout 仍是完整状态；交给调用方按 summary 判断。
        $state = if (($Arguments -join ' ') -eq 'test status' -and $output) { try { $output | Out-String | ConvertFrom-Json } catch { $null } }
        if ($state -and $state.PSObject.Properties['status']) { return $state }
        throw "Unity CLI 失败：$($Arguments -join ' ')`n$output"
    }
    if ($output) { return ($output | Out-String | ConvertFrom-Json) }
}.GetNewClosure()

$waitEditor = {
    param([string[]] $Arguments, [string[]] $Running)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ($true) {
        $state = & $invokeEditor $Arguments
        if ($state.status -notin $Running) { return $state }
        if ((Get-Date) -gt $deadline) { throw "等待 $($Arguments -join ' ') 超时，最后状态：$($state.status)；保留现场，不自动取消" }
        Start-Sleep -Seconds 2
    }
}.GetNewClosure()

$editor = & $invokeEditor @('editor', 'status')
if ($editor.projectPath -ne $project -or $editor.status -ne 'ready') {
    throw "Unity Editor 工程身份或状态不符：$($editor.projectPath) / $($editor.status)"
}
# 这次查询读到的是上一轮结果，CLI 可能把其中的失败摘要直接打到控制台；前后标明，免得读日志的人当成本轮失败。
Write-Host '[上一轮] 查询已有测试状态；到“[本轮]”为止的测试摘要都属于上一轮运行'
if ((& $invokeEditor @('test', 'status')).status -eq 'running') { throw '已有测试在运行，等它结束后再执行' }
Write-Host '[本轮] 开始编译与联机验收'

& $invokeEditor @('script', 'recompile') | Out-Null
$compile = & $waitEditor @('script', 'recompile_status') @('compiling', 'pending', 'running')
if ($compile.compilationFailed -or $compile.failed -or $compile.errors.Count) { throw "Unity 编译未通过：$($compile | ConvertTo-Json -Depth 5 -Compress)" }

$exercise = {
    param([int] $AuthPort, [int] $GatePort)

    # CreateNew 确保只清理本次运行创建的夹具。
    $file = [IO.File]::Open($fixture, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try {
        try {
            $bytes = [Text.Encoding]::UTF8.GetBytes("$AuthPort`n$GatePort`n")
            $file.Write($bytes, 0, $bytes.Length)
        } finally { $file.Dispose() }

        $before = if (Test-Path -LiteralPath $statusFile) { (Get-Item -LiteralPath $statusFile).LastWriteTimeUtc } else { [datetime]::MinValue }
        $filter = if ($TestFilter) { @('--filter', $TestFilter, '--filter-type', 'testname') }
                  else { @('--filter', 'DGame.MergeBoard.PlayModeTests', '--filter-type', 'assembly') }
        & $invokeEditor (@('test', 'run', '--mode', 'playmode') + $filter + @('--async-tests', 'true')) | Out-Null
        $result = & $waitEditor @('test', 'status') @('running', 'pending', 'starting')
        $summary = $result.summary
        # Pipeline 状态不带运行 ID；以状态文件更新时间排除上一次的旧结果。
        if (-not (Test-Path -LiteralPath $statusFile) -or (Get-Item -LiteralPath $statusFile).LastWriteTimeUtc -le $before) {
            throw '未观察到本次测试写入的新状态，不能采信旧结果'
        }
        # 零用例、跳过、失败或未完成都不算通过。
        if ($result.status -ne 'completed' -or -not $summary -or $summary.total -eq 0 -or
            $summary.failed -or $summary.skipped -or $summary.inconclusive -or $summary.passed -ne $summary.total) {
            throw "Unity 联机验收未通过：$($result | ConvertTo-Json -Depth 6 -Compress)"
        }
        Write-Output "Unity 联机验收通过：$($summary.passed)/$($summary.total)"
    } finally {
        Remove-Item -LiteralPath $fixture
    }
}.GetNewClosure()

& (Join-Path $PSScriptRoot 'Run-Isolated.ps1') -MongoExe $MongoExe -Exercise $exercise
