param(
    # 省略时按 MergeAuthority.Common.ps1 的 Resolve-MongoExe 查找。
    [string] $MongoExe = '',
    [scriptblock] $Exercise,
    # 本次运行目录；省略时新建 .agents/runs/merge-authority-<guid>/。带 -Exercise 时作为第三个参数传给演练脚本块。
    [string] $RunDirectory = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MergeAuthority.Common.ps1')
# 环境类问题退出码 2；带 -Exercise 时由 Run-UnityOnline.ps1 调用，异常交给调用方统一处理。
trap { if (-not $Exercise -and $_.Exception.Message -like 'blocked: *') { $_.Exception.Message; exit 2 }; break }

$mongoPath = Resolve-MongoExe $MongoExe
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$mainProject = Join-Path $root 'GameServer/Server/Main'
$headlessProject = Join-Path $root 'GameHeadless'
$mainPath = Join-Path $mainProject 'bin/Debug/net10.0/Main.dll'
$headlessPath = Join-Path $headlessProject 'bin/Debug/net10.0/GameHeadless.dll'
$clientPath = Join-Path $PSScriptRoot 'bin/Debug/net10.0/MergeAuthority.dll'
$contractProject = Join-Path $root 'GameServer/Tests/MergeContract'
$contractPath = Join-Path $contractProject 'bin/Debug/net10.0/MergeContract.dll'
$runDir = if ($RunDirectory) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RunDirectory) }
          else { Join-Path $root ('.agents/runs/merge-authority-' + [Guid]::NewGuid().ToString('N')) }
$dbDir = Join-Path $runDir 'database'
New-Item -ItemType Directory -Path $runDir -Force | Out-Null
"隔离测试记录 $runDir"

$projects = if ($Exercise) { @($mainProject) } else { @($mainProject, $headlessProject, $PSScriptRoot, $contractProject) }
foreach ($project in $projects) {
    dotnet build $project --nologo -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw "构建失败 $project" }
}
# 验收程序开局后把服务器下发的开局存档交给 Headless，生成的报告写到这里，两个阶段共用。
$replay = Join-Path $runDir 'headless.json'
if (!$Exercise) {
    # 玩法模块只在 gameplay/ 里：程序目录若也有一份，就是宿主又静态引用了它。
    $mainOutput = Split-Path $mainPath
    foreach ($name in @('Gameplay.dll', 'DGame.SharedGameplay.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $mainOutput "gameplay/$name"))) { throw "服务端输出缺少 gameplay/$name" }
        if (Test-Path -LiteralPath (Join-Path $mainOutput $name)) { throw "服务端程序目录不应有 $name，宿主静态引用了玩法模块" }
    }
    'PASS [玩法模块] 服务端输出只在 gameplay/ 带玩法模块，程序目录没有'
    dotnet $headlessPath > (Join-Path $runDir 'headless-baseline.json')
    if ($LASTEXITCODE -ne 0) { throw 'Headless 基线验证失败' }
    # 版本协商契约（受控序列化，不启动 Fantasy）：客户端生成物编码请求 → 服务端 Gate 互转与 Inner 往返 → 客户端解码响应。
    $contractDir = Join-Path $runDir 'contract'
    & dotnet $clientPath --contract-encode $contractDir
    if ($LASTEXITCODE -ne 0) { throw '版本协商契约：客户端编码失败' }
    & dotnet $contractPath $contractDir
    if ($LASTEXITCODE -ne 0) { throw '版本协商契约：服务端往返失败' }
    & dotnet $clientPath --contract-decode $contractDir
    if ($LASTEXITCODE -ne 0) { throw '版本协商契约：客户端解码失败' }
}

$portReservations = [System.Collections.Generic.HashSet[int]]::new()
function Get-LoopbackPort([switch] $Udp) {
    do {
        if ($Udp) {
            $socket = [System.Net.Sockets.UdpClient]::new(
                [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 0))
            try { $port = $socket.Client.LocalEndPoint.Port } finally { $socket.Dispose() }
        } else {
            $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
            $listener.Start()
            try { $port = $listener.LocalEndpoint.Port } finally { $listener.Stop() }
        }
    } until ($portReservations.Add($port))
    return $port
}

$mongoPort = Get-LoopbackPort
$authPort = 0
$gatePort = 0
$processIds = [System.Collections.Generic.List[int]]::new()
$config = Get-Content -LiteralPath (Join-Path (Split-Path $mainPath) 'Fantasy.jsonc') -Raw |
    ConvertFrom-Json -AsHashtable
foreach ($world in $config.worlds) {
    foreach ($database in $world.databases) {
        $database.connection = '${DGAME_MERGE_TEST_MONGO}'
    }
}
foreach ($machine in $config.machines) {
    $machine.outerIP = '127.0.0.1'
    $machine.outerBindIP = '127.0.0.1'
    $machine.innerBindIP = '127.0.0.1'
    foreach ($process in $machine.processes) {
        $processIds.Add($process.id)
        foreach ($scene in $process.scenes) {
            $scene.innerPort = Get-LoopbackPort
            if ($scene.Contains('outer')) {
                $scene.outer.port = Get-LoopbackPort -Udp:($scene.outer.protocol -eq 'KCP')
                if ($scene.type -eq 'Authentication' -and $authPort -eq 0) { $authPort = $scene.outer.port }
                if ($scene.type -eq 'Gate' -and $gatePort -eq 0) { $gatePort = $scene.outer.port }
            }
        }
    }
}
if ($authPort -eq 0 -or $gatePort -eq 0) { throw '隔离测试需要 Authentication 及 Gate KCP 端口' }
$configPath = Join-Path $runDir 'Fantasy.isolated.json'
$config | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $configPath -Encoding utf8

$dotnetPath = (Get-Command dotnet).Source
$mongoLog = Join-Path $runDir 'mongo.log'
$mongo = $null
# 每次运行独立生成的临时签发材料，所有进程共用（Release 阶段 Authentication 与 Gate 分属不同进程），不写日志。
$rsa = [System.Security.Cryptography.RSA]::Create(2048)
try { $signingKey = [Convert]::ToBase64String($rsa.ExportRSAPrivateKey()) } finally { $rsa.Dispose() }
$environment = @{
    DGAME_MERGE_TEST_MONGO = "mongodb://127.0.0.1:$mongoPort/?serverSelectionTimeoutMS=5000"
    DGAME_MERGE_TEST_USER = ('merge_' + [Guid]::NewGuid().ToString('N')).Substring(0, 24)
    DGAME_MERGE_TEST_PASSWORD = [Guid]::NewGuid().ToString('N')
    DGAME_ACCOUNT_TOKEN_KEY = $signingKey
}
# 重启阶段按发布方式绑定版本目录、环境标识和 PlayVersion，另绑版本协商的目标发布号、代次、最低宿主和切换通知演练代次；
# 演练阶段沿用开发目录约定，不绑协商目标。
$releaseBinding = @('DGAME_CONFIG_ROOT', 'DGAME_ENVIRONMENT', 'DGAME_PLAY_VERSION',
    'DGAME_TARGET_RELEASE', 'DGAME_RELEASE_GENERATION', 'DGAME_MIN_HOST_VERSION', 'DGAME_MERGE_SWITCH_DRILL')
$previousEnvironment = @{}
# PowerShell 把 $null 实参转成空串，会留下值为空的变量；未设置的用 [NullString] 删除。
function Set-ProcessVariable([string] $Name, $Value) {
    if ($null -eq $Value) { [Environment]::SetEnvironmentVariable($Name, [NullString]::Value) }
    else { [Environment]::SetEnvironmentVariable($Name, $Value) }
}
foreach ($name in @($environment.Keys) + $releaseBinding) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
    Set-ProcessVariable $name $environment[$name]
}

$passed = $false
$onlyZeroMatch = $false
try {
    New-Item -ItemType Directory -Path $dbDir | Out-Null
    # 开放测试命令：回执与写档用例用故障点模拟“已写入但报错”。
    $mongo = Start-Process -FilePath $mongoPath -ArgumentList @(
        '--bind_ip', '127.0.0.1', '--port', $mongoPort, '--dbpath', ('"{0}"' -f $dbDir),
        '--logpath', ('"{0}"' -f $mongoLog), '--setParameter', 'enableTestCommands=1'
    ) -WindowStyle Hidden -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        $mongo.Refresh()
        if ($mongo.HasExited) { throw "MongoDB 已退出 ($($mongo.ExitCode))" }
        Start-Sleep -Milliseconds 200
        $mongoReady = (Test-Path -LiteralPath $mongoLog) -and
            (Select-String -LiteralPath $mongoLog -Pattern '"msg":"Waiting for connections"' -Quiet)
    } until ($mongoReady -or [DateTime]::UtcNow -ge $deadline)
    if (!$mongoReady) { throw 'MongoDB 启动超时' }

    function Start-Server([string] $Log, [string] $Mode, [string[]] $ExtraArgs) {
        Start-Process -FilePath $dotnetPath -ArgumentList (@(('"{0}"' -f $mainPath), '-m', $Mode, '-c', ('"{0}"' -f $configPath)) + $ExtraArgs) `
            -WorkingDirectory $mainProject -RedirectStandardOutput "$Log.out.log" -RedirectStandardError "$Log.err.log" -WindowStyle Hidden -PassThru
    }

    # 演练阶段（含 -Exercise 回调）用 Develop，一个系统进程启动配置里的全部进程；
    # 重启阶段按正式部署方式用 Release，每个进程 id 各一个系统进程，GM 指令应被拒绝。
    $phases = if ($Exercise) { @('exercise') } else { @('exercise', 'reload') }
    $startupSeconds = 40
    foreach ($phase in $phases) {
        $mode = if ($phase -eq 'reload') { 'Release' } else { 'Develop' }
        if ($phase -eq 'reload') {
            # 发布方式：本版 Binary 复制到独立版本目录，由部署绑定显式指定；验收程序继承同一绑定，核对认证响应的区服来自该目录。
            $releaseConfig = Join-Path $runDir 'release/Configs/Binary'
            New-Item -ItemType Directory -Path $releaseConfig -Force | Out-Null
            Copy-Item -Path (Join-Path $root 'GameServer/Configs/Binary/*.bytes') -Destination $releaseConfig
            $funcParam = Get-Content -LiteralPath (Join-Path $root 'GameServer/Configs/Json/tbfuncparamconfig.json') -Raw | ConvertFrom-Json
            $baseline = Get-Content -LiteralPath (Join-Path $runDir 'headless-baseline.json') -Raw | ConvertFrom-Json
            [Environment]::SetEnvironmentVariable('DGAME_CONFIG_ROOT', $releaseConfig)
            [Environment]::SetEnvironmentVariable('DGAME_ENVIRONMENT', @($funcParam)[0].EnvironmentId)
            [Environment]::SetEnvironmentVariable('DGAME_PLAY_VERSION', $baseline.Version.PlayVersion)
            [Environment]::SetEnvironmentVariable('DGAME_TARGET_RELEASE', 'kcp-release-target')
            [Environment]::SetEnvironmentVariable('DGAME_RELEASE_GENERATION', '3')
            [Environment]::SetEnvironmentVariable('DGAME_MIN_HOST_VERSION', '1.2.0')
            [Environment]::SetEnvironmentVariable('DGAME_MERGE_SWITCH_DRILL', '5')

            # 坏版本不得就绪：缺表、错表由宿主报出，表结构合法但规则不成立由玩法模块报出。库里的存档不受影响，随后重启阶段恢复的是原进度。
            foreach ($broken in @(
                    @('missing-table', { param($orders) Remove-Item -LiteralPath $orders }, '缺少配置文件'),
                    @('wrong-table', { param($orders) Copy-Item -LiteralPath (Join-Path (Split-Path $orders) 'tbtextconfig.bytes') -Destination $orders -Force }, '读取 tbmergeorderconfig.bytes 失败'),
                    @('empty-table', { param($orders) [IO.File]::WriteAllBytes($orders, [byte[]] @(0)) }, '二合规则装配失败'))) {
                $brokenConfig = Join-Path $runDir "refused-$($broken[0])"
                Copy-Item -LiteralPath $releaseConfig -Destination $brokenConfig -Recurse
                & $broken[1] (Join-Path $brokenConfig 'tbmergeorderconfig.bytes')
                [Environment]::SetEnvironmentVariable('DGAME_CONFIG_ROOT', $brokenConfig)
                $log = Join-Path $runDir "refused-$($broken[0])"
                try { Assert-NotReady $broken[0] (Start-Server $log $mode @('-p', $processIds[0])) $log $broken[2] }
                finally { [Environment]::SetEnvironmentVariable('DGAME_CONFIG_ROOT', $releaseConfig) }
            }
        }
        # 启动计划：每项一个系统进程及其日志，Expected 是该日志里应有的 Startup Complete 条数。
        $plan = @(if ($mode -eq 'Release') {
            foreach ($id in $processIds) {
                [pscustomobject]@{ Name = "$mode 进程 $id"; Log = Join-Path $runDir "server-$phase-$id"
                    ExtraArgs = @('-p', $id); Expected = 1; Started = 0; Process = $null }
            }
        } else {
            [pscustomobject]@{ Name = "$mode 进程"; Log = Join-Path $runDir "server-$phase"
                ExtraArgs = @(); Expected = $processIds.Count; Started = 0; Process = $null }
        })
        $total = ($plan | Measure-Object -Property Expected -Sum).Sum
        try {
            foreach ($server in $plan) { $server.Process = Start-Server $server.Log $mode $server.ExtraArgs }

            $deadline = [DateTime]::UtcNow.AddSeconds($startupSeconds)
            do {
                Start-Sleep -Milliseconds 200
                foreach ($server in $plan) {
                    if ($server.Process.HasExited) {
                        throw "Fantasy $($server.Name) 提前退出 ($($server.Process.ExitCode))，日志 $($server.Log).out.log / .err.log"
                    }
                    $server.Started = [Math]::Min($server.Expected,
                        @(Select-String -LiteralPath "$($server.Log).out.log" -Pattern 'Startup Complete').Count)
                }
                $pending = @($plan | Where-Object { $_.Started -lt $_.Expected })
            } until ($pending.Count -eq 0 -or [DateTime]::UtcNow -ge $deadline)
            if ($pending.Count -gt 0) {
                $started = ($plan | Measure-Object -Property Started -Sum).Sum
                throw "Fantasy $startupSeconds 秒内未全部启动（已启动 $started/$total）：$(($pending | ForEach-Object Name) -join '、')，日志在 $runDir"
            }
            "PASS Fantasy $mode 已启动 ($total 个进程，$($plan.Count) 个系统进程)"

            if ($Exercise) {
                & $Exercise $authPort $gatePort $runDir
            } else {
                & $dotnetPath $clientPath "127.0.0.1:$authPort" "127.0.0.1:$gatePort" $headlessPath $replay $phase |
                    Tee-Object -FilePath (Join-Path $runDir "client-$phase.log")
                if ($LASTEXITCODE -ne 0) { throw "KCP 验收失败 ($LASTEXITCODE)" }
            }
        } finally {
            foreach ($server in @($plan | Where-Object Process)) {
                # 进程可能在检查与停止之间自行退出；忽略这次报错，继续停后面的进程。
                if (!$server.Process.HasExited) { Stop-Process -InputObject $server.Process -ErrorAction SilentlyContinue }
                $server.Process.WaitForExit()
            }
        }
    }
    # 日志与报告不得含签发材料：取临时私钥中段（各密钥开头相同）逐文件查找。
    $marker = $signingKey.Substring(16, 64)
    $leaked = @(Get-ChildItem -LiteralPath $runDir -File -Recurse | Where-Object { $_.FullName -notlike "$dbDir*" } |
        Where-Object { Select-String -LiteralPath $_.FullName -Pattern $marker -SimpleMatch -Quiet })
    if ($leaked.Count -gt 0) { throw "日志含签发材料：$(($leaked | ForEach-Object Name) -join '、')" }
    "PASS 日志与报告不含签发材料（$(@(Get-ChildItem -LiteralPath $runDir -File -Recurse | Where-Object { $_.FullName -notlike "$dbDir*" }).Count) 个文件）"
    $passed = $true
} catch {
    # 演练脚本块在异常数据里标记“本次只有过滤零匹配、没有真失败”：什么都没跑，数据库没有排查价值。
    $onlyZeroMatch = [bool] $_.Exception.Data['DGame.OnlyZeroMatch']
    throw
} finally {
    $mongoStopped = $false
    try {
        if ($null -ne $mongo) {
            if (!$mongo.HasExited) { Stop-Process -InputObject $mongo }
            $mongo.WaitForExit()
        }
        $mongoStopped = $true
    } finally {
        foreach ($name in $previousEnvironment.Keys) {
            Set-ProcessVariable $name $previousEnvironment[$name]
        }
        # 通过或只有过滤零匹配的数据库没有排查价值，MongoDB 退出后删除；有真失败、blocked 或中断时保留现场。日志与报告都不删。
        if (($passed -or $onlyZeroMatch) -and $mongoStopped) {
            if (!$passed) { "过滤零匹配，删除 MongoDB 数据目录：$dbDir" }
            try { Remove-Item -LiteralPath $dbDir -Recurse -Force }
            catch { Write-Warning "删除 MongoDB 数据目录失败：$dbDir：$($_.Exception.Message)" }
        } else {
            if (Test-Path -LiteralPath $dbDir) { "保留 MongoDB 数据目录：$dbDir" }
            '历史数据目录预览：python -X utf8 .agents/scripts/workflow.py clean-fixture-db（--apply 删除须用户确认）'
        }
    }
}
