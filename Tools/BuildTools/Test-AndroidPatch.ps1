param(
    # B1 已有 Android 构建物（YooAsset 版本目录）；不存在时跳过该组核对。
    [string] $B1Source = (Join-Path $HOME '.dgame-invite/client/bundles/Android/DefaultPackage/b1-282-main')
)

# 签名发布清单的隔离测试（#295），含客户端 PatchProtocol.cs 读发布端产物的协议一致（#297）：只用系统临时目录下的隔离发布目录、受控模拟构建物和一次性测试密钥，
# 不读真实私钥、不连测试服、不改仓库。每项输出 PASS/FAIL，结束时删除临时目录。退出码：0 全部通过；1 有失败。
. (Join-Path $PSScriptRoot 'Patch/AndroidPatch.Common.ps1')
$settings = Read-PatchUnitySettings
$work = Join-Path ([IO.Path]::GetTempPath()) ('dgame-patch-test-' + [Guid]::NewGuid().ToString('N'))
$script:failed = 0

function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    $line = if ($Detail) { "$Name：$Detail" } else { $Name }
    if ($Ok) { "PASS $line" } else { "FAIL $line"; $script:failed++ }
}
function Has($Problems, [string] $Pattern) { @($Problems | Where-Object { "$_" -like $Pattern }).Count -gt 0 }
function Expect-Throw([string] $Name, [scriptblock] $Block, [string] $Pattern) {
    try { & $Block | Out-Null; Check $Name $false '没有拒绝' }
    catch { Check $Name ($_.Exception.Message -like $Pattern) $_.Exception.Message }
}

function New-Sample([string] $BuildRoot, [string] $Release, [string] $Seed = 'a', [string] $AotSeed = 'aot', [string[]] $ExtraDll = @(), [int] $Target = $PatchAndroidTarget) {
    New-PatchSample $settings $BuildRoot $Release $Seed $AotSeed $ExtraDll $Target
}

function New-Key([string] $Name) {
    $rsa = [Security.Cryptography.RSA]::Create(3072)
    Set-Content -LiteralPath (Join-Path $work "$Name.pem") -Value $rsa.ExportPkcs8PrivateKeyPem() -NoNewline
    Set-Content -LiteralPath (Join-Path $work "$Name.public.xml") -Value $rsa.ToXmlString($false) -NoNewline
    Join-Path $work "$Name.pem"
}

try {
    New-Item -ItemType Directory -Path $work | Out-Null
    $testKey = New-Key 'test'
    $otherKey = New-Key 'other'
    $build = Join-Path $work 'build'
    $base = New-Sample (Join-Path $work 'base') 'base-r0' 'base'
    # 底包快照（Build-InviteAndroid 冻结时写）：只记本用例要核对的 playVersion，与候选相同。
    $frozen = Join-Path $work 'frozen'
    function Set-BaseSnapshot($Snapshot) {
        New-Item -ItemType Directory -Path (Join-Path $frozen 'base-r0') -Force | Out-Null
        $Snapshot | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $frozen 'base-r0/snapshot.json') -Encoding utf8NoBOM
    }
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0'; playVersion = Get-PatchPlayVersion })
    $sources = @('http://patch.test.invalid:21090', 'http://192.0.2.20:21090')
    function Environment([string] $Channel, [string] $Store, [bool] $Fault = $false, [string] $Main = $sources[0]) {
        [ordered]@{ channel = $Channel; environment = 'invite-test'; main = $Main; fallback = $sources[1]
            store = @{ kind = 'local'; path = (Join-Path $work $Store) }; buildRoot = $build; base = $base; development = $false; faultDrill = $Fault }
    }
    $envFile = Join-Path $work 'environments.json'
    [ordered]@{
        allowedSources = $sources; stageRoot = (Join-Path $work 'stage'); publicKey = 'test.public.xml'
        environments = [ordered]@{
            't-qa' = Environment 'qa' 'store'
            't-fault' = Environment 'qa-fault' 'store-fault' $true
            't-rogue' = Environment 'qa' 'store-rogue' $false 'http://rogue.test.invalid:21090'
            't-inrepo' = (Environment 'qa' 'x') | ForEach-Object { $_.store = @{ kind = 'local'; path = (Join-Path $PatchRepo '.agents/runs/patch-store') }; $_ }
            't-nested' = (Environment 'qa' 'x') | ForEach-Object { $_.store = @{ kind = 'local'; path = (Join-Path $build 'store') }; $_ }
            't-faultqa' = Environment 'qa' 'store-x' $true
        }
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $envFile
    $qa = Read-PatchEnvironment $envFile 't-qa'
    $store = Get-PatchStore $qa
    function Plan([string] $Release, [string] $Source = '', $Env = $qa, [string] $Fault = '') { New-PatchPlan $Env $settings $Release $Source $Fault -AllowDirty -FrozenRoot $frozen }

    '== 可信投放：清单还原'
    $s1 = New-Sample $build 'r1' 'r1'
    $p1 = Plan 'r1'
    $m = $p1.Payload
    Check '隔离样例通过预览' ($p1.Problems.Count -eq 0) ($p1.Problems -join '；')
    Check '清单还原提交、环境、平台' ($m.commit -match '^[0-9a-f]{40}$' -and $m.environment -eq 'invite-test' -and $m.channel -eq 'qa' -and $m.platform -eq 'Android')
    Check '清单还原两端宿主' ($m.host.client.applicationId -and $m.host.client.versionCode -gt 0 -and $m.host.server.implementation -match '^[0-9a-f]{40}$')
    Check '清单还原协议、规则、配置' ($m.protocol.outer -and $m.protocol.inner -and $m.rules.playVersion -like 'merge-*' -and $m.config.serverBinary -and @($m.config.files).Count -eq 2)
    Check 'DLL 按加载清单收集：热更 5、AOT 11，顺序同 UpdateSettings' (
        (@($m.dlls.hotUpdate | ForEach-Object { $_.name }) -join ',') -eq ($settings.HotUpdate -join ',') -and
        (@($m.dlls.aotMeta | ForEach-Object { $_.name }) -join ',') -eq ($settings.AotMeta -join ',') -and
        @($m.dlls.hotUpdate).Count -eq 5 -and @($m.dlls.aotMeta).Count -eq 11) "$(@($m.dlls.hotUpdate).Count) + $(@($m.dlls.aotMeta).Count)"
    Check '清单列出每个对外文件的长度与摘要' (@($m.files).Count -eq $p1.SourceInfo.Bundles + 3 -and @($m.files | Where-Object { $_.sha256 -notmatch '^[0-9a-f]{64}$' }).Count -eq 0) "$(@($m.files).Count) 个"
    Check '同一输入清单逐字节相同（预览与上传可比对）' ((Get-PatchSha256 (Plan 'r1').PayloadBytes) -eq (Get-PatchSha256 $p1.PayloadBytes))

    '== 拒绝投放：缺件、错批、错平台、额外可执行文件、故障包'
    $variant = { param($Name, $Seed = 'v') New-Sample (Join-Path $work "v-$Name") "r-$Name" $Seed }
    $d = & $variant 'missing'; Remove-Item (Get-ChildItem $d -Filter '*gamelogic*' | Select-Object -First 1).FullName
    Check '缺件' (Has (Plan 'r-missing' $d).Problems '缺件：*')
    $d = & $variant 'batch'; $other = & $variant 'batch2' 'w'
    $victim = Get-ChildItem $d -Filter '*tbgameconfig*' | Select-Object -First 1
    [IO.File]::WriteAllBytes($victim.FullName, [IO.File]::ReadAllBytes((Get-ChildItem $other -Filter '*tbgameconfig*' | Select-Object -First 1).FullName))
    Check '错批：文件来自另一批' (Has (Plan 'r-batch' $d).Problems '错批：*')
    $d = & $variant 'version'; Set-Content (Join-Path $d "$($settings.PackageName).version") 'r-other' -NoNewline
    Check '错批：版本文件不是本发布号' (Has (Plan 'r-version' $d).Problems '错批：*')
    $d = New-Sample (Join-Path $work 'v-ios') 'r-ios' 'v' -Target 9
    Check '错平台：构建报告不是 Android' (Has (Plan 'r-ios' $d).Problems '错平台：*')
    $d = Join-Path $work 'v-path/iOS/DefaultPackage/r-path'; New-Item -ItemType Directory $d -Force | Out-Null
    Copy-Item (Join-Path (& $variant 'path0') '*') $d
    Check '错平台：构建目录不在 Android 下' (Has (Plan 'r-path' $d).Problems '错平台：*')
    $d = & $variant 'so'; Set-Content (Join-Path $d 'libpatch.so') 'x'
    Check '意外额外可执行文件：目录里多出 .so' (Has (Plan 'r-so' $d).Problems '意外额外可执行文件：libpatch.so')
    $d = New-Sample (Join-Path $work 'v-extra') 'r-extra' 'v' -ExtraDll 'Assembly-CSharp.dll', 'YooAsset.dll'
    $problems = (Plan 'r-extra' $d).Problems
    Check '意外额外可执行文件：清单外 DLL 进了资源包' ((Has $problems '*Assembly-CSharp.dll 不在加载清单*') -and (Has $problems '*YooAsset.dll 不在加载清单*'))
    $d = & $variant 'aot' ; $d2 = New-Sample (Join-Path $work 'v-aot2') 'r-aot2' 'v' 'aot-rebuilt'
    Check 'AOT 元数据与底包不同' (Has (Plan 'r-aot2' $d2).Problems 'AOT 元数据与底包不同*')
    $noBase = $qa.PSObject.Copy(); $noBase.Base = ''
    Check '底包未冻结时阻止' (Has (New-PatchPlan $noBase $settings 'r1' $s1 -AllowDirty -FrozenRoot $frozen).Problems '底包未冻结*')
    Check '普通发布拒绝故障包' (Has (Plan 'r1' '' $qa 'dll-load').Problems '普通发布拒绝故障包*')
    $fault = Read-PatchEnvironment $envFile 't-fault'
    $pf = New-PatchPlan $fault $settings 'r1' $s1 'dll-load' -AllowDirty -FrozenRoot $frozen
    Check '演练渠道可带受控故障样例' ($pf.Problems.Count -eq 0 -and $pf.Payload.drill.fault -eq 'dll-load') ($pf.Problems -join '；')
    Check '普通渠道不能开故障演练' (Has (Read-PatchEnvironment $envFile 't-faultqa').Problems '故障演练只能用独立渠道*')

    '== B2 不改规则：候选 PlayVersion 与底包快照比对'
    $play = Get-PatchPlayVersion
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0'; playVersion = 'merge-base-rules' })
    $changed = (Plan 'r1').Problems
    Check '规则与底包不同时阻止，写明两个值' ((Has $changed "规则改动：候选 PlayVersion $play 与底包 base-r0 的 merge-base-rules 不同*") -and (Has $changed '*-AllowRuleChange*')) ($changed -join '；')
    $allowed = New-PatchPlan $qa $settings 'r1' $s1 -AllowDirty -FrozenRoot $frozen -AllowRuleChange
    Check 'B3 显式 -AllowRuleChange 放行' ($allowed.Problems.Count -eq 0) ($allowed.Problems -join '；')
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0' })
    Check '旧快照没有 playVersion 时按无法核对阻止' (Has (Plan 'r1').Problems '规则改动无法核对：底包 base-r0 的快照没有记 playVersion*')
    Remove-Item -LiteralPath (Join-Path $frozen 'base-r0/snapshot.json')
    Check '底包快照不存在时按无法核对阻止' (Has (Plan 'r1').Problems '规则改动无法核对：底包 base-r0 的快照不存在*')
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0'; playVersion = $play })
    Check '规则与底包相同时放行' ((Plan 'r1').Problems.Count -eq 0) ((Plan 'r1').Problems -join '；')

    '== 地址、版本号与目录'
    $layout = Get-PatchLayout $qa $settings 'r1'
    Check '请求根与 APK 约定一致：<地址>/<projectName>/Android/<渠道>' ($layout.EntryKey -eq "$($settings.ProjectName)/Android/qa/entry.json" -and $layout.ReleaseKey -eq "$($settings.ProjectName)/Android/qa/releases/r1") $layout.ReleaseKey
    Check '请求文件名与 YooAsset 一致' (($layout.RequestFiles -join ',') -eq "DefaultPackage.version,DefaultPackage_r1.hash,DefaultPackage_r1.bytes" -and @($m.files.path) -contains 'DefaultPackage_r1.bytes')
    Check '主备地址都在核准来源内，同一组键' ($qa.Problems.Count -eq 0 -and $qa.AllowedSources -contains $qa.Fallback)
    Check '未授权来源的环境被拒绝' (Has (Read-PatchEnvironment $envFile 't-rogue').Problems '未授权来源：*')
    $manual = $settings.PSObject.Copy(); $manual.VersionMode = 1
    Check '手动版本模式（请求根随版本号变）被拒绝' (Has (New-PatchPlan $qa $manual 'r1' $s1 -AllowDirty -FrozenRoot $frozen).Problems '*手动版本模式*')
    $slot = (Get-Date).ToString('yyyy-MM-dd') + '-' + ((Get-Date).Hour * 6 + [int][Math]::Floor((Get-Date).Minute / 10))
    Check '同一时间段的自动版本号被拒绝（再次构建不撞号）' (Has (Plan $slot).Problems '*自动时间段号*') $slot
    $d = & $variant 'mismatch'; Rename-Item $d 'r-renamed'
    Check '人工版本号与构建路径不一致被拒绝' (Has (Plan 'r-mismatch' (Join-Path (Split-Path $d) 'r-renamed')).Problems '构建路径与版本号不一致*')
    New-Item -ItemType Directory (Join-Path $build 'Android/DefaultPackage/r-occupied') -Force | Out-Null
    Check '构建输出目录已有同号版本时拒绝（意外覆盖）' (Has (Plan 'r-occupied' $s1).Problems '意外覆盖：*')
    Check '发布目录在仓库内（在用目录）被拒绝' (Has (Read-PatchEnvironment $envFile 't-inrepo').Problems '在用目录：*')
    Check '发布目录在构建输出里被拒绝' (Has (Read-PatchEnvironment $envFile 't-nested').Problems '发布目录与构建输出目录互相包含*')
    $foreign = Join-Path $work 'foreign'; New-Item -ItemType Directory $foreign | Out-Null; Set-Content (Join-Path $foreign 'keep.txt') 'x'
    Expect-Throw '非空且无标记的目录不写入（不明路径）' { Publish-PatchObjects ([pscustomobject]@{ Kind = 'local'; Root = $foreign }) ([ordered]@{ 'a' = [byte[]] @(1) }) } '不明路径：*'

    '== 上传、回读、切换分步'
    Expect-Throw '上传中断后不能切入口' {
        try { Invoke-PatchUpload $p1 $store $testKey 3 } catch { }
        Invoke-PatchSwitch $qa $store $settings 'r1' 1 $testKey
    } '*未通过回读核验*缺件：release.json*'
    Check '中断后入口仍未投放' (-not (Read-PatchCurrentEntry $qa $store $settings).Exists)
    $r = Invoke-PatchUpload $p1 $store $testKey
    Check '续传补齐，已写文件跳过' ($r.Same -eq 3 -and $r.Written -eq @($m.files).Count - 2) "新写 $($r.Written)，跳过 $($r.Same)"
    Check '回读核验通过' (Invoke-PatchVerify $qa $store $settings 'r1').Ok
    $tamper = Join-Path $store.Root "$($layout.ReleaseKey)/$($m.files[3].path)"
    $saved = [IO.File]::ReadAllBytes($tamper); [IO.File]::WriteAllBytes($tamper, (Get-PatchUtf8 'tampered'))
    $v = Invoke-PatchVerify $qa $store $settings 'r1'
    Check '摘要错误被回读核验发现' ((-not $v.Ok) -and (Has $v.Problems '摘要错误：*'))
    Expect-Throw '摘要错误时不切入口' { Invoke-PatchSwitch $qa $store $settings 'r1' 1 $testKey } '*未通过回读核验*'
    [IO.File]::WriteAllBytes($tamper, $saved)
    $e1 = Invoke-PatchSwitch $qa $store $settings 'r1' 1 $testKey
    Check '切换到代次 1' ($e1.generation -eq 1 -and $e1.release -eq 'r1' -and $e1.manifestSha256)
    Expect-Throw '旧代次号的切换被拒绝' { Invoke-PatchSwitch $qa $store $settings 'r1' 1 $testKey } '代次不符*'

    $s1b = New-Sample (Join-Path $work 'b') 'r1' 'r1-again'
    Expect-Throw '同号异物：同一发布号再次上传不同内容' { Invoke-PatchUpload (Plan 'r1' $s1b) $store $testKey } '同号异物：*'
    Check '不可变目录未被覆盖' ((Invoke-PatchVerify $qa $store $settings 'r1').Ok)
    Check '同内容重复上传只跳过' ((Invoke-PatchUpload $p1 $store $testKey).Written -eq 0)

    $s2 = New-Sample $build 'r2' 'r2'
    Invoke-PatchUpload (Plan 'r2') $store $testKey | Out-Null
    $s3 = New-Sample $build 'r3' 'r3'
    Invoke-PatchUpload (Plan 'r3') $store $testKey | Out-Null
    $entryKey = $layout.EntryKey
    Expect-Throw '并发切换导致代次变化时放弃' {
        Invoke-PatchSwitch $qa $store $settings 'r2' 2 $testKey -BeforeCommit { Invoke-PatchSwitch $qa $store $settings 'r3' 2 $testKey | Out-Null }
    } '并发切换：*'
    $now = Read-PatchCurrentEntry $qa $store $settings
    Check '并发时只有先提交的那次生效' ($now.Generation -eq 2 -and $now.Entry.release -eq 'r3') "代次 $($now.Generation) → $($now.Entry.release)"
    Expect-Throw '提交后回读超时报状态未知' {
        Invoke-PatchSwitch $qa $store $settings 'r2' 3 $testKey -AfterCommit { throw 'timeout' }
    } '状态未知：*'
    $now = Read-PatchCurrentEntry $qa $store $settings
    Check '超时后先查真实状态：已切到代次 3' ($now.Generation -eq 3 -and $now.Entry.release -eq 'r2')
    Expect-Throw '超时后重放同一命令被拒绝' { Invoke-PatchSwitch $qa $store $settings 'r2' 3 $testKey } '代次不符*'

    '== 入口验签：旧代次、错签名、错渠道、未授权来源'
    $entryBytes = [IO.File]::ReadAllBytes((Join-Path $store.Root $entryKey))
    $oldBytes = New-PatchEnvelope (Get-PatchUtf8 ([ordered]@{ schema = 1; kind = 'entry'; channel = 'qa'; environment = 'invite-test'; platform = 'Android'; generation = 1; action = 'publish'; release = 'r1'; manifest = 'releases/r1/release.json'; manifestSha256 = $e1.manifestSha256; withdrawn = @(); previous = $null } | ConvertTo-Json)) $testKey $qa.PublicKey
    Expect-Throw '旧代次重放被拒绝' { Test-PatchEntry $oldBytes $qa $sources[0] 3 } '旧代次重放：*'
    Check '当前代次可通过' ((Test-PatchEntry $entryBytes $qa $sources[1] 3).generation -eq 3)
    $wrongKey = $qa.PSObject.Copy(); $wrongKey.PublicKey = Join-Path $work 'other.public.xml'
    Expect-Throw '错签名：不是可信公钥签的' { Test-PatchEntry $entryBytes $wrongKey $sources[0] } '验签失败：签名密钥*'
    $envelope = [Text.Encoding]::UTF8.GetString($entryBytes) | ConvertFrom-Json
    $forged = [Convert]::ToBase64String((Get-PatchUtf8 ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($envelope.payload)).Replace('"r2"', '"r9"'))))
    $envelope.payload = $forged
    Expect-Throw '错签名：改了内容' { Test-PatchEntry (Get-PatchUtf8 ($envelope | ConvertTo-Json -Compress)) $qa $sources[0] } '验签失败：签名与内容不符'
    Expect-Throw '错签名：私钥与公钥不配对时拒绝签名' { New-PatchEnvelope (Get-PatchUtf8 '{}') $otherKey $qa.PublicKey } '*不配对*'
    Expect-Throw '错渠道被拒绝' { Test-PatchEntry $entryBytes $fault $sources[0] } '错渠道：*'
    Expect-Throw '未授权来源被拒绝' { Test-PatchEntry $entryBytes $qa 'http://rogue.test.invalid:21090' } '未授权来源：*'

    '== 撤回'
    $w = Invoke-PatchSwitch $qa $store $settings 'r1' 4 $testKey 'withdraw'
    $now = Read-PatchCurrentEntry $qa $store $settings
    Check '撤回以更高代次指向已保留版本' ($now.Generation -eq 4 -and $now.Entry.action -eq 'withdraw' -and $now.Entry.release -eq 'r1' -and @($now.Entry.withdrawn) -contains 'r2') "代次 4 → r1，已撤回 [$($now.Entry.withdrawn -join ', ')]"
    Check '撤回后新旧版本文件都保留' ((Invoke-PatchVerify $qa $store $settings 'r2').Ok -and (Invoke-PatchVerify $qa $store $settings 'r3').Ok)
    Expect-Throw '已撤回的发布号不能再切入' { Invoke-PatchSwitch $qa $store $settings 'r2' 5 $testKey } '*已撤回*'
    $b = Invoke-PatchSwitch $qa $store $settings 'builtin' 5 $testKey 'withdraw'
    Check '可撤回到 APK 内置基线' ($b.release -eq 'builtin' -and $null -eq $b.manifest -and @($b.withdrawn) -contains 'r1')
    Check '入口始终只有一份，发布目录有标记' ((Test-Path (Join-Path $store.Root $PatchMarker)) -and -not (Test-Path (Join-Path $store.Root '.entry.lock')))

    '== HTTP 回读期限（#423）'
    Check '回读期限按长度放宽：10 MB 在 400 KB/s 下来得及，小文件至少 60 秒' ((Get-PatchReadTimeout 10397687) -ge [math]::Ceiling(10397687 / 409600) -and
        (Get-PatchReadTimeout 11128617) -gt (Get-PatchReadTimeout 10397687) -and (Get-PatchReadTimeout 0) -eq 60) "10397687 字节 → $(Get-PatchReadTimeout 10397687) 秒"
    # 本机只监听不应答：连接建立（系统代为完成握手）但永远等不到响应，两次请求都超时。
    $silent = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0); $silent.Start(); $port = $silent.LocalEndpoint.Port
    try {
        $httpStore = [pscustomobject]@{ Kind = 'ssh'; ReadBase = "http://127.0.0.1:$port" }
        Expect-Throw '回读超时写明文件与超时，并重试一次' { Read-PatchObject $httpStore 'releases/r1/big.bundle' 0 1 } '读取 releases/r1/big.bundle 超时（每次 1 秒，已重试 1 次）*'
        $attempts = 0; while ($silent.Pending()) { $silent.AcceptTcpClient().Dispose(); $attempts++ }
        Check '超时的单个文件共请求两次' ($attempts -eq 2) "$attempts 次"
    } finally { $silent.Stop() }
    $closed = [pscustomobject]@{ Kind = 'ssh'; ReadBase = "http://127.0.0.1:$port" }
    Expect-Throw '端口关闭后写明文件与连接失败' { Read-PatchObject $closed 'releases/r1/release.json' 0 10 } '读取 releases/r1/release.json 连接失败*'

    '== 下载端协议一致（编译客户端 PatchProtocol.cs，读上面发布端写出的入口与清单）'
    $clientSource = Join-Path $PatchRepo 'GameUnity/Assets/DGame/Runtime/Module/PatchModule/PatchProtocol.cs'
    Add-Type -Path $clientSource -IgnoreWarnings -WarningAction SilentlyContinue -ReferencedAssemblies @((Join-Path $PSHOME 'Newtonsoft.Json.dll'),
        'System.Collections', 'System.Runtime', 'System.Security.Cryptography', 'System.Linq', 'netstandard', 'System.Runtime.Extensions') 3>$null
    function Scope([string] $Channel = 'qa', [string] $Key = (Join-Path $work 'test.public.xml'), [string] $App = $settings.ApplicationId) {
        $s = [DGame.Patch.PatchScope]::new()
        $s.Channel = $Channel; $s.Environment = 'invite-test'; $s.PackageName = $settings.PackageName
        $s.ApplicationId = $App; $s.HostVersion = $settings.BundleVersion; $s.PublicKeyXml = Get-Content -LiteralPath $Key -Raw
        $s
    }
    function Client-Throws([string] $Name, [scriptblock] $Block, [string] $Pattern, [string] $Stage) {
        try { & $Block | Out-Null; Check $Name $false '没有拒绝' }
        catch {
            $inner = $_.Exception.InnerException
            Check $Name ($inner -is [DGame.Patch.PatchException] -and $inner.Message -like $Pattern -and "$($inner.Stage)" -eq $Stage) "$($inner.Stage)：$($inner.Message)"
        }
    }
    $client = Scope
    $prefix = "$($settings.ProjectName)/$PatchPlatform/"
    Check '入口与版本文件地址与发布端布局一致' (($prefix + [DGame.Patch.PatchProtocol]::EntryKey('qa')) -eq $layout.EntryKey -and
        ($prefix + [DGame.Patch.PatchProtocol]::ReleaseKey('qa', 'r1', 'release.json')) -eq $layout.ManifestKey)
    Check '客户端密钥标识与发布端相同' ([DGame.Patch.PatchProtocol]::KeyId($client.PublicKeyXml) -eq (Get-PatchKeyId (Read-PatchPublicKey (Join-Path $work 'test.public.xml'))))
    $clientEntry = [DGame.Patch.PatchProtocol]::ReadEntry($entryBytes, $client, 3)
    Check '客户端读出发布端入口：代次、发布号、清单摘要' ($clientEntry.Generation -eq 3 -and $clientEntry.Release -eq 'r2' -and $clientEntry.ManifestSha256 -eq (Invoke-PatchVerify $qa $store $settings 'r2').ManifestSha)
    $r2Manifest = [IO.File]::ReadAllBytes((Join-Path $store.Root (Get-PatchLayout $qa $settings 'r2').ManifestKey))
    $clientRelease = [DGame.Patch.PatchProtocol]::ReadRelease($r2Manifest, $client, $clientEntry)
    $served = @((Read-PatchEnvelope $r2Manifest $qa.PublicKey).Data.files)
    Check '客户端读出发布端清单：文件、长度与摘要逐项相同' ($clientRelease.Files.Count -eq $served.Count -and
        @(for ($i = 0; $i -lt $served.Count; $i++) { $f = $clientRelease.Files[$i]; if ($f.Path -ne $served[$i].path -or $f.Length -ne [long] $served[$i].length -or $f.Sha256 -ne $served[$i].sha256) { $f.Path } }).Count -eq 0) "$($clientRelease.Files.Count) 个"
    $now = [DGame.Patch.PatchProtocol]::ReadEntry([IO.File]::ReadAllBytes((Join-Path $store.Root $entryKey)), $client, 5)
    Check '客户端读出撤回到内置基线与撤回名单' ($now.IsBuiltin -and $now.Action -eq 'withdraw' -and @($now.Withdrawn) -contains 'r1' -and @($now.Withdrawn) -contains 'r2')
    Client-Throws '客户端拒绝旧代次重放' { [DGame.Patch.PatchProtocol]::ReadEntry($oldBytes, $client, 3) } '旧代次重放*' 'Entry'
    Client-Throws '客户端拒绝非可信公钥的签名' { [DGame.Patch.PatchProtocol]::ReadEntry($entryBytes, (Scope -Key (Join-Path $work 'other.public.xml')), 0) } '*不是可信公钥*' 'Entry'
    Client-Throws '客户端拒绝被改过的入口' { [DGame.Patch.PatchProtocol]::ReadEntry((Get-PatchUtf8 ($envelope | ConvertTo-Json -Compress)), $client, 0) } '*签名与内容不符*' 'Entry'
    Client-Throws '客户端拒绝错渠道' { [DGame.Patch.PatchProtocol]::ReadEntry($entryBytes, (Scope -Channel 'qa-fault'), 0) } '错渠道*' 'Entry'
    $r1Manifest = [IO.File]::ReadAllBytes((Join-Path $store.Root $layout.ManifestKey))
    Client-Throws '客户端拒绝与入口摘要不符的清单' { [DGame.Patch.PatchProtocol]::ReadRelease($r1Manifest, $client, $clientEntry) } '*摘要不符*' 'Manifest'
    Client-Throws '客户端拒绝宿主不符的清单' { [DGame.Patch.PatchProtocol]::ReadRelease($r2Manifest, (Scope -App 'com.other.app'), $clientEntry) } '*本机为 com.other.app*' 'Host'
    $sample = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Patch/patch-environments.sample.json') -Raw | ConvertFrom-Json
    $asset = Get-Content -LiteralPath (Join-Path $PatchRepo 'GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset') -Raw
    $shipped = [ordered]@{}
    foreach ($name in 'm_patchChannel', 'm_patchEnvironment', 'm_patchPublicKey') { $shipped[$name] = if ($asset -match "(?m)^  $name\: *(.*)$") { $Matches[1].Trim() } else { '' } }
    Check '安装包补丁设置与发布模板一致：渠道、环境有对应样例，验签公钥同发布工具' (
        @($sample.environments.PSObject.Properties.Value | Where-Object { $_.channel -eq $shipped.m_patchChannel -and $_.environment -eq $shipped.m_patchEnvironment }).Count -gt 0 -and
        $shipped.m_patchPublicKey -eq (Get-Content -LiteralPath $PatchPublicKeyDefault -Raw).Trim()) "$($shipped.m_patchChannel)/$($shipped.m_patchEnvironment)"

    '== 命令行入口'
    $out = & pwsh.exe -NoProfile -File (Join-Path $PSScriptRoot 'Publish-AndroidPatch.ps1') -Action Preview -Environment t-qa -Release r1 -EnvironmentFile $envFile -FrozenRoot $frozen 2>&1
    $text = $out -join "`n"
    $params = 'BuildTarget=Android', 'DevelopmentBuild=False', 'PackageVersion=r1', "AssetBundleOutputRoot=$build", 'CopyToBuildAddress=False', 'BuildinFileCopyOption=None', 'OpenOutputDirectory=False'
    Check 'Preview 列出 BuildAssetBundles 参数' (@($params | Where-Object { -not $text.Contains($_) }).Count -eq 0)
    $blocks = @($out | Where-Object { "$_" -like '  BLOCK *' })
    Check 'Preview 只读且结论明确（工作区不干净时只因此阻止）' (($text -match '结论          可以上传') -or ($blocks.Count -eq 1 -and $blocks[0] -like '*工作区有未提交改动*')) ($blocks -join '；')
    Check 'Preview 输出不含补丁地址' (-not $text.Contains('patch.test.invalid') -and -not $text.Contains('192.0.2.20'))
    $out = & pwsh.exe -NoProfile -File (Join-Path $PSScriptRoot 'Publish-AndroidPatch.ps1') -Action Status -Environment t-qa -EnvironmentFile $envFile 2>&1
    Check 'Status 读出当前入口' ((($out -join "`n") -match '代次 5，withdraw → builtin') -and $LASTEXITCODE -eq 0)

    '== B1 已有构建物'
    if (Test-Path -LiteralPath $B1Source) {
        $b1 = Read-PatchSource $B1Source (Split-Path $B1Source -Leaf) $settings
        Check 'B1 构建物：平台、批次、文件长度与摘要都对' (-not (Has $b1.Problems '缺件：*') -and -not (Has $b1.Problems '错批：*') -and -not (Has $b1.Problems '错平台：*')) "$($b1.Bundles) 个包"
        Check 'B1 构建物：热更 5、AOT 11 齐全' ($b1.Hot.Count -eq 5 -and $b1.Aot.Count -eq 11)
        Check 'B1 构建物：清单外的 Assembly-CSharp、YooAsset bytes 被拒绝投放' ((Has $b1.Problems '*Assembly-CSharp.dll 不在加载清单*') -and (Has $b1.Problems '*YooAsset.dll 不在加载清单*') -and @($b1.Problems).Count -eq 2) ($b1.Problems -join '；')
    } else { "SKIP B1 构建物不在本机：$B1Source" }
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failed -gt 0) { "结论：$($script:failed) 项失败"; exit 1 }
'结论：全部通过'
exit 0
