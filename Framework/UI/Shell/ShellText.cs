using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Shell;

public static class ShellText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Shell.Resources.ShellText");

    public static string ToggleLeftBar => Manager.Text();

    public static string Minimize => Manager.Text();

    public static string Maximize => Manager.Text();

    public static string Restore => Manager.Text();

    public static string Close => Manager.Text();

    public static string Pin => Manager.Text();

    public static string Unpin => Manager.Text();

    public static string AccessProjectSplitter => Manager.Text();

    public static string AccessTabStrip => Manager.Text();

    public static string CloseAllTabs => Manager.Text();

    public static string CloseAllTabsHint => Manager.Text();

    public static string AccessChatSplitter => Manager.Text();

    public static string AttachmentTooLargeTitle => Manager.Text();

    public static string AttachmentTooLargeMessage(int maximumKilobytes)
    {
        return Manager.Format(nameof(AttachmentTooLargeMessage), maximumKilobytes);
    }

    public static string Confirm => Manager.Text();
}
