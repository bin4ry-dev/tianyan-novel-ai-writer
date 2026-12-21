using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Data.Cleanup;

public static class CleanupSize
{
    private const double Kilobyte = 1024d;

    private const double Megabyte = 1024d * 1024d;

    public static string Describe(long bytes)
    {
        return bytes < Megabyte
            ? CleanupText.SizeKilobytes(bytes / Kilobyte)
            : CleanupText.SizeMegabytes(bytes / Megabyte);
    }
}

public static class CleanupUsage
{
    public static string Describe(CacheUsage? usage)
    {
        if (usage is null)
        {
            return CleanupText.UsageUnknown;
        }

        if (usage.FileCount == 0 && usage.SkippedCount == 0)
        {
            return CleanupText.UsageNone;
        }

        return usage.SkippedCount == 0
            ? CleanupText.UsageSummary(CleanupSize.Describe(usage.Bytes), usage.FileCount)
            : CleanupText.UsageSummaryWithSkips(CleanupSize.Describe(usage.Bytes), usage.FileCount, usage.SkippedCount);
    }
}

public sealed record CleanupFolder(string Path, string Summary)
{
    public static CleanupFolder From(CacheFolder folder)
    {
        return new CleanupFolder(
            folder.Path,
            CleanupText.FolderSummary(CleanupSize.Describe(folder.Bytes), folder.FileCount));
    }
}
