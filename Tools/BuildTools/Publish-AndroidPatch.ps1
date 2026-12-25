param(
    [Parameter(Mandatory)] [ValidateSet('Preview', 'Upload', 'Verify', 'Switch', 'Status', 'Withdraw', 'NewKey')] [string] $Action,
    # 发布环境别名（见 Patch/patch-environments.sample.json），NewKey 不需要。
    [string] $Environment = '',
    # 发布号（候选号），同时是 YooAsset PackageVersion；Withdraw 时为要回到的已保留版本或 builtin。
    [string] $Release = '',
    # YooAsset 版本输出目录；省略时取 <buildRoot>/Android/<包名>/<发布号>。
    [string] $Source = '',
    # Switch、Withdraw 要写的入口代次，必须是当前代次 +1。
    [long] $Generation = 0,
    # 只给 qa-fault 演练环境：在清单里标记受控故障样例。
    [string] $Fault = '',
    [string] $EnvironmentFile = '',
    [string] $KeyFile = '',
    # 只给本机模拟 COS 端点（store.endpoint）的测试用一次性假密钥；真实桶的密钥只从 ~/.dgame-cos/cos.env 读取。
    [string] $CosEnvFile = '',
    # Preview、Upload：候选 PlayVersion 默认须与底包快照（环境的 <frozenRoot>/<底包版本>/snapshot.json）记下的相同，B2 不改规则；
    # B3 改规则时显式放行。
    [switch] $AllowRuleChange,
    # Preview、Upload：底包裁剪后的程序集目录，用来核对热更代码用到的方法底包里都有。底包快照存了就不用给；b3-a1 没存，也可以用环境变量 DGAME_PATCH_STRIPPED。
    [string] $Stripped = ''
)

# Android 整版补丁的签名发布清单（#295）。各步分开执行，每步先说明目标与影响：
#   Preview  只读：核对构建来源记录（Build-InviteAndroid 写的 build-origin.txt 须核对通过、提交一致）与构建物（AOT 元数据、PlayVersion 与底包相同，热更代码用到的引擎和框架方法底包里都有），组装清单，列出地址、构建参数与后续步骤；不上传、不切入口、不用私钥。
#   Upload   把版本文件写入发布目录的 releases/<发布号>/（不可覆盖，同号异物拒绝），签名清单最后写；不动入口。
#   Verify   从发布目录（COS 经主地址的公开 HTTPS）回读清单与每个文件：清单由客户端同一份 PatchProtocol.cs 判定，
#            发布端再核对长度、摘要与缓存策略；通过后写 <stageRoot>/<别名>/<发布号>/verify.json。
#   Switch   入口代次 +1 指向已核验的版本：30 分钟内 Verify 过同一清单时只重读入口和清单，否则整版重新核验；
#            入口在操作期间变化即放弃。超时或回读未确认时先 Status，不重放。
#   Status   读入口并交 PatchProtocol 判定，核对它指向的清单。
#   Withdraw 入口代次 +1 指回已保留的完整版本或 builtin（APK 内置基线），旧文件全部保留。
#   NewKey   生成签名密钥：私钥写仓库外（默认 ~/.dgame-keystore），公钥写 Patch/patch-signing.public.xml；已有则拒绝。
# store.kind：local 为本机隔离目录；cos 为 COS 桶，写入用 ~/.dgame-cos/cos.env 的密钥签名，密钥不打印、不落盘。
# 退出码：0 成功；1 阻止或失败；3 状态未知（先 Status）。
. (Join-Path $PSScriptRoot 'Patch/AndroidPatch.Common.ps1')
if (-not $EnvironmentFile) { $EnvironmentFile = $PatchEnvironmentDefault }
if (-not $KeyFile) { $KeyFile = $PatchPrivateKeyDefault }

if ($Action -eq 'NewKey') {
    $private = ConvertTo-PatchPath $KeyFile
    if (Test-Path -LiteralPath $private) { throw "私钥已存在，不覆盖：$private" }
    if (Test-Path -LiteralPath $PatchPublicKeyDefault) { throw "公钥已存在，不覆盖：$PatchPublicKeyDefault（换钥须同时换安装包）" }
    New-Item -ItemType Directory -Path (Split-Path $private) -Force | Out-Null
    $rsa = [Security.Cryptography.RSA]::Create(3072)
    Set-Content -LiteralPath $private -Value $rsa.ExportPkcs8PrivateKeyPem() -NoNewline -Encoding utf8NoBOM
    Set-Content -LiteralPath $PatchPublicKeyDefault -Value $rsa.ToXmlString($false) -NoNewline -Encoding utf8NoBOM
    "签名密钥 $(Get-PatchKeyId $rsa)（$PatchAlgorithm，3072 位）：私钥已写入仓库外，公钥 Tools/BuildTools/Patch/patch-signing.public.xml"
    exit 0
}

if (-not $Environment) { throw "-Action $Action 需要 -Environment" }
$settings = Read-PatchUnitySettings
$target = Read-PatchEnvironment $EnvironmentFile $Environment
$store = Get-PatchStore $target $CosEnvFile
$storeLabel = if ($store.Kind -eq 'local') { "本机目录 $($store.Root)" } elseif ($store.Mock) { 'COS 本机模拟端点' } else { "COS 桶 $($store.Bucket)（$($store.Region)）" }
"环境别名      $Environment（渠道 $($target.Channel)，环境 $($target.Environment)，平台 $PatchPlatform）"
"发布目录      $storeLabel"

function Write-Problems($Problems) { foreach ($p in $Problems) { "  BLOCK $p" } }

function Get-StagePath([string] $Name) { Join-Path $target.StageRoot "$Environment/$Release/$Name" }

# Preview 与 Upload 共用。故障演练的样例是故意改坏的，没有通过核对的来源记录；普通环境带 -Fault 由 New-PatchPlan 拒绝。
function Get-PublishPlan {
    $plan = New-PatchPlan $target $settings $Release $Source $Fault -AllowRuleChange:$AllowRuleChange
    if (-not $Fault) {
        $origin = Test-PatchOrigin (Get-PatchOriginPath $target $Environment $Release) $Release $plan.Payload.commit $plan.Source
        if ($origin) { $plan.Problems.Add($origin) }
        $script:aot = Test-PatchAot $plan $Stripped
        $plan.Problems.AddRange([string[]] @($script:aot.Problems))
    }
    $plan
}

function Get-CurrentText {
    try {
        $current = Read-PatchCurrentEntry $target $store $settings
        if ($current.Exists) { "代次 $($current.Generation)，$($current.Entry.action) → $($current.Entry.release)" } else { '未投放（代次 0）' }
    } catch { "无法读取（$($_.Exception.Message)）" }
}

# 预览用：玩家从当前入口的版本更新要下多少，最大的几个是什么；上一版在另一个工程打的，图集和角色图没改摘要也会变，单独提醒。只提示，不阻止。
function Write-Download($Plan) {
    $have = @(if ($target.Base -and (Test-Path -LiteralPath $target.Base)) { Get-ChildItem -LiteralPath $target.Base -File -Name })
    $from = '安装包'
    try {
        $current = Read-PatchCurrentEntry $target $store $settings
        if ($current.Exists -and $current.Entry.release -ne 'builtin') {
            $from = $current.Entry.release
            $manifest = Read-PatchObject $store "$((Get-PatchLayout $target $settings '').Prefix)/$($current.Entry.manifest)"
            $have += @((Read-PatchPayload $manifest.Bytes (New-PatchScope $target $settings) 'Manifest').files.path)
        }
    } catch { "更新下载      算不出：$($_.Exception.Message)"; return }
    $download = @(Get-PatchDownload $Plan.Payload.files $have)
    $size = { param($Files) '{0:N1} MB' -f ((@($Files) | ForEach-Object { [long] $_.length } | Measure-Object -Sum).Sum / 1MB) }
    "更新下载      从 $from 更新要下 $($download.Count) 个资源包，$(& $size $download)$(if ($download) { '；最大的：' })"
    $download | Select-Object -First 10 | ForEach-Object { "  $(& $size $_)  $($_.path -replace '_[0-9a-f]{32}(?=\.)')" }
    $last = Read-PatchOrigin (Get-PatchOriginPath $target $Environment $from)
    $mine = Read-PatchOrigin (Get-PatchOriginPath $target $Environment $Release)
    if ($last -and $last['打包工程'] -and $mine -and $mine['打包工程'] -and $last['打包工程'] -ne $mine['打包工程']) {
        "  WARN 换了打包工程：$from 在 $($last['打包工程'])，本次在 $($mine['打包工程'])；素材没改的图集和角色包也会重新下载"
    }
}

switch ($Action) {
    'Preview' {
        if (-not $Release) { throw '-Action Preview 需要 -Release' }
        $plan = Get-PublishPlan
        $p = $plan.Payload
        $layout = $plan.Layout
        '== 补丁发布预览（只读：不上传、不切入口、不用私钥）'
        "源提交        $($p.commit.Substring(0, 10))"
        "发布号        $Release（YooAsset $($settings.PackageName) 版本同名）"
        "构建物        $($plan.Source)"
        "请求根        <主地址>/$($settings.ProjectName)/$PatchPlatform、<备地址>/$($settings.ProjectName)/$PatchPlatform（UpdateSettings 固定根，不随构建参数变化）"
        "入口          $(Format-PatchUrl $layout.EntryKey)（no-cache，可替换）"
        "版本目录      $(Format-PatchUrl $layout.ReleaseKey)/（不可覆盖，长缓存）"
        "请求文件      $($layout.RequestFiles -join '、')、release.json"
        "宿主          客户端 $(if ($p.host.client.applicationId) { $p.host.client.applicationId } else { '<底包未冻结>' }) $($p.host.client.bundleVersion)($($p.host.client.versionCode))，Development=$($p.host.client.development)；服务端实现 $($p.host.server.implementation.Substring(0, 10))"
        "协议          Outer $($p.protocol.outer.Substring(0, 10))，Inner $($p.protocol.inner.Substring(0, 10))"
        "规则          $($p.rules.playVersion)（$(if ($AllowRuleChange) { '-AllowRuleChange：不与底包比对' } elseif ($target.Base) { "与底包快照 $(Split-Path $target.Base -Leaf) 比对" } else { '底包未冻结' })）"
        "配置          源表 $($p.config.source.Substring(0, 10))，客户端 Binary $($p.config.clientBinary.Substring(0, 10))（$(@($p.config.files).Count) 张表），服务端 Binary $($p.config.serverBinary.Substring(0, 10))"
        "DLL           热更 $(@($p.dlls.hotUpdate).Count)：$((@($p.dlls.hotUpdate) | ForEach-Object { $_.name }) -join ' → ')"
        "              AOT $(@($p.dlls.aotMeta).Count)：$((@($p.dlls.aotMeta) | ForEach-Object { $_.name }) -join '、')；摘要 $($p.host.client.aotDigest.Substring(0, 16))（$(if ($target.Base) { '与底包比对' } else { '底包未冻结' })）"
        if (-not $Fault) { "底包方法      $($script:aot.Line)" }
        "资源          $($p.yooasset.bundles) 个包，$($p.yooasset.bundleBytes) 字节，加密 $($p.yooasset.encryption)；上传 $(@($p.files).Count) 个文件 + release.json"
        if ($p.drill) { "故障演练      $($p.drill.fault)（仅 $($target.Channel) 渠道）" }
        "当前入口      $(Get-CurrentText)"
        Write-Download $plan
        '构建参数      当前 B Editor：DGame.ReleaseTools.BuildAssetBundles(BuildPipelineConfig)，经项目 CLI 在本线 Editor 执行，不另开 Editor'
        "  BuildTarget=Android  DevelopmentBuild=$($target.Development)（与底包一致）  PackageName=$($settings.PackageName)  PackageVersion=$Release"
        "  AssetBundleOutputRoot=$($target.BuildRoot)  CopyToBuildAddress=False  BuildinFileCopyOption=None  OpenOutputDirectory=False"
        "  输出 $($plan.BuildOutput)；发布目录与它分开，构建清理不波及已发布文件"
        '下一步与影响'
        "  1 Upload    写 $($layout.ReleaseKey)/ 下 $(@($p.files).Count + 1) 个文件（已存在且相同则跳过，不同则整批拒绝），不动入口"
        "  2 Verify    回读清单签名与每个文件"
        "  3 Switch    -Generation <当前+1>：入口指向 $Release，入口在操作期间变化即放弃"
        "  撤回        Withdraw -Release <已保留版本|builtin> -Generation <当前+1>，旧文件与云端存档保留"
        if ($plan.Problems.Count -gt 0) { '结论          阻止上传'; Write-Problems $plan.Problems; exit 1 }
        New-Item -ItemType Directory -Path (Split-Path (Get-StagePath 'x')) -Force | Out-Null
        [IO.File]::WriteAllBytes((Get-StagePath 'release.payload.json'), $plan.PayloadBytes)
        Set-Content -LiteralPath (Get-StagePath 'build-ab.cs') -Encoding utf8NoBOM -Value @"
// Publish-AndroidPatch.ps1 预览生成（$Environment $Release）：只打 AB，不出 Player、不复制到外部地址、不打开目录。
// 先像 Build-InviteAndroid.ps1 那样把活动平台切到 Android，再用项目 CLI script eval 在本线 Editor 执行。
using UnityEditor;
var config = DGame.BuildPipelineConfig.CreateDefault(BuildTarget.Android);
config.DevelopmentBuild = $(if ($target.Development) { 'true' } else { 'false' });
config.PackageVersion = "$Release";
config.AssetBundleOutputRoot = "$($target.BuildRoot.Replace('\', '/'))";
config.CopyToBuildAddress = false;
config.BuildinFileCopyOption = YooAsset.Editor.EBuildinFileCopyOption.None;
config.OpenOutputDirectory = false;
bool ok = DGame.ReleaseTools.BuildAssetBundles(config);
`$"ok={ok} target={config.BuildTarget} dev={config.DevelopmentBuild} version={config.PackageVersion}"
"@
        "预览产物      清单载荷与构建脚本已写入 $(Split-Path (Get-StagePath 'x'))"
        '结论          可以上传'
    }
    'Upload' {
        if (-not $Release) { throw '-Action Upload 需要 -Release' }
        $plan = Get-PublishPlan
        if ($plan.Problems.Count -gt 0) { '结论          阻止上传'; Write-Problems $plan.Problems; exit 1 }
        $staged = Get-StagePath 'release.payload.json'
        if (-not (Test-Path -LiteralPath $staged)) { '结论          阻止上传：先 -Action Preview'; exit 1 }
        if ((Get-PatchFileSha256 $staged) -ne (Get-PatchSha256 $plan.PayloadBytes)) { '结论          阻止上传：构建物或提交在预览后变了，重新 Preview'; exit 1 }
        "目标          $($plan.Layout.ReleaseKey)/（$(@($plan.Payload.files).Count + 1) 个文件，release.json 最后写）；入口不变"
        try { $result = Invoke-PatchUpload $plan $store $KeyFile } catch { "结论          上传失败：$($_.Exception.Message)"; exit 1 }
        "结论          已上传：新写 $($result.Written)，已存在且相同 $($result.Same)；下一步 -Action Verify"
    }
    'Verify' {
        if (-not $Release) { throw '-Action Verify 需要 -Release' }
        $layout = Get-PatchLayout $target $settings $Release
        "读取地址      $(if ($store.Kind -eq 'local') { '本机目录' } elseif ($store.Mock) { '本机模拟端点' } else { '<主地址>（公开 HTTPS 匿名读，不跟随重定向）' })"
        "模拟请求      $(($layout.RequestFiles + 'release.json' | ForEach-Object { Format-PatchUrl "$($layout.ReleaseKey)/$_" }) -join '、')"
        "备用地址      同一组键：$(Format-PatchUrl $layout.ReleaseKey '<备地址>')/…"
        $verify = Invoke-PatchVerify $target $store $settings $Release
        if (-not $verify.Ok) { '结论          核验失败'; Write-Problems $verify.Problems; exit 1 }
        "核验记录      $($verify.Record)（$([int] ($PatchVerifyReuseSeconds / 60)) 分钟内 Switch 复用）"
        "结论          通过：清单经 PatchProtocol 验签、归属与宿主，$($verify.Files) 个文件的长度、摘要$(if ($store.Kind -eq 'cos') { '、immutable 长缓存' })一致（清单 sha256 $($verify.ManifestSha.Substring(0, 16))）"
    }
    { $_ -in 'Switch', 'Withdraw' } {
        if (-not $Release -or $Generation -le 0) { throw "-Action $Action 需要 -Release 与 -Generation" }
        $kind = if ($Action -eq 'Switch') { 'publish' } else { 'withdraw' }
        "当前入口      $(Get-CurrentText)"
        "目标          入口代次 $Generation → $Release（$kind）"
        $readFrom = $PatchReadKeys.Count
        try { $entry = Invoke-PatchSwitch $target $store $settings $Release $Generation $KeyFile $kind }
        catch {
            $message = $_.Exception.Message
            "结论          未完成：$message"
            exit ([int] $(if ($message.StartsWith('状态未知')) { 3 } else { 1 }))
        }
        if ($entry.VerifyNote) { "核验          $($entry.VerifyNote)" }
        $reads = @($PatchReadKeys | Select-Object -Skip $readFrom)
        $entryReads = @($reads | Where-Object { $_.EndsWith('/entry.json') }).Count
        $manifestReads = @($reads | Where-Object { $_.EndsWith('/release.json') }).Count
        "读取对象      $($reads.Count) 个（入口 $entryReads、清单 $manifestReads、版本文件 $($reads.Count - $entryReads - $manifestReads)）"
        "结论          已切换：代次 $($entry.generation)，$($entry.action) → $($entry.release)，已撤回 [$($entry.withdrawn -join ', ')]"
    }
    'Status' {
        try { $current = Read-PatchCurrentEntry $target $store $settings } catch { "结论          入口验收失败：$($_.Exception.Message)"; exit 1 }
        if (-not $current.Exists) { '结论          未投放（入口不存在）'; exit 0 }
        $e = $current.Entry
        "入口          代次 $($e.generation)，$($e.action) → $($e.release)，已撤回 [$($e.withdrawn -join ', ')]，上一代 $(if ($e.previous) { "$($e.previous.generation) → $($e.previous.release)" } else { '无' })"
        "缓存策略      入口 $(if ($store.Kind -eq 'cos') { $current.CacheControl } else { '无（本机目录）' })"
        if ($e.release -eq 'builtin') { '结论          入口指向 APK 内置基线'; exit 0 }
        $manifest = Read-PatchObject $store "$((Get-PatchLayout $target $settings '').Prefix)/$($e.manifest)"
        if (-not $manifest) { '结论          入口指向的清单缺失'; exit 1 }
        $scope = New-PatchScope $target $settings
        try { Invoke-PatchProtocol { [DGame.Patch.PatchProtocol]::ReadRelease($manifest.Bytes, $scope, $e.Protocol) } | Out-Null }
        catch { "结论          入口指向的清单核验失败：$($_.Exception.Message)"; exit 1 }
        $payload = Read-PatchPayload $manifest.Bytes $scope 'Manifest'
        "结论          入口与清单一致：$($payload.release)，规则 $($payload.rules.playVersion)，提交 $($payload.commit.Substring(0, 10))"
    }
}
exit 0
