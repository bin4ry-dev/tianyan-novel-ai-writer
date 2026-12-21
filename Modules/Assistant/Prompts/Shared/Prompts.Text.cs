using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Modules.Assistant.Prompts;

public static class PromptsText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Assistant.Prompts.Resources.PromptsText");

    public static string NavigationTitle => Manager.Text();

    public static string PageListing => Manager.Text();

    public static string PageEditor => Manager.Text();

    public static string SectionList => Manager.Text();

    public static string SectionEditor => Manager.Text();

    public static string SectionPreview => Manager.Text();

    public static string SectionView => Manager.Text();

    public static string AccessList => Manager.Text();

    public static string AccessBody => Manager.Text();

    public static string FieldTitle => Manager.Text();

    public static string FieldScope => Manager.Text();

    public static string FieldBody => Manager.Text();

    public static string FieldCategory => Manager.Text();

    public static string HintList => Manager.Text();

    public static string HintCategory => Manager.Text();

    public static string HintSwitch => Manager.Text();

    public static string HintView => Manager.Text();

    public static string HintEditor => Manager.Text();

    public static string HintPreview => Manager.Text();

    public static string LabelVariables => Manager.Text();

    public static string ButtonCreate => Manager.Text();

    public static string ButtonSave => Manager.Text();

    public static string ButtonDelete => Manager.Text();

    public static string LabelBuiltIn => Manager.Text();

    public static string LabelUser => Manager.Text();

    public static string LabelOverridden => Manager.Text();

    public static string LabelEnabled => Manager.Text();

    public static string DeleteTitle => Manager.Text();

    public static string DeleteMessage => Manager.Text();

    public static string DeleteConfirm => Manager.Text();

    public static string StatusSaved => Manager.Text();

    public static string StatusDeleted => Manager.Text();

    public static string StatusDeleteFailed => Manager.Text();

    public static string StatusEmptyTitle => Manager.Text();

    public static string ListNoneBuiltIn => Manager.Text();

    public static string ListNoneUser => Manager.Text();

    public static string ScopeAny => Manager.Text();

    public static string ScopePolish => Manager.Text();

    public static string ScopeGenerate => Manager.Text();

    public static string ScopeCharacter => Manager.Text();

    public static string ScopeWorld => Manager.Text();

    public static string ScopeOutline => Manager.Text();

    public static string ScopeChapter => Manager.Text();

    public static string ScopeManuscript => Manager.Text();

    public static string CategoryCreation => Manager.Text();

    public static string CategoryManuscript => Manager.Text();

    public static string CategoryPolish => Manager.Text();

    public static string PreviewSample(string name)
    {
        return Manager.Format(nameof(PreviewSample), name);
    }

    public static string SectionListSet(string set)
    {
        return Manager.Format(nameof(SectionListSet), set);
    }

    public static string ButtonSwitchTo(string set)
    {
        return Manager.Format(nameof(ButtonSwitchTo), set);
    }

    public static string SummaryVariables(int count)
    {
        return Manager.Format(nameof(SummaryVariables), count);
    }
}

public static class PromptScopeText
{
    public static string Describe(string scope)
    {
        return scope switch
        {
            PromptScopes.Polish => PromptsText.ScopePolish,
            PromptScopes.Generate => PromptsText.ScopeGenerate,
            "Character" => PromptsText.ScopeCharacter,
            "World" => PromptsText.ScopeWorld,
            "Outline" => PromptsText.ScopeOutline,
            "Chapter" => PromptsText.ScopeChapter,
            "Manuscript" => PromptsText.ScopeManuscript,
            _ => PromptsText.ScopeAny
        };
    }
}
