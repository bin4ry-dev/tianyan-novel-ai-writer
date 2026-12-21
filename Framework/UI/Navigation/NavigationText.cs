using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Navigation;

public static class NavigationText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Navigation.Resources.NavigationText");

    public static string GroupAppearance => Manager.Text();

    public static string GroupGeneral => Manager.Text();

    public static string GroupData => Manager.Text();

    public static string GroupPlatform => Manager.Text();

    public static string GroupAssistant => Manager.Text();

    public static string SettingsEntry => Manager.Text();

    public static string AssistantEntry => Manager.Text();

    public static string AccessTree => Manager.Text();
}
