using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Modules.Assistant.Models;

public static class ModelsText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Assistant.Models.Resources.ModelsText");

    public static string NavigationTitle => Manager.Text();

    public static string PageConfig => Manager.Text();

    public static string PageParameters => Manager.Text();

    public static string ProtocolAuto => Manager.Text();

    public static string ProtocolOpenAI => Manager.Text();

    public static string ProtocolResponses => Manager.Text();

    public static string ProtocolAnthropic => Manager.Text();

    public static string ProtocolGemini => Manager.Text();

    public static string EndpointOfficial => Manager.Text();

    public static string EndpointRelay => Manager.Text();

    public static string EndpointReverse => Manager.Text();

    public static string ProviderZhipu => Manager.Text();

    public static string ProviderQwen => Manager.Text();

    public static string ProviderDoubao => Manager.Text();

    public static string ProviderHunyuan => Manager.Text();

    public static string ProviderSiliconFlow => Manager.Text();

    public static string SectionEndpoint => Manager.Text();

    public static string SectionModels => Manager.Text();

    public static string SectionAssignments => Manager.Text();

    public static string SectionParameters => Manager.Text();

    public static string SectionGeneration => Manager.Text();

    public static string SectionCapability => Manager.Text();

    public static string DirectiveToolProtocol => Manager.Text();

    public static string DirectiveToolRequired => Manager.Text();

    public static string DirectiveProbeTool => Manager.Text();

    public static string AccessEndpoints => Manager.Text();

    public static string AccessModels => Manager.Text();

    public static string FieldEndpointKind => Manager.Text();

    public static string FieldEndpointName => Manager.Text();

    public static string NoticeOfficialEndpointName => Manager.Text();

    public static string FieldEndpoint => Manager.Text();

    public static string FieldScope => Manager.Text();

    public static string FieldListScope => Manager.Text();

    public static string FieldModel => Manager.Text();

    public static string FieldModelId => Manager.Text();

    public static string FieldKind => Manager.Text();

    public static string FieldProtocol => Manager.Text();

    public static string FieldBaseUrl => Manager.Text();

    public static string FieldChatPath => Manager.Text();

    public static string FieldHeaders => Manager.Text();

    public static string FieldKey => Manager.Text();

    public static string FieldConcurrency => Manager.Text();

    public static string FieldEffort => Manager.Text();

    public static string FieldTemperature => Manager.Text();

    public static string FieldTopP => Manager.Text();

    public static string FieldTopK => Manager.Text();

    public static string FieldMaxOutput => Manager.Text();

    public static string FieldSeed => Manager.Text();

    public static string FieldFrequencyPenalty => Manager.Text();

    public static string FieldPresencePenalty => Manager.Text();

    public static string FieldStop => Manager.Text();

    public static string FieldThinking => Manager.Text();

    public static string FieldBudget => Manager.Text();

    public static string FieldShowThinking => Manager.Text();

    public static string FieldTier => Manager.Text();

    public static string FieldFast => Manager.Text();

    public static string FieldContext => Manager.Text();

    public static string FieldOutputLimit => Manager.Text();

    public static string FieldTools => Manager.Text();

    public static string FieldVision => Manager.Text();

    public static string FieldAcceptsTemperature => Manager.Text();

    public static string ScopeEndpoint => Manager.Text();

    public static string ScopeModel => Manager.Text();

    public static string SwitchFollow => Manager.Text();

    public static string SwitchOn => Manager.Text();

    public static string SwitchOff => Manager.Text();

    public static string HintEndpointKind => Manager.Text();

    public static string HintEndpointName => Manager.Text();

    public static string HintProtocol => Manager.Text();

    public static string HintBaseUrl => Manager.Text();

    public static string HintBaseUrlOfficial => Manager.Text();

    public static string HintChatPath => Manager.Text();

    public static string HintHeaders => Manager.Text();

    public static string HintKey => Manager.Text();

    public static string HintConcurrency => Manager.Text();

    public static string HintModels => Manager.Text();

    public static string HintListScope => Manager.Text();

    public static string HintAssignments => Manager.Text();

    public static string HintParameters => Manager.Text();

    public static string HintScope => Manager.Text();

    public static string HintGeneration => Manager.Text();

    public static string HintCapability => Manager.Text();

    public static string HintEndpointState => Manager.Text();

    public static string ButtonSave => Manager.Text();

    public static string ButtonFetch => Manager.Text();

    public static string ButtonRefetch => Manager.Text();

    public static string ButtonTest => Manager.Text();

    public static string ButtonTestModel => Manager.Text();

    public static string ButtonAuto => Manager.Text();

    public static string ButtonRemoveEndpoint => Manager.Text();

    public static string ButtonNewEndpoint => Manager.Text();

    public static string ButtonAddModel => Manager.Text();

    public static string ButtonRemoveModel => Manager.Text();

    public static string ButtonEnableAll => Manager.Text();

    public static string ButtonDisableAll => Manager.Text();

    public static string ButtonEnableEvery => Manager.Text();

    public static string ButtonDisableEvery => Manager.Text();

    public static string ButtonEnabledHere => Manager.Text();

    public static string ButtonEnabledEvery => Manager.Text();

    public static string ButtonShowAll => Manager.Text();

    public static string ButtonRemoveEvery => Manager.Text();

    public static string ButtonScopeEvery => Manager.Text();

    public static string ButtonScopeHere => Manager.Text();

    public static string ButtonStopEndpoint => Manager.Text();

    public static string ButtonStartEndpoint => Manager.Text();

    public static string EndpointsNone => Manager.Text();

    public static string ModelsNone => Manager.Text();

    public static string ModelsNoneEnabled => Manager.Text();

    public static string ModelsNoneEvery => Manager.Text();

    public static string ModelsNoneEnabledEvery => Manager.Text();

    public static string PurposeChat => Manager.Text();

    public static string PurposeStructured => Manager.Text();

    public static string PurposePolish => Manager.Text();

    public static string PurposeEmbedding => Manager.Text();

    public static string PurposeImage => Manager.Text();

    public static string PurposeRerank => Manager.Text();

    public static string LabelPrimary => Manager.Text();

    public static string LabelFallback => Manager.Text();

    public static string SummaryAssignment(string purpose, int enabled, string primary, string fallback)
    {
        return Manager.Format(nameof(SummaryAssignment), purpose, enabled, primary, fallback);
    }

    public static string SummaryAssignmentAlone(string purpose, int enabled, string primary)
    {
        return Manager.Format(nameof(SummaryAssignmentAlone), purpose, enabled, primary);
    }

    public static string LabelUnset => Manager.Text();

    public static string LabelBuiltinEmbedding => Manager.Text();

    public static string KindChat => Manager.Text();

    public static string KindEmbedding => Manager.Text();

    public static string KindImage => Manager.Text();

    public static string KindRerank => Manager.Text();

    public static string LabelStreaming => Manager.Text();

    public static string LabelEnabled => Manager.Text();

    public static string LabelConcurrencyOff => Manager.Text();

    public static string StatusFetching => Manager.Text();

    public static string StatusFetchFailed => Manager.Text();

    public static string StatusTesting => Manager.Text();

    public static string StatusMismatch => Manager.Text();

    public static string StatusCatalogEmpty => Manager.Text();

    public static string StatusWebPage => Manager.Text();

    public static string StatusUnauthorized => Manager.Text();

    public static string StatusNotFound => Manager.Text();

    public static string StatusRefused => Manager.Text();

    public static string StatusBlocked => Manager.Text();

    public static string StatusThrottled => Manager.Text();

    public static string StatusUnreachable => Manager.Text();

    public static string StatusInvalidAddress => Manager.Text();

    public static string StatusInvalidRequest => Manager.Text();

    public static string StatusCanceled => Manager.Text();

    public static string StatusSaved => Manager.Text();

    public static string StatusSaveFailed => Manager.Text();

    public static string StatusBothFailedTitle => Manager.Text();

    public static string StatusPrimaryOnlyFailedTitle => Manager.Text();

    public static string StatusModelExists => Manager.Text();

    public static string StatusNewEndpoint => Manager.Text();

    public static string ConfirmNewEndpoint => Manager.Text();

    public static string StatusNoEndpoint => Manager.Text();

    public static string StatusNoModel => Manager.Text();

    public static string StatusNoAddress => Manager.Text();

    public static string StatusArtifactMissing => Manager.Text();

    public static string StatusBothFailedMessage(string purpose)
    {
        return Manager.Format(nameof(StatusBothFailedMessage), purpose);
    }

    public static string StatusPrimaryOnlyFailedMessage(string purpose)
    {
        return Manager.Format(nameof(StatusPrimaryOnlyFailedMessage), purpose);
    }

    public static string StatusStalledMessage(int seconds)
    {
        return Manager.Format(nameof(StatusStalledMessage), seconds);
    }

    public static string StatusDeadlineMessage(int seconds)
    {
        return Manager.Format(nameof(StatusDeadlineMessage), seconds);
    }

    public static string StatusWithDetail(string head, string detail)
    {
        return Manager.Format(nameof(StatusWithDetail), head, detail);
    }

    public static string StatusFaultUnauthorized => Manager.Text();

    public static string StatusFaultNotFound => Manager.Text();

    public static string StatusFaultThrottled => Manager.Text();

    public static string StatusFaultTimeout => Manager.Text();

    public static string StatusFaultConnect => Manager.Text();

    public static string StatusFaultDns => Manager.Text();

    public static string StatusFaultTls => Manager.Text();

    public static string StatusFaultProxy => Manager.Text();

    public static string StatusFaultDropped => Manager.Text();

    public static string StatusFaultTool => Manager.Text();

    public static string StatusFaultUnknown => Manager.Text();

    public static string StatusFaultServer(int status)
    {
        return Manager.Format(nameof(StatusFaultServer), status);
    }

    public static string StatusFaultRejected(int status)
    {
        return Manager.Format(nameof(StatusFaultRejected), status);
    }

    public static string StatusPrimaryOnlyFailedCause(string purpose, string cause)
    {
        return Manager.Format(nameof(StatusPrimaryOnlyFailedCause), purpose, cause);
    }

    public static string StatusBothFailedCause(string purpose, string cause)
    {
        return Manager.Format(nameof(StatusBothFailedCause), purpose, cause);
    }

    public static string StatusModelReachable(string model)
    {
        return Manager.Format(nameof(StatusModelReachable), model);
    }

    public static string StatusKindNotTestable(string kind)
    {
        return Manager.Format(nameof(StatusKindNotTestable), kind);
    }

    public static string StatusEndpointAdded(string endpoint)
    {
        return Manager.Format(nameof(StatusEndpointAdded), endpoint);
    }

    public static string StatusEndpointRemoved(string endpoint)
    {
        return Manager.Format(nameof(StatusEndpointRemoved), endpoint);
    }

    public static string StatusEndpointStopped(string endpoint)
    {
        return Manager.Format(nameof(StatusEndpointStopped), endpoint);
    }

    public static string StatusEndpointStarted(string endpoint)
    {
        return Manager.Format(nameof(StatusEndpointStarted), endpoint);
    }

    public static string StatusModelAdded(string model)
    {
        return Manager.Format(nameof(StatusModelAdded), model);
    }

    public static string StatusModelRemoved(string model)
    {
        return Manager.Format(nameof(StatusModelRemoved), model);
    }

    public static string StatusBulk(int count)
    {
        return Manager.Format(nameof(StatusBulk), count);
    }

    public static string ConfirmRemoveEndpoint(string endpoint)
    {
        return Manager.Format(nameof(ConfirmRemoveEndpoint), endpoint);
    }

    public static string ConfirmRemoveModel(string model)
    {
        return Manager.Format(nameof(ConfirmRemoveModel), model);
    }

    public static string ConfirmRemoveEvery(int endpoints)
    {
        return Manager.Format(nameof(ConfirmRemoveEvery), endpoints);
    }

    public static string ConfirmDisableEvery(int endpoints)
    {
        return Manager.Format(nameof(ConfirmDisableEvery), endpoints);
    }

    public static string StatusEveryRemoved(int endpoints)
    {
        return Manager.Format(nameof(StatusEveryRemoved), endpoints);
    }

    public static string DirectiveToolNamed(string tool)
    {
        return Manager.Format(nameof(DirectiveToolNamed), tool);
    }

    public static string DirectiveProbeAsk(string tool)
    {
        return Manager.Format(nameof(DirectiveProbeAsk), tool);
    }

    public static string StatusIgnored(string fields)
    {
        return Manager.Format(nameof(StatusIgnored), fields);
    }

    public static string NoticeModelHeader(string notice)
    {
        return Manager.Format(nameof(NoticeModelHeader), notice);
    }

    public static string StatusTemplateSaved(int count)
    {
        return Manager.Format(nameof(StatusTemplateSaved), count);
    }

    public static string StatusReachable(int count)
    {
        return Manager.Format(nameof(StatusReachable), count);
    }

    public static string StatusFetched(int added, int retired)
    {
        return Manager.Format(nameof(StatusFetched), added, retired);
    }

    public static string SummaryEndpointNameHeader(string moment)
    {
        return Manager.Format(nameof(SummaryEndpointNameHeader), moment);
    }

    public static string SummaryArtifact(string generated, int count)
    {
        return Manager.Format(nameof(SummaryArtifact), generated, count);
    }
}
