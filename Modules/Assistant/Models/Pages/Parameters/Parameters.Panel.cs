using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.UI.Controls;

namespace TY.Modules.Assistant.Models;

public enum TuningScope
{
    Endpoint,
    Model
}

public sealed partial class TuningItem : ObservableObject
{
    public TuningItem(ModelTuning tuning, IReadOnlyList<string> efforts, bool hasBudget)
        : this(tuning, efforts, hasBudget, null)
    {
    }

    public TuningItem(
        ModelTuning tuning,
        IReadOnlyList<string> efforts,
        bool hasBudget,
        ModelProfile? profile)
    {
        HasBudget = hasBudget;

        CanEditThinking = profile is null || profile.CanEditThinking;
        CanEditFast = profile is not null && profile.SupportsFast;
        ThinksSilently = profile is not null && profile.ThinksSilently;

        Switches =
        [
            new Choice<bool?>(ModelsText.SwitchFollow, null),
            new Choice<bool?>(ModelsText.SwitchOn, true),
            new Choice<bool?>(ModelsText.SwitchOff, false)
        ];

        Tiers =
        [
            new Choice<int?>(ModelsText.SwitchFollow, null),
            .. (profile is null ? [] : ContextTiers.For(profile.Context))
                .Select(tier => new Choice<int?>(Sized(tier), tier))
        ];

        Efforts =
        [
            new Choice<string>(ModelsText.SwitchFollow, string.Empty),
            new Choice<string>(ModelsText.SwitchOff, ReasoningEfforts.Off),
            .. efforts.Select(effort => new Choice<string>(effort, effort))
        ];

        _temperature = Show(tuning.Temperature);
        _topP = Show(tuning.TopP);
        _topK = Show(tuning.TopK);
        _maxOutput = Show(tuning.MaxOutputTokens);
        _seed = Show(tuning.Seed);
        _frequencyPenalty = Show(tuning.FrequencyPenalty);
        _presencePenalty = Show(tuning.PresencePenalty);
        _stop = tuning.StopSequences is null ? string.Empty : string.Join("，", tuning.StopSequences);
        _thinking = Switches.First(choice => choice.Value == tuning.Thinking);
        _effort = Efforts.FirstOrDefault(choice => choice.Value == tuning.Effort) ?? Efforts[0];
        _budget = Show(tuning.ThinkingBudget);
        _showThinking = Switches.First(choice => choice.Value == tuning.ShowThinking);
        _tier = Tiers.FirstOrDefault(choice => choice.Value == tuning.ContextTier) ?? Tiers[0];
        _fast = Switches.First(choice => choice.Value == tuning.Fast);
    }

    public IReadOnlyList<Choice<bool?>> Switches { get; }

    public IReadOnlyList<Choice<string>> Efforts { get; }

    public IReadOnlyList<Choice<int?>> Tiers { get; }

    public bool HasBudget { get; }

    public bool CanEditThinking { get; }

    public bool CanEditFast { get; }

    public bool ThinksSilently { get; }

    public bool HasTiers => Tiers.Count > 1;

    public bool HasEfforts => Efforts.Count > 2;

    private static string Sized(int tokens)
    {
        if (tokens >= 1_000_000 && tokens % 100_000 == 0)
        {
            return (tokens / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "M";
        }

        return (tokens / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K";
    }

    [ObservableProperty]
    private string _temperature = string.Empty;

    [ObservableProperty]
    private string _topP = string.Empty;

    [ObservableProperty]
    private string _topK = string.Empty;

    [ObservableProperty]
    private string _maxOutput = string.Empty;

    [ObservableProperty]
    private string _seed = string.Empty;

    [ObservableProperty]
    private string _frequencyPenalty = string.Empty;

    [ObservableProperty]
    private string _presencePenalty = string.Empty;

    [ObservableProperty]
    private string _stop = string.Empty;

    [ObservableProperty]
    private Choice<bool?> _thinking;

    [ObservableProperty]
    private Choice<string> _effort;

    [ObservableProperty]
    private string _budget = string.Empty;

    [ObservableProperty]
    private Choice<bool?> _showThinking;

    [ObservableProperty]
    private Choice<int?> _tier;

    [ObservableProperty]
    private Choice<bool?> _fast;

    public ModelTuning Apply(List<string> rejected)
    {
        return new ModelTuning
        {
            Temperature = Fraction(Temperature, ModelsText.FieldTemperature, rejected),
            TopP = Fraction(TopP, ModelsText.FieldTopP, rejected),
            TopK = Whole(TopK, ModelsText.FieldTopK, rejected),
            MaxOutputTokens = Whole(MaxOutput, ModelsText.FieldMaxOutput, rejected),
            Seed = Long(Seed, ModelsText.FieldSeed, rejected),
            FrequencyPenalty = Fraction(FrequencyPenalty, ModelsText.FieldFrequencyPenalty, rejected),
            PresencePenalty = Fraction(PresencePenalty, ModelsText.FieldPresencePenalty, rejected),
            StopSequences = Stops(Stop),
            Thinking = Thinking.Value,
            Effort = Effort.Value,
            ThinkingBudget = Whole(Budget, ModelsText.FieldBudget, rejected),
            ShowThinking = ShowThinking.Value,
            ContextTier = Tier.Value,
            Fast = Fast.Value
        };
    }

    private static IReadOnlyList<string>? Stops(string text)
    {
        if (text.Trim().Length == 0)
        {
            return null;
        }

        return [.. text.Split([',', '，'], System.StringSplitOptions.RemoveEmptyEntries)];
    }

    private static string Show(double? value)
    {
        return value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string Show(int? value)
    {
        return value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string Show(long? value)
    {
        return value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static double? Fraction(string text, string name, List<string> rejected)
    {
        if (text.Trim().Length == 0)
        {
            return null;
        }

        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            return value;
        }

        rejected.Add(name);

        return null;
    }

    private static int? Whole(string text, string name, List<string> rejected)
    {
        if (text.Trim().Length == 0)
        {
            return null;
        }

        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            return value;
        }

        rejected.Add(name);

        return null;
    }

    private static long? Long(string text, string name, List<string> rejected)
    {
        if (text.Trim().Length == 0)
        {
            return null;
        }

        if (long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value))
        {
            return value;
        }

        rejected.Add(name);

        return null;
    }
}

public sealed partial class LimitsItem : ObservableObject
{
    public LimitsItem(ModelRow row, ModelProfile profile)
    {
        Supports =
        [
            new Choice<TemperatureSupport>(ModelsText.SwitchOn, TemperatureSupport.Yes),
            new Choice<TemperatureSupport>(ModelsText.SwitchOff, TemperatureSupport.No),
            new Choice<TemperatureSupport>(ModelsText.SwitchFollow, TemperatureSupport.Unknown)
        ];

        Kinds = [.. ModelKinds.All.Select(kind => new Choice<ModelKind>(ModelKinds.Title(kind), kind))];

        IsAutomatic = !row.IsUserEdited;
        _context = profile.Context.ToString(CultureInfo.InvariantCulture);
        _output = profile.MaxOutput.ToString(CultureInfo.InvariantCulture);
        _tools = profile.Tools;
        _vision = profile.Vision;
        _streaming = profile.Streaming;
        _temperature = Supports.First(choice => choice.Value == profile.Temperature);
        _kind = Kinds.First(choice => choice.Value == profile.Kind);
    }

    public IReadOnlyList<Choice<TemperatureSupport>> Supports { get; }

    public IReadOnlyList<Choice<ModelKind>> Kinds { get; }

    public bool IsAutomatic { get; }

    [ObservableProperty]
    private string _context = string.Empty;

    [ObservableProperty]
    private string _output = string.Empty;

    [ObservableProperty]
    private bool _tools;

    [ObservableProperty]
    private bool _vision;

    [ObservableProperty]
    private bool _streaming;

    [ObservableProperty]
    private Choice<TemperatureSupport> _temperature;

    [ObservableProperty]
    private Choice<ModelKind> _kind;

    public ModelRow Apply(ModelRow row, List<string> rejected)
    {
        return row with
        {
            Kind = Kind.Value,
            Context = Count(Context, ModelsText.FieldContext, rejected) ?? row.Context,
            MaxOutput = Count(Output, ModelsText.FieldOutputLimit, rejected) ?? row.MaxOutput,
            Tools = Tools,
            Vision = Vision,
            Streaming = Streaming,
            Temperature = Temperature.Value
        };
    }

    private static int? Count(string text, string name, List<string> rejected)
    {
        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            return value;
        }

        rejected.Add(name);

        return null;
    }
}
