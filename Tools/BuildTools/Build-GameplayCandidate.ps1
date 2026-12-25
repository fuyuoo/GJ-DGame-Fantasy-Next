param(
    # 发布号：小写字母数字、点、连字符，同补丁发布号。
    [Parameter(Mandatory)] [string] $Release,
    # 发布代次，正整数，同补丁入口的代次。
    [Parameter(Mandatory)] [long] $Generation,
    # 渠道与环境标识，同补丁清单的 channel、environment。
    [Parameter(Mandatory)] [string] $Channel,
    [Parameter(Mandatory)] [string] $Environment,
    # 最低客户端宿主（安装包）版本，形如 1.0。
    [Parameter(Mandatory)] [string] $MinHostVersion,
    # 候选目录，必须还不存在；快测报告写在旁边的 <候选目录>.report.json。
    [Parameter(Mandatory)] [string] $Output,
    # 服务端 Binary 目录：内测用 Deploy-Invite 生成的部署配置目录，省略时用本提交的产物。
    [string] $ConfigRoot = '',
    # 玩法模块目录；省略时从本提交构建。只给测试传测试变体，并同时给 -AllowTestVariant。
    [string] $ModuleRoot = '',
    # 签名私钥与验签公钥，默认同 Publish-AndroidPatch.ps1。
    [string] $KeyFile = '',
    [string] $PublicKey = '',
    # 当前版本的候选目录：给出时快测加做双向恢复。
    [string] $Baseline = '',
    # 客户端补丁的签名清单 release.json：给出时核对两端的规则、协议与宿主。
    [string] $ClientRelease = '',
    # 只给测试：允许工作区有未提交改动、允许测试变体。
    [switch] $AllowDirty,
    [switch] $AllowTestVariant
)

# 服务端玩法候选打包（#304）：构建模块 → 收目录、由实际产物算出规则版本与摘要 → 签名 → Headless 快测，全部通过才改名为候选目录。
# 只写本机目录，不上传、不切换活动版本。候选的来源由签名保证：沿用补丁的信封格式和密钥，接收方用同一把公钥验签。
# 退出码：0 通过；1 打包条件不满足、构建失败或快测结果不一致；10–18 候选被拒绝，含义见 GameHeadless/README.md「候选快测」。
. (Join-Path $PSScriptRoot 'Patch/AndroidPatch.Common.ps1')
if (-not $KeyFile) { $KeyFile = $PatchPrivateKeyDefault }
if (-not $PublicKey) { $PublicKey = $PatchPublicKeyDefault }
if (-not $ConfigRoot) { $ConfigRoot = Join-Path $PatchRepo 'GameServer/Configs/Binary' }
$Output = [IO.Path]::GetFullPath($Output).TrimEnd('\', '/')
$stage = "$Output.staging"

function Stop-Candidate([string] $Message, [int] $Code = 1) {
    "FAIL $Message"
    exit $Code
}

function Invoke-CandidateBuild([string] $Project, [string] $Configuration) {
    $log = @(dotnet build (Join-Path $PatchRepo $Project) -c $Configuration --nologo -v quiet -clp:ErrorsOnly 2>&1)
    if ($LASTEXITCODE -ne 0) { $log | Select-Object -Last 20 | Out-Host; Stop-Candidate "构建失败：$Project" }
}

if ($Release -notmatch $PatchReleasePattern) { Stop-Candidate "发布号不合法：$Release" }
if ($Generation -le 0) { Stop-Candidate '发布代次须为正整数' }
if (Test-Path -LiteralPath $Output) { Stop-Candidate "候选目录已存在，候选不可变：$Output" }
if (-not $AllowDirty -and @(git -C $PatchRepo status --porcelain --untracked-files=no).Count -gt 0) { Stop-Candidate '工作区有未提交改动：清单记录的提交须与产物同源' }

Invoke-CandidateBuild 'GameServer/Tools/InviteDeploy' 'Release'
Invoke-CandidateBuild 'GameHeadless' 'Release'
if (-not $ModuleRoot) {
    Invoke-CandidateBuild 'GameServer/Server/Gameplay' 'Release'
    $ModuleRoot = Join-Path $PatchRepo 'GameServer/Server/Gameplay/bin/Release/net10.0'
}

$commit = "$(git -C $PatchRepo rev-parse HEAD)"
$facts = [ordered]@{
    channel = $Channel
    environment = $Environment
    release = $Release
    generation = $Generation
    commit = $commit
    host = [ordered]@{
        client = [ordered]@{ minVersion = $MinHostVersion }
        server = [ordered]@{ commit = $commit; implementation = Get-PatchGit 'GameServer/Server' }
    }
    protocol = [ordered]@{ outer = Get-PatchGit 'GameServer/Tools/ProtocolExport/NetworkProtocol/Outer'; inner = Get-PatchGit 'GameServer/Tools/ProtocolExport/NetworkProtocol/Inner' }
    rules = [ordered]@{ shared = Get-PatchGit 'GameUnity/Packages/com.dgame.shared-gameplay' }
    config = [ordered]@{ source = Get-PatchGit 'GameConfig'; serverBinary = Get-PatchGit 'GameServer/Configs/Binary' }
}
# 上次中断留下的暂存只属于本脚本，重来时清掉。
Remove-Item -LiteralPath $stage, "$stage.facts.json", "$stage.payload.json" -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path (Split-Path $Output -Parent) -Force | Out-Null
$code = 1
try {
    [IO.File]::WriteAllBytes("$stage.facts.json", (Get-PatchUtf8 ($facts | ConvertTo-Json -Depth 8)))
    $pack = @('candidate', $stage, $ModuleRoot, $ConfigRoot, "$stage.facts.json") + @(if ($AllowTestVariant) { '--allow-test-variant' })
    & dotnet $PatchInviteDeploy @pack
    $code = $LASTEXITCODE
    if ($code -ne 0) { Stop-Candidate "打包被拒绝（退出码 $code）" $code }

    $code = 1
    $payload = [IO.File]::ReadAllBytes("$stage.payload.json")
    [IO.File]::WriteAllBytes((Join-Path $stage 'candidate.json'), (New-PatchEnvelope $payload $KeyFile $PublicKey))

    $report = "$Output.report.json"
    $check = @('--candidate', $stage, '--report', $report, '--public-key', $PublicKey, '--channel', $Channel, '--environment', $Environment)
    if ($Baseline) { $check += @('--baseline', $Baseline) }
    if ($ClientRelease) { $check += @('--client-release', $ClientRelease) }
    & dotnet (Join-Path $PatchRepo 'GameHeadless/bin/Release/net10.0/GameHeadless.dll') @check
    $code = $LASTEXITCODE
    if ($code -ne 0) { Stop-Candidate "候选快测未通过（退出码 $code），没有产出候选目录" $code }
    Move-Item -LiteralPath $stage -Destination $Output
    "候选目录      $Output"
    "快测报告      $report"
} finally {
    Remove-Item -LiteralPath $stage, "$stage.facts.json", "$stage.payload.json" -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
