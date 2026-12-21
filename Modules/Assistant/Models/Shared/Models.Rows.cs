using System;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Icons;

namespace TY.Modules.Assistant.Models;

public sealed record ModelChoice(string ProviderKey, string ModelId, string Title)
{
    public static ModelChoice Unset { get; } = new(string.Empty, string.Empty, ModelsText.LabelUnset);

    public static ModelChoice BuiltinEmbedding { get; } = new(
        ModelProviders.BuiltinKey,
        ModelProviders.BuiltinEmbeddingId,
        ModelsText.LabelBuiltinEmbedding);

    public bool IsSet => ProviderKey.Length > 0 && ModelId.Length > 0;
}

public static class ConcurrencyLevels
{
    public static IReadOnlyList<Choice<int>> All { get; } =
    [
        new Choice<int>(ModelsText.LabelConcurrencyOff, ModelsOptions.NoConcurrency),
        .. Enumerable
            .Range(
                ModelsOptions.MinimumConcurrency,
                ModelsOptions.MaximumConcurrency - ModelsOptions.MinimumConcurrency + 1)
            .Select(level => new Choice<int>(level.ToString(CultureInfo.InvariantCulture), level))
    ];

    public static Choice<int> Find(int permits)
    {
        return All.FirstOrDefault(choice => choice.Value == permits) ?? All[0];
    }
}

public sealed partial class ModelItem : ObservableObject
{
    private ModelRow _row;

    private ModelProfile _profile;

    private string _protocol;

    public ModelItem(ModelRow row, ModelProfile profile, string protocol, string owner)
    {
        _row = row;
        _profile = profile;
        _protocol = protocol;
        _isEnabled = row.IsEnabled;
        Owner = owner;
    }

    public ModelRow Row => _row;

    public ModelProfile Profile => _profile;

    public string Title => _row.Id;

    public string Id => _row.Id;

    public string Owner { get; }

    public string Protocol => _protocol;

    public ModelKind Kind => _profile.Kind;

    [ObservableProperty]
    private bool _isEnabled;

    public ModelRow Apply()
    {
        return _row with { IsEnabled = IsEnabled };
    }

    public void RememberEnabled(bool enabled)
    {
        _row = _row with { IsEnabled = enabled };
    }

    public void Revert()
    {
        IsEnabled = _row.IsEnabled;
    }

    public void Replace(ModelRow row, ModelProfile profile)
    {
        _row = row;
        _profile = profile;

        IsEnabled = row.IsEnabled;

        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class ProviderItem : ObservableObject
{
    private readonly ModelProvider? _preset;

    public ProviderItem(ProviderRow row, ModelProvider? preset)
    {
        _preset = preset;
        Key = row.Key;
        Kind = preset?.Kind ?? ModelProviders.KindOf(row.Key, row.Kind);
        LogoPath = ModelProviders.LogoPath(preset?.LogoKey ?? ModelProviders.CustomLogoKey(Kind));
        PresetUrl = preset?.BaseUrl ?? string.Empty;
        Template = row.Template;
        _cipher = row.KeyCipher;
        _protocol = ModelProtocols.Find(row.ProtocolKey)
            ?? ModelProtocols.Find(preset?.ProtocolKey ?? string.Empty)
            ?? ModelProtocols.AutoChoice;
        _isEnabled = row.IsEnabled;
        _name = preset is null ? row.Name : string.Empty;
        _fetchedAt = row.FetchedAt;
        _baseUrl = row.BaseUrl;
        _chatPath = row.ChatPath;
        _headerText = EndpointHeaders.Format(row.Headers);
        _concurrency = ConcurrencyLevels.Find(row.ConcurrencyLimit);
    }

    public string Key { get; }

    public EndpointKind Kind { get; }

    public string LogoPath { get; }

    public ImageSource? Logo => _logo ??= IconCache.TryLoad(LogoPath, 32);

    public bool HasLogo => Logo is not null;

    private ImageSource? _logo;

    public string PresetUrl { get; }

    public bool HasKey => Cipher.Length > 0;

    public ModelTuning Template { get; set; }

    public bool IsOfficial => _preset is not null;

    public bool IsCustom => !IsOfficial;

    public IReadOnlyList<ModelProtocol> Protocols => ModelProtocols.Selectable;

    public IReadOnlyList<Choice<int>> Levels => ConcurrencyLevels.All;

    public IReadOnlyList<ProtocolHeader> ParsedHeaders => EndpointHeaders.Parse(HeaderText);

    public string Title => IsOfficial
        ? _preset!.Title
        : Name.Trim().Length > 0 ? Name.Trim() : EndpointKinds.Find(Kind).Title;

    public string EffectiveUrl => BaseUrl.Trim().Length > 0 ? BaseUrl.Trim() : PresetUrl;

    public string Caption => EffectiveUrl.Length > 0 ? Title + " · " + EffectiveUrl : Title;

    public string SummaryEndpointNameHeader => FetchedAt.Length > 0
        ? ModelsText.SummaryEndpointNameHeader(FetchedAt)
        : ModelsText.FieldEndpointName;

    [ObservableProperty]
    private ModelProtocol _protocol;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKey))]
    private string _cipher = string.Empty;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryEndpointNameHeader))]
    private string _fetchedAt = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Caption))]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveUrl))]
    [NotifyPropertyChangedFor(nameof(Caption))]
    private string _baseUrl = string.Empty;

    [ObservableProperty]
    private string _chatPath = string.Empty;

    [ObservableProperty]
    private string _headerText = string.Empty;

    [ObservableProperty]
    private Choice<int> _concurrency;

    public ProbeTarget Target(string apiKey)
    {
        return new ProbeTarget(EffectiveUrl, Protocol.Key, apiKey)
        {
            ChatPath = ChatPath,
            Headers = ParsedHeaders
        };
    }
}

public sealed partial class AssignmentItem : ObservableObject
{
    public AssignmentItem(ModelPurpose purpose, IReadOnlyList<ModelChoice> choices, ModelAssignment assignment)
    {
        Purpose = purpose;
        Choices = choices;

        _primary = Match(choices, assignment.Primary);
        _fallback = Match(choices, assignment.Fallback);
    }

    public ModelPurpose Purpose { get; }

    public string Title => Purpose switch
    {
        ModelPurpose.Structured => ModelsText.PurposeStructured,
        ModelPurpose.Polish => ModelsText.PurposePolish,
        ModelPurpose.Embedding => ModelsText.PurposeEmbedding,
        ModelPurpose.Image => ModelsText.PurposeImage,
        ModelPurpose.Rerank => ModelsText.PurposeRerank,
        _ => ModelsText.PurposeChat
    };

    public bool UsesFallback => Purpose != ModelPurpose.Embedding;

    public string Header => UsesFallback
        ? ModelsText.SummaryAssignment(Title, Choices.Count - 1, Primary.Title, Fallback.Title)
        : ModelsText.SummaryAssignmentAlone(Title, Choices.Count - 1, Primary.Title);

    public IReadOnlyList<ModelChoice> Choices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    private ModelChoice _primary = ModelChoice.Unset;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    private ModelChoice _fallback = ModelChoice.Unset;

    public ModelAssignment Apply()
    {
        return new ModelAssignment
        {
            Purpose = Purpose,
            Primary = new ModelReference { ProviderKey = Primary.ProviderKey, ModelId = Primary.ModelId },
            Fallback = UsesFallback
                ? new ModelReference { ProviderKey = Fallback.ProviderKey, ModelId = Fallback.ModelId }
                : new ModelReference()
        };
    }

    public void Restore(ModelAssignment assignment)
    {
        Primary = Match(Choices, assignment.Primary);
        Fallback = Match(Choices, assignment.Fallback);
    }

    private static ModelChoice Match(IReadOnlyList<ModelChoice> choices, ModelReference reference)
    {
        return choices.FirstOrDefault(choice =>
            choice.ProviderKey == reference.ProviderKey
            && choice.ModelId == reference.ModelId) ?? ModelChoice.Unset;
    }
}
