using TY.Framework.UI.Guides;

namespace TY.Framework.General.Language;

public static class LanguageGuides
{
    public static GuideTopic Page => new(
        LanguageText.NavigationTitle,
        [
            new GuideNote(LanguageText.FieldLanguage, LanguageText.HintLanguage),
            new GuideNote(LanguageText.FieldRegionFormat, LanguageText.HintRegionFormat),
            new GuideNote(LanguageText.FieldEffective, LanguageText.HintCoverage)
        ]);
}
