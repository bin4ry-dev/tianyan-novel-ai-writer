using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Guides;

public static class GuidesText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Guides.Resources.GuidesText");

    public static string Title => Manager.Text();

    public static string Hint => Manager.Text();

    public static string Close => Manager.Text();
}
