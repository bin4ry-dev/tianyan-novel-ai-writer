using System;
using System.Collections.Generic;
using System.Net.Http;
using Anthropic;
using Anthropic.Core;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

public sealed class AnthropicChatSource : IChatClientSource
{
    private const string PlaceholderKey = "no-key";

    private readonly ModelLearningStore _learning;

    private readonly ILogger<AnthropicChatSource> _logger;

    public AnthropicChatSource(ModelLearningStore learning, ILogger<AnthropicChatSource> logger)
    {
        _learning = learning;
        _logger = logger;
    }

    public string ProtocolKey => ModelProtocols.Anthropic;

    public IChatClient CreateChat(ModelEndpoint endpoint, HttpClient client)
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);

        foreach (ProtocolHeader header in endpoint.Headers)
        {
            headers[header.Name] = header.Value;
        }

        ClientOptions options = new()
        {
            ApiKey = endpoint.ApiKey.Length > 0 ? endpoint.ApiKey : PlaceholderKey,
            BaseUrl = Address(endpoint),
            HttpClient = client,
            ExtraHeaders = headers,
            MaxRetries = 0,
            Timeout = ModelIdlePolicy.Backstop(client.Timeout)
        };

        bool caches = endpoint.Cache == CacheDialect.Anthropic;

        if (endpoint.Reasoning.Speaks || endpoint.Fast || caches)
        {
            options.Handlers =
            [
                new AnthropicPayloadHandler(
                    endpoint.Reasoning,
                    endpoint.Fast,
                    caches ? _learning : null,
                    Scope(endpoint))
            ];
        }

        return new EndpointFaultChatClient(
            new AnthropicClient(options).AsIChatClient(endpoint.ModelId, endpoint.MaxOutput),
            failure => EndpointFaults.FromAnthropic(failure, endpoint.ApiKey));
    }

    private static ModelLearningScope Scope(ModelEndpoint endpoint)
    {
        return ModelLearningScope.Create(
            endpoint.ProviderKey,
            endpoint.ModelId,
            endpoint.ProtocolKey,
            endpoint.BaseUrl,
            endpoint.ChatPath,
            endpoint.Reasoning.Dialect);
    }

    private string Address(ModelEndpoint endpoint)
    {
        if (endpoint.ChatPath.Trim().Length == 0)
        {
            return endpoint.BaseUrl;
        }

        ModelProtocol protocol = ModelProtocols.Find(endpoint.ProtocolKey) ?? ModelProtocols.Default;

        string full = protocol.ChatUrl(endpoint.BaseUrl, endpoint.ChatPath, endpoint.ModelId);

        if (full.EndsWith(protocol.ChatPath, StringComparison.Ordinal))
        {
            return full[..^protocol.ChatPath.Length];
        }

        _logger.LogWarning(
            "端点的对话路径覆盖不以 {Path} 收尾，Anthropic 协议下用不上，按端点地址发请求：{Provider}",
            protocol.ChatPath,
            endpoint.ProviderKey);

        return endpoint.BaseUrl;
    }
}
