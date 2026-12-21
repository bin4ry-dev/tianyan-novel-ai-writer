using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Appearance.Typography;

public static class TypographyText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Appearance.Typography.Resources.TypographyText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionInterfaceFont => Manager.Text();

    public static string HintSearch => Manager.Text();

    public static string FieldFamily => Manager.Text();

    public static string HintFamily => Manager.Text();

    public static string AccessFamily => Manager.Text();

    public static string FieldMono => Manager.Text();

    public static string HintMono => Manager.Text();

    public static string AccessMono => Manager.Text();

    public static string MonoBuiltIn => Manager.Text();

    public static string FieldSize => Manager.Text();

    public static string HintSize => Manager.Text();

    public static string AccessSize => Manager.Text();

    public static string FieldWeight => Manager.Text();

    public static string HintWeight => Manager.Text();

    public static string AccessWeight => Manager.Text();

    public static string WeightNormal => Manager.Text();

    public static string WeightMedium => Manager.Text();

    public static string WeightSemiBold => Manager.Text();

    public static string FieldScale => Manager.Text();

    public static string HintScale => Manager.Text();

    public static string AccessScale => Manager.Text();

    public static string FieldPreview => Manager.Text();

    public static string PreviewSample => Manager.Text();

    public static string NotifySavedTitle => Manager.Text();

    public static string SizeChoice(double size)
    {
        return Manager.Format(nameof(SizeChoice), size);
    }

    public static string ScaleChoice(double scale)
    {
        return Manager.Format(nameof(ScaleChoice), scale);
    }

    public static string NotifySavedFollowingSystem(double size)
    {
        return Manager.Format(nameof(NotifySavedFollowingSystem), SizeChoice(size));
    }

    public static string NotifySavedWithFamily(string family, double size)
    {
        return Manager.Format(nameof(NotifySavedWithFamily), family, SizeChoice(size));
    }
}
