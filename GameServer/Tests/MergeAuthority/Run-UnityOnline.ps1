#Requires -Version 7
param(
    [Parameter(Mandatory)][string] $ProjectPath,
    # 省略时按 MergeAuthority.Common.ps1 的 Resolve-MongoExe 查找。
    [string] $MongoExe = '',
    # Full：预检 → 编译 → 服务启动 → PlayMode；CompileOnly：预检 → 编译 → 编译后核对；PrecheckOnly：只预检；
    # SkipCompile（门槛内部用）：不编译，只读核对 -ExpectCodeLoadCount 那一版编译结果后接着服务启动与 PlayMode。
    [string] $Mode = 'Full',
    [int] $ExpectCodeLoadCount,
    # 整次运行的总期限，每次等待只用剩余时间；省略时取规则文件的 onlineDeadlineSeconds。
    [int] $TimeoutSeconds,
    # 用例名片段（不区分大小写的部分匹配），只跑匹配的用例；多个片段用 | 分隔（加引号），逐段运行后合计，
    # 有零匹配的段时编译后就失败并列出全部写错的段，不起服务；留空跑整个 PlayMode 程序集。
    [string] $TestFilter = '',
    # 本次运行目录（诊断文件、服务日志、MongoDB 数据目录）；省略时新建 .agents/runs/merge-authority-<guid>/。
    [string] $RunDirectory = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MergeAuthority.Common.ps1')
$clock = [Diagnostics.Stopwatch]::StartNew()

# 用法错误不算一次运行：不建运行目录，退出码 2。
$modes = 'Full', 'CompileOnly', 'PrecheckOnly', 'SkipCompile'
if ($Mode -notin $modes) { "用法错误：-Mode $Mode 不是 $($modes -join '、') 之一"; exit 2 }
if (($Mode -eq 'SkipCompile') -ne $PSBoundParameters.ContainsKey('ExpectCodeLoadCount')) {
    '用法错误：-ExpectCodeLoadCount 必须且只能与 -Mode SkipCompile 一起给出'; exit 2
}
$filterNames = @($TestFilter -split '\|' | ForEach-Object Trim | Where-Object { $_ })
if ($TestFilter -and -not $filterNames.Count) { "用法错误：-TestFilter '$TestFilter' 里没有用例名片段"; exit 2 }

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).ProviderPath
$project = Join-Path $root 'GameUnity'
$fixture = Join-Path $project 'Library/DGame.MergeBoard.OnlineFixture'
$shots = Join-Path $project 'Library/DGame.MergeBoard.Screenshots'
$statusFile = Join-Path $project 'Temp/pipeline_test_status.json'
$cli = Join-Path $project 'Tools/unity.exe'
$rulesFile = Join-Path $PSScriptRoot 'EditorRules.json'
$expectedPlatform = 'StandaloneWindows64'  # 全部用例按这个活动平台验收
$maxReasonChars = 160  # 失败原因只留 CLI 错误首行的这么多字符

# 运行目录在预检之前确定并打印在首行，blocked 时诊断文件也写在这里。
$runDir = if ($RunDirectory) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RunDirectory) }
          else { Join-Path $root ('.agents/runs/merge-authority-' + [Guid]::NewGuid().ToString('N')) }
New-Item -ItemType Directory -Path $runDir -Force | Out-Null
"运行目录：$runDir"

# 阶段诊断：每阶段耗时、只读查询数（轮询）、查询失败数、等待到期数，零值照列；不记命令行与 CLI 原始输出。
# 查询失败：只读查询非零退出或输出无法解析（含场景响应）；到期：某次等待（含状态文件等待）超过期限。
# 轮询与查询失败只在 $read 里计，到期只在 $wait 里计。
$diag = [pscustomobject]@{ Current = '预检'; Isolated = $false; Stages = [ordered]@{}; Last = [ordered]@{}; LastFailure = $null
                           RecompileCalls = 0; CodeLoadCount = $null }
foreach ($name in '预检', '编译', '编译后核对', '服务启动', '服务启动后核对', 'PlayMode') {
    $diag.Stages[$name] = [pscustomobject]@{ Watch = [Diagnostics.Stopwatch]::new(); Polls = 0; QueryFailures = 0; Expired = 0 }
}
$diag.Stages['预检'].Watch.Start()

$enter = {
    param([string] $Name)
    $diag.Stages[$diag.Current].Watch.Stop()
    $diag.Current = $Name
    $diag.Stages[$Name].Watch.Start()
}.GetNewClosure()

# 通过、失败、blocked 都写运行目录下的 diagnostics.json，终端那一行取同一组数。
$report = {
    param([string] $Outcome)
    $diag.Stages[$diag.Current].Watch.Stop()
    $stages = [ordered]@{}
    foreach ($entry in $diag.Stages.GetEnumerator()) {
        $stages[$entry.Key] = [ordered]@{ seconds = [Math]::Round($entry.Value.Watch.Elapsed.TotalSeconds, 1); polls = $entry.Value.Polls
                                          queryFailures = $entry.Value.QueryFailures; expired = $entry.Value.Expired }
    }
    [ordered]@{ outcome = $Outcome; mode = $Mode; scriptRecompileCalls = $diag.RecompileCalls; codeLoadCount = $diag.CodeLoadCount
                stages = $stages; lastFailure = $diag.LastFailure } | ConvertTo-Json -Depth 5 |
        Set-Content -LiteralPath (Join-Path $runDir 'diagnostics.json') -Encoding utf8
    '阶段诊断：' + (@($stages.GetEnumerator() | ForEach-Object {
        '{0} {1:0.0} s，轮询 {2}，查询失败 {3}，到期 {4}' -f $_.Key, $_.Value.seconds, $_.Value.polls, $_.Value.queryFailures, $_.Value.expired
    }) -join '；')
}.GetNewClosure()

$failureText = { $f = $diag.LastFailure; if ($f) { "$($f.query) 退出码 $($f.exitCode)，$($f.tail)" } else { '无' } }.GetNewClosure()

# 首个 blocked: 行：阶段、原因、已知状态和核查指引，一行写完，供门槛按首条 blocked 行解析。
$describe = {
    param([string] $Message)
    $reason = (($Message -replace '^blocked:\s*', '') -replace '\s*\r?\n\s*', ' ').TrimEnd('。')
    $known = @($diag.Last.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" })
    if ($diag.LastFailure) { $known += "最后失败查询=$(& $failureText)" }
    $known = if ($known.Count) { $known -join '，' } else { '无' }
    $scope = if ($diag.Isolated) {
        '本轮已启动的隔离服务和自建夹具已按原流程收尾，失败轮 MongoDB 数据目录保留在上方“保留 MongoDB 数据目录”所列位置'
    } else { '本轮未启动隔离库、服务和 PlayMode' }
    "blocked: [$($diag.Current)] $reason。已知状态：$known。下一步：$scope；核对 editor status 的 projectPath 为 $project 且 status=ready、" +
        "test status 不是 running/pending/starting、scene list_open 没有 isDirty=true 的场景、联机夹具 $fixture 不存在后再重跑。" +
        '脚本没有保存或丢弃场景，没有重发编译或测试，没有取消测试或重启 Editor'
}.GetNewClosure()

# 退出码：0 通过，1 编译或测试失败，2 环境类问题（首个 blocked: 行见 $describe）。
trap {
    if ($_.Exception.Message -like 'blocked: *') { & $describe $_.Exception.Message; & $report 'blocked'; exit 2 }
    & $report 'failed'
    break
}

$prop = { param($Object, [string] $Name) if ($null -ne $Object -and $Object.PSObject.Properties[$Name]) { $Object.$Name } }

# 规则文件（与门槛、editor-wait 共读）：测试状态清单、查询失败上限、轮询与重查间隔；缺失、无法解析或缺项都 blocked。
# 与 core.editor_rules 同口径：pollSeconds 和各 *DeadlineSeconds 须大于 0（0 会紧密轮询或立即到期），次数可以为 0。
$rules = try { Get-Content -LiteralPath $rulesFile -Raw | ConvertFrom-Json } catch { $null }
$badRules = @(
    foreach ($name in 'busyTestStatuses', 'idleTestStatuses') { if (-not @(& $prop $rules $name | Where-Object { $_ -is [string] }).Count) { $name } }
    foreach ($name in 'maxQueryFailures', 'pollSeconds', 'compileFailedRechecks', 'compileFailedRecheckSeconds', 'onlineDeadlineSeconds') {
        $value = & $prop $rules $name
        $floor = if ($name -eq 'pollSeconds' -or $name -like '*DeadlineSeconds') { 1 } else { 0 }
        if ($value -isnot [long] -or $value -lt $floor) { $name }
    }
)
if ($badRules.Count) { throw "blocked: 规则文件缺失或损坏：$rulesFile（$($badRules -join '、') 缺失或无效）" }
if (-not $PSBoundParameters.ContainsKey('TimeoutSeconds')) { $TimeoutSeconds = $rules.onlineDeadlineSeconds }

$given = Resolve-Path -LiteralPath $ProjectPath -ErrorAction SilentlyContinue
if (-not $given -or $given.ProviderPath.TrimEnd('\', '/') -ne $project) {
    throw "blocked: -ProjectPath $ProjectPath 不是本检出的 Unity 工程，应为 $project"
}
# 要启动隔离库的模式先找 MongoDB，缺失时在触碰 Editor 之前就 blocked；只编译、只预检不找。
if ($Mode -in 'Full', 'SkipCompile') { $mongoPath = Resolve-MongoExe $MongoExe }
if (-not (Test-Path -LiteralPath $cli)) { throw "blocked: 缺少项目 Unity CLI：$cli，按 unity-cli 技能的安装与验收准备" }

# 用闭包而非函数：Run-Isolated.ps1 会遮蔽 $project 等同名变量，函数体按调用方作用域取值。
# CLI 的 stderr（日志、上一轮失败摘要）丢弃，原始输出不进结果。
$query = {
    param([string[]] $Arguments)
    $text = (& $cli command --project-path $project @Arguments --format json --no-log-proxy 2>$null) -join "`n"
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = "$text".Trim() }
}.GetNewClosure()

$parse = { param([string] $Text) if ($Text) { try { $Text | ConvertFrom-Json } catch { $null } } }

# 失败原因只取 CLI 错误的 code 与 message 首行，不带原始输出。
$reasonOf = {
    param($Result)
    $json = & $parse $Result.Text
    $first = @(& $prop $json 'errors') | Select-Object -First 1
    $text = "$(& $prop $first 'code') $(& $prop $first 'message')".Trim()
    if (-not $text) { $text = "$(& $prop $json 'message')".Trim() }
    if (-not $text) { $text = '输出为空或无法解析' }
    $text = ($text -split '\r?\n')[0]
    $text.Substring(0, [Math]::Min($maxReasonChars, $text.Length))
}.GetNewClosure()
$why = { param($Result) "退出码 $($Result.Code)，$(& $reasonOf $Result)" }.GetNewClosure()

# 默认解析：要求带 status；test 查询按规则文件三分类写进 Activity（busy、idle、unknown）。
# test status 结束于失败轮时非零退出但 stdout 仍是完整状态，idle 时照收。
$parseStatus = {
    param($Result, [string[]] $Arguments)
    $state = & $parse $Result.Text
    $status = & $prop $state 'status'
    if ($null -eq $status) { return }
    if ($Arguments[0] -eq 'test') {
        $activity = if ($status -in $rules.busyTestStatuses) { 'busy' } elseif ($status -in $rules.idleTestStatuses) { 'idle' } else { 'unknown' }
        $state | Add-Member -NotePropertyName Activity -NotePropertyValue $activity
        if ($Result.Code -and $activity -ne 'idle') { return }
    } elseif ($Result.Code) { return }
    $state
}.GetNewClosure()

# 场景：单条、数组或逐行记录都要逐条带布尔 isDirty；空白、无法解析或缺 isDirty 都不能当成干净。
$parseScenes = {
    param($Result)
    if ($Result.Code -or -not $Result.Text) { return }
    $records = try { @($Result.Text | ConvertFrom-Json) } catch {
        try { @($Result.Text -split '\r?\n' | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json }) } catch { $null }
    }
    if ($null -eq $records) { return }
    $records = @($records)
    if (-not $records.Count -or @($records | Where-Object { $null -eq $_ -or (& $prop $_ 'isDirty') -isnot [bool] }).Count) { return }
    [pscustomobject]@{ Records = $records }
}.GetNewClosure()

# 只读查询层：查询、解析、三分类、轮询计数、查询失败计数和最后失败记录（查询名、退出码、尾部输出）都在这里。
# 成功返回解析结果，失败返回 $null。
$read = {
    param([string[]] $Arguments, [scriptblock] $Parse = $parseStatus)
    $stage = $diag.Stages[$diag.Current]
    $stage.Polls++
    $result = & $query $Arguments
    $state = & $Parse $result $Arguments
    if ($null -ne $state) { return $state }
    $stage.QueryFailures++
    $diag.LastFailure = [pscustomobject]@{ query = $Arguments[0..1] -join ' '; exitCode = $result.Code; tail = & $reasonOf $result }
    $null
}.GetNewClosure()

$assertProject = {
    param($Editor)
    $diag.Last['editor'] = "$(& $prop $Editor 'status')"
    if ("$(& $prop $Editor 'projectPath')".TrimEnd('\', '/') -ne $project) {
        throw "blocked: Unity Editor 工程不符：projectPath=$(& $prop $Editor 'projectPath')，应为 $project"
    }
}.GetNewClosure()

# 读一次 editor status 并核对工程；读不到即 blocked。
$readEditor = {
    $editor = & $read @('editor', 'status')
    if ($null -eq $editor) { throw "blocked: Unity Editor 未连接或无响应（$(& $failureText)）" }
    & $assertProject $editor
    $editor
}.GetNewClosure()

# Editor 已稳定：ready、不在编译、不在域重载。
$settled = {
    param($State)
    $State.status -eq 'ready' -and -not (& $prop $State 'compiling') -and -not (& $prop $State 'domainReloadInProgress')
}.GetNewClosure()

# 等待：轮询只读状态直到 $Done 为真；$Arguments 为空时只按间隔求 $Done（如状态文件）。
# 查询连续失败超过上限或整次运行的总期限用尽时 blocked，不重发触发命令；$Expiry 替换默认的到期说明。
$wait = {
    param([string[]] $Arguments, [scriptblock] $Done, [string] $What, [string] $Expiry = '')
    $failures = 0
    while ($true) {
        if (-not $Arguments) {
            if (& $Done) { return }
        } else {
            $state = & $read $Arguments
            if ($null -eq $state) {
                if (++$failures -gt $rules.maxQueryFailures) {
                    throw "blocked: $What：$($Arguments -join ' ') 连续 $failures 次查询失败，Editor 可能已断开（$(& $failureText)）"
                }
            } else {
                $failures = 0
                if (& $Done $state) { return $state }
            }
        }
        if ($clock.Elapsed.TotalSeconds -gt $TimeoutSeconds) {
            $diag.Stages[$diag.Current].Expired++
            throw "blocked: $What：总期限 $TimeoutSeconds 秒已用尽，$(if ($Expiry) { $Expiry } else { '结果未知' })"
        }
        Start-Sleep -Seconds $rules.pollSeconds
    }
}.GetNewClosure()

# path、name 只用于列出脏场景（未命名场景实测两者都是空字符串），缺失或为 null 不影响判定。
$checkScenes = {
    $scenes = & $read @('scene', 'list_open') $parseScenes
    if ($null -eq $scenes) { throw "blocked: scene list_open 响应为空或无法解析（$(& $failureText)），不能确认场景已保存" }
    $dirty = @($scenes.Records | Where-Object isDirty | ForEach-Object {
        if (& $prop $_ 'path') { $_.path } elseif (& $prop $_ 'name') { $_.name } else { '未命名场景' }
    })
    $diag.Last['scenes'] = "打开 $($scenes.Records.Count)，未保存 $($dirty.Count)"
    if ($dirty.Count) {
        throw "blocked: 有未保存的场景：$($dirty -join '、')；脚本不保存也不丢弃改动，在 Editor 里保存或撤销后重跑"
    }
}.GetNewClosure()

# 编译前、编译重载后、服务启动后和每段 PlayMode 启动前都核对：工程、Editor 就绪、测试空闲、场景已保存、夹具。
# 返回这次读到的 editor status（编译后核对从中取 codeLoadCount）。
$check = {
    param([switch] $OwnFixture)
    if (-not $OwnFixture -and (Test-Path -LiteralPath $fixture)) {
        throw "blocked: 已存在联机夹具：$fixture，可能有另一次联机验收在运行；脚本不删除它"
    }
    $editor = & $readEditor
    if ($editor.status -ne 'ready') { throw "blocked: Unity Editor 状态为 $($editor.status)，不是 ready" }
    $tests = & $read @('test', 'status', '--detail', 'summary')
    if ($null -eq $tests) { throw "blocked: 无法确定 Unity 测试状态（$(& $failureText)）" }
    $diag.Last['test'] = $tests.status
    if ($tests.Activity -eq 'busy') { throw "blocked: 已有 Unity 测试在运行（test status=$($tests.status)），等它结束；脚本不取消或覆盖" }
    if ($tests.Activity -ne 'idle') { throw "blocked: Unity 测试状态未知：$($tests.status)" }
    & $checkScenes
    $editor
}.GetNewClosure()

# 编译错误逐行打到标准输出（异常消息在 pwsh 的错误视图里会被压成一行，门槛也从标准输出取这一段），再以失败结束。
$compileFailure = {
    param($State)
    $errors = @(& $prop $State 'errors' | Where-Object { $_ })
    "Unity 编译未通过（$($errors.Count) 个错误）："
    if ($errors.Count) { $errors | Select-Object -First 20 }
    else { 'errors 为空：调用前由导入触发的那次编译失败了，按 unity-cli 带 since 游标读 console 的 error' }
    throw "Unity 编译未通过（$($errors.Count) 个错误），错误见上方"
}.GetNewClosure()

$failed = { param($State) [bool](@(& $prop $State 'errors' | Where-Object { $_ }).Count -or (& $prop $State 'failed')) }.GetNewClosure()
# 编译结果是否有错：修好编译后的那次重载里，原生 compilationFailed 会短暂保持 true；只有限重查只读状态，不重发编译。
$compileBroken = {
    param($State)
    if (& $failed $State) { return $State }
    for ($i = 0; (& $prop $State 'compilationFailed') -and $i -lt $rules.compileFailedRechecks; $i++) {
        Start-Sleep -Seconds $rules.compileFailedRecheckSeconds
        $again = & $read @('script', 'recompile_status')
        if ($again -and $again.status -in 'completed', 'up_to_date') { $State = $again }
    }
    if ((& $failed $State) -or (& $prop $State 'compilationFailed')) { $State }
}.GetNewClosure()

# 活动平台：别的平台下 Game 视图方向和布局不同，界面用例会误报。门槛用的模式 blocked，Full 可能是有意在别的平台上跑，只提醒。
$checkPlatform = {
    $settings = & $read @('build', 'get_settings') {
        param($Result)
        if (-not $Result.Code) { & $parse $Result.Text | Where-Object { & $prop $_ 'active-build-target' } }
    }.GetNewClosure()
    $platform = & $prop $settings 'active-build-target'
    $diag.Last['platform'] = if ($platform) { $platform } else { '未知' }
    if ($platform -eq $expectedPlatform) { return }
    $problem = if ($platform) { "活动平台为 $platform，不是 $expectedPlatform，界面用例可能误报" }
               else { "无法确定活动平台（$(& $failureText)）" }
    if ($Mode -ne 'Full') { throw "blocked: $problem；切回 $expectedPlatform 后重跑" }
    "提醒：$problem"
}.GetNewClosure()

$null = & $check
& $checkPlatform
if ($Mode -eq 'PrecheckOnly') { 'Unity 预检通过'; & $report 'passed'; exit 0 }

& $enter '编译'
if ($Mode -eq 'SkipCompile') {
    # 不触发编译，只读核对待测的那一版编译结果；不符就 blocked，由调用方先编译。
    $compileFirstHint = '；先以 -Mode CompileOnly 编译，再用它输出的 codeLoadCount 重跑'
    $editor = & $readEditor
    $diag.CodeLoadCount = & $prop $editor 'codeLoadCount'
    $diag.Last['codeLoadCount'] = $diag.CodeLoadCount
    if ($diag.CodeLoadCount -ne $ExpectCodeLoadCount -or -not (& $settled $editor)) {
        throw "blocked: 当前代码版本 codeLoadCount=$($diag.CodeLoadCount)、status=$($editor.status)，不是待测的 codeLoadCount=$ExpectCodeLoadCount$compileFirstHint"
    }
    $compile = & $read @('script', 'recompile_status')
    if ($null -eq $compile) { throw "blocked: 无法确认上次编译结果（$(& $failureText)）$compileFirstHint" }
    $diag.Last['compile'] = $compile.status
    if ($compile.status -notin 'completed', 'up_to_date') {
        throw "blocked: 上次编译状态为 $($compile.status)，不是 completed 或 up_to_date$compileFirstHint"
    }
    $compileError = & $compileBroken $compile
    if ($compileError) {
        $count = @(& $prop $compileError 'errors' | Where-Object { $_ }).Count
        throw "blocked: 上次编译未通过（errors $count 条，compilationFailed=$(& $prop $compileError 'compilationFailed')）$compileFirstHint"
    }
} else {
    $diag.RecompileCalls++
    $trigger = & $query @('script', 'recompile')
    $triggered = & $prop (& $parse $trigger.Text) 'status'
    $diag.Last['compile'] = "recompile=$triggered"
    if ($trigger.Code -and $triggered -eq 'failed') {
        # 没有可编译的改动但仍有编译错误：recompile 非零退出并回 failed，错误在 recompile_status 里，只读一次。
        & $compileFailure (& $read @('script', 'recompile_status'))
    }
    # 触发命令只回 compiling、up_to_date 或 failed（com.unity.pipeline RecompileCommand.Recompile，#318 实测）；
    # triggered 只写进状态文件，由下面的 recompile_status 轮询读到。
    if ($trigger.Code -or $triggered -notin 'compiling', 'up_to_date') {
        throw "blocked: script recompile 未确认启动（$(& $why $trigger)），编译是否开始未知"
    }
    $compile = & $wait @('script', 'recompile_status') {
        param($State)
        $diag.Last['compile'] = $State.status
        if ($State.status -in 'completed', 'up_to_date') { return $true }
        if ($State.status -in 'triggered', 'compiling') { return $false }
        throw "blocked: 编译状态未知：$($State.status)"
    } '等待编译'
    $compileError = & $compileBroken $compile
    if ($compileError) { & $compileFailure $compileError }
    & $wait @('editor', 'status') { param($State) & $assertProject $State; & $settled $State } '等待编译后的域重载' | Out-Null

    & $enter '编译后核对'
    $editor = & $check
    $diag.CodeLoadCount = & $prop $editor 'codeLoadCount'
    if ($Mode -eq 'CompileOnly') { "Unity 编译通过：codeLoadCount=$($diag.CodeLoadCount)"; & $report 'passed'; exit 0 }
}

# 起服务前用编译后的用例清单核对每一段过滤，免得跑到写错的那段才作废整轮；[Explicit] 用例按名过滤选不中，不算匹配。
if ($filterNames.Count) {
    $listed = & $read @('test', 'list', '--mode', 'playmode') {
        param($Result)
        if ($Result.Code) { return }
        $names = try { @($Result.Text -split '\r?\n' | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json } |
            Where-Object { -not (& $prop $_ 'Explicit') } | ForEach-Object FullName) } catch { @() }
        if ($names.Count) { [pscustomobject]@{ Names = $names } }
    }.GetNewClosure()
    if ($null -eq $listed) { throw "blocked: 读不到 PlayMode 用例清单（$(& $failureText)），无法核对 -TestFilter" }
    $unmatched = @($filterNames | Where-Object { $name = $_
        -not @($listed.Names | Where-Object { $_.Contains($name, [StringComparison]::OrdinalIgnoreCase) }).Count })
    if ($unmatched.Count) {
        throw "-TestFilter 有 $($unmatched.Count) 段未匹配任何 PlayMode 用例：'$($unmatched -join "'、'")'；没有起服务和跑测试。MergeAuthority 用例在 Run-Isolated.ps1 里跑"
    }
}

# 闭包看不到本脚本的函数，取出脚本块按变量捕获。
$formatFailures = ${function:Format-TestFailures}
$exercise = {
    param([int] $AuthPort, [int] $GatePort, [string] $RunDirectory)

    # Run-Isolated 回调到这里时 MongoDB 数据目录和服务都已创建；之前抛出的 blocked 只来自 MongoDB 查找，此时什么都还没建。
    $diag.Isolated = $true
    & $enter '服务启动后核对'
    $null = & $check
    # CreateNew 确保只清理本次运行创建的夹具。
    $file = [IO.File]::Open($fixture, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    $parkedShots = $null
    try {
        try {
            # 第三行是玩法目录，换规则的用例在那里交运维命令。
            $bytes = [Text.Encoding]::UTF8.GetBytes("$AuthPort`n$GatePort`n$(Join-Path $RunDirectory 'gameplay')`n")
            $file.Write($bytes, 0, $bytes.Length)
        } finally { $file.Dispose() }

        # 取图目录存在时用例会取图并放慢；不带过滤的整轮不要图，先挪开，结束时（含失败和 blocked）在下面的 finally 挪回。
        if (-not $TestFilter -and (Test-Path -LiteralPath $shots)) {
            $away = "$shots.$([Guid]::NewGuid().ToString('N'))"
            try { [IO.Directory]::Move($shots, $away) }
            catch { throw "blocked: 取图目录挪不开（$($_.Exception.InnerException.Message)）：$shots，关掉占用它的程序后重跑" }
            $parkedShots = $away
            "取图目录已挪开，本轮不存截图（Library 下的 DGame.PartyCapture、DGame.ToolSample、DGame.AssistCapture 不挪，存在时照样录制、放慢）：$away"
        }

        & $enter 'PlayMode'
        # 多个片段逐段运行，夹具与服务进程只起一次；每段一份 results-<段号>.json，段间重新核对 Editor。
        $names = if ($filterNames.Count) { $filterNames } else { @('') }
        $done = 0
        $runs = [Collections.Generic.List[object]]::new()
        $printFailures = { $runs | ForEach-Object { $_.Failures } | Write-Output }
        try {
            foreach ($name in $names) {
                $diag.Last['PlayMode'] = "已结束 $done/$($names.Count) 段"
                $null = & $check -OwnFixture
                $before = if (Test-Path -LiteralPath $statusFile) { (Get-Item -LiteralPath $statusFile).LastWriteTimeUtc } else { [datetime]::MinValue }
                $filter = if ($name) { @('--filter', $name, '--filter-type', 'testname') }
                          else { @('--filter', 'DGame.MergeBoard.PlayModeTests', '--filter-type', 'assembly') }
                $started = & $query (@('test', 'run', '--mode', 'playmode') + $filter + @('--async-tests', 'true'))
                if ($started.Code) { throw "blocked: 第 $($done + 1) 段 test run 未确认启动（$(& $why $started)），测试是否已开始未知" }
                # Pipeline 状态不带运行 ID：先等状态文件在本次启动后更新，再等运行结束，免得读到上一轮的结果。
                & $wait $null {
                    (Test-Path -LiteralPath $statusFile) -and (Get-Item -LiteralPath $statusFile).LastWriteTimeUtc -gt $before
                } '等待本次测试状态' '未观察到本次测试写入的新状态，不能采信旧结果'
                $result = & $wait @('test', 'status') {
                    param($State)
                    $diag.Last['test'] = $State.status
                    if ($State.Activity -eq 'busy') { return $false }
                    if ($State.Activity -eq 'idle') { return $true }
                    throw "blocked: Unity 测试状态未知：$($State.status)"
                } '等待 PlayMode 测试'
                $done++
                $diag.Last['PlayMode'] = "已结束 $done/$($names.Count) 段"
                # 测试结束后 Editor 还要退出 Play 模式；等它回到 ready，紧接着的下一条命令才不会撞上 playing。
                & $wait @('editor', 'status') { param($State) & $assertProject $State; $State.status -eq 'ready' } '等待退出 Play 模式' | Out-Null
                $summary = & $prop $result 'summary'
                # 零用例、跳过、失败或未完成都不算通过。
                $ok = $result.status -eq 'completed' -and $summary -and $summary.total -gt 0 -and $summary.passed -eq $summary.total -and
                      -not ($summary.failed -or $summary.skipped -or $summary.inconclusive)
                # 失败详情只保留到下一次 test run：逐段当场取下写进 results-<段号>.json，结束时再逐行列出，便于直接用 -TestFilter 重跑。
                $detail = if (-not $ok) { & $read @('test', 'status', '--detail', 'failures') }
                $resultsPath = Join-Path $RunDirectory "results-$done.json"
                [ordered]@{ segment = $done; filter = $name; status = $result | Select-Object * -ExcludeProperty Activity; failures = $detail } |
                    ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $resultsPath -Encoding utf8
                # 没跑完（如 Play 被停掉）：message 写着最后开始的用例。
                if ($result.status -ne 'completed') { throw "blocked: 测试没有跑完（$($result.status)）：$(& $prop $result 'message')" }
                $runs.Add([pscustomobject]@{ Ok = $ok; Status = $result.status; Summary = $summary; Results = @(& $prop $result 'results')
                                             Failures = @(& $formatFailures $detail $resultsPath) })
            }
        } catch {
            # 中途退出（blocked 或异常）：先列出前几段已取到的失败，再按原异常结束。
            $stopped = $_
            & $printFailures
            throw $stopped
        }
        $sum = { param($key) (@($runs | Where-Object Summary | ForEach-Object { $_.Summary.$key }) | Measure-Object -Sum).Sum }
        if ($runs.Ok -contains $false) {
            & $printFailures
            throw "Unity 联机验收未通过：通过 $(& $sum passed)/$(& $sum total)，失败 $(& $sum failed)，跳过 $(& $sum skipped)，不确定 $(& $sum inconclusive)（状态 $(($runs.Status | Select-Object -Unique) -join '、')）"
        }
        Write-Output "Unity 联机验收通过：$(& $sum passed)/$(& $sum total)"
        # 带过滤时列出全部用例耗时，便于对比；全量只列最慢 5 条，便于发现变慢的用例。
        $slowest = $runs.Results | Sort-Object duration -Descending
        if (-not $TestFilter) { $slowest = $slowest | Select-Object -First 5 }
        $slowest | ForEach-Object { Write-Output ("  {0,6:N1} s  {1}" -f $_.duration, $_.fullName) }
    } finally {
        # 挪不回只提示：不盖掉本次的结果，也不挡住下面清理夹具。
        if ($parkedShots) {
            if (Test-Path -LiteralPath $shots) { "取图目录：$shots 在运行中又出现了，两份都保留，原来那份在 $parkedShots" }
            else {
                try { [IO.Directory]::Move($parkedShots, $shots); "取图目录已挪回：$shots" }
                catch { "取图目录没能挪回（$($_.Exception.InnerException.Message)），留在 $parkedShots" }
            }
        }
        Remove-Item -LiteralPath $fixture
    }
}.GetNewClosure()

& $enter '服务启动'
& (Join-Path $PSScriptRoot 'Run-Isolated.ps1') -MongoExe $mongoPath -Exercise $exercise -RunDirectory $runDir
& $report 'passed'
