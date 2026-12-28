#Requires -Version 7
param(
    # B1 已有 Android 构建物（YooAsset 版本目录）；不存在时跳过该组核对。
    [string] $B1Source = (Join-Path $HOME '.dgame-invite/client/bundles/Android/DefaultPackage/b1-282-main'),
    # 另在真实桶的 qa-cos-test 渠道跑一轮：真实上传密钥（~/.dgame-cos/cos.env）、模拟样例、测试专用签名密钥；并做三项权限探测。
    [switch] $RealBucket,
    # 权限探测按 403 严格判定。默认把列目录 200、DELETE 204 记为已接受的偏差（#448：密钥用预设全量数据策略），只提示不判失败。
    [switch] $StrictPermissions
)

# 签名发布清单的隔离测试（#295），含客户端 PatchProtocol.cs 读发布端产物的协议一致（#297）与发布端核验复用它（#449）：只用系统临时目录下的隔离发布目录、受控模拟构建物和一次性测试密钥；
# COS 一节用本机模拟端点（Patch/CosMock.cs，store.endpoint 指向 127.0.0.1）和一次性假密钥（#448）。默认不读真实私钥与 COS 密钥、不连真实桶、不改仓库。
# -RealBucket 只写 Demo/Android/qa-cos-test/，不删除对象；权限探测的 DELETE 打在 qa-cos-probe/ 下一个不存在的键上。发布流程只用 GET、HEAD、PUT，不依赖列目录与 DELETE。
# 每项输出 PASS/FAIL（真实桶权限与预期不符记 BLOCKED），结束时删除临时目录。退出码：0 全部通过；1 有失败；2 无失败但有 BLOCKED。
. (Join-Path $PSScriptRoot 'Patch/AndroidPatch.Common.ps1')
$settings = Read-PatchUnitySettings
$work = Join-Path ([IO.Path]::GetTempPath()) ('dgame-patch-test-' + [Guid]::NewGuid().ToString('N'))
$script:failed = 0
$script:blocked = 0
# 本次全部输出行与报错，收尾时在内存里检索密钥值。
$script:seen = [Collections.Generic.List[string]]::new()

function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    $line = if ($Detail) { "$Name：$Detail" } else { $Name }
    $script:seen.Add($line)
    if ($Ok) { "PASS $line" } else { "FAIL $line"; $script:failed++ }
}
function Has($Problems, [string] $Pattern) { @($Problems | Where-Object { "$_" -like $Pattern }).Count -gt 0 }
function Expect-Throw([string] $Name, [scriptblock] $Block, [string] $Pattern) {
    try { & $Block | Out-Null; Check $Name $false '没有拒绝' }
    catch { Check $Name ($_.Exception.Message -like $Pattern) $_.Exception.Message }
}
function Get-Thrown([scriptblock] $Block) { try { & $Block | Out-Null; '' } catch { $_.Exception.Message } }
function Invoke-Publish([string[]] $Arguments) {
    $out = & pwsh.exe -NoProfile -File (Join-Path $PSScriptRoot 'Publish-AndroidPatch.ps1') @Arguments 2>&1
    $text = ($out | ForEach-Object { "$_" }) -join "`n"
    $script:seen.Add($text)
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text }
}
# 在内存里检索密钥值：本次输出行、报错与给出目录下的文件（跳过 .env 密钥文件本身），只返回命中数。
function Get-SecretHits([string[]] $Secrets, [string[]] $Roots) {
    $hits = 0
    $texts = @($script:seen) + @(foreach ($root in $Roots) {
        if (Test-Path -LiteralPath $root) { Get-ChildItem -LiteralPath $root -Recurse -File -Force | Where-Object Extension -ne '.env' | ForEach-Object { [IO.File]::ReadAllText($_.FullName) } }
    })
    foreach ($text in $texts) { foreach ($secret in $Secrets) { if ($secret -and "$text".Contains($secret)) { $hits++ } } }
    $hits
}

function New-Sample([string] $BuildRoot, [string] $Release, [string] $Seed = 'a', [string] $AotSeed = 'aot', [string[]] $ExtraDll = @(), [int] $Target = $PatchAndroidTarget) {
    New-PatchSample $settings $BuildRoot $Release $Seed $AotSeed $ExtraDll $Target $script:hotDll
}

# 底包方法核对用的真 DLL：Engine 当引擎，full 是编译时的完整版，stripped 是底包里裁剪过的；hot 只用裁剪后还在的，bad 用了被裁掉的。
# 裁剪目录按加载清单凑齐文件：mscorlib 用 PowerShell 自带的 System.Runtime 引用程序集，其余都是 Engine 的副本。
function New-AotSamples([string] $Dir) {
    Add-Type -ReferencedAssemblies (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'), (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll'), 'System.Runtime', 'System.Collections', 'System.Linq', 'System.Collections.Immutable', 'System.Security.Cryptography', 'netstandard' -TypeDefinition @'
using System.IO; using System.Linq; using System.Text; using Microsoft.CodeAnalysis; using Microsoft.CodeAnalysis.CSharp; using Microsoft.CodeAnalysis.Emit;
namespace DGame.PatchTest { public static class Compiler {
    public static void Compile(string file, string source, string path, params string[] references) {
        var tree = CSharpSyntaxTree.ParseText(source, null, path, Encoding.UTF8);
        var unit = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(file), new[] { tree }, references.Select(r => (MetadataReference)MetadataReference.CreateFromFile(r)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using (var dll = File.Create(file)) using (var pdb = File.Create(Path.ChangeExtension(file, ".pdb"))) {
            var result = unit.Emit(dll, pdb, null, null, null, new EmitOptions(false, DebugInformationFormat.PortablePdb, Path.ChangeExtension(file, ".pdb")));
            if (!result.Success) throw new System.InvalidOperationException(string.Join("\n", result.Diagnostics));
        } } } }
'@ -IgnoreWarnings -WarningAction SilentlyContinue 3>$null
    $runtime = Join-Path $PSHOME 'ref/System.Runtime.dll'
    $engine = @'
namespace Engine {
    public class Base { public void Inherited() { } }
    public class Gizmo : Base { public static void Kept(int n) { } /*CUT*/ public static void Kept(string s) { } public static void Gone(int n) { } public static int Lost; /*END*/ }
    public class Box<T> { public void Keep(T item) { } /*CUT*/ public void Drop(T item) { } /*END*/ }
    /*CUT*/ public class Removed { public void Use() { } } public class MarkAttribute : System.Attribute { } /*END*/
}
'@
    foreach ($name in 'full', 'stripped', 'hot', 'bad') { New-Item -ItemType Directory -Path (Join-Path $Dir $name) -Force | Out-Null }
    $full = Join-Path $Dir 'full/Engine.dll'
    [DGame.PatchTest.Compiler]::Compile($full, $engine, 'Engine.cs', $runtime)
    [DGame.PatchTest.Compiler]::Compile((Join-Path $Dir 'stripped/Engine.dll'), ($engine -replace '(?s)/\*CUT\*/.*?/\*END\*/'), 'Engine.cs', $runtime)
    foreach ($name in $settings.AotMeta) { Copy-Item -LiteralPath $(if ($name -eq 'mscorlib.dll') { $runtime } else { Join-Path $Dir 'stripped/Engine.dll' }) -Destination (Join-Path $Dir "stripped/$name") }
    # 切换表、闭包和泛型夹在中间，核对定位时读指令不会错位。
    $code = @'
using Engine;
[Mark] public class Board {
    public void Good(int n) { switch (n) { case 0: Gizmo.Kept(1); break; case 1: Gizmo.Kept(2); break; case 2: Gizmo.Kept(3); break; case 3: new Gizmo().Inherited(); break; } new Box<int>().Keep(n); }
//BAD
}
'@
    $bad = @'
    public void Bad(int n) {
        switch (n) { case 0: n = 5; break; case 1: n = 7; break; case 2: n = 9; break; case 3: n = 11; break; }
        Gizmo.Gone(n);
        Gizmo.Lost = n;
        System.Action later = () => Gizmo.Gone(3);
        Gizmo.Kept("text");
        new Box<int>().Drop(n);
        new Removed().Use();
    }
'@
    [DGame.PatchTest.Compiler]::Compile((Join-Path $Dir 'hot/Hot.dll'), $code, 'D:\line\GameUnity\Assets\Scripts\HotFix\Board.cs', $runtime, $full)
    [DGame.PatchTest.Compiler]::Compile((Join-Path $Dir 'bad/Hot.dll'), $code.Replace('//BAD', $bad), 'D:\line\GameUnity\Assets\Scripts\HotFix\Board.cs', $runtime, $full)
}

# 密钥检查用的假安装包：资源包按 UnityFS 写，内容 LZ4 压缩，offset 是前面加的空字节数。
function New-KeySampleType {
    Add-Type -TypeDefinition @'
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
namespace DGame.PatchTest
{
    public static class KeySample
    {
        public static void Apk(string path, Dictionary<string, byte[]> files)
        {
            File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var file in files)
            {
                using var stream = zip.CreateEntry(file.Key, CompressionLevel.NoCompression).Open();
                stream.Write(file.Value);
            }
        }

        public static byte[] Bundle(byte[] content, int offset)
        {
            byte[] data = Lz4(content);
            var info = new MemoryStream();
            info.Write(new byte[16]);
            Int(info, 1); Int(info, content.Length); Int(info, data.Length); info.Write(new byte[] { 0, 2 });
            Int(info, 0);
            byte[] packed = Lz4(info.ToArray());
            var bundle = new MemoryStream();
            bundle.Write(Encoding.ASCII.GetBytes("UnityFS\0"));
            Int(bundle, 8);
            bundle.Write(Encoding.ASCII.GetBytes("5.x.x\0" + "2022.3.62f3\0"));
            long sizeAt = bundle.Position;
            bundle.Write(new byte[8]);
            Int(bundle, packed.Length); Int(bundle, (int)info.Length); Int(bundle, 0x43);
            while (bundle.Length % 16 != 0) bundle.WriteByte(0);
            bundle.Write(packed);
            bundle.Write(data);
            byte[] result = new byte[offset + bundle.Length];
            bundle.ToArray().CopyTo(result, offset);
            BinaryPrimitives.WriteInt64BigEndian(result.AsSpan(offset + (int)sizeAt), bundle.Length);
            return result;
        }

        private static void Int(Stream stream, int value)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            stream.Write(bytes);
        }

        private static byte[] Lz4(byte[] source)
        {
            var output = new MemoryStream();
            int start = 0, at = 0;
            while (at < source.Length)
            {
                int from = -1, length = 3;
                for (int i = 0; i < at; i++)
                {
                    int n = 0;
                    while (at + n < source.Length && source[i + n] == source[at + n]) n++;
                    if (n > length) { from = i; length = n; }
                }
                if (from < 0) { at++; continue; }
                Token(output, at - start, length - 4);
                Rest(output, at - start);
                output.Write(source, start, at - start);
                output.WriteByte((byte)(at - from)); output.WriteByte((byte)((at - from) >> 8));
                Rest(output, length - 4);
                start = at += length;
            }
            Token(output, at - start, 0);
            Rest(output, at - start);
            output.Write(source, start, at - start);
            return output.ToArray();
        }

        private static void Token(Stream output, int literals, int match) => output.WriteByte((byte)(Math.Min(literals, 15) << 4 | Math.Min(match, 15)));

        private static void Rest(Stream output, int length)
        {
            for (length -= 15; length >= 255; length -= 255) output.WriteByte(255);
            if (length >= 0) output.WriteByte((byte)length);
        }
    }
}
'@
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
    $aotDir = Join-Path $work 'aot'
    New-AotSamples $aotDir
    $hotDll = Join-Path $aotDir 'hot/Hot.dll'
    $env:DGAME_PATCH_STRIPPED = ''
    $base = New-Sample (Join-Path $work 'base') 'base-r0' 'base'
    # 底包快照（Build-InviteAndroid 冻结时写）：只记本用例要核对的应用 ID、playVersion（与候选相同）和裁剪后的程序集。
    # 应用 ID 故意与 ProjectSettings 不同：清单宿主只能取自快照。
    $hostApp = 'com.dgame.test.frozen'
    $frozen = Join-Path $work 'frozen'
    function Set-BaseSnapshot($Snapshot) {
        New-Item -ItemType Directory -Path (Join-Path $frozen 'base-r0') -Force | Out-Null
        $Snapshot.applicationId = $hostApp
        $Snapshot.stripped = $stripped
        $Snapshot | ConvertTo-Json |Set-Content -LiteralPath (Join-Path $frozen 'base-r0/snapshot.json') -Encoding utf8NoBOM
    }
    $stripped = @(Save-PatchStripped (Join-Path $aotDir 'stripped') (Join-Path $frozen 'base-r0'))
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0'; playVersion = Get-PatchPlayVersion })
    # 本机模拟 COS 端点与一次性假密钥（只在临时目录）。
    Add-Type -Path (Join-Path $PSScriptRoot 'Patch/CosMock.cs') -IgnoreWarnings -WarningAction SilentlyContinue 3>$null
    $fakeId = 'AKIDtest' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(12))
    $fakeKey = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
    $cosEnv = Join-Path $work 'cos.env'
    Set-Content -LiteralPath $cosEnv -Value "COS_SECRET_ID=$fakeId`nCOS_SECRET_KEY=$fakeKey" -NoNewline
    $mock = [DGame.PatchTest.CosMock]::new($fakeId, $fakeKey)
    $sources = @('https://patch.test.invalid', 'https://patch-b.test.invalid')
    function Environment([string] $Channel, $Store, [bool] $Fault = $false, [string] $Main = $sources[0]) {
        if ($Store -is [string]) { $Store = @{ kind = 'local'; path = (Join-Path $work $Store) } }
        [ordered]@{ channel = $Channel; environment = 'invite-test'; main = $Main; fallback = $sources[1]
            store = $Store; buildRoot = $build; base = $base; frozenRoot = $frozen; development = $false; faultDrill = $Fault }
    }
    function CosStore([string] $Endpoint = $mock.Endpoint) { @{ kind = 'cos'; bucket = 'dgame-patch-1250000000'; region = 'ap-chengdu'; endpoint = $Endpoint } }
    $envFile = Join-Path $work 'environments.json'
    [ordered]@{
        allowedSources = $sources; stageRoot = (Join-Path $work 'stage'); publicKey = 'test.public.xml'
        environments = [ordered]@{
            't-qa' = Environment 'qa' 'store'
            't-fault' = Environment 'qa-fault' 'store-fault' $true
            't-rogue' = Environment 'qa' 'store-rogue' $false 'https://rogue.test.invalid'
            't-inrepo' = (Environment 'qa' 'x') | ForEach-Object { $_.store = @{ kind = 'local'; path = (Join-Path $PatchRepo '.agents/runs/patch-store') }; $_ }
            't-nested' = (Environment 'qa' 'x') | ForEach-Object { $_.store = @{ kind = 'local'; path = (Join-Path $build 'store') }; $_ }
            't-faultqa' = Environment 'qa' 'store-x' $true
            't-cos' = Environment 'qa' (CosStore)
            't-new' = Environment $settings.PatchChannel (CosStore)
            't-cos-http' = Environment 'qa' (CosStore) $false 'http://patch.test.invalid'
            't-cos-remote' = Environment 'qa' (CosStore 'http://192.0.2.30:9000')
            't-nostore' = Environment 'qa' $null
            't-nokind' = Environment 'qa' @{ path = (Join-Path $work 'store-y') }
            't-ssh' = Environment 'qa' @{ kind = 'ssh'; alias = 'invite-sample-host'; root = '/srv/dgame-invite/patch' }
        }
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $envFile
    $qa = Read-PatchEnvironment $envFile 't-qa'
    $store = Get-PatchStore $qa
    function Plan([string] $Release, [string] $Source = '', $Env = $qa, [string] $Fault = '') { New-PatchPlan $Env $settings $Release $Source $Fault -AllowDirty }
    # 客户端视角：测试自己按安装包设置组的 PatchScope，直接调 PatchProtocol（与发布端编译同一份源码）。
    Import-PatchProtocol
    function Scope([string] $Channel = 'qa', [string] $Key = (Join-Path $work 'test.public.xml'), [string] $App = $hostApp) {
        $s = [DGame.Patch.PatchScope]::new()
        $s.Channel = $Channel; $s.Environment = 'invite-test'; $s.PackageName = $settings.PackageName
        $s.ApplicationId = $App; $s.HostVersion = $settings.BundleVersion; $s.PublicKeyXml = Get-Content -LiteralPath $Key -Raw
        $s
    }
    function Client-Message([scriptblock] $Block) { try { & $Block | Out-Null; '' } catch { $_.Exception.InnerException.Message } }
    function Client-Throws([string] $Name, [scriptblock] $Block, [string] $Pattern, [string] $Stage) {
        try { & $Block | Out-Null; Check $Name $false '没有拒绝' }
        catch {
            $inner = $_.Exception.InnerException
            Check $Name ($inner -is [DGame.Patch.PatchException] -and $inner.Message -like $Pattern -and "$($inner.Stage)" -eq $Stage) "$($inner.Stage)：$($inner.Message)"
        }
    }
    # 改一份计划的清单载荷后重新序列化（签名在上传时做），造发布端与客户端都该拒收的清单。
    function Edit-Plan($Plan, [scriptblock] $Change) { & $Change $Plan.Payload; $Plan.PayloadBytes = Get-PatchUtf8 ($Plan.Payload | ConvertTo-Json -Depth 12); $Plan }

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
    Check '底包未冻结时阻止' (Has (New-PatchPlan $noBase $settings 'r1' $s1 -AllowDirty).Problems '底包未冻结*')
    Check '普通发布拒绝故障包' (Has (Plan 'r1' '' $qa 'dll-load').Problems '普通发布拒绝故障包*')
    $fault = Read-PatchEnvironment $envFile 't-fault'
    $pf = New-PatchPlan $fault $settings 'r1' $s1 'dll-load' -AllowDirty
    Check '演练渠道可带受控故障样例' ($pf.Problems.Count -eq 0 -and $pf.Payload.drill.fault -eq 'dll-load') ($pf.Problems -join '；')
    Check '普通渠道不能开故障演练' (Has (Read-PatchEnvironment $envFile 't-faultqa').Problems '故障演练只能用独立渠道*')

    '== B2 不改规则：候选 PlayVersion 与底包快照比对'
    $play = Get-PatchPlayVersion
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0'; playVersion = 'merge-base-rules' })
    $changed = (Plan 'r1').Problems
    Check '规则与底包不同时阻止，写明两个值' ((Has $changed "规则改动：候选 PlayVersion $play 与底包 base-r0 的 merge-base-rules 不同*") -and (Has $changed '*-AllowRuleChange*')) ($changed -join '；')
    $allowed = New-PatchPlan $qa $settings 'r1' $s1 -AllowDirty -AllowRuleChange
    Check 'B3 显式 -AllowRuleChange 放行' ($allowed.Problems.Count -eq 0) ($allowed.Problems -join '；')
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0' })
    Check '旧快照没有 playVersion 时按无法核对阻止' (Has (Plan 'r1').Problems '规则改动无法核对：底包 base-r0 的快照没有记 playVersion*')
    Remove-Item -LiteralPath (Join-Path $frozen 'base-r0/snapshot.json')
    Check '底包快照不存在时按无法核对阻止' (Has (Plan 'r1').Problems '规则改动无法核对：底包 base-r0 的快照不存在*')
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0'; playVersion = $play })
    Check '规则与底包相同时放行' ((Plan 'r1').Problems.Count -eq 0) ((Plan 'r1').Problems -join '；')

    '== 热更代码用到的方法底包里都有'
    $aot = Test-PatchAot (Plan 'r1')
    Check '用到的都在时放行，从底包快照读裁剪后的程序集' ($aot.Problems.Count -eq 0 -and $aot.Line -like '核对 * 处引用，缺 0 个*base-r0*stripped*') "$($aot.Line)$($aot.Problems -join '；')"
    $good = $hotDll; $hotDll = Join-Path $aotDir 'bad/Hot.dll'
    New-Sample $build 'aot-bad' 'aot-bad' | Out-Null
    $hotDll = $good
    $bad = (Test-PatchAot (Plan 'aot-bad')).Problems
    Check '缺方法、重载、字段、泛型类型的方法和整个类型都拦下，只当特性用的不报' ($bad.Count -eq 5 -and
        (Has $bad '底包里没有 方法 Engine.Gizmo.Gone(Int32)*') -and (Has $bad '底包里没有 方法 Engine.Gizmo.Kept(String)*') -and (Has $bad '底包里没有 字段 Engine.Gizmo.Lost*') -and
        (Has $bad '底包里没有 方法 Engine.Box?1.Drop(!0)*') -and (Has $bad '底包里没有 类型 Engine.Removed*')) ($bad -join '；')
    Check '没有对得上的调试符号时写调用它的方法' (Has $bad '*Engine.Gizmo.Lost，用在 Board.Bad')
    $lines = [DGame.PatchTools.AotCheck]::Run((Join-Path $aotDir 'stripped'), @('Hot.dll'), @((Join-Path $aotDir 'bad/Hot.dll')), (Join-Path $aotDir 'bad')).Results
    $uses = @($lines | Where-Object Name -Like '*Gizmo.Gone*')[0].Uses
    Check '有调试符号时写文件和行，闭包里的也算' (($uses -join '|') -eq 'Assets/Scripts/HotFix/Board.cs:6|Assets/Scripts/HotFix/Board.cs:8') ($uses -join '|')
    $other = [DGame.PatchTools.AotCheck]::Run((Join-Path $aotDir 'stripped'), @('Hot.dll'), @((Join-Path $aotDir 'bad/Hot.dll')), (Join-Path $aotDir 'hot')).Results
    Check '调试符号不是同一次编译的就不用' (-not (Has $other.Uses '*Board.cs*'))
    foreach ($action in 'Preview', 'Upload') {
        $cli = Invoke-Publish @('-Action', $action, '-Environment', 't-qa', '-Release', 'aot-bad', '-EnvironmentFile', $envFile, '-KeyFile', $testKey)
        Check "$action：底包里没有的方法阻止上传" ($cli.Code -eq 1 -and $cli.Text -match '结论          阻止上传' -and $cli.Text -match 'BLOCK 底包里没有 方法 Engine\.Gizmo\.Gone') "退出码 $($cli.Code)"
    }
    $archived = Join-Path $frozen 'base-r0/stripped/Engine.dll'
    Set-Content -LiteralPath $archived -Value 'changed' -NoNewline
    Check '底包快照里的裁剪程序集被改过时拦下' (Has (Test-PatchAot (Plan 'r1')).Problems '没能核对底包方法：底包快照里的裁剪程序集与 snapshot.json 不符*')
    Copy-Item -LiteralPath (Join-Path $aotDir 'stripped/Engine.dll') -Destination $archived
    # b3-a1 的快照没有存裁剪后的程序集。
    [ordered]@{ packageVersion = 'base-r0'; playVersion = $play; applicationId = $hostApp } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $frozen 'base-r0/snapshot.json') -Encoding utf8NoBOM
    Check '没有裁剪后的程序集时拦下，说明怎么指定' (Has (Test-PatchAot (Plan 'r1')).Problems '没能核对底包方法：底包快照没有存裁剪后的程序集；用 -Stripped 或环境变量 DGAME_PATCH_STRIPPED*')
    $cli = Invoke-Publish @('-Action', 'Preview', '-Environment', 't-qa', '-Release', 'r1', '-EnvironmentFile', $envFile)
    Check 'Preview：没能核对也阻止上传' ($cli.Code -eq 1 -and $cli.Text -match '底包方法      没能核对' -and $cli.Text -match 'BLOCK 没能核对底包方法') "退出码 $($cli.Code)"
    Check '用参数指定目录' ((Test-PatchAot (Plan 'r1') (Join-Path $aotDir 'stripped')).Problems.Count -eq 0)
    $env:DGAME_PATCH_STRIPPED = Join-Path $aotDir 'stripped'
    Check '用环境变量指定目录' ((Test-PatchAot (Plan 'r1')).Problems.Count -eq 0)
    $env:DGAME_PATCH_STRIPPED = Join-Path $aotDir 'full'
    Check '指定的目录不全时拦下' (Has (Test-PatchAot (Plan 'r1')).Problems '没能核对底包方法：裁剪后的程序集不全*mscorlib.dll*')
    $env:DGAME_PATCH_STRIPPED = ''
    Set-BaseSnapshot ([ordered]@{ packageVersion = 'base-r0'; playVersion = $play })
    # 版本目录里的热更文件是加了偏移的资源包，不是 DLL；核对只认打补丁时从里面取出、摘要对得上的那几份。
    $hotDir = Get-PatchHotDir (Join-Path $build 'Android/DefaultPackage/r1')
    $first = @((Plan 'r1').Payload.dlls.hotUpdate)[0]
    $packed = [IO.File]::ReadAllBytes((Join-Path $build "Android/DefaultPackage/r1/$($first.file)"))
    Check '样本的热更文件与真实构建同样是偏移字节加 UnityFS' ([Text.Encoding]::ASCII.GetString($packed, 32, 7) -eq 'UnityFS' -and -not ($packed[0..31] | Where-Object { $_ }))
    $hotDll = ''
    New-Sample $build 'aot-none' 'aot-none' | Out-Null
    $hotDll = Join-Path $work 'not-a-dll.txt'
    Set-Content -LiteralPath $hotDll -Value 'text' -NoNewline
    New-Sample $build 'aot-text' 'aot-text' | Out-Null
    $hotDll = $good
    Check '没有取出热更 DLL 时拦下' (Has (Test-PatchAot (Plan 'aot-none')).Problems '没能核对底包方法：没有从资源包取出的热更 DLL*重新构建')
    Check '热更 DLL 读不出来时拦下' (Has (Test-PatchAot (Plan 'aot-text')).Problems '没能核对底包方法：*')
    $record = Join-Path $hotDir 'hot-dlls.json'; $kept = Get-Content -LiteralPath $record -Raw
    $dll = Join-Path $hotDir $first.name
    Copy-Item -LiteralPath (Join-Path $aotDir 'bad/Hot.dll') -Destination $dll
    Check '取出的 DLL 被换过时拦下' (Has (Test-PatchAot (Plan 'r1')).Problems "没能核对底包方法：取出的 $($first.name) 与取出时不同")
    Remove-Item -LiteralPath $dll
    Check '少一份取出的 DLL 时拦下' (Has (Test-PatchAot (Plan 'r1')).Problems "没能核对底包方法：取出的 $($first.name) 与取出时不同")
    Copy-Item -LiteralPath $good -Destination $dll
    Copy-Item -LiteralPath (Join-Path (Get-PatchHotDir (Join-Path $build 'Android/DefaultPackage/aot-bad')) 'hot-dlls.json') -Destination $record
    Check '记录是别的补丁的时拦下' (Has (Test-PatchAot (Plan 'r1')).Problems "没能核对底包方法：取出的 $($first.name) 不是这个补丁资源包里的")
    Set-Content -LiteralPath $record -Value $kept -NoNewline -Encoding utf8NoBOM
    Check '记录和 DLL 都对得上时放行' ((Test-PatchAot (Plan 'r1')).Problems.Count -eq 0)
    Expect-Throw '有一份取不出来就报错' { Save-PatchHotDlls (Join-Path $build 'Android/DefaultPackage/aot-none') (Plan 'aot-none').Payload.dlls.hotUpdate { } } '没有从资源包取出 *'
    Expect-Throw '出底包时没有裁剪目录就报错' { Save-PatchStripped (Join-Path $work 'absent') (Join-Path $work 'x') } '没有裁剪后的程序集*'

    '== 功能参数表按字段名与底包比较：只允许新增字段（#530）'
    # 样例取自提交历史：底包 b3-a1 的提交，与加了 SyncHintDelay 的提交。都是未注入的表，入口为 127.0.0.1。
    $configDir = Join-Path $work 'config'
    New-Item -ItemType Directory -Path $configDir | Out-Null
    foreach ($case in @(@('old', '29c93122654afd99da47aa7558f051be4b86c798'), @('new', 'dca613f3af1cfe63ddbe87ac9a1cb5468d007bed'))) {
        git -C $PatchRepo show "$($case[1]):GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig/FuncParamConfig.cs" > (Join-Path $configDir "$($case[0]).cs")
        git -C $PatchRepo show "$($case[1]):GameUnity/Assets/BundleAssets/Configs/Binary/tbfuncparamconfig.bytes" > (Join-Path $configDir "$($case[0]).bytes")
    }
    $oldCode = Join-Path $configDir 'old.cs'; $oldTable = Join-Path $configDir 'old.bytes'
    $newCode = Join-Path $configDir 'new.cs'; $newTable = Join-Path $configDir 'new.bytes'
    # 改一处后写成新文件：表按字节改（字符串等长），生成代码按文本改。
    function Edit-Table([string] $Name, [scriptblock] $Change) {
        $bytes = [IO.File]::ReadAllBytes($newTable)
        $file = Join-Path $configDir "$Name.bytes"
        [IO.File]::WriteAllBytes($file, [byte[]] (& $Change $bytes))
        $file
    }
    function Edit-Code([string] $Name, [string] $From, [string] $To) {
        $text = [IO.File]::ReadAllText($newCode)
        if (-not $text.Contains($From)) { throw "样例里没有 $From" }
        $file = Join-Path $configDir "$Name.cs"
        [IO.File]::WriteAllText($file, $text.Replace($From, $To))
        $file
    }
    function Find-Text([byte[]] $Bytes, [string] $Text) {
        $at = [Text.Encoding]::Latin1.GetString($Bytes).IndexOf($Text, [StringComparison]::Ordinal)
        if ($at -lt 0) { throw "样例里没有 $Text" }
        $at
    }
    function Expect-Config([string] $Name, $Compared, [string[]] $Expected) {
        Check $Name (($Compared.Problems -join '；') -eq ($Expected -join '；')) ($Compared.Problems -join '；')
    }
    $r = Compare-PatchConfig $oldCode $oldTable $newCode $newTable
    Check '只加新字段：通过，并列出字段名' ($r.Problems.Count -eq 0 -and $r.Same -eq 22 -and ($r.Added -join ',') -eq 'SyncHintDelay') (Format-PatchConfig $r)
    $r = Compare-PatchConfig $newCode $newTable $newCode $newTable
    Check '完全相同：通过，没有新增' ($r.Problems.Count -eq 0 -and $r.Same -eq 23 -and $r.Added.Count -eq 0) (Format-PatchConfig $r)
    Expect-Config '删掉旧字段：拦下' (Compare-PatchConfig $newCode $newTable $oldCode $oldTable) 'SyncHintDelay 被删除或改名'
    Expect-Config '改名：拦下' (Compare-PatchConfig $oldCode $oldTable (Edit-Code 'rename' ' OpeningVideoAddress = _buf' ' OpeningVideoLocation = _buf') $newTable) 'OpeningVideoAddress 被删除或改名'
    $table = Edit-Table 'value' { param($b) $b[(Find-Text $b 'NewPlayerIntro')] = [byte][char] 'M'; $b }
    Expect-Config '改旧值：拦下' (Compare-PatchConfig $oldCode $oldTable $newCode $table) 'OpeningVideoAddress 的值与底包不同'
    $table = Edit-Table 'environment' { param($b) $b[(Find-Text $b 'loopback')] = [byte][char] 'x'; $b }
    Expect-Config '改环境标识：拦下' (Compare-PatchConfig $oldCode $oldTable $newCode $table) 'EnvironmentId 的值与底包不同'
    $table = Edit-Table 'invite' { param($b) $b[(Find-Text $b 'loopback') + 8] = 1; $b }
    Expect-Config '改内测开关：拦下' (Compare-PatchConfig $oldCode $oldTable $newCode $table) 'InviteOnly 的值与底包不同'
    $table = Edit-Table 'address' { param($b) $b[(Find-Text $b '127.0.0.1') + 8] = [byte][char] '9'; $b }
    $r = Compare-PatchConfig $oldCode $oldTable $newCode $table
    Expect-Config '改入口地址：拦下' $r 'AuthenticationAddress 的值与底包不同'
    Check '拦下时只报字段名，不带地址' (-not ($r.Problems -match '127\.0\.0'))
    $table = Edit-Table 'port' { param($b) $at = (Find-Text $b '127.0.0.1') + 11; $b[$at] = $b[$at] -bxor 1; $b }
    Expect-Config '改入口端口：拦下' (Compare-PatchConfig $oldCode $oldTable $newCode $table) 'AuthenticationPort 的值与底包不同'
    # InviteOnly 是一个 0 字节，当整数读也占一字节：字节相同，只有类型变了。
    Expect-Config '改类型：字节相同也拦下' (Compare-PatchConfig $oldCode $oldTable (Edit-Code 'type' 'InviteOnly = _buf.ReadBool()' 'InviteOnly = _buf.ReadInt()') $newTable) 'InviteOnly 的类型由 ReadBool 变为 ReadInt'
    Expect-Config '生成代码有认不出的读取：拦下' (Compare-PatchConfig $oldCode $oldTable (Edit-Code 'unknown' 'SyncHintDelay = _buf.ReadInt()' 'SyncHintDelay = _buf.ReadLong()') $newTable) '补丁的生成代码里有认不出的字段读取，无法按字段比较'
    Expect-Config '生成代码里有结构体字段：拦下' (Compare-PatchConfig $oldCode $oldTable (Edit-Code 'bean' 'SyncHintDelay = _buf.ReadInt();' "SyncHintDelay = _buf.ReadInt();`n        Extra = ExtraConfig.DeserializeExtraConfig(_buf);") $newTable) '补丁的生成代码里有认不出的字段读取，无法按字段比较'
    Check '表与生成代码不配套：拦下' (Has (Compare-PatchConfig $oldCode $oldTable $oldCode $newTable).Problems '补丁的功能参数表与生成代码的字段对不上*')
    Check '表被截断：拦下' (Has (Compare-PatchConfig $oldCode $oldTable $newCode (Edit-Table 'cut' { param($b) $b[0..($b.Length - 3)] })).Problems '补丁的功能参数表与生成代码的字段对不上*')
    Check '文件不存在：按没有结果拦下' ((Compare-PatchConfig $oldCode $oldTable $newCode (Join-Path $configDir 'absent.bytes')).Problems.Count -gt 0)

    '== 清单宿主取自底包快照；冒烟底包另用快照根（#450）'
    Check '清单宿主应用 ID 取自底包快照，不取 ProjectSettings' ($p1.Payload.host.client.applicationId -eq $hostApp -and $settings.ApplicationId -ne $hostApp) $p1.Payload.host.client.applicationId
    $noApp = $qa.PSObject.Copy(); $noApp.FrozenRoot = Join-Path $work 'frozen-absent'
    Check '底包快照没有应用 ID 时阻止' (Has (New-PatchPlan $noApp $settings 'r1' $s1 -AllowDirty -AllowRuleChange).Problems '*快照没有应用 ID*')
    # 正式根与冒烟根里放同名底包的快照，应用 ID 与 DLL 各不相同；脚本在连 Editor 之前就核对快照，用拒绝理由看它读的是哪一份。
    $smokeRoot = Join-Path $work 'frozen-smoke'
    foreach ($case in @(@($frozen, 'formal', $settings.ApplicationId), @($smokeRoot, 'smoke', "$($settings.ApplicationId).smoke"))) {
        New-Item -ItemType Directory -Path (Join-Path $case[0] 'base-s0') -Force | Out-Null
        [ordered]@{ applicationId = $case[2]; dlls = @([ordered]@{ file = "$($case[1]).bytes"; sha256 = '0' * 64 }) } | ConvertTo-Json -Depth 4 |
            Set-Content -LiteralPath (Join-Path $case[0] 'base-s0/snapshot.json') -Encoding utf8NoBOM
    }
    $smokeBase = New-Sample (Join-Path $work 'base') 'base-s0' 'base'
    $buildEnvFile = Join-Path $work 'build-environments.json'
    function BuildEnvironment([string] $Root, [string] $Main = $sources[0]) {
        $e = Environment $settings.PatchChannel (CosStore) $false $Main
        $e.environment = $settings.PatchEnvironment; $e.base = $smokeBase; $e.frozenRoot = $Root; $e
    }
    [ordered]@{
        allowedSources = @($sources) + 'http://patch.test.invalid'; stageRoot = (Join-Path $work 'stage'); publicKey = $PatchPublicKeyDefault
        environments = [ordered]@{
            'b-smoke' = BuildEnvironment $smokeRoot
            'b-formal' = BuildEnvironment $frozen
            'b-shared' = BuildEnvironment '~/.dgame-patch/frozen'
            'b-http' = BuildEnvironment $smokeRoot 'http://patch.test.invalid'
        }
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $buildEnvFile
    function Invoke-Build([string] $Alias, [string[]] $Extra) {
        $out = & pwsh.exe -NoProfile -File (Join-Path $PSScriptRoot 'Build-InviteAndroid.ps1') -Mapping (Join-Path $PSScriptRoot 'Invite/invite.sample.json') -PatchEnvironment $Alias -PatchEnvironmentFile $buildEnvFile -PackageVersion 's1' @Extra 2>&1
        [pscustomobject]@{ Code = $LASTEXITCODE; Text = (($out | ForEach-Object { "$_" }) -join '') -replace '\s*\|\s*|\s+', '' }
    }
    $r = Invoke-Build 'b-smoke' @('-AssetBundlesOnly', '-Smoke')
    Check '-AssetBundlesOnly -Smoke 读的是冒烟快照' ($r.Code -eq 1 -and $r.Text.Contains('底包DLL快照与snapshot.json不符：smoke.bytes')) "退出码 $($r.Code)"
    $r = Invoke-Build 'b-formal' @('-AssetBundlesOnly')
    Check '-AssetBundlesOnly 不带 -Smoke 读的是正式快照' ($r.Code -eq 1 -and $r.Text.Contains('底包DLL快照与snapshot.json不符：formal.bytes')) "退出码 $($r.Code)"
    $r = Invoke-Build 'b-smoke' @('-AssetBundlesOnly')
    Check '冒烟底包的补丁漏加 -Smoke 时拒绝' ($r.Code -eq 1 -and $r.Text.Contains("底包快照的应用ID为$($settings.ApplicationId).smoke")) "退出码 $($r.Code)"
    $r = Invoke-Build 'b-shared' @('-Smoke', '-Preview', '-Output', (Join-Path $work 's1.apk'))
    Check '冒烟包的快照根与正式快照相同时拒绝' ($r.Code -eq 1 -and $r.Text.Contains('冒烟快照须与正式快照分开')) "退出码 $($r.Code)"
    $r = Invoke-Build 'b-http' @('-Smoke', '-Preview', '-Output', (Join-Path $work 's1.apk'))
    Check '出包遇 cos 环境的 http:// 主地址时拒绝' ($r.Code -eq 1 -and $r.Text.Contains('store.kind=cos只接受https://的主地址')) "退出码 $($r.Code)"

    '== 地址、版本号与目录'
    $layout = Get-PatchLayout $qa $settings 'r1'
    Check '请求根与 APK 约定一致：<地址>/<projectName>/Android/<渠道>' ($layout.EntryKey -eq "$($settings.ProjectName)/Android/qa/entry.json" -and $layout.ReleaseKey -eq "$($settings.ProjectName)/Android/qa/releases/r1") $layout.ReleaseKey
    Check '请求文件名与 YooAsset 一致' (($layout.RequestFiles -join ',') -eq "DefaultPackage.version,DefaultPackage_r1.hash,DefaultPackage_r1.bytes" -and @($m.files.path) -contains 'DefaultPackage_r1.bytes')
    Check '主备地址都在核准来源内，同一组键' ($qa.Problems.Count -eq 0 -and $qa.AllowedSources -contains $qa.Fallback)
    Check '未授权来源的环境被拒绝' (Has (Read-PatchEnvironment $envFile 't-rogue').Problems '未授权来源：*')
    $manual = $settings.PSObject.Copy(); $manual.VersionMode = 1
    Check '手动版本模式（请求根随版本号变）被拒绝' (Has (New-PatchPlan $qa $manual 'r1' $s1 -AllowDirty).Problems '*手动版本模式*')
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
    $pr2 = Plan 'r2'
    Invoke-PatchUpload $pr2 $store $testKey | Out-Null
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

    '== 入口验签（发布端经 PatchProtocol.ReadEntry）：旧代次、错签名、错渠道、未授权来源'
    $entryBytes = [IO.File]::ReadAllBytes((Join-Path $store.Root $entryKey))
    $oldBytes = New-PatchEnvelope (Get-PatchUtf8 ([ordered]@{ schema = 1; kind = 'entry'; channel = 'qa'; environment = 'invite-test'; platform = 'Android'; generation = 1; action = 'publish'; release = 'r1'; manifest = 'releases/r1/release.json'; manifestSha256 = $e1.manifestSha256; withdrawn = @(); previous = $null } | ConvertTo-Json)) $testKey $qa.PublicKey
    Expect-Throw '旧代次重放被拒绝' { Read-PatchEntry $oldBytes $qa $settings $sources[0] 3 } '旧代次重放：*'
    $read = Read-PatchEntry $entryBytes $qa $settings $sources[1] 3
    Check '当前代次可通过，上一代取自入口' ($read.generation -eq 3 -and $read.previous.generation -eq 2 -and $read.previous.release -eq 'r3') "上一代 $($read.previous.generation) → $($read.previous.release)"
    $wrongKey = $qa.PSObject.Copy(); $wrongKey.PublicKey = Join-Path $work 'other.public.xml'
    Expect-Throw '错签名：不是可信公钥签的' { Read-PatchEntry $entryBytes $wrongKey $settings $sources[0] } '验签失败：签名密钥*'
    $envelope = [Text.Encoding]::UTF8.GetString($entryBytes) | ConvertFrom-Json
    $forged = [Convert]::ToBase64String((Get-PatchUtf8 ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($envelope.payload)).Replace('"r2"', '"r9"'))))
    $envelope.payload = $forged
    $forgedBytes = Get-PatchUtf8 ($envelope | ConvertTo-Json -Compress)
    Expect-Throw '错签名：改了内容' { Read-PatchEntry $forgedBytes $qa $settings $sources[0] } '验签失败：签名与内容不符'
    Expect-Throw '错签名：私钥与公钥不配对时拒绝签名' { New-PatchEnvelope (Get-PatchUtf8 '{}') $otherKey $qa.PublicKey } '*不配对*'
    Expect-Throw '错渠道被拒绝' { Read-PatchEntry $entryBytes $fault $settings $sources[0] } '错渠道：*'
    Expect-Throw '未授权来源被拒绝（发布端特有）' { Read-PatchEntry $entryBytes $qa $settings 'https://rogue.test.invalid' } '未授权来源：*'

    '== 发布端核验与客户端同一份规则：三个反例的拒绝理由与客户端 PatchProtocol 的消息相同'
    $entryPath = Join-Path $store.Root $entryKey
    [IO.File]::WriteAllBytes($entryPath, $forgedBytes)
    try {
        $client = Client-Message { [DGame.Patch.PatchProtocol]::ReadEntry($forgedBytes, (Scope), 0) }
        $publisher = Get-Thrown { Read-PatchCurrentEntry $qa $store $settings }
        Check '篡改入口字段：发布端读入口被拒，理由与客户端相同' ($client -and $publisher -eq $client) "发布端「$publisher」，客户端「$client」"
        $cli = Invoke-Publish @('-Action', 'Status', '-Environment', 't-qa', '-EnvironmentFile', $envFile)
        Check '篡改入口字段：Status 入口验收失败，退出码 1' ($cli.Code -eq 1 -and $cli.Text.Contains("入口验收失败：$client")) "退出码 $($cli.Code)"
        Expect-Throw '篡改入口字段：Switch 不写入' { Invoke-PatchSwitch $qa $store $settings 'r1' 4 $testKey } $client
    } finally { [IO.File]::WriteAllBytes($entryPath, $entryBytes) }
    New-Sample $build 'r-channel' 'r-channel' | Out-Null
    Invoke-PatchUpload (Edit-Plan (Plan 'r-channel') { param($p) $p.channel = 'qa-other' }) $store $testKey | Out-Null
    $bytes = [IO.File]::ReadAllBytes((Join-Path $store.Root (Get-PatchLayout $qa $settings 'r-channel').ManifestKey))
    $client = Client-Message { [DGame.Patch.PatchProtocol]::ReadVerifiedRelease($bytes, (Scope), 'r-channel') }
    $v = Invoke-PatchVerify $qa $store $settings 'r-channel'
    Check '清单错渠道：Verify 被拒，理由与客户端相同' ((-not $v.Ok) -and $client -like '错渠道：qa-other*' -and @($v.Problems) -contains $client) "发布端「$($v.Problems -join '；')」，客户端「$client」"
    New-Sample $build 'r-nofile' 'r-nofile' | Out-Null
    $versionFile = "$($settings.PackageName).version"
    Invoke-PatchUpload (Edit-Plan (Plan 'r-nofile') { param($p) $p.files = @($p.files | Where-Object { $_.path -ne $versionFile }) }) $store $testKey | Out-Null
    $bytes = [IO.File]::ReadAllBytes((Join-Path $store.Root (Get-PatchLayout $qa $settings 'r-nofile').ManifestKey))
    $client = Client-Message { [DGame.Patch.PatchProtocol]::ReadVerifiedRelease($bytes, (Scope), 'r-nofile') }
    $v = Invoke-PatchVerify $qa $store $settings 'r-nofile'
    Check '清单缺文件：Verify 被拒，理由与客户端相同' ((-not $v.Ok) -and $client -eq "清单缺资源包版本文件：$versionFile" -and @($v.Problems) -contains $client) "发布端「$($v.Problems -join '；')」，客户端「$client」"
    Expect-Throw '清单缺文件：Switch 不切入口' { Invoke-PatchSwitch $qa $store $settings 'r-nofile' 4 $testKey } "*未通过回读核验*$client"
    Check '被拒的版本不留 Verify 记录' (-not (Test-Path -LiteralPath (Get-PatchVerifyRecordPath $qa 'r-nofile')) -and -not (Test-Path -LiteralPath (Get-PatchVerifyRecordPath $qa 'r-channel')))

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
    $httpStore = [pscustomobject]@{ Kind = 'cos'; ReadUrl = "http://127.0.0.1:$port" }
    try {
        Expect-Throw '回读超时写明文件与超时，并重试一次' { Read-PatchObject $httpStore 'releases/r1/big.bundle' 0 1 } '读取 releases/r1/big.bundle 超时（每次 1 秒，已重试 1 次）*'
        $attempts = 0; while ($silent.Pending()) { $silent.AcceptTcpClient().Dispose(); $attempts++ }
        Check '超时的单个文件共请求两次' ($attempts -eq 2) "$attempts 次"
    } finally { $silent.Stop() }
    Expect-Throw '端口关闭后写明文件与连接失败' { Read-PatchObject $httpStore 'releases/r1/release.json' 0 10 } '读取 releases/r1/release.json 连接失败*'

    '== COS 存储：环境与密钥（本机模拟端点、一次性假密钥）'
    $cos = Read-PatchEnvironment $envFile 't-cos'
    Check 'cos 环境通过校验（https 主备地址、store.endpoint 指向 127.0.0.1）' ($cos.Problems.Count -eq 0) ($cos.Problems -join '；')
    Check '存储类型只认 local、cos，ssh 被拒' (Has (Read-PatchEnvironment $envFile 't-ssh').Problems 'store.kind 只支持 local、cos')
    foreach ($alias in 't-nostore', 't-nokind') { Check "缺 store 或 store.kind 时列入问题（$alias）" (Has (Read-PatchEnvironment $envFile $alias).Problems '缺少 store') }
    Check 'cos 环境填 http:// 主地址被拒' (Has (Read-PatchEnvironment $envFile 't-cos-http').Problems 'store.kind=cos 只接受 https:// 的主地址')
    Check 'store.endpoint 不是 127.0.0.1 被拒' (Has (Read-PatchEnvironment $envFile 't-cos-remote').Problems 'store.endpoint 只允许*')
    $remote = $cos.PSObject.Copy(); $remote.Store = [pscustomobject]@{ Kind = 'cos'; Bucket = $cos.Store.Bucket; Region = $cos.Store.Region; Endpoint = '' }
    Expect-Throw '真实桶不接受另给的密钥文件' { Get-PatchStore $remote $cosEnv } '*真实桶的密钥只从*cos.env 读取'
    Check '真实桶的写入地址由桶与地域组成，回读走主地址' ((Get-PatchStore $remote).WriteUrl -eq 'https://dgame-patch-1250000000.cos.ap-chengdu.myqcloud.com' -and (Get-PatchStore $remote).ReadUrl -eq $sources[0])
    $missing = Join-Path $work 'absent/cos.env'
    $message = Get-Thrown { Get-PatchCosCredential ([pscustomobject]@{ CredentialFile = $missing }) }
    Check '缺 cos.env：只报文件路径和键名' ($message -eq "COS 密钥文件不存在：$missing（需要键 COS_SECRET_ID、COS_SECRET_KEY）") $message
    $partial = Join-Path $work 'partial.env'; Set-Content -LiteralPath $partial -Value "COS_SECRET_ID=$fakeId" -NoNewline
    $message = Get-Thrown { Get-PatchCosCredential ([pscustomobject]@{ CredentialFile = $partial }) }
    Check '缺键：只报文件路径和键名' ($message -eq "COS 密钥文件 $partial 缺少键：COS_SECRET_KEY") $message

    '== COS 存储：Upload'
    $cosStore = Get-PatchStore $cos $cosEnv
    $cosLayout = Get-PatchLayout $cos $settings 'c1'
    $cosEntryKey = $cosLayout.EntryKey
    New-Sample $build 'c1' 'c1' | Out-Null
    $pc1 = Plan 'c1' '' $cos
    Check 'COS 样例通过预览' ($pc1.Problems.Count -eq 0) ($pc1.Problems -join '；')
    $n = @($pc1.Payload.files).Count + 1
    $r = Invoke-PatchUpload $pc1 $cosStore $testKey
    $order = @($mock.Log | Where-Object { $_ -like 'PUT *' } | ForEach-Object { $_.Split(' ')[1] })
    Check 'Upload 先写全部版本文件，最后写 release.json，不动入口' ($r.Written -eq $n -and $order.Count -eq $n -and $order[-1] -eq $cosLayout.ManifestKey -and -not $mock.Has($cosEntryKey)) "新写 $($r.Written)，最后 $(Split-Path $order[-1] -Leaf)"
    $read = Read-PatchObject $cosStore "$($cosLayout.ReleaseKey)/$($pc1.Payload.files[0].path)"
    Check '回读对象的 Cache-Control 是 immutable 长缓存（release.json 同）' ($read.CacheControl -eq $PatchImmutableCache -and $mock.Header($cosLayout.ManifestKey, 'Cache-Control') -eq $PatchImmutableCache) $read.CacheControl
    Check 'Verify：经公开地址匿名回读，验签、摘要与缓存策略' (Invoke-PatchVerify $cos $cosStore $settings 'c1').Ok
    $r = Invoke-PatchUpload $pc1 $cosStore $testKey
    Check '同名同内容跳过' ($r.Written -eq 0 -and $r.Same -eq $n) "跳过 $($r.Same)"
    $puts = $mock.Puts
    $other = New-Sample (Join-Path $work 'cb') 'c1' 'c1-again'
    Expect-Throw '同名不同内容整批拒绝' { Invoke-PatchUpload (Plan 'c1' $other $cos) $cosStore $testKey } '同号异物：*'
    Check '整批拒绝时一个文件都不写' ($mock.Puts -eq $puts) "PUT $($mock.Puts - $puts) 次"
    New-Sample $build 'c2' 'c2' | Out-Null
    $pc2 = Plan 'c2' '' $cos
    $c2 = Get-PatchLayout $cos $settings 'c2'
    $mock.FailPutAfter = $mock.Puts + 2
    Expect-Throw '上传中途失败（第 3 个 PUT 起返回 500）' { Invoke-PatchUpload $pc2 $cosStore $testKey } '写入 * 返回 HTTP 500'
    $mock.FailPutAfter = -1
    Check '中途失败后 release.json 不存在' (-not $mock.Has($c2.ManifestKey) -and @($mock.Keys("$($c2.ReleaseKey)/")).Count -eq 2)
    Expect-Throw '中途失败的版本不能切入口' { Invoke-PatchSwitch $cos $cosStore $settings 'c2' 1 $testKey } '*未通过回读核验*缺件：release.json*'
    $r = Invoke-PatchUpload $pc2 $cosStore $testKey
    Check '重跑补齐：已写的跳过' ($r.Same -eq 2 -and $r.Written -eq @($pc2.Payload.files).Count - 1) "新写 $($r.Written)，跳过 $($r.Same)"
    Check '补齐后 Verify 通过' (Invoke-PatchVerify $cos $cosStore $settings 'c2').Ok
    $victim = "$($c2.ReleaseKey)/$($pc2.Payload.files[0].path)"
    $mock.Put($victim, $mock.Body($victim))
    $v = Invoke-PatchVerify $cos $cosStore $settings 'c2'
    Check '缓存头不是 immutable 长缓存的对象被 Verify 发现' ((-not $v.Ok) -and (Has $v.Problems '缓存策略：*')) ($v.Problems -join '；')
    $wrongEnv = Join-Path $work 'wrong.env'
    Set-Content -LiteralPath $wrongEnv -Value "COS_SECRET_ID=$fakeId`nCOS_SECRET_KEY=$([Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(16)))" -NoNewline
    Expect-Throw '签名不对的写入被拒（403）' { Publish-PatchObjects (Get-PatchStore $cos $wrongEnv) ([ordered]@{ "$($cosLayout.Prefix)/x.bin" = [byte[]] @(1) }) } '写入 * 返回 HTTP 403'
    $rejected = @($mock.Rejected)
    Check '模拟端点独立验签：只有错密钥那次被拒' ($rejected.Count -eq 1 -and $rejected[0] -eq 'signature') ($rejected -join ',')

    '== COS 存储：入口比较后替换（本机发布锁加写前比对）'
    Expect-Throw 'Switch 代次必须是当前 +1' { Invoke-PatchSwitch $cos $cosStore $settings 'c1' 2 $testKey } '代次不符*'
    $ce = Invoke-PatchSwitch $cos $cosStore $settings 'c1' 1 $testKey
    Check 'Switch 到代次 1，入口 no-cache' ($ce.generation -eq 1 -and $mock.Header($cosEntryKey, 'Cache-Control') -eq $PatchEntryCache) $mock.Header($cosEntryKey, 'Cache-Control')
    New-Sample $build 'c3' 'c3' | Out-Null
    Invoke-PatchUpload (Plan 'c3' '' $cos) $cosStore $testKey | Out-Null
    $entryPuts = { @($mock.Log | Where-Object { $_ -like "PUT $cosEntryKey *" }).Count }
    Expect-Throw '比较与写入之间入口被改动：本次放弃' {
        Invoke-PatchSwitch $cos $cosStore $settings 'c3' 2 $testKey -BeforeCommit { Invoke-PatchSwitch $cos $cosStore $settings 'builtin' 2 $testKey 'withdraw' | Out-Null }
    } '并发切换：*'
    $now = Read-PatchCurrentEntry $cos $cosStore $settings
    Check '放弃时不写入：入口只有先提交的那次' ($now.Generation -eq 2 -and $now.Entry.release -eq 'builtin' -and (& $entryPuts) -eq 2) "代次 $($now.Generation) → $($now.Entry.release)，入口 PUT $(& $entryPuts) 次"
    $lock = Join-Path ([IO.Path]::GetTempPath()) ('dgame-patch-entry-' + (Get-PatchSha256 (Get-PatchUtf8 "$($cosStore.WriteUrl)/$cosEntryKey")).Substring(0, 16) + '.lock')
    $held = [IO.FileStream]::new($lock, 'OpenOrCreate', 'Write', 'None', 1, 'DeleteOnClose')
    try { Expect-Throw '本机发布锁被占用时不写入' { Invoke-PatchSwitch $cos $cosStore $settings 'c3' 3 $testKey } '入口被占用：*' } finally { $held.Dispose() }
    Check '锁被占用时入口没有写入' ((& $entryPuts) -eq 2)
    $switchC3 = @('-Action', 'Switch', '-Environment', 't-cos', '-Release', 'c3', '-Generation', '3', '-EnvironmentFile', $envFile, '-KeyFile', $testKey, '-CosEnvFile')
    $cli = Invoke-Publish ($switchC3 + (Join-Path $work 'absent.env'))
    Check '缺密钥文件：没有发出写入，退出码 1，不报状态未知' ($cli.Code -eq 1 -and $cli.Text.Contains('COS 密钥文件不存在') -and -not $cli.Text.Contains('状态未知') -and (& $entryPuts) -eq 2) "退出码 $($cli.Code)"
    $cli = Invoke-Publish ($switchC3 + $wrongEnv)
    Check '写入口返回 403：退出码 1，报未切换' ($cli.Code -eq 1 -and $cli.Text.Contains('写入入口返回 HTTP 403，未切换')) "退出码 $($cli.Code)"
    $mock.FailPutAfter = $mock.Puts
    $cli = Invoke-Publish ($switchC3 + $cosEnv)
    $mock.FailPutAfter = -1
    Check '写入口返回 500：可能已写入，退出码 3，提示先 Status' ($cli.Code -eq 3 -and $cli.Text.Contains('状态未知：写入入口返回 HTTP 500') -and $cli.Text.Contains('先 -Action Status')) "退出码 $($cli.Code)"
    $mock.FailReadbackKey = $cosEntryKey; $mock.FailReadbackCount = 1
    $cli = Invoke-Publish @('-Action', 'Switch', '-Environment', 't-cos', '-Release', 'c3', '-Generation', '3', '-EnvironmentFile', $envFile, '-KeyFile', $testKey, '-CosEnvFile', $cosEnv)
    $mock.FailReadbackKey = $null
    Check '写后回读确认失败：退出码 3，提示先 Status' ($cli.Code -eq 3 -and $cli.Text -match '状态未知' -and $cli.Text.Contains('先 -Action Status')) "退出码 $($cli.Code)"
    $cli = Invoke-Publish @('-Action', 'Status', '-Environment', 't-cos', '-EnvironmentFile', $envFile)
    Check 'Status 查到真实状态：代次 3 已切到 c3，入口 no-cache' ($cli.Code -eq 0 -and $cli.Text -match '代次 3，publish → c3' -and $cli.Text -match '入口 no-cache') "退出码 $($cli.Code)"
    $ce = Invoke-PatchSwitch $cos $cosStore $settings 'c1' 4 $testKey 'withdraw'
    Check 'Withdraw 以代次 4 指回已保留的 c1' ($ce.generation -eq 4 -and (Read-PatchCurrentEntry $cos $cosStore $settings).Entry.release -eq 'c1' -and @($ce.withdrawn) -contains 'c3')

    '== Switch 复用 Verify 结果（30 分钟内只读入口和清单，模拟端点按 GET 计数）'
    # 从模拟端点日志第 $From 行起，数本次对入口、清单与版本文件的 GET。
    function Get-CosReads([int] $From, [string] $Release) {
        $prefix = (Get-PatchLayout $cos $settings $Release).ReleaseKey
        $keys = @($mock.Log | Select-Object -Skip $From | Where-Object { $_ -like 'GET *' } | ForEach-Object { $_.Split(' ')[1] })
        [pscustomobject]@{
            Entry = @($keys | Where-Object { $_ -eq $cosEntryKey }).Count
            Manifest = @($keys | Where-Object { $_ -eq "$prefix/release.json" }).Count
            Files = @($keys | Where-Object { $_.StartsWith("$prefix/") -and $_ -ne "$prefix/release.json" }).Count
        }
    }
    New-Sample $build 'c4' 'c4' | Out-Null
    $pc4 = Plan 'c4' '' $cos
    Invoke-PatchUpload $pc4 $cosStore $testKey | Out-Null
    $cli = Invoke-Publish @('-Action', 'Verify', '-Environment', 't-cos', '-Release', 'c4', '-EnvironmentFile', $envFile, '-CosEnvFile', $cosEnv)
    $recordPath = Get-PatchVerifyRecordPath $cos 'c4'
    $record = if (Test-Path -LiteralPath $recordPath) { Get-Content -LiteralPath $recordPath -Raw | ConvertFrom-Json }
    $age = if ($record) { [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() - [long] $record.time } else { -1 }
    Check 'Verify 通过后写 verify.json：别名、桶、发布号、清单摘要、时间' ($cli.Code -eq 0 -and $record -and $record.alias -eq 't-cos' -and $record.bucket -eq $cos.Store.Bucket -and
        $record.release -eq 'c4' -and $record.manifestSha256 -eq (Get-PatchSha256 $mock.Body((Get-PatchLayout $cos $settings 'c4').ManifestKey)) -and $age -ge 0 -and $age -lt 300) "退出码 $($cli.Code)，$recordPath"
    $from = $mock.Log.Count
    $cli = Invoke-Publish @('-Action', 'Switch', '-Environment', 't-cos', '-Release', 'c4', '-Generation', '5', '-EnvironmentFile', $envFile, '-KeyFile', $testKey, '-CosEnvFile', $cosEnv)
    $reads = Get-CosReads $from 'c4'
    Check 'Switch 复用 Verify 结果：输出写明时间与清单摘要' ($cli.Code -eq 0 -and $cli.Text -match "复用 Verify 结果（\d{4}-\d\d-\d\d \d\d:\d\d:\d\d，清单摘要 $($record.manifestSha256.Substring(0, 16))）") "退出码 $($cli.Code)"
    Check '复用时只读入口和清单，不读版本文件' ($reads.Files -eq 0 -and $reads.Manifest -eq 1 -and $cli.Text -match "读取对象      \d+ 个（入口 \d+、清单 1、版本文件 0）") "模拟端点 GET：入口 $($reads.Entry)、清单 $($reads.Manifest)、版本文件 $($reads.Files)；$(($cli.Text -split "`n" | Where-Object { $_ -like '读取对象*' }) -join '')"
    $n = @($pc4.Payload.files).Count
    $cases = @(
        @{ Name = '超过时效'; Edit = { param($r) $r.time = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() - $PatchVerifyReuseSeconds - 60; $r }; Reason = 'Verify 记录已过时效*' }
        @{ Name = '摘要不同'; Edit = { param($r) $r.manifestSha256 = '0' * 64; $r }; Reason = '清单摘要与 Verify 记录不同' }
        @{ Name = '记录缺失'; Edit = $null; Reason = '没有 Verify 记录' }
    )
    $g = 6
    foreach ($case in $cases) {
        $record = Get-Content -LiteralPath $recordPath -Raw | ConvertFrom-Json
        if ($case.Edit) { & $case.Edit $record | ConvertTo-Json | Set-Content -LiteralPath $recordPath -Encoding utf8NoBOM } else { Remove-Item -LiteralPath $recordPath }
        $from = $mock.Log.Count
        $ce = Invoke-PatchSwitch $cos $cosStore $settings 'c4' $g $testKey
        $reads = Get-CosReads $from 'c4'
        Check "$($case.Name)：整版重新核验" ($ce.generation -eq $g -and $reads.Files -eq $n -and $ce.VerifyNote -like "整版核验 $n 个文件（$($case.Reason)）") "$($ce.VerifyNote)；版本文件 GET $($reads.Files)"
        $g++
    }
    Check '整版重新核验通过后写回新记录，可再复用' ((Get-PatchVerifyRecord $cos $cosStore 'c4').Reason -eq '')
    $other = $cos.PSObject.Copy(); $other.Alias = 't-cos-other'
    Check '记录绑定环境别名：别的别名不复用' ((Get-PatchVerifyRecord $other $cosStore 'c4').Reason -eq '没有 Verify 记录')
    $otherStore = $cosStore.PSObject.Copy(); $otherStore.Bucket = 'other-patch-1250000000'
    Check '记录绑定桶：别的桶不复用' ((Get-PatchVerifyRecord $cos $otherStore 'c4').Reason -eq 'Verify 记录不是本环境、本桶的这个发布号')

    '== 新安装包换渠道：同一个桶里另起入口，代次从 1 起，旧渠道不动（#727）'
    $new = Read-PatchEnvironment $envFile 't-new'
    $newKey = (Get-PatchLayout $new $settings 'n1').EntryKey
    $oldEntry = Get-PatchSha256 $mock.Body($cosEntryKey)
    Check '新渠道的入口与旧渠道分开，桶里还没有' ($newKey -ne $cosEntryKey -and -not $mock.Has($newKey)) $newKey
    New-Sample $build 'n1' 'n1' | Out-Null
    Invoke-PatchUpload (Plan 'n1' '' $new) $cosStore $testKey | Out-Null
    Expect-Throw '新渠道不接着旧渠道的代次' { Invoke-PatchSwitch $new $cosStore $settings 'n1' ((Read-PatchCurrentEntry $cos $cosStore $settings).Generation + 1) $testKey } '代次不符*'
    $ne = Invoke-PatchSwitch $new $cosStore $settings 'n1' 1 $testKey
    $read = [DGame.Patch.PatchProtocol]::ReadEntry($mock.Body($newKey), (Scope -Channel $settings.PatchChannel), 0)
    Check '新渠道入口从代次 1 起，新安装包读得到' ($ne.generation -eq 1 -and $read.Generation -eq 1 -and $read.Release -eq 'n1') "$($settings.PatchChannel) 代次 $($read.Generation) → $($read.Release)"
    Check '旧渠道入口没有变' ((Get-PatchSha256 $mock.Body($cosEntryKey)) -eq $oldEntry)

    '== 出包检查：密钥、构建结果（#727、#367 R4）'
    Check '构建提交要在密钥移出客户端之后' ((Test-PatchKeylessCommit 'HEAD') -and -not (Test-PatchKeylessCommit "$PatchKeylessCommit^"))
    New-KeySampleType
    # 假样本：标记和字段名拆开写，免得本文件自己被当成命中。PEM 只有头尾，中间不是密钥。
    $mark = '-----BEGIN ' + 'PRIVATE KEY-----'
    $pem = "$mark`nnot a key`n-----END " + 'PRIVATE KEY-----'
    $cert = '-----BEGIN ' + 'CERTIFICATE-----'
    $field = 'AccountToken' + 'PrivateKeyPem'
    # 前文先出现标记的各段，压缩后标记本身只剩引用，直接搜文件搜不到。
    $pieces = '-----BEG;GIN PRIV;RIVATE K;KEY-----;'
    $ascii = [Text.Encoding]::ASCII; $wide = [Text.Encoding]::Unicode
    $table = @{ 'table.bundle' = $ascii.GetBytes('tbfuncparamconfig'); 'code.rawfile' = $ascii.GetBytes('TbFuncParamConfig EnvironmentId') }
    function Scan-Sample([hashtable] $Extra, [hashtable] $Base = $table, [switch] $Broken) {
        $apk = Join-Path $work 'sample.apk'
        $files = [Collections.Generic.Dictionary[string, byte[]]]::new()
        foreach ($set in $Base, $Extra) {
            foreach ($name in $set.Keys) {
                $files["assets/yoo/DefaultPackage/$name"] = if ($name -match '\.(bundle|rawfile)$') { [DGame.PatchTest.KeySample]::Bundle($set[$name], $(if ($name -like '*.rawfile') { 32 } else { 0 })) } else { $set[$name] }
            }
        }
        if ($Broken) { $files['assets/yoo/DefaultPackage/broken.bundle'] = $ascii.GetBytes('not a bundle') }
        [DGame.PatchTest.KeySample]::Apk($apk, $files)
        $script:rawHit = $ascii.GetString([IO.File]::ReadAllBytes($apk)).Contains($mark)
        Test-PatchPackageKeys $apk
    }
    $clean = Scan-Sample @{ 'system.rawfile' = $wide.GetBytes($cert) }
    Check 'KeyFieldScanFindsPlantedSamples：干净的包通过，类库自带的证书标记常量不算' $clean.Ok $clean.Line
    $found = @(
        @{ Name = '读表代码里有密钥字段名'; Extra = @{ 'code.rawfile' = $ascii.GetBytes("TbFuncParamConfig $field") }; Line = '*密钥字段名 1 处，PEM 标记 0 处' }
        @{ Name = '压缩的资源包里有 PEM'; Extra = @{ 'ui.bundle' = $ascii.GetBytes($pieces + $pem) }; Line = '*密钥字段名 0 处，PEM 标记 1 处' }
        @{ Name = '加了偏移的资源包里有 PEM'; Extra = @{ 'dll.rawfile' = $ascii.GetBytes($pieces + $pem) }; Line = '*密钥字段名 0 处，PEM 标记 1 处' }
        @{ Name = '代码里写死了 PEM（UTF-16）'; Extra = @{ 'dll.rawfile' = $wide.GetBytes($pem) }; Line = '*密钥字段名 0 处，PEM 标记 1 处' }
    )
    foreach ($case in $found) {
        $scan = Scan-Sample $case.Extra
        Check "KeyFieldScanFindsPlantedSamples：$($case.Name)" (-not $scan.Ok -and $scan.Line -like $case.Line -and -not $script:rawHit -and -not $scan.Line.Contains('BEGIN') -and -not $scan.Line.Contains($field)) $scan.Line
    }
    $scan = Scan-Sample @{} -Broken
    Check '有解不开的资源包时不通过' (-not $scan.Ok -and $scan.Line -like '*解不开 1 个*') $scan.Line
    $scan = Scan-Sample @{} @{ 'other.bundle' = $ascii.GetBytes('x') }
    Check '没查到功能参数表时不通过' (-not $scan.Ok -and $scan.Line -like '*没有找到功能参数表*') $scan.Line
    # 资源清单里写着每个资源的路径，表没进包时它也在。
    $scan = Scan-Sample @{ 'DefaultPackage_1.bytes' = $ascii.GetBytes('assets/config/tbfuncparamconfig TbFuncParamConfig') } @{ 'other.bundle' = $ascii.GetBytes('x') }
    Check '只有资源清单提到功能参数表时不通过' (-not $scan.Ok -and $scan.Line -like '*没有找到功能参数表*') $scan.Line
    $resultFile = Join-Path $work 'build-result.json'
    $text = Format-PatchBuildResult $resultFile
    Check '没有构建结果文件时提醒可能仍在构建' ($text -like '没有构建结果文件*仍在构建*Editor 状态*') $text
    '{"ok":false,"summ' | Set-Content -LiteralPath $resultFile
    $text = try { Format-PatchBuildResult $resultFile } catch { "抛出：$_" }
    Check '构建结果只写了一半时给出文件位置，不盖过原来的错误' ($text -like "构建结果文件读不出*$resultFile") $text
    '{"ok":false,"summary":{"platform":"Android","result":"Failed","errors":2,"warnings":1,"seconds":63},"firstError":"Gradle failed: https://patch.test.invalid/x"}' | Set-Content -LiteralPath $resultFile
    $text = Format-PatchBuildResult $resultFile $sources
    Check '构建失败时打印摘要和第一条错误，不带补丁地址' ($text -eq "构建结果：Android Failed，错误 2、警告 1，用时 63 秒`n第一条错误：Gradle failed: <补丁地址>/x") $text
    '{"ok":false,"summary":null,"firstError":"CS0103"}' | Set-Content -LiteralPath $resultFile
    Check '没走到打安装包时也打印第一条错误' ((Format-PatchBuildResult $resultFile) -eq "构建结果：没有走到打安装包这一步`n第一条错误：CS0103")

    '== COS 存储：权限探测（不破坏数据）'
    $absent = "$($cosLayout.Prefix)/permission-probe.absent"
    $probe = @(Test-PatchCosPermission $cosStore $absent)
    Check '三项都是 403：带签名列目录、匿名 GET 桶根、带签名 DELETE 不存在的键' (@($probe | Where-Object Status -ne 403).Count -eq 0) (($probe | ForEach-Object { "$($_.Name) $($_.Status)" }) -join '；')
    $mock.AllowList = $true; $mock.AllowDelete = $true
    $probe = @(Test-PatchCosPermission $cosStore $absent)
    $mock.AllowList = $false; $mock.AllowDelete = $false
    Check '权限过宽能被发现：列目录 200、DELETE 204' ($probe[0].Status -eq 200 -and $probe[1].Status -eq 403 -and $probe[2].Status -eq 204) (($probe | ForEach-Object { "$($_.Name) $($_.Status)" }) -join '；')
    Expect-Throw '探测键已存在时不发 DELETE' { Test-PatchCosPermission $cosStore $cosEntryKey } '探测键 * 已存在*'
    Check '探测没有删掉任何对象' (@($mock.Log | Where-Object { $_ -like 'DELETE *' -and $_ -notlike "DELETE $absent *" }).Count -eq 0 -and $mock.Has($cosEntryKey))
    $hits = Get-SecretHits @($fakeId, $fakeKey) @($work)
    Check '本次输出、报错、暂存与预览产物里检索不到假密钥值' ($hits -eq 0) "命中 $hits"

    '== 下载端协议一致（客户端 PatchProtocol.cs 读上面发布端写出的入口与清单）'
    $client = Scope
    $prefix = "$($settings.ProjectName)/$PatchPlatform/"
    Check '入口与版本文件地址与发布端布局一致' (($prefix + [DGame.Patch.PatchProtocol]::EntryKey('qa')) -eq $layout.EntryKey -and
        ($prefix + [DGame.Patch.PatchProtocol]::ReleaseKey('qa', 'r1', 'release.json')) -eq $layout.ManifestKey)
    Check '客户端密钥标识与发布端相同' ([DGame.Patch.PatchProtocol]::KeyId($client.PublicKeyXml) -eq (Get-PatchKeyId (Read-PatchPublicKey (Join-Path $work 'test.public.xml'))))
    $clientEntry = [DGame.Patch.PatchProtocol]::ReadEntry($entryBytes, $client, 3)
    Check '客户端读出发布端入口：代次、发布号、清单摘要' ($clientEntry.Generation -eq 3 -and $clientEntry.Release -eq 'r2' -and $clientEntry.ManifestSha256 -eq (Invoke-PatchVerify $qa $store $settings 'r2').ManifestSha)
    $r2Manifest = [IO.File]::ReadAllBytes((Join-Path $store.Root (Get-PatchLayout $qa $settings 'r2').ManifestKey))
    $clientRelease = [DGame.Patch.PatchProtocol]::ReadRelease($r2Manifest, $client, $clientEntry)
    $served = @($pr2.Payload.files)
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
    Client-Throws '客户端拒绝宿主不符的清单' { [DGame.Patch.PatchProtocol]::ReadRelease($r2Manifest, (Scope -App 'com.other.app'), $clientEntry) } '*本机为 com.other.app*' 'Manifest'
    $sample = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Patch/patch-environments.sample.json') -Raw | ConvertFrom-Json
    $asset = Get-Content -LiteralPath (Join-Path $PatchRepo 'GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset') -Raw
    $shipped = [ordered]@{}
    foreach ($name in 'm_patchChannel', 'm_patchEnvironment', 'm_patchPublicKey') { $shipped[$name] = if ($asset -match "(?m)^  $name\: *(.*)$") { $Matches[1].Trim() } else { '' } }
    Check '安装包补丁设置与发布模板一致：渠道、环境有对应样例，验签公钥同发布工具' (
        @($sample.environments.PSObject.Properties.Value | Where-Object { $_.channel -eq $shipped.m_patchChannel -and $_.environment -eq $shipped.m_patchEnvironment }).Count -gt 0 -and
        $shipped.m_patchPublicKey -eq (Get-Content -LiteralPath $PatchPublicKeyDefault -Raw).Trim()) "$($shipped.m_patchChannel)/$($shipped.m_patchEnvironment)"

    '== 构建来源记录'
    $head = "$(git -C $PatchRepo rev-parse HEAD)"
    function Write-Origin([string] $Release, [string[]] $Problems = @(), [string] $Project = 'D:\line-one') {
        Write-PatchOrigin (Get-PatchOriginPath $qa 't-qa' $Release) $Release $head (ConvertTo-PatchPath (Join-Path $build "Android/DefaultPackage/$Release")) $Project $Problems ([ordered]@{ '时间' = '2026-12-23T00:00:00Z' }) | Out-Null
    }
    $r1Output = ConvertTo-PatchPath (Join-Path $build 'Android/DefaultPackage/r1')
    $originFile = Get-PatchOriginPath $qa 't-qa' 'r1'
    Check '没有来源记录时阻止' ((Test-PatchOrigin $originFile 'r1' $head $r1Output) -like '没有构建来源记录：*')
    foreach ($action in 'Preview', 'Upload') {
        $cli = Invoke-Publish @('-Action', $action, '-Environment', 't-qa', '-Release', 'r1', '-EnvironmentFile', $envFile, '-KeyFile', $testKey)
        Check "$action：没有来源记录时阻止" ($cli.Code -eq 1 -and $cli.Text -match '结论          阻止上传' -and $cli.Text -match 'BLOCK 没有构建来源记录') "退出码 $($cli.Code)"
    }
    Write-Origin 'r1' @('AOT 元数据与底包不同：mscorlib.dll')
    foreach ($action in 'Preview', 'Upload') {
        $cli = Invoke-Publish @('-Action', $action, '-Environment', 't-qa', '-Release', 'r1', '-EnvironmentFile', $envFile, '-KeyFile', $testKey)
        Check "$action：构建核对未通过时阻止" ($cli.Code -eq 1 -and $cli.Text -match '结论          阻止上传' -and $cli.Text -match 'BLOCK 构建核对未通过') "退出码 $($cli.Code)"
    }
    Write-Origin 'r1'
    Set-Content -LiteralPath $originFile -Encoding utf8NoBOM -Value @(Get-Content -LiteralPath $originFile -Encoding utf8 | Where-Object { $_ -notlike '核对*' })
    Check '来源记录没写核对结果时阻止' ((Test-PatchOrigin $originFile 'r1' $head $r1Output) -like '构建核对未通过*')
    Write-Origin 'r1'
    Check '来源记录提交不同时阻止' ((Test-PatchOrigin $originFile 'r1' ('0' * 40) $r1Output) -like '来源记录的提交与当前提交*')
    Check '来源记录发布号不同时阻止' ((Test-PatchOrigin $originFile 'r2' $head $r1Output) -like '来源记录的发布号是 r1*')
    Check '来源记录构建输出不同时阻止' ((Test-PatchOrigin $originFile 'r1' $head (Join-Path $work 'other')) -like '来源记录的构建输出是*')
    Check '来源记录齐全且核对通过时放行' (-not (Test-PatchOrigin $originFile 'r1' $head $r1Output))

    '== 命令行入口'
    $out = & pwsh.exe -NoProfile -File (Join-Path $PSScriptRoot 'Publish-AndroidPatch.ps1') -Action Preview -Environment t-qa -Release r1 -EnvironmentFile $envFile 2>&1
    $text = $out -join "`n"
    $params = 'BuildTarget=Android', 'DevelopmentBuild=False', 'PackageVersion=r1', "AssetBundleOutputRoot=$build", 'CopyToBuildAddress=False', 'BuildinFileCopyOption=None', 'OpenOutputDirectory=False'
    Check 'Preview 列出 BuildAssetBundles 参数' (@($params | Where-Object { -not $text.Contains($_) }).Count -eq 0)
    $blocks = @($out | Where-Object { "$_" -like '  BLOCK *' })
    Check 'Preview 只读且结论明确（工作区不干净时只因此阻止）' (($text -match '结论          可以上传') -or ($blocks.Count -eq 1 -and $blocks[0] -like '*工作区有未提交改动*')) ($blocks -join '；')
    $r1Bundles = @((Plan 'r1').Payload.files | Where-Object { $_.path -match '_[0-9a-f]{32}\.' })
    Check '更新下载只算玩家没有的资源包，版本三件套不算' (
        @(Get-PatchDownload $r1Bundles @()).Count -eq $r1Bundles.Count -and @(Get-PatchDownload (Plan 'r1').Payload.files @($r1Bundles | Select-Object -Skip 1 | ForEach-Object { $_.path })).Count -eq 1)
    Check 'Preview 列出更新要下的资源包' ($text -match '更新下载      从 安装包 更新要下 [1-9]\d* 个资源包' -and $text -notmatch 'WARN 换了打包工程')
    Check 'Preview 输出不含补丁地址' (-not $text.Contains('patch.test.invalid') -and -not $text.Contains('patch-b.test.invalid'))
    $out = & pwsh.exe -NoProfile -File (Join-Path $PSScriptRoot 'Publish-AndroidPatch.ps1') -Action Status -Environment t-qa -EnvironmentFile $envFile 2>&1
    Check 'Status 读出当前入口' ((($out -join "`n") -match '代次 5，withdraw → builtin') -and $LASTEXITCODE -eq 0)
    $cli = Invoke-Publish @('-Action', 'Status', '-Environment', 't-qa', '-EnvironmentFile', $envFile)
    Check 'Status 报出代次、目标、已撤回列表、上一代与入口缓存策略' ($cli.Code -eq 0 -and $cli.Text -match '代次 5，withdraw → builtin，已撤回 \[r1, r2\]，上一代 4 → r1' -and $cli.Text -match '缓存策略      入口 无（本机目录）') ($cli.Text -split "`n" | Where-Object { $_ -like '入口 *' })
    $cli = Invoke-Publish @('-Action', 'Switch', '-Environment', 't-qa', '-Release', 'r3', '-Generation', '6', '-EnvironmentFile', $envFile, '-KeyFile', $testKey)
    Write-Origin 'r3' -Project 'D:\line-two'
    $cli = Invoke-Publish @('-Action', 'Preview', '-Environment', 't-qa', '-Release', 'r1', '-EnvironmentFile', $envFile)
    Check 'Preview 与当前入口的版本比，换了打包工程时提醒' ($cli.Text -match '更新下载      从 r3 更新要下 [1-9]\d* 个资源包' -and $cli.Text -match 'WARN 换了打包工程：r3 在 D:\\line-two，本次在 D:\\line-one')
    $cli = Invoke-Publish @('-Action', 'Preview', '-Environment', 't-qa', '-Release', 'r3', '-EnvironmentFile', $envFile)
    Check 'Preview 当前入口的同一版时没有要下的' ($cli.Text -match '从 r3 更新要下 0 个资源包')
    $cli = Invoke-Publish @('-Action', 'Status', '-Environment', 't-qa', '-EnvironmentFile', $envFile)
    Check 'Status 经 PatchProtocol 核对入口指向的清单' ($cli.Code -eq 0 -and $cli.Text -match '代次 6，publish → r3' -and $cli.Text -match '结论          入口与清单一致：r3，规则 merge-') "退出码 $($cli.Code)"
    $cli = Invoke-Publish @('-Action', 'Status', '-Environment', 't-fault', '-EnvironmentFile', $envFile)
    Check 'Status：入口不存在时报未投放' ($cli.Code -eq 0 -and $cli.Text -match '未投放（入口不存在）') "退出码 $($cli.Code)"

    '== B1 已有构建物'
    if (Test-Path -LiteralPath $B1Source) {
        $b1 = Read-PatchSource $B1Source (Split-Path $B1Source -Leaf) $settings
        Check 'B1 构建物：平台、批次、文件长度与摘要都对' (-not (Has $b1.Problems '缺件：*') -and -not (Has $b1.Problems '错批：*') -and -not (Has $b1.Problems '错平台：*')) "$($b1.Bundles) 个包"
        Check 'B1 构建物：热更 5、AOT 11 齐全' ($b1.Hot.Count -eq 5 -and $b1.Aot.Count -eq 11)
        Check 'B1 构建物：清单外的 Assembly-CSharp、YooAsset bytes 被拒绝投放' ((Has $b1.Problems '*Assembly-CSharp.dll 不在加载清单*') -and (Has $b1.Problems '*YooAsset.dll 不在加载清单*') -and @($b1.Problems).Count -eq 2) ($b1.Problems -join '；')
    } else { "SKIP B1 构建物不在本机：$B1Source" }

    if ($RealBucket) {
        '== 真实桶 qa-cos-test 一轮（真实上传密钥、模拟样例、测试专用签名密钥）'
        $real = Read-PatchEnvironment $PatchEnvironmentDefault 'qa-cos-test'
        $realStore = Get-PatchStore $real
        Check '真实环境 qa-cos-test 通过校验（cos、https、无模拟端点）' ($real.Problems.Count -eq 0 -and $realStore.Kind -eq 'cos' -and -not $realStore.Mock -and $real.Channel -eq 'qa-cos-test') ($real.Problems -join '；')
        if ($script:failed -gt 0) { throw '真实环境不符，不连真实桶' }
        $proxied = @([Net.Dns]::GetHostAddresses(([Uri] $realStore.WriteUrl).Host) | Where-Object { $_.ToString() -match '^198\.(18|19)\.' }).Count -gt 0
        "INFO 网络：开发机$(if ($proxied) { '经代理（fake-ip 198.18.0.0/15）' } else { '直连' })访问 COS"
        foreach ($p in Test-PatchCosPermission $realStore "$($settings.ProjectName)/$PatchPlatform/qa-cos-probe/permission-probe-$([Guid]::NewGuid().ToString('N')).absent") {
            if ($p.Status -eq 403) { Check "权限探测 $($p.Name)" $true 'HTTP 403' }
            elseif (-not $StrictPermissions -and (($p.Kind -eq 'list' -and $p.Status -eq 200) -or ($p.Kind -eq 'delete' -and $p.Status -eq 204))) {
                "偏差（#448：预设全量数据策略）权限探测 $($p.Name)：HTTP $($p.Status)，预期 403；不判失败，加 -StrictPermissions 按 403 判定"
            }
            else { "BLOCKED 权限探测 $($p.Name)：HTTP $($p.Status)，预期 403（交用户在控制台调整，不扩权）"; $script:blocked++ }
        }
        # 测试专用签名密钥（仓库外，只签 qa-cos-test 的模拟样例）：入口代次跨次运行递增，所以首次生成后复用。
        $realKey = Join-Path $HOME '.dgame-patch/test-keys/qa-cos-test.pem'
        $realPublic = Join-Path $HOME '.dgame-patch/test-keys/qa-cos-test.public.xml'
        if (-not (Test-Path -LiteralPath $realKey)) {
            New-Item -ItemType Directory -Path (Split-Path $realKey) -Force | Out-Null
            $rsa = [Security.Cryptography.RSA]::Create(3072)
            Set-Content -LiteralPath $realKey -Value $rsa.ExportPkcs8PrivateKeyPem() -NoNewline
            Set-Content -LiteralPath $realPublic -Value $rsa.ToXmlString($false) -NoNewline
        }
        $realEnvFile = Join-Path $work 'real-environments.json'
        [ordered]@{
            allowedSources = $real.AllowedSources; stageRoot = (Join-Path $work 'stage'); publicKey = $realPublic
            environments = [ordered]@{ 'qa-cos-test' = [ordered]@{ channel = $real.Channel; environment = $real.Environment; main = $real.Main; fallback = $real.Fallback
                store = @{ kind = 'cos'; bucket = $real.Store.Bucket; region = $real.Store.Region }; buildRoot = (Join-Path $work 'real-build'); base = $base; frozenRoot = $frozen; development = $false } }
        } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $realEnvFile
        $t = Read-PatchEnvironment $realEnvFile 'qa-cos-test'
        $tStore = Get-PatchStore $t
        if ((Get-PatchLayout $t $settings '').Prefix -ne "$($settings.ProjectName)/$PatchPlatform/qa-cos-test" -or $t.Problems.Count -gt 0) { throw "真实桶一轮只写 qa-cos-test 前缀：$($t.Problems -join '；')" }
        $release = 'cos-test-' + (Get-Date).ToString('yyyyMMdd-HHmmss')
        New-Sample (Join-Path $work 'real-build') $release 'real' | Out-Null
        $plan = New-PatchPlan $t $settings $release '' -AllowDirty
        Check '真实桶样例通过预览' ($plan.Problems.Count -eq 0) ($plan.Problems -join '；')
        $up = Invoke-PatchUpload $plan $tStore $realKey
        Check "Upload：$release 的 $(@($plan.Payload.files).Count) 个版本文件与 release.json 写入，入口不动" ($up.Written -eq @($plan.Payload.files).Count + 1) "新写 $($up.Written)，跳过 $($up.Same)"
        $v = Invoke-PatchVerify $t $tStore $settings $release
        Check 'Verify：经公开 HTTPS 匿名回读，清单经 PatchProtocol 判定，摘要与 immutable 长缓存一致，写 verify.json' ($v.Ok -and (Test-Path -LiteralPath $v.Record)) ($v.Problems -join '；')
        $g = (Read-PatchCurrentEntry $t $tStore $settings).Generation + 1
        $cli = Invoke-Publish @('-Action', 'Switch', '-Environment', 'qa-cos-test', '-Release', $release, '-Generation', "$g", '-EnvironmentFile', $realEnvFile, '-KeyFile', $realKey)
        $readLine = ($cli.Text -split "`n" | Where-Object { $_ -like '读取对象*' }) -join ''
        Check "Switch（复用 Verify 结果）：代次 $g → $release，只读入口和清单" ($cli.Code -eq 0 -and $cli.Text -match "代次 $g，publish → $release" -and $cli.Text -match '复用 Verify 结果（' -and $readLine -match '清单 1、版本文件 0）') $readLine
        "INFO $(($cli.Text -split "`n" | Where-Object { $_ -like '核验*' }) -join '')"
        $cli = Invoke-Publish @('-Action', 'Status', '-Environment', 'qa-cos-test', '-EnvironmentFile', $realEnvFile)
        Check 'Status：入口与清单一致，入口 no-cache' ($cli.Code -eq 0 -and $cli.Text -match "代次 $g，publish → $release" -and $cli.Text -match '入口 no-cache' -and $cli.Text -match '入口与清单一致') "退出码 $($cli.Code)"
        $e = Invoke-PatchSwitch $t $tStore $settings 'builtin' ($g + 1) $realKey 'withdraw'
        Check "Withdraw builtin：代次 $($g + 1)" ($e.generation -eq $g + 1 -and $e.release -eq 'builtin' -and @($e.withdrawn) -contains $release)
        $cli = Invoke-Publish @('-Action', 'Status', '-Environment', 'qa-cos-test', '-EnvironmentFile', $realEnvFile)
        Check '终态入口指向 builtin' ($cli.Code -eq 0 -and $cli.Text -match "代次 $($g + 1)，withdraw → builtin" -and $cli.Text -match '入口指向 APK 内置基线') "退出码 $($cli.Code)"
        "INFO 真实桶写入：$($settings.ProjectName)/$PatchPlatform/qa-cos-test/ 下发布号 $release 与入口，未删除对象"
        $credential = Get-PatchCosCredential $tStore
        $hits = Get-SecretHits @($credential.Id, $credential.Key) @($work)
        Check '本次输出、报错、暂存与预览产物里检索不到真实密钥值' ($hits -eq 0) "命中 $hits"
    }
} finally {
    if (Get-Variable mock -ErrorAction SilentlyContinue) { $mock.Dispose() }
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failed -gt 0) { "结论：$($script:failed) 项失败$(if ($script:blocked) { "，$($script:blocked) 项 BLOCKED" })"; exit 1 }
if ($script:blocked -gt 0) { "结论：其余通过，$($script:blocked) 项 BLOCKED"; exit 2 }
'结论：全部通过'
exit 0
