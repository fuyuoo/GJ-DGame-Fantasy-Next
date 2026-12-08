param(
    [Parameter(Mandatory)][string] $ProjectPath,
    [Parameter(Mandatory)][string] $MongoExe
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).ProviderPath
$project = (Resolve-Path -LiteralPath $ProjectPath).ProviderPath
$expectedProject = Join-Path $root 'GameUnity'
if ($project -ne $expectedProject) {
    throw "Unity 工程必须属于本次服务端检出：$expectedProject"
}
$workflow = Join-Path $root '.agents/scripts/workflow.py'
$fixture = Join-Path $project 'Library/DGame.MergeBoard.OnlineFixture'
if (Test-Path -LiteralPath $fixture) { throw "已存在联机夹具：$fixture" }

python $workflow --project $project unity query 'editor status'
if ($LASTEXITCODE -ne 0) { throw 'Unity Editor 工程身份检查未通过，详见 Workflow 报告' }

$exercise = {
    param([int] $AuthPort, [int] $GatePort)

    # CreateNew 确保只清理本次运行创建的夹具。
    $file = [IO.File]::Open($fixture, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try {
        try {
            $bytes = [Text.Encoding]::UTF8.GetBytes("$AuthPort`n$GatePort`n")
            $file.Write($bytes, 0, $bytes.Length)
        } finally { $file.Dispose() }

        python $workflow --project $project unity test --mode playmode --filter DGame.MergeBoard.PlayModeTests
        if ($LASTEXITCODE -ne 0) { throw 'Unity 联机验收未通过，详见 Workflow 报告' }
    } finally {
        Remove-Item -LiteralPath $fixture
    }
}.GetNewClosure()

& (Join-Path $PSScriptRoot 'Run-Isolated.ps1') -MongoExe $MongoExe -Exercise $exercise
