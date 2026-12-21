using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Models;

public sealed class ModelChoices : IModelChoices
{
    private readonly ModelsOptionsStore _options;

    private readonly ModelResolver _resolver;

    private string _signature;

    public ModelChoices(ModelsOptionsStore options, ModelResolver resolver)
    {
        _options = options;
        _resolver = resolver;
        _signature = Snapshot();

        options.Changed += OnOptionsChanged;
    }

    public event Action? Changed;

    public IReadOnlyList<ModelOption> ForChat()
    {
        ModelsOptions options = _options.Current;
        Catalog catalog = Enabled(options);
        ModelAssignment? assignment = Chat(options);
        IReadOnlyList<ModelOption> all = All(catalog, options);
        List<ModelOption> offered = [];

        Add(offered, catalog, options, assignment?.Primary);
        Add(offered, catalog, options, assignment?.Fallback);

        foreach (ModelOption option in all)
        {
            if (offered.Any(existing =>
                existing.ProviderKey == option.ProviderKey
                && existing.ModelId == option.ModelId))
            {
                continue;
            }

            offered.Add(option);
        }

        return offered;
    }

    public ModelQuickView Quick(ModelRole role, string providerKey, string modelId)
    {
        ModelsOptions options = _options.Current;
        Catalog catalog = Enabled(options);
        ModelAssignment? assignment = For(options, role);

        IReadOnlyList<ModelOption> candidates = All(catalog, options);

        ModelQuickView view = new()
        {
            Candidates = candidates,
            Primary = Match(candidates, assignment?.Primary),
            Fallback = Match(candidates, assignment?.Fallback)
        };

        if (providerKey.Length == 0
            || modelId.Length == 0
            || !catalog.Models.TryGetValue((providerKey, modelId), out ModelRow? row))
        {
            return view;
        }

        ModelProfile profile = _resolver.Resolve(row);
        ModelTuning tuned = options.EffectiveTuning(providerKey, modelId);

        return view with
        {
            SupportsThinking = profile.SupportsReasoning,
            CanTurnOffThinking = profile.CanTurnOffReasoning,
            CanEditThinking = profile.CanEditThinking,
            ThinksSilently = profile.ThinksSilently,
            SupportsFast = profile.SupportsFast,
            Efforts = profile.SelectableEfforts,
            Tiers = ContextTiers.For(profile.Context),
            Context = profile.Context,
            Thinking = tuned.Thinking,
            Effort = tuned.Effort,
            ContextTier = tuned.ContextTier,
            Fast = tuned.Fast
        };
    }

    public async Task TuneAsync(ModelOption model, ModelTuneEdit edit, CancellationToken token)
    {
        ModelsOptions current = _options.Current;

        ModelRow? row = current.Models.FirstOrDefault(candidate =>
            candidate.ProviderKey == model.ProviderKey && candidate.Id == model.ModelId);

        if (row is null)
        {
            return;
        }

        ModelTuning wanted = row.Knobs with
        {
            Thinking = edit.Thinking,
            Effort = edit.Effort,
            ContextTier = edit.ContextTier,
            Fast = edit.Fast
        };

        ModelTuning next = wanted.Normalized();

        if (next == row.Knobs)
        {
            return;
        }

        token.ThrowIfCancellationRequested();

        List<ModelRow> models = [];

        foreach (ModelRow candidate in current.Models)
        {
            models.Add(ReferenceEquals(candidate, row) ? row with { Tuning = next } : candidate);
        }

        await _options.SaveAsync(new ModelsOptions
        {
            Providers = [.. current.Providers],
            Models = models,
            Assignments = [.. current.Assignments]
        });
    }

    public async Task AssignAsync(ModelRole role, ModelOption? primary, ModelOption? fallback, CancellationToken token)
    {
        ModelsOptions current = _options.Current;
        ModelPurpose purpose = Purposed(role);

        ModelAssignment desired = new()
        {
            Purpose = purpose,
            Primary = Reference(primary),
            Fallback = Reference(fallback)
        };

        if (Same(For(current, role), desired))
        {
            return;
        }

        List<ModelAssignment> assignments = [];
        bool replaced = false;

        foreach (ModelAssignment item in current.Assignments)
        {
            if (item.Purpose == purpose)
            {
                assignments.Add(desired);
                replaced = true;
            }
            else
            {
                assignments.Add(item);
            }
        }

        if (!replaced)
        {
            assignments.Add(desired);
        }

        token.ThrowIfCancellationRequested();

        await _options.SaveAsync(new ModelsOptions
        {
            Providers = [.. current.Providers],
            Models = [.. current.Models],
            Assignments = assignments
        });
    }

    private void OnOptionsChanged()
    {
        string next = Snapshot();

        if (next == _signature)
        {
            return;
        }

        _signature = next;

        Changed?.Invoke();
    }

    private string Snapshot()
    {
        IReadOnlyList<ModelOption> offered = ForChat();

        return Signature(offered) + '\v' + Tunings(offered);
    }

    private string Tunings(IReadOnlyList<ModelOption> offered)
    {
        ModelsOptions options = _options.Current;

        return string.Join(
            '\n',
            offered.Select(option => Followed(options, option)));
    }

    private static string Followed(ModelsOptions options, ModelOption option)
    {
        ModelTuning tuned = options.EffectiveTuning(option.ProviderKey, option.ModelId);

        return (tuned.Thinking is null ? "-" : tuned.Thinking.Value ? "1" : "0")
            + "|" + tuned.Effort
            + "|" + (tuned.ContextTier?.ToString(CultureInfo.InvariantCulture) ?? "-")
            + "|" + (tuned.Fast is null ? "-" : tuned.Fast.Value ? "1" : "0");
    }

    private static ModelAssignment? Chat(ModelsOptions options)
    {
        return options.Assignments.FirstOrDefault(item => item.Purpose == ModelPurpose.Chat);
    }

    private static ModelAssignment? For(ModelsOptions options, ModelRole role)
    {
        ModelPurpose purpose = Purposed(role);

        return options.Assignments.FirstOrDefault(item => item.Purpose == purpose);
    }

    private static ModelPurpose Purposed(ModelRole role)
    {
        return role switch
        {
            ModelRole.Structured => ModelPurpose.Structured,
            ModelRole.Polish => ModelPurpose.Polish,
            _ => ModelPurpose.Chat
        };
    }

    private static Catalog Enabled(ModelsOptions options)
    {
        HashSet<string> live = new(StringComparer.Ordinal);
        Dictionary<string, string> owners = new(StringComparer.Ordinal);

        foreach (ProviderRow provider in options.Providers)
        {
            if (provider.IsEnabled)
            {
                live.Add(provider.Key);
            }

            ModelProvider? preset = ModelProviders.Find(provider.Key);

            owners.TryAdd(
                provider.Key,
                preset?.Title
                    ?? (provider.Name.Trim().Length > 0
                        ? provider.Name.Trim()
                        : EndpointKinds.Find(provider.Kind).Title));
        }

        Dictionary<(string Provider, string Model), ModelRow> models = [];
        List<(string Provider, string Model)> ordered = [];

        foreach (ModelRow row in options.Models)
        {
            if (!row.IsEnabled
                || row.Kind != ModelKind.Chat
                || row.IsRetired
                || !live.Contains(row.ProviderKey))
            {
                continue;
            }

            if (models.TryAdd((row.ProviderKey, row.Id), row))
            {
                ordered.Add((row.ProviderKey, row.Id));
            }
        }

        return new Catalog(models, ordered, owners);
    }

    private IReadOnlyList<ModelOption> All(Catalog catalog, ModelsOptions options)
    {
        List<ModelOption> offered = [];

        foreach ((string provider, string model) in catalog.Ordered)
        {
            if (!catalog.Models.TryGetValue((provider, model), out ModelRow? row))
            {
                continue;
            }

            offered.Add(new ModelOption(
                provider,
                model,
                Tuned(catalog, options, row, provider, model)));
        }

        return offered;
    }

    private void Add(List<ModelOption> offered, Catalog catalog, ModelsOptions options, ModelReference? reference)
    {
        if (reference is null
            || !reference.IsSet
            || !catalog.Models.TryGetValue((reference.ProviderKey, reference.ModelId), out ModelRow? row)
            || offered.Any(option =>
                option.ProviderKey == reference.ProviderKey
                && option.ModelId == reference.ModelId))
        {
            return;
        }

        offered.Add(new ModelOption(
            reference.ProviderKey,
            reference.ModelId,
            Tuned(catalog, options, row, reference.ProviderKey, reference.ModelId)));
    }

    private static string Titled(Catalog catalog, string providerKey, string modelId)
    {
        return catalog.Owners.TryGetValue(providerKey, out string? owner)
            ? owner + " · " + modelId
            : modelId;
    }

    private string Tuned(
        Catalog catalog,
        ModelsOptions options,
        ModelRow row,
        string providerKey,
        string modelId)
    {
        string title = Titled(catalog, providerKey, modelId);
        ModelProfile profile = _resolver.Resolve(row);
        ModelTuning tuning = options.EffectiveTuning(providerKey, modelId);

        string suffix = TuningLabels.Format(profile, tuning);

        return suffix.Length == 0 ? title : title + " " + suffix;
    }

    private static ModelOption? Match(IReadOnlyList<ModelOption> offered, ModelReference? reference)
    {
        if (reference is null || !reference.IsSet)
        {
            return null;
        }

        return offered.FirstOrDefault(option =>
            option.ProviderKey == reference.ProviderKey && option.ModelId == reference.ModelId);
    }

    private static ModelReference Reference(ModelOption? option)
    {
        return option is null
            ? new ModelReference()
            : new ModelReference { ProviderKey = option.ProviderKey, ModelId = option.ModelId };
    }

    private static bool Same(ModelAssignment? current, ModelAssignment next)
    {
        return current is not null
            && current.Primary.ProviderKey == next.Primary.ProviderKey
            && current.Primary.ModelId == next.Primary.ModelId
            && current.Fallback.ProviderKey == next.Fallback.ProviderKey
            && current.Fallback.ModelId == next.Fallback.ModelId;
    }

    private static string Signature(IReadOnlyList<ModelOption> options)
    {
        return string.Join(
            '\n',
            options.Select(option => option.ProviderKey + "|" + option.ModelId + "|" + option.Title));
    }

    private sealed record Catalog(
        Dictionary<(string Provider, string Model), ModelRow> Models,
        List<(string Provider, string Model)> Ordered,
        Dictionary<string, string> Owners);
}

public static class TuningLabels
{
    public static string Format(ModelProfile profile, ModelTuning tuning)
    {
        List<string> parts = [];

        if (tuning.ContextTier is { } tier && tier > 0)
        {
            parts.Add(Sized(tier));
        }

        if (profile.SupportsReasoning && !tuning.TurnsOffReasoning && tuning.Effort.Length > 0)
        {
            parts.Add(Effort(tuning.Effort));
        }

        if (profile.SupportsFast && tuning.Fast == true)
        {
            parts.Add(ModelsText.FieldFast);
        }

        return string.Join(' ', parts);
    }

    private static string Effort(string effort)
    {
        return effort switch
        {
            ReasoningEfforts.ExtraHigh => "XHigh",
            _ => char.ToUpperInvariant(effort[0]) + effort[1..]
        };
    }

    private static string Sized(int tokens)
    {
        if (tokens >= 1_000_000 && tokens % 100_000 == 0)
        {
            return (tokens / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "M";
        }

        return (tokens / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K";
    }
}
