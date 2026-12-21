using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Models;

public enum ReasoningControlKind
{
    Effort,
    Budget,
    Toggle
}

public enum ReasoningDialect
{
    Effort,
    Budget
}

public enum ReasoningSelectionKind
{
    Default,
    Off,
    Auto,
    Effort
}

public sealed record ReasoningControl(ReasoningControlKind Kind)
{
    public IReadOnlyList<string> Values { get; init; } = [];

    public int Minimum { get; init; }
}

public sealed record ReasoningSelection(ReasoningSelectionKind Kind)
{
    public static readonly ReasoningSelection Default = new(ReasoningSelectionKind.Default);

    public string Effort { get; init; } = string.Empty;

    public static ReasoningSelection From(string effort)
    {
        return ReasoningEfforts.IsKnown(effort)
            ? new ReasoningSelection(ReasoningSelectionKind.Effort) { Effort = effort }
            : Default;
    }
}

public static class ReasoningKeys
{
    public const string Effort = "reasoning_effort_native";

    public const string Budget = "reasoning_budget_tokens";
}

public static class ContextTiers
{
    public static IReadOnlyList<int> Ladder { get; } =
        [200_000, 356_000, 500_000, 800_000, 1_000_000];

    public static IReadOnlyList<int> For(int context)
    {
        if (context <= 0)
        {
            return [];
        }

        List<int> offered = [];

        foreach (int rung in Ladder)
        {
            if (rung < context)
            {
                offered.Add(rung);
            }
        }

        offered.Add(context);

        return offered;
    }
}

public static class ReasoningDialects
{
    private sealed record Generation(string Protocol, string Family, int EffortMajor, int EffortMinor);

    private static readonly IReadOnlyList<Generation> Generations =
    [
        new(ModelProtocols.Anthropic, "claude", 4, 6),
        new(ModelProtocols.Gemini, "gemini", 3, 0)
    ];

    public static ReasoningDialect? Infer(string protocol, string id)
    {
        string[] words = ModelIdNormalizer.Words(ModelIdNormalizer.Normalize(id));

        foreach (Generation generation in Generations)
        {
            if (!string.Equals(protocol, generation.Protocol, StringComparison.Ordinal)
                || !TryFamily(words, generation.Family, out int found)
                || !TryVersion(words, found + 1, out int major, out int minor))
            {
                continue;
            }

            return major > generation.EffortMajor
                || major == generation.EffortMajor && minor >= generation.EffortMinor
                ? ReasoningDialect.Effort
                : ReasoningDialect.Budget;
        }

        return null;
    }

    private static bool TryFamily(string[] words, string family, out int found)
    {
        for (int index = 0; index < words.Length; index++)
        {
            if (string.Equals(words[index], family, StringComparison.OrdinalIgnoreCase))
            {
                found = index;

                return true;
            }
        }

        found = -1;

        return false;
    }

    private static bool TryVersion(string[] words, int from, out int major, out int minor)
    {
        major = 0;
        minor = 0;

        for (int index = from; index < words.Length; index++)
        {
            if (!int.TryParse(words[index], out major))
            {
                continue;
            }

            if (index + 1 < words.Length)
            {
                int.TryParse(words[index + 1], out minor);
            }

            return true;
        }

        return false;
    }
}

public sealed record ReasoningSpec
{
    private int _suppressed;

    public static ReasoningSpec Silent => new();

    public bool Enabled { get; init; }

    public string Effort { get; init; } = string.Empty;

    public int? Budget { get; init; }

    public bool? ShowThinking { get; init; }

    public ReasoningDialect? Dialect { get; init; }

    public bool Suppressed => Volatile.Read(ref _suppressed) != 0;

    public bool Wants => Enabled && (Effort.Length > 0 || Budget is not null || ShowThinking is not null);

    public bool Speaks => Wants && !Suppressed;

    public void Suppress()
    {
        Interlocked.Exchange(ref _suppressed, 1);
    }
}

public static class ReasoningEfforts
{
    public const string Minimal = "minimal";

    public const string Low = "low";

    public const string Medium = "medium";

    public const string High = "high";

    public const string ExtraHigh = "xhigh";

    public const string Max = "max";

    public const string Off = GenerationEfforts.Off;

    public static IReadOnlyList<string> Vocabulary { get; } =
        [Minimal, Low, Medium, High, ExtraHigh, Max];

    public static bool IsKnown(string value)
    {
        return Vocabulary.Contains(value, StringComparer.OrdinalIgnoreCase);
    }

    public static ReasoningEffort? ToOfficial(string value)
    {
        return value switch
        {
            Minimal => ReasoningEffort.Low,
            Low => ReasoningEffort.Low,
            Medium => ReasoningEffort.Medium,
            High => ReasoningEffort.High,
            ExtraHigh => ReasoningEffort.ExtraHigh,
            Max => ReasoningEffort.ExtraHigh,
            Off => ReasoningEffort.None,
            _ => null
        };
    }

    public static bool NeedsRawValue(string value)
    {
        return value is Minimal or Max;
    }
}

public static class ReasoningControls
{
    public static bool Supports(IReadOnlyList<ReasoningControl> controls)
    {
        return controls.Count > 0;
    }

    public static bool CanTurnOff(IReadOnlyList<ReasoningControl> controls)
    {
        return controls.Any(control => control.Kind == ReasoningControlKind.Toggle)
            || Efforts(controls).Contains(ReasoningEfforts.Off, StringComparer.OrdinalIgnoreCase);
    }

    public static bool CanToggle(IReadOnlyList<ReasoningControl> controls)
    {
        return controls.Any(control => control.Kind == ReasoningControlKind.Toggle);
    }

    public static IReadOnlyList<string> Efforts(IReadOnlyList<ReasoningControl> controls)
    {
        ReasoningControl? effort = controls.FirstOrDefault(control => control.Kind == ReasoningControlKind.Effort);

        return effort is null ? [] : effort.Values;
    }

    public static IReadOnlyList<string> Selectable(IReadOnlyList<ReasoningControl> controls)
    {
        return [.. Efforts(controls).Where(ReasoningEfforts.IsKnown)];
    }

    public static ReasoningControl? Budget(IReadOnlyList<ReasoningControl> controls)
    {
        return controls.FirstOrDefault(control => control.Kind == ReasoningControlKind.Budget);
    }
}
