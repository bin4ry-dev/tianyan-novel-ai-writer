using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.General.Language;

public static class LanguageText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.General.Language.Resources.LanguageText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionInterface => Manager.Text();

    public static string FieldLanguage => Manager.Text();

    public static string HintLanguage => Manager.Text();

    public static string AccessLanguage => Manager.Text();

    public static string FieldRegionFormat => Manager.Text();

    public static string HintRegionFormat => Manager.Text();

    public static string AccessRegionFormat => Manager.Text();

    public static string RegionFollowLanguage => Manager.Text();

    public static string FieldEffective => Manager.Text();

    public static string HintCoverage => Manager.Text();

    public static string CoverageComplete => Manager.Text();

    public static string CoveragePending => Manager.Text();

    public static string ButtonRestartNow => Manager.Text();

    public static string StatusRestart => Manager.Text();

    public static string StatusRestartFailed => Manager.Text();

    public static string StatusPending => Manager.Text();

    public static string NotifySavedTitle => Manager.Text();

    public static string DualName(string native, string display)
    {
        return Manager.Format(nameof(DualName), native, display);
    }

    public static string CoveragePartial(int percent)
    {
        return Manager.Format(nameof(CoveragePartial), percent);
    }

    public static string EffectiveFormats(string culture)
    {
        return Manager.Format(nameof(EffectiveFormats), culture);
    }

    public static string NotifySavedMessage(string language)
    {
        return Manager.Format(nameof(NotifySavedMessage), language);
    }

    public static string EffectiveDescription(string language)
    {
        return Manager.Format(nameof(EffectiveDescription), language);
    }
}
