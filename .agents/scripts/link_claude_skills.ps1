$ErrorActionPreference = 'Stop'

$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$sourceRoot = Join-Path $repo '.agents/skills'
$destinationRoot = Join-Path $repo '.claude/skills'
$skills = Get-ChildItem -LiteralPath $sourceRoot -Directory | Where-Object {
    $_.Name -ne 'skill-creator' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'SKILL.md'))
}

# 先检查全部目标，保留已有的非共享技能和错误链接供人工处理。
foreach ($skill in $skills) {
    $destination = Join-Path $destinationRoot $skill.Name
    $entry = Get-Item -LiteralPath $destination -Force -ErrorAction SilentlyContinue
    if ($entry -and ($entry.LinkType -notin @('Junction', 'SymbolicLink') -or
            ($entry.Target | Select-Object -First 1) -ne $skill.FullName)) {
        throw "拒绝覆盖已有入口：$destination"
    }
}

New-Item -ItemType Directory -Path $destinationRoot -Force | Out-Null
$linkType = if ($env:OS -eq 'Windows_NT') { 'Junction' } else { 'SymbolicLink' }
foreach ($skill in $skills) {
    $destination = Join-Path $destinationRoot $skill.Name
    if (-not (Test-Path -LiteralPath $destination)) {
        New-Item -ItemType $linkType -Path $destination -Target $skill.FullName | Out-Null
    }
    Write-Output "$($skill.Name) -> $($skill.FullName)"
}
