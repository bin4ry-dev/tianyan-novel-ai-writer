using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Documents;

public static class DocumentsText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Documents.Resources.DocumentsText");

    public static string HomeTab => Manager.Text();

    public static string HomeHint => Manager.Text();

    public static string MenuClose => Manager.Text();

    public static string MenuCloseOthers => Manager.Text();

    public static string MenuCloseAll => Manager.Text();
}
