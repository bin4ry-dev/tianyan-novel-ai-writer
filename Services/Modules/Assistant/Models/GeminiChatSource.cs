using System;
using System.Collections.Generic;
using System.Net.Http;
using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

public sealed class GeminiChatSource : IChatClientSource, IEmbeddingSource
{
    private const string PlaceholderKey = "no-key";

    private const char VersionMark = 'v';

    private readonly ILogger<GeminiChatSource> _logger;

    public GeminiChatSource(ILogger<GeminiChatSource> logger)
    {
        _logger = logger;
    }

    public string ProtocolKey => ModelProtocols.Gemini;

    public IChatClient CreateChat(ModelEndpoint endpoint, HttpClient client)
    {
        return new EndpointFaultChatClient(
            new GeminiReasoningChatClient(
                Create(endpoint, client).AsIChatClient(endpoint.ModelId),
                endpoint.Reasoning),
            failure => EndpointFaults.FromGemini(failure, endpoint.ApiKey));
    }

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbedding(ModelEndpoint endpoint, HttpClient client)
    {
        return new EndpointFaultEmbeddingGenerator(
            Create(endpoint, client).AsIEmbeddingGenerator(endpoint.ModelId),
            failure => EndpointFaults.FromGemini(failure, endpoint.ApiKey));
    }

    public static (string Address, string Version) Split(string baseUrl)
    {
        string address = baseUrl.Trim().TrimEnd('/');

        int mark = address.LastIndexOf('/');

        if (mark <= 0)
        {
            return (address, string.Empty);
        }

        string tail = address[(mark + 1)..];

        return IsVersion(tail) ? (address[..mark], tail) : (address, string.Empty);
    }

    private Client Create(ModelEndpoint endpoint, HttpClient client)
    {
        if (endpoint.ChatPath.Trim().Length > 0)
        {
            _logger.LogWarning(
                "Gemini 原生协议的地址由 SDK 自己拼，端点上那格对话路径覆盖用不上：{Provider}",
                endpoint.ProviderKey);
        }

        (string address, string version) = Split(endpoint.BaseUrl);

        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);

        foreach (ProtocolHeader header in endpoint.Headers)
        {
            headers[header.Name] = header.Value;
        }

        HttpOptions http = new()
        {
            BaseUrl = address,
            ApiVersion = version.Length > 0 ? version : null,
            Headers = headers
        };

        return new Client(
            apiKey: endpoint.ApiKey.Length > 0 ? endpoint.ApiKey : PlaceholderKey,
            httpOptions: http,
            clientOptions: new ClientOptions { HttpClientFactory = () => client });
    }

    private static bool IsVersion(string segment)
    {
        return segment.Length > 1
            && (segment[0] == VersionMark || segment[0] == char.ToUpperInvariant(VersionMark))
            && char.IsAsciiDigit(segment[1]);
    }
}
