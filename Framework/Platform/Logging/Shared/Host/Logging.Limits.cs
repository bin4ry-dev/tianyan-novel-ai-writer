using System;

namespace TY.Framework.Platform.Logging;

public static class LogLimits
{
    public const int EventCharacters = 3000;

    public const int EventBytes = 16 * 1024;

    public const int QueueCapacity = 512;

    public const int ErrorReserve = 64;

    public const int LogStackFrames = 8;

    public const int ReportStackFrames = 20;

    public const int RoutinePerSecond = 20;

    public const int WarningPerSecond = 10;

    public const int ErrorPerSecond = 10;

    public const int MaximumRetainedDays = 30;

    public const int MaximumFileMegabytes = 20;

    public const int MaximumTotalMegabytes = 200;

    public static int RetainedDays(int value) => Math.Clamp(value, 1, MaximumRetainedDays);

    public static int FileMegabytes(int value) => Math.Clamp(value, 1, MaximumFileMegabytes);

    public static int TotalMegabytes(int value, int fileMegabytes) =>
        Math.Clamp(value, FileMegabytes(fileMegabytes), MaximumTotalMegabytes);
}
