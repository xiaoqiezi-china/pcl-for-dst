$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$workflowPath = Join-Path $root '.github\workflows\build.yml'
$text = [System.IO.File]::ReadAllText($workflowPath)
$failed = 0
$passed = 0

function Assert-True([bool]$Ok, [string]$Name) {
    if ($Ok) {
        $script:passed++
    } else {
        $script:failed++
        Write-Host "  [失败] $Name"
    }
}

function Get-IndentedList([string]$SectionText, [string]$Key) {
    $match = [regex]::Match($SectionText, "(?ms)^\s*${Key}:\s*\r?\n(?<items>(?:\s+- .*\r?\n?)+)")
    if (-not $match.Success) { return @() }
    return @([regex]::Matches($match.Groups['items'].Value, "-\s*['""]?([^'""\r\n]+)['""]?") |
        ForEach-Object { $_.Groups[1].Value.Trim() })
}

function Test-PathGlob([string]$Path, [string]$Pattern) {
    $escaped = [regex]::Escape($Pattern)
    $escaped = $escaped -replace '\\\*\\\*', '.*'
    $escaped = $escaped -replace '\\\*', '[^/]*'
    $escaped = $escaped -replace '\\\?', '[^/]'
    return $Path -match "^$escaped$"
}

$pushMatch = [regex]::Match($text, '(?ms)^\s{2}push:\s*\r?\n(?<body>.*?)(?=^\s{2}(?:pull_request|workflow_dispatch):)')
$prMatch = [regex]::Match($text, '(?ms)^\s{2}pull_request:\s*\r?\n(?<body>.*?)(?=^\s{2}(?:workflow_dispatch|permissions):)')
Assert-True $pushMatch.Success '工作流包含 push 触发配置'
Assert-True $prMatch.Success '工作流包含 pull_request 触发配置'

$pushBody = $pushMatch.Groups['body'].Value
$prBody = $prMatch.Groups['body'].Value
$pushPaths = Get-IndentedList $pushBody 'paths'
$prPaths = Get-IndentedList $prBody 'paths'
$pushTags = Get-IndentedList $pushBody 'tags'
Assert-True ($pushTags.Count -ge 2) 'push 保留正式/预览标签触发规则'
Assert-True ($pushBody -notmatch '(?m)^\s*branches:') 'push 未配置仅 tags/branches 限制而漏掉分支路径事件'

$requiredPaths = @(
    'Plain Craft Launcher 2/**',
    'PCLCS/**',
    'tests/**',
    'MeloongCore',
    'MeloongCore/**',
    '.github/workflows/**'
)
foreach ($pattern in $requiredPaths) {
    Assert-True ($pushPaths -contains $pattern) "push 覆盖路径 $pattern"
    Assert-True ($prPaths -contains $pattern) "PR 覆盖路径 $pattern"
}

$sampleChanges = @(
    'Plain Craft Launcher 2/FormMain.xaml.vb',
    'PCLCS/Constants.cs',
    'tests/PlayTimeCloudTests.vb',
    'MeloongCore',
    'MeloongCore/Shared/General/Config.cs',
    '.github/workflows/build.yml'
)
foreach ($change in $sampleChanges) {
    $pushMatch = [bool]($pushPaths | Where-Object { Test-PathGlob $change $_ })
    $prMatchPath = [bool]($prPaths | Where-Object { Test-PathGlob $change $_ })
    Assert-True $pushMatch "分支 push 样例触发构建：$change"
    Assert-True $prMatchPath "PR 样例触发检查：$change"
}
$unrelated = 'README.md'
Assert-True (-not [bool]($pushPaths | Where-Object { Test-PathGlob $unrelated $_ })) '无关路径不无故触发构建'

function Test-TagTriggered([string]$Tag) {
    return [bool]($pushTags | Where-Object { $Tag -like $_ })
}
Assert-True (Test-TagTriggered '1.3.2') '正式标签 1.3.2 触发发布流程'
Assert-True (Test-TagTriggered 'v1.3.2') '正式标签 v1.3.2 触发发布流程'
Assert-True (Test-TagTriggered '1.3.2-preview.1') '预览标签 preview 触发校验流程'
Assert-True (Test-TagTriggered '1.3.2-rc.1') '预览标签 rc 触发校验流程'
Assert-True (Test-TagTriggered '1.3.2-rc1') '紧凑预览标签 rc1 触发校验流程'
Assert-True (-not (Test-TagTriggered 'not-a-release-tag')) '完全未知标签不进入发布流程'

Assert-True ($text -match 'Validate Release Tag') '存在发布标签校验步骤'
Assert-True ($text -match '\^v\?\(\[0-9\]\+\\\.\[0-9\]\+\\\.\[0-9\]\+\)\$') '工作流正式标签白名单存在'
Assert-True ($text -match '\(preview\|rc\)') '工作流预览标签规则存在'
Assert-True ($text -match '\(preview\|rc\)\\\.\?\(\[0-9\]\+\)') '工作流同时兼容 rc1 与 rc.1'
Assert-True ($text -match 'VersionBaseName') '发布前校验标签与源码版本一致'
Assert-True ($text -match "startsWith\(github\.ref,\s*'refs/tags/'\)") '只有标签事件才进入发布步骤'
Assert-True ($text -match '--latest=false\s+--prerelease') '更新已有/创建预览 Release 时强制非 Latest'
Assert-True ($text -match '--latest\s+--prerelease=false') '正式 Release 明确设为 Latest 且非预览'
Assert-True ($text -match '\$env:RELEASE_KIND') '发布步骤正确读取 PowerShell 环境变量'

Write-Host "=== 工作流事件覆盖 ==="
Write-Host "通过 $passed，失败 $failed"
if ($failed -ne 0) { exit 1 }
