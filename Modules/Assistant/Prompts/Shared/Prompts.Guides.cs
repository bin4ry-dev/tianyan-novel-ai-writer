using TY.Framework.UI.Guides;

namespace TY.Modules.Assistant.Prompts;

public static class PromptsGuides
{
    public static GuideTopic Listing => new(
        PromptsText.PageListing,
        [
            new GuideNote(PromptsText.SectionList, PromptsText.HintList),
            new GuideNote(PromptsText.FieldCategory, PromptsText.HintCategory),
            new GuideNote(PromptsText.ButtonSwitchTo(PromptsText.LabelUser), PromptsText.HintSwitch),
            new GuideNote(PromptsText.SectionView, PromptsText.HintView)
        ]);

    public static GuideTopic Editor => new(
        PromptsText.PageEditor,
        [
            new GuideNote(PromptsText.SectionEditor, PromptsText.HintEditor),
            new GuideNote(PromptsText.SectionPreview, PromptsText.HintPreview)
        ]);
}
