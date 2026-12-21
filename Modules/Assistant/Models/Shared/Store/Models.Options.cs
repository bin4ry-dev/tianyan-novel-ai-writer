using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Models;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ModelsOptions))]
internal sealed partial class ModelsOptionsJson : JsonSerializerContext
{
}

[JsonConverter(typeof(JsonStringEnumConverter<ModelPurpose>))]
public enum ModelPurpose
{
    Chat,
    Structured,
    Polish,
    Embedding,
    Rerank,
    Image
}

public static class ModelPurposes
{
    public static IReadOnlyList<ModelPurpose> All { get; } = Enum.GetValues<ModelPurpose>();

    public static ModelKind KindOf(ModelPurpose purpose)
    {
        return purpose switch
        {
            ModelPurpose.Embedding => ModelKind.Embedding,
            ModelPurpose.Image => ModelKind.Image,
            ModelPurpose.Rerank => ModelKind.Rerank,
            _ => ModelKind.Chat
        };
    }

    public static string Describe(ModelPurpose purpose)
    {
        return purpose switch
        {
            ModelPurpose.Structured => ModelsText.PurposeStructured,
            ModelPurpose.Polish => ModelsText.PurposePolish,
            ModelPurpose.Embedding => ModelsText.PurposeEmbedding,
            ModelPurpose.Image => ModelsText.PurposeImage,
            ModelPurpose.Rerank => ModelsText.PurposeRerank,
            _ => ModelsText.PurposeChat
        };
    }
}

public sealed record ModelReference
{
    public string ProviderKey { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    public bool IsSet => ProviderKey.Length > 0 && ModelId.Length > 0;

    public bool Matches(ModelReference other)
    {
        return string.Equals(ProviderKey, other.ProviderKey, StringComparison.Ordinal)
            && string.Equals(ModelId, other.ModelId, StringComparison.Ordinal);
    }
}

public static class ModelReferences
{
    public static ModelReference BuiltinEmbedding()
    {
        return new ModelReference
        {
            ProviderKey = ModelProviders.BuiltinKey,
            ModelId = ModelProviders.BuiltinEmbeddingId
        };
    }

    public static bool IsBuiltinEmbedding(ModelReference? value)
    {
        return value is not null
            && string.Equals(value.ProviderKey, ModelProviders.BuiltinKey, StringComparison.Ordinal)
            && string.Equals(value.ModelId, ModelProviders.BuiltinEmbeddingId, StringComparison.Ordinal);
    }
}

public sealed record ModelAssignment
{
    public ModelPurpose Purpose { get; set; }

    public ModelReference Primary { get; set; } = new();

    public ModelReference Fallback { get; set; } = new();
}

public sealed record ModelRow
{
    public string ProviderKey { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    public ModelKind Kind { get; set; }

    public string ProtocolKey { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public bool IsRetired { get; set; }

    public int Context { get; set; }

    public int MaxOutput { get; set; }

    public bool Tools { get; set; }

    public bool Vision { get; set; }

    public bool Streaming { get; set; } = true;

    public ReasoningDialect? Dialect { get; set; }

    public TemperatureSupport Temperature { get; set; }

    public bool IsUserEdited { get; set; }

    public bool IsUserAdded { get; set; }

    public ModelTuning? Tuning { get; set; }

    public ModelTuning Knobs => Tuning ?? ModelTuning.Empty;
}

public sealed record ProviderRow
{
    public string Key { get; set; } = string.Empty;

    public EndpointKind Kind { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ProtocolKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = string.Empty;

    public string ChatPath { get; set; } = string.Empty;

    public List<ProtocolHeader> Headers { get; set; } = [];

    public string KeyCipher { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public int ConcurrencyLimit { get; set; } = ModelsOptions.NoConcurrency;

    public string FetchedAt { get; set; } = string.Empty;

    public ModelTuning? Tuning { get; set; }

    public ModelTuning Template => Tuning ?? ModelTuning.Empty;
}

public sealed record ModelsOptions
{
    public const int NoConcurrency = 0;

    public const int MinimumConcurrency = 1;

    public const int MaximumConcurrency = 500;

    public const int MinimumContext = 1_024;

    public const int MaximumContext = 16_000_000;

    public const int MinimumOutput = 256;

    public const int MaximumOutput = 4_000_000;

    public List<ProviderRow> Providers { get; set; } = [];

    public List<ModelRow> Models { get; set; } = [];

    public List<ModelAssignment> Assignments { get; set; } = [];

    public ModelTuning EffectiveTuning(string providerKey, string modelId)
    {
        ModelTuning template = Providers.FirstOrDefault(row => row.Key == providerKey)?.Template
            ?? ModelTuning.Empty;

        ModelTuning own = Models
            .FirstOrDefault(row => row.ProviderKey == providerKey && row.Id == modelId)?.Knobs
            ?? ModelTuning.Empty;

        return own.Over(template);
    }

    public ModelAssignment EffectiveAssignment(ModelPurpose purpose)
    {
        ModelAssignment? stored = Assignments.FirstOrDefault(row => row.Purpose == purpose);

        if (stored is not null && (stored.Primary.IsSet || stored.Fallback.IsSet))
        {
            return stored;
        }

        return purpose switch
        {
            ModelPurpose.Structured or ModelPurpose.Polish => EffectiveChatAssignment(),
            ModelPurpose.Chat => AutoChatAssignment(),
            _ => stored ?? new ModelAssignment { Purpose = purpose }
        };
    }

    public List<ModelReference> EnabledChatModels()
    {
        HashSet<string> live = new(StringComparer.Ordinal);

        foreach (ProviderRow provider in Providers)
        {
            if (provider.IsEnabled)
            {
                live.Add(provider.Key);
            }
        }

        List<ModelReference> enabled = [];

        foreach (ModelRow row in Models)
        {
            if (row.IsEnabled
                && !row.IsRetired
                && row.Kind == ModelKind.Chat
                && live.Contains(row.ProviderKey))
            {
                enabled.Add(new ModelReference { ProviderKey = row.ProviderKey, ModelId = row.Id });
            }
        }

        return enabled;
    }

    private ModelAssignment EffectiveChatAssignment()
    {
        ModelAssignment? chat = Assignments.FirstOrDefault(row => row.Purpose == ModelPurpose.Chat);

        return chat is not null && (chat.Primary.IsSet || chat.Fallback.IsSet)
            ? chat
            : AutoChatAssignment();
    }

    private ModelAssignment AutoChatAssignment()
    {
        List<ModelReference> enabled = EnabledChatModels();

        return new ModelAssignment
        {
            Purpose = ModelPurpose.Chat,
            Primary = enabled.Count > 0 ? enabled[0] : new ModelReference(),
            Fallback = enabled.Count > 1 ? enabled[1] : new ModelReference()
        };
    }

    public ModelsOptions Normalized()
    {
        List<ProviderRow> providers = [];
        HashSet<string> owners = new(StringComparer.Ordinal);

        foreach (ProviderRow provider in Providers)
        {
            string key = provider.Key.Trim();

            if (key.Length == 0
                || owners.Contains(key))
            {
                continue;
            }

            ModelProvider? preset = ModelProviders.Find(key);

            if (preset is null && !ModelProviders.IsCustom(key))
            {
                continue;
            }

            providers.Add(new ProviderRow
            {
                Key = key,
                Kind = ModelProviders.KindOf(key, provider.Kind),
                Name = provider.Name.Trim(),
                ProtocolKey = provider.ProtocolKey.Length == 0 || ModelProtocols.Find(provider.ProtocolKey) is not null
                    ? provider.ProtocolKey
                    : string.Empty,
                BaseUrl = provider.BaseUrl.Trim(),
                ChatPath = provider.ChatPath.Trim(),
                Headers = [.. EndpointHeaders.Normalized(provider.Headers)],
                KeyCipher = provider.KeyCipher.Trim(),
                IsEnabled = provider.IsEnabled,
                ConcurrencyLimit = Clamp(
                    provider.ConcurrencyLimit,
                    NoConcurrency,
                    MaximumConcurrency,
                    NoConcurrency),
                FetchedAt = provider.FetchedAt.Trim(),
                Tuning = provider.Template.Normalized()
            });

            owners.Add(key);
        }

        List<ModelRow> models = [];
        HashSet<(string Owner, string Id)> taken = [];
        HashSet<(string Owner, string Id)> enabled = [];

        foreach (ModelRow model in Models)
        {
            string id = model.Id.Trim();
            string owner = model.ProviderKey.Trim();

            if (id.Length == 0
                || owner.Length == 0
                || !owners.Contains(owner)
                || !taken.Add((owner, id)))
            {
                continue;
            }

            bool live = model.IsEnabled;

            if (live)
            {
                enabled.Add((owner, id));
            }

            models.Add(new ModelRow
            {
                ProviderKey = owner,
                Id = id,
                Kind = Enum.IsDefined(model.Kind) ? model.Kind : ModelKind.Chat,
                ProtocolKey = ModelProtocols.IsReal(model.ProtocolKey) ? model.ProtocolKey : string.Empty,
                IsEnabled = live,
                IsRetired = model.IsRetired,
                Context = Clamp(model.Context, MinimumContext, MaximumContext, ModelFamilies.UnknownContext),
                MaxOutput = Clamp(model.MaxOutput, MinimumOutput, MaximumOutput, MinimumOutput),
                Tools = model.Tools,
                Vision = model.Vision,
                Streaming = model.Streaming,
                Dialect = model.Dialect is not null && Enum.IsDefined(model.Dialect.Value)
                    ? model.Dialect
                    : null,
                Temperature = Enum.IsDefined(model.Temperature) ? model.Temperature : TemperatureSupport.Unknown,
                IsUserEdited = model.IsUserEdited,
                IsUserAdded = model.IsUserAdded,
                Tuning = model.Knobs.Normalized()
            });
        }

        List<ModelAssignment> assignments = [];

        foreach (ModelPurpose purpose in ModelPurposes.All)
        {
            ModelAssignment? stored = Assignments.FirstOrDefault(row => row.Purpose == purpose);

            assignments.Add(new ModelAssignment
            {
                Purpose = purpose,
                Primary = Primary(purpose, stored?.Primary, enabled),
                Fallback = Fallback(purpose, stored?.Fallback, enabled)
            });
        }

        return new ModelsOptions
        {
            Providers = providers,
            Models = models,
            Assignments = assignments
        };
    }

    private static ModelReference Primary(
        ModelPurpose purpose,
        ModelReference? value,
        HashSet<(string Owner, string Id)> enabled)
    {
        if (purpose != ModelPurpose.Embedding)
        {
            return Reference(purpose, value, enabled);
        }

        ModelReference kept = Reference(purpose, value, enabled);

        return kept.IsSet ? kept : ModelReferences.BuiltinEmbedding();
    }

    private static ModelReference Fallback(
        ModelPurpose purpose,
        ModelReference? value,
        HashSet<(string Owner, string Id)> enabled)
    {
        return purpose == ModelPurpose.Embedding
            ? new ModelReference()
            : Reference(purpose, value, enabled);
    }

    private static ModelReference Reference(
        ModelPurpose purpose,
        ModelReference? value,
        HashSet<(string Owner, string Id)> enabled)
    {
        if (value is null || !value.IsSet)
        {
            return new ModelReference();
        }

        if (purpose == ModelPurpose.Embedding && ModelReferences.IsBuiltinEmbedding(value))
        {
            return ModelReferences.BuiltinEmbedding();
        }

        return enabled.Contains((value.ProviderKey, value.ModelId))
            ? new ModelReference { ProviderKey = value.ProviderKey, ModelId = value.ModelId }
            : new ModelReference();
    }

    private static int Clamp(int value, int minimum, int maximum, int fallback)
    {
        if (value < minimum || value > maximum)
        {
            return Math.Clamp(fallback, minimum, maximum);
        }

        return value;
    }
}

public sealed class ModelsOptionsStore
{
    public const string FeaturePath = @"Assistant\Models";

    public const string FileName = "模型.json";

    private static readonly JsonTypeInfo<ModelsOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<ModelsOptions>(ModelsOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private ModelsOptions _current;

    private string? _written;

    private int _revision;

    public ModelsOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new ModelsOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Modules, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public ModelsOptions Current => Volatile.Read(ref _current);

    public int Revision => Volatile.Read(ref _revision);

    public async Task<bool> SaveAsync(ModelsOptions options)
    {
        string? known = _written;

        (ModelsOptions normalized, string text, string? stored) = await Task.Run(() =>
        {
            ModelsOptions value = options.Normalized();

            return (value, Text(value), known ?? OnDisk());
        });

        if (string.Equals(text, stored, StringComparison.Ordinal))
        {
            _written = text;

            return false;
        }

        await Task.Run(() => _store.Write(FilePath, normalized, TypeInfo));

        _written = text;

        Adopt(normalized);

        return true;
    }

    public event Action? Changed;

    public static bool IsWriteFailure(Exception failure)
    {
        if (failure is AggregateException aggregate)
        {
            return aggregate.InnerExceptions.Any(IsWriteFailure);
        }

        return failure is IOException or UnauthorizedAccessException;
    }

    public async Task ResetAsync()
    {
        await SaveAsync(new ModelsOptions());
    }

    public void Forget()
    {
        _written = null;

        Adopt((_store.Read(FilePath, TypeInfo) ?? new ModelsOptions()).Normalized());
    }

    private static string Text(ModelsOptions options)
    {
        return JsonSerializer.Serialize(options, TypeInfo);
    }

    private string? OnDisk()
    {
        ModelsOptions? read = _store.Read(FilePath, TypeInfo);

        return read is null ? null : Text(read.Normalized());
    }

    private void Adopt(ModelsOptions options)
    {
        Volatile.Write(ref _current, options);

        Interlocked.Increment(ref _revision);

        Changed?.Invoke();
    }
}
