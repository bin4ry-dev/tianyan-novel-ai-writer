using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Collections;

public static class CollectionsText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Collections.Resources.CollectionsText");

    public static string Search => Manager.Text();

    public static string SearchClose => Manager.Text();

    public static string PageSize => Manager.Text();

    public static string PreviousPage => Manager.Text();

    public static string NextPage => Manager.Text();

    public static string ToggleLayout => Manager.Text();

    public static string NoMatch => Manager.Text();

    public static string PageSummary(int page, int count, int total)
    {
        return Manager.Format(nameof(PageSummary), page, count, total);
    }
}
