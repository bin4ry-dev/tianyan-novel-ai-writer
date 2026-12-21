using TY.Framework.UI.Guides;

namespace TY.Framework.Data.Defaults;

public static class DefaultsGuides
{
    public static GuideTopic Page => new(
        DefaultsText.NavigationTitle,
        [
            new GuideNote(DefaultsText.SectionReset, DefaultsText.HintScopes),
            new GuideNote(DefaultsText.SectionCleanup, DefaultsText.HintCleanup),
            new GuideNote(DefaultsText.SectionPreview, DefaultsText.HintPreview),
            new GuideNote(DefaultsText.NavigationTitle, DefaultsText.HintRestart)
        ]);
}
