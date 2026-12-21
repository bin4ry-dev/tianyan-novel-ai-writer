using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Menus;

public static class MenuText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Menus.Resources.MenuText");

    public static string Refresh => Manager.Text();

    public static string CollapseAll => Manager.Text();

    public static string Cut => Manager.Text();

    public static string Copy => Manager.Text();

    public static string Paste => Manager.Text();

    public static string SelectAll => Manager.Text();
}
