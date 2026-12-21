using TY.Framework.UI.Guides;

namespace TY.Framework.General.Notifications;

public static class NotificationsGuides
{
    public static GuideTopic Page => new(
        NotificationsText.NavigationTitle,
        [
            new GuideNote(NotificationsText.FieldEnabled, NotificationsText.HintPopup),
            new GuideNote(NotificationsText.SectionTest, NotificationsText.HintTest),
            new GuideNote(NotificationsText.SectionHistory, NotificationsText.HintHistory)
        ]);
}
