using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Models;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ModelArtifactFile))]
internal sealed partial class ModelArtifactJson : JsonSerializerContext
{
}

public enum ModelKind
{
    Chat,
    Embedding,
    Image,
    Rerank
}

public enum TemperatureSupport
{
    Unknown,
    Yes,
    No
}

public static class ModelKinds
{
    private static readonly string[] EmbeddingWords = ["embed", "embedding"];

    private static readonly string[] RerankWords = ["rerank", "reranker"];

    private static readonly string[] ImageWords =
    [
        "dall-e",
        "gpt-image",
        "imagen",
        "flux",
        "seedream",
        "seededit",
        "wanx",
        "kolors",
        "irag",
        "cogview",
        "stable-diffusion",
        "sdxl",
        "qwen-image",
        "hunyuan-image",
        "glm-image",
        "step-1x"
    ];

    public static IReadOnlyList<ModelKind> All { get; } = [.. Enum.GetValues<ModelKind>()];

    public static ModelKind Guess(string id)
    {
        if (Mentions(id, RerankWords))
        {
            return ModelKind.Rerank;
        }

        if (Mentions(id, EmbeddingWords))
        {
            return ModelKind.Embedding;
        }

        return Mentions(id, ImageWords) ? ModelKind.Image : ModelKind.Chat;
    }

    public static string Title(ModelKind kind)
    {
        return kind switch
        {
            ModelKind.Embedding => ModelsText.KindEmbedding,
            ModelKind.Image => ModelsText.KindImage,
            ModelKind.Rerank => ModelsText.KindRerank,
            _ => ModelsText.KindChat
        };
    }

    private static bool Mentions(string id, string[] words)
    {
        foreach (string word in words)
        {
            if (id.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

public sealed record ModelFacts
{
    public string Key { get; init; } = string.Empty;

    public ModelKind Kind { get; init; }

    public int Context { get; init; }

    public int MaxInput { get; init; }

    public int MaxOutput { get; init; }

    public TemperatureSupport Temperature { get; init; }

    public bool Tools { get; init; }

    public bool Structured { get; init; }

    public bool Vision { get; init; }
}

public sealed record ModelServing
{
    public string Id { get; init; } = string.Empty;

    public string Key { get; init; } = string.Empty;

    public bool Reasoning { get; init; }

    public IReadOnlyList<ReasoningControl> Controls { get; init; } = [];

    public ReasoningDialect? Dialect { get; init; }

    public string ReasoningField { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public bool Fast { get; init; }

    public string Protocol { get; init; } = string.Empty;
}

public sealed record ModelArtifact
{
    public string Generated { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, ModelFacts> Facts { get; init; } =
        new Dictionary<string, ModelFacts>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, IReadOnlyList<ModelServing>> Servings { get; init; } =
        new Dictionary<string, IReadOnlyList<ModelServing>>(StringComparer.OrdinalIgnoreCase);

    public static ModelArtifact Empty { get; } = new();
}

public static class ModelIdNormalizer
{
    private const int ShortestRun = 2;

    private static readonly string[] VariantSuffixes = ["free", "thinking", "instruct"];

    private static readonly string[] QuantizationSuffixes = ["fp8", "int8", "awq", "bf16"];

    public static string Normalize(string id)
    {
        string[] parts = Parts(id);

        return parts.Length == 0 ? Bare(id) : string.Join('-', parts, 0, Core(parts));
    }

    public static string[] Words(string id)
    {
        return Split(Bare(id));
    }

    public static IEnumerable<string> Candidates(string id)
    {
        string[] parts = Parts(id);

        if (parts.Length == 0)
        {
            yield return Bare(id);

            yield break;
        }

        int kept = Core(parts);

        yield return string.Join('-', parts, 0, kept);

        for (int length = kept - 1; length >= ShortestRun; length--)
        {
            for (int start = 0; start + length <= kept; start++)
            {
                yield return string.Join('-', parts, start, length);
            }
        }
    }

    private static string[] Parts(string id)
    {
        string value = Bare(id);

        int slash = value.LastIndexOf('/');

        if (slash >= 0 && HasCore(value, slash + 1))
        {
            value = value[(slash + 1)..];
        }

        return Split(value);
    }

    private static string Bare(string id)
    {
        return id.Trim().ToLowerInvariant();
    }

    private static int Core(string[] parts)
    {
        int kept = parts.Length;

        while (kept > 1 && IsDroppable(parts[kept - 1]))
        {
            kept--;
        }

        return kept;
    }

    private static string[] Split(string value)
    {
        List<string> parts = [];
        int start = -1;

        for (int index = 0; index < value.Length; index++)
        {
            if (char.IsAsciiLetterOrDigit(value[index]))
            {
                if (start < 0)
                {
                    start = index;
                }

                continue;
            }

            if (start >= 0)
            {
                parts.Add(value[start..index]);
                start = -1;
            }
        }

        if (start >= 0)
        {
            parts.Add(value[start..]);
        }

        return [.. parts];
    }

    private static bool HasCore(string value, int from)
    {
        for (int index = from; index < value.Length; index++)
        {
            if (char.IsAsciiLetterOrDigit(value[index]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDroppable(string part)
    {
        if (Mentions(VariantSuffixes, part) || Mentions(QuantizationSuffixes, part))
        {
            return true;
        }

        return part.Length >= 6 && IsAllDigits(part);
    }

    private static bool Mentions(string[] words, string part)
    {
        foreach (string word in words)
        {
            if (string.Equals(word, part, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAllDigits(string part)
    {
        foreach (char letter in part)
        {
            if (!char.IsAsciiDigit(letter))
            {
                return false;
            }
        }

        return true;
    }
}

public sealed class ModelCatalog
{
    private const string ResourceSuffix = "Models.Resources.Models.json";

    private static readonly JsonTypeInfo<ModelArtifactFile> TypeInfo =
        JsonTypeInfoFactory.Readable<ModelArtifactFile>(ModelArtifactJson.Default);

    private readonly ILogger<ModelCatalog> _logger;

    private ModelArtifact? _artifact;

    private Dictionary<string, ServingIndex>? _served;

    private ServingIndex? _global;

    public ModelCatalog(ILogger<ModelCatalog> logger)
    {
        _logger = logger;
    }

    public ModelArtifact Artifact => _artifact ??= Read();

    public ModelFacts? FindFacts(string id)
    {
        foreach (string candidate in ModelIdNormalizer.Candidates(id))
        {
            if (Artifact.Facts.TryGetValue(candidate, out ModelFacts? facts))
            {
                return facts;
            }
        }

        return null;
    }

    public ModelServing? FindServing(string providerKey, string id)
    {
        if (!Index.TryGetValue(providerKey, out ServingIndex? served))
        {
            return null;
        }

        return Match(served, id);
    }

    public ModelServing? FindServing(string id)
    {
        return Match(Global, id);
    }

    private static ModelServing? Match(ServingIndex served, string id)
    {
        if (served.ById.TryGetValue(id, out ModelServing? exact))
        {
            return exact;
        }

        foreach (string candidate in ModelIdNormalizer.Candidates(id))
        {
            if (served.ByKey.TryGetValue(candidate, out ModelServing? matched))
            {
                return matched;
            }
        }

        return null;
    }

    public IReadOnlyList<ModelServing> Servings(string providerKey)
    {
        return Artifact.Servings.TryGetValue(providerKey, out IReadOnlyList<ModelServing>? servings) ? servings : [];
    }

    private Dictionary<string, ServingIndex> Index => _served ??= Build();

    private ServingIndex Global => _global ??= BuildGlobal();

    private Dictionary<string, ServingIndex> Build()
    {
        Dictionary<string, ServingIndex> index = new(StringComparer.OrdinalIgnoreCase);

        foreach (KeyValuePair<string, IReadOnlyList<ModelServing>> pair in Artifact.Servings)
        {
            index[pair.Key] = new ServingIndex(pair.Value);
        }

        return index;
    }

    private ServingIndex BuildGlobal()
    {
        List<ModelServing> all = [];

        foreach (string providerKey in Artifact.Servings.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            all.AddRange(Artifact.Servings[providerKey]);
        }

        return new ServingIndex(all, keepRicher: true);
    }

    private static string Key(ModelServing serving)
    {
        return serving.Key.Length > 0 ? serving.Key : ModelIdNormalizer.Normalize(serving.Id);
    }

    private ModelArtifact Read()
    {
        try
        {
            Assembly assembly = typeof(ModelCatalog).Assembly;

            string? name = assembly
                .GetManifestResourceNames()
                .FirstOrDefault(candidate => candidate.EndsWith(ResourceSuffix, StringComparison.Ordinal));

            if (name is null)
            {
                _logger.LogWarning("内置模型产物不在程序集里，能力一律走系列兜底");

                return ModelArtifact.Empty;
            }

            using Stream? stream = assembly.GetManifestResourceStream(name);

            if (stream is null)
            {
                return ModelArtifact.Empty;
            }

            ModelArtifactFile? file = JsonSerializer.Deserialize(stream, TypeInfo);

            return file is null ? ModelArtifact.Empty : Compose(file);
        }
        catch (Exception failure) when (failure is JsonException or IOException or NotSupportedException)
        {
            _logger.LogWarning(failure, "读取内置模型产物失败，能力一律走系列兜底");

            return ModelArtifact.Empty;
        }
    }

    private static ModelArtifact Compose(ModelArtifactFile file)
    {
        Dictionary<string, ModelFacts> facts = new(StringComparer.OrdinalIgnoreCase);

        foreach (ModelFactsRow row in file.Models ?? [])
        {
            string key = row.Key ?? string.Empty;

            if (key.Length == 0 || facts.ContainsKey(key))
            {
                continue;
            }

            facts[key] = new ModelFacts
            {
                Key = key,
                Kind = row.Kind,
                Context = row.Context,
                MaxInput = row.MaxInput,
                MaxOutput = row.MaxOutput,
                Temperature = row.Temperature,
                Tools = row.Tools,
                Structured = row.Structured,
                Vision = row.Vision
            };
        }

        Dictionary<string, IReadOnlyList<ModelServing>> servings = new(StringComparer.OrdinalIgnoreCase);

        foreach (ModelProviderRow provider in file.Providers ?? [])
        {
            string providerKey = provider.Key ?? string.Empty;

            if (providerKey.Length == 0)
            {
                continue;
            }

            List<ModelServing> served = [];

            string protocol = NativeProtocol(providerKey);

            foreach (ModelServingRow row in provider.Models ?? [])
            {
                string id = row.Id ?? string.Empty;

                if (id.Length == 0)
                {
                    continue;
                }

                served.Add(new ModelServing
                {
                    Id = id,
                    Key = string.IsNullOrEmpty(row.Key) ? ModelIdNormalizer.Normalize(id) : row.Key,
                    Reasoning = row.Reasoning,
                    Controls = Controls(row.Controls),
                    Dialect = row.Dialect,
                    ReasoningField = row.ReasoningField ?? string.Empty,
                    Status = row.Status ?? string.Empty,
                    Fast = row.Fast,
                    Protocol = protocol
                });
            }

            servings[providerKey] = served;
        }

        return new ModelArtifact
        {
            Generated = file.Generated ?? string.Empty,
            Facts = facts,
            Servings = servings
        };
    }

    private static string NativeProtocol(string providerKey)
    {
        return providerKey switch
        {
            "anthropic" => ModelProtocols.Anthropic,
            "google" => ModelProtocols.Gemini,
            "openai" => ModelProtocols.Responses,
            _ => string.Empty
        };
    }

    private static IReadOnlyList<ReasoningControl> Controls(IReadOnlyList<ReasoningControlRow>? rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return [];
        }

        List<ReasoningControl> controls = [];

        foreach (ReasoningControlRow row in rows)
        {
            controls.Add(new ReasoningControl(row.Kind)
            {
                Values = row.Values ?? [],
                Minimum = row.Minimum
            });
        }

        return controls;
    }

    private sealed class ServingIndex
    {
        public ServingIndex(IReadOnlyList<ModelServing> servings)
            : this(servings, keepRicher: false)
        {
        }

        public ServingIndex(IReadOnlyList<ModelServing> servings, bool keepRicher)
        {
            for (int index = 0; index < servings.Count; index++)
            {
                ModelServing serving = servings[index];

                Offer(ById, serving.Id, serving, keepRicher);
                Offer(ByKey, Key(serving), serving, keepRicher);
            }
        }

        public Dictionary<string, ModelServing> ById { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, ModelServing> ByKey { get; } = new(StringComparer.OrdinalIgnoreCase);

        private static void Offer(
            Dictionary<string, ModelServing> map,
            string key,
            ModelServing serving,
            bool keepRicher)
        {
            if (!map.TryGetValue(key, out ModelServing? existing))
            {
                map[key] = serving;

                return;
            }

            if (keepRicher && Richer(serving, existing))
            {
                map[key] = serving;
            }
        }

        private static bool Richer(ModelServing candidate, ModelServing incumbent)
        {
            int byEffort = Efforts(candidate) - Efforts(incumbent);

            if (byEffort != 0)
            {
                return byEffort > 0;
            }

            int byControls = candidate.Controls.Count - incumbent.Controls.Count;

            if (byControls != 0)
            {
                return byControls > 0;
            }

            if (candidate.Fast != incumbent.Fast)
            {
                return candidate.Fast;
            }

            return candidate.Reasoning && !incumbent.Reasoning;
        }

        private static int Efforts(ModelServing serving)
        {
            return ReasoningControls.Selectable(serving.Controls).Count;
        }
    }
}

internal sealed record ModelArtifactFile
{
    public string? Generated { get; init; }

    public IReadOnlyList<ModelFactsRow>? Models { get; init; }

    public IReadOnlyList<ModelProviderRow>? Providers { get; init; }
}

internal sealed record ModelFactsRow
{
    public string? Key { get; init; }

    public ModelKind Kind { get; init; }

    public int Context { get; init; }

    public int MaxInput { get; init; }

    public int MaxOutput { get; init; }

    public TemperatureSupport Temperature { get; init; }

    public bool Tools { get; init; }

    public bool Structured { get; init; }

    public bool Vision { get; init; }
}

internal sealed record ModelProviderRow
{
    public string? Key { get; init; }

    public IReadOnlyList<ModelServingRow>? Models { get; init; }
}

internal sealed record ModelServingRow
{
    public string? Id { get; init; }

    public string? Key { get; init; }

    public bool Reasoning { get; init; }

    public IReadOnlyList<ReasoningControlRow>? Controls { get; init; }

    public ReasoningDialect? Dialect { get; init; }

    public string? ReasoningField { get; init; }

    public string? Status { get; init; }

    public bool Fast { get; init; }
}

internal sealed record ReasoningControlRow
{
    public ReasoningControlKind Kind { get; init; }

    public IReadOnlyList<string>? Values { get; init; }

    public int Minimum { get; init; }
}
