using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Appearance.Themes;

public static class ThemesText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Appearance.Themes.Resources.ThemesText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionAppearance => Manager.Text();

    public static string FieldPalette => Manager.Text();

    public static string AccessPalette => Manager.Text();

    public static string FieldPreview => Manager.Text();

    public static string AccessPreview => Manager.Text();

    public static string SectionCustom => Manager.Text();

    public static string FieldBase => Manager.Text();

    public static string FieldAccent => Manager.Text();

    public static string AccessName => Manager.Text();

    public static string AccessBase => Manager.Text();

    public static string AccessAccent => Manager.Text();

    public static string ButtonAdd => Manager.Text();

    public static string AccessList => Manager.Text();

    public static string ButtonRemove => Manager.Text();

    public static string AccessRemove => Manager.Text();

    public static string ValidationNameEmpty => Manager.Text();

    public static string ValidationAccent => Manager.Text();

    public static string NotifySavedTitle => Manager.Text();

    public static string NotifyAddedTitle => Manager.Text();

    public static string NotifyRemovedTitle => Manager.Text();

    public static string SwatchAccent => Manager.Text();

    public static string SwatchContent => Manager.Text();

    public static string SwatchChrome => Manager.Text();

    public static string SwatchForeground => Manager.Text();

    public static string SwatchWarn => Manager.Text();

    public static string SwatchOk => Manager.Text();

    public static string PaletteLight => Manager.Text();

    public static string PaletteDark => Manager.Text();

    public static string PaletteSepia => Manager.Text();

    public static string PaletteViolet => Manager.Text();

    public static string PaletteWarmOrange => Manager.Text();

    public static string EffectiveDescription(string palette)
    {
        return Manager.Format(nameof(EffectiveDescription), palette);
    }

    public static string NotifySavedMessage(string palette)
    {
        return Manager.Format(nameof(NotifySavedMessage), palette);
    }

    public static string StatusAdded(string palette)
    {
        return Manager.Format(nameof(StatusAdded), palette);
    }

    public static string NotifyAddedMessage(string palette)
    {
        return Manager.Format(nameof(NotifyAddedMessage), palette);
    }

    public static string StatusRemoved(string palette)
    {
        return Manager.Format(nameof(StatusRemoved), palette);
    }

    public static string NotifyRemovedMessage(string palette)
    {
        return Manager.Format(nameof(NotifyRemovedMessage), palette);
    }
}
