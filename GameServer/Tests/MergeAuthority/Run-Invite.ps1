param(
    # 省略时按 MergeAuthority.Common.ps1 的 Resolve-MongoExe 查找。
    [string] $MongoExe = '',
    # 云端模式：给出内测环境标识（如 invite-b1）时不起本机服务，改用部署映射里的云端服务做受邀并发演练。
    [string] $Environment = '',
    # 云端模式：独立客户端数（各用一个不同的受邀账号）、合成后保持在线的秒数、留给模拟器等人工客户端不分配的账号、部署映射路径。
    [int] $Clients = 5,
    [int] $HoldSeconds = 45,
    [string[]] $Reserve = @(),
    [string] $Mapping = ''
)

# 内测准入验收：临时端口、独立 MongoDB 数据目录、内测配置目录（InviteOnly）与临时签发材料，按正式部署方式以 Release 每个进程 id 一个系统进程启动。
# 阶段：构建 → 内测配置 → 就绪拒绝（误用 Develop、缺签发材料）→ 启动 → 邀请验收（邀请开通和撤销、内测禁用在线 GM）→ 撤销确认日志 → 脱敏扫描。
# 云端模式（-Environment）：N 个独立客户端各用一个受邀账号同时登录 → 合成一次 → 保持在线 → 重登比对确认点与状态摘要；
# 同时采样云主机上游戏与数据库进程的 CPU、内存和错误日志。口令只取本机 ~/.dgame-invite 下映射的 accounts 文件（默认 accounts.json），经环境变量交给子进程。
# 退出码：0 通过；1 失败（打印失败阶段）；2 环境问题（blocked）。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MergeAuthority.Common.ps1')
$stage = '查找 MongoDB'
trap {
    if ($_.Exception.Message -like 'blocked: *') { $_.Exception.Message; exit 2 }
    "FAIL 阶段「$stage」：$($_.Exception.Message)"
    exit 1
}

if ($Environment) {
    $stage = '云端准备'
    . (Join-Path $PSScriptRoot '../../../Tools/BuildTools/Invite/Invite.Common.ps1')
    $map = Read-InviteMapping $(if ($Mapping) { $Mapping } else { Join-Path $HOME '.dgame-invite/invite.json' })
    if ($map.environment -ne $Environment) { throw "blocked: 部署映射的环境是 $($map.environment)，不是 $Environment" }
    $accountsPath = Get-InviteAccountsPath $map
    if (-not (Test-Path -LiteralPath $accountsPath)) { throw 'blocked: 本机没有受邀账号口令（先用 Deploy-Invite.ps1 -Action Invite 开通）' }
    $accounts = Get-Content -LiteralPath $accountsPath -Raw | ConvertFrom-Json -AsHashtable
    $Reserve = @($Reserve | ForEach-Object { "$_".Split(',', [StringSplitOptions]::RemoveEmptyEntries) })
    $names = @($accounts.Keys | Sort-Object | Where-Object { $_ -notin $Reserve } | Select-Object -First $Clients)
    if ($Clients -lt 1 -or $names.Count -lt $Clients) { throw "blocked: 可分配的受邀账号 $($names.Count) 个，不足 $Clients 个" }
    Build-InviteTools
    $releaseEnv = ssh -o BatchMode=yes $map.alias "cat $($map.root)/current/release.env"
    if ($LASTEXITCODE -ne 0) { throw 'blocked: 读不到云端当前版本' }
    $version = ($releaseEnv | Select-String '^DGAME_PLAY_VERSION=(.+)$').Matches[0].Groups[1].Value
    $entry = Get-InviteEntryAddress $map
    $authPort = (Get-InvitePorts $map | Where-Object { $_.Scope -eq 'outer' -and $_.Use -like 'Authentication*' }).Port
    $cloudDir = Join-Path (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path (
        '.agents/runs/invite-cloud-' + [DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))
    New-Item -ItemType Directory -Path $cloudDir -Force | Out-Null
    "云端并发演练记录 $cloudDir（环境 $Environment，接入 $(Get-InviteEntryKind $map)，独立客户端 $Clients 个，保持在线 $HoldSeconds 秒，规则 $version）"

    $stage = '云端并发'
    $sampleSeconds = $HoldSeconds + 60
    $remote = "sudo -n bash $($map.root)/current/invite-remote.sh $($map.root) $($map.service) $($map.mongoService) $($map.mongoPort) sample $sampleSeconds"
    $sampler = Start-Process ssh -ArgumentList @('-o', 'BatchMode=yes', $map.alias, "`"$remote`"") -NoNewWindow -PassThru `
        -RedirectStandardOutput (Join-Path $cloudDir 'server-sample.txt') -RedirectStandardError (Join-Path $cloudDir 'server-sample.err')
    Start-Sleep -Seconds 3
    $runs = foreach ($name in $names) {
        $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
        foreach ($argument in @($InviteDeployDll, 'probe', "${entry}:$authPort", 'relogin', $HeadlessDll, (Join-Path $cloudDir $name))) { $start.ArgumentList.Add($argument) }
        if ($map.PSObject.Properties['entryHost']) { $start.Environment['DGAME_INVITE_PROBE_HOST'] = $map.entryHost }
        $start.Environment['DGAME_INVITE_PROBE_USER'] = $name
        $start.Environment['DGAME_INVITE_PROBE_PASSWORD'] = $accounts[$name]
        $start.Environment['DGAME_PLAY_VERSION'] = $version
        $start.Environment['DGAME_INVITE_PROBE_HOLD'] = "$HoldSeconds"
        if ($map.PSObject.Properties['hostVersion']) { $start.Environment['DGAME_INVITE_PROBE_HOST_VERSION'] = "$($map.hostVersion)" }
        $start.UseShellExecute = $false
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.StandardOutputEncoding = [Text.Encoding]::UTF8
        $start.StandardErrorEncoding = [Text.Encoding]::UTF8
        $process = [Diagnostics.Process]::Start($start)
        [pscustomobject]@{ Name = $name; Process = $process; Out = $process.StandardOutput.ReadToEndAsync(); Err = $process.StandardError.ReadToEndAsync() }
    }
    $rows = foreach ($run in $runs) {
        $run.Process.WaitForExit()
        $text = $run.Out.Result + $run.Err.Result
        Set-Content -LiteralPath (Join-Path $cloudDir "$($run.Name).log") -Value $text
        $opened = [regex]::Match($text, '(?m)^PASS 开局：确认序号 (\d+)，状态摘要 (\w+)')
        $merged = [regex]::Match($text, '(?m)^PASS 合成：.*确认到序号 (\d+)，.*状态摘要 (\w+)')
        $again = [regex]::Match($text, '(?m)^PASS 重登开局：确认序号 (\d+)，状态摘要 (\w+)')
        $online = [regex]::Match($text, '(?m)^在线区间 (\d+) (\d+)')
        $fail = [regex]::Match($text, '(?m)^FAIL .*$')
        [pscustomobject]@{
            Name = $run.Name
            Exit = $run.Process.ExitCode
            Opened = if ($opened.Success) { [long] $opened.Groups[1].Value } else { -1 }
            Merged = if ($merged.Success) { [long] $merged.Groups[1].Value } else { -1 }
            Relogin = if ($again.Success) { [long] $again.Groups[1].Value } else { -1 }
            Same = $merged.Success -and $again.Success -and $merged.Groups[2].Value -eq $again.Groups[2].Value
            Digest = if ($again.Success) { $again.Groups[2].Value } else { '' }
            From = if ($online.Success) { [long] $online.Groups[1].Value } else { 0 }
            To = if ($online.Success) { [long] $online.Groups[2].Value } else { 0 }
            Fail = if ($fail.Success) { $fail.Value } else { '' }
        }
    }
    $sampler.WaitForExit()

    '账号      开局确认点  合成后  重登后  重登摘要            在线时段（UTC）       结果'
    $ok = $true
    foreach ($row in $rows) {
        $pass = $row.Exit -eq 0 -and $row.Merged -eq $row.Opened + 1 -and $row.Relogin -eq $row.Merged -and $row.Same
        $ok = $ok -and $pass
        $span = if ($row.From) { "$([DateTimeOffset]::FromUnixTimeMilliseconds($row.From).ToString('HH:mm:ss'))–$([DateTimeOffset]::FromUnixTimeMilliseconds($row.To).ToString('HH:mm:ss'))" } else { '-' }
        "{0,-9} {1,10} {2,7} {3,7}  {4,-18} {5,-21} {6}" -f $row.Name, $row.Opened, $row.Merged, $row.Relogin, $row.Digest, $span, $(if ($pass) { 'PASS' } else { "FAIL $($row.Fail)" })
    }
    $timed = @($rows | Where-Object From)
    $overlap = if ($timed.Count -eq $rows.Count) { (($timed.To | Measure-Object -Minimum).Minimum - ($timed.From | Measure-Object -Maximum).Maximum) / 1000 } else { 0 }
    if ($overlap -le 0) { $ok = $false }
    "在线重叠    $($rows.Count) 个账号同时在线 $([Math]::Round($overlap, 1)) 秒（各自登录后到合成并保持结束的区间取交集）"

    # 每秒样本：游戏 CPU 节拍、游戏常驻 KB、数据库 CPU 节拍、数据库常驻 KB、主机可用 MB；CPU 按相邻样本差值折算（100% = 一个核）。
    $sampleText = Get-Content -LiteralPath (Join-Path $cloudDir 'server-sample.txt')
    $clk = [int] (($sampleText | Select-String '^clk (\d+)').Matches[0].Groups[1].Value)
    $samples = @($sampleText | Select-String '^sample (.+)$' | ForEach-Object { , [long[]] $_.Matches[0].Groups[1].Value.Split(' ') })
    $cpu = { param($i) ($(for ($k = 1; $k -lt $samples.Count; $k++) { ($samples[$k][$i] - $samples[$k - 1][$i]) * 100 / $clk }) | Measure-Object -Maximum).Maximum }
    $peak = { param($i) ($samples | ForEach-Object { $_[$i] } | Measure-Object -Maximum).Maximum }
    $errors = ($sampleText | Select-String '^errors (\d+)').Matches[0].Groups[1].Value
    $restarts = ($sampleText | Select-String '^restarts (\d+)').Matches[0].Groups[1].Value
    "云端峰值    游戏服务 CPU $(& $cpu 0)% 内存 $([int]((& $peak 1) / 1024)) MB；MongoDB CPU $(& $cpu 2)% 内存 $([int]((& $peak 3) / 1024)) MB；" +
        "主机可用内存最低 $(($samples | ForEach-Object { $_[4] } | Measure-Object -Minimum).Minimum) MB（$($samples.Count) 个样本）"
    "错误与重试  游戏服务日志 error/exception $errors 条，服务重启 $restarts 次；客户端失败 $(@($rows | Where-Object Fail).Count) 个，探测不自动重试"

    $stage = '云端脱敏扫描'
    $files = @(Get-ChildItem -LiteralPath $cloudDir -File -Recurse)
    foreach ($secret in @($names | ForEach-Object { , @("账号 $_ 的口令", $accounts[$_]) }) + , @('入口地址', $entry) + , @('入口主机名', (Get-InviteClientEntry $map $entry))) {
        $leaked = @($files | Where-Object { Select-String -LiteralPath $_.FullName -Pattern $secret[1] -SimpleMatch -Quiet })
        if ($leaked.Count -gt 0) { throw "记录含$($secret[0])：$(($leaked | ForEach-Object Name) -join '、')" }
    }
    "PASS [脱敏] 记录不含口令和入口地址（$($files.Count) 个文件）"
    if (-not $ok) { throw '有账号未通过或在线区间没有重叠' }
    "PASS [受邀并发] $($rows.Count) 个独立客户端：每个账号合成确认一次、重登确认点与状态摘要一致，在线区间重叠"
    exit 0
}

$mongoPath = Resolve-MongoExe $MongoExe
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$mainProject = Join-Path $root 'GameServer/Server/Main'
$headlessProject = Join-Path $root 'GameHeadless'
$toolProject = Join-Path $root 'GameServer/Tools/InviteAccess'
$mainPath = Join-Path $mainProject 'bin/Debug/net10.0/Main.dll'
$headlessPath = Join-Path $headlessProject 'bin/Debug/net10.0/GameHeadless.dll'
$toolPath = Join-Path $toolProject 'bin/Debug/net10.0/InviteAccess.dll'
$clientPath = Join-Path $PSScriptRoot 'bin/Debug/net10.0/MergeAuthority.dll'
$runDir = Join-Path $root ('.agents/runs/merge-authority-invite-' + [Guid]::NewGuid().ToString('N'))
$dbDir = Join-Path $runDir 'database'
New-Item -ItemType Directory -Path $runDir -Force | Out-Null
"内测准入验收记录 $runDir"

$stage = '构建'
foreach ($project in @($mainProject, $headlessProject, $toolProject, $PSScriptRoot)) {
    dotnet build $project --nologo -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw "构建失败 $project" }
}

$stage = '内测配置'
$inviteConfig = Join-Path $runDir 'invite/Configs/Binary'
$output = @(& dotnet $clientPath --invite-config $inviteConfig 2>&1)
if ($LASTEXITCODE -ne 0 -or $output.Count -eq 0) { throw "生成内测配置目录失败：$($output -join ' ')" }
$playVersion = "$($output[-1])"
"PASS 内测配置目录 $inviteConfig（环境 invite-check，InviteOnly，规则 $playVersion）"

$portReservations = [System.Collections.Generic.HashSet[int]]::new()
function Get-LoopbackPort([switch] $Udp) {
    do {
        if ($Udp) {
            $socket = [System.Net.Sockets.UdpClient]::new([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 0))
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
$config = Get-Content -LiteralPath (Join-Path (Split-Path $mainPath) 'Fantasy.jsonc') -Raw | ConvertFrom-Json -AsHashtable
foreach ($world in $config.worlds) {
    foreach ($database in $world.databases) { $database.connection = '${DGAME_MERGE_TEST_MONGO}' }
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
$configPath = Join-Path $runDir 'Fantasy.invite.json'
$config | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $configPath -Encoding utf8

$dotnetPath = (Get-Command dotnet).Source
$mongoLog = Join-Path $runDir 'mongo.log'
$mongo = $null
# 临时签发材料，所有进程共用，不写日志；结束时核对日志与报告不含它和测试口令。
$rsa = [System.Security.Cryptography.RSA]::Create(2048)
try { $signingKey = [Convert]::ToBase64String($rsa.ExportRSAPrivateKey()) } finally { $rsa.Dispose() }
$password = [Guid]::NewGuid().ToString('N')
# 不叫 $environment：PowerShell 变量名不分大小写，会撞上 [string] 型的 -Environment 参数而被转成字符串。
$fixtureVariables = @{
    DGAME_MERGE_TEST_MONGO = "mongodb://127.0.0.1:$mongoPort/?serverSelectionTimeoutMS=5000"
    DGAME_INVITE_TEST_USER = ('invite_' + [Guid]::NewGuid().ToString('N')).Substring(0, 24)
    DGAME_INVITE_TEST_PASSWORD = $password
    DGAME_ACCOUNT_TOKEN_KEY = $signingKey
    DGAME_CONFIG_ROOT = $inviteConfig
    DGAME_ENVIRONMENT = 'invite-check'
    DGAME_PLAY_VERSION = $playVersion
    DGAME_INVITE_REDACTION_PROBE = $null
}
$previousEnvironment = @{}
# PowerShell 把 $null 实参转成空串，未设置的用 [NullString] 删除。
function Set-ProcessVariable([string] $Name, $Value) {
    if ($null -eq $Value) { [Environment]::SetEnvironmentVariable($Name, [NullString]::Value) }
    else { [Environment]::SetEnvironmentVariable($Name, $Value) }
}
foreach ($name in @($fixtureVariables.Keys)) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
    Set-ProcessVariable $name $fixtureVariables[$name]
}

function Start-Server([string] $Log, [string] $Mode, [string[]] $ExtraArgs) {
    Start-Process -FilePath $dotnetPath -ArgumentList (@(('"{0}"' -f $mainPath), '-m', $Mode, '-c', ('"{0}"' -f $configPath)) + $ExtraArgs) `
        -WorkingDirectory $mainProject -RedirectStandardOutput "$Log.out.log" -RedirectStandardError "$Log.err.log" -WindowStyle Hidden -PassThru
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

# 内测配置不该就绪的启动：等到日志出现「部署未就绪」及期望的原因，且没有 Startup Complete。
function Assert-NotReady([string] $Name, [string] $Mode, [string[]] $ExtraArgs, [string] $Reason) {
    $log = Join-Path $runDir "refused-$Name"
    $process = Start-Server $log $Mode $ExtraArgs
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(40)
        do {
            Start-Sleep -Milliseconds 200
            $text = Get-LogText $log
        } until ($text -match '部署未就绪' -or $process.HasExited -or [DateTime]::UtcNow -ge $deadline)
        Start-Sleep -Milliseconds 500
        $text = Get-LogText $log
        if ($text -notmatch '部署未就绪' -or -not $text.Contains($Reason) -or $text -match 'Startup Complete') {
            throw "$Name 应拒绝就绪并报出「$Reason」，日志 $log.out.log / .err.log"
        }
        "PASS [就绪拒绝] $Name：部署未就绪（$Reason），0 条 Startup Complete"
    } finally {
        if (!$process.HasExited) { Stop-Process -InputObject $process -ErrorAction SilentlyContinue }
        $process.WaitForExit()
    }
}

$passed = $false
try {
    $stage = '启动 MongoDB'
    New-Item -ItemType Directory -Path $dbDir | Out-Null
    # 开放测试命令：撤销用例用故障点把一次写档停住，让撤销确定地落在批次中途。
    $mongo = Start-Process -FilePath $mongoPath -ArgumentList @(
        '--bind_ip', '127.0.0.1', '--port', $mongoPort, '--dbpath', ('"{0}"' -f $dbDir), '--logpath', ('"{0}"' -f $mongoLog),
        '--setParameter', 'enableTestCommands=1'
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

    $stage = '就绪拒绝'
    Assert-NotReady 'develop' 'Develop' @() '不能以 -m Develop 启动'
    Set-ProcessVariable 'DGAME_ACCOUNT_TOKEN_KEY' $null
    try { Assert-NotReady 'no-signing-key' 'Release' @('-p', $processIds[0]) "缺少签发材料：部署未提供 DGAME_ACCOUNT_TOKEN_KEY" }
    finally { Set-ProcessVariable 'DGAME_ACCOUNT_TOKEN_KEY' $signingKey }

    $stage = '启动内测服务'
    $plan = @(foreach ($id in $processIds) {
        [pscustomobject]@{ Name = "Release 进程 $id"; Log = Join-Path $runDir "server-invite-$id"; Started = $false; Process = $null }
    })
    try {
        foreach ($server in $plan) { $server.Process = Start-Server $server.Log 'Release' @('-p', $server.Name.Split(' ')[-1]) }
        $deadline = [DateTime]::UtcNow.AddSeconds(40)
        do {
            Start-Sleep -Milliseconds 200
            foreach ($server in $plan) {
                if ($server.Process.HasExited) { throw "Fantasy $($server.Name) 提前退出 ($($server.Process.ExitCode))，日志 $($server.Log).out.log / .err.log" }
                $server.Started = Select-String -LiteralPath "$($server.Log).out.log" -Pattern 'Startup Complete' -Quiet
            }
            $pending = @($plan | Where-Object { -not $_.Started })
        } until ($pending.Count -eq 0 -or [DateTime]::UtcNow -ge $deadline)
        if ($pending.Count -gt 0) {
            throw "40 秒内未全部启动（已启动 $($plan.Count - $pending.Count)/$($plan.Count)）：$(($pending | ForEach-Object Name) -join '、')，日志在 $runDir"
        }
        "PASS [启动] 内测配置 Release 已启动（$($plan.Count) 个系统进程）"

        $stage = '邀请验收'
        $clientLog = Join-Path $runDir 'client-invite.log'
        & $dotnetPath $clientPath --invite "127.0.0.1:$authPort" "127.0.0.1:$gatePort" $headlessPath $runDir $configPath $toolPath |
            Tee-Object -FilePath $clientLog
        if ($LASTEXITCODE -ne 0) { throw "KCP 邀请验收失败 ($LASTEXITCODE)，记录 $clientLog" }

        $stage = '撤销确认日志'
        $serverText = ($plan | ForEach-Object { Get-LogText $_.Log }) -join "`n"
        if ($serverText -notmatch '二合拒绝写档：角色 \d+ 的邀请已撤销') { throw 'Game 日志没有玩家锁内的撤销拒绝' }
        if ($serverText -notmatch '邀请撤销已确认：账号 \d+，角色 1 个') { throw 'Game 日志没有撤销确认' }
        'PASS [邀请开通和撤销] Game 日志：已转发的批次在玩家锁内被拒，撤销在锁内确认'
    } finally {
        foreach ($server in @($plan | Where-Object Process)) {
            if (!$server.Process.HasExited) { Stop-Process -InputObject $server.Process -ErrorAction SilentlyContinue }
            $server.Process.WaitForExit()
        }
    }

    $stage = '脱敏扫描'
    $files = @(Get-ChildItem -LiteralPath $runDir -File -Recurse | Where-Object { $_.FullName -notlike "$dbDir*" })
    foreach ($secret in @(@('签发材料', $signingKey.Substring(16, 64)), @('测试口令', $password))) {
        $leaked = @($files | Where-Object { Select-String -LiteralPath $_.FullName -Pattern $secret[1] -SimpleMatch -Quiet })
        if ($leaked.Count -gt 0) { throw "日志含$($secret[0])：$(($leaked | ForEach-Object Name) -join '、')" }
    }
    "PASS [脱敏] 日志与报告不含签发材料和测试口令（$($files.Count) 个文件）"

    $counts = @(Select-String -LiteralPath $clientLog -Pattern '^PASS \[([^\]]+)\]' | ForEach-Object { $_.Matches[0].Groups[1].Value } |
        Group-Object | ForEach-Object { "$($_.Name) $($_.Count)" })
    "通过：就绪拒绝 2，$($counts -join '，')"
    $passed = $true
} finally {
    $mongoStopped = $false
    try {
        if ($null -ne $mongo) {
            if (!$mongo.HasExited) { Stop-Process -InputObject $mongo }
            $mongo.WaitForExit()
        }
        $mongoStopped = $true
    } finally {
        foreach ($name in $previousEnvironment.Keys) { Set-ProcessVariable $name $previousEnvironment[$name] }
        if ($passed -and $mongoStopped) {
            try { Remove-Item -LiteralPath $dbDir -Recurse -Force }
            catch { Write-Warning "删除 MongoDB 数据目录失败：$dbDir：$($_.Exception.Message)" }
        } else {
            if (Test-Path -LiteralPath $dbDir) { "保留 MongoDB 数据目录：$dbDir" }
            '历史数据目录预览：python -X utf8 .agents/scripts/workflow.py clean-fixture-db（--apply 删除须用户确认）'
        }
    }
}
