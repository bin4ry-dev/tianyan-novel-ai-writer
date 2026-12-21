using TY.Framework.UI.Guides;

namespace TY.Framework.General.Windowing;

public static class WindowingGuides
{
    public static GuideTopic Page => new(
        WindowingText.NavigationTitle,
        [
            new GuideNote(WindowingText.FieldLaunchAtLogin, WindowingText.HintLaunchAtLogin),
            new GuideNote(WindowingText.FieldStartupState, WindowingText.HintStartupState),
            new GuideNote(WindowingText.FieldRememberPlacement, WindowingText.HintRememberPlacement),
            new GuideNote(WindowingText.SectionClose, WindowingText.HintClose),
            new GuideNote(WindowingText.FieldShowTrayIcon, WindowingText.HintShowTrayIcon)
        ]);
}
