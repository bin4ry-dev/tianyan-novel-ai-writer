using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Modules.Assistant.Skills;

public static class SkillsText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Assistant.Skills.Resources.SkillsText");

    public static string NavigationTitle => Manager.Text();

    public static string PageAssembly => Manager.Text();

    public static string PageListing => Manager.Text();

    public static string SectionList => Manager.Text();

    public static string SectionEditor => Manager.Text();

    public static string SectionPreview => Manager.Text();

    public static string SectionView => Manager.Text();

    public static string AccessList => Manager.Text();

    public static string FieldTitle => Manager.Text();

    public static string FieldPrompt => Manager.Text();

    public static string FieldPurpose => Manager.Text();

    public static string FieldOrchestration => Manager.Text();

    public static string FieldOutput => Manager.Text();

    public static string FieldChildren => Manager.Text();

    public static string FieldCategory => Manager.Text();

    public static string HintList => Manager.Text();

    public static string HintCategory => Manager.Text();

    public static string HintSwitch => Manager.Text();

    public static string HintView => Manager.Text();

    public static string HintEditor => Manager.Text();

    public static string HintPreview => Manager.Text();

    public static string HintChildren => Manager.Text();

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

    public static string StatusRunnable => Manager.Text();

    public static string ListNoneBuiltIn => Manager.Text();

    public static string ListNoneUser => Manager.Text();

    public static string OrchestrationSingle => Manager.Text();

    public static string OrchestrationTools => Manager.Text();

    public static string OrchestrationPipeline => Manager.Text();

    public static string OrchestrationPlan => Manager.Text();

    public static string OutputText => Manager.Text();

    public static string OutputStructured => Manager.Text();

    public static string PurposeChat => Manager.Text();

    public static string PurposeStructured => Manager.Text();

    public static string CategoryManuscript => Manager.Text();

    public static string CategoryPolish => Manager.Text();

    public static string SectionListSet(string set)
    {
        return Manager.Format(nameof(SectionListSet), set);
    }

    public static string ButtonSwitchTo(string set)
    {
        return Manager.Format(nameof(ButtonSwitchTo), set);
    }

    public static string StatusMissing(string missing)
    {
        return Manager.Format(nameof(StatusMissing), missing);
    }

    public static string SummaryChildren(int count)
    {
        return Manager.Format(nameof(SummaryChildren), count);
    }
}

public static class SkillsTextMap
{
    public static string Orchestration(SkillOrchestration value)
    {
        return value switch
        {
            SkillOrchestration.Tools => SkillsText.OrchestrationTools,
            SkillOrchestration.Pipeline => SkillsText.OrchestrationPipeline,
            SkillOrchestration.Plan => SkillsText.OrchestrationPlan,
            _ => SkillsText.OrchestrationSingle
        };
    }

    public static string Output(SkillOutput value)
    {
        return value == SkillOutput.Structured ? SkillsText.OutputStructured : SkillsText.OutputText;
    }

    public static string Purpose(TY.Modules.Assistant.Models.ModelPurpose value)
    {
        return value == TY.Modules.Assistant.Models.ModelPurpose.Structured
            ? SkillsText.PurposeStructured
            : SkillsText.PurposeChat;
    }
}
