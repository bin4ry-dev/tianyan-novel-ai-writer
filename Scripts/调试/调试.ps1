$ErrorActionPreference = 'Stop'

chcp 65001 > $null
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $projectRoot 'Core\App\天衍.csproj'
$exe = Join-Path $projectRoot '产物\Debug\net10.0-windows\天衍.exe'
$logDir = Join-Path $projectRoot 'Storage\Log'

if (-not (Test-Path -LiteralPath $project)) {
    Write-Host "未找到 $project" -ForegroundColor Red
    Write-Host "脚本不在 天衍\Scripts\调试\ 下，已中止" -ForegroundColor Red
    Read-Host "按 Enter 关闭"
    exit 1
}

$jobSource = @'
using System;
using System.Runtime.InteropServices;

public static class TianYanDebugJob
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpInfo, uint cbInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimits;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    private const int ExtendedLimitInformationClass = 9;
    private const uint KillOnJobClose = 0x2000;

    private static IntPtr jobHandle = IntPtr.Zero;

    public static bool Create()
    {
        jobHandle = CreateJobObjectW(IntPtr.Zero, null);
        if (jobHandle == IntPtr.Zero)
        {
            return false;
        }

        ExtendedLimitInformation info = new ExtendedLimitInformation();
        info.BasicLimits.LimitFlags = KillOnJobClose;

        int size = Marshal.SizeOf(typeof(ExtendedLimitInformation));
        IntPtr buffer = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.StructureToPtr(info, buffer, false);
            return SetInformationJobObject(jobHandle, ExtendedLimitInformationClass, buffer, (uint)size);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static bool Assign(IntPtr processHandle)
    {
        if (jobHandle == IntPtr.Zero)
        {
            return false;
        }

        return AssignProcessToJobObject(jobHandle, processHandle);
    }
}
'@

if (-not ('TianYanDebugJob' -as [type])) {
    Add-Type -TypeDefinition $jobSource
}

Write-Host "编译 Debug ..."
dotnet build $project -c Debug -v q --nologo

if ($LASTEXITCODE -ne 0) {
    Write-Host "编译失败，退出码 $LASTEXITCODE，未启动" -ForegroundColor Red
    Read-Host "按 Enter 关闭"
    exit $LASTEXITCODE
}

if (-not (Test-Path -LiteralPath $exe)) {
    Write-Host "未找到产物 $exe" -ForegroundColor Red
    Read-Host "按 Enter 关闭"
    exit 1
}

if (-not (Test-Path -LiteralPath $logDir)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}

$stdoutLog = Join-Path $env:TEMP '天衍调试输出.log'
$stderrLog = Join-Path $env:TEMP '天衍调试错误.log'

foreach ($stale in @($stdoutLog, $stderrLog)) {
    if (Test-Path -LiteralPath $stale) {
        Remove-Item -LiteralPath $stale -Force -ErrorAction SilentlyContinue
    }
}

foreach ($pattern in @('调试输出-*.log', '调试错误-*.log', '调试输出.log', '调试错误.log')) {
    Get-ChildItem -LiteralPath $logDir -Filter $pattern -File -ErrorAction SilentlyContinue |
        Remove-Item -Force -ErrorAction SilentlyContinue
}

$env:TY_LOG_LEVEL = 'Debug'
$env:TY_LOG_CONSOLE = '1'
$env:DOTNET_ENVIRONMENT = 'Development'
$env:TY_STORAGE_ROOT = Join-Path $projectRoot 'Storage'

$endpointFile = Join-Path $env:TY_STORAGE_ROOT 'Framework\Membership\Settings\服务器.json'

if ($env:TY_MEMBERSHIP_ENDPOINT) {
    $endpointNote = "$env:TY_MEMBERSHIP_ENDPOINT  来自环境变量 TY_MEMBERSHIP_ENDPOINT，正式包不认这个变量"
}
elseif (Test-Path -LiteralPath $endpointFile) {
    $endpointNote = "按 $endpointFile 指定的地址，正式包不认这个文件"
}
else {
    $endpointNote = '内置正式服务器地址，和正式包同一套验证'
}

$jobReady = [TianYanDebugJob]::Create()

Write-Host ""
Write-Host "启动：$exe --debug"
Write-Host "环境：TY_LOG_LEVEL=Debug  DOTNET_ENVIRONMENT=Development"
Write-Host "存储：$env:TY_STORAGE_ROOT"
Write-Host "授权：$endpointNote"
Write-Host "日志：$(Join-Path $logDir '天衍-<日期>.log')  程序唯一的日志，下面实时跟读它"
Write-Host "捕获：$stdoutLog"
Write-Host "      $stderrLog  进程级崩溃与外部组件噪音都落这里"
Write-Host "过滤：输入法这类外部组件写进 stderr 的行不显示、不计入失败，退出时报条数"

function Get-AppLogFile([string]$directory) {
    return Get-ChildItem -LiteralPath $directory -Filter '天衍-*.log' -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
}

function Open-TailReader([string]$path, [long]$offset) {
    $stream = [System.IO.FileStream]::new(
        $path,
        [System.IO.FileMode]::OpenOrCreate,
        [System.IO.FileAccess]::Read,
        [System.IO.FileShare]::ReadWrite)

    if ($offset -gt 0 -and $offset -le $stream.Length) {
        $stream.Position = $offset
    }

    return [System.IO.StreamReader]::new($stream, [System.Text.Encoding]::UTF8)
}

function Write-PendingLines($reader, $color) {
    $wrote = $false

    while ($null -ne ($line = $reader.ReadLine())) {
        Write-Host $line -ForegroundColor $color
        $wrote = $true
    }

    return $wrote
}

$foreignNoise = [ordered]@{
    '^libpng (warning|error):' = '搜狗输入法 SogouTSF.ime 自带的 libpng'
}

$foreignCounts = [ordered]@{}

function Get-ForeignNoiseSource([string]$line) {
    foreach ($rule in $script:foreignNoise.GetEnumerator()) {
        if ($line -match $rule.Key) {
            return $rule.Value
        }
    }

    return $null
}

function Write-PendingErrors($reader) {
    $sawOwn = $false

    while ($null -ne ($line = $reader.ReadLine())) {
        if ($line.Trim().Length -eq 0) {
            continue
        }

        $source = Get-ForeignNoiseSource $line

        if ($null -ne $source) {
            if ($script:foreignCounts.Contains($source)) {
                $script:foreignCounts[$source] = $script:foreignCounts[$source] + 1
            }
            else {
                $script:foreignCounts[$source] = 1
            }

            continue
        }

        Write-Host $line -ForegroundColor Red
        $sawOwn = $true
    }

    return $sawOwn
}

$existingLog = Get-AppLogFile $logDir
$appLogPath = $null
$appOffset = 0

if ($null -ne $existingLog) {
    $appLogPath = $existingLog.FullName
    $appOffset = $existingLog.Length
}

$started = Get-Date
$proc = Start-Process -FilePath $exe -ArgumentList '--debug' -RedirectStandardOutput $stdoutLog -RedirectStandardError $stderrLog -PassThru

$bound = $false
if ($jobReady) {
    $bound = [TianYanDebugJob]::Assign($proc.Handle)
}

Write-Host ""
Write-Host "已启动，PID $($proc.Id)" -ForegroundColor Green

if ($bound) {
    Write-Host "关闭本窗口会一并结束程序；关闭程序窗口本窗口也会自动退出。" -ForegroundColor DarkGray
}
else {
    Write-Host "警告：进程未能绑定到作业对象，关闭本窗口不会自动结束程序。" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "---------------- 实时日志 ----------------" -ForegroundColor DarkGray

$appReader = $null
if ($null -ne $appLogPath) {
    $appReader = Open-TailReader $appLogPath $appOffset
}

$errReader = Open-TailReader $stderrLog 0
$sawError = $false

function Sync-AppReader {
    $newest = Get-AppLogFile $logDir

    if ($null -eq $newest) {
        return
    }

    if ($null -eq $script:appReader) {
        $script:appLogPath = $newest.FullName
        $script:appReader = Open-TailReader $script:appLogPath 0
        return
    }

    if ($newest.FullName -ne $script:appLogPath) {
        $script:appReader.Dispose()
        $script:appLogPath = $newest.FullName
        $script:appReader = Open-TailReader $script:appLogPath 0
    }
}

try {
    while (-not $proc.HasExited) {
        Sync-AppReader

        if ($null -ne $appReader) {
            Write-PendingLines $appReader 'Gray' | Out-Null
        }

        if (Write-PendingErrors $errReader) {
            $sawError = $true
        }

        Start-Sleep -Milliseconds 200
    }

    Sync-AppReader

    if ($null -ne $appReader) {
        Write-PendingLines $appReader 'Gray' | Out-Null
    }

    if (Write-PendingErrors $errReader) {
        $sawError = $true
    }
}
finally {
    if ($null -ne $appReader) {
        $appReader.Dispose()
    }

    $errReader.Dispose()

    if (-not $proc.HasExited) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    }
}

$seconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 1)

$exitCode = $null
try {
    $proc.Refresh()
    $exitCode = $proc.ExitCode
}
catch {
    $exitCode = $null
}

$shownCode = if ($null -eq $exitCode) { '未知（进程被外部结束）' } else { $exitCode }

Write-Host "---------------- 日志结束 ----------------" -ForegroundColor DarkGray
Write-Host ""
Write-Host "已退出：退出码 $shownCode，运行 $seconds 秒"
Write-Host "日志文件：$(if ($null -ne $appLogPath) { $appLogPath } else { Join-Path $logDir '天衍-<日期>.log 未生成' })"

if ($sawError) {
    Write-Host "崩溃捕获：$stderrLog" -ForegroundColor Yellow
}

if ($foreignCounts.Count -gt 0) {
    $filtered = ($foreignCounts.Values | Measure-Object -Sum).Sum
    Write-Host "已过滤 $filtered 行与程序无关的输出，原文仍在 $stderrLog" -ForegroundColor DarkGray

    foreach ($entry in $foreignCounts.GetEnumerator()) {
        Write-Host "  $($entry.Value) 行  $($entry.Key)" -ForegroundColor DarkGray
    }
}

$failed = $sawError -or ($null -ne $exitCode -and $exitCode -ne 0)

if ($failed) {
    Write-Host ""
    Read-Host "上面有异常信息，按 Enter 关闭"
}

exit $(if ($null -eq $exitCode) { 0 } else { $exitCode })
