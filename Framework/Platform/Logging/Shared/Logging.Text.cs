using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Platform.Logging;

public static class LoggingText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Platform.Logging.Resources.LoggingText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionRetention => Manager.Text();

    public static string FieldLevel => Manager.Text();

    public static string AccessLevel => Manager.Text();

    public static string FieldRetainedDays => Manager.Text();

    public static string FieldFileLimit => Manager.Text();

    public static string AccessFileLimit => Manager.Text();

    public static string FieldTotalLimit => Manager.Text();

    public static string AccessTotalLimit => Manager.Text();

    public static string ButtonVerbose => Manager.Text();

    public static string SectionModules => Manager.Text();

    public static string HintRecording => Manager.Text();

    public static string HintModules => Manager.Text();

    public static string FieldPrefix => Manager.Text();

    public static string FieldModuleLevel => Manager.Text();

    public static string AccessModuleLevel => Manager.Text();

    public static string ButtonAddModule => Manager.Text();

    public static string AccessAddModule => Manager.Text();

    public static string AccessModuleList => Manager.Text();

    public static string ButtonRemoveModule => Manager.Text();

    public static string AccessRemoveModule => Manager.Text();

    public static string SectionFiles => Manager.Text();

    public static string ButtonOpenDirectory => Manager.Text();

    public static string ButtonRefresh => Manager.Text();

    public static string ButtonClearFiles => Manager.Text();

    public static string ButtonCancelClear => Manager.Text();

    public static string SectionPreview => Manager.Text();

    public static string SectionCrash => Manager.Text();

    public static string CheckCrashPrompt => Manager.Text();

    public static string HintCrash => Manager.Text();

    public static string ButtonOpenCrashDirectory => Manager.Text();

    public static string ButtonClearCrashes => Manager.Text();

    public static string ButtonCopyLatestCrash => Manager.Text();

    public static string AccessCrashList => Manager.Text();

    public static string NoCrashes => Manager.Text();

    public static string CrashPending => Manager.Text();

    public static string CrashOriginDispatcher => Manager.Text();

    public static string CrashOriginBackground => Manager.Text();

    public static string CrashPromptTitle => Manager.Text();

    public static string CrashPromptConfirm => Manager.Text();

    public static string StatusCrashCopied => Manager.Text();

    public static string StatusCrashCopyFailed => Manager.Text();

    public static string StatusOpenCrashDirectoryFailed => Manager.Text();

    public static string AccessPreview => Manager.Text();

    public static string HintPreview => Manager.Text();

    public static string PendingSummary => Manager.Text();

    public static string NoFiles => Manager.Text();

    public static string LevelVerbose => Manager.Text();

    public static string LevelDebug => Manager.Text();

    public static string LevelInformation => Manager.Text();

    public static string LevelWarning => Manager.Text();

    public static string LevelError => Manager.Text();

    public static string LevelFatal => Manager.Text();

    public static string ValidationRetainedDays => Manager.Text();

    public static string ValidationFileLimit => Manager.Text();

    public static string ValidationTotalLimit => Manager.Text();

    public static string StatusLevelApplied => Manager.Text();

    public static string StatusSaved => Manager.Text();

    public static string StatusVerboseOn => Manager.Text();

    public static string StatusVerboseOff => Manager.Text();

    public static string StatusModuleAdded => Manager.Text();

    public static string StatusModuleRemoved => Manager.Text();

    public static string StatusRefreshed => Manager.Text();

    public static string StatusOpenDirectoryFailed => Manager.Text();

    public static string StatusNothingCleared => Manager.Text();

    public static string StatusClearCanceled => Manager.Text();

    public static string NotifySavedTitle => Manager.Text();

    public static string NotifySavedMessage => Manager.Text();

    public static string NotifyClearedTitle => Manager.Text();

    public static string NotifyNothingCleared => Manager.Text();

    public static string NotifyCanceledTitle => Manager.Text();

    public static string NotifyCanceledMessage => Manager.Text();

    public static string FileSummary(int count, double megabytes)
    {
        return Manager.Format(nameof(FileSummary), count, megabytes);
    }

    public static string StatusCleared(int deleted)
    {
        return Manager.Format(nameof(StatusCleared), deleted);
    }

    public static string NotifyClearedMessage(int deleted)
    {
        return Manager.Format(nameof(NotifyClearedMessage), deleted);
    }

    public static string CrashSummary(int count)
    {
        return Manager.Format(nameof(CrashSummary), count);
    }

    public static string CrashEntry(string time, string summary)
    {
        return Manager.Format(nameof(CrashEntry), time, summary);
    }

    public static string CrashPromptMessage(string path)
    {
        return Manager.Format(nameof(CrashPromptMessage), path);
    }

    public static string CrashReportHeader(
        string brand,
        string time,
        string version,
        string origin,
        string runtime,
        string operatingSystem)
    {
        return Manager.Format(nameof(CrashReportHeader), brand, time, version, origin, runtime, operatingSystem);
    }

    public static string StatusCrashesCleared(int deleted)
    {
        return Manager.Format(nameof(StatusCrashesCleared), deleted);
    }
}
