using System;
using System.Collections.Generic;

namespace TY.Modules.Assistant.Models;

public sealed record ModelFamily(
    string Word,
    int Context,
    bool Tools,
    bool? Vision,
    TemperatureSupport Temperature,
    bool Reasoning,
    IReadOnlyList<string> Efforts);

public static class ModelFamilies
{
    private static readonly IReadOnlyList<string> Graded =
        [ReasoningEfforts.Low, ReasoningEfforts.Medium, ReasoningEfforts.High];

    public static IReadOnlyList<ModelFamily> All { get; } =
    [
        new ModelFamily("opus", 1_000_000, true, true, TemperatureSupport.Unknown, true, Graded),
        new ModelFamily("sonnet", 1_000_000, true, true, TemperatureSupport.Unknown, true, Graded),
        new ModelFamily("fable", 1_000_000, true, true, TemperatureSupport.Unknown, true, Graded),
        new ModelFamily("haiku", 200_000, true, true, TemperatureSupport.Yes, true, []),
        new ModelFamily("gpt", 922_000, true, true, TemperatureSupport.Unknown, true, Graded),
        new ModelFamily("gemini", 1_048_576, true, true, TemperatureSupport.Yes, true, Graded),
        new ModelFamily("deepseek", 1_000_000, true, null, TemperatureSupport.Yes, true, []),
        new ModelFamily("kimi", 262_144, true, true, TemperatureSupport.Unknown, true, []),
        new ModelFamily("glm", 200_000, true, null, TemperatureSupport.Yes, true, []),
        new ModelFamily("qwen", 1_000_000, true, null, TemperatureSupport.Yes, true, []),
        new ModelFamily("minimax", 204_800, true, null, TemperatureSupport.Yes, false, []),
        new ModelFamily("grok", 500_000, true, true, TemperatureSupport.Yes, true, Graded),
        new ModelFamily("doubao", 256_000, true, true, TemperatureSupport.Yes, true, Graded),
        new ModelFamily("hunyuan", 256_000, true, null, TemperatureSupport.Yes, true, []),
        new ModelFamily("hy", 256_000, true, null, TemperatureSupport.Yes, true, [])
    ];

    public const int UnknownContext = 32_768;

    public static bool Matches(string word, string candidate)
    {
        if (string.Equals(word, candidate, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (candidate.Length <= word.Length
            || !candidate.StartsWith(word, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        for (int index = word.Length; index < candidate.Length; index++)
        {
            if (!char.IsAsciiDigit(candidate[index]))
            {
                return false;
            }
        }

        return true;
    }

    public static ModelFamily? Match(string id)
    {
        string[] words = ModelIdNormalizer.Words(id);

        for (int family = 0; family < All.Count; family++)
        {
            for (int word = 0; word < words.Length; word++)
            {
                if (Matches(All[family].Word, words[word]))
                {
                    return All[family];
                }
            }
        }

        return null;
    }

    public static ModelFacts Fallback(string id, ModelKind kind)
    {
        return Fallback(id, kind, Match(id));
    }

    public static ModelFacts Fallback(string id, ModelKind kind, ModelFamily? family)
    {
        if (family is null)
        {
            return new ModelFacts
            {
                Key = ModelIdNormalizer.Normalize(id),
                Kind = kind,
                Context = UnknownContext,
                MaxOutput = 4_096,
                Temperature = TemperatureSupport.Unknown
            };
        }

        return new ModelFacts
        {
            Key = ModelIdNormalizer.Normalize(id),
            Kind = kind,
            Context = family.Context,
            MaxOutput = 8_192,
            Temperature = family.Temperature,
            Tools = family.Tools,
            Vision = family.Vision ?? false
        };
    }

    public static IReadOnlyList<ReasoningControl> FallbackControls(string id)
    {
        return FallbackControls(Match(id));
    }

    public static IReadOnlyList<ReasoningControl> FallbackControls(ModelFamily? family)
    {
        if (family is null || !family.Reasoning)
        {
            return [];
        }

        if (family.Efforts.Count == 0)
        {
            return [new ReasoningControl(ReasoningControlKind.Toggle)];
        }

        return
        [
            new ReasoningControl(ReasoningControlKind.Toggle),
            new ReasoningControl(ReasoningControlKind.Effort) { Values = family.Efforts }
        ];
    }
}
