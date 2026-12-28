# Preview-Invite.ps1、Deploy-Invite.ps1、Build-InviteAndroid.ps1 与 Run-Invite.ps1 云端模式点源共用：
# 读部署映射、Luban 内测变体导出、生成部署配置目录、只读核对远端、组装并检查发布计划。
# 业务开关与环境标识只来自 GameConfig 源表的内测变体（导表 --variant default=invite）；部署期只注入入口地址与端口（白名单见 DeploymentCheck.InjectableFields）。
# 输出不含入口地址、口令和签发材料：地址只写进本机仓库外的暂存目录和远端 net.env。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$PSStyle.OutputRendering = 'PlainText'

$InviteRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$InviteFantasy = Join-Path $PSScriptRoot 'Fantasy.invite.jsonc'
$InviteRemoteScript = Join-Path $PSScriptRoot 'invite-remote.sh'
$InviteDeployDll = Join-Path $InviteRoot 'GameServer/Tools/InviteDeploy/bin/Release/net10.0/InviteDeploy.dll'
$HeadlessDll = Join-Path $InviteRoot 'GameHeadless/bin/Debug/net10.0/GameHeadless.dll'
$LubanDll = Join-Path $InviteRoot 'GameConfig/Tools/LubanTools/Luban/Luban.dll'
$LubanConf = Join-Path $InviteRoot 'GameConfig/luban.conf'
# 内测变体名：功能参数配置表里 EnvironmentId@invite、InviteOnly@invite 两行。
$InviteVariant = 'invite'

function Read-InviteMapping([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "部署映射不存在：$Path" }
    $mapping = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    foreach ($name in 'alias', 'environment', 'bindAddress', 'root', 'service', 'mongoService', 'mongoPort') {
        if (-not $mapping.PSObject.Properties[$name] -or "$($mapping.$name)" -eq '') { throw "部署映射缺少 $name：$Path" }
    }
    if ($mapping.bindAddress -eq 'public' -and -not $mapping.PSObject.Properties['publicAddress']) { throw "bindAddress 为 public 时部署映射须给出 publicAddress：$Path" }
    if ($mapping.PSObject.Properties['entryHost'] -and "$($mapping.entryHost)" -notmatch '^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$') {
        throw "entryHost 不是合法的主机名：$Path"
    }
    foreach ($name in 'hostVersion', 'minHostVersion') {
        $version = $null
        if ($mapping.PSObject.Properties[$name] -and -not [version]::TryParse("$($mapping.$name)", [ref] $version)) { throw "$name 不是版本号（形如 1.0）：$Path" }
    }
    if ($mapping.PSObject.Properties['targetRelease'] -and "$($mapping.targetRelease)" -notmatch '^[a-z0-9][a-z0-9.-]{1,63}$') { throw "targetRelease 不是合规的发布号：$Path" }
    if ($mapping.PSObject.Properties['generation'] -and "$($mapping.generation)" -notmatch '^[1-9][0-9]{0,17}$') { throw "generation 须为正整数：$Path" }
    $patchFields = @('patchChannel', 'patchEnvironment' | Where-Object { $mapping.PSObject.Properties[$_] })
    if ($patchFields.Count -eq 1) { throw "patchChannel 与 patchEnvironment 要同时给出：$Path" }
    foreach ($name in $patchFields) { if ("$($mapping.$name)" -cnotmatch '^[a-z0-9][a-z0-9-]{0,63}$') { throw "$name 只能用小写字母、数字和连字符：$Path" } }
    $mapping
}

# 同进程切换玩法的部署绑定（#305，服务端 GameplayRouteComponentSystem）：映射给出 patchChannel、patchEnvironment 才启用。
function Get-InviteGameplayBinding($Mapping) {
    if ($Mapping.PSObject.Properties['patchChannel']) {
        "DGAME_GAMEPLAY_ROOT=$($Mapping.root)/gameplay"
        "DGAME_GAMEPLAY_CHANNEL=$($Mapping.patchChannel)"
        "DGAME_GAMEPLAY_ENVIRONMENT=$($Mapping.patchEnvironment)"
    }
}

# 版本协商的部署绑定（#296，服务端 MergeVersionPolicy），写进 release.env。三项都必须给：
# 整版补丁包把空发布号或代次 0 当作目标未知、暂停新开局（#293），缺项时 Get-InvitePlan 阻止部署。
$InviteReleaseFields = [ordered]@{ minHostVersion = 'DGAME_MIN_HOST_VERSION'; targetRelease = 'DGAME_TARGET_RELEASE'; generation = 'DGAME_RELEASE_GENERATION' }
function Get-InviteReleaseBinding($Mapping) {
    foreach ($name in $InviteReleaseFields.Keys) {
        if ($Mapping.PSObject.Properties[$name]) { "$($InviteReleaseFields[$name])=$($Mapping.$name)" }
    }
}

# 部署拓扑：映射的可选字段 fantasy 是相对 Tools/BuildTools 的路径（如 Invite/Fantasy.invite-b2.jsonc），没有时用 B1 的 Invite/Fantasy.invite.jsonc。
function Get-InviteFantasy($Mapping) {
    if (-not $Mapping.PSObject.Properties['fantasy']) { return $InviteFantasy }
    $path = Join-Path (Split-Path $PSScriptRoot) "$($Mapping.fantasy)"
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "部署映射的拓扑不存在：$($Mapping.fantasy)" }
    (Resolve-Path -LiteralPath $path).Path
}

# 本机受邀口令文件：映射的可选字段 accounts 是 ~/.dgame-invite 下的文件名，没有时为 B1 的 accounts.json。
# 同机并行的实例各用一份，同名账号在各自库里口令不同，互不覆盖。
function Get-InviteAccountsPath($Mapping) {
    $name = if ($Mapping.PSObject.Properties['accounts']) { "$($Mapping.accounts)" } else { 'accounts.json' }
    if ($name -notmatch '^[A-Za-z0-9._-]+\.json$') { throw "部署映射的 accounts 须是 ~/.dgame-invite 下的 .json 文件名：$name" }
    Join-Path $HOME ".dgame-invite/$name"
}

# Luban 内测变体导出（只导 Binary，代码沿用本提交已生成的那份）到仓库外的暂存目录，不碰生产导表目录。
function Export-InviteLuban([ValidateSet('client', 'server')] [string] $Side, [string] $Target) {
    Remove-Item -LiteralPath $Target -Recurse -Force -ErrorAction SilentlyContinue
    $output = @(& dotnet $LubanDll -t $Side -d bin --conf $LubanConf -x tableImporter.name=default -x "bin.outputDataDir=$Target" --variant "default=$InviteVariant" 2>&1)
    if ($LASTEXITCODE -ne 0) { $output | Select-Object -Last 20 | Out-Host; throw "Luban 内测变体导出失败（$Side）" }
}

# 客户端（认证入口、认证下发的 Gate 地址）用的入口：映射给了 entryHost 时用主机名，否则用连接地址。
function Get-InviteClientEntry($Mapping, [string] $Address) {
    if ($Mapping.PSObject.Properties['entryHost']) { "$($Mapping.entryHost)" } else { $Address }
}

# 对外接入方式：tailscale 经受保护隧道；public 是本轮内部测试的明文公网接入（#282 偏差），有外部玩家前须切回隧道。
function Get-InviteEntryKind($Mapping) {
    switch ($Mapping.bindAddress) { 'tailscale' { '隧道地址' } 'public' { '公网网卡内网地址（经 NAT，明文）' } default { '指定地址' } }
}

function Build-InviteTools {
    foreach ($project in @(@('GameServer/Tools/InviteDeploy', 'Release'), @('GameHeadless', 'Debug'))) {
        dotnet build (Join-Path $InviteRoot $project[0]) -c $project[1] --nologo -clp:ErrorsOnly | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "构建失败 $($project[0])" }
    }
}

# 部署拓扑里要用的端口：对外 KCP 只绑对外地址（隧道或公网网卡），内网与数据库只绑本机；恢复核对的临时库用数据库端口 + 1。
function Get-InvitePorts($Mapping) {
    $config = Get-Content -LiteralPath (Get-InviteFantasy $Mapping) -Raw | ConvertFrom-Json -AsHashtable
    $ports = [System.Collections.Generic.List[object]]::new()
    foreach ($scene in $config.machines.processes.scenes) {
        $ports.Add([pscustomobject]@{ Proto = 'tcp'; Port = [int] $scene.innerPort; Scope = 'loopback'; Use = "$($scene.type) $($scene.id) 内网" })
        if ($scene.Contains('outer')) {
            $ports.Add([pscustomobject]@{ Proto = 'udp'; Port = [int] $scene.outer.port; Scope = 'outer'; Use = "$($scene.type) $($scene.id) KCP" })
        }
    }
    $ports.Add([pscustomobject]@{ Proto = 'tcp'; Port = [int] $Mapping.mongoPort; Scope = 'loopback'; Use = 'MongoDB' })
    $ports.Add([pscustomobject]@{ Proto = 'tcp'; Port = [int] $Mapping.mongoPort + 1; Scope = 'loopback'; Use = '备份恢复核对的临时隔离库' })
    $ports
}

# 只读核对远端（ssh 免交互，sudo -n）：根目录、单元归属、端口占用、按接入方式能否取到对外绑定地址。
function Get-InviteRemoteState($Mapping) {
    # PowerShell 往外部命令写文本时每行补 CRLF，远端先去掉 CR 再交给 bash。
    $lines = Get-Content -LiteralPath $InviteRemoteScript -Raw |
        ssh -o BatchMode=yes -o ConnectTimeout=20 $Mapping.alias "tr -d '\r' | sudo -n bash -s -- $($Mapping.root) $($Mapping.service) $($Mapping.mongoService) $($Mapping.mongoPort) inspect $($Mapping.bindAddress)"
    if ($LASTEXITCODE -ne 0) { throw "远端只读核对失败（ssh 退出码 $LASTEXITCODE）" }
    $state = [ordered]@{ Root = ''; Units = @{}; Occupied = @(); Bind = $false }
    foreach ($line in $lines) {
        $parts = "$line".Split(' ')
        switch ($parts[0]) {
            'root' { $state.Root = $parts[1] }
            'unit' { $state.Units[$parts[1]] = $parts[2] }
            'port' { $state.Occupied += [pscustomobject]@{ Proto = $parts[1]; Port = [int] $parts[2]; Owner = $parts[4] } }
            'bind' { $state.Bind = $parts[1] -eq 'yes' }
        }
    }
    [pscustomobject] $state
}

# 对外连接地址（只读，IPv4）：隧道模式取远端隧道地址，公网模式取映射的 publicAddress。写进远端 net.env（Fantasy outerIP），
# 探测也直连它（本机 DNS 可能被代理改写）；客户端入口另见 Get-InviteClientEntry。不打印。
function Get-InviteEntryAddress($Mapping) {
    $address = switch ($Mapping.bindAddress) {
        'tailscale' { ssh -o BatchMode=yes -o ConnectTimeout=20 $Mapping.alias 'tailscale ip -4' | Select-Object -First 1 }
        'public' { $Mapping.publicAddress }
        default { $Mapping.bindAddress }
    }
    if ("$address" -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw '取不到对外入口地址' }
    "$address"
}

# 生成部署配置目录：服务端 Luban 内测变体导出到 $Exported，注入入口地址与拓扑端口写到 $Target，
# 再按部署检查核对（缺表、错环境、端口、区服与拓扑、注入白名单），返回 PlayVersion 与问题。
function New-InviteConfig($Mapping, [string] $Address, [string] $Target, [string] $Exported) {
    Export-InviteLuban server $Exported
    $output = @(& dotnet $InviteDeployDll server-config $Target $Exported $Mapping.environment $Address (Get-InviteFantasy $Mapping) 2>&1)
    $code = $LASTEXITCODE
    $version = ($output | Select-String '规则 (\S+)' | Select-Object -First 1)?.Matches[0].Groups[1].Value
    [pscustomobject]@{
        PlayVersion = $version
        Problems = @(if ($code -ne 0) { $output | ForEach-Object { "$_".Replace($Address, '<入口地址>') } })
    }
}

# 核对一个已有的部署配置目录（供错环境、缺表等检查复用）。
function Test-InviteConfig([string] $Binary, [string] $Environment, [string] $PlayVersion) {
    $output = @(& dotnet $InviteDeployDll check --root $Binary --environment $Environment --play-version $PlayVersion --fantasy $InviteFantasy 2>&1)
    @(if ($LASTEXITCODE -ne 0) { $output | Where-Object { "$_" -like 'FAIL *' } | ForEach-Object { "$_".Substring(5) } })
}

function Get-DirectoryDigest([string] $Path) {
    $lines = Get-ChildItem -LiteralPath $Path -File -Recurse | Sort-Object FullName | ForEach-Object {
        "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash) $([IO.Path]::GetRelativePath($Path, $_.FullName).Replace('\', '/'))"
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes(($lines -join "`n"))
    [pscustomobject]@{ Files = @($lines).Count; Digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).Substring(0, 16) }
}

# 组装发布计划并检查：目录与单元名必须在本服务的独立位置，远端已有的同名目录、单元必须属于本服务，端口不得与他人冲突。
function Get-InvitePlan($Mapping, [string] $Binary, $Config, $Remote, [string] $Publish = '') {
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($item in $Config.Problems) { $problems.Add("配置：$item") }
    $root = "$($Mapping.root)"
    if ($root -notmatch '^/srv/dgame-invite[a-z0-9-]*$') { $problems.Add("目录越界：根目录 $root 须是 /srv/dgame-invite 或 /srv/dgame-invite-<名>") }
    foreach ($unit in $Mapping.service, $Mapping.mongoService) {
        if ("$unit" -notmatch '^dgame-invite[a-z0-9-]*$') { $problems.Add("单元名 $unit 须以 dgame-invite 开头") }
    }
    if ("$($Mapping.environment)" -notmatch '^invite-[a-z0-9-]+$') { $problems.Add("环境标识 $($Mapping.environment) 须为 invite-<名>，不能用回环环境") }
    foreach ($name in $InviteReleaseFields.Keys) {
        if (-not $Mapping.PSObject.Properties[$name] -or "$($Mapping.$name)" -eq '') {
            $problems.Add("版本协商绑定缺 $name：minHostVersion、targetRelease、generation 都必填，否则整版补丁包无从核对目标")
        }
    }
    if ($Remote.Root -eq 'foreign') { $problems.Add("目录越界：远端 $root 已存在且不属于本服务") }
    foreach ($unit in $Remote.Units.Keys) { if ($Remote.Units[$unit] -eq 'foreign') { $problems.Add("远端单元 $unit 已存在且不属于本服务") } }
    if (-not $Remote.Bind) { $problems.Add("远端取不到$(Get-InviteEntryKind $Mapping)，KCP 无处绑定") }
    $ports = Get-InvitePorts $Mapping
    foreach ($port in $ports) {
        $taken = @($Remote.Occupied | Where-Object { $_.Proto -eq $port.Proto -and $_.Port -eq $port.Port -and $_.Owner -ne 'ours' })
        if ($taken.Count -gt 0) { $problems.Add("端口冲突：$($port.Proto) $($port.Port)（$($port.Use)）已被其他进程占用") }
    }
    $commit = (git -C $InviteRoot rev-parse --short=10 HEAD)
    $dirty = @(git -C $InviteRoot status --porcelain --untracked-files=no).Count -gt 0
    [pscustomobject]@{
        Alias = $Mapping.alias
        Environment = $Mapping.environment
        Commit = $commit + $(if ($dirty) { '（工作区有未提交改动）' } else { '' })
        PlayVersion = $Config.PlayVersion
        Binding = @(Get-InviteReleaseBinding $Mapping)
        FantasyName = Split-Path (Get-InviteFantasy $Mapping) -Leaf
        Fantasy = (Get-FileHash -LiteralPath (Get-InviteFantasy $Mapping) -Algorithm SHA256).Hash.Substring(0, 16)
        Binary = if (Test-Path -LiteralPath $Binary) { Get-DirectoryDigest $Binary } else { $null }
        Publish = if ($Publish -and (Test-Path -LiteralPath $Publish)) { Get-DirectoryDigest $Publish } else { $null }
        Ports = $ports
        Entry = Get-InviteEntryKind $Mapping
        ClientEntry = if ($Mapping.PSObject.Properties['entryHost']) { '主机名（客户端按 DNS 解析）' } else { '连接地址' }
        Plain = $Mapping.bindAddress -eq 'public'
        Root = $root
        Service = $Mapping.service
        MongoService = $Mapping.mongoService
        Problems = $problems
    }
}

function Write-InvitePlan($Plan) {
    "目标别名      $($Plan.Alias)（环境 $($Plan.Environment)）"
    "源提交        $($Plan.Commit)"
    "规则版本      $($Plan.PlayVersion)"
    "拓扑配置      $($Plan.FantasyName) sha256 $($Plan.Fantasy)（远端为版本目录里的 Fantasy.invite.jsonc）"
    "配置目录      $(if ($Plan.Binary) { "$($Plan.Binary.Files) 个文件，摘要 $($Plan.Binary.Digest)" } else { '未生成' })"
    "业务开关      GameConfig 源表的内测变体导出（--variant default=$InviteVariant）；部署期只注入入口地址与端口，客户端入口用$($Plan.ClientEntry)"
    "发布文件      $(if ($Plan.Publish) { "$($Plan.Publish.Files) 个文件，摘要 $($Plan.Publish.Digest)" } else { 'Upload 时生成（dotnet publish linux-x64 自包含）' })"
    '待用端口'
    foreach ($port in $Plan.Ports) { "  $($port.Proto) $($port.Port)  $(if ($port.Scope -eq 'outer') { "只绑$($Plan.Entry)" } else { '只绑本机' })  $($port.Use)" }
    if ($Plan.Plain) { '接入方式      公网明文：口令与登录令牌不加密，仅限本轮内部测试（#282 偏差），云厂商防火墙只放两个 KCP UDP 端口' }
    "服务          $($Plan.MongoService)（私有 MongoDB，用户 $($Plan.Service)-db）→ $($Plan.Service)（Release -g 1，用户 $($Plan.Service)）"
    "目录          版本 $($Plan.Root)/releases/<版本>（current 指向当前），数据 $($Plan.Root)/mongo，运行环境与签发材料 /etc/$($Plan.Service)"
    "版本协商绑定  $(if ($Plan.Binding.Count) { $Plan.Binding -join '，' } else { '无' })"
    "备份位置      $($Plan.Root)/backup/<UTC 时间>.archive.gz（仅 root 可读），恢复核对用临时隔离实例 $($Plan.Root)/restore-check"
    '撤回顺序      -Action Withdraw 依次执行：1 备份内测库 → 2 停止并停用游戏单元 → 3 停止并停用数据库单元 → 4 保留版本、数据与备份（删除另行确认）；回退版本：映射改回上一版本的目标和代次后 -Action Install -Release <上一版本>，存档不回滚；装新版后只激活过实现的，改用旧代码 Upload、Install 一份更高代次的版本；换过规则的，先在运行中撤回规则，再这样做。步骤见出包检查清单第 6 节「安装失败怎么退」'
    if ($Plan.Problems.Count -eq 0) { '结论          可以部署' }
    else { '结论          阻止部署'; foreach ($problem in $Plan.Problems) { "  BLOCK $problem" } }
}
