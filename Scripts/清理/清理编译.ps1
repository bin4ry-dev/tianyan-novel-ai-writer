$ErrorActionPreference = 'Stop'

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$marker = Join-Path $projectRoot 'Core\App\天衍.csproj'

if (-not (Test-Path -LiteralPath $marker)) {
    Write-Host "未找到 $marker" -ForegroundColor Red
    Write-Host "脚本不在 天衍\Scripts\清理\ 下，已中止" -ForegroundColor Red
    exit 1
}

Write-Host "项目根目录：$projectRoot"
Write-Host ""

$removed = 0
$skipped = 0

Push-Location -LiteralPath $projectRoot

try {
    if (Test-Path -LiteralPath '产物' -PathType Container) {
        Remove-Item -LiteralPath '产物' -Recurse -Force
        Write-Host "已删  产物" -ForegroundColor Green
        $removed++
    }
    else {
        Write-Host "跳过  产物（不存在）" -ForegroundColor DarkGray
        $skipped++
    }

    if (Test-Path -LiteralPath 'Core\App\bin' -PathType Container) {
        Remove-Item -LiteralPath 'Core\App\bin' -Recurse -Force
        Write-Host "已删  Core\App\bin" -ForegroundColor Green
        $removed++
    }
    else {
        Write-Host "跳过  Core\App\bin（不存在）" -ForegroundColor DarkGray
        $skipped++
    }

    if (Test-Path -LiteralPath 'Core\App\obj' -PathType Container) {
        Remove-Item -LiteralPath 'Core\App\obj' -Recurse -Force
        Write-Host "已删  Core\App\obj" -ForegroundColor Green
        $removed++
    }
    else {
        Write-Host "跳过  Core\App\obj（不存在）" -ForegroundColor DarkGray
        $skipped++
    }

    if (Test-Path -LiteralPath 'Tests\bin' -PathType Container) {
        Remove-Item -LiteralPath 'Tests\bin' -Recurse -Force
        Write-Host "已删  Tests\bin" -ForegroundColor Green
        $removed++
    }
    else {
        Write-Host "跳过  Tests\bin（不存在）" -ForegroundColor DarkGray
        $skipped++
    }

    if (Test-Path -LiteralPath 'Tests\obj' -PathType Container) {
        Remove-Item -LiteralPath 'Tests\obj' -Recurse -Force
        Write-Host "已删  Tests\obj" -ForegroundColor Green
        $removed++
    }
    else {
        Write-Host "跳过  Tests\obj（不存在）" -ForegroundColor DarkGray
        $skipped++
    }

    $temporaryProjects = Get-ChildItem -LiteralPath 'Core\App' -Filter '天衍_*_wpftmp.csproj' -File -Force

    foreach ($file in $temporaryProjects) {
        Remove-Item -LiteralPath $file.FullName -Force
        Write-Host "已删  Core\App\$($file.Name)" -ForegroundColor Green
        $removed++
    }
}
finally {
    Pop-Location
}

Write-Host ""
Write-Host "清理完成：删除 $removed 个，跳过 $skipped 个"
Write-Host "Storage 未触碰，Projects 下的稿件与运行时数据保持原样"
exit 0
