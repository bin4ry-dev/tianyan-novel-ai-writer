using System.Resources;

namespace TY.Framework.UI.Text;

public static class FormText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Text.Resources.FormText");

    public static string Save => Manager.Text();

    public static string Reset => Manager.Text();

    public static string Confirm => Manager.Text();

    public static string Cancel => Manager.Text();

    public static string Name => Manager.Text();

    public static string FollowSystem => Manager.Text();

    public static string ConfigFile => Manager.Text();

    public static string OpenConfigDirectory => Manager.Text();

    public static string OpenConfigDirectoryFailed => Manager.Text();

    public static string StatusSaved => Manager.Text();

    public static string StatusUnsaved => Manager.Text();

    public static string StatusReset => Manager.Text();
}
