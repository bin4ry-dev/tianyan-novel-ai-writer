using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Platform.About;

public static class AboutText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Platform.About.Resources.AboutText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionMachine => Manager.Text();

    public static string AccessEntries => Manager.Text();

    public static string ButtonCopyDiagnostics => Manager.Text();

    public static string ButtonOpenDataDirectory => Manager.Text();

    public static string ButtonOpenLogDirectory => Manager.Text();

    public static string SectionPackages => Manager.Text();

    public static string HintPackages => Manager.Text();

    public static string AccessPackages => Manager.Text();

    public static string LabelVersion => Manager.Text();

    public static string LabelBuildTime => Manager.Text();

    public static string LabelMode => Manager.Text();

    public static string LabelDataRoot => Manager.Text();

    public static string LabelLogRoot => Manager.Text();

    public static string LabelRuntime => Manager.Text();

    public static string LabelOperatingSystem => Manager.Text();

    public static string LabelArchitecture => Manager.Text();

    public static string ModePortable => Manager.Text();

    public static string ModeInstalled => Manager.Text();

    public static string UnknownBuildTime => Manager.Text();

    public static string StatusCopied => Manager.Text();

    public static string StatusCopyFailed => Manager.Text();

    public static string PurposeDependencyInjection => Manager.Text();

    public static string PurposeLoggingAbstractions => Manager.Text();

    public static string PurposeMvvm => Manager.Text();

    public static string PurposeToast => Manager.Text();

    public static string PurposeTray => Manager.Text();

    public static string PurposeMarkdown => Manager.Text();

    public static string PurposeVirtualText => Manager.Text();

    public static string PurposeDragDrop => Manager.Text();

    public static string PurposeSerilog => Manager.Text();

    public static string PurposeSerilogBridge => Manager.Text();

    public static string PurposeSerilogFile => Manager.Text();

    public static string PurposeSerilogAsync => Manager.Text();

    public static string PurposeSerilogConsole => Manager.Text();

    public static string PurposeAiMiddleware => Manager.Text();

    public static string PurposeAiOpenAI => Manager.Text();

    public static string PurposeOpenAI => Manager.Text();

    public static string PurposeAnthropic => Manager.Text();

    public static string PurposeGemini => Manager.Text();

    public static string PurposeAgents => Manager.Text();

    public static string PurposeWorkflows => Manager.Text();

    public static string PurposeRateLimiting => Manager.Text();

    public static string PurposeSqlite => Manager.Text();

    public static string PurposeOnnxRuntime => Manager.Text();

    public static string PurposeTokenizers => Manager.Text();

    public static string PurposeHtmlParsing => Manager.Text();

    public static string PurposeReadability => Manager.Text();

    public static string HintData => Manager.Text();

    public static string StatusOpenDataDirectoryFailed(string path)
    {
        return Manager.Format(nameof(StatusOpenDataDirectoryFailed), path);
    }

    public static string StatusOpenLogDirectoryFailed(string path)
    {
        return Manager.Format(nameof(StatusOpenLogDirectoryFailed), path);
    }
}
