using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

internal sealed class AnthropicPayloadHandler : DelegatingHandler
{
    private const string JsonMedia = "application/json";

    private const string BetaHeader = "anthropic-beta";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ReasoningSpec _reasoning;

    private readonly bool _fast;

    private readonly ModelLearningStore? _learning;

    private readonly ModelLearningScope _scope;

    public AnthropicPayloadHandler(
        ReasoningSpec reasoning,
        bool fast,
        ModelLearningStore? learning,
        ModelLearningScope scope)
    {
        _reasoning = reasoning;
        _fast = fast;
        _learning = learning;
        _scope = scope;
    }

    private bool Thinks => _reasoning.Speaks || _fast;

    private bool Caches => _learning is not null && !_learning.Find(_scope).CacheRejected;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        bool thinks = Thinks;
        bool caches = Caches;

        if ((thinks || caches) && request.Content is not null)
        {
            HttpContent original = request.Content;

            if (await AnthropicPayload.ReadAsync(original, cancellationToken) is JsonObject payload)
            {
                bool touched = thinks && AnthropicThinking.Patch(payload, _reasoning, _fast);

                touched |= caches && AnthropicCacheMarkup.Mark(payload);

                if (touched)
                {
                    ByteArrayContent rewritten = new(JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions));
                    rewritten.Headers.ContentType = new MediaTypeHeaderValue(JsonMedia) { CharSet = "utf-8" };
                    request.Content = rewritten;
                    original.Dispose();
                }
            }
        }

        if (thinks && AnthropicThinking.Betas(_reasoning, _fast) is { Length: > 0 } betas)
        {
            request.Headers.TryAddWithoutValidation(BetaHeader, betas);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}

internal static class AnthropicPayload
{
    public static async ValueTask<JsonNode?> ReadAsync(HttpContent content, CancellationToken token)
    {
        string? charset = content.Headers.ContentType?.CharSet?.Trim('"');

        if (charset is { Length: > 0 } && !string.Equals(charset, Encoding.UTF8.WebName, StringComparison.OrdinalIgnoreCase))
        {
            return Read(await content.ReadAsStringAsync(token));
        }

        await content.LoadIntoBufferAsync(token);

        Stream stream = await content.ReadAsStreamAsync(token);

        if (!stream.CanSeek)
        {
            return Read(await content.ReadAsStringAsync(token));
        }

        stream.Position = 0;

        try
        {
            return await JsonNode.ParseAsync(stream, cancellationToken: token);
        }
        catch (JsonException)
        {
            return Read(await content.ReadAsStringAsync(token));
        }
    }

    public static JsonNode? Read(string body)
    {
        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal static class AnthropicThinking
{
    public const string FastBeta = "fast-mode-2026-02-01";

    public const string EffortBeta = "effort-2025-11-24";

    private const string Adaptive = "adaptive";

    private const string Summarized = "summarized";

    private const string Enabled = "enabled";

    public static string Betas(ReasoningSpec reasoning, bool fast)
    {
        bool effort = UsesEffort(reasoning);

        if (fast && effort)
        {
            return string.Concat(FastBeta, ",", EffortBeta);
        }

        if (fast)
        {
            return FastBeta;
        }

        return effort ? EffortBeta : string.Empty;
    }

    public static bool Patch(JsonObject payload, ReasoningSpec reasoning, bool fast)
    {
        bool touched = false;

        if (fast)
        {
            payload["speed"] = "fast";

            touched = true;
        }

        if (!reasoning.Speaks || reasoning.Dialect is null)
        {
            return touched;
        }

        if (reasoning.Dialect == ReasoningDialect.Budget)
        {
            if (reasoning.Budget is not int budget)
            {
                return touched;
            }

            payload["thinking"] = new JsonObject
            {
                ["type"] = Enabled,
                ["budget_tokens"] = budget
            };

            return true;
        }

        if (reasoning.Effort.Length == 0)
        {
            return touched;
        }

        payload["thinking"] = new JsonObject { ["type"] = Adaptive, ["display"] = Summarized };
        payload["output_config"] = new JsonObject { ["effort"] = reasoning.Effort };

        return true;
    }

    private static bool UsesEffort(ReasoningSpec reasoning)
    {
        return reasoning.Speaks
            && reasoning.Dialect == ReasoningDialect.Effort
            && reasoning.Effort.Length > 0;
    }
}
