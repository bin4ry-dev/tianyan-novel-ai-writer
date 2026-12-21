using TY.Framework.UI.Guides;

namespace TY.Framework.Platform.Logging;

public static class LoggingGuides
{
    public static GuideTopic Page => new(
        LoggingText.NavigationTitle,
        [
            new GuideNote(LoggingText.SectionRetention, LoggingText.HintRecording),
            new GuideNote(LoggingText.SectionModules, LoggingText.HintModules),
            new GuideNote(LoggingText.SectionPreview, LoggingText.HintPreview),
            new GuideNote(LoggingText.SectionCrash, LoggingText.HintCrash)
        ]);
}
