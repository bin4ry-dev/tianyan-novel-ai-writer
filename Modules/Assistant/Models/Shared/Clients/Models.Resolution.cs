using System;
using System.Collections.Generic;

namespace TY.Modules.Assistant.Models;

public enum ModelSource
{
    Unknown,
    Family,
    Artifact,
    UserEdited
}

public sealed record ModelProfile
{
    public string Id { get; init; } = string.Empty;

    public ModelKind Kind { get; init; }

    public int Context { get; init; }

    public int MaxOutput { get; init; }

    public bool Tools { get; init; }

    public bool Vision { get; init; }

    public bool Structured { get; init; }

    public bool Streaming { get; init; } = true;

    public ReasoningDialect? Dialect { get; init; }

    public CacheDialect Cache { get; init; }

    public TemperatureSupport Temperature { get; init; }

    public IReadOnlyList<ReasoningControl> Controls { get; init; } = [];

    public string ReasoningField { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public ModelSource Source { get; init; }

    public bool Reasons { get; init; }

    public bool SupportsFast { get; init; }

    public bool SupportsReasoning => ReasoningControls.Supports(Controls);

    public bool CanTurnOffReasoning => ReasoningControls.CanTurnOff(Controls);

    public bool CanEditThinking => ReasoningControls.CanToggle(Controls);

    public bool ThinksSilently => Reasons && !SupportsReasoning;

    public bool HasBudget => ReasoningControls.Budget(Controls) is not null;

    public IReadOnlyList<string> SelectableEfforts => ReasoningControls.Selectable(Controls);

    public int? ReasoningBudget(int? wanted)
    {
        if (wanted is null)
        {
            return null;
        }

        ReasoningControl? control = ReasoningControls.Budget(Controls);

        return control is null ? wanted : Math.Max(wanted.Value, control.Minimum);
    }
}

public sealed class ModelResolver
{
    private readonly ModelCatalog _catalog;

    public ModelResolver(ModelCatalog catalog)
    {
        _catalog = catalog;
    }

    public string NativeProtocol(string id)
    {
        return _catalog.FindServing(id)?.Protocol ?? string.Empty;
    }

    public ModelProfile Resolve(ModelRow row)
    {
        return Resolve(row, null);
    }

    public ModelProfile Resolve(ModelRow row, string? protocol)
    {
        ModelServing? serving = _catalog.FindServing(row.Id);

        ModelFacts? known = _catalog.FindFacts(row.Id);

        bool graded = serving is { Controls.Count: > 0 };

        ModelFamily? family = known is null || !graded ? ModelFamilies.Match(row.Id) : null;

        ModelFacts facts = known ?? ModelFamilies.Fallback(row.Id, row.Kind, family);

        ModelSource source = known is not null
            ? ModelSource.Artifact
            : family is null
                ? ModelSource.Unknown
                : ModelSource.Family;

        IReadOnlyList<ReasoningControl> controls = graded
            ? serving!.Controls
            : ModelFamilies.FallbackControls(family);

        if (row.IsUserEdited)
        {
            return new ModelProfile
            {
                Id = row.Id,
                Kind = row.Kind,
                Context = row.Context,
                MaxOutput = row.MaxOutput,
                Tools = row.Tools,
                Vision = row.Vision,
                Structured = facts.Structured,
                Temperature = row.Temperature,
                Controls = controls,
                ReasoningField = serving?.ReasoningField ?? string.Empty,
                Status = serving?.Status ?? string.Empty,
                Source = ModelSource.UserEdited,
                Streaming = row.Streaming,
                Dialect = row.Dialect
                    ?? serving?.Dialect
                    ?? (protocol is null ? null : ReasoningDialects.Infer(protocol, row.Id)),
                Reasons = serving?.Reasoning ?? controls.Count > 0,
                SupportsFast = serving?.Fast ?? false,
                Cache = CacheDialects.ForProtocol(protocol)
            };
        }

        return new ModelProfile
        {
            Id = row.Id,
            Kind = facts.Kind,
            Context = facts.Context,
            MaxOutput = facts.MaxOutput,
            Tools = facts.Tools,
            Vision = facts.Vision,
            Structured = facts.Structured,
            Temperature = facts.Temperature,
            Controls = controls,
            ReasoningField = serving?.ReasoningField ?? string.Empty,
            Status = serving?.Status ?? string.Empty,
            Source = source,
            Streaming = facts.Kind == ModelKind.Chat,
            Dialect = row.Dialect
                ?? serving?.Dialect
                ?? (protocol is null ? null : ReasoningDialects.Infer(protocol, row.Id)),
            Reasons = serving?.Reasoning ?? controls.Count > 0,
            SupportsFast = serving?.Fast ?? false,
            Cache = CacheDialects.ForProtocol(protocol)
        };
    }

    public ModelRow Describe(ModelRow row)
    {
        ModelProfile profile = Resolve(row);

        if (row.IsUserEdited)
        {
            return row;
        }

        return row with
        {
            Kind = profile.Kind,
            Context = profile.Context,
            MaxOutput = profile.MaxOutput,
            Tools = profile.Tools,
            Vision = profile.Vision,
            Temperature = profile.Temperature,
            Streaming = profile.Streaming
        };
    }
}
