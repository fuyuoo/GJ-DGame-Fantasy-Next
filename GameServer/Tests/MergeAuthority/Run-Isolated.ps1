param(
    # 省略时按 MergeAuthority.Common.ps1 的 Resolve-MongoExe 查找。
    [string] $MongoExe = '',
    [scriptblock] $Exercise,
    # 本次运行目录；省略时新建 .agents/runs/merge-authority-<guid>/。带 -Exercise 时作为第三个参数传给演练脚本块。
    [string] $RunDirectory = '',
    # 改某个阶段的用例时用：演练阶段只跑主流程，之后直接跳到它，中间的阶段只做绑定、不起服务也不验收。不能当作完整结果。
    [ValidateSet('', 'switch', 'settle', 'release')] [string] $From = '',
    # 改演练阶段某几组的用例时用："<组名>|<组名>"，只起演练阶段、只跑这几组。组名见 Program.cs 的 ExerciseGroup，写错时会列出全部。不能当作完整结果。
    [string] $Only = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MergeAuthority.Common.ps1')
# 环境类问题退出码 2；带 -Exercise 时由 Run-UnityOnline.ps1 调用，异常交给调用方统一处理。
trap { if (-not $Exercise -and $_.Exception.Message -like 'blocked: *') { $_.Exception.Message; exit 2 }; break }

# 用法错误不算一次运行：不建运行目录，退出码 2。
$onlyGiven = $PSBoundParameters.ContainsKey('Only')
if ($onlyGiven -and ($From -or $Exercise)) { '用法错误：-Only 不能与 -From 或 -Exercise 同时给'; exit 2 }

$mongoPath = Resolve-MongoExe $MongoExe
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$mainProject = Join-Path $root 'GameServer/Server/Main'
$headlessProject = Join-Path $root 'GameHeadless'
$mainPath = Join-Path $mainProject 'bin/Debug/net10.0/Main.dll'
$headlessPath = Join-Path $headlessProject 'bin/Debug/net10.0/GameHeadless.dll'
$clientPath = Join-Path $PSScriptRoot 'bin/Debug/net10.0/MergeAuthority.dll'
$contractProject = Join-Path $root 'GameServer/Tests/MergeContract'
$contractPath = Join-Path $contractProject 'bin/Debug/net10.0/MergeContract.dll'
function Build-Project([string] $Project) {
    dotnet build $Project --nologo -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw "构建失败 $Project" }
}

# 演练阶段要跑的组，空表示全跑；组名只在验收程序的表里定义，先编译它再取。
$groups = @()
if ($onlyGiven -or $From) {
    Build-Project $PSScriptRoot
    $known = @(& dotnet $clientPath --groups)
    if ($LASTEXITCODE -ne 0 -or !$known.Count) { throw '验收程序没有报出演练阶段的组名' }
    if ($From) { $groups = @($known[0]) }  # 第一组是主流程，后面的阶段只用它留下的数据
    else {
        $wanted = @($Only -split '\|' | ForEach-Object Trim)
        $unknown = @($wanted | Where-Object { $_ -notin $known })
        if ($unknown.Count) { "用法错误：-Only 没有这些组：'$($unknown -join "'、'")'。可选的组：$($known -join '、')"; exit 2 }
        $groups = @($known | Where-Object { $_ -in $wanted })
    }
}
# 演练之后还有没有别的阶段；没有时跳过它们才需要的准备：Headless 基线文件、版本协商契约、玩法模块检查和切换用的测试变体。
$laterPhases = -not ($Exercise -or $onlyGiven)

$runDir = if ($RunDirectory) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RunDirectory) }
          else { Join-Path $root ('.agents/runs/merge-authority-' + [Guid]::NewGuid().ToString('N')) }
$dbDir = Join-Path $runDir 'database'
New-Item -ItemType Directory -Path $runDir -Force | Out-Null
"隔离测试记录 $runDir"

Build-Project $mainProject
if (!$Exercise) { Build-Project $headlessProject }
Build-Project $PSScriptRoot
if ($laterPhases) {
    Build-Project $contractProject
    # 切换阶段的候选模块：同规则、执行诊断不同的实现，和读不出存档的实现。
    dotnet build (Join-Path $root 'GameServer/Server/Gameplay') -p:GameplayTestVariant=true --nologo -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw '构建失败：玩法模块测试变体' }
    dotnet build (Join-Path $root 'GameServer/Tests/GameplayUnrestorable') --nologo -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw '构建失败：读不出存档的玩法模块' }
}
# 验收程序开局后把服务器下发的开局存档交给 Headless，生成的报告写到这里，两个阶段共用。
$replay = Join-Path $runDir 'headless.json'
if ($laterPhases) {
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
$authority = $null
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
            # 权威 Game：配置里的第一个 Game Scene（MergeAuthorityScene）。
            if ($scene.type -eq 'Game' -and $null -eq $authority) { $authority = @{ Process = $process.id; Port = $scene.innerPort } }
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
# 切换阶段的候选也用它签名，公钥放进玩法目录。
try {
    $signingKey = [Convert]::ToBase64String($rsa.ExportRSAPrivateKey())
    $signingPublic = $rsa.ToXmlString($false)
} finally { $rsa.Dispose() }
$environment = @{
    DGAME_MERGE_TEST_MONGO = "mongodb://127.0.0.1:$mongoPort/?serverSelectionTimeoutMS=5000"
    DGAME_MERGE_TEST_USER = ('merge_' + [Guid]::NewGuid().ToString('N')).Substring(0, 24)
    DGAME_MERGE_TEST_PASSWORD = [Guid]::NewGuid().ToString('N')
    DGAME_ACCOUNT_TOKEN_KEY = $signingKey
}
# 重启阶段按发布方式绑定版本目录、环境标识和 PlayVersion，另绑版本协商的目标发布号、代次和最低宿主；
# 演练阶段沿用开发目录约定，不绑协商目标。
$releaseBinding = @('DGAME_CONFIG_ROOT', 'DGAME_ENVIRONMENT', 'DGAME_PLAY_VERSION',
    'DGAME_TARGET_RELEASE', 'DGAME_RELEASE_GENERATION', 'DGAME_MIN_HOST_VERSION',
    # 切换阶段另绑玩法目录、渠道与补丁环境；最后一项是验收程序核对用的权威 Game PID。
    'DGAME_GAMEPLAY_ROOT', 'DGAME_GAMEPLAY_CHANNEL', 'DGAME_GAMEPLAY_ENVIRONMENT', 'DGAME_MERGE_TEST_AUTHORITY_PID',
    # 放行阶段由验收程序杀掉并重启权威 Game：程序、拓扑和进程 id。
    'DGAME_MERGE_TEST_MAIN', 'DGAME_MERGE_TEST_FANTASY', 'DGAME_MERGE_TEST_AUTHORITY_ID')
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

    # 单独启动一次权威 Game，等到启动完成且日志里有这几段文字，然后停掉。
    function Assert-AuthorityStarts([string] $Name, [string[]] $Expected) {
        $log = Join-Path $runDir $Name
        $server = Start-Server $log 'Release' @('-p', $authority.Process)
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds($startupSeconds)
            do {
                Start-Sleep -Milliseconds 200
                $text = Get-LogText $log
                $missing = @(@('Startup Complete') + $Expected | Where-Object { -not $text.Contains($_) })
            } until ($missing.Count -eq 0 -or $server.HasExited -or [DateTime]::UtcNow -ge $deadline)
            if ($missing.Count -gt 0) { throw "$Name 启动日志缺少：$($missing -join '；')，日志 $log.out.log / .err.log" }
        } finally {
            if (!$server.HasExited) { Stop-Process -InputObject $server -ErrorAction SilentlyContinue }
            $server.WaitForExit()
        }
    }

    # 演练阶段（含 -Exercise 回调）用 Develop，一个系统进程启动配置里的全部进程；
    # 重启阶段按正式部署方式用 Release，每个进程 id 各一个系统进程，GM 指令应被拒绝。
    # 切换阶段（switch）沿用重启阶段的绑定，另绑玩法目录，在同一组进程里激活和撤回；再重启一次（switched）核对激活指针。
    # 结清阶段（settle）接着在同一份数据上发起规则切换，停在没结清完的地方；重启（settled）后接着结清。
    # 放行阶段（release）把规则切过去、撤回来，验收程序在每个中断点杀掉权威 Game 再启动，一个阶段内完成。
    $phases = if (!$laterPhases) { @('exercise') } else { @('exercise', 'reload', 'switch', 'switched', 'settle', 'settled', 'release') }
    $startupSeconds = 40
    foreach ($phase in $phases) {
        $skipped = $From -and $phase -ne 'exercise' -and $phases.IndexOf($phase) -lt $phases.IndexOf($From)
        if ($skipped -and $phase -notin 'reload', 'switch') { continue }
        $mode = if ($phase -eq 'exercise') { 'Develop' } else { 'Release' }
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

            # 坏版本不得就绪：缺表、错表由宿主报出，表结构合法但规则不成立由玩法模块报出。库里的存档不受影响，随后重启阶段恢复的是原进度。
            if ($skipped) { continue }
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
        if ($Exercise -or $phase -eq 'switch') {
            $gameplay = Join-Path $runDir 'gameplay'
            foreach ($folder in 'candidates', 'commands', 'state') { New-Item -ItemType Directory -Path (Join-Path $gameplay $folder) -Force | Out-Null }
            Set-Content -LiteralPath (Join-Path $gameplay 'signing.public.xml') -Value $signingPublic -Encoding utf8
            Set-ProcessVariable 'DGAME_GAMEPLAY_ROOT' $gameplay
            Set-ProcessVariable 'DGAME_GAMEPLAY_CHANNEL' 'qa-switch'
            # 与部署的 DGAME_ENVIRONMENT 故意不同：内测服就是这样，两者混用时放行会被拒绝。
            Set-ProcessVariable 'DGAME_GAMEPLAY_ENVIRONMENT' 'switch-patch'
            if ($skipped) { continue }
            if ($Exercise) {
                # Unity 用例要换规则：先备好候选和客户端清单。
                & $dotnetPath $clientPath --prepare-unity-switch
                if ($LASTEXITCODE -ne 0) { throw '换规则的候选打包失败' }
            }
        }
        if ($phase -eq 'release') {
            Set-ProcessVariable 'DGAME_MERGE_TEST_MAIN' $mainPath
            Set-ProcessVariable 'DGAME_MERGE_TEST_FANTASY' $configPath
            Set-ProcessVariable 'DGAME_MERGE_TEST_AUTHORITY_ID' "$($authority.Process)"
        }
        if ($phase -eq 'switched') {
            # 激活指针或它指向的候选坏了：明确不就绪，不换成别的版本；还原后随本阶段正常启动。
            foreach ($broken in @(
                    @('broken-pointer', 'state/active.json', '损坏'),
                    @('broken-candidate', 'candidates/fix-20/gameplay/Gameplay.dll', '长度或摘要与清单不符'))) {
                $file = Join-Path $gameplay $broken[1]
                $intact = [IO.File]::ReadAllBytes($file)
                $log = Join-Path $runDir "refused-$($broken[0])"
                try {
                    [IO.File]::WriteAllBytes($file, $intact[0..([int]($intact.Length / 2))])
                    Assert-NotReady $broken[0] (Start-Server $log $mode @('-p', $authority.Process)) $log $broken[2]
                } finally { [IO.File]::WriteAllBytes($file, $intact) }
            }
            # 新部署的代次更高时取代之前的激活，并在日志里写明。
            Set-ProcessVariable 'DGAME_RELEASE_GENERATION' '30'
            try { Assert-AuthorityStarts 'server-superseded' @('部署代次 30 高于激活代次 20', '玩法路由：kcp-release-target（代次 30，随程序') }
            finally { Set-ProcessVariable 'DGAME_RELEASE_GENERATION' '3' }
            'PASS 同进程切换-部署代次 30 高于激活代次 20：启动用随程序的玩法，日志写明取代了之前的激活'
        }
        if ($phase -eq 'settled') {
            # 批次没结清时换成新规则的部署：没有能结清旧分支的原规则，不就绪。
            $log = Join-Path $runDir 'refused-other-rules'
            Set-ProcessVariable 'DGAME_CONFIG_ROOT' "$gameplay.config-rules-30"
            Set-ProcessVariable 'DGAME_PLAY_VERSION' (Get-Content -LiteralPath "$gameplay.settle.json" -Raw | ConvertFrom-Json).targetPlayVersion
            Set-ProcessVariable 'DGAME_RELEASE_GENERATION' '40'
            try { Assert-NotReady 'other-rules' (Start-Server $log $mode @('-p', $authority.Process)) $log '旧分支要由规则' }
            finally {
                Set-ProcessVariable 'DGAME_CONFIG_ROOT' $releaseConfig
                Set-ProcessVariable 'DGAME_PLAY_VERSION' $baseline.Version.PlayVersion
                Set-ProcessVariable 'DGAME_RELEASE_GENERATION' '3'
            }
            # 目标候选坏了：旧分支照常能结清，只让批次暂停；还原后随本阶段正常启动。
            $file = Join-Path $gameplay 'candidates/rules-30/gameplay/Gameplay.dll'
            $intact = [IO.File]::ReadAllBytes($file)
            try {
                [IO.File]::WriteAllBytes($file, $intact[0..([int]($intact.Length / 2))])
                Assert-AuthorityStarts 'server-broken-target' @('玩法路由：fix-22', '规则切换：接上代次 33 的批次', '规则切换：代次 33 Paused，目标候选不可用')
            } finally { [IO.File]::WriteAllBytes($file, $intact) }
            'PASS 规则切换结清-重启时目标候选已损坏：原规则照常启动，批次暂停'
        }
        # 启动计划：每项一个系统进程及其日志，Expected 是该日志里应有的 Startup Complete 条数。
        $plan = @(if ($mode -eq 'Release') {
            foreach ($id in $processIds) {
                [pscustomobject]@{ Name = "$mode 进程 $id"; Id = $id; Log = Join-Path $runDir "server-$phase-$id"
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
                $game = if ($phase -like 'switch*' -or $phase -like 'settle*' -or $phase -eq 'release') { ($plan | Where-Object Id -eq $authority.Process).Process }
                if ($game) { Set-ProcessVariable 'DGAME_MERGE_TEST_AUTHORITY_PID' "$($game.Id)" }
                $selection = @(if ($phase -eq 'exercise' -and $groups.Count) { $groups -join '|' })
                & $dotnetPath $clientPath "127.0.0.1:$authPort" "127.0.0.1:$gatePort" $headlessPath $replay $phase @selection |
                    Tee-Object -FilePath (Join-Path $runDir "client-$phase.log")
                if ($LASTEXITCODE -ne 0) { throw "KCP 验收失败 ($LASTEXITCODE)" }
                # 放行阶段结束时权威 Game 已由验收程序换过几个进程，不在这里查端口。
                if ($game -and $phase -ne 'release') {
                    # 换版走本机目录：权威 Game 除配置里的内网端口外不监听别的端口。
                    $listening = @(Get-NetTCPConnection -OwningProcess $game.Id -State Listen -ErrorAction SilentlyContinue | ForEach-Object { "tcp $($_.LocalAddress):$($_.LocalPort)" }) +
                        @(Get-NetUDPEndpoint -OwningProcess $game.Id -ErrorAction SilentlyContinue | ForEach-Object { "udp $($_.LocalAddress):$($_.LocalPort)" })
                    if (($listening -join '，') -ne "tcp 127.0.0.1:$($authority.Port)") { throw "权威 Game 监听了内网端口以外的端口：$($listening -join '，')" }
                    "PASS 同进程切换-权威 Game（PID $($game.Id)）只监听本机内网端口，没有管理端口"
                }
            }
        } finally {
            foreach ($server in @($plan | Where-Object Process)) {
                # 进程可能在检查与停止之间自行退出；忽略这次报错，继续停后面的进程。
                if (!$server.Process.HasExited) { Stop-Process -InputObject $server.Process -ErrorAction SilentlyContinue }
                $server.Process.WaitForExit()
            }
        }
    }
    # 日志与报告不得含签发材料：取临时私钥里私有指数的一段逐文件查找（开头是模数，公钥文件里本来就有）。
    $marker = $signingKey.Substring(400, 64)
    $leaked = @(Get-ChildItem -LiteralPath $runDir -File -Recurse | Where-Object { $_.FullName -notlike "$dbDir*" } |
        Where-Object { Select-String -LiteralPath $_.FullName -Pattern $marker -SimpleMatch -Quiet })
    if ($leaked.Count -gt 0) { throw "日志含签发材料：$(($leaked | ForEach-Object Name) -join '、')" }
    "PASS 日志与报告不含签发材料（$(@(Get-ChildItem -LiteralPath $runDir -File -Recurse | Where-Object { $_.FullName -notlike "$dbDir*" }).Count) 个文件）"
    $passed = $true
    if ($From) { "提醒：-From $From 的演练阶段只跑了$($groups -join '、')，并跳过了中间阶段，不是完整结果" }
    if ($onlyGiven) { "提醒：-Only 只跑了演练阶段的$($groups -join '、')，不是完整结果" }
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
        # 通过的数据库没有排查价值，MongoDB 退出后删除；失败、blocked 或中断时保留现场。日志与报告都不删。
        if ($passed -and $mongoStopped) {
            try { Remove-Item -LiteralPath $dbDir -Recurse -Force }
            catch { Write-Warning "删除 MongoDB 数据目录失败：$dbDir：$($_.Exception.Message)" }
        } else {
            if (Test-Path -LiteralPath $dbDir) { "保留 MongoDB 数据目录：$dbDir" }
            '历史数据目录预览：python -X utf8 .agents/scripts/workflow.py clean-fixture-db（--apply 删除须用户确认）'
        }
    }
}
