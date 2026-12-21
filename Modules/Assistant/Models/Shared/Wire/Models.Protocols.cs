using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TY.Modules.Assistant.Models;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ModelListResponse))]
internal sealed partial class ModelListJson : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ChatProbeBody))]
[JsonSerializable(typeof(ResponsesProbeBody))]
[JsonSerializable(typeof(GeminiProbeBody))]
internal sealed partial class ChatProbeJson : JsonSerializerContext
{
}

internal sealed record ModelListResponse
{
    public IReadOnlyList<ModelListEntry>? Data { get; init; }

    public IReadOnlyList<ModelListEntry>? Models { get; init; }

    public JsonElement? Success { get; init; }

    public JsonElement? Message { get; init; }
}

internal sealed record ModelListEntry
{
    public string? Id { get; init; }

    public string? Name { get; init; }

    [JsonPropertyName("supported_endpoint_types")]
    public IReadOnlyList<string>? SupportedEndpointTypes { get; init; }

    [JsonPropertyName("supported_protocols")]
    public IReadOnlyList<string>? SupportedProtocols { get; init; }
}

public sealed record DiscoveredModel(string Id, string ProtocolKey);

public enum ModelListShape
{
    Listed,
    Empty,
    Page,
    Refused,
    Foreign
}

public sealed record ModelListReply(ModelListShape Shape, IReadOnlyList<DiscoveredModel> Models)
{
    public string Message { get; init; } = string.Empty;
}

internal sealed record ChatProbeMessage
{
    [JsonPropertyName("role")]
    public string Role { get; init; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; init; } = string.Empty;
}

internal sealed record ChatProbeBody
{
    [JsonPropertyName("model")]
    public string Model { get; init; } = string.Empty;

    [JsonPropertyName("messages")]
    public IReadOnlyList<ChatProbeMessage> Messages { get; init; } = [];

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; init; }

    [JsonPropertyName("stream")]
    public bool Stream { get; init; }
}

internal sealed record ResponsesProbeBody
{
    [JsonPropertyName("model")]
    public string Model { get; init; } = string.Empty;

    [JsonPropertyName("input")]
    public string Input { get; init; } = string.Empty;

    [JsonPropertyName("max_output_tokens")]
    public int MaxOutputTokens { get; init; }

    [JsonPropertyName("stream")]
    public bool Stream { get; init; }
}

internal sealed record GeminiProbePart
{
    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;
}

internal sealed record GeminiProbeContent
{
    [JsonPropertyName("parts")]
    public IReadOnlyList<GeminiProbePart> Parts { get; init; } = [];
}

internal sealed record GeminiProbeConfig
{
    [JsonPropertyName("maxOutputTokens")]
    public int MaxOutputTokens { get; init; }
}

internal sealed record GeminiProbeBody
{
    [JsonPropertyName("contents")]
    public IReadOnlyList<GeminiProbeContent> Contents { get; init; } = [];

    [JsonPropertyName("generationConfig")]
    public GeminiProbeConfig? GenerationConfig { get; init; }
}

public enum ChatBodyKind
{
    Messages,
    Contents,
    Input
}

public sealed record ProtocolHeader(string Name, string Value);

public sealed record ModelProtocol(
    string Key,
    string Title,
    string ChatPath,
    string EmbeddingsPath,
    string ModelsPath,
    string KeyHeader,
    string KeyPrefix,
    bool SupportsStreaming,
    bool SupportsTools)
{
    public const string ModelToken = "{model}";

    private const int ProbeTokens = 16;

    private const string ProbeRole = "user";

    private const string ProbeText = "ping";

    private const string JsonMedia = "application/json";

    public IReadOnlyList<ProtocolHeader> Headers { get; init; } = [];

    public ChatBodyKind Body { get; init; }

    public string BaseSuffix { get; init; } = string.Empty;

    public string ImagePath { get; init; } = string.Empty;

    public string RerankPath { get; init; } = string.Empty;

    public bool SupportsEmbedding => EmbeddingsPath.Length > 0;

    public bool SupportsImage => ImagePath.Length > 0;

    public bool SupportsRerank => RerankPath.Length > 0;

    public bool Serves(ModelKind kind)
    {
        return kind switch
        {
            ModelKind.Embedding => SupportsEmbedding,
            ModelKind.Image => SupportsImage,
            ModelKind.Rerank => SupportsRerank,
            _ => true
        };
    }

    public string RerankUrl(string baseUrl)
    {
        return Address(baseUrl) + RerankPath;
    }

    public string ListUrl(string baseUrl)
    {
        return Address(baseUrl) + ModelsPath;
    }

    public string ChatUrl(string baseUrl, string chatPath, string modelId)
    {
        string path = chatPath.Trim().Length > 0 ? chatPath.Trim() : ChatPath;

        if (!path.StartsWith('/'))
        {
            path = "/" + path;
        }

        return Address(baseUrl) + path.Replace(ModelToken, modelId, StringComparison.Ordinal);
    }

    public HttpRequestMessage ListRequest(string baseUrl, string apiKey, IReadOnlyList<ProtocolHeader> extra)
    {
        HttpRequestMessage request = new(HttpMethod.Get, ListUrl(baseUrl));

        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        request.Headers.Pragma.ParseAdd("no-cache");

        Decorate(request, apiKey, extra);

        return request;
    }

    public HttpRequestMessage ChatRequest(
        string baseUrl,
        string chatPath,
        string apiKey,
        string modelId,
        IReadOnlyList<ProtocolHeader> extra)
    {
        HttpRequestMessage request = new(HttpMethod.Post, ChatUrl(baseUrl, chatPath, modelId))
        {
            Content = new StringContent(Payload(modelId), Encoding.UTF8, JsonMedia)
        };

        Decorate(request, apiKey, extra);

        return request;
    }

    public HttpRequestMessage RerankRequest(
        string baseUrl,
        string apiKey,
        IReadOnlyList<ProtocolHeader> extra,
        string body)
    {
        HttpRequestMessage request = new(HttpMethod.Post, RerankUrl(baseUrl))
        {
            Content = new StringContent(body, Encoding.UTF8, JsonMedia)
        };

        Decorate(request, apiKey, extra);

        return request;
    }

    private string Payload(string modelId)
    {
        if (Body == ChatBodyKind.Contents)
        {
            return JsonSerializer.Serialize(
                new GeminiProbeBody
                {
                    Contents = [new GeminiProbeContent { Parts = [new GeminiProbePart { Text = ProbeText }] }],
                    GenerationConfig = new GeminiProbeConfig { MaxOutputTokens = ProbeTokens }
                },
                ChatProbeJson.Default.GeminiProbeBody);
        }

        if (Body == ChatBodyKind.Input)
        {
            return JsonSerializer.Serialize(
                new ResponsesProbeBody
                {
                    Model = modelId,
                    Input = ProbeText,
                    MaxOutputTokens = ProbeTokens,
                    Stream = false
                },
                ChatProbeJson.Default.ResponsesProbeBody);
        }

        return JsonSerializer.Serialize(
            new ChatProbeBody
            {
                Model = modelId,
                Messages = [new ChatProbeMessage { Role = ProbeRole, Content = ProbeText }],
                MaxTokens = ProbeTokens,
                Stream = false
            },
            ChatProbeJson.Default.ChatProbeBody);
    }

    private void Decorate(HttpRequestMessage request, string apiKey, IReadOnlyList<ProtocolHeader> extra)
    {
        string key = apiKey.Trim();

        if (key.Length > 0)
        {
            request.Headers.TryAddWithoutValidation(KeyHeader, KeyPrefix + key);
        }

        foreach (ProtocolHeader header in Headers.Concat(extra))
        {
            request.Headers.TryAddWithoutValidation(header.Name, header.Value);
        }
    }

    private static string Address(string baseUrl)
    {
        return baseUrl.Trim().TrimEnd('/');
    }
}

public static class ModelProtocols
{
    public const string OpenAI = "OpenAI";

    public const string Responses = "Responses";

    public const string Anthropic = "Anthropic";

    public const string Gemini = "Gemini";

    private const string AnthropicVersion = "2023-06-01";

    public const string Auto = "Auto";

    public static IReadOnlyList<ModelProtocol> All { get; } =
    [
        new ModelProtocol(
            OpenAI,
            ModelsText.ProtocolOpenAI,
            "/chat/completions",
            "/embeddings",
            "/models",
            "Authorization",
            "Bearer ",
            true,
            true)
        {
            BaseSuffix = "/v1",
            ImagePath = "/images/generations",
            RerankPath = "/rerank"
        },
        new ModelProtocol(
            Responses,
            ModelsText.ProtocolResponses,
            "/responses",
            "/embeddings",
            "/models",
            "Authorization",
            "Bearer ",
            true,
            true)
        {
            Body = ChatBodyKind.Input,
            BaseSuffix = "/v1",
            ImagePath = "/images/generations",
            RerankPath = "/rerank"
        },
        new ModelProtocol(
            Anthropic,
            ModelsText.ProtocolAnthropic,
            "/v1/messages",
            string.Empty,
            "/v1/models",
            "x-api-key",
            string.Empty,
            true,
            true)
        {
            Headers = [new ProtocolHeader("anthropic-version", AnthropicVersion)]
        },
        new ModelProtocol(
            Gemini,
            ModelsText.ProtocolGemini,
            "/models/" + ModelProtocol.ModelToken + ":streamGenerateContent",
            "/models/" + ModelProtocol.ModelToken + ":embedContent",
            "/models",
            "x-goog-api-key",
            string.Empty,
            true,
            true)
        {
            Body = ChatBodyKind.Contents,
            BaseSuffix = "/v1beta"
        }
    ];

    public static ModelProtocol AutoChoice { get; } = new(
        Auto,
        ModelsText.ProtocolAuto,
        "/chat/completions",
        "/embeddings",
        "/models",
        "Authorization",
        "Bearer ",
        true,
        true)
    {
        BaseSuffix = "/v1",
        ImagePath = "/images/generations",
        RerankPath = "/rerank"
    };

    public static IReadOnlyList<ModelProtocol> Selectable { get; } = [AutoChoice, .. All];

    private static readonly IReadOnlyDictionary<string, string> EndpointTypeAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["anthropic"] = Anthropic,
            ["anthropic:messages"] = Anthropic,
            ["claude"] = Anthropic,
            ["gemini"] = Gemini,
            ["gemini:generate-content"] = Gemini,
            ["google"] = Gemini,
            ["openai-response"] = Responses,
            ["openai-responses"] = Responses,
            ["openai:responses"] = Responses,
            ["responses"] = Responses,
            ["openai"] = OpenAI,
            ["openai:chat-completions"] = OpenAI,
            ["chat-completions"] = OpenAI
        };

    public static ModelProtocol Default => All[0];

    public static ModelProtocol? Find(string key)
    {
        return Selectable.FirstOrDefault(protocol => protocol.Key == key);
    }

    public static bool IsReal(string key)
    {
        return All.Any(protocol => protocol.Key == key);
    }

    public static string Resolve(string providerProtocolKey, string modelProtocolKey, string modelId)
    {
        return Resolve(providerProtocolKey, modelProtocolKey, string.Empty, modelId);
    }

    public static string Resolve(
        string providerProtocolKey,
        string modelProtocolKey,
        string nativeProtocolKey,
        string modelId)
    {
        if (IsReal(providerProtocolKey))
        {
            return providerProtocolKey;
        }

        if (IsReal(modelProtocolKey))
        {
            return modelProtocolKey;
        }

        if (IsReal(nativeProtocolKey))
        {
            return nativeProtocolKey;
        }

        return Infer(modelId) ?? OpenAI;
    }

    public static string? Normalize(string endpointType)
    {
        string trimmed = endpointType.Trim();

        return trimmed.Length > 0 && EndpointTypeAliases.TryGetValue(trimmed, out string? protocol)
            ? protocol
            : null;
    }

    public static string? Infer(string id)
    {
        ModelFamily? family = ModelFamilies.Match(id);

        if (family is null)
        {
            return null;
        }

        if (family.Word is "opus" or "sonnet" or "haiku" or "fable")
        {
            return Anthropic;
        }

        if (family.Word == "gemini"
            && !ModelIdNormalizer.Normalize(id).Contains("embed", StringComparison.OrdinalIgnoreCase))
        {
            return Gemini;
        }

        return OpenAI;
    }

    public static string RootOf(string baseUrl)
    {
        string address = baseUrl.Trim().TrimEnd('/');

        foreach (string tail in (string[])["/v1beta", "/v1"])
        {
            if (address.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
            {
                return address[..^tail.Length];
            }
        }

        return address;
    }

    public static string BaseFor(string protocolKey, string baseUrl)
    {
        ModelProtocol? protocol = Find(protocolKey);

        return protocol is null ? baseUrl.Trim().TrimEnd('/') : RootOf(baseUrl) + protocol.BaseSuffix;
    }

    public static bool IsHttpAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address)
            || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out Uri? parsed)
            || parsed is null)
        {
            return false;
        }

        return (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
            && parsed.Host.Length > 0;
    }

    public static bool IsMarkup(string body)
    {
        return body.AsSpan().TrimStart().StartsWith("<", StringComparison.Ordinal);
    }

    public static ModelListReply ReadList(string body)
    {
        if (IsMarkup(body))
        {
            return new ModelListReply(ModelListShape.Page, []);
        }

        ModelListResponse? payload = JsonSerializer.Deserialize(body, ModelListJson.Default.ModelListResponse);

        if (payload is null)
        {
            return new ModelListReply(ModelListShape.Foreign, []);
        }

        if (payload.Data?.Any(entry => entry is null) == true
            || payload.Models?.Any(entry => entry is null) == true)
        {
            return new ModelListReply(ModelListShape.Foreign, []);
        }

        List<DiscoveredModel> models = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (ModelListEntry? entry in (payload.Data ?? []).Concat(payload.Models ?? []))
        {
            if (entry is null)
            {
                continue;
            }

            string id = Identifier(entry);

            if (id.Length == 0 || !seen.Add(id))
            {
                continue;
            }

            models.Add(new DiscoveredModel(id, Declared(entry)));
        }

        if (models.Count > 0)
        {
            return new ModelListReply(ModelListShape.Listed, models);
        }

        if (payload.Success is { ValueKind: JsonValueKind.False })
        {
            return new ModelListReply(ModelListShape.Refused, [])
            {
                Message = payload.Message is { ValueKind: JsonValueKind.String } message
                    ? message.GetString() ?? string.Empty
                    : string.Empty
            };
        }

        bool listed = payload.Data is not null || payload.Models is not null;
        bool blank = (payload.Data?.Count ?? 0) + (payload.Models?.Count ?? 0) == 0;

        return new ModelListReply(listed && blank ? ModelListShape.Empty : ModelListShape.Foreign, []);
    }

    private static string Declared(ModelListEntry entry)
    {
        foreach (string? endpointType in (entry.SupportedEndpointTypes ?? []).Concat(entry.SupportedProtocols ?? []))
        {
            if (endpointType is not null && Normalize(endpointType) is { } protocol)
            {
                return protocol;
            }
        }

        return string.Empty;
    }

    private static string Identifier(ModelListEntry entry)
    {
        string id = (entry.Id ?? string.Empty).Trim();

        if (id.Length > 0)
        {
            return id;
        }

        string name = (entry.Name ?? string.Empty).Trim();
        int slash = name.LastIndexOf('/');

        return slash >= 0 && slash < name.Length - 1 ? name[(slash + 1)..] : name;
    }
}
