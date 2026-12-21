$ErrorActionPreference = 'Stop'

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$marker = Join-Path $projectRoot 'Core\App\天衍.csproj'

if (-not (Test-Path -LiteralPath $marker)) {
    Write-Host "未找到 $marker" -ForegroundColor Red
    Write-Host "脚本不在 天衍\Scripts\清理\ 下，已中止" -ForegroundColor Red
    exit 1
}

$targets = @(
    '产物',
    'Core\App\obj',
    'Tests\bin',
    'Tests\obj'
)

Write-Host "项目根目录：$projectRoot"
Write-Host ""

$removed = 0
$skipped = 0

foreach ($relative in $targets) {
    $full = Join-Path $projectRoot $relative

    if (-not (Test-Path -LiteralPath $full)) {
        Write-Host "跳过  $relative（不存在）" -ForegroundColor DarkGray
        $skipped++
        continue
    }

    $leaf = Split-Path $full -Leaf
    if ($leaf -ne '产物' -and $leaf -ne 'bin' -and $leaf -ne 'obj') {
        Write-Host "拒绝  $relative（目标不是 产物、bin 或 obj）" -ForegroundColor Red
        exit 1
    }

    Remove-Item -LiteralPath $full -Recurse -Force
    Write-Host "已删  $relative" -ForegroundColor Green
    $removed++
}

Write-Host ""
Write-Host "清理完成：删除 $removed 个，跳过 $skipped 个"
Write-Host "Storage 未触碰，Projects 下的稿件与运行时数据保持原样"
exit 0
