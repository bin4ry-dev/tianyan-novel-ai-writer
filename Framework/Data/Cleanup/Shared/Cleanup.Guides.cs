using TY.Framework.UI.Guides;

namespace TY.Framework.Data.Cleanup;

public static class CleanupGuides
{
    public static GuideTopic Page => new(
        CleanupText.NavigationTitle,
        [
            new GuideNote(CleanupText.FieldUsage, CleanupText.HintUsage),
            new GuideNote(CleanupText.SectionDirectories, CleanupText.HintDirectories),
            new GuideNote(CleanupText.NavigationTitle, CleanupText.HintSafety)
        ]);
}
