using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Data.Cleanup;

public static class CleanupText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Data.Cleanup.Resources.CleanupText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionUsage => Manager.Text();

    public static string FieldUsage => Manager.Text();

    public static string HintUsage => Manager.Text();

    public static string ButtonMeasure => Manager.Text();

    public static string UsageUnknown => Manager.Text();

    public static string UsageNone => Manager.Text();

    public static string SectionDirectories => Manager.Text();

    public static string AccessDirectories => Manager.Text();

    public static string HintDirectories => Manager.Text();

    public static string HintSafety => Manager.Text();

    public static string DirectoryNone => Manager.Text();

    public static string ButtonClean => Manager.Text();

    public static string ButtonOpenDirectory => Manager.Text();

    public static string CleanTitle => Manager.Text();

    public static string CleanMessage => Manager.Text();

    public static string CleanConfirm => Manager.Text();

    public static string StatusMeasuring => Manager.Text();

    public static string StatusMeasured => Manager.Text();

    public static string StatusNothingToClean => Manager.Text();

    public static string StatusCanceled => Manager.Text();

    public static string StatusFailed => Manager.Text();

    public static string StatusOpenDirectoryFailed => Manager.Text();

    public static string NotifyCleanedTitle => Manager.Text();

    public static string StatusCleaning(int percent)
    {
        return Manager.Format(nameof(StatusCleaning), percent);
    }

    public static string FolderSummary(string size, int files)
    {
        return Manager.Format(nameof(FolderSummary), size, files);
    }

    public static string SizeKilobytes(double value)
    {
        return Manager.Format(nameof(SizeKilobytes), value);
    }

    public static string SizeMegabytes(double value)
    {
        return Manager.Format(nameof(SizeMegabytes), value);
    }

    public static string UsageSummary(string size, int files)
    {
        return Manager.Format(nameof(UsageSummary), size, files);
    }

    public static string UsageSummaryWithSkips(string size, int files, int skipped)
    {
        return Manager.Format(nameof(UsageSummaryWithSkips), size, files, skipped);
    }

    public static string StatusCleaned(int files, string freed)
    {
        return Manager.Format(nameof(StatusCleaned), files, freed);
    }

    public static string StatusCleanedWithSkips(int files, string freed, int skipped)
    {
        return Manager.Format(nameof(StatusCleanedWithSkips), files, freed, skipped);
    }

    public static string NotifyCleanedMessage(string freed)
    {
        return Manager.Format(nameof(NotifyCleanedMessage), freed);
    }
}
