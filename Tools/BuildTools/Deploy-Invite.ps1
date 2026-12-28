param(
    # 实际部署映射，放仓库外（见 Invite/invite.sample.json）。
    [Parameter(Mandatory)] [string] $Mapping,
    [Parameter(Mandatory)]
    [ValidateSet('Upload', 'Install', 'Status', 'Backup', 'RestoreCheck', 'Stop', 'Start', 'Withdraw', 'Block', 'Unblock', 'Invite', 'Revoke', 'Show', 'Probe',
        'GameplayAdmit', 'GameplayActivate', 'GameplayWithdraw', 'GameplaySwitch', 'GameplayRelease', 'GameplayCancel', 'GameplayStatus')]
    [string] $Action,
    # Install 的版本名：Upload 最后一行打印的，或主机上已有的旧版本。
    [string] $Release = '',
    # Invite / Revoke / Show / Probe 的账号；Invite 可给多个。
    [string[]] $Account = @(),
    # Probe：read 只读确认点，merge 再合成一次，relogin 合成后保持在线 Hold 秒再重登比对，
    # revoked 开局后在线等 Hold 秒（期间另行撤销该账号）再核对既有会话、旧授权、再认证、未开通账号与公开注册都被拒；
    # stale-host 开局后以空宿主再开局，须得到 UpgradeHost 且不建分支、不写档（最低宿主的反例）。
    [ValidateSet('read', 'merge', 'relogin', 'revoked', 'stale-host')] [string] $Mode = 'read',
    [int] $Hold = 0,
    # RestoreCheck 的备份归档名；Block 的 UDP 端口。
    [string] $Archive = '',
    [int] $Port = 0,
    # 同进程切换玩法（映射须有 patchChannel）：GameplayAdmit 的本机候选目录（Build-GameplayCandidate.ps1 的产物）、GameplayActivate 的候选名；
    # GameplaySwitch 的候选名，省略时撤回到上一次切换之前的规则。执行的是随程序的玩法时不能发起，先把当前规则补成候选并激活。
    [string] $Candidate = '',
    # GameplayWithdraw / GameplaySwitch 的新代次，须高于当前代次和以往每一批；GameplayRelease / GameplayCancel 的批次代次。
    [long] $Generation = 0,
    # GameplaySwitch：有结清能力的客户端发布号，和确认没有登录、不必等的角色 ID。
    [string[]] $SettleRelease = @(),
    [string[]] $Absent = @(),
    # GameplayRelease：已发布并核验过的目标客户端补丁清单 release.json，服务端验签并核对规则、协议和最低安装包。
    [string] $ClientRelease = ''
)

# 云端内测部署与运维（#287）。部署分两步：Upload 构建并跑与 Preview-Invite.ps1 相同的检查，不通过不写远端，通过后上传并在主机上核对，不动正在跑的服务；
# Install 只切到主机上已有的版本并重启，两步都用本次检出里的 invite-remote.sh。先后顺序见 docs/design/系统/热更与出包/出包检查清单.md 第 6 节。
# 其余动作经 ssh 调远端 current 版本里的 invite-remote.sh。受邀口令由远端邀请工具随机生成，只存本机 ~/.dgame-invite 下映射的 accounts 文件（默认 accounts.json）。
. (Join-Path $PSScriptRoot 'Invite/Invite.Common.ps1')
$map = Read-InviteMapping $Mapping
# pwsh -File 不把 a,b 解析成数组，这里统一按逗号拆开。
$Account = @($Account | ForEach-Object { "$_".Split(',', [StringSplitOptions]::RemoveEmptyEntries) })
$private = Join-Path $HOME '.dgame-invite'
$accountsPath = Get-InviteAccountsPath $map
$remoteArgs = "$($map.root) $($map.service) $($map.mongoService) $($map.mongoPort)"

function Invoke-Remote([string] $Command, [string] $InputText = $null) {
    $call = "sudo -n bash $($map.root)/current/invite-remote.sh $remoteArgs $Command"
    if ($null -ne $InputText) { $InputText | ssh -o BatchMode=yes $map.alias $call } else { ssh -o BatchMode=yes $map.alias $call }
    if ($LASTEXITCODE -ne 0) { throw "远端 $Command 失败（退出码 $LASTEXITCODE）" }
}

# 传到主机 /tmp/<版本名>.<扩展名>。失败时删掉传到一半的和先传上去的：归档含入口地址，重试又会换版本名。
function Send-ReleaseFile([string] $Version, [string] $Path, [string] $Extension) {
    scp -q -o BatchMode=yes $Path "$($map.alias):/tmp/$Version.$Extension"
    if ($LASTEXITCODE -eq 0) { return }
    ssh -o BatchMode=yes $map.alias "rm -f /tmp/$Version.sh /tmp/$Version.tgz"
    throw "上传 $(Split-Path $Path -Leaf) 失败，线上没有变化$(if ($LASTEXITCODE -ne 0) { "；主机 /tmp 没清理成，可能留有 $Version.*" })"
}

# Upload、Install：用本次检出里的远端脚本（版本目录里的可能是旧的），跑完删掉脚本和没用上的归档。
function Invoke-ReleaseScript([string] $Version, [string] $Command) {
    Send-ReleaseFile $Version $InviteRemoteScript 'sh'
    ssh -o BatchMode=yes $map.alias "sudo -n bash /tmp/$Version.sh $remoteArgs $Command; code=`$?; rm -f /tmp/$Version.sh /tmp/$Version.tgz; exit `$code"
}

function Read-Accounts {
    if (Test-Path -LiteralPath $accountsPath) { Get-Content -LiteralPath $accountsPath -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
}

switch ($Action) {
    'Upload' {
        Build-InviteTools
        $version = "$(git -C $InviteRoot rev-parse --short=10 HEAD)-$([DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))"
        $stage = Join-Path $private "stage/$version"
        $binary = Join-Path $stage 'Configs/Binary'
        $config = New-InviteConfig $map (Get-InviteClientEntry $map (Get-InviteEntryAddress $map)) $binary (Join-Path $private "stage/$version.luban")
        foreach ($project in @(@('GameServer/Server/Main/Main.csproj', 'server'), @('GameServer/Tools/InviteAccess/InviteAccess.csproj', 'tools'))) {
            dotnet publish (Join-Path $InviteRoot $project[0]) -c Release -r linux-x64 --self-contained true --nologo -clp:ErrorsOnly -o (Join-Path $stage $project[1]) | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "发布失败 $($project[0])" }
        }
        $plan = Get-InvitePlan $map $binary $config (Get-InviteRemoteState $map) (Join-Path $stage 'server')
        Write-InvitePlan $plan
        if ($plan.Problems.Count -gt 0) { throw '检查未通过，未写远端' }

        # 所选拓扑在版本目录里统一叫 Fantasy.invite.jsonc：单元的 ExecStart 与邀请工具按这个名字找。
        Copy-Item -LiteralPath (Get-InviteFantasy $map) -Destination (Join-Path $stage 'Fantasy.invite.jsonc')
        Copy-Item -LiteralPath $InviteRemoteScript -Destination $stage
        $releaseEnv = @("DGAME_ENVIRONMENT=$($map.environment)", "DGAME_PLAY_VERSION=$($config.PlayVersion)",
            "DGAME_CONFIG_ROOT=$($map.root)/current/Configs/Binary") + @(Get-InviteReleaseBinding $map) + @(Get-InviteGameplayBinding $map)
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Patch/patch-signing.public.xml') -Destination (Join-Path $stage 'signing.public.xml')
        Set-Content -LiteralPath (Join-Path $stage 'release.env') -NoNewline -Value (($releaseEnv -join "`n") + "`n")
        $manifest = Get-ChildItem -LiteralPath $stage -File -Recurse | Sort-Object FullName | ForEach-Object {
            "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $([IO.Path]::GetRelativePath($stage, $_.FullName).Replace('\', '/'))"
        }
        Set-Content -LiteralPath (Join-Path $stage 'manifest.sha256') -NoNewline -Value (($manifest -join "`n") + "`n")
        $archive = Join-Path $private "stage/$version.tgz"
        # 用 Windows 自带的 bsdtar：从 Git Bash 启动时 PATH 里的 GNU tar 会把 C: 当成远程主机。
        & (Join-Path $env:SystemRoot 'System32/tar.exe') -czf $archive -C (Join-Path $private 'stage') $version
        if ($LASTEXITCODE -ne 0) { throw '打包失败' }
        Send-ReleaseFile $version $archive 'tgz'
        Invoke-ReleaseScript $version "upload $version"
        if ($LASTEXITCODE -ne 0) { throw "远端核对失败（退出码 $LASTEXITCODE），线上没有变化；排除原因后重新 Upload" }
        "已上传 $version，未安装"
    }
    'Install' {
        # 都在连主机之前核对，版本名和目标还会拼进远端命令。
        if ($Release -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$') { throw 'Install 要给出 -Release <版本名>：Upload 最后一行打印的，或主机上已有的旧版本' }
        foreach ($name in 'targetRelease', 'generation') { if (-not $map.PSObject.Properties[$name]) { throw "部署映射缺少 $name，无从核对版本的目标" } }
        Invoke-ReleaseScript $Release "install $Release $($map.bindAddress) $(Get-InviteEntryAddress $map) $($map.targetRelease) $($map.generation)"
        if ($LASTEXITCODE -ne 0) { throw "安装失败（退出码 $LASTEXITCODE），原因见上面的输出；断线或没有输出就重新执行同一条，其余按出包检查清单第 6 节「安装失败怎么退」" }
        "已安装 $Release"
    }
    'Status' { Invoke-Remote 'status' }
    'Backup' { Invoke-Remote 'backup' }
    'RestoreCheck' { Invoke-Remote "restore-check $Archive" }
    'Stop' { Invoke-Remote 'stop' }
    'Start' { Invoke-Remote 'start' }
    'Withdraw' { Invoke-Remote 'withdraw' }
    'Block' { Invoke-Remote "block $Port" }
    'Unblock' { Invoke-Remote 'unblock' }
    'GameplayAdmit' {
        $source = (Resolve-Path -LiteralPath $Candidate).Path
        $name = Split-Path $source -Leaf
        if ($name -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$' -or -not (Test-Path -LiteralPath (Join-Path $source 'candidate.json'))) { throw "不是候选目录：$source" }
        New-Item -ItemType Directory -Path (Join-Path $private 'stage') -Force | Out-Null
        $archive = Join-Path $private "stage/$name.candidate.tgz"
        & (Join-Path $env:SystemRoot 'System32/tar.exe') -czf $archive -C (Split-Path $source) $name
        if ($LASTEXITCODE -ne 0) { throw '打包失败' }
        scp -q -o BatchMode=yes $archive "$($map.alias):/tmp/$name.tgz"
        if ($LASTEXITCODE -ne 0) { throw '上传失败' }
        Invoke-Remote "gameplay admit $name"
    }
    'GameplayActivate' { Invoke-Remote "gameplay activate $Candidate" }
    'GameplayWithdraw' { Invoke-Remote "gameplay withdraw $Generation" }
    'GameplaySwitch' {
        $releases = ($SettleRelease -join ',').Split(',', [StringSplitOptions]::RemoveEmptyEntries) -join ','
        if (-not $releases) { throw 'GameplaySwitch 要给出 -SettleRelease' }
        $roles = ($Absent -join ',').Split(',', [StringSplitOptions]::RemoveEmptyEntries) -join ','
        $name = if ($Candidate) { $Candidate } else { '-' }
        Invoke-Remote "gameplay switch $Generation $name $releases $roles"
    }
    'GameplayRelease' {
        # 清单按它自己的发布号命名；远端再验签，这里只取名字。
        $envelope = Get-Content -LiteralPath $ClientRelease -Raw | ConvertFrom-Json
        $name = ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($envelope.payload)) | ConvertFrom-Json).release
        if ($name -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$') { throw "不是客户端补丁清单：$ClientRelease" }
        scp -q -o BatchMode=yes $ClientRelease "$($map.alias):/tmp/$name.release.json"
        if ($LASTEXITCODE -ne 0) { throw '上传失败' }
        Invoke-Remote "gameplay release $Generation $name"
    }
    'GameplayCancel' { Invoke-Remote "gameplay cancel $Generation" }
    'GameplayStatus' { Invoke-Remote 'gameplay status' }
    'Invite' {
        # 口令由远端邀请工具随机生成（不接受自设），从它的输出里取走保存到本机，不显示。
        $accounts = Read-Accounts
        foreach ($name in $Account) {
            $lines = @(Invoke-Remote "invite add $name")
            $secret = @($lines | Where-Object { "$_".StartsWith('受邀口令 ') })
            if ($secret.Count -ne 1) { throw "邀请工具没有返回 $name 的口令" }
            $accounts[$name] = "$($secret[0])".Substring('受邀口令 '.Length).Trim()
            New-Item -ItemType Directory -Path $private -Force | Out-Null
            $accounts | ConvertTo-Json | Set-Content -LiteralPath $accountsPath
            $lines | Where-Object { -not "$_".StartsWith('受邀口令 ') }
        }
    }
    'Revoke' { foreach ($name in $Account) { Invoke-Remote "invite revoke $name" } }
    'Show' { foreach ($name in $Account) { Invoke-Remote "invite show $name" } }
    'Probe' {
        Build-InviteTools
        $accounts = Read-Accounts
        $name = $Account[0]
        if (-not $accounts.ContainsKey($name)) { throw "本机没有账号 $name 的口令" }
        $binding = ssh -o BatchMode=yes $map.alias "cat $($map.root)/current/release.env"
        $env:DGAME_PLAY_VERSION = ($binding | Select-String '^DGAME_PLAY_VERSION=(.+)$').Matches[0].Groups[1].Value
        $env:DGAME_INVITE_PROBE_USER = $name
        $env:DGAME_INVITE_PROBE_PASSWORD = $accounts[$name]
        $env:DGAME_INVITE_PROBE_HOLD = "$Hold"
        # 开局报告的宿主版本（客户端的 Application.version）取映射的 hostVersion，没给时为空。
        $env:DGAME_INVITE_PROBE_HOST_VERSION = if ($map.PSObject.Properties['hostVersion']) { "$($map.hostVersion)" } else { '' }
        # 入口是主机名时，探测核对认证下发的 Gate 地址就是它，连接仍直连部署地址（本机 DNS 可能被代理改写）。
        if ($map.PSObject.Properties['entryHost']) { $env:DGAME_INVITE_PROBE_HOST = $map.entryHost }
        $authPort = (Get-InvitePorts $map | Where-Object { $_.Scope -eq 'outer' -and $_.Use -like 'Authentication*' }).Port
        try {
            & dotnet $InviteDeployDll probe "$(Get-InviteEntryAddress $map):$authPort" $Mode $HeadlessDll (Join-Path $private 'probe')
            $code = $LASTEXITCODE
        } finally {
            Remove-Item Env:DGAME_INVITE_PROBE_PASSWORD, Env:DGAME_INVITE_PROBE_USER, Env:DGAME_INVITE_PROBE_HOLD, Env:DGAME_INVITE_PROBE_HOST, Env:DGAME_INVITE_PROBE_HOST_VERSION -ErrorAction SilentlyContinue
        }
        exit $code
    }
}
