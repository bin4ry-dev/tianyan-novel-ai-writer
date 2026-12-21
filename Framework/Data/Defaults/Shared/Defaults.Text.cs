using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Data.Defaults;

public static class DefaultsText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Data.Defaults.Resources.DefaultsText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionReset => Manager.Text();

    public static string SectionCleanup => Manager.Text();

    public static string SectionPreview => Manager.Text();

    public static string CheckSelected => Manager.Text();

    public static string FieldBulk => Manager.Text();

    public static string FieldLocation => Manager.Text();

    public static string FieldDetail => Manager.Text();

    public static string FieldChildren => Manager.Text();

    public static string AccessScopes => Manager.Text();

    public static string ButtonSelectAll => Manager.Text();

    public static string ButtonSelectNone => Manager.Text();

    public static string ButtonReset => Manager.Text();

    public static string ButtonClean => Manager.Text();

    public static string ButtonToCleanup => Manager.Text();

    public static string ButtonToReset => Manager.Text();

    public static string ButtonRestart => Manager.Text();

    public static string StatusEmptyPreview => Manager.Text();

    public static string HintScopes => Manager.Text();

    public static string HintCleanup => Manager.Text();

    public static string HintPreview => Manager.Text();

    public static string HintRestart => Manager.Text();

    public static string ConfirmTitle => Manager.Text();

    public static string ConfirmButton => Manager.Text();

    public static string PurgeTitle => Manager.Text();

    public static string PurgeButton => Manager.Text();

    public static string StatusCanceled => Manager.Text();

    public static string StatusRestartFailed => Manager.Text();

    public static string NotifyTitle => Manager.Text();

    public static string PurgeNotifyTitle => Manager.Text();

    public static string AreaFramework => Manager.Text();

    public static string AreaModules => Manager.Text();

    public static string AreaServices => Manager.Text();

    public static string AreaLog => Manager.Text();

    public static string DetailReset => Manager.Text();

    public static string DetailFramework => Manager.Text();

    public static string DetailModules => Manager.Text();

    public static string DetailServices => Manager.Text();

    public static string DetailLog => Manager.Text();

    public static string ConfirmMessage(int count)
    {
        return Manager.Format(nameof(ConfirmMessage), count);
    }

    public static string PurgeMessage(int count)
    {
        return Manager.Format(nameof(PurgeMessage), count);
    }

    public static string StatusReset(int count)
    {
        return Manager.Format(nameof(StatusReset), count);
    }

    public static string StatusResetWithFailures(int reset, int failed)
    {
        return Manager.Format(nameof(StatusResetWithFailures), reset, failed);
    }

    public static string NotifyMessage(int count)
    {
        return Manager.Format(nameof(NotifyMessage), count);
    }

    public static string StatusPurging(int percent)
    {
        return Manager.Format(nameof(StatusPurging), percent);
    }

    public static string StatusPurged(int count)
    {
        return Manager.Format(nameof(StatusPurged), count);
    }

    public static string StatusPurgedWithSkips(int count, int skipped)
    {
        return Manager.Format(nameof(StatusPurgedWithSkips), count, skipped);
    }

    public static string PurgeNotifyMessage(int count)
    {
        return Manager.Format(nameof(PurgeNotifyMessage), count);
    }
}
