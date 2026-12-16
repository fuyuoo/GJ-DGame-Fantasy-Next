param(
    # 省略时只校验脱敏样例（Invite/invite.sample.json）和发布计划，不连远端；给出实际映射时只读核对远端。
    [string] $Mapping = ''
)

# 「隔离部署与撤回」预览（#287）：列出目标别名、源提交、配置和文件摘要、待用端口、服务、备份位置和撤回顺序。
# 缺表、错环境、目录越界、端口冲突、版本协商绑定缺项都阻止部署；预览不写远端，部署配置只生成在本机。
# 退出码：0 可以部署（样例模式下另需各类阻止都生效）；1 阻止或失败。
. (Join-Path $PSScriptRoot 'Invite/Invite.Common.ps1')

Build-InviteTools
if ($Mapping) {
    $map = Read-InviteMapping $Mapping
    $stage = Join-Path $HOME ".dgame-invite/stage/preview"
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    $binary = Join-Path $stage 'Configs/Binary'
    $config = New-InviteConfig $map (Get-InviteClientEntry $map (Get-InviteEntryAddress $map)) $binary (Join-Path $stage 'luban')
    $plan = Get-InvitePlan $map $binary $config (Get-InviteRemoteState $map)
    Write-InvitePlan $plan
    '远端写入      无（预览只读）'
    exit ([int] ($plan.Problems.Count -gt 0))
}

$map = Read-InviteMapping (Join-Path $PSScriptRoot 'Invite/invite.sample.json')
$work = Join-Path $InviteRoot ('.agents/runs/invite-preview-' + [Guid]::NewGuid().ToString('N'))
$binary = Join-Path $work 'Configs/Binary'
$sampleRemote = [pscustomobject]@{
    Root = 'absent'; Units = @{}; Bind = $true
    Occupied = @($map.occupiedPorts | ForEach-Object { $p = "$_".Split(' '); [pscustomobject]@{ Proto = $p[0]; Port = [int] $p[1]; Owner = 'other' } })
}
$config = New-InviteConfig $map (Get-InviteClientEntry $map $map.bindAddress) $binary (Join-Path $work 'luban')
$plan = Get-InvitePlan $map $binary $config $sampleRemote
'== 脱敏样例的发布计划'
Write-InvitePlan $plan
$ok = $plan.Problems.Count -eq 0

# 四类变更前检查和版本协商绑定缺项各造一例，都必须阻止部署。
'== 阻止部署的检查'
$missing = Join-Path $work 'missing/Configs/Binary'
New-Item -ItemType Directory -Path $missing -Force | Out-Null
Copy-Item -Path (Join-Path $binary '*.bytes') -Destination $missing
Remove-Item -LiteralPath (Join-Path $missing 'tbmergeorderconfig.bytes')
$cases = [ordered]@{
    '缺表' = { Get-InvitePlan $map $missing ([pscustomobject]@{ PlayVersion = $config.PlayVersion; Problems = @(Test-InviteConfig $missing $map.environment $config.PlayVersion) }) $sampleRemote }
    '错环境' = { Get-InvitePlan $map $binary ([pscustomobject]@{ PlayVersion = $config.PlayVersion; Problems = @(Test-InviteConfig $binary 'loopback' $config.PlayVersion) }) $sampleRemote }
    '目录越界' = { Get-InvitePlan ($map | Select-Object * | ForEach-Object { $_.root = '/srv/dgame-invite/../../etc'; $_ }) $binary $config $sampleRemote }
    '端口冲突' = { Get-InvitePlan $map $binary $config ([pscustomobject]@{ Root = 'absent'; Units = @{}; Bind = $true; Occupied = @([pscustomobject]@{ Proto = 'udp'; Port = 21001; Owner = 'other' }) }) }
}
foreach ($name in $cases.Keys) {
    $blocked = & $cases[$name]
    if ($blocked.Problems.Count -gt 0) { "PASS $name 阻止部署：$($blocked.Problems[0])" }
    else { "FAIL $name 没有阻止部署"; $ok = $false }
}
# 版本协商绑定三项各缺一次，都要阻止部署并点名缺的那一项。
foreach ($field in $InviteReleaseFields.Keys) {
    $blocked = Get-InvitePlan ($map | Select-Object * -ExcludeProperty $field) $binary $config $sampleRemote
    $named = @($blocked.Problems | Where-Object { $_ -like "版本协商绑定缺 $field*" })
    if ($named.Count -gt 0) { "PASS 缺版本协商绑定 $field 阻止部署：$($named[0])" }
    else { "FAIL 缺版本协商绑定 $field 没有阻止部署"; $ok = $false }
}
Remove-Item -LiteralPath $work -Recurse -Force
exit ([int] (-not $ok))
