#Requires -Version 7
param(
    [Parameter(Mandatory)][string] $ProjectPath,
    # 省略时按 MergeAuthority.Common.ps1 的 Resolve-MongoExe 查找。
    [string] $MongoExe = '',
    # 全量 PlayMode 实测约 600 秒（#216），等待期限留一倍余量。
    [int] $TimeoutSeconds = 1200,
    # 用例名片段（不区分大小写的部分匹配），只跑匹配的用例；多个片段用 | 分隔（加引号），逐段运行后合计，
    # 任一段零匹配即失败；留空跑整个 PlayMode 程序集。
    [string] $TestFilter = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MergeAuthority.Common.ps1')
# 退出码：0 通过，1 编译或测试失败，2 环境类问题（首行 blocked: <原因>）。
trap { if ($_.Exception.Message -like 'blocked: *') { $_.Exception.Message; exit 2 }; break }

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).ProviderPath
$project = (Resolve-Path -LiteralPath $ProjectPath).ProviderPath
$expectedProject = Join-Path $root 'GameUnity'
if ($project -ne $expectedProject) {
    throw "Unity 工程必须属于本次服务端检出：$expectedProject"
}
# 先找 MongoDB，缺失时在触碰 Editor 之前就 blocked。
$mongoPath = Resolve-MongoExe $MongoExe
$cli = Join-Path $project 'Tools/unity.exe'
if (-not (Test-Path -LiteralPath $cli)) { throw "blocked: 缺少项目 Unity CLI：$cli，按 unity-cli 技能的安装与验收准备" }
$fixture = Join-Path $project 'Library/DGame.MergeBoard.OnlineFixture'
$statusFile = Join-Path $project 'Temp/pipeline_test_status.json'
if (Test-Path -LiteralPath $fixture) { throw "blocked: 已存在联机夹具：$fixture，可能有另一次联机验收在运行" }

# 用闭包而非函数：Run-Isolated.ps1 会遮蔽 $project 等同名变量，函数体按调用方作用域取值。
$invokeEditor = {
    param([string[]] $Arguments)
    $output = & $cli command --project-path $project @Arguments --format json --no-log-proxy
    if ($LASTEXITCODE -ne 0) {
        # test status 在结果含失败用例时以非零退出，但 stdout 仍是完整状态；交给调用方按 summary 判断。
        $state = if (($Arguments -join ' ') -eq 'test status' -and $output) { try { $output | Out-String | ConvertFrom-Json } catch { $null } }
        if ($state -and $state.PSObject.Properties['status']) { return $state }
        # CLI 本身失败多为 Editor 断开或忙，属于环境问题；编译与测试失败由调用方按返回状态判断。
        throw "blocked: Unity CLI 失败：$($Arguments -join ' ')`n$output"
    }
    if ($output) { return ($output | Out-String | ConvertFrom-Json) }
}.GetNewClosure()

$waitEditor = {
    param([string[]] $Arguments, [string[]] $Running)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ($true) {
        $state = & $invokeEditor $Arguments
        if ($state.status -notin $Running) { return $state }
        if ((Get-Date) -gt $deadline) { throw "blocked: 等待 $($Arguments -join ' ') 超过 $TimeoutSeconds 秒，最后状态：$($state.status)；保留现场，不自动取消。用 `"$cli`" command --project-path `"$project`" test status 等它不再是 running 后再重跑" }
        Start-Sleep -Seconds 2
    }
}.GetNewClosure()

$editorOutput = & $cli command --project-path $project editor status --format json --no-log-proxy 2>$null | Out-String
if ($LASTEXITCODE -ne 0) {
    $reason = try { ($editorOutput | ConvertFrom-Json).errors[0].message } catch { $editorOutput.Trim() }
    throw "blocked: Unity Editor 未连接（editor status 退出码 $LASTEXITCODE）：$reason"
}
$editor = $editorOutput | ConvertFrom-Json
if ($editor.projectPath -ne $project -or $editor.status -ne 'ready') {
    throw "blocked: Unity Editor 工程身份或状态不符：$($editor.projectPath) / $($editor.status)"
}
# 只看是否还有测试在跑；上一轮的失败摘要 CLI 写到 stderr，这里丢弃，免得被当成本轮失败。
$previous = & $cli command --project-path $project test status --format json --no-log-proxy 2>$null | Out-String
if ($previous -match '"status"\s*:\s*"(running|pending|starting)"') { throw "blocked: 已有测试在运行，用 `"$cli`" command --project-path `"$project`" test status 等它不再是 running 后再执行" }

& $invokeEditor @('script', 'recompile') | Out-Null
$compile = & $waitEditor @('script', 'recompile_status') @('compiling', 'pending', 'running')
if ($compile.compilationFailed -or $compile.failed -or $compile.errors.Count) { throw "Unity 编译未通过：$($compile | ConvertTo-Json -Depth 5 -Compress)" }

# 闭包看不到本脚本的函数，取出脚本块按变量捕获。
$formatFailures = ${function:Format-TestFailures}
$exercise = {
    param([int] $AuthPort, [int] $GatePort)

    # CreateNew 确保只清理本次运行创建的夹具。
    $file = [IO.File]::Open($fixture, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try {
        try {
            $bytes = [Text.Encoding]::UTF8.GetBytes("$AuthPort`n$GatePort`n")
            $file.Write($bytes, 0, $bytes.Length)
        } finally { $file.Dispose() }

        # Pipeline 的 testname 过滤只认一个子串：多个片段逐段运行，夹具与服务进程只起一次。
        $names = if ($TestFilter) { @($TestFilter -split '\|' | ForEach-Object Trim | Where-Object { $_ }) } else { @('') }
        $runs = foreach ($name in $names) {
            $before = if (Test-Path -LiteralPath $statusFile) { (Get-Item -LiteralPath $statusFile).LastWriteTimeUtc } else { [datetime]::MinValue }
            $filter = if ($name) { @('--filter', $name, '--filter-type', 'testname') }
                      else { @('--filter', 'DGame.MergeBoard.PlayModeTests', '--filter-type', 'assembly') }
            & $invokeEditor (@('test', 'run', '--mode', 'playmode') + $filter + @('--async-tests', 'true')) | Out-Null
            # Pipeline 状态不带运行 ID：先等状态文件在本次启动后更新，再等运行结束，免得读到上一轮的结果。
            $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
            while (-not (Test-Path -LiteralPath $statusFile) -or (Get-Item -LiteralPath $statusFile).LastWriteTimeUtc -le $before) {
                if ((Get-Date) -gt $deadline) { throw "blocked: $TimeoutSeconds 秒内未观察到本次测试写入的新状态，不能采信旧结果" }
                Start-Sleep -Seconds 1
            }
            $result = & $waitEditor @('test', 'status') @('running', 'pending', 'starting')
            $summary = $result.summary
            # 测试结束后 Editor 还要退出 Play 模式；等它停下，紧接着的下一条命令才不会撞上 playing。
            & $waitEditor @('editor', 'status') @('playing') | Out-Null
            if ($name -and $summary -and $summary.total -eq 0) {
                throw "-TestFilter '$name' 未匹配任何 PlayMode 用例；MergeAuthority 用例在 Run-Isolated.ps1 里跑"
            }
            # 零用例、跳过、失败或未完成都不算通过。
            $ok = $result.status -eq 'completed' -and $summary -and $summary.total -gt 0 -and $summary.passed -eq $summary.total -and
                  -not ($summary.failed -or $summary.skipped -or $summary.inconclusive)
            # 失败详情只保留到下一次 test run：逐段当场取下，循环结束后再逐行列出，便于直接用 -TestFilter 重跑。
            $failures = if (-not $ok) { @(& $formatFailures (& $cli command --project-path $project test status --detail failures --format json --no-log-proxy 2>$null | Out-String)) } else { @() }
            [pscustomobject]@{ Ok = $ok; Status = $result.status; Summary = $summary; Results = $result.results; Failures = $failures }
        }
        $sum = { param($key) (@($runs | Where-Object Summary | ForEach-Object { $_.Summary.$key }) | Measure-Object -Sum).Sum }
        if ($runs.Ok -contains $false) {
            $runs | ForEach-Object { $_.Failures } | Write-Output
            throw "Unity 联机验收未通过：通过 $(& $sum passed)/$(& $sum total)，失败 $(& $sum failed)，跳过 $(& $sum skipped)，不确定 $(& $sum inconclusive)（状态 $(($runs.Status | Select-Object -Unique) -join '、')）"
        }
        Write-Output "Unity 联机验收通过：$(& $sum passed)/$(& $sum total)"
        # 通过时也列出最慢的 5 条，便于发现变慢的用例。
        $runs.Results | Sort-Object duration -Descending | Select-Object -First 5 |
            ForEach-Object { Write-Output ("  {0,6:N1} s  {1}" -f $_.duration, $_.fullName) }
    } finally {
        Remove-Item -LiteralPath $fixture
    }
}.GetNewClosure()

& (Join-Path $PSScriptRoot 'Run-Isolated.ps1') -MongoExe $mongoPath -Exercise $exercise
