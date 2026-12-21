@echo off
chcp 65001 >nul
setlocal

set "SCRIPT=%~dp0%~n0.ps1"

if not exist "%SCRIPT%" (
    echo 未找到 "%SCRIPT%"
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" %*
set "CODE=%ERRORLEVEL%"

if not "%CODE%"=="0" echo 生成失败，退出码 %CODE%

pause
endlocal & exit /b %CODE%
