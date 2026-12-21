using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Data.Backup;

public static class BackupText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Data.Backup.Resources.BackupText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionBackup => Manager.Text();

    public static string HintBackup => Manager.Text();

    public static string FieldSources => Manager.Text();

    public static string AccessSources => Manager.Text();

    public static string ButtonBackup => Manager.Text();

    public static string SourceProjects => Manager.Text();

    public static string SectionPoints => Manager.Text();

    public static string HintPoints => Manager.Text();

    public static string PointNone => Manager.Text();

    public static string PointUnreadable => Manager.Text();

    public static string AccessPoints => Manager.Text();

    public static string ButtonRestore => Manager.Text();

    public static string ButtonDelete => Manager.Text();

    public static string ButtonOpenDirectory => Manager.Text();

    public static string ButtonRefresh => Manager.Text();

    public static string SectionRetention => Manager.Text();

    public static string FieldRetainedCount => Manager.Text();

    public static string HintRetainedCount => Manager.Text();

    public static string AccessRetainedCount => Manager.Text();

    public static string RestoreTitle => Manager.Text();

    public static string RestoreMessage => Manager.Text();

    public static string RestoreConfirm => Manager.Text();

    public static string DeleteTitle => Manager.Text();

    public static string DeleteMessage => Manager.Text();

    public static string DeleteConfirm => Manager.Text();

    public static string StatusDeleted => Manager.Text();

    public static string StatusDeleteFailed => Manager.Text();

    public static string StatusCanceled => Manager.Text();

    public static string StatusFailed => Manager.Text();

    public static string StatusNothingSelected => Manager.Text();

    public static string StatusUnreadable => Manager.Text();

    public static string StatusTooNew => Manager.Text();

    public static string StatusOpenDirectoryFailed => Manager.Text();

    public static string NotifyBackedUpTitle => Manager.Text();

    public static string NotifyRestoredTitle => Manager.Text();

    public static string RetentionCount(int count)
    {
        return Manager.Format(nameof(RetentionCount), count);
    }

    public static string SizeKilobytes(double value)
    {
        return Manager.Format(nameof(SizeKilobytes), value);
    }

    public static string SizeMegabytes(double value)
    {
        return Manager.Format(nameof(SizeMegabytes), value);
    }

    public static string PointSummary(int files, string size)
    {
        return Manager.Format(nameof(PointSummary), files, size);
    }

    public static string PointSummaryWithSkips(int files, string size, int skipped)
    {
        return Manager.Format(nameof(PointSummaryWithSkips), files, size, skipped);
    }

    public static string StatusBackingUp(int percent)
    {
        return Manager.Format(nameof(StatusBackingUp), percent);
    }

    public static string StatusRestoring(int percent)
    {
        return Manager.Format(nameof(StatusRestoring), percent);
    }

    public static string StatusBackedUp(int files)
    {
        return Manager.Format(nameof(StatusBackedUp), files);
    }

    public static string StatusRestored(int written)
    {
        return Manager.Format(nameof(StatusRestored), written);
    }

    public static string StatusRestoredWithSkips(int written, int skipped)
    {
        return Manager.Format(nameof(StatusRestoredWithSkips), written, skipped);
    }

    public static string NotifyBackedUpMessage(int files)
    {
        return Manager.Format(nameof(NotifyBackedUpMessage), files);
    }

    public static string NotifyRestoredMessage(int written)
    {
        return Manager.Format(nameof(NotifyRestoredMessage), written);
    }
}
