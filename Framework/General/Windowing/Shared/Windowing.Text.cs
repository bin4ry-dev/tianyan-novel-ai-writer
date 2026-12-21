using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.General.Windowing;

public static class WindowingText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.General.Windowing.Resources.WindowingText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionStartup => Manager.Text();

    public static string FieldLaunchAtLogin => Manager.Text();

    public static string CheckLaunchAtLogin => Manager.Text();

    public static string HintLaunchAtLogin => Manager.Text();

    public static string FieldStartupState => Manager.Text();

    public static string HintStartupState => Manager.Text();

    public static string FieldRememberPlacement => Manager.Text();

    public static string CheckRememberPlacement => Manager.Text();

    public static string HintRememberPlacement => Manager.Text();

    public static string AccessStartupState => Manager.Text();

    public static string StateRemember => Manager.Text();

    public static string StateNormal => Manager.Text();

    public static string StateMaximized => Manager.Text();

    public static string StateMinimized => Manager.Text();

    public static string SectionClose => Manager.Text();

    public static string SectionTray => Manager.Text();

    public static string FieldShowTrayIcon => Manager.Text();

    public static string CheckShowTrayIcon => Manager.Text();

    public static string HintShowTrayIcon => Manager.Text();

    public static string HintClose => Manager.Text();

    public static string FieldCloseAction => Manager.Text();

    public static string AccessCloseAction => Manager.Text();

    public static string CloseActionExit => Manager.Text();

    public static string CloseActionHide => Manager.Text();

    public static string FieldMinimize => Manager.Text();

    public static string CheckMinimize => Manager.Text();

    public static string TrayRestore => Manager.Text();

    public static string TrayHide => Manager.Text();

    public static string TrayExit => Manager.Text();

    public static string ExitTitle => Manager.Text();

    public static string ExitMessage => Manager.Text();

    public static string ExitBusyMessage(string busy)
    {
        return Manager.Format(nameof(ExitBusyMessage), busy);
    }

    public static string ExitConfirm => Manager.Text();

    public static string StatusStartupUnavailable => Manager.Text();

    public static string StatusStartupFailed => Manager.Text();

    public static string NotifySavedTitle => Manager.Text();

    public static string NotifySavedMessage(string startup, string close)
    {
        return Manager.Format(nameof(NotifySavedMessage), startup, close);
    }
}
