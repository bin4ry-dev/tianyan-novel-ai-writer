using TY.Framework.UI.Guides;

namespace TY.Framework.Platform.About;

public static class AboutGuides
{
    public static GuideTopic Page => new(
        AboutText.NavigationTitle,
        [
            new GuideNote(AboutText.SectionPackages, AboutText.HintPackages),
            new GuideNote(AboutText.NavigationTitle, AboutText.HintData)
        ]);
}
