using TY.Framework.UI.Guides;

namespace TY.Modules.Assistant.Skills;

public static class SkillsGuides
{
    public static GuideTopic Workbench => new(
        SkillsText.PageAssembly,
        [
            new GuideNote(SkillsText.SectionEditor, SkillsText.HintEditor),
            new GuideNote(SkillsText.SectionPreview, SkillsText.HintPreview),
            new GuideNote(SkillsText.FieldChildren, SkillsText.HintChildren)
        ]);

    public static GuideTopic Packs => new(
        SkillsText.PageListing,
        [
            new GuideNote(SkillsText.SectionList, SkillsText.HintList),
            new GuideNote(SkillsText.FieldCategory, SkillsText.HintCategory),
            new GuideNote(SkillsText.ButtonSwitchTo(SkillsText.LabelUser), SkillsText.HintSwitch),
            new GuideNote(SkillsText.SectionView, SkillsText.HintView)
        ]);
}
