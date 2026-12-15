param(
    # 实际部署映射，放仓库外（见 Invite/invite.sample.json）；客户端入口取 entryHost（没有时为连接地址），认证端口取拓扑（映射的 fantasy，默认 B1 拓扑）。
    [Parameter(Mandatory)] [string] $Mapping,
    [Parameter(Mandatory)] [string] $PackageVersion,
    # APK 输出路径（建议仓库外或 .agents/runs/ 下）。
    [Parameter(Mandatory)] [string] $Output,
    # YooAsset 输出根：OutputCache 文件名长，放短路径避免超过 260 字符。
    [string] $BundleRoot = (Join-Path $HOME '.dgame-invite/client/bundles')
)

# 内测 Android 包（Release、IL2CPP、ARM64）：客户端功能参数表来自 Luban 内测变体导出，只注入认证入口（白名单见 DeploymentCheck.InjectableFields），
# 其余客户端 Binary 必须与本提交逐字节相同。构建在本线 Editor 里经项目 CLI 执行：切 Android → 一次脚本调用里 HybridCLR GenerateAll 与 ReleaseTools.BuildAll；
# 结束后（含失败）还原功能参数表并把活动平台切回 StandaloneWindows64（Android 活动平台下 PlayMode 布局用例会误报）。
# 入口地址只在仓库外的暂存目录与构建期间的那一个文件里，输出不打印。退出码：0 成功；1 失败。
. (Join-Path $PSScriptRoot 'Invite/Invite.Common.ps1')
$map = Read-InviteMapping $Mapping
$project = Join-Path $InviteRoot 'GameUnity'
$unity = Join-Path $project 'Tools/unity.exe'
$relative = 'Assets/BundleAssets/Configs/Binary/tbfuncparamconfig.bytes'
$target = Join-Path $project $relative
$stage = Join-Path $HOME ".dgame-invite/client/$PackageVersion"
$apk = [IO.Path]::GetFullPath($Output)

function Invoke-Unity([string[]] $Arguments, [int] $Timeout) {
    $text = (& $unity command --project-path $project --timeout $Timeout --result-only @Arguments 2>&1) -join "`n"
    if ($LASTEXITCODE -ne 0) { throw "Unity CLI 失败：$($Arguments -join ' ')：$text" }
    $text
}

function Switch-Target([string] $Name) {
    Invoke-Unity @('build.target', 'switch', '--target', $Name, '--confirm', 'true', '--timeout', '120') 180 | Out-Null
    $deadline = [DateTime]::UtcNow.AddMinutes(30)
    do {
        Start-Sleep -Seconds 5
        $status = try { Invoke-Unity @('build.target', 'switch_status') 60 | ConvertFrom-Json } catch { $null }
    } while ([DateTime]::UtcNow -lt $deadline -and ($null -eq $status -or $status.status -ne 'completed'))
    if ($null -eq $status -or $status.activeBuildTarget -ne $Name) { throw "活动平台没有切到 $Name" }
    Wait-EditorIdle
    "活动平台 $Name"
}

# 切平台后还会有一到两次脚本重载；连续三次查询（间隔 5 秒）都空闲且代码加载次数不变才算稳定，否则后续调用会被重载打断。
function Wait-EditorIdle {
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    $last = -1; $stable = 0
    while ($stable -lt 3) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Editor 10 分钟内没有稳定空闲' }
        Start-Sleep -Seconds 5
        $editor = try { Invoke-Unity @('editor', 'status') 60 | ConvertFrom-Json } catch { $null }
        $idle = $null -ne $editor -and $editor.status -eq 'ready' -and -not $editor.compiling -and -not $editor.domainReloadInProgress
        $stable = if ($idle -and $editor.codeLoadCount -eq $last) { $stable + 1 } else { 0 }
        $last = if ($idle) { $editor.codeLoadCount } else { -1 }
    }
}

if (@(git -C $InviteRoot status --porcelain -- "GameUnity/$relative").Count -gt 0) { throw "$relative 有未提交改动，先处理再构建" }
# 构建会改写已跟踪的构建副产物（热更与 AOT 补充元数据 bytes、图集排序）；构建前干净的，构建后还原为提交内容。
$byproducts = @('GameUnity/Assets/BundleAssets/DLL', 'GameUnity/Assets/AssetArt/Atlas') |
    Where-Object { @(git -C $InviteRoot status --porcelain -- $_).Count -eq 0 }
$status = Invoke-Unity @('editor', 'status') 60 | ConvertFrom-Json
if ([IO.Path]::GetFullPath($status.projectPath) -ne [IO.Path]::GetFullPath($project)) { throw "Editor 不是本检出的 GameUnity：$($status.projectPath)" }

Build-InviteTools
New-Item -ItemType Directory -Path $stage, (Split-Path $apk) -Force | Out-Null
Export-InviteLuban client (Join-Path $stage 'luban')
$entry = Get-InviteClientEntry $map (Get-InviteEntryAddress $map)
$injected = Join-Path $stage 'tbfuncparamconfig.bytes'
$output = @(& dotnet $InviteDeployDll client-config $injected (Join-Path $stage 'luban') (Split-Path $target) $map.environment $entry (Get-InviteFantasy $map) 2>&1)
$output | ForEach-Object { "$_".Replace($entry, '<入口地址>') }
if ($LASTEXITCODE -ne 0) { throw '客户端功能参数表未通过检查' }

$script = Join-Path $stage 'build.cs'
Set-Content -LiteralPath $script -Encoding utf8 -Value @"
// Build-InviteAndroid.ps1 生成：Release Android 整包，隔离输出，不复制到外部地址、不打开目录。
using UnityEditor;
AssetDatabase.ImportAsset("$relative", ImportAssetOptions.ForceUpdate);
// 与 BuildAll 在同一次调用里执行：单独调菜单会触发脚本重载，CLI 连接中途断开。
HybridCLR.Commands.PrebuildCommand.GenerateAll();
var config = DGame.BuildPipelineConfig.CreateDefault(BuildTarget.Android);
config.PackageVersion = "$PackageVersion";
config.AssetBundleOutputRoot = "$($BundleRoot.Replace('\', '/'))";
config.PlayerOutputPath = "$($apk.Replace('\', '/'))";
config.DevelopmentBuild = false;
config.CopyToBuildAddress = false;
config.OpenOutputDirectory = false;
bool ok = DGame.ReleaseTools.BuildAll(config);
`$"ok={ok} target={config.BuildTarget} dev={config.DevelopmentBuild} version={config.PackageVersion}"
"@

$started = [DateTime]::UtcNow
try {
    Copy-Item -LiteralPath $injected -Destination $target -Force
    Switch-Target Android
    $result = Invoke-Unity @('script', 'eval', '--file', $script, '--timeout', '5400') 5500
    "构建：$result"
    if ($result -notmatch 'ok=True') { throw 'BuildAll 未成功，见 Editor console' }
} finally {
    git -C $InviteRoot checkout -- "GameUnity/$relative" @($byproducts)
    Invoke-Unity @('script', 'eval', '--code', 'UnityEditor.AssetDatabase.Refresh(); "restored"') 300 | Out-Null
    "功能参数表与构建副产物已还原为提交内容"
    Switch-Target StandaloneWindows64
}

$hash = (Get-FileHash -LiteralPath $apk -Algorithm SHA256).Hash.ToLowerInvariant()
"APK $apk：$((Get-Item -LiteralPath $apk).Length) 字节，sha256 $hash，用时 $([int]([DateTime]::UtcNow - $started).TotalMinutes) 分钟"
