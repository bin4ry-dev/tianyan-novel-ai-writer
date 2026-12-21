using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Models;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ModelLearningFile))]
internal sealed partial class ModelLearningJson : JsonSerializerContext
{
}

public sealed record ModelLearningRow
{
    public string ProviderKey { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    public string ProtocolKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = string.Empty;

    public string ChatPath { get; set; } = string.Empty;

    public ReasoningDialect? Dialect { get; set; }

    public bool ToolsRejected { get; set; }

    public bool ToolsVerified { get; set; }

    public bool VisionRejected { get; set; }

    public bool ReasoningRejected { get; set; }

    public bool SchemaRejected { get; set; }

    public bool JsonModeRejected { get; set; }

    public bool ResponsesRejected { get; set; }

    public bool CacheRejected { get; set; }

    public StructuredTier Structured => JsonModeRejected
        ? StructuredTier.Prompt
        : SchemaRejected
            ? StructuredTier.JsonMode
            : StructuredTier.Schema;
}

public sealed record ModelLearningFile
{
    public List<ModelLearningRow> Models { get; set; } = [];
}

public enum RejectedCapability
{
    Tools,
    Vision,
    Reasoning,
    Schema,
    JsonMode,
    Responses,
    Cache
}

public enum StructuredTier
{
    Schema,
    JsonMode,
    Prompt
}

public sealed record ModelLearningScope(
    string ProviderKey,
    string ModelId,
    string ProtocolKey,
    string BaseUrl,
    string ChatPath,
    ReasoningDialect? Dialect)
{
    public static ModelLearningScope Create(
        string providerKey,
        string modelId,
        string protocolKey,
        string baseUrl,
        string chatPath,
        ReasoningDialect? dialect)
    {
        return new ModelLearningScope(
            providerKey.Trim(),
            modelId.Trim(),
            protocolKey.Trim(),
            baseUrl.Trim().TrimEnd('/'),
            chatPath.Trim(),
            dialect);
    }

    public static ModelLearningScope Legacy(string providerKey, string modelId)
    {
        return Create(providerKey, modelId, string.Empty, string.Empty, string.Empty, null);
    }
}

public static class RejectionWords
{
    private static readonly string[] Tools =
    [
        "does not support tools",
        "tools is not supported",
        "tool use is not supported",
        "tool_choice is not supported",
        "function calling is not supported",
        "does not support function"
    ];

    private static readonly string[] Vision =
    [
        "does not support image",
        "image_url is not supported",
        "image input is not supported",
        "vision is not supported"
    ];

    private static readonly string[] Reasoning =
    [
        "reasoning_effort",
        "reasoning effort",
        "budget_tokens",
        "thinkingbudget",
        "thinking_budget",
        "thinkinglevel",
        "thinking_level",
        "thinking.type",
        "thinking type",
        "does not support thinking",
        "thinking is not supported",
        "unknown parameter: thinking",
        "unknown field: thinking"
    ];

    private static readonly string[] Schema =
    [
        "json_schema",
        "json schema",
        "response_format.json_schema",
        "structured output",
        "structured outputs"
    ];

    private static readonly string[] JsonMode =
    [
        "response_format",
        "response format",
        "json_object",
        "json mode"
    ];

    private static readonly string[] Cache =
    [
        "cache_control",
        "prompt caching",
        "prompt_caching",
        "caching is not supported",
        "does not support cache",
        "does not support prompt cach"
    ];

    public static RejectedCapability? Read(string message)
    {
        if (Mentions(message, Tools))
        {
            return RejectedCapability.Tools;
        }

        if (Mentions(message, Vision))
        {
            return RejectedCapability.Vision;
        }

        if (Mentions(message, Reasoning))
        {
            return RejectedCapability.Reasoning;
        }

        if (Mentions(message, Schema))
        {
            return RejectedCapability.Schema;
        }

        if (Mentions(message, Cache))
        {
            return RejectedCapability.Cache;
        }

        return Mentions(message, JsonMode) ? RejectedCapability.JsonMode : null;
    }

    public static RejectedCapability? Read(Exception failure)
    {
        foreach (Exception current in Unwrap(failure))
        {
            RejectedCapability? result = Read(current.Message);

            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    private static IEnumerable<Exception> Unwrap(Exception failure)
    {
        yield return failure;

        if (failure is AggregateException aggregate)
        {
            foreach (Exception inner in aggregate.Flatten().InnerExceptions)
            {
                foreach (Exception nested in Unwrap(inner))
                {
                    yield return nested;
                }
            }
        }
        else if (failure.InnerException is not null)
        {
            foreach (Exception inner in Unwrap(failure.InnerException))
            {
                yield return inner;
            }
        }
    }

    private static bool Mentions(string message, string[] words)
    {
        foreach (string word in words)
        {
            if (message.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

public static class StructuredReplies
{
    public static bool LooksJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        ReadOnlySpan<char> body = Unfenced(text.AsSpan().Trim());

        return body.Length == 0 || body[0] is '{' or '[';
    }

    private static ReadOnlySpan<char> Unfenced(ReadOnlySpan<char> body)
    {
        if (!body.StartsWith("```"))
        {
            return body;
        }

        int line = body.IndexOf('\n');

        return line < 0 ? body : body[(line + 1)..].TrimStart();
    }
}

public sealed class ModelLearningStore
{
    public const string FeaturePath = @"Assistant\Models";

    public const string FolderName = "探测";

    public const string FileName = "能力.json";

    public const int SilentStrikes = 2;

    private static readonly JsonTypeInfo<ModelLearningFile> TypeInfo =
        JsonTypeInfoFactory.Readable<ModelLearningFile>(ModelLearningJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private readonly ILogger<ModelLearningStore> _logger;

    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private readonly ConcurrentDictionary<ModelLearningScope, int> _strikes = new();

    private ModelLearningFile _current;

    public ModelLearningStore(IStoragePathHelper paths, IJsonStore store, ILogger<ModelLearningStore> logger)
    {
        _paths = paths;
        _store = store;
        _logger = logger;
        _current = store.Read(FilePath, TypeInfo) ?? new ModelLearningFile();
    }

    public string DirectoryPath => Path.Combine(
        _paths.GetFeaturePath(StorageLayer.Modules, FeaturePath, StorageZone.Cache),
        FolderName);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public ModelLearningRow Find(string providerKey, string modelId)
    {
        ModelLearningRow[] rows = [.. _current.Models.Where(row =>
            row.ProviderKey == providerKey && row.ModelId == modelId)];

        if (rows.Length == 0)
        {
            return new ModelLearningRow { ProviderKey = providerKey, ModelId = modelId };
        }

        return new ModelLearningRow
        {
            ProviderKey = providerKey,
            ModelId = modelId,
            ToolsRejected = rows.Any(row => row.ToolsRejected),
            ToolsVerified = rows.Any(row => row.ToolsVerified),
            VisionRejected = rows.Any(row => row.VisionRejected),
            ReasoningRejected = rows.Any(row => row.ReasoningRejected),
            SchemaRejected = rows.Any(row => row.SchemaRejected),
            JsonModeRejected = rows.Any(row => row.JsonModeRejected),
            ResponsesRejected = rows.Any(row => row.ResponsesRejected),
            CacheRejected = rows.Any(row => row.CacheRejected)
        };
    }

    public ModelLearningRow Find(ModelLearningScope scope)
    {
        return _current.Models.FirstOrDefault(row => Matches(row, scope))
            ?? NewRow(scope);
    }

    public async Task<bool> StrikeAsync(ModelLearningScope scope)
    {
        int strikes = _strikes.AddOrUpdate(scope, 1, (_, standing) => standing + 1);

        if (strikes < SilentStrikes)
        {
            _logger.LogWarning(
                "{Model} 声称支持结构化出参，但这一轮回的根本不是 JSON（第 {Strikes} 次）",
                scope.ModelId,
                strikes);

            return false;
        }

        _strikes.TryRemove(scope, out _);

        await LearnAsync(scope, RejectedCapability.Schema);

        return true;
    }

    public void Obeyed(ModelLearningScope scope)
    {
        _strikes.TryRemove(scope, out _);
    }

    public Task LearnAsync(string providerKey, string modelId, RejectedCapability capability)
    {
        return LearnAsync(ModelLearningScope.Legacy(providerKey, modelId), capability);
    }

    public async Task LearnAsync(ModelLearningScope scope, RejectedCapability capability)
    {
        await _writeGate.WaitAsync();

        try
        {
            ModelLearningRow row = Find(scope);

            switch (capability)
            {
                case RejectedCapability.Tools:
                    if (row.ToolsRejected)
                    {
                        return;
                    }

                    row.ToolsRejected = true;
                    break;
                case RejectedCapability.Vision:
                    if (row.VisionRejected)
                    {
                        return;
                    }

                    row.VisionRejected = true;
                    break;
                case RejectedCapability.Reasoning:
                    if (row.ReasoningRejected)
                    {
                        return;
                    }

                    row.ReasoningRejected = true;
                    break;
                case RejectedCapability.Schema:
                    if (row.SchemaRejected)
                    {
                        return;
                    }

                    row.SchemaRejected = true;
                    break;
                case RejectedCapability.JsonMode:
                    if (row.JsonModeRejected)
                    {
                        return;
                    }

                    row.SchemaRejected = true;
                    row.JsonModeRejected = true;
                    break;
                case RejectedCapability.Responses:
                    if (row.ResponsesRejected)
                    {
                        return;
                    }

                    row.ResponsesRejected = true;
                    break;
                case RejectedCapability.Cache:
                    if (row.CacheRejected)
                    {
                        return;
                    }

                    row.CacheRejected = true;
                    break;
                default:
                    return;
            }

            _logger.LogWarning(
                "{Model} 拒了 {Capability}，已记进探测缓存，之后这一项改走兜底",
                scope.ModelId,
                capability);

            await CommitAsync(scope, row);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task VerifyToolsAsync(ModelLearningScope scope)
    {
        await _writeGate.WaitAsync();

        try
        {
            ModelLearningRow row = Find(scope);

            if (row.ToolsVerified)
            {
                return;
            }

            row.ToolsVerified = true;

            _logger.LogInformation("{Model} 的原生工具调用已验证可用", scope.ModelId);

            await CommitAsync(scope, row);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task CommitAsync(ModelLearningScope scope, ModelLearningRow row)
    {
        ModelLearningFile next = new()
        {
            Models =
            [
                .. _current.Models.Where(other => !Matches(other, scope)),
                row
            ]
        };

        try
        {
            await Task.Run(() => _store.Write(FilePath, next, TypeInfo));
            _current = next;
        }
        catch (Exception failure) when (
            failure is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "探测缓存写不进去，本次请求仍按降级路径继续");
        }
    }

    private static ModelLearningRow NewRow(ModelLearningScope scope)
    {
        return new ModelLearningRow
        {
            ProviderKey = scope.ProviderKey,
            ModelId = scope.ModelId,
            ProtocolKey = scope.ProtocolKey,
            BaseUrl = scope.BaseUrl,
            ChatPath = scope.ChatPath,
            Dialect = scope.Dialect
        };
    }

    private static bool Matches(ModelLearningRow row, ModelLearningScope scope)
    {
        return string.Equals(row.ProviderKey, scope.ProviderKey, StringComparison.OrdinalIgnoreCase)
            && string.Equals(row.ModelId, scope.ModelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(row.ProtocolKey, scope.ProtocolKey, StringComparison.OrdinalIgnoreCase)
            && string.Equals(row.BaseUrl, scope.BaseUrl, StringComparison.OrdinalIgnoreCase)
            && string.Equals(row.ChatPath, scope.ChatPath, StringComparison.OrdinalIgnoreCase)
            && row.Dialect == scope.Dialect;
    }

    public void Refresh()
    {
        if (_current.Models.Count == 0 || File.Exists(FilePath))
        {
            return;
        }

        Forget();

        _logger.LogInformation("探测缓存已被清掉，各模型的能力重新探测");
    }

    public void Forget()
    {
        _writeGate.Wait();

        try
        {
            _current = _store.Read(FilePath, TypeInfo) ?? new ModelLearningFile();
        }
        finally
        {
            _writeGate.Release();
        }
    }
}
