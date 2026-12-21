using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.General.Notifications;

public static class NotificationsText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.General.Notifications.Resources.NotificationsText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionPopup => Manager.Text();

    public static string FieldEnabled => Manager.Text();

    public static string HintPopup => Manager.Text();

    public static string CheckEnabled => Manager.Text();

    public static string FieldPlacement => Manager.Text();

    public static string AccessPlacement => Manager.Text();

    public static string FieldDuration => Manager.Text();

    public static string AccessDuration => Manager.Text();

    public static string FieldVisibleCount => Manager.Text();

    public static string FieldHover => Manager.Text();

    public static string CheckHover => Manager.Text();

    public static string AccessHover => Manager.Text();

    public static string FieldMinimumLevel => Manager.Text();

    public static string FieldSound => Manager.Text();

    public static string CheckSound => Manager.Text();

    public static string AccessSound => Manager.Text();

    public static string FieldQuiet => Manager.Text();

    public static string CheckQuiet => Manager.Text();

    public static string FieldQuietRange => Manager.Text();

    public static string AccessQuietFrom => Manager.Text();

    public static string AccessQuietTo => Manager.Text();

    public static string QuietRangeSeparator => Manager.Text();

    public static string SectionTest => Manager.Text();

    public static string HintTest => Manager.Text();

    public static string ButtonClearVisible => Manager.Text();

    public static string SectionHistory => Manager.Text();

    public static string HintHistory => Manager.Text();

    public static string AccessHistory => Manager.Text();

    public static string StatusEmptyHistory => Manager.Text();

    public static string ButtonClearHistory => Manager.Text();

    public static string AccessClearHistory => Manager.Text();

    public static string SampleMessage => Manager.Text();

    public static string StatusHistoryCleared => Manager.Text();

    public static string StatusSaved => Manager.Text();

    public static string StatusVisibleCleared => Manager.Text();

    public static string StatusDisabled => Manager.Text();

    public static string ValidationQuietFormat => Manager.Text();

    public static string ValidationQuietSame => Manager.Text();

    public static string PlacementBottomRight => Manager.Text();

    public static string PlacementTopRight => Manager.Text();

    public static string PlacementBottomLeft => Manager.Text();

    public static string PlacementTopLeft => Manager.Text();

    public static string PlacementBottomCenter => Manager.Text();

    public static string PlacementTopCenter => Manager.Text();

    public static string LevelInformation => Manager.Text();

    public static string LevelSuccess => Manager.Text();

    public static string LevelWarning => Manager.Text();

    public static string LevelError => Manager.Text();

    public static string ValidationDuration(int minimum, int maximum)
    {
        return Manager.Format(nameof(ValidationDuration), minimum, maximum);
    }

    public static string ValidationVisibleCount(int minimum, int maximum)
    {
        return Manager.Format(nameof(ValidationVisibleCount), minimum, maximum);
    }

    public static string StatusTestSent(string level)
    {
        return Manager.Format(nameof(StatusTestSent), level);
    }
}
