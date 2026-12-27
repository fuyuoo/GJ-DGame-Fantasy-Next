<#
.SYNOPSIS
在本线 Editor 里构建内测 Android 包（Release、IL2CPP、ARM64）。

.DESCRIPTION
客户端功能参数表来自 Luban 内测变体导出，只注入认证入口（白名单见 DeploymentCheck.InjectableFields），其余客户端 Binary 必须与本提交逐字节相同。
经项目 CLI：切 Android，等 Editor 稳定空闲后在一次脚本调用里执行 HybridCLR GenerateAll 与 ReleaseTools.BuildAll，
结束后（含失败）先切回 StandaloneWindows64（Android 活动平台下 PlayMode 布局用例会误报），再用 git checkout 还原构建期写入的文件。

构建期写入、结束后还原：
- 功能参数表（入口地址）；构建副产物 BundleAssets/DLL 的 bytes 与图集排序。
- -PatchEnvironment：UpdateSettings 的补丁主备地址（渠道、环境标识必须与提交相同，-Smoke 时取环境文件），GameEntry.prefab 的 ResourceModuleDriver 改 HostPlayMode。
- -Keystore：Player 自定义签名（路径、别名写进 ProjectSettings，口令只在内存，结束后清空）。
- -Smoke：应用 ID 加 .smoke 后缀。
地址与口令由 C# 在 Editor 里从仓库外文件读取，不进生成脚本、输出和日志。构建前干净、构建后出现改动的文件会让脚本失败。
-PatchEnvironment 构建成功后、还原前，把 BundleAssets/DLL 的 bytes 快照到 <frozenRoot>/<PackageVersion>/（frozenRoot 取环境文件，-Smoke 时须与正式快照根分开），
供同一底包的补丁固定 AOT 字节；快照记下的应用 ID 就是补丁清单的宿主。裁剪后的程序集一起存进 stripped/，补丁预览用它核对热更代码用到的方法。
打完包后、写快照前解开包内全部资源包查登录密钥，查到或没查全都失败，只报数量。构建失败时打印 BuildReport 摘要和第一条错误（build-result.json）。

-AssetBundlesOnly 打同一底包的补丁 AB（发布号即 -PackageVersion；冒烟底包的补丁加 -Smoke），之后交 Publish-AndroidPatch.ps1 预览与上传：
要求工作区干净；功能参数表按字段名与底包比较，底包已有字段的类型和值须全部相同，只允许多出新字段（只输出字段名）；底包为环境文件的 base，快照取 <frozenRoot>/<base 版本>/。
11 份 AOT 元数据从快照写回 HybridCLR 裁剪目录（不跑 Generate/All，BuildPlayer 之后裁剪目录的字节已与底包不同），
BuildAssetBundles 关闭内置与外部目录复制，输出到环境的 buildRoot；切回平台、还原后核对 16 份 DLL rawfile、
AOT 与底包相同，并从资源包读出功能参数表再比一遍，新增字段名和来源写进 <stageRoot>/<别名>/<发布号>/build-origin.txt（版本目录之外）；
从资源包取出的热更 DLL 和各自摘要放在 <构建输出>.hot-dlls/，补丁预览用它核对底包方法。
退出码：0 成功；1 失败。

.EXAMPLE
pwsh.exe -NoProfile -File Tools/BuildTools/Build-InviteAndroid.ps1 -Mapping <部署映射> -PackageVersion <版本> -Output <apk>
不带补丁环境：Offline、占位补丁地址、Unity 调试签名。应用 ID 为 com.dgame.fantasy.qa，不再产出 B1 包（com.dgame.fantasy.qa.b1）。

.EXAMPLE
pwsh.exe -NoProfile -File Tools/BuildTools/Build-InviteAndroid.ps1 -Mapping ~/.dgame-invite/invite-b2.json -PatchEnvironment qa2-cos -Keystore <keystore> -KeyAlias <别名> -PassFile <口令文件> -PackageVersion <版本> -BundleRoot ~/.dgame-patch/frozen -Output <apk>
冻结底包：Host 模式、qa2-cos 主备地址、自定义签名，DLL 快照写 ~/.dgame-patch/frozen/<版本>/。加 -Preview 只核对和编译预检。

.EXAMPLE
pwsh.exe -NoProfile -File Tools/BuildTools/Build-InviteAndroid.ps1 -Mapping ~/.dgame-invite/invite-b2.json -PatchEnvironment qa2-cos -AssetBundlesOnly -PackageVersion <发布号>
补丁 AB：环境文件 qa2-cos 的 base 已指向底包版本目录，输出 <buildRoot>/Android/DefaultPackage/<发布号>。

.EXAMPLE
pwsh.exe -NoProfile -File Tools/BuildTools/Build-InviteAndroid.ps1 -Mapping ~/.dgame-invite/invite-b2.json -PatchEnvironment qa-cos-probe -Smoke -Keystore <keystore> -KeyAlias <别名> -PassFile <口令文件> -PackageVersion b3-smoke1 -BundleRoot ~/.dgame-patch/smoke -Output <apk>
冒烟底包：快照写 qa-cos-probe 的 frozenRoot（~/.dgame-patch/frozen-smoke）。把 base 指向它之后，换成 -AssetBundlesOnly -Smoke -PackageVersion b3-smoke1-p1 打冒烟候选。
#>
param(
    # 实际部署映射，放仓库外（见 Invite/invite.sample.json）；客户端入口取 entryHost（没有时为连接地址），认证端口取拓扑（映射的 fantasy，默认 B1 拓扑）。
    [Parameter(Mandatory)] [string] $Mapping,
    # YooAsset PackageVersion：内置版本号，也是登录页版本号与开局上报的 ReleaseId。
    [Parameter(Mandatory)] [string] $PackageVersion,
    # APK 输出路径（建议仓库外或 .agents/runs/ 下）。
    [string] $Output = '',
    # YooAsset 输出根：OutputCache 文件名长，放短路径避免超过 260 字符。
    [string] $BundleRoot = (Join-Path $HOME '.dgame-invite/client/bundles'),
    # 补丁发布环境别名（见 Patch/patch-environments.sample.json）：注入主备补丁地址并改 HostPlayMode。不传时为 Offline 与占位地址。
    [string] $PatchEnvironment = '',
    # 补丁发布环境文件，默认 ~/.dgame-patch/environments.json。
    [string] $PatchEnvironmentFile = '',
    # 冒烟包：应用 ID 加 .smoke 后缀，补丁渠道与环境标识取自 -PatchEnvironment（可与提交不同），DLL 快照写到与正式快照分开的 frozenRoot。
    [switch] $Smoke,
    # 自定义签名的 keystore（仓库外绝对路径，可用 ~/）；与 -KeyAlias、-PassFile 同给或都不给（都不给时为 Unity 调试签名）。
    [string] $Keystore = '',
    [string] $KeyAlias = '',
    # 口令文件（仓库外）：keystore 与别名用同一口令（PKCS12 只有一个口令），末尾换行忽略。
    [string] $PassFile = '',
    # 只打同一底包的补丁 AB（需要 -PatchEnvironment，不出 APK）。
    [switch] $AssetBundlesOnly,
    # 只核对参数与环境、导出注入的配置并让 Editor 编译预检生成的构建脚本；不切平台、不写工程、不构建。
    [switch] $Preview
)

. (Join-Path $PSScriptRoot 'Invite/Invite.Common.ps1')
. (Join-Path $PSScriptRoot 'Patch/AndroidPatch.Common.ps1')
$map = Read-InviteMapping $Mapping
$project = Join-Path $InviteRoot 'GameUnity'
$unity = Join-Path $project 'Tools/unity.exe'
$relative = 'Assets/BundleAssets/Configs/Binary/tbfuncparamconfig.bytes'
$target = Join-Path $project $relative
$stage = Join-Path $HOME ".dgame-invite/client/$PackageVersion"
$updateAsset = 'GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset'
$entryPrefab = 'Assets/DGame/Runtime/Setting/Prefabs/GameEntry.prefab'
$playerAsset = 'GameUnity/ProjectSettings/ProjectSettings.asset'
$settings = Read-PatchUnitySettings
$applicationId = "$($settings.ApplicationId)$(if ($Smoke) { $PatchSmokeSuffix })"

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

function ConvertTo-CsString([string] $Text) { '"' + $Text.Replace('\', '/').Replace('"', '\"') + '"' }

function Test-Clean([string] $Path) { @(git -C $InviteRoot status --porcelain -- $Path).Count -eq 0 }

# ---------- 参数与环境 ----------

# pwsh -File 不展开 ~，路径参数统一在这里转成绝对路径。
function Resolve-Argument([string] $Path) { if ($Path.StartsWith('~')) { ConvertTo-PatchPath $Path } else { [IO.Path]::GetFullPath($Path) } }

$signing = @($Keystore, $KeyAlias, $PassFile | Where-Object { $_ }).Count
if ($signing -notin 0, 3) { throw '-Keystore、-KeyAlias、-PassFile 三项同给或都不给' }
if ($AssetBundlesOnly) {
    if (-not $PatchEnvironment) { throw '-AssetBundlesOnly 需要 -PatchEnvironment' }
    if ($Output -or $signing) { throw '-AssetBundlesOnly 不出 APK，不接受 -Output、-Keystore' }
} elseif (-not $Output) { throw '需要 -Output（APK 输出路径）' }
$apk = if ($Output) { Resolve-Argument $Output } else { '' }
$BundleRoot = Resolve-Argument $BundleRoot
if ($signing -eq 3) {
    $Keystore = ConvertTo-PatchPath $Keystore
    $PassFile = ConvertTo-PatchPath $PassFile
    foreach ($file in $Keystore, $PassFile) {
        if (-not $file -or -not (Test-Path -LiteralPath $file -PathType Leaf)) { throw '-Keystore、-PassFile 须为存在的绝对路径（可用 ~/）' }
        if (Test-PatchInside $InviteRoot $file) { throw "签名文件不能放在仓库里：$file" }
    }
    if ((Get-Item -LiteralPath $PassFile).Length -eq 0) { throw '口令文件为空' }
}

$patch = $null
$snapshot = ''
if ($Smoke -and -not $PatchEnvironment) { throw '-Smoke 需要 -PatchEnvironment' }
if ($PatchEnvironment) {
    $patch = Read-PatchEnvironment $(if ($PatchEnvironmentFile) { $PatchEnvironmentFile } else { $PatchEnvironmentDefault }) $PatchEnvironment
    if ($patch.Problems.Count -gt 0) { throw "补丁环境 $PatchEnvironment 未通过检查：$($patch.Problems -join '；')" }
    if ($patch.Development) { throw "补丁环境 $PatchEnvironment 为 development，本脚本只出 Release 包" }
    if ((Get-Content -LiteralPath $patch.PublicKey -Raw).Trim() -ne $settings.PatchPublicKey) { throw "补丁环境 $PatchEnvironment 的验签公钥与 UpdateSettings 的 m_patchPublicKey 不同" }
    if (-not $Smoke -and ($patch.Channel -ne $settings.PatchChannel -or $patch.Environment -ne $settings.PatchEnvironment)) {
        throw "补丁环境 $PatchEnvironment 的渠道与环境标识 $($patch.Channel)/$($patch.Environment) 与 UpdateSettings 的 $($settings.PatchChannel)/$($settings.PatchEnvironment) 不同（冒烟包加 -Smoke）"
    }
    if ($PackageVersion -notmatch $PatchReleasePattern -or $PackageVersion -match $PatchTimeSlotPattern -or $PackageVersion -eq 'builtin') {
        throw "内置版本号 $PackageVersion 须匹配 $PatchReleasePattern，不能是时间段号或 builtin"
    }
    if ($Smoke -and ((Test-PatchInside $PatchFrozenRootDefault $patch.FrozenRoot) -or (Test-PatchInside $patch.FrozenRoot $PatchFrozenRootDefault))) {
        throw "冒烟快照须与正式快照分开：在环境文件里给 $PatchEnvironment 另设 frozenRoot（如 ~/.dgame-patch/frozen-smoke）"
    }
    if (-not $AssetBundlesOnly) {
        $snapshot = Join-Path $patch.FrozenRoot $PackageVersion
        if (Test-Path -LiteralPath $snapshot) { throw "DLL 快照已存在，不覆盖：$snapshot" }
        # 底包规则版本记进快照，补丁预览据此拒绝改规则（B2）。构建前取，取不到不出包。
        $basePlayVersion = Get-PatchPlayVersion
    }
}

$bundle = $null
if ($AssetBundlesOnly) {
    if (-not $patch.Base -or -not (Test-Path -LiteralPath $patch.Base -PathType Container)) { throw "补丁环境 $PatchEnvironment 的 base 为空或不存在：先冻结底包，再把 base 指向它的 YooAsset 版本目录" }
    $baseVersion = Split-Path $patch.Base -Leaf
    if ($PackageVersion -eq $baseVersion) { throw "发布号 $PackageVersion 与底包版本相同" }
    $baseDir = Join-Path $patch.FrozenRoot $baseVersion
    $bundle = [pscustomobject]@{
        BaseVersion = $baseVersion
        Snapshot = $baseDir
        Frozen = Read-PatchDllSnapshot $baseDir $settings $applicationId
        Output = Join-Path $patch.BuildRoot "$PatchPlatform/$($settings.PackageName)/$PackageVersion"
        Origin = Get-PatchOriginPath $patch $PatchEnvironment $PackageVersion
    }
    if (Test-Path -LiteralPath $bundle.Output) { throw "构建输出已存在，发布号不能重用：$($bundle.Output)" }
    if (Test-Path -LiteralPath $bundle.Origin) { throw "来源记录已存在，发布号不能重用：$($bundle.Origin)" }
}

# ---------- 工作区 ----------

if (-not $bundle -and -not (Test-PatchKeylessCommit 'HEAD')) { throw "当前提交不在 $PatchKeylessCommit（登录密钥移出客户端）之后，不能出包" }

if (-not (Test-Clean "GameUnity/$relative")) { throw "$relative 有未提交改动，先处理再构建" }
$written = @(if ($patch -and -not $AssetBundlesOnly) { $updateAsset, "GameUnity/$entryPrefab" }; if (-not $AssetBundlesOnly -and ($signing -or $Smoke)) { $playerAsset })
foreach ($path in $written) { if (-not (Test-Clean $path)) { throw "$path 有未提交改动：构建期要写入并还原它，先处理再构建" } }
# 构建会改写已跟踪的构建副产物（热更与 AOT 补充元数据 bytes、图集排序），BuildPlayer 也可能写 ProjectSettings；构建前干净的，构建后还原为提交内容。
$restore = @('GameUnity/Assets/BundleAssets/DLL', 'GameUnity/Assets/AssetArt/Atlas', $updateAsset, "GameUnity/$entryPrefab", $playerAsset) | Where-Object { Test-Clean $_ }
$before = @(git -C $InviteRoot status --porcelain)
if ($AssetBundlesOnly -and $before.Count -gt 0) { throw '工作区不干净：补丁清单记录的提交须与构建物同源，先提交或处理改动' }
$status = Invoke-Unity @('editor', 'status') 60 | ConvertFrom-Json
if ([IO.Path]::GetFullPath($status.projectPath) -ne [IO.Path]::GetFullPath($project)) { throw "Editor 不是本检出的 GameUnity：$($status.projectPath)" }

# ---------- 配置注入与构建脚本 ----------

Build-InviteTools
New-Item -ItemType Directory -Path @($stage; if ($apk) { Split-Path $apk }) -Force | Out-Null
Export-InviteLuban client (Join-Path $stage 'luban')
$entry = Get-InviteClientEntry $map (Get-InviteEntryAddress $map)
$injected = Join-Path $stage 'tbfuncparamconfig.bytes'
$output = @(& dotnet $InviteDeployDll client-config $injected (Join-Path $stage 'luban') (Split-Path $target) $map.environment $entry (Get-InviteFantasy $map) 2>&1)
$output | ForEach-Object { "$_".Replace($entry, '<入口地址>') }
if ($LASTEXITCODE -ne 0) { throw '客户端功能参数表未通过检查' }
$configSha = Get-PatchFileSha256 $injected

function Find-Config($Source, [string] $Asset) { $Source.Configs | Where-Object { $_.asset -eq $Asset } | Select-Object -First 1 }

# 让 Editor 从资源包里取出一份 TextAsset（功能参数表、热更 DLL），写到仓库外。$Name 是去掉 .bytes 的文件名。
function Export-BundledBytes([string] $BundleFile, [string] $OutFile, [string] $Name) {
    $reader = Join-Path $stage 'read-bundle.cs'
    Set-Content -LiteralPath $reader -Encoding utf8 -Value @"
System.IO.File.WriteAllBytes($(ConvertTo-CsString $OutFile), DGame.ReleaseTools.ReadBundledBytes($(ConvertTo-CsString $BundleFile), $(ConvertTo-CsString $Name)));
"exported"
"@
    Remove-Item -LiteralPath $OutFile -Force -ErrorAction SilentlyContinue
    Invoke-Unity @('script', 'eval', '--file', $reader, '--timeout', '120') 180 | Out-Null
    if (-not (Test-Path -LiteralPath $OutFile -PathType Leaf)) { throw "没有从资源包读出 ${Name}：$(Split-Path $BundleFile -Leaf)" }
}
$configName = [IO.Path]::GetFileNameWithoutExtension($relative)

# 补丁的功能参数表须带底包的全部字段与值，只允许多出新字段（表与读它的热更代码在同一个补丁里，退回底包时一起退）。
if ($bundle) {
    if (-not $bundle.Frozen.cleanBefore) { throw "底包 $($bundle.BaseVersion) 构建时工作区不干净，取不到可信的功能参数表字段结构" }
    $base = Read-PatchSource $patch.Base $bundle.BaseVersion $settings
    if (-not (Find-Config $base $relative)) { throw "底包 $($bundle.BaseVersion) 里没有功能参数表：$($base.Problems -join '；')" }
    $configCode = 'GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig/FuncParamConfig.cs'
    $baseCode = Join-Path $stage 'base-FuncParamConfig.cs'
    $baseTable = Join-Path $stage 'base-tbfuncparamconfig.bytes'
    git -C $InviteRoot show "$($bundle.Frozen.commit):$configCode" > $baseCode
    if ($LASTEXITCODE -ne 0) { throw "取不到底包提交 $($bundle.Frozen.commit) 的 FuncParamConfig.cs" }
    Export-BundledBytes (Join-Path $patch.Base (Find-Config $base $relative).file) $baseTable $configName
    if ((Get-PatchFileSha256 $baseTable) -ne $bundle.Frozen.config.sha256) { throw "底包 $($bundle.BaseVersion) 资源包里的功能参数表与快照记录的摘要不符" }
    $compared = Compare-PatchConfig $baseCode $baseTable (Join-Path $InviteRoot $configCode) $injected
    if ($compared.Problems) { throw "注入后的功能参数表与底包 $($bundle.BaseVersion) 不兼容（补丁只能新增字段，映射、拓扑与已有配置值都要与底包一致）：$($compared.Problems -join '；')" }
    "功能参数表与底包 $($bundle.BaseVersion) 比较：$(Format-PatchConfig $compared)"
}

# 补丁地址、渠道与环境标识按行写进仓库外暂存目录，构建脚本运行时读取，构建结束即删。
$inject = Join-Path $stage 'patch-inject.txt'
$script = Join-Path $stage 'build.cs'
# 构建在 Editor 里写下 BuildReport 摘要和第一条错误，失败时打印。
$resultFile = Join-Path $stage 'build-result.json'
$cs = [Collections.Generic.List[string]]::new()
$cs.Add(@"
// Build-InviteAndroid.ps1 生成：Release Android 整包，隔离输出，不复制到外部地址、不打开目录。
// 补丁地址与签名口令由本脚本在 Editor 里从仓库外文件读取；结束时（含失败）把内存里的设置还原，文件由 PowerShell 脚本 git checkout。
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
AssetDatabase.ImportAsset("$relative", ImportAssetOptions.ForceUpdate);
const string entryPrefab = "$entryPrefab";
string[] updateFields = { "m_resDownloadPath", "m_fallbackResDownloadPath", "m_patchChannel", "m_patchEnvironment" };
var updateBefore = Array.ConvertAll(updateFields, f => new SerializedObject(DGame.Settings.UpdateSettings).FindProperty(f).stringValue);
string appBefore = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
bool keystoreBefore = PlayerSettings.Android.useCustomKeystore;
string keystoreNameBefore = PlayerSettings.Android.keystoreName, keyaliasNameBefore = PlayerSettings.Android.keyaliasName;
void SetUpdate(string[] values)
{
    var update = new SerializedObject(DGame.Settings.UpdateSettings);
    for (int i = 0; i < updateFields.Length; i++) update.FindProperty(updateFields[i]).stringValue = values[i];
    update.ApplyModifiedPropertiesWithoutUndo();
}
string EntryPlayMode()
{
    var root = PrefabUtility.LoadPrefabContents(entryPrefab);
    try
    {
        var mode = new SerializedObject(root.GetComponentInChildren<DGame.ResourceModuleDriver>(true)).FindProperty("playMode");
        return mode.enumNames[mode.enumValueIndex];
    }
    finally { PrefabUtility.UnloadPrefabContents(root); }
}
string result;
try
{
"@)
if ($patch) {
    $cs.Add(@"
    var inject = File.ReadAllLines($(ConvertTo-CsString $inject));
    SetUpdate(inject);
    var root = PrefabUtility.LoadPrefabContents(entryPrefab);
    try
    {
        root.GetComponentInChildren<DGame.ResourceModuleDriver>(true).PlayMode = YooAsset.EPlayMode.HostPlayMode;
        PrefabUtility.SaveAsPrefabAsset(root, entryPrefab);
    }
    finally { PrefabUtility.UnloadPrefabContents(root); }
    AssetDatabase.SaveAssets();
    var update = DGame.Settings.UpdateSettings;
    if (!update.GetResDownloadPath().StartsWith(inject[0] + "/") || !update.GetFallbackResDownloadPath().StartsWith(inject[1] + "/")
        || update.PatchChannel != inject[2] || update.PatchEnvironment != inject[3] || EntryPlayMode() != "HostPlayMode")
        throw new InvalidOperationException("补丁地址或 HostPlayMode 注入后读回不符");
"@)
}
if ($signing) {
    $cs.Add(@"
    string pass = File.ReadAllText($(ConvertTo-CsString $PassFile)).TrimEnd('\r', '\n');
    PlayerSettings.Android.useCustomKeystore = true;
    PlayerSettings.Android.keystoreName = $(ConvertTo-CsString $Keystore);
    PlayerSettings.Android.keyaliasName = $(ConvertTo-CsString $KeyAlias);
    PlayerSettings.Android.keystorePass = pass;
    PlayerSettings.Android.keyaliasPass = pass;
"@)
}
if ($Smoke) { $cs.Add('    PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, ' + (ConvertTo-CsString $applicationId) + ');') }
$cs.Add(@"
    var config = DGame.BuildPipelineConfig.CreateDefault(BuildTarget.Android);
    config.PackageVersion = "$PackageVersion";
    config.AssetBundleOutputRoot = $(ConvertTo-CsString $BundleRoot);
    config.PlayerOutputPath = $(ConvertTo-CsString $apk);
    config.DevelopmentBuild = false;
    config.CopyToBuildAddress = false;
    config.OpenOutputDirectory = false;
    bool ok = DGame.BuildResultFile.Run($(ConvertTo-CsString $resultFile), () =>
    {
        // 与 BuildAll 在同一次调用里执行：单独调菜单会触发脚本重载，CLI 连接中途断开。
        HybridCLR.Commands.PrebuildCommand.GenerateAll();
        return DGame.ReleaseTools.BuildAll(config);
    });
    result = `$"ok={ok} target={config.BuildTarget} dev={config.DevelopmentBuild} version={config.PackageVersion} application={PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android)} playMode={EntryPlayMode()} customKeystore={PlayerSettings.Android.useCustomKeystore}";
}
finally
{
"@)
if ($signing) {
    $cs.Add(@"
    PlayerSettings.Android.keystorePass = "";
    PlayerSettings.Android.keyaliasPass = "";
    PlayerSettings.Android.useCustomKeystore = keystoreBefore;
    PlayerSettings.Android.keystoreName = keystoreNameBefore;
    PlayerSettings.Android.keyaliasName = keyaliasNameBefore;
"@)
}
if ($Smoke) { $cs.Add('    PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, appBefore);') }
if ($patch) { $cs.Add('    SetUpdate(updateBefore);') }
$cs.Add(@"
    AssetDatabase.SaveAssets();
}
result
"@)
$aotNames = ($settings.AotMeta | ForEach-Object { "`"$_`"" }) -join ', '
# 只在 -AssetBundlesOnly 时展开：其余模式 $bundle、$patch 可能为空，严格模式下取属性会抛错。
$bundleScript = if ($bundle) { @"
// Build-InviteAndroid.ps1 -AssetBundlesOnly 生成：同一底包的补丁 AB。AOT 元数据从底包快照写回 HybridCLR 裁剪目录（不跑 Generate/All），
// 只打 AB：不出 Player、不复制到内置或外部目录、不打开目录。
using System.IO;
using UnityEditor;
string strip = HybridCLR.SettingsUtil.GetAssembliesPostIl2CppStripDir(BuildTarget.Android);
Directory.CreateDirectory(strip);
foreach (var name in new[] { $aotNames })
    File.Copy(Path.Combine($(ConvertTo-CsString (Join-Path "$($bundle.Snapshot)" 'dll')), name + "$($settings.BytesExtension)"), Path.Combine(strip, name), true);
// 快照来自 Release 底包；ExecuteBuild 按这个标记核对补充元数据与 Player 同类型。
File.WriteAllText(Path.Combine(strip, "dgame-build-type.txt"), "release");
AssetDatabase.ImportAsset("$relative", ImportAssetOptions.ForceUpdate);
var config = DGame.BuildPipelineConfig.CreateDefault(BuildTarget.Android);
config.DevelopmentBuild = false;
config.PackageVersion = "$PackageVersion";
config.AssetBundleOutputRoot = $(ConvertTo-CsString "$($patch.BuildRoot)");
config.CopyToBuildAddress = false;
config.BuildinFileCopyOption = YooAsset.Editor.EBuildinFileCopyOption.None;
config.OpenOutputDirectory = false;
bool ok = DGame.BuildResultFile.Run($(ConvertTo-CsString $resultFile), () => DGame.ReleaseTools.BuildAssetBundles(config));
`$"ok={ok} target={config.BuildTarget} dev={config.DevelopmentBuild} version={config.PackageVersion}"
"@ }
Set-Content -LiteralPath $script -Encoding utf8 -Value $(if ($bundle) { $bundleScript } else { $cs -join "`n" })

$mode = if ($bundle) {
    "只打 AB，补丁环境 $PatchEnvironment（渠道 $($patch.Channel)），宿主 $applicationId，发布号 $PackageVersion，输出 $($bundle.Output)；AOT 取自底包 $($bundle.BaseVersion) 的快照 $($bundle.Snapshot)"
} else {
    @(
        if ($patch) { "Host 模式，补丁环境 $PatchEnvironment（渠道 $($patch.Channel)，环境 $($patch.Environment)，地址 <主地址>、<备地址>）" } else { 'Offline 模式，占位补丁地址' }
        if ($signing) { "自定义签名（别名 $KeyAlias）" } else { 'Unity 调试签名' }
        "$(if ($Smoke) { '冒烟包' })应用 ID $applicationId"
        "内置版本 $PackageVersion"
    ) -join '；'
}
"构建参数：$mode；功能参数表 sha256 $($configSha.Substring(0, 16))"
if ($snapshot) { "DLL 快照：$snapshot" }

if ($Preview) {
    Invoke-Unity @('script', 'eval', '--file', $script, '--dry-run', 'true', '--timeout', '120') 180 | Out-Null
    "编译预检：生成的构建脚本 $script 编译通过"
    '预览结束：未切平台、未写工程、未构建'
    exit 0
}

# 甲版构建后、还原副产物前：DLL bytes（含 BuildPlayer 之前那次裁剪的 AOT 元数据）原样存到仓库外，补丁 AB 用它固定 AOT 字节。
function Save-DllSnapshot {
    $dir = Join-Path $snapshot 'dll'
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $dlls = @(Get-ChildItem -LiteralPath (Join-Path $project $settings.BytesFolder) -File | Where-Object { $_.Name.EndsWith($settings.BytesExtension) } | Sort-Object Name | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $dir
        [ordered]@{ file = $_.Name; length = $_.Length; sha256 = Get-PatchFileSha256 $_.FullName }
    })
    $missing = @($settings.AotMeta | Where-Object { "$_$($settings.BytesExtension)" -notin $dlls.file })
    if ($missing) { throw "DLL 快照缺 AOT 元数据：$($missing -join '、')" }
    # BuildPlayer 刚写完的裁剪目录就是 APK 里的那一份；补丁预览拿它核对热更代码用到的方法，不再依赖本工程的 Library。
    $stripped = @(Save-PatchStripped (Join-Path $project 'Library/HybridCLR/AssembliesPostIl2CppStrip/Android') $snapshot)
    [ordered]@{
        packageVersion = $PackageVersion
        commit = "$(git -C $InviteRoot rev-parse HEAD)"
        cleanBefore = $before.Count -eq 0
        environment = $PatchEnvironment
        channel = $patch.Channel
        applicationId = $applicationId
        development = $false
        config = [ordered]@{ asset = $relative; sha256 = $configSha }
        playVersion = $basePlayVersion
        aotMeta = @($settings.AotMeta)
        dlls = $dlls
        stripped = $stripped
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $snapshot 'snapshot.json') -Encoding utf8NoBOM
    "DLL 快照 $snapshot：$($dlls.Count) 份 bytes（AOT 元数据 $($settings.AotMeta.Count) 份），裁剪后的程序集 $($stripped.Count) 份，sha256 见 snapshot.json"
}

# ---------- 构建与还原 ----------

$started = [DateTime]::UtcNow
$problems = [Collections.Generic.List[string]]::new()
try {
    if ($patch -and -not $bundle) { [IO.File]::WriteAllLines($inject, [string[]] @($patch.Main, $patch.Fallback, $patch.Channel, $patch.Environment)) }
    Copy-Item -LiteralPath $injected -Destination $target -Force
    Switch-Target Android
    Remove-Item -LiteralPath $resultFile -Force -ErrorAction SilentlyContinue
    try {
        $result = Invoke-Unity @('script', 'eval', '--file', $script, '--timeout', '5400') 5500
        "构建：$result"
        if ($result -notmatch 'ok=True') { throw "$(if ($bundle) { 'BuildAssetBundles' } else { 'BuildAll' }) 未成功" }
    } catch {
        Format-PatchBuildResult $resultFile @(if ($patch) { $patch.Main, $patch.Fallback })
        throw
    }
    if ($bundle) {
        # 还原前：收进 AB 的 AOT 元数据 bytes 必须就是底包快照。
        foreach ($name in $settings.AotMeta) {
            $file = "$name$($settings.BytesExtension)"
            $expected = @($bundle.Frozen.dlls | Where-Object { $_.file -eq $file })[0].sha256
            if ((Get-PatchFileSha256 (Join-Path $project "$($settings.BytesFolder)/$file")) -ne $expected) { $problems.Add("收进 AB 的 AOT 元数据与底包快照不同：$name") }
        }
    } else {
        if ($patch -and $result -notmatch 'playMode=HostPlayMode') { throw 'GameEntry 构建时不是 HostPlayMode' }
        if ($signing -and $result -notmatch 'customKeystore=True') { throw '构建时没有用自定义签名' }
        if ($result -notmatch "application=$([regex]::Escape($applicationId)) ") { throw "构建时应用 ID 不是 $applicationId" }
        $keys = Test-PatchPackageKeys $apk
        "包内密钥检查：$($keys.Line)"
        if (-not $keys.Ok) { throw '包内密钥检查未通过，这个安装包不能发出去' }
        if ($snapshot) { Save-DllSnapshot }
    }
} finally {
    Remove-Item -LiteralPath $inject -Force -ErrorAction SilentlyContinue
    # 先切回 StandaloneWindows64 再还原：切平台会再改写图集排序。
    try { Switch-Target StandaloneWindows64 }
    finally {
        git -C $InviteRoot checkout -- "GameUnity/$relative" @($restore)
        Invoke-Unity @('script', 'eval', '--code', 'UnityEditor.AssetDatabase.Refresh(); "restored"') 300 | Out-Null
        "已还原为提交内容：功能参数表、$($restore -join '、')"
    }
}

$changed = @(git -C $InviteRoot status --porcelain | Where-Object { $before -notcontains $_ })
if ($changed) { throw "构建后工作区有新改动：$(($changed | ForEach-Object { $_.Substring(3) }) -join '、')" }
$minutes = [int]([DateTime]::UtcNow - $started).TotalMinutes
if (-not $bundle) {
    "APK $apk：$((Get-Item -LiteralPath $apk).Length) 字节，sha256 $(Get-PatchFileSha256 $apk)，用时 $minutes 分钟"
    if ($snapshot) { "底包目录 $(Join-Path $BundleRoot "Android/$($settings.PackageName)/$PackageVersion")（填进环境文件的 base）" }
    exit 0
}

# ---------- 补丁 AB 核对与来源记录 ----------

function Get-AotDigest($Source) { Get-PatchSha256 (Get-PatchUtf8 ((@($Source.Aot) | ForEach-Object { "$($_.name) $($_.sha256)" }) -join "`n")) }

$built = Read-PatchSource $bundle.Output $PackageVersion $settings
$problems.AddRange([string[]] @($built.Problems))
if (@($built.Hot).Count -ne @($settings.HotUpdate).Count -or @($built.Aot).Count -ne @($settings.AotMeta).Count) {
    $problems.Add("DLL rawfile 应为热更 $(@($settings.HotUpdate).Count) 份、AOT $(@($settings.AotMeta).Count) 份，实际 $(@($built.Hot).Count)、$(@($built.Aot).Count)")
}
$problems.AddRange([string[]] @($base.Problems | ForEach-Object { "底包：$_" }))
foreach ($aot in $built.Aot) {
    $same = @($base.Aot | Where-Object { $_.name -eq $aot.name -and $_.sha256 -eq $aot.sha256 })
    if (-not $same) { $problems.Add("AOT 元数据与底包不同：$($aot.name)") }
}
$builtConfig = Find-Config $built $relative
$configLine = '功能参数表未通过比较'
if (-not $builtConfig) { $problems.Add('缺件：资源包里没有功能参数表') }
else {
    # 打进资源包的必须就是构建前按字段比较过的那一份；摘要相同，那次比较的结果就适用。
    $builtTable = Join-Path $stage 'built-tbfuncparamconfig.bytes'
    try {
        Wait-EditorIdle
        Export-BundledBytes (Join-Path $bundle.Output $builtConfig.file) $builtTable $configName
        if ((Get-PatchFileSha256 $builtTable) -ne $configSha) { $problems.Add('资源包里的功能参数表不是本次注入的那一份') }
        else { $configLine = "功能参数表：$(Format-PatchConfig $compared)" }
    } catch { $problems.Add("没能核对资源包里的功能参数表：$($_.Exception.Message)") }  # 构建输出已经留下，来源记录要写明未通过。
}
# 预览要核对热更代码用到的方法，那时不连 Editor，这里先把 DLL 取出来。
try {
    Wait-EditorIdle
    Save-PatchHotDlls $bundle.Output $built.Hot { param($Bundle, $File, $Name) Export-BundledBytes $Bundle $File $Name }
} catch { $problems.Add("没能从资源包取出热更 DLL：$($_.Exception.Message)") }
$otherConfigs = @($built.Configs | Where-Object { $_.asset -ne $relative } | Where-Object { $b = Find-Config $base $_.asset; -not $b -or $b.sha256 -ne $_.sha256 })

Write-PatchOrigin $bundle.Origin $PackageVersion "$(git -C $InviteRoot rev-parse HEAD)" $bundle.Output $InviteRoot $problems ([ordered]@{
    '时间' = "$([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'))，用时 $minutes 分钟；构建前后工作区干净"
    '补丁环境' = "$PatchEnvironment（渠道 $($patch.Channel)，环境 $($patch.Environment)）"
    '底包' = "$($bundle.BaseVersion)：$($patch.Base)"
    '底包快照' = "$($bundle.Snapshot)（底包提交 $($bundle.Frozen.commit)）"
    '内测配置' = "映射 $(Split-Path $Mapping -Leaf)，拓扑 $(Split-Path (Get-InviteFantasy $map) -Leaf)；功能参数表 sha256 $configSha（底包 $($bundle.Frozen.config.sha256)）"
    'DLL rawfile' = "热更 $(@($built.Hot).Count)、AOT $(@($built.Aot).Count)；AOT 摘要 $(Get-AotDigest $built)，底包 $(Get-AotDigest $base)"
    '配置包' = "$configLine；其余与底包不同的配置包 $($otherConfigs.Count) 个$(if ($otherConfigs) { '：' + (($otherConfigs | ForEach-Object { Split-Path $_.asset -Leaf }) -join '、') })"
})
"来源记录      $($bundle.Origin)"
if ($problems.Count -gt 0) { exit 1 }
"下一步        pwsh.exe -NoProfile -File Tools/BuildTools/Publish-AndroidPatch.ps1 -Action Preview -Environment $PatchEnvironment -Release $PackageVersion"
