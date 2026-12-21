using TY.Framework.UI.Guides;

namespace TY.Framework.Data.Backup;

public static class BackupGuides
{
    public static GuideTopic Page => new(
        BackupText.NavigationTitle,
        [
            new GuideNote(BackupText.FieldSources, BackupText.HintBackup),
            new GuideNote(BackupText.SectionPoints, BackupText.HintPoints),
            new GuideNote(BackupText.FieldRetainedCount, BackupText.HintRetainedCount)
        ]);
}
