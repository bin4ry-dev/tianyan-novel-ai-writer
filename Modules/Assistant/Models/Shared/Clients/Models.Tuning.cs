using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Models;

public sealed record ModelTuning
{
    public const double MinimumTemperature = 0;

    public const double MaximumTemperature = 2;

    public const double MinimumPenalty = -2;

    public const double MaximumPenalty = 2;

    public const int MinimumTopK = 1;

    public const int MaximumTopK = 500;

    public const int MaximumStopSequences = 8;

    public static ModelTuning Empty { get; } = new();

    public double? Temperature { get; init; }

    public double? TopP { get; init; }

    public int? TopK { get; init; }

    public int? MaxOutputTokens { get; init; }

    public long? Seed { get; init; }

    public double? FrequencyPenalty { get; init; }

    public double? PresencePenalty { get; init; }

    public IReadOnlyList<string>? StopSequences { get; init; }

    public bool? Thinking { get; init; }

    public string Effort { get; init; } = string.Empty;

    public int? ThinkingBudget { get; init; }

    public bool? ShowThinking { get; init; }

    public int? ContextTier { get; init; }

    public bool? Fast { get; init; }

    public bool TurnsOffReasoning => Thinking == false || Effort == ReasoningEfforts.Off;

    public bool IsEmpty =>
        Temperature is null
        && TopP is null
        && TopK is null
        && MaxOutputTokens is null
        && Seed is null
        && FrequencyPenalty is null
        && PresencePenalty is null
        && StopSequences is null
        && Thinking is null
        && Effort.Length == 0
        && ThinkingBudget is null
        && ShowThinking is null
        && ContextTier is null
        && Fast is null;

    public ModelTuning Over(ModelTuning template)
    {
        return new ModelTuning
        {
            Temperature = Temperature ?? template.Temperature,
            TopP = TopP ?? template.TopP,
            TopK = TopK ?? template.TopK,
            MaxOutputTokens = MaxOutputTokens ?? template.MaxOutputTokens,
            Seed = Seed ?? template.Seed,
            FrequencyPenalty = FrequencyPenalty ?? template.FrequencyPenalty,
            PresencePenalty = PresencePenalty ?? template.PresencePenalty,
            StopSequences = StopSequences ?? template.StopSequences,
            Thinking = Thinking ?? template.Thinking,
            Effort = Effort.Length > 0 ? Effort : template.Effort,
            ThinkingBudget = ThinkingBudget ?? template.ThinkingBudget,
            ShowThinking = ShowThinking ?? template.ShowThinking,
            ContextTier = ContextTier ?? template.ContextTier,
            Fast = Fast ?? template.Fast
        };
    }

    public ModelTuning Normalized()
    {
        return new ModelTuning
        {
            Temperature = Bound(Temperature, MinimumTemperature, MaximumTemperature),
            TopP = Bound(TopP, 0, 1),
            TopK = Bound(TopK, MinimumTopK, MaximumTopK),
            MaxOutputTokens = Bound(MaxOutputTokens, 1, ModelsOptions.MaximumOutput),
            Seed = Seed,
            FrequencyPenalty = Bound(FrequencyPenalty, MinimumPenalty, MaximumPenalty),
            PresencePenalty = Bound(PresencePenalty, MinimumPenalty, MaximumPenalty),
            StopSequences = Stops(StopSequences),
            Thinking = Thinking,
            Effort = ReasoningEfforts.IsKnown(Effort) || Effort == ReasoningEfforts.Off
                ? Effort
                : string.Empty,
            ThinkingBudget = Bound(ThinkingBudget, 0, ModelsOptions.MaximumOutput),
            ShowThinking = ShowThinking,
            ContextTier = Bound(ContextTier, ModelsOptions.MinimumContext, ModelsOptions.MaximumContext),
            Fast = Fast
        };
    }

    public ChatOptions ToOptions(ModelProfile profile)
    {
        ChatOptions options = new()
        {
            TopP = TopP is null ? null : (float)TopP.Value,
            TopK = TopK,
            MaxOutputTokens = MaxOutputTokens ?? Ceiling(profile),
            Seed = Seed,
            FrequencyPenalty = FrequencyPenalty is null ? null : (float)FrequencyPenalty.Value,
            PresencePenalty = PresencePenalty is null ? null : (float)PresencePenalty.Value,
            StopSequences = StopSequences is null ? null : [.. StopSequences]
        };

        if (Temperature is not null && profile.Temperature != TemperatureSupport.No)
        {
            options.Temperature = (float)Temperature.Value;
        }

        if (!profile.SupportsReasoning)
        {
            return options;
        }

        options.Reasoning = new ReasoningOptions
        {
            Effort = TurnsOffReasoning && profile.CanTurnOffReasoning
                ? ReasoningEffort.None
                : ReasoningEfforts.ToOfficial(Effort),
            Output = ShowThinking is null
                ? null
                : ShowThinking.Value ? ReasoningOutput.Summary : ReasoningOutput.None
        };

        if (TurnsOffReasoning)
        {
            return options;
        }

        if (ReasoningEfforts.NeedsRawValue(Effort))
        {
            Carry(options)[ReasoningKeys.Effort] = Effort;
        }

        int? budget = profile.ReasoningBudget(ThinkingBudget);

        if (budget is not null)
        {
            Carry(options)[ReasoningKeys.Budget] = budget.Value;
        }

        return options;
    }

    public ReasoningSpec ToReasoning(ModelProfile profile)
    {
        if (!profile.SupportsReasoning || TurnsOffReasoning)
        {
            return new ReasoningSpec { Dialect = profile.Dialect };
        }

        return new ReasoningSpec
        {
            Enabled = true,
            Effort = Effort,
            Budget = profile.ReasoningBudget(ThinkingBudget),
            ShowThinking = ShowThinking,
            Dialect = profile.Dialect
        };
    }

    public static void Fill(ChatOptions target, ChatOptions defaults)
    {
        target.Temperature ??= defaults.Temperature;
        target.TopP ??= defaults.TopP;
        target.TopK ??= defaults.TopK;
        target.MaxOutputTokens ??= defaults.MaxOutputTokens;
        target.Seed ??= defaults.Seed;
        target.FrequencyPenalty ??= defaults.FrequencyPenalty;
        target.PresencePenalty ??= defaults.PresencePenalty;
        target.StopSequences ??= defaults.StopSequences;
        target.Reasoning ??= defaults.Reasoning;

        if (defaults.AdditionalProperties is null)
        {
            return;
        }

        AdditionalPropertiesDictionary carry = target.AdditionalProperties ??= [];

        foreach (KeyValuePair<string, object?> pair in defaults.AdditionalProperties)
        {
            if (!carry.ContainsKey(pair.Key))
            {
                carry[pair.Key] = pair.Value;
            }
        }
    }

    private static int? Ceiling(ModelProfile profile)
    {
        if (profile.MaxOutput < ModelsOptions.MinimumOutput)
        {
            return null;
        }

        int ceiling = profile.MaxOutput;

        if (profile.Context > ModelsOptions.MinimumOutput)
        {
            int reserved = Math.Max(ModelsOptions.MinimumOutput, profile.Context / 8);

            ceiling = Math.Min(ceiling, profile.Context - reserved);
        }

        return Math.Clamp(ceiling, ModelsOptions.MinimumOutput, ModelsOptions.MaximumOutput);
    }

    private static AdditionalPropertiesDictionary Carry(ChatOptions options)
    {
        return options.AdditionalProperties ??= [];
    }

    private static double? Bound(double? value, double minimum, double maximum)
    {
        return value is null ? null : Math.Clamp(value.Value, minimum, maximum);
    }

    private static int? Bound(int? value, int minimum, int maximum)
    {
        return value is null ? null : Math.Clamp(value.Value, minimum, maximum);
    }

    private static IReadOnlyList<string>? Stops(IReadOnlyList<string>? values)
    {
        if (values is null)
        {
            return null;
        }

        return
        [
            .. values
                .Select(value => value.Trim())
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Take(MaximumStopSequences)
        ];
    }
}
