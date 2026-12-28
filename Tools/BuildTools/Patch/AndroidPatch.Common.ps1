# Publish-AndroidPatch.ps1 与 Test-AndroidPatch.ps1 点源共用：读发布环境、核对 YooAsset 构建物、组装与签名清单、
# 发布目录读写（本机目录或 COS 桶：写走签名请求，读走主地址的公开 HTTPS）、入口切换与撤回、客户端侧入口验收。
# 签名 RSA-SHA256（PKCS#1 v1.5，3072 位）：Unity 的 Mono 类库没有实现 ECDsa（Editor 实测 NotImplementedException，
# IL2CPP 用同一套类库），RSACryptoServiceProvider 可用。公钥用 RSA XML（Modulus/Exponent），AOT 可直接 FromXmlString。
# 输出不打印补丁地址、私钥、COS 密钥与口令；地址只写环境别名和 <主地址>/<备地址>。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$PSStyle.OutputRendering = 'PlainText'

$PatchRepo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$PatchPublicKeyDefault = Join-Path $PSScriptRoot 'patch-signing.public.xml'
$PatchPrivateKeyDefault = Join-Path $HOME '.dgame-keystore/dgame-patch-signing.pem'
$PatchEnvironmentDefault = Join-Path $HOME '.dgame-patch/environments.json'
# 底包快照根的默认值（环境字段 frozenRoot）：Build-InviteAndroid 把底包 DLL 与 snapshot.json 写到 <根>/<底包版本>/。冒烟底包另用一个根。
$PatchFrozenRootDefault = Join-Path $HOME '.dgame-patch/frozen'
$PatchSmokeSuffix = '.smoke'
# COS 上传密钥只在这个仓库外文件里（键见 $PatchCosKeys），值只由本脚本读进内存。
$PatchCosEnvDefault = Join-Path $HOME '.dgame-cos/cos.env'
$PatchCosKeys = @('COS_SECRET_ID', 'COS_SECRET_KEY')
# 版本目录对象（含 release.json）长缓存且不可覆盖；入口每次回源。
$PatchImmutableCache = 'public, max-age=31536000, immutable'
$PatchEntryCache = 'no-cache'
$PatchInviteDeploy = Join-Path $PatchRepo 'GameServer/Tools/InviteDeploy/bin/Release/net10.0/InviteDeploy.dll'
$PatchMarker = 'dgame-patch-store.marker'
$PatchAlgorithm = 'RSA-SHA256-PKCS1'
$PatchFormat = 'dgame-signed/1'
$PatchPlatform = 'Android'
# YooAsset 报告里的 BuildTarget 枚举值：Android。
$PatchAndroidTarget = 13
# 版本目录里只用于核对、不对外发布的文件。
$PatchLocalOnly = @('buildlogtep.json', 'link.xml')
$PatchExecutableExtensions = @('.dll', '.so', '.exe', '.dex', '.apk', '.aab', '.jar', '.aar', '.pdb', '.mdb')
# 发布号：小写字母数字、点、连字符；不接受 UpdateSettings 自动时间段号（同一 10 分钟内重建会撞号）。
$PatchReleasePattern = '^[a-z0-9][a-z0-9.-]{1,63}$'
$PatchTimeSlotPattern = '^\d{4}-\d{2}-\d{2}-\d+(-dev)?$'
# 入口与清单的判定用客户端同一份协议源码（#449），发布端编译后调用。
$PatchProtocolSource = Join-Path $PatchRepo 'GameUnity/Assets/DGame/Runtime/Module/PatchModule/PatchProtocol.cs'
# Verify 通过的记录在这个时效内，Switch 只重读入口和清单（#449）。
$PatchVerifyReuseSeconds = 1800
# 本进程读过的发布对象键，Switch 据此报读取对象数。
$PatchReadKeys = [Collections.Generic.List[string]]::new()

function ConvertTo-PatchPath([string] $Path) {
    if (-not $Path) { return '' }
    if ($Path -eq '~' -or $Path.StartsWith('~/') -or $Path.StartsWith('~\')) { $Path = Join-Path $HOME $Path.Substring(1).TrimStart('/', '\') }
    if (-not [IO.Path]::IsPathRooted($Path)) { return '' }
    [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
}

function Test-PatchInside([string] $Parent, [string] $Child) {
    $p = [IO.Path]::GetFullPath($Parent).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $c = [IO.Path]::GetFullPath($Child).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $c.StartsWith($p, [StringComparison]::OrdinalIgnoreCase)
}

function Get-PatchSha256([byte[]] $Bytes) { [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant() }
function Get-PatchFileSha256([string] $Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
# 返回字节数组的函数都用逗号包一层，否则 PowerShell 会把数组拆开（空数组变成 $null，其余变成 object[]）。
function Get-PatchUtf8([string] $Text) { , [Text.UTF8Encoding]::new($false).GetBytes($Text) }

# YooAsset 的 .hash 是清单 .bytes 的 CRC32，按小端字节写成十六进制。
function Get-PatchCrc32([byte[]] $Bytes) {
    if (-not (Get-Variable PatchCrcTable -Scope Script -ErrorAction SilentlyContinue)) {
        $table = [uint32[]]::new(256)
        for ($n = 0; $n -lt 256; $n++) {
            $c = [uint32] $n
            for ($k = 0; $k -lt 8; $k++) { $c = if ($c -band 1) { [uint32] (0xEDB88320u -bxor ($c -shr 1)) } else { [uint32] ($c -shr 1) } }
            $table[$n] = $c
        }
        $script:PatchCrcTable = $table
    }
    $crc = 0xFFFFFFFFu
    foreach ($b in $Bytes) { $crc = [uint32] ($script:PatchCrcTable[[int] (($crc -bxor $b) -band 0xFF)] -bxor ($crc -shr 8)) }
    [Convert]::ToHexString([BitConverter]::GetBytes([uint32] ($crc -bxor 0xFFFFFFFFu))).ToLowerInvariant()
}

# ---------- 工程设置 ----------

function Read-PatchUnitySettings {
    $text = Get-Content -LiteralPath (Join-Path $PatchRepo 'GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset') -Raw
    function Scalar([string] $Name) { if ($text -match "(?m)^  $Name\:[ ]*(.*)$") { $Matches[1].Trim() } else { throw "UpdateSettings 缺少 $Name" } }
    function List([string] $Name) {
        if ($text -notmatch "(?m)^  $Name\:\r?\n((?:  - .*\r?\n)+)"){ throw "UpdateSettings 缺少列表 $Name" }
        @($Matches[1] -split '\r?\n' | Where-Object { $_ } | ForEach-Object { $_.Substring(4).Trim() })
    }
    $player = Get-Content -LiteralPath (Join-Path $PatchRepo 'GameUnity/ProjectSettings/ProjectSettings.asset') -Raw
    [pscustomobject]@{
        ProjectName = Scalar 'projectName'
        PackageName = Scalar 'packageName'
        VersionMode = [int] (Scalar 'm_packageVersionMode')
        BytesFolder = 'Assets/' + (Scalar 'AssemblyTextAssetPath')
        BytesExtension = Scalar 'AssemblyTextAssetExtension'
        HotUpdate = List 'HotUpdateAssemblies'
        AotMeta = List 'AOTMetaAssemblies'
        PatchChannel = Scalar 'm_patchChannel'
        PatchEnvironment = Scalar 'm_patchEnvironment'
        PatchPublicKey = Scalar 'm_patchPublicKey'
        ApplicationId = if ($player -match '(?m)^    Android: (\S+)$') { $Matches[1] } else { '' }
        BundleVersion = if ($player -match '(?m)^  bundleVersion: (.+)$') { $Matches[1].Trim() } else { '' }
        VersionCode = if ($player -match '(?m)^  AndroidBundleVersionCode: (\d+)') { [int] $Matches[1] } else { 0 }
    }
}

# ---------- 发布环境 ----------

# 实际环境文件放仓库外（默认 ~/.dgame-patch/environments.json），脱敏样例见 patch-environments.sample.json。
function Read-PatchEnvironment([string] $File, [string] $Alias) {
    $File = ConvertTo-PatchPath $File
    if (-not $File -or -not (Test-Path -LiteralPath $File -PathType Leaf)) { throw "发布环境文件不存在：$File（从 Tools/BuildTools/Patch/patch-environments.sample.json 复制到仓库外再填写）" }
    $doc = Get-Content -LiteralPath $File -Raw | ConvertFrom-Json
    if (-not $doc.environments.PSObject.Properties[$Alias]) { throw "发布环境 $Alias 不在 $File" }
    $e = $doc.environments.$Alias
    $problems = [Collections.Generic.List[string]]::new()
    function Field($Object, [string] $Name, $Default = $null) { if ($Object.PSObject.Properties[$Name]) { $Object.$Name } else { $Default } }
    $publicKey = Field $doc 'publicKey' $PatchPublicKeyDefault
    if (-not [IO.Path]::IsPathRooted($publicKey) -and -not $publicKey.StartsWith('~')) { $publicKey = Join-Path (Split-Path $File) $publicKey }
    $env = [pscustomobject]@{
        Alias = $Alias
        File = $File
        Channel = "$(Field $e 'channel')"
        Environment = "$(Field $e 'environment')"
        Main = "$(Field $e 'main')".TrimEnd('/')
        Fallback = "$(Field $e 'fallback')".TrimEnd('/')
        AllowedSources = @((Field $doc 'allowedSources' @()) | ForEach-Object { "$_".TrimEnd('/') })
        Store = Field $e 'store'
        BuildRoot = ConvertTo-PatchPath "$(Field $e 'buildRoot')"
        Base = ConvertTo-PatchPath "$(Field $e 'base' '')"
        FrozenRoot = ConvertTo-PatchPath "$(Field $e 'frozenRoot' $PatchFrozenRootDefault)"
        Development = [bool] (Field $e 'development' $false)
        FaultDrill = [bool] (Field $e 'faultDrill' $false)
        StageRoot = ConvertTo-PatchPath "$(Field $doc 'stageRoot' '~/.dgame-patch/stage')"
        PublicKey = ConvertTo-PatchPath $publicKey
        Problems = $problems
    }
    if ($env.Channel -notmatch '^[a-z0-9][a-z0-9-]{1,31}$') { $problems.Add("渠道 $($env.Channel) 须为小写字母数字与连字符") }
    if ($env.FaultDrill -ne $env.Channel.StartsWith('qa-fault')) { $problems.Add('故障演练只能用独立渠道 qa-fault*，普通渠道不能开 faultDrill') }
    if ($env.Environment -notmatch '^invite-[a-z0-9-]+$') { $problems.Add("环境标识 $($env.Environment) 须为 invite-<名>") }
    foreach ($pair in @(@('主地址', $env.Main), @('备地址', $env.Fallback))) {
        if ($pair[1] -notmatch '^https?://[A-Za-z0-9.-]+(:\d+)?$') { $problems.Add("$($pair[0])须为 http(s)://主机[:端口]，不带路径") }
        elseif ($env.AllowedSources -notcontains $pair[1]) { $problems.Add("未授权来源：$($pair[0])不在 allowedSources") }
    }
    if (-not $env.Store -or -not $env.Store.PSObject.Properties['kind']) { $problems.Add('缺少 store'); $env.Store = $null }
    elseif ($env.Store.kind -eq 'local') {
        $env.Store = [pscustomobject]@{ Kind = 'local'; Root = ConvertTo-PatchPath "$($env.Store.path)" }
        $problems.AddRange([string[]] @(Test-PatchDirectory $env.Store.Root '发布目录'))
    } elseif ($env.Store.kind -eq 'cos') {
        $env.Store = [pscustomobject]@{ Kind = 'cos'; Bucket = "$(Field $env.Store 'bucket' '')"; Region = "$(Field $env.Store 'region' '')"; Endpoint = "$(Field $env.Store 'endpoint' '')".TrimEnd('/') }
        if ($env.Store.Bucket -notmatch '^[a-z0-9][a-z0-9-]*-\d+$') { $problems.Add('store.bucket 须为 <名称>-<APPID>') }
        if ($env.Store.Region -notmatch '^[a-z]+(-[a-z0-9]+)+$') { $problems.Add('store.region 须为 COS 地域，如 ap-chengdu') }
        if ($env.Store.Endpoint -and $env.Store.Endpoint -notmatch '^http://127\.0\.0\.1:\d+$') { $problems.Add('store.endpoint 只允许本机模拟端点 http://127.0.0.1:<端口>') }
        foreach ($pair in @(@('主地址', $env.Main), @('备地址', $env.Fallback))) {
            if (-not $pair[1].StartsWith('https://')) { $problems.Add("store.kind=cos 只接受 https:// 的$($pair[0])") }
        }
    } else { $problems.Add("store.kind 只支持 local、cos") }
    $problems.AddRange([string[]] @(Test-PatchDirectory $env.BuildRoot 'AssetBundleOutputRoot'))
    $problems.AddRange([string[]] @(Test-PatchDirectory $env.FrozenRoot 'frozenRoot'))
    if ($env.Store -and $env.Store.Kind -eq 'local' -and $env.Store.Root -and $env.BuildRoot -and
        ((Test-PatchInside $env.BuildRoot $env.Store.Root) -or (Test-PatchInside $env.Store.Root $env.BuildRoot))) {
        $problems.Add('发布目录与构建输出目录互相包含：构建清理会波及已发布文件')
    }
    if (-not $env.PublicKey -or -not (Test-Path -LiteralPath $env.PublicKey -PathType Leaf)) { $problems.Add("验签公钥不存在：$($env.PublicKey)") }
    $env
}

# 构建输出与发布目录：必须是仓库外的绝对路径，不能落在 B1 构建与部署目录、keystore 里。
function Test-PatchDirectory([string] $Path, [string] $Name) {
    if (-not $Path) { "不明路径：$Name 须为绝对路径"; return }
    foreach ($used in @($PatchRepo, (Join-Path $HOME '.dgame-invite'), (Join-Path $HOME '.dgame-keystore'))) {
        if ((Test-PatchInside $used $Path) -or (Test-PatchInside $Path $used)) { "在用目录：$Name $Path 与 $used 重叠" }
    }
}

# ---------- 地址 ----------

# 与 APK 的约定相同：UpdateSettings 在 AutoTimestamp 模式下请求根固定为 <地址>/<projectName>/<平台>，不随构建参数变化。
function Get-PatchLayout($Env, $Settings, [string] $Release) {
    $prefix = "$($Settings.ProjectName)/$PatchPlatform/$($Env.Channel)"
    $releaseKey = if ($Release) { "$prefix/releases/$Release" } else { '' }
    [pscustomobject]@{
        Prefix = $prefix
        EntryKey = "$prefix/entry.json"
        ReleaseKey = $releaseKey
        ManifestKey = if ($Release) { "$releaseKey/release.json" } else { '' }
        RequestFiles = if ($Release) { @("$($Settings.PackageName).version", "$($Settings.PackageName)_$Release.hash", "$($Settings.PackageName)_$Release.bytes") } else { @() }
    }
}

function Format-PatchUrl([string] $Key, [string] $Label = '<主地址>') { "$Label/$Key" }

# ---------- 构建物 ----------

# 读一份 YooAsset 版本输出目录（<根>/Android/<包名>/<版本>），逐项核对并给出清单所需的文件、DLL 与配置摘要。
function Read-PatchSource([string] $Source, [string] $Release, $Settings) {
    $problems = [Collections.Generic.List[string]]::new()
    $result = [pscustomobject]@{ Problems = $problems; Files = @(); Hot = @(); Aot = @(); Configs = @(); Bundles = 0; BundleBytes = 0L; Encryption = ''; YooVersion = '' }
    if (-not (Test-Path -LiteralPath $Source -PathType Container)) { $problems.Add("缺件：构建目录不存在 $Source"); return $result }
    $package = $Settings.PackageName
    $dir = Get-Item -LiteralPath $Source
    if ($dir.Name -ne $Release -or $dir.Parent.Name -ne $package) { $problems.Add("构建路径与版本号不一致：应为 <根>/$PatchPlatform/$package/$Release，实际 …/$($dir.Parent.Name)/$($dir.Name)") }
    if ($dir.Parent.Parent.Name -ne $PatchPlatform) { $problems.Add("错平台：构建目录不在 $PatchPlatform 下（$($dir.Parent.Parent.Name)）") }

    $versionFile = Join-Path $Source "$package.version"
    $bytesFile = Join-Path $Source "${package}_$Release.bytes"
    $hashFile = Join-Path $Source "${package}_$Release.hash"
    $jsonFile = Join-Path $Source "${package}_$Release.json"
    $reportFile = Join-Path $Source "${package}_$Release.report"
    foreach ($f in $versionFile, $bytesFile, $hashFile, $jsonFile, $reportFile) {
        if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { $problems.Add("缺件：$(Split-Path $f -Leaf)") }
    }
    if ($problems | Where-Object { $_ -like '缺件：*' }) { return $result }
    $version = (Get-Content -LiteralPath $versionFile -Raw).Trim()
    if ($version -ne $Release) { $problems.Add("错批：$package.version 为 $version，应为 $Release") }
    if ((Get-Content -LiteralPath $hashFile -Raw).Trim() -ne (Get-PatchCrc32 ([IO.File]::ReadAllBytes($bytesFile)))) { $problems.Add("错批：$(Split-Path $hashFile -Leaf) 与清单 .bytes 不符") }
    $summary = (Get-Content -LiteralPath $reportFile -Raw | ConvertFrom-Json).Summary
    if ([int] $summary.BuildTarget -ne $PatchAndroidTarget) { $problems.Add("错平台：构建报告 BuildTarget=$($summary.BuildTarget)，应为 $PatchAndroidTarget（Android）") }
    if ($summary.BuildPackageName -ne $package -or $summary.BuildPackageVersion -ne $Release) { $problems.Add("错批：构建报告为 $($summary.BuildPackageName) $($summary.BuildPackageVersion)") }
    $result.Encryption = "$($summary.EncryptionServicesClassName)"
    $result.YooVersion = "$($summary.YooVersion)"
    $manifest = Get-Content -LiteralPath $jsonFile -Raw | ConvertFrom-Json
    if ($manifest.PackageName -ne $package -or $manifest.PackageVersion -ne $Release) { $problems.Add("错批：资源清单为 $($manifest.PackageName) $($manifest.PackageVersion)") }

    # 资源清单里的每个包都要在目录里，长度与 MD5 对得上（文件名样式 BundleName_HashName）。
    $bundleFiles = @{}
    foreach ($bundle in $manifest.BundleList) {
        $ext = [IO.Path]::GetExtension($bundle.BundleName)
        $name = [IO.Path]::GetFileNameWithoutExtension($bundle.BundleName) + '_' + $bundle.FileHash + $ext
        $bundleFiles[$name] = $bundle
        $path = Join-Path $Source $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $problems.Add("缺件：$name"); continue }
        $item = Get-Item -LiteralPath $path
        if ($item.Length -ne [long] $bundle.FileSize -or (Get-FileHash -LiteralPath $path -Algorithm MD5).Hash.ToLowerInvariant() -ne $bundle.FileHash) {
            $problems.Add("错批：$name 的长度或摘要与资源清单不符")
        }
    }
    $result.Bundles = $bundleFiles.Count
    $result.BundleBytes = [long] (($manifest.BundleList | Measure-Object FileSize -Sum).Sum)

    # 目录里不认识的文件一律拒绝，可执行类单列。
    $known = @("$package.version", "${package}_$Release.bytes", "${package}_$Release.hash", "${package}_$Release.json", "${package}_$Release.report") + $PatchLocalOnly
    foreach ($item in Get-ChildItem -LiteralPath $Source -Recurse -Force) {
        $rel = [IO.Path]::GetRelativePath($Source, $item.FullName).Replace('\', '/')
        if ($item.PSIsContainer) { $problems.Add("额外目录：$rel"); continue }
        if ($known -contains $rel -or $bundleFiles.ContainsKey($rel)) { continue }
        if ($PatchExecutableExtensions -contains $item.Extension.ToLowerInvariant()) { $problems.Add("意外额外可执行文件：$rel") }
        else { $problems.Add("额外文件：$rel") }
    }

    # 资源地址 → 文件：DLL 按加载清单（热更在前、AOT 在后），配置按 Binary。
    $assets = @{}
    foreach ($asset in $manifest.AssetList) {
        $bundle = $manifest.BundleList[[int] $asset.BundleID]
        $name = [IO.Path]::GetFileNameWithoutExtension($bundle.BundleName) + '_' + $bundle.FileHash + [IO.Path]::GetExtension($bundle.BundleName)
        $assets[$asset.AssetPath] = $name
    }
    $dllAssets = @($assets.Keys | Where-Object { $_.StartsWith($Settings.BytesFolder + '/', [StringComparison]::Ordinal) })
    $listed = @($Settings.HotUpdate) + @($Settings.AotMeta)
    foreach ($asset in $dllAssets | Sort-Object) {
        $entry = [IO.Path]::GetFileNameWithoutExtension($asset)
        if ($listed -notcontains $entry) { $problems.Add("意外额外可执行文件：$entry 不在加载清单（$asset）") }
    }
    function Entry([string] $Name) {
        $asset = "$($Settings.BytesFolder)/$Name$($Settings.BytesExtension)"
        if (-not $assets.ContainsKey($asset)) { $problems.Add("缺件：DLL $Name"); return }
        $path = Join-Path $Source $assets[$asset]
        if (-not (Test-Path -LiteralPath $path)) { return }
        [ordered]@{ name = $Name; file = $assets[$asset]; length = (Get-Item -LiteralPath $path).Length; sha256 = Get-PatchFileSha256 $path }
    }
    $result.Hot = @($Settings.HotUpdate | ForEach-Object { Entry $_ } | Where-Object { $_ })
    $result.Aot = @($Settings.AotMeta | ForEach-Object { Entry $_ } | Where-Object { $_ })
    $result.Configs = @($assets.Keys | Where-Object { $_ -like 'Assets/BundleAssets/Configs/Binary/*' } | Sort-Object | ForEach-Object {
        $path = Join-Path $Source $assets[$_]
        if (Test-Path -LiteralPath $path) { [ordered]@{ asset = $_; file = $assets[$_]; sha256 = Get-PatchFileSha256 $path } }
    })

    # 对外发布的文件：版本三件套 + 全部资源包，按路径排序。
    $served = @("$package.version", "${package}_$Release.hash", "${package}_$Release.bytes") + @($bundleFiles.Keys)
    $result.Files = @($served | Sort-Object -Unique | Where-Object { Test-Path -LiteralPath (Join-Path $Source $_) } | ForEach-Object {
        $path = Join-Path $Source $_
        [ordered]@{ path = $_; length = (Get-Item -LiteralPath $path).Length; sha256 = Get-PatchFileSha256 $path }
    })
    $result
}

# 受控模拟构建物（测试与发布演练用）：结构与 YooAsset 输出一致（版本三件套、资源清单与报告、BundleName_HashName 文件），
# 内容是可辨认的短文本，不是可加载的资源；DLL 的文件头与真实构建相同（偏移字节加 UnityFS），直接当 DLL 读不出来。
# 给了 $HotDll 时，构建记录里“从资源包取出的热更 DLL”都是这一份。
# AOT bytes 只由 $AotSeed 决定，同一底包的补丁共享；其余内容由 $Seed 决定。
function New-PatchSample($Settings, [string] $BuildRoot, [string] $Release, [string] $Seed = 'a', [string] $AotSeed = 'aot', [string[]] $ExtraDll = @(), [int] $Target = $PatchAndroidTarget,
    [string] $HotDll = '') {
    $package = $Settings.PackageName
    $dir = Join-Path $BuildRoot "$PatchPlatform/$package/$Release"
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $assets = [Collections.Generic.List[object]]::new(); $bundles = [Collections.Generic.List[object]]::new()
    function Add([string] $AssetPath, [string] $BundleName, [string] $Content) {
        $bytes = Get-PatchUtf8 $Content
        $md5 = [Convert]::ToHexString([Security.Cryptography.MD5]::HashData($bytes)).ToLowerInvariant()
        $ext = [IO.Path]::GetExtension($BundleName)
        [IO.File]::WriteAllBytes((Join-Path $dir ([IO.Path]::GetFileNameWithoutExtension($BundleName) + '_' + $md5 + $ext)), $bytes)
        $assets.Add([ordered]@{ AssetPath = $AssetPath; BundleID = $bundles.Count })
        $bundles.Add([ordered]@{ BundleName = $BundleName; FileHash = $md5; FileSize = $bytes.Length })
    }
    foreach ($entry in @($Settings.HotUpdate) + @($Settings.AotMeta) + $ExtraDll) {
        $aot = $Settings.AotMeta -contains $entry
        Add "$($Settings.BytesFolder)/$entry$($Settings.BytesExtension)" ("defaultpackage_assets_bundleassets_dll_" + $entry.ToLowerInvariant().Replace('.', '_') + '_bytes.rawfile') "$("`0" * 32)UnityFS`0$(if ($aot) { $AotSeed } else { $Seed })|$entry"
    }
    foreach ($table in 'tbgameconfig', 'tbtextconfig') { Add "Assets/BundleAssets/Configs/Binary/$table.bytes" "defaultpackage_assets_bundleassets_configs_binary_$table.bundle" "$Seed|$table" }
    Add 'Assets/BundleAssets/UI/MergeBoardUI.prefab' 'defaultpackage_assets_bundleassets_ui_mergeboardui.bundle' "$Seed|ui"
    $manifestBytes = Get-PatchUtf8 "$Seed|manifest|$Release"
    [IO.File]::WriteAllBytes((Join-Path $dir "${package}_$Release.bytes"), $manifestBytes)
    Set-Content -LiteralPath (Join-Path $dir "${package}_$Release.hash") -Value (Get-PatchCrc32 $manifestBytes) -NoNewline
    Set-Content -LiteralPath (Join-Path $dir "$package.version") -Value $Release -NoNewline
    [ordered]@{ PackageName = $package; PackageVersion = $Release; AssetList = $assets; BundleList = $bundles } | ConvertTo-Json -Depth 5 |
        Set-Content -LiteralPath (Join-Path $dir "${package}_$Release.json")
    [ordered]@{ Summary = [ordered]@{ YooVersion = '2.3.18'; BuildTarget = $Target; BuildPackageName = $package; BuildPackageVersion = $Release; EncryptionServicesClassName = 'DGame.FileOffsetEncryption' } } |
        ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $dir "${package}_$Release.report")
    if ($HotDll) { Save-PatchHotDlls $dir (Read-PatchSource $dir $Release $Settings).Hot { param($Bundle, $File) Copy-Item -LiteralPath $HotDll -Destination $File } | Out-Null }
    $dir
}

# ---------- 清单 ----------

function Get-PatchGit([string] $Path) {
    $value = git -C $PatchRepo rev-parse "HEAD:$Path" 2>$null
    if ($LASTEXITCODE -ne 0) { throw "取不到 $Path 的提交树" }
    "$value"
}

function Get-PatchPlayVersion {
    if (Get-Variable PatchPlayVersion -Scope Script -ErrorAction SilentlyContinue) { return $script:PatchPlayVersion }
    dotnet build (Join-Path $PatchRepo 'GameServer/Tools/InviteDeploy') -c Release --nologo -clp:ErrorsOnly | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'InviteDeploy 构建失败' }
    $value = & dotnet $PatchInviteDeploy play-version (Join-Path $PatchRepo 'GameServer/Configs/Binary')
    if ($LASTEXITCODE -ne 0 -or "$value" -notmatch '^merge-') { throw "取不到 PlayVersion：$value" }
    $script:PatchPlayVersion = "$value".Trim()
    $script:PatchPlayVersion
}

# 环境 base 对应的底包快照（<frozenRoot>/<底包版本>/snapshot.json）；底包未冻结或快照不存在时为 $null。
function Read-PatchBaseSnapshot($Env) {
    if (-not $Env.Base) { return $null }
    $file = Join-Path $Env.FrozenRoot "$(Split-Path $Env.Base -Leaf)/snapshot.json"
    if (Test-Path -LiteralPath $file -PathType Leaf) { Get-Content -LiteralPath $file -Raw | ConvertFrom-Json }
}

# 宿主应用 ID 取自底包快照（冒烟底包带 .smoke 后缀），不取 ProjectSettings；快照没有时为空，由调用方阻止。
function Get-PatchHostApplicationId($Env) {
    $snapshot = Read-PatchBaseSnapshot $Env
    if ($snapshot -and $snapshot.PSObject.Properties['applicationId']) { "$($snapshot.applicationId)" } else { '' }
}

# 底包 DLL 快照：逐份核对 snapshot.json 记录的 sha256，AOT 元数据须齐全，应用 ID 须是要打补丁的那个安装包。
function Read-PatchDllSnapshot([string] $Dir, $Settings, [string] $ApplicationId) {
    $file = Join-Path $Dir 'snapshot.json'
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "底包 DLL 快照不存在：$Dir（底包须用 -PatchEnvironment 构建）" }
    $info = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
    if ($info.applicationId -ne $ApplicationId) { throw "底包快照的应用 ID 为 $($info.applicationId)，本次构建为 ${ApplicationId}：$Dir（冒烟底包的补丁加 -Smoke，正式底包不加）" }
    foreach ($dll in $info.dlls) {
        $path = Join-Path $Dir "dll/$($dll.file)"
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-PatchFileSha256 $path) -ne $dll.sha256) { throw "底包 DLL 快照与 snapshot.json 不符：$($dll.file)" }
    }
    $missing = @($Settings.AotMeta | Where-Object { "$_$($Settings.BytesExtension)" -notin @($info.dlls.file) })
    if ($missing) { throw "底包 DLL 快照缺 AOT 元数据：$($missing -join '、')" }
    $info
}

# 功能参数表按字段名与底包比较：底包已有的字段须都在、类型和值相同，只允许多出新字段。两边的字段结构取各自提交的 FuncParamConfig.cs。
# 须先构建 InviteDeploy。Problems 与 Added 只含字段名，不含值（表里有入口地址）。
function Compare-PatchConfig([string] $BaseCode, [string] $BaseBytes, [string] $Code, [string] $Bytes) {
    $output = @(& dotnet $PatchInviteDeploy config-compare $BaseCode $BaseBytes $Code $Bytes 2>&1 | ForEach-Object { "$_" })
    $exit = $LASTEXITCODE
    $problems = @($output | Where-Object { $_ -like 'FAIL *' } | ForEach-Object { $_.Substring(5) })
    $same = @($output | Where-Object { $_ -match '^SAME \d+$' } | ForEach-Object { [int] $_.Substring(5) })
    if ($problems.Count -eq 0 -and ($exit -ne 0 -or $same.Count -ne 1)) { $problems = @("按字段比较没有得出结果（退出码 $exit）") }
    [pscustomobject]@{
        Problems = $problems
        Same = if ($same.Count -eq 1) { $same[0] } else { 0 }
        Added = @($output | Where-Object { $_ -like 'ADD *' } | ForEach-Object { $_.Substring(4) })
    }
}

function Format-PatchConfig($Compared) {
    "底包 $($Compared.Same) 个字段全部相同，新增 $($Compared.Added.Count) 个$(if ($Compared.Added) { '：' + ($Compared.Added -join '、') })"
}

# 底包快照记下的 PlayVersion（#291：B2 只换内容不换规则）。返回 Problem 为空表示一致。
function Test-PatchRuleChange($Env, [string] $PlayVersion) {
    $BaseVersion = Split-Path $Env.Base -Leaf
    $hint = '确认是 B3 改规则时加 -AllowRuleChange'
    $snapshot = Read-PatchBaseSnapshot $Env
    if (-not $snapshot) { return "规则改动无法核对：底包 $BaseVersion 的快照不存在（$(Join-Path $Env.FrozenRoot $BaseVersion)）；$hint" }
    $base = if ($snapshot.PSObject.Properties['playVersion']) { "$($snapshot.playVersion)" } else { '' }
    if (-not $base) { return "规则改动无法核对：底包 $BaseVersion 的快照没有记 playVersion（旧快照）；$hint" }
    if ($base -ne $PlayVersion) { return "规则改动：候选 PlayVersion $PlayVersion 与底包 $BaseVersion 的 $base 不同，B2 只换内容不换规则；$hint" }
}

function Get-PatchOriginPath($Env, [string] $Alias, [string] $Release) { Join-Path $Env.StageRoot "$Alias/$Release/build-origin.txt" }

# 来源记录的写和读都在这里：每行“标签 + 空格补齐 + 值”，下面五个标签由 Test-PatchOrigin 和预览读，$Notes 只给人看。写完返回各行。
function Write-PatchOrigin([string] $File, [string] $Release, [string] $Commit, [string] $Output, [string] $Project, [string[]] $Problems = @(),
    [Collections.IDictionary] $Notes = [ordered]@{}) {
    $rows = [ordered]@{ '发布号' = $Release; '提交' = $Commit; '构建输出' = $Output; '打包工程' = $Project }
    foreach ($label in $Notes.Keys) { $rows[$label] = $Notes[$label] }
    $rows['核对'] = if ($Problems.Count -eq 0) { '通过' } else { '未通过' }
    $lines = @($rows.Keys | ForEach-Object { $_ + ' ' * (14 - $_.Length - [regex]::Matches($_, '\p{IsCJKUnifiedIdeographs}').Count) + $rows[$_] }) +
        @($Problems | ForEach-Object { "  BLOCK $_" })
    New-Item -ItemType Directory -Path (Split-Path $File) -Force | Out-Null
    Set-Content -LiteralPath $File -Encoding utf8NoBOM -Value (@('# Build-InviteAndroid.ps1 -AssetBundlesOnly 构建来源（放在版本目录之外，不上传）') + $lines)
    $lines
}

# 读成 标签 → 值；没有记录时为 $null。
function Read-PatchOrigin([string] $File) {
    if (-not (Test-Path -LiteralPath $File -PathType Leaf)) { return $null }
    $record = @{}
    foreach ($line in Get-Content -LiteralPath $File -Encoding utf8) { if ($line -match '^(\S+)\s{2,}(.+)$') { $record[$Matches[1]] = $Matches[2].Trim() } }
    $record
}

# 候选须带 Build-InviteAndroid.ps1 -AssetBundlesOnly 写的来源记录：同一提交、同一构建输出，且“核对 通过”。有问题时返回一条说明。
function Test-PatchOrigin([string] $File, [string] $Release, [string] $Commit, [string] $Source) {
    $record = Read-PatchOrigin $File
    if (-not $record) { return "没有构建来源记录：$File；补丁须用 Build-InviteAndroid.ps1 -AssetBundlesOnly 构建" }
    if ($record['核对'] -cne '通过') { return "构建核对未通过：$File；修正后用新发布号重新构建" }
    if ($record['发布号'] -cne $Release) { return "来源记录的发布号是 $($record['发布号'])，不是 $Release" }
    if ($record['提交'] -cne $Commit) { return "来源记录的提交与当前提交 $($Commit.Substring(0, 10)) 不同：切到构建时的提交再预览" }
    if ($record['构建输出'] -ne $Source) { return "来源记录的构建输出是 $($record['构建输出'])，不是 $Source" }
}

# ---------- 底包方法 ----------

# 出底包时把裁剪后的程序集存进底包快照（stripped/），返回写进 snapshot.json 的清单。
function Save-PatchStripped([string] $From, [string] $Snapshot) {
    if (-not (Test-Path -LiteralPath (Join-Path $From 'mscorlib.dll') -PathType Leaf)) { throw "没有裁剪后的程序集：$From" }
    $to = Join-Path $Snapshot 'stripped'
    New-Item -ItemType Directory -Path $to -Force | Out-Null
    foreach ($dll in Get-ChildItem -LiteralPath $From -Filter '*.dll' -File | Sort-Object Name) {
        Copy-Item -LiteralPath $dll.FullName -Destination $to
        [ordered]@{ file = $dll.Name; sha256 = Get-PatchFileSha256 $dll.FullName }
    }
}

# 底包裁剪后的程序集在哪：先用 -Stripped，再用底包快照里存的，快照没存（b3-a1 及更早）时用环境变量 DGAME_PATCH_STRIPPED。取不到或不全时抛出原因。
function Get-PatchStripped($Env, $Settings, [string] $Directory = '') {
    $snapshot = Read-PatchBaseSnapshot $Env
    if (-not $Directory -and $snapshot -and $snapshot.PSObject.Properties['stripped']) {
        $Directory = Join-Path $Env.FrozenRoot "$(Split-Path $Env.Base -Leaf)/stripped"
        foreach ($dll in $snapshot.stripped) {
            $path = Join-Path $Directory $dll.file
            if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-PatchFileSha256 $path) -ne $dll.sha256) { throw "底包快照里的裁剪程序集与 snapshot.json 不符：$path" }
        }
    }
    if (-not $Directory) { $Directory = "$env:DGAME_PATCH_STRIPPED" }
    if (-not $Directory) { throw '底包快照没有存裁剪后的程序集；用 -Stripped 或环境变量 DGAME_PATCH_STRIPPED 指到打这个底包时的 Library/HybridCLR/AssembliesPostIl2CppStrip/Android' }
    $missing = @($Settings.AotMeta | Where-Object { -not (Test-Path -LiteralPath (Join-Path $Directory $_) -PathType Leaf) })
    if ($missing) { throw "裁剪后的程序集不全，$Directory 缺 $($missing -join '、')" }
    $Directory
}

# 从补丁资源包取出的热更 DLL 放在版本目录旁边，不上传。版本目录里的 .rawfile 是加了偏移的 Unity 资源包，只有 Editor 读得出里面的 DLL。
function Get-PatchHotDir([string] $Source) { "$Source.hot-dlls" }

# 打补丁时逐个取出热更 DLL（$Extract 收资源包路径、输出路径和 DLL 名），记下每份来自哪个资源包、资源包和 DLL 各自的摘要。
function Save-PatchHotDlls([string] $Source, $Hot, [scriptblock] $Extract) {
    $dir = Get-PatchHotDir $Source
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $rows = @(foreach ($dll in $Hot) {
        $package = Join-Path $Source $dll.file; $file = Join-Path $dir $dll.name
        Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
        & $Extract $package $file $dll.name | Out-Null
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "没有从资源包取出 $($dll.name)" }
        [ordered]@{ name = $dll.name; bundle = $dll.file; bundleSha256 = Get-PatchFileSha256 $package; sha256 = Get-PatchFileSha256 $file }
    })
    ConvertTo-Json -InputObject $rows | Set-Content -LiteralPath (Join-Path $dir 'hot-dlls.json') -Encoding utf8NoBOM
    "热更 DLL 取出 $($rows.Count) 份：$dir"
}

# 候选清单里每份热更 DLL 对应的取出文件。资源包的名字和摘要要与清单相同，取出的文件要与取出时相同，才算是这个补丁里的 DLL；不符就抛出原因。
function Get-PatchHotDlls([string] $Source, $Hot) {
    $dir = Get-PatchHotDir $Source
    $file = Join-Path $dir 'hot-dlls.json'
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "没有从资源包取出的热更 DLL：$dir；用 Build-InviteAndroid.ps1 -AssetBundlesOnly 重新构建" }
    $rows = @(Get-Content -LiteralPath $file -Raw | ConvertFrom-Json)
    foreach ($dll in $Hot) {
        $row = @($rows | Where-Object { $_.name -ceq $dll.name })
        if ($row.Count -ne 1 -or $row[0].bundle -cne $dll.file -or $row[0].bundleSha256 -cne $dll.sha256) { throw "取出的 $($dll.name) 不是这个补丁资源包里的" }
        $path = Join-Path $dir $dll.name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-PatchFileSha256 $path) -cne $row[0].sha256) { throw "取出的 $($dll.name) 与取出时不同" }
        $path
    }
}

# 候选里的热更 DLL 用到的引擎和框架方法，底包里都要有（AotCheck.cs）。Problems 为空才算通过，没能核对也算问题。
function Test-PatchAot($Plan, [string] $Stripped = '') {
    $result = [pscustomobject]@{ Line = '没能核对'; Problems = @() }
    try {
        $hot = @($Plan.Payload.dlls.hotUpdate)
        if ($hot.Count -ne @($Plan.Settings.HotUpdate).Count) { throw '候选缺热更 DLL' }
        $directory = Get-PatchStripped $Plan.Env $Plan.Settings $Stripped
        if (-not ('DGame.PatchTools.AotCheck' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'AotCheck.cs') -IgnoreWarnings -WarningAction SilentlyContinue 3>$null }
        # pdb 是本工程打这个候选时编译留下的；换过工程或又编译过就对不上，只报方法名。
        $check = [DGame.PatchTools.AotCheck]::Run($directory, [string[]] @($hot | ForEach-Object { $_.name }),
            [string[]] @(Get-PatchHotDlls $Plan.Source $hot), (Join-Path $PatchRepo 'GameUnity/Library/HybridCLR/HotUpdateDlls/Android'))
        if ($check.Checked -eq 0) { throw '热更 DLL 里没有读到对引擎的调用' }
        $result.Line = "核对 $($check.Checked) 处引用，缺 $($check.Results.Count) 个（$directory）"
        $result.Problems = @(foreach ($missing in $check.Results) {
            $uses = @($missing.Uses | Select-Object -First 5)
            "底包里没有 $($missing.Name)$(if ($uses) { "，用在 $($uses -join '、')$(if ($missing.Uses.Count -gt 5) { " 等 $($missing.Uses.Count) 处" })" })"
        })
    } catch { $result.Problems = @("没能核对底包方法：$($_.Exception.Message)") }
    $result
}

# ---------- 出包检查 ----------

# 登录密钥在这个提交移出客户端配置（#284），它之前的提交打出来的包会带着密钥。
$PatchKeylessCommit = '40344b18'
function Test-PatchKeylessCommit([string] $Commit) {
    git -C $PatchRepo merge-base --is-ancestor $PatchKeylessCommit $Commit 2>$null
    $LASTEXITCODE -eq 0
}

# 解开安装包里的资源包，查密钥字段名和 PEM 标记（PackageKeyScan.cs）。只给数量，不给内容和位置；没查全也不算通过。
function Test-PatchPackageKeys([string] $Apk) {
    if (-not ('DGame.PatchTools.PackageKeyScan' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'PackageKeyScan.cs') -IgnoreWarnings -WarningAction SilentlyContinue 3>$null }
    $scan = [DGame.PatchTools.PackageKeyScan]::ScanApk($Apk)
    [pscustomobject]@{
        Ok = $scan.HasConfig -and $scan.Unreadable -eq 0 -and $scan.FieldNames -eq 0 -and $scan.PemMarkers -eq 0
        Line = "资源包 $($scan.Bundles) 个，解不开 $($scan.Unreadable) 个；密钥字段名 $($scan.FieldNames) 处，PEM 标记 $($scan.PemMarkers) 处$(if (-not $scan.HasConfig) { '；没有找到功能参数表或它的读表代码' })"
    }
}

# 构建留下的 build-result.json（BuildResultFile.cs）：BuildReport 摘要和第一条错误。补丁地址换成占位名。
function Format-PatchBuildResult([string] $File, [string[]] $Addresses = @()) {
    if (-not (Test-Path -LiteralPath $File -PathType Leaf)) { return "没有构建结果文件：构建没有开始、Editor 中途退出，或 Editor 仍在构建，先查 Editor 状态：$File" }
    # 调用方随后会抛出构建的错误，这里读不出只给位置，不抛出来盖过它。
    try { $info = Get-Content -LiteralPath $File -Raw | ConvertFrom-Json } catch { $info = $null }
    if (-not $info) { return "构建结果文件读不出，可能只写了一半：$File" }
    $s = $info.summary
    $text = "构建结果：$(if ($s) { "$($s.platform) $($s.result)，错误 $($s.errors)、警告 $($s.warnings)，用时 $($s.seconds) 秒" } else { '没有走到打安装包这一步' })`n第一条错误：$(if ($info.firstError) { $info.firstError } else { '无' })"
    foreach ($address in $Addresses | Where-Object { $_ }) { $text = $text.Replace($address, '<补丁地址>') }
    $text
}

# 从现在的版本更新要下载哪些资源包：$Files 是候选清单的文件表，$Have 是玩家已有的文件名（安装包自带的加当前入口版本的）。
# 文件名带内容摘要，同名即同内容；版本三件套每次都换，不算。按大小从大到小。
function Get-PatchDownload($Files, [string[]] $Have) {
    $known = [Collections.Generic.HashSet[string]]::new([string[]] @($Have), [StringComparer]::Ordinal)
    @($Files | Where-Object { $_.path -match '_[0-9a-f]{32}\.[a-z]+$' -and -not $known.Contains($_.path) } | Sort-Object { [long] $_.length } -Descending)
}

# 组装清单（不含时间，同一输入得到同样字节，预览与上传可逐字节比对）。
# 候选 PlayVersion 须与底包快照记下的相同（B2 禁止改规则和存档解释）；B3 改规则时显式 -AllowRuleChange 放行。
function New-PatchPlan($Env, $Settings, [string] $Release, [string] $Source, [string] $Fault = '', [switch] $AllowDirty,
    [switch] $AllowRuleChange) {
    $problems = [Collections.Generic.List[string]]::new()
    $problems.AddRange([string[]] @($Env.Problems))
    if ($Release -notmatch $PatchReleasePattern) { $problems.Add("发布号 $Release 须匹配 $PatchReleasePattern") }
    if ($Release -match $PatchTimeSlotPattern) { $problems.Add("发布号 $Release 是自动时间段号，同一 10 分钟内再次构建会撞号；用唯一候选号") }
    if ($Settings.VersionMode -ne 0) { $problems.Add('UpdateSettings 为手动版本模式：请求根会随人工版本号变化，旧 APK 找不到入口；须用 AutoTimestamp（固定根）') }
    if ($Fault -and -not $Env.FaultDrill) { $problems.Add("普通发布拒绝故障包（-Fault $Fault 只能用于 qa-fault 演练环境）") }
    $buildOutput = if ($Env.BuildRoot) { Join-Path $Env.BuildRoot "$PatchPlatform/$($Settings.PackageName)/$Release" } else { '' }
    if (-not $Source) { $Source = $buildOutput }
    $Source = ConvertTo-PatchPath $Source
    if (-not $Source) { $problems.Add('不明路径：-Source 须为绝对路径') }
    elseif ($buildOutput -and $Source -ne $buildOutput -and (Test-Path -LiteralPath $buildOutput)) {
        $problems.Add("意外覆盖：$buildOutput 已存在，按本发布号构建会覆盖它")
    }
    if ($Env.Store.Kind -eq 'local' -and $Source -and (Test-PatchInside $Env.Store.Root $Source)) { $problems.Add('构建目录在发布目录里') }

    $info = Read-PatchSource $Source $Release $Settings
    $problems.AddRange([string[]] @($info.Problems))
    $aotDigest = Get-PatchSha256 (Get-PatchUtf8 (($info.Aot | ForEach-Object { "$($_.name) $($_.sha256)" }) -join "`n"))
    if (-not $Env.Base) { $problems.Add('底包未冻结（环境 base 为空）：无法核对 AOT 元数据与 APK 一致') }
    else {
        $base = Read-PatchSource $Env.Base (Split-Path $Env.Base -Leaf) $Settings
        $baseDigest = Get-PatchSha256 (Get-PatchUtf8 (($base.Aot | ForEach-Object { "$($_.name) $($_.sha256)" }) -join "`n"))
        if ($base.Aot.Count -ne $Settings.AotMeta.Count) { $problems.Add("底包缺 AOT 元数据：$($Env.Base)") }
        elseif ($baseDigest -ne $aotDigest) { $problems.Add('AOT 元数据与底包不同：补丁必须带与 APK 同一次裁剪的 AOT bytes') }
    }
    $playVersion = Get-PatchPlayVersion
    if ($Env.Base -and -not $AllowRuleChange) {
        $rule = Test-PatchRuleChange $Env $playVersion
        if ($rule) { $problems.Add($rule) }
    }
    $applicationId = Get-PatchHostApplicationId $Env
    if ($Env.Base -and -not $applicationId) { $problems.Add("底包 $(Split-Path $Env.Base -Leaf) 的快照没有应用 ID，清单写不出宿主（$($Env.FrozenRoot)）") }

    $commit = "$(git -C $PatchRepo rev-parse HEAD)"
    if (-not $AllowDirty -and @(git -C $PatchRepo status --porcelain --untracked-files=no).Count -gt 0) { $problems.Add('工作区有未提交改动：清单记录的提交须与构建物同源') }
    $payload = [ordered]@{
        schema = 1
        kind = 'release'
        channel = $Env.Channel
        environment = $Env.Environment
        platform = $PatchPlatform
        release = $Release
        commit = $commit
        host = [ordered]@{
            client = [ordered]@{ applicationId = $applicationId; bundleVersion = $Settings.BundleVersion; versionCode = $Settings.VersionCode; development = $Env.Development; aotDigest = $aotDigest }
            server = [ordered]@{ commit = $commit; implementation = Get-PatchGit 'GameServer/Server' }
        }
        protocol = [ordered]@{ outer = Get-PatchGit 'GameServer/Tools/ProtocolExport/NetworkProtocol/Outer'; inner = Get-PatchGit 'GameServer/Tools/ProtocolExport/NetworkProtocol/Inner' }
        rules = [ordered]@{ playVersion = $playVersion; shared = Get-PatchGit 'GameUnity/Packages/com.dgame.shared-gameplay' }
        config = [ordered]@{
            source = Get-PatchGit 'GameConfig'
            clientCode = Get-PatchGit 'GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig'
            clientBinary = Get-PatchGit 'GameUnity/Assets/BundleAssets/Configs/Binary'
            serverCode = Get-PatchGit 'GameServer/Server/Entity/Generate/Config'
            serverBinary = Get-PatchGit 'GameServer/Configs/Binary'
            files = @($info.Configs)
        }
        yooasset = [ordered]@{ package = $Settings.PackageName; version = $Release; yooVersion = $info.YooVersion; encryption = $info.Encryption; bundles = $info.Bundles; bundleBytes = $info.BundleBytes }
        dlls = [ordered]@{ hotUpdate = @($info.Hot); aotMeta = @($info.Aot) }
        drill = if ($Fault) { [ordered]@{ fault = $Fault } } else { $null }
        files = @($info.Files)
    }
    [pscustomobject]@{
        Env = $Env; Settings = $Settings; Release = $Release; Source = $Source; BuildOutput = $buildOutput
        Layout = Get-PatchLayout $Env $Settings $Release
        Payload = $payload
        PayloadBytes = Get-PatchUtf8 ($payload | ConvertTo-Json -Depth 12)
        SourceInfo = $info
        Problems = $problems
    }
}

# ---------- 签名 ----------

function Get-PatchKeyId([Security.Cryptography.RSA] $Rsa) { (Get-PatchSha256 $Rsa.ExportParameters($false).Modulus).Substring(0, 16) }

function Read-PatchPublicKey([string] $Path) {
    $rsa = [Security.Cryptography.RSA]::Create()
    $rsa.FromXmlString((Get-Content -LiteralPath $Path -Raw))
    $rsa
}

function New-PatchEnvelope([byte[]] $Payload, [string] $KeyFile, [string] $PublicKey) {
    $KeyFile = ConvertTo-PatchPath $KeyFile
    if (-not $KeyFile -or -not (Test-Path -LiteralPath $KeyFile -PathType Leaf)) { throw "签名私钥不存在：$KeyFile" }
    $rsa = [Security.Cryptography.RSA]::Create()
    $rsa.ImportFromPem((Get-Content -LiteralPath $KeyFile -Raw))
    $id = Get-PatchKeyId $rsa
    if ($id -ne (Get-PatchKeyId (Read-PatchPublicKey $PublicKey))) { throw "私钥 $id 与验签公钥不配对，拒绝签名" }
    $signature = $rsa.SignData($Payload, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    , (Get-PatchUtf8 ([ordered]@{ format = $PatchFormat; alg = $PatchAlgorithm; key = $id; payload = [Convert]::ToBase64String($Payload); signature = [Convert]::ToBase64String($signature) } | ConvertTo-Json -Compress))
}

# ---------- 客户端协议 ----------

# 入口与清单的验签、归属、代次、宿主与文件表都由客户端同一份 PatchProtocol.cs 判定（#449），客户端会拒收的版本发布端也拦得下。
# 发布端只另查两项：缓存策略（Invoke-PatchVerify）与来源授权（Read-PatchEntry）。
function Import-PatchProtocol {
    if ('DGame.Patch.PatchProtocol' -as [type]) { return }
    Add-Type -Path $PatchProtocolSource -IgnoreWarnings -WarningAction SilentlyContinue -ReferencedAssemblies @((Join-Path $PSHOME 'Newtonsoft.Json.dll'),
        'System.Collections', 'System.Runtime', 'System.Security.Cryptography', 'System.Linq', 'netstandard', 'System.Runtime.Extensions') 3>$null
}

# 发布端以本环境为“本机”：渠道、环境、包名、应用标识（底包快照）、安装包版本与验签公钥，与清单里 Upload 写下的宿主同源。
# 底包未冻结（base 为空）时没有宿主可比，PatchProtocol 跳过应用标识；配了底包却取不到时报错，不静默放过。
function New-PatchScope($Env, $Settings) {
    Import-PatchProtocol
    $applicationId = Get-PatchHostApplicationId $Env
    if ($Env.Base -and -not $applicationId) { throw "底包 $(Split-Path $Env.Base -Leaf) 的快照不存在或没有应用 ID（$($Env.FrozenRoot)）" }
    $scope = [DGame.Patch.PatchScope]::new()
    $scope.Channel = $Env.Channel; $scope.Environment = $Env.Environment; $scope.PackageName = $Settings.PackageName
    $scope.ApplicationId = $applicationId; $scope.HostVersion = $Settings.BundleVersion
    $scope.PublicKeyXml = Get-Content -LiteralPath $Env.PublicKey -Raw
    $scope
}

# 调 PatchProtocol；拒绝时原样抛出它的 PatchException，消息与客户端一致。
# 块里不要直接返回 JObject：PowerShell 会把它按 JToken 拆开。
function Invoke-PatchProtocol([scriptblock] $Block) {
    try { & $Block }
    catch {
        $inner = $_.Exception
        while ($inner -is [Management.Automation.MethodInvocationException] -and $inner.InnerException) { $inner = $inner.InnerException }
        throw $inner
    }
}

# 取已判定通过的签名文件里只用于展示的字段（上一代、规则、提交）。
function Read-PatchPayload([byte[]] $Bytes, $Scope, [string] $Stage) {
    Invoke-PatchProtocol { [DGame.Patch.PatchProtocol]::OpenEnvelope($Bytes, $Scope.PublicKeyXml, $Stage).ToString() } | ConvertFrom-Json
}

# 读一份入口：来源须在核准列表（发布端特有），其余交 PatchProtocol.ReadEntry。Protocol 是客户端的 PatchEntry，核对清单时用。
function Read-PatchEntry([byte[]] $Bytes, $Env, $Settings, [string] $Source, [long] $KnownGeneration = 0) {
    if ($Env.AllowedSources -notcontains $Source.TrimEnd('/')) { throw "未授权来源：$Source" }
    $scope = New-PatchScope $Env $Settings
    $entry = Invoke-PatchProtocol { [DGame.Patch.PatchProtocol]::ReadEntry($Bytes, $scope, $KnownGeneration) }
    $data = Read-PatchPayload $Bytes $scope 'Entry'
    [pscustomobject]@{
        generation = $entry.Generation; action = $entry.Action; release = $entry.Release; manifest = $entry.Manifest; manifestSha256 = $entry.ManifestSha256
        withdrawn = @($entry.Withdrawn); previous = $data.previous; Protocol = $entry
    }
}

# ---------- 发布目录 ----------

# 发布目录：local 读写本机目录；cos 写走签名请求，回读走主地址的公开 HTTPS 匿名 GET（与客户端同一条路，不跟随重定向）。
# store.endpoint（只允许 127.0.0.1）把读写都指向本机模拟端点；-CredentialFile 只给模拟端点用一次性假密钥。
function Get-PatchStore($Env, [string] $CredentialFile = '') {
    $s = $Env.Store
    if ($s.Kind -eq 'local') { return [pscustomobject]@{ Kind = 'local'; Root = $s.Root } }
    if ($CredentialFile -and -not $s.Endpoint) { throw "另给密钥文件只用于本机模拟端点（store.endpoint）；真实桶的密钥只从 $PatchCosEnvDefault 读取" }
    [pscustomobject]@{
        Kind = 'cos'; Bucket = $s.Bucket; Region = $s.Region; Mock = [bool] $s.Endpoint
        WriteUrl = if ($s.Endpoint) { $s.Endpoint } else { "https://$($s.Bucket).cos.$($s.Region).myqcloud.com" }
        ReadUrl = if ($s.Endpoint) { $s.Endpoint } else { $Env.Main }
        CredentialFile = if ($CredentialFile) { ConvertTo-PatchPath $CredentialFile } else { $PatchCosEnvDefault }
    }
}

# 读 COS 密钥（只在内存，按文件缓存）。缺文件或缺键时只报文件路径和键名。
function Get-PatchCosCredential($Store) {
    if (-not (Get-Variable PatchCosSecrets -Scope Script -ErrorAction SilentlyContinue)) { $script:PatchCosSecrets = @{} }
    $file = $Store.CredentialFile
    if ($script:PatchCosSecrets.ContainsKey($file)) { return $script:PatchCosSecrets[$file] }
    if (-not $file -or -not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "COS 密钥文件不存在：$file（需要键 $($PatchCosKeys -join '、')）" }
    $values = @{}
    foreach ($line in [IO.File]::ReadAllLines($file)) {
        $i = $line.IndexOf('=')
        if ($i -gt 0) { $values[($line.Substring(0, $i).Trim() -replace '^export\s+', '')] = $line.Substring($i + 1).Trim().Trim('"', "'") }
    }
    $missing = @($PatchCosKeys | Where-Object { -not $values[$_] })
    if ($missing) { throw "COS 密钥文件 $file 缺少键：$($missing -join '、')" }
    $script:PatchCosSecrets[$file] = [pscustomobject]@{ Id = $values['COS_SECRET_ID']; Key = $values['COS_SECRET_KEY'] }
    $script:PatchCosSecrets[$file]
}

# 期限按文件长度放宽（#423）：至少 60 秒，按 50 KB/s 计（10 MB 约 204 秒，测试服实测约 450 KB/s）。
function Get-PatchReadTimeout([long] $Length) { [int] [math]::Max(60, [math]::Ceiling($Length / 51200)) }
function Test-PatchLongCache([string] $Value) { $Value -match 'immutable' -and $Value -match 'max-age=\d{6,}' }

function Get-PatchHttpClient {
    if (-not (Get-Variable PatchHttp -Scope Script -ErrorAction SilentlyContinue)) {
        $handler = [Net.Http.HttpClientHandler]::new(); $handler.AllowAutoRedirect = $false
        $script:PatchHttp = [Net.Http.HttpClient]::new($handler); $script:PatchHttp.Timeout = [Threading.Timeout]::InfiniteTimeSpan
    }
    $script:PatchHttp
}

# 发一个 HTTP 请求，不跟随重定向。GET、HEAD 超时重试一次；失败信息写明对象与原因（超时或连接失败），不含请求头。
# 返回状态码、响应头（键不区分大小写）与正文。
function Invoke-PatchHttp([string] $Method, [string] $Url, [string] $Key, [hashtable] $Headers = @{}, [byte[]] $Body = $null, [int] $TimeoutSec = 60) {
    $verb = @{ GET = '读取'; HEAD = '比对'; PUT = '写入'; DELETE = '删除' }[$Method]
    for ($attempt = 1; ; $attempt++) {
        $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method), $Url)
        if ($null -ne $Body) { $request.Content = [Net.Http.ByteArrayContent]::new($Body) }
        foreach ($name in $Headers.Keys) {
            if (-not $request.Headers.TryAddWithoutValidation($name, "$($Headers[$name])")) { [void] $request.Content.Headers.TryAddWithoutValidation($name, "$($Headers[$name])") }
        }
        $cts = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds($TimeoutSec))
        try {
            $response = (Get-PatchHttpClient).SendAsync($request, $cts.Token).GetAwaiter().GetResult()
            $bytes = $response.Content.ReadAsByteArrayAsync($cts.Token).GetAwaiter().GetResult()
            $h = @{}
            foreach ($pair in @($response.Headers) + @($response.Content.Headers)) { $h[$pair.Key] = $pair.Value -join ', ' }
            return [pscustomobject]@{ Status = [int] $response.StatusCode; Headers = $h; Bytes = $bytes }
        } catch {
            $timedOut = $cts.IsCancellationRequested
            if ($timedOut -and $attempt -lt 2 -and $Method -in 'GET', 'HEAD') { continue }
            $reason = if ($timedOut) { "超时（每次 $TimeoutSec 秒$(if ($Method -in 'GET', 'HEAD') { '，已重试 1 次' })）" } else { '连接失败' }
            throw "$verb $Key $reason：$($_.Exception.GetBaseException().Message)"
        } finally { $cts.Dispose(); $request.Dispose() }
    }
}

function ConvertTo-PatchCosEncoded([string] $Text) { [Uri]::EscapeDataString($Text) }

# COS 请求签名（q-sign-algorithm=sha1，见腾讯云 COS「请求签名」）：签全部请求头与查询参数，有效期从 60 秒前到 15 分钟后。
function New-PatchCosAuthorization($Credential, [string] $Method, [string] $Path, [hashtable] $Headers, [hashtable] $Query, [long] $Now) {
    $keyTime = "$($Now - 60);$($Now + 900)"
    $utf8 = [Text.UTF8Encoding]::new($false)
    $hmac = { param([string] $Key, [string] $Text) [Convert]::ToHexString([Security.Cryptography.HMACSHA1]::HashData($utf8.GetBytes($Key), $utf8.GetBytes($Text))).ToLowerInvariant() }
    # 键编码后转小写，按字节序排序（不用 Sort-Object：区域排序会忽略连字符）。
    $pairs = {
        param([hashtable] $Map)
        $encoded = @{}
        foreach ($name in $Map.Keys) { $encoded[(ConvertTo-PatchCosEncoded $name).ToLowerInvariant()] = ConvertTo-PatchCosEncoded "$($Map[$name])" }
        $names = [string[]] @($encoded.Keys); [Array]::Sort($names, [StringComparer]::Ordinal)
        @($names | ForEach-Object { [pscustomobject]@{ Name = $_; Value = $encoded[$_] } })
    }
    $q = & $pairs $Query; $h = & $pairs $Headers
    $httpString = "$($Method.ToLowerInvariant())`n$Path`n$(($q | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join '&')`n$(($h | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join '&')`n"
    $stringToSign = "sha1`n$keyTime`n$([Convert]::ToHexString([Security.Cryptography.SHA1]::HashData($utf8.GetBytes($httpString))).ToLowerInvariant())`n"
    $signature = & $hmac (& $hmac $Credential.Key $keyTime) $stringToSign
    "q-sign-algorithm=sha1&q-ak=$($Credential.Id)&q-sign-time=$keyTime&q-key-time=$keyTime&q-header-list=$(($h | ForEach-Object Name) -join ';')&q-url-param-list=$(($q | ForEach-Object Name) -join ';')&q-signature=$signature"
}

# 对桶发一个带签名的请求（写入与权限探测用）；-Anonymous 不签名。$Key 为空表示桶根。
function Invoke-PatchCos($Store, [string] $Method, [string] $Key, [hashtable] $Headers = @{}, [byte[]] $Body = $null, [hashtable] $Query = @{}, [switch] $Anonymous, [int] $TimeoutSec = 60) {
    $path = "/$Key"
    $queryText = (@($Query.Keys | Sort-Object | ForEach-Object { "$(ConvertTo-PatchCosEncoded $_)=$(ConvertTo-PatchCosEncoded "$($Query[$_])")" }) -join '&')
    $url = "$($Store.WriteUrl)$path$(if ($queryText) { "?$queryText" })"
    $send = @{} + $Headers
    if ($null -ne $Body) { $send['Content-MD5'] = [Convert]::ToBase64String([Security.Cryptography.MD5]::HashData($Body)) }
    if (-not $Anonymous) {
        $signed = @{} + $send; $signed['Host'] = ([Uri] $url).Authority
        $send['Authorization'] = New-PatchCosAuthorization (Get-PatchCosCredential $Store) $Method $path $signed $Query ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())
    }
    Invoke-PatchHttp $Method $url $(if ($Key) { $Key } else { '<桶根>' }) $send $Body $TimeoutSec
}

# 权限探测（不破坏数据）：带签名列目录、匿名 GET 桶根、对不存在的键带签名 DELETE，预期都是 403。
# DELETE 前先确认探测键不存在，存在就不发。
function Test-PatchCosPermission($Store, [string] $AbsentKey) {
    if ((Invoke-PatchHttp 'HEAD' "$($Store.ReadUrl)/$AbsentKey" $AbsentKey).Status -ne 404) { throw "探测键 $AbsentKey 已存在，不发 DELETE" }
    @(
        [pscustomobject]@{ Kind = 'list'; Name = '带签名列目录（GET Bucket）'; Status = (Invoke-PatchCos $Store 'GET' '').Status }
        [pscustomobject]@{ Kind = 'anonymous'; Name = '匿名 GET 桶根'; Status = (Invoke-PatchCos $Store 'GET' '' -Anonymous).Status }
        [pscustomobject]@{ Kind = 'delete'; Name = '带签名 DELETE 不存在的键'; Status = (Invoke-PatchCos $Store 'DELETE' $AbsentKey).Status }
    )
}

# 读一个发布对象：本机目录直接读，COS 经公开地址匿名 GET。不存在返回 $null。超时的单个文件重试一次。
# -TimeoutSec 只给测试缩短期限，默认按 -Length 计算。
function Read-PatchObject($Store, [string] $Key, [long] $Length = 0, [int] $TimeoutSec = 0) {
    $script:PatchReadKeys.Add($Key)
    if ($Store.Kind -eq 'local') {
        $path = Join-Path $Store.Root $Key
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
        return [pscustomobject]@{ Bytes = [IO.File]::ReadAllBytes($path); CacheControl = $null; ETag = $null }
    }
    $timeout = if ($TimeoutSec -gt 0) { $TimeoutSec } else { Get-PatchReadTimeout $Length }
    $response = Invoke-PatchHttp 'GET' "$($Store.ReadUrl)/$Key" $Key @{} $null $timeout
    if ($response.Status -eq 404) { return $null }
    if ($response.Status -ne 200) { throw "读取 $Key 返回 HTTP $($response.Status)" }
    [pscustomobject]@{ Bytes = $response.Bytes; CacheControl = $response.Headers['Cache-Control']; ETag = $response.Headers['ETag'] }
}

function Initialize-PatchLocalStore($Store) {
    $marker = Join-Path $Store.Root $PatchMarker
    if (Test-Path -LiteralPath $marker) { return }
    if ((Test-Path -LiteralPath $Store.Root) -and @(Get-ChildItem -LiteralPath $Store.Root -Force).Count -gt 0) { throw "不明路径：$($Store.Root) 非空且没有发布目录标记，不写入" }
    New-Item -ItemType Directory -Path $Store.Root -Force | Out-Null
    New-Item -ItemType File -Path $marker | Out-Null
}

# COS 上一个版本对象的现状：不存在、同内容（自定义元数据 sha256 相同）或不同。
function Get-PatchCosObjectState($Store, [string] $Key, [string] $Sha) {
    $head = Invoke-PatchHttp 'HEAD' "$($Store.ReadUrl)/$Key" $Key
    if ($head.Status -eq 404) { return 'absent' }
    if ($head.Status -ne 200) { throw "比对 $Key 返回 HTTP $($head.Status)" }
    if ($head.Headers['x-cos-meta-sha256'] -eq $Sha) { 'same' } else { 'different' }
}

# 不可变写入：先整批查冲突（同名不同内容 = 同号异物，一个都不写），再按序写入，release.json 最后。
# COS：HEAD 只用来决定跳过还是整批拒绝；PUT 带 x-cos-forbid-overwrite，由服务端保证不覆盖，长缓存。
# -FailAfter 只给测试模拟中断：写满 N 个文件后抛出。
function Publish-PatchObjects($Store, [Collections.Specialized.OrderedDictionary] $Objects, [int] $FailAfter = -1) {
    if ($Store.Kind -eq 'cos') {
        $sha = [ordered]@{}
        foreach ($key in $Objects.Keys) { $sha[$key] = if ($Objects[$key] -is [byte[]]) { Get-PatchSha256 $Objects[$key] } else { Get-PatchFileSha256 $Objects[$key] } }
        $state = @{}
        foreach ($key in $Objects.Keys) { $state[$key] = Get-PatchCosObjectState $Store $key $sha[$key] }
        $conflicts = @($Objects.Keys | Where-Object { $state[$_] -eq 'different' })
        if ($conflicts) { throw "同号异物：$($conflicts -join '、') 已存在且内容不同，未写入任何文件" }
        $written = 0; $same = 0
        foreach ($key in $Objects.Keys) {
            if ($state[$key] -eq 'same') { $same++; continue }
            if ($FailAfter -ge 0 -and $written -ge $FailAfter) { throw "模拟中断：已写入 $written 个文件" }
            # 不写成 if 表达式：表达式输出会把字节数组拆开。
            $bytes = $Objects[$key]
            if ($bytes -isnot [byte[]]) { $bytes = [IO.File]::ReadAllBytes($bytes) }
            $headers = @{ 'Cache-Control' = $PatchImmutableCache; 'Content-Type' = 'application/octet-stream'; 'x-cos-forbid-overwrite' = 'true'; 'x-cos-meta-sha256' = $sha[$key] }
            $put = Invoke-PatchCos $Store 'PUT' $key $headers $bytes -TimeoutSec (Get-PatchReadTimeout $bytes.Length)
            if ($put.Status -eq 409) {
                if ((Get-PatchCosObjectState $Store $key $sha[$key]) -ne 'same') { throw "同号异物：$key 在本次上传期间被写入不同内容" }
                $same++; continue
            }
            if ($put.Status -ne 200) { throw "写入 $key 返回 HTTP $($put.Status)" }
            $written++
        }
        return [pscustomobject]@{ Written = $written; Same = $same }
    }

    Initialize-PatchLocalStore $Store
    $conflicts = @(foreach ($key in $Objects.Keys) {
        $path = Join-Path $Store.Root $key
        if (Test-Path -LiteralPath $path) {
            $hash = if ($Objects[$key] -is [byte[]]) { Get-PatchSha256 $Objects[$key] } else { Get-PatchFileSha256 $Objects[$key] }
            if ((Get-PatchFileSha256 $path) -ne $hash) { $key }
        }
    })
    if ($conflicts) { throw "同号异物：$($conflicts -join '、') 已存在且内容不同，未写入任何文件" }
    $written = 0; $same = 0
    foreach ($key in $Objects.Keys) {
        $path = Join-Path $Store.Root $key
        if (Test-Path -LiteralPath $path) { $same++; continue }
        if ($FailAfter -ge 0 -and $written -ge $FailAfter) { throw "模拟中断：已写入 $written 个文件" }
        New-Item -ItemType Directory -Path (Split-Path $path) -Force | Out-Null
        $part = "$path.part"
        if ($Objects[$key] -is [byte[]]) { [IO.File]::WriteAllBytes($part, $Objects[$key]) } else { Copy-Item -LiteralPath $Objects[$key] -Destination $part -Force }
        [IO.File]::Move($part, $path, $false)
        $written++
    }
    [pscustomobject]@{ Written = $written; Same = $same }
}

# 上传一个已通过预览的版本：版本文件按路径序，签名清单最后。
function Invoke-PatchUpload($Plan, $Store, [string] $KeyFile, [int] $FailAfter = -1) {
    $objects = [ordered]@{}
    foreach ($file in $Plan.Payload.files) { $objects["$($Plan.Layout.ReleaseKey)/$($file.path)"] = Join-Path $Plan.Source $file.path }
    $objects[$Plan.Layout.ManifestKey] = New-PatchEnvelope $Plan.PayloadBytes $KeyFile $Plan.Env.PublicKey
    Publish-PatchObjects $Store $objects $FailAfter
}

# 入口比较后替换：当前入口的 sha256 必须仍是本次操作开始时读到的那份（或都不存在），否则视为并发切换，不写。
# COS 的 PUT 不理会 If-Match、If-None-Match（#448 在真实桶实测：错 ETag 照样覆盖），所以用本机发布锁加写前比对：
# 锁内回读入口比对摘要再写；入口原本不存在时 PUT 带 x-cos-forbid-overwrite，由服务端保证不覆盖别人先写的入口。
function Set-PatchEntry($Store, [string] $Key, [byte[]] $Bytes, [string] $Expected) {
    if ($Store.Kind -eq 'cos') {
        $lock = Join-Path ([IO.Path]::GetTempPath()) ('dgame-patch-entry-' + (Get-PatchSha256 (Get-PatchUtf8 "$($Store.WriteUrl)/$Key")).Substring(0, 16) + '.lock')
        $handle = $null
        for ($i = 0; $i -lt 50 -and -not $handle; $i++) {
            try { $handle = [IO.FileStream]::new($lock, 'OpenOrCreate', 'Write', 'None', 1, 'DeleteOnClose') } catch [IO.IOException] { Start-Sleep -Milliseconds 200 }
        }
        if (-not $handle) { throw "入口被占用：本机另一次发布持有 $lock" }
        try {
            $current = Read-PatchObject $Store $Key
            $now = if ($current) { Get-PatchSha256 $current.Bytes } else { 'absent' }
            if ($now -ne $Expected) { throw "并发切换：入口在本次操作期间已变化（现为 $now），未切换" }
            $headers = @{ 'Cache-Control' = $PatchEntryCache; 'Content-Type' = 'application/json'; 'x-cos-meta-sha256' = Get-PatchSha256 $Bytes }
            if ($Expected -eq 'absent') { $headers['x-cos-forbid-overwrite'] = 'true' }
            [void] (Get-PatchCosCredential $Store) # 缺密钥在发请求之前就报，不算状态未知
            try { $put = Invoke-PatchCos $Store 'PUT' $Key $headers $Bytes }
            catch { throw "状态未知：$($_.Exception.Message)；先 -Action Status 查询真实状态，不要重放本命令" }
            if ($put.Status -eq 409) { throw '并发切换：入口在本次操作期间已被创建，未切换' }
            if ($put.Status -ge 500) { throw "状态未知：写入入口返回 HTTP $($put.Status)，可能已写入；先 -Action Status 查询真实状态，不要重放本命令" }
            if ($put.Status -ne 200) { throw "写入入口返回 HTTP $($put.Status)，未切换" }
        } finally { $handle.Dispose() }
        return
    }
    Initialize-PatchLocalStore $Store
    $lock = Join-Path $Store.Root '.entry.lock'
    $handle = $null
    for ($i = 0; $i -lt 50 -and -not $handle; $i++) {
        try { $handle = [IO.File]::Open($lock, 'CreateNew', 'Write', 'None') } catch [IO.IOException] { Start-Sleep -Milliseconds 200 }
    }
    if (-not $handle) { throw "入口被占用：$lock" }
    try {
        $path = Join-Path $Store.Root $Key
        $current = if (Test-Path -LiteralPath $path) { Get-PatchFileSha256 $path } else { 'absent' }
        if ($current -ne $Expected) { throw "并发切换：入口在本次操作期间已变化（现为 $current），未切换" }
        New-Item -ItemType Directory -Path (Split-Path $path) -Force | Out-Null
        [IO.File]::WriteAllBytes("$path.part", $Bytes)
        [IO.File]::Move("$path.part", $path, $true)
    } finally { $handle.Dispose(); Remove-Item -LiteralPath $lock -Force }
}

# ---------- 步骤 ----------

function Read-PatchCurrentEntry($Env, $Store, $Settings) {
    $key = (Get-PatchLayout $Env $Settings '').EntryKey
    $object = Read-PatchObject $Store $key
    if (-not $object) { return [pscustomobject]@{ Exists = $false; Sha = 'absent'; Generation = 0L; Entry = $null; CacheControl = $null } }
    $entry = Read-PatchEntry $object.Bytes $Env $Settings $Env.Main
    [pscustomobject]@{ Exists = $true; Sha = Get-PatchSha256 $object.Bytes; Generation = [long] $entry.generation; Entry = $entry; CacheControl = $object.CacheControl }
}

function Get-PatchVerifyRecordPath($Env, [string] $Release) { Join-Path $Env.StageRoot "$($Env.Alias)/$Release/verify.json" }
function Get-PatchStoreId($Store) { if ($Store.Kind -eq 'cos') { $Store.Bucket } else { "local:$($Store.Root)" } }
function Format-PatchTime([long] $Unix) { [DateTimeOffset]::FromUnixTimeSeconds($Unix).ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss') }

# 可复用的 Verify 记录：同环境别名、同桶、同发布号，且在时效内。不能复用时 Record 为空，Reason 写明原因。
function Get-PatchVerifyRecord($Env, $Store, [string] $Release) {
    $path = Get-PatchVerifyRecordPath $Env $Release
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return [pscustomobject]@{ Record = $null; Reason = '没有 Verify 记录' } }
    try {
        $record = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
        $same = $record.alias -eq $Env.Alias -and $record.bucket -eq (Get-PatchStoreId $Store) -and $record.release -eq $Release -and "$($record.manifestSha256)" -match '^[0-9a-f]{64}$'
        $age = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() - [long] $record.time
    } catch { return [pscustomobject]@{ Record = $null; Reason = 'Verify 记录损坏' } }
    if (-not $same) { return [pscustomobject]@{ Record = $null; Reason = 'Verify 记录不是本环境、本桶的这个发布号' } }
    if ($age -lt 0 -or $age -gt $PatchVerifyReuseSeconds) { return [pscustomobject]@{ Record = $null; Reason = "Verify 记录已过时效（$(Format-PatchTime $record.time)）" } }
    [pscustomobject]@{ Record = $record; Reason = '' }
}

# 从发布目录回读一个版本：清单由 PatchProtocol 判定（验签、归属、宿主、文件表），发布端再查每个文件的长度与摘要，COS 另查缓存策略。
# 通过后写 Verify 记录（<stageRoot>/<别名>/<发布号>/verify.json），不通过时删掉旧记录。
function Invoke-PatchVerify($Env, $Store, $Settings, [string] $Release) {
    $layout = Get-PatchLayout $Env $Settings $Release
    $record = Get-PatchVerifyRecordPath $Env $Release
    $problems = [Collections.Generic.List[string]]::new()
    $fail = { Remove-Item -LiteralPath $record -Force -ErrorAction SilentlyContinue; [pscustomobject]@{ Ok = $false; Problems = $problems; ManifestSha = ''; Files = 0 } }
    $object = Read-PatchObject $Store $layout.ManifestKey
    if (-not $object) { $problems.Add("缺件：release.json（上传未完成或被中断）"); return & $fail }
    $scope = New-PatchScope $Env $Settings
    try { $checked = Invoke-PatchProtocol { [DGame.Patch.PatchProtocol]::ReadVerifiedRelease($object.Bytes, $scope, $Release) } }
    catch { $problems.Add("$($_.Exception.Message)"); return & $fail }
    foreach ($file in $checked.Files) {
        $read = Read-PatchObject $Store "$($layout.ReleaseKey)/$($file.Path)" $file.Length
        if (-not $read) { $problems.Add("缺件：$($file.Path)"); continue }
        if ($read.Bytes.Length -ne $file.Length -or (Get-PatchSha256 $read.Bytes) -ne $file.Sha256) { $problems.Add("摘要错误：$($file.Path)") }
        if ($Store.Kind -eq 'cos' -and -not (Test-PatchLongCache $read.CacheControl)) { $problems.Add("缓存策略：$($file.Path) 不是 immutable 长缓存（$($read.CacheControl)）") }
    }
    if ($Store.Kind -eq 'cos' -and -not (Test-PatchLongCache $object.CacheControl)) { $problems.Add("缓存策略：release.json 不是 immutable 长缓存（$($object.CacheControl)）") }
    if ($problems.Count -gt 0) { return & $fail }
    $sha = Get-PatchSha256 $object.Bytes
    New-Item -ItemType Directory -Path (Split-Path $record) -Force | Out-Null
    [ordered]@{ alias = $Env.Alias; bucket = Get-PatchStoreId $Store; release = $Release; manifestSha256 = $sha; time = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() } |
        ConvertTo-Json | Set-Content -LiteralPath $record -Encoding utf8NoBOM
    [pscustomobject]@{ Ok = $true; Problems = $problems; ManifestSha = $sha; Files = $checked.Files.Count; Record = $record }
}

# 切入口前核验目标版本：时效内有同一清单摘要的 Verify 记录时，只重读清单交 PatchProtocol 判定；否则整版重新核验。
# 返回清单摘要与说明（复用还是整版核验、原因）。
function Confirm-PatchTarget($Env, $Store, $Settings, [string] $Release) {
    $reuse = Get-PatchVerifyRecord $Env $Store $Release
    $reason = $reuse.Reason
    if ($reuse.Record) {
        $object = Read-PatchObject $Store (Get-PatchLayout $Env $Settings $Release).ManifestKey
        $sha = if ($object) { Get-PatchSha256 $object.Bytes } else { 'absent' }
        if ($sha -eq $reuse.Record.manifestSha256) {
            $scope = New-PatchScope $Env $Settings
            try { Invoke-PatchProtocol { [DGame.Patch.PatchProtocol]::ReadVerifiedRelease($object.Bytes, $scope, $Release) } | Out-Null }
            catch { throw "目标版本 $Release 未通过回读核验，不切入口：$($_.Exception.Message)" }
            return [pscustomobject]@{ ManifestSha = $sha; Note = "复用 Verify 结果（$(Format-PatchTime $reuse.Record.time)，清单摘要 $($sha.Substring(0, 16))）" }
        }
        $reason = '清单摘要与 Verify 记录不同'
    }
    $verify = Invoke-PatchVerify $Env $Store $Settings $Release
    if (-not $verify.Ok) { throw "目标版本 $Release 未通过回读核验，不切入口：$($verify.Problems -join '；')" }
    [pscustomobject]@{ ManifestSha = $verify.ManifestSha; Note = "整版核验 $($verify.Files) 个文件（$reason）" }
}

# 切入口（发布或撤回共用）：读当前入口并验签 → 代次必须是当前 +1 → 核验目标版本（时效内复用 Verify 结果）→ 比较后替换 → 回读确认。
# -BeforeCommit / -AfterCommit 只给测试注入并发与超时。
function Invoke-PatchSwitch($Env, $Store, $Settings, [string] $Release, [long] $Generation, [string] $KeyFile,
    [ValidateSet('publish', 'withdraw')] [string] $Action = 'publish', [scriptblock] $BeforeCommit = $null, [scriptblock] $AfterCommit = $null) {
    $current = Read-PatchCurrentEntry $Env $Store $Settings
    if ($Generation -ne $current.Generation + 1) { throw "代次不符：当前入口代次 $($current.Generation)，本次只能写 $($current.Generation + 1)（收到 $Generation）；先 -Action Status 确认真实状态" }
    $withdrawn = [Collections.Generic.List[string]]::new()
    if ($current.Exists) { foreach ($r in @($current.Entry.withdrawn)) { if ($r) { $withdrawn.Add("$r") } } }
    if ($Action -eq 'publish') {
        if ($withdrawn -contains $Release) { throw "发布号 $Release 已撤回，不能再切入；换新发布号" }
        if ($Release -eq 'builtin') { throw '回到内置基线用 -Action Withdraw -Release builtin' }
    } else {
        if (-not $current.Exists) { throw '没有入口可撤回' }
        if ($current.Entry.release -eq $Release) { throw "入口已指向 $Release" }
        if ($current.Entry.release -ne 'builtin' -and $withdrawn -notcontains $current.Entry.release) { $withdrawn.Add("$($current.Entry.release)") }
        $withdrawn.Remove($Release) | Out-Null
    }
    $manifest = $null; $manifestSha = $null; $note = ''
    if ($Release -ne 'builtin') {
        $confirm = Confirm-PatchTarget $Env $Store $Settings $Release
        $manifest = "releases/$Release/release.json"; $manifestSha = $confirm.ManifestSha; $note = $confirm.Note
    }
    $payload = [ordered]@{
        schema = 1; kind = 'entry'; channel = $Env.Channel; environment = $Env.Environment; platform = $PatchPlatform
        generation = $Generation; action = $Action; release = $Release; manifest = $manifest; manifestSha256 = $manifestSha
        withdrawn = @($withdrawn | Sort-Object)
        previous = if ($current.Exists) { [ordered]@{ generation = $current.Generation; release = $current.Entry.release } } else { $null }
    }
    $bytes = New-PatchEnvelope (Get-PatchUtf8 ($payload | ConvertTo-Json -Depth 6)) $KeyFile $Env.PublicKey
    if ($BeforeCommit) { & $BeforeCommit }
    $key = (Get-PatchLayout $Env $Settings '').EntryKey
    Set-PatchEntry $Store $key $bytes $current.Sha
    try {
        if ($AfterCommit) { & $AfterCommit }
        $readback = Read-PatchObject $Store $key
        $confirmed = $readback -and (Get-PatchSha256 $readback.Bytes) -eq (Get-PatchSha256 $bytes)
    } catch { $confirmed = $false }
    if (-not $confirmed) { throw "状态未知：入口已提交但回读未确认；先 -Action Status 查询真实状态，不要重放本命令" }
    [pscustomobject]$payload | Add-Member -NotePropertyName VerifyNote -NotePropertyValue $note -PassThru
}
