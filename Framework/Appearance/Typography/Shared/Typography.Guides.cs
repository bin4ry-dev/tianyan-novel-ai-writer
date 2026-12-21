using TY.Framework.UI.Collections;
using TY.Framework.UI.Guides;

namespace TY.Framework.Appearance.Typography;

public static class TypographyGuides
{
    public static GuideTopic Page => new(
        TypographyText.NavigationTitle,
        [
            new GuideNote(CollectionsText.Search, TypographyText.HintSearch),
            new GuideNote(TypographyText.FieldFamily, TypographyText.HintFamily),
            new GuideNote(TypographyText.FieldMono, TypographyText.HintMono),
            new GuideNote(TypographyText.FieldSize, TypographyText.HintSize),
            new GuideNote(TypographyText.FieldWeight, TypographyText.HintWeight),
            new GuideNote(TypographyText.FieldScale, TypographyText.HintScale)
        ]);
}
