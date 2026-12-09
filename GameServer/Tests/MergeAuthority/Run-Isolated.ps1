param(
    [Parameter(Mandatory)]
    [string] $MongoExe,
    [scriptblock] $Exercise
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$mongoPath = (Resolve-Path -LiteralPath $MongoExe).Path
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$mainProject = Join-Path $root 'GameServer/Server/Main'
$headlessProject = Join-Path $root 'GameHeadless'
$mainPath = Join-Path $mainProject 'bin/Debug/net10.0/Main.dll'
$headlessPath = Join-Path $headlessProject 'bin/Debug/net10.0/GameHeadless.dll'
$clientPath = Join-Path $PSScriptRoot 'bin/Debug/net10.0/MergeAuthority.dll'
$runDir = Join-Path $root ('.agents/runs/merge-authority-' + [Guid]::NewGuid().ToString('N'))
$dbDir = Join-Path $runDir 'database'
New-Item -ItemType Directory -Path $dbDir -Force | Out-Null
"隔离测试记录 $runDir"

$projects = if ($Exercise) { @($mainProject) } else { @($mainProject, $headlessProject, $PSScriptRoot) }
foreach ($project in $projects) {
    dotnet build $project --nologo -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw "构建失败 $project" }
}
# 验收程序开局后把服务器下发的开局存档交给 Headless，生成的报告写到这里，两个阶段共用。
$replay = Join-Path $runDir 'headless.json'
if (!$Exercise) {
    dotnet $headlessPath > (Join-Path $runDir 'headless-baseline.json')
    if ($LASTEXITCODE -ne 0) { throw 'Headless 基线验证失败' }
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
$processCount = 0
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
        $processCount++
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
$environment = @{
    DGAME_MERGE_TEST_MONGO = "mongodb://127.0.0.1:$mongoPort/?serverSelectionTimeoutMS=5000"
    DGAME_MERGE_TEST_USER = ('merge_' + [Guid]::NewGuid().ToString('N')).Substring(0, 24)
    DGAME_MERGE_TEST_PASSWORD = [Guid]::NewGuid().ToString('N')
}
$previousEnvironment = @{}
foreach ($name in $environment.Keys) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
    [Environment]::SetEnvironmentVariable($name, $environment[$name])
}

try {
    $mongo = Start-Process -FilePath $mongoPath -ArgumentList @(
        '--bind_ip', '127.0.0.1', '--port', $mongoPort, '--dbpath', ('"{0}"' -f $dbDir),
        '--logpath', ('"{0}"' -f $mongoLog)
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

    $phases = if ($Exercise) { @('exercise') } else { @('exercise', 'reload') }
    foreach ($phase in $phases) {
        $serverOut = Join-Path $runDir "server-$phase.out.log"
        $serverErr = Join-Path $runDir "server-$phase.err.log"
        $serverArgs = @(('"{0}"' -f $mainPath), '-m', 'Develop', '-c', ('"{0}"' -f $configPath))
        $start = @{
            FilePath = $dotnetPath
            ArgumentList = $serverArgs
            WorkingDirectory = $mainProject
            RedirectStandardOutput = $serverOut
            RedirectStandardError = $serverErr
            WindowStyle = 'Hidden'
            PassThru = $true
        }
        $server = Start-Process @start
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds(25)
            do {
                $server.Refresh()
                if ($server.HasExited) { throw "Fantasy 已退出 ($($server.ExitCode))" }
                Start-Sleep -Milliseconds 200
                $completed = @(Select-String -LiteralPath $serverOut -Pattern 'Startup Complete')
            } until ($completed.Count -ge $processCount -or [DateTime]::UtcNow -ge $deadline)
            if ($completed.Count -lt $processCount) {
                throw "Fantasy 部分进程未启动 ($($completed.Count)/$processCount)"
            }
            "PASS Fantasy Develop 已启动 ($($completed.Count)/$processCount 进程)"

            if ($Exercise) {
                & $Exercise $authPort $gatePort
            } else {
                & $dotnetPath $clientPath "127.0.0.1:$authPort" "127.0.0.1:$gatePort" $headlessPath $replay $phase |
                    Tee-Object -FilePath (Join-Path $runDir "client-$phase.log")
                if ($LASTEXITCODE -ne 0) { throw "KCP 验收失败 ($LASTEXITCODE)" }
            }
        } finally {
            if (!$server.HasExited) { Stop-Process -InputObject $server }
            $server.WaitForExit()
        }
    }
} finally {
    try {
        if ($null -ne $mongo) {
            if (!$mongo.HasExited) { Stop-Process -InputObject $mongo }
            $mongo.WaitForExit()
        }
    } finally {
        foreach ($name in $previousEnvironment.Keys) {
            [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name])
        }
    }
}
