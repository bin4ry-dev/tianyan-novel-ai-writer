using TY.Framework.UI.Guides;

namespace TY.Modules.Assistant.Models;

public static class ModelsGuides
{
    public static GuideTopic Endpoints => new(
        ModelsText.PageConfig,
        [
            new GuideNote(ModelsText.FieldEndpointKind, ModelsText.HintEndpointKind),
            new GuideNote(ModelsText.FieldProtocol, ModelsText.HintProtocol),
            new GuideNote(ModelsText.FieldEndpointName, ModelsText.HintEndpointName),
            new GuideNote(ModelsText.EndpointOfficial, ModelsText.HintBaseUrlOfficial),
            new GuideNote(ModelsText.FieldBaseUrl, ModelsText.HintBaseUrl),
            new GuideNote(ModelsText.FieldKey, ModelsText.HintKey),
            new GuideNote(ModelsText.SectionModels, ModelsText.HintModels),
            new GuideNote(ModelsText.FieldListScope, ModelsText.HintListScope),
            new GuideNote(ModelsText.SectionAssignments, ModelsText.HintAssignments)
        ]);

    public static GuideTopic Parameters => new(
        ModelsText.PageParameters,
        [
            new GuideNote(ModelsText.FieldScope, ModelsText.HintScope),
            new GuideNote(ModelsText.SectionGeneration, ModelsText.HintGeneration),
            new GuideNote(ModelsText.SectionCapability, ModelsText.HintCapability),
            new GuideNote(ModelsText.SectionEndpoint, ModelsText.HintParameters),
            new GuideNote(ModelsText.ButtonStopEndpoint, ModelsText.HintEndpointState),
            new GuideNote(ModelsText.FieldConcurrency, ModelsText.HintConcurrency),
            new GuideNote(ModelsText.FieldChatPath, ModelsText.HintChatPath),
            new GuideNote(ModelsText.FieldHeaders, ModelsText.HintHeaders)
        ]);
}
